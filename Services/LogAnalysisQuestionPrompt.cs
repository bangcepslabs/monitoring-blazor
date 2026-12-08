using System.Text.RegularExpressions;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public static class LogAnalysisQuestionPrompt
{
    private static readonly Regex AndroidDeviceSegmentPattern = new(@"Android\s+[^;)]+;\s*([^;)]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PixelModelPattern = new(@"\bPixel[\s+_-]*\d+(?:[\s+_-]+(?:Pro|XL|Fold|a))?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DeviceCodePattern = new(@"(?<![A-Za-z0-9])[A-Za-z0-9-]{6,15}(?![A-Za-z0-9])", RegexOptions.Compiled);
    private static readonly Regex BuildSuffixPattern = new(@"\s+Build/.*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly HashSet<string> NonDeviceTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "Android", "AppleWebKit", "KHTML", "Linux", "Mobile", "Safari", "Chrome", "Firefox", "Version", "Windows", "Macintosh", "iPhone", "iPad", "compatible"
    };
    private const string QuestionMarker = "사용자 질문:";
    private static readonly Regex UriReferencePattern = new("""(?:https?://[^\s"'<>`]+|/[^\s"'<>`]+|(?<![\w/])[\w.~-]+/[\w.~-]+\.[a-z0-9]{2,}(?:\?[^\s"'<>`]+)?)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    public const string QuestionSystemPrompt = """
        Answer the user's question in the same language they used. Use the supplied IIS log data and URI comparison evidence as the source of truth. Never invent log rows, URLs, IP addresses, user agents, status counts, or field values. Distinguish an exact URI match from requests to the same path with different query strings. A count for one status code does not imply counts for another; use the supplied status-code counts. Do not associate a status total with a URL request total unless paired status-by-URL evidence is explicitly present. A global top-IP list does not identify which IP requested a specific URL. Report IP and User-Agent pairs only when listed in the URI evidence. If URI evidence includes User-Agent values or detected device models, do not say those fields are absent; report only the supplied evidence and its stated coverage. When asked for mobile or device models, report the supplied counted device-model summary first. Never say a listed model is absent. Treat CSS, JavaScript, images, and fonts as static assets, not security candidates; prioritize application page requests such as .aspx and .ashx. Treat .aspx.cs paths as sensitive source-code probes. If the evidence does not contain a requested fact, say so plainly and do not infer blocking, collection failure, or a redirect. Request counts alone do not establish normal or malicious activity. If a field is not included in the supplied aggregate, say it is unavailable in the analysis evidence; do not claim that the original logs lack that field. Do not conclude that there are no block-worthy IPs or abnormal User-Agents unless the supplied evidence includes the relevant security indicators.
        """;

    public static string Build(string question, string analysisJson, long totalRows, int sampledRows, bool isSample, IReadOnlyList<LogQuestionUriEvidence>? uriEvidence = null)
    {
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("An analysis question is required.", nameof(question));

        var scope = isSample
            ? $"전체 필터 결과 {totalRows:N0}행 중 {sampledRows:N0}행을 표본으로 분석했습니다. 표본에 없는 항목을 전체 로그에 없다고 단정하지 마세요."
            : $"현재 필터 결과 {totalRows:N0}행을 분석했습니다.";
        var uriEvidenceText = FormatUriEvidence(uriEvidence, question);

        return $"""
            다음 JSON은 IIS 로그에서 집계한 분석 자료입니다. 자료에 근거해 사용자의 질문에 직접 답해주세요.
            {scope}

            JSON:
            ```json
            {analysisJson}
            ```

            {uriEvidenceText}

            사용자 질문:
            {question.Trim()}
            """;
    }

    public static IReadOnlyList<LogDeviceModelCount> ExtractDeviceModels(IEnumerable<QuestionUriTrafficSource> sources)
    {
        var totals = new Dictionary<string, (long Requests, HashSet<string> Ips)>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            var model = ExtractAndroidModel(source.UserAgent);
            if (model is null) continue;
            if (!totals.TryGetValue(model, out var total)) total = (0, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            total.Requests += source.RequestCount;
            if (!string.IsNullOrWhiteSpace(source.Ip)) total.Ips.Add(source.Ip.Trim());
            totals[model] = total;
        }

        return totals
            .Select(item => new LogDeviceModelCount(item.Key, item.Value.Requests, item.Value.Ips.Count))
            .OrderByDescending(item => item.RequestCount)
            .ThenBy(item => item.Model, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? ExtractAndroidModel(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)
            || Regex.IsMatch(userAgent, @"\b(bot|crawler|spider|scanner)\b", RegexOptions.IgnoreCase)) return null;

        var match = AndroidDeviceSegmentPattern.Match(userAgent.Replace('+', ' '));
        if (!match.Success) return null;
        var segment = BuildSuffixPattern.Replace(match.Groups[1].Value, string.Empty).Trim();
        var pixelMatch = PixelModelPattern.Match(segment);
        if (pixelMatch.Success)
            return Regex.Replace(pixelMatch.Value.Replace('+', ' ').Replace('_', ' ').Replace('-', ' '), @"\s+", " ").Trim();

        foreach (Match codeMatch in DeviceCodePattern.Matches(segment))
        {
            var code = codeMatch.Value;
            if (NonDeviceTokens.Contains(code) || !code.Any(char.IsLetter) || !code.Any(char.IsDigit)) continue;
            return code.ToUpperInvariant();
        }

        return null;
    }

    public static IReadOnlyList<string> ExtractUriReferences(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return [];

        return UriReferencePattern.Matches(question)
            .Select(match => match.Value)
            .Select(value => value.TrimEnd('.', ',', ';', ':', '!', ')', ']', '}', '`'))
            .Select(NormalizeReference)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
    }

    public static IReadOnlyList<LogQuestionUriEvidence> FindUriEvidence(
        IEnumerable<ParsedLogRow> rows,
        IReadOnlyList<string> references)
    {
        var allRows = rows.ToList();
        return references.Select(reference =>
        {
            var requestedPath = GetPath(reference);
            var exactRows = allRows
                .Where(row => !string.IsNullOrWhiteSpace(row.Uri)
                    && string.Equals(row.Uri.Trim(), reference, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var matchingPathRows = allRows
                .Where(row => !string.IsNullOrWhiteSpace(row.Uri)
                    && string.Equals(GetPath(row.Uri.Trim()), requestedPath, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var pathMatches = matchingPathRows
                .GroupBy(row => row.Uri!.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(group => new KeyValuePair<string, long>(group.Key, group.LongCount()))
                .OrderByDescending(item => item.Value)
                .ThenBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();

            return new LogQuestionUriEvidence(
                reference,
                exactRows.LongCount(),
                matchingPathRows.LongCount(),
                pathMatches,
                CountStatuses(exactRows),
                CountStatuses(matchingPathRows),
                CountTrafficSources(exactRows),
                CountTrafficSources(matchingPathRows));
        }).ToList();
    }

    private static IReadOnlyList<KeyValuePair<string, long>> CountStatuses(IEnumerable<ParsedLogRow> rows)
        => rows
            .GroupBy(row => string.IsNullOrWhiteSpace(row.Status) ? "(empty)" : row.Status.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new KeyValuePair<string, long>(group.Key, group.LongCount()))
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string FormatUriEvidence(IReadOnlyList<LogQuestionUriEvidence>? evidence, string question)
    {
        if (evidence is null || evidence.Count == 0) return string.Empty;

        var requestedStatuses = Regex.Matches(question, @"(?<!\d)[1-5]\d{2}(?!\d)")
            .Select(match => match.Value)
            .ToHashSet(StringComparer.Ordinal);
        var lines = new List<string>
        {
            "업로드된 전체 로그에서 직접 조회한 사실입니다. 정확 URI와 같은 경로의 다른 쿼리 요청을 구분해 답하세요. 아래 수치와 관측 값은 추측하지 마세요."
        };
        foreach (var item in evidence)
        {
            lines.Add($"요청 URI: {item.RequestedUri}");
            lines.Add($"- 대소문자를 무시한 전체 URI 일치: {item.ExactUriRequestCount:N0}건");
            lines.Add($"- 대소문자를 무시한 경로 일치: {item.PathRequestCount:N0}건");
            lines.Add($"- 정확 URI 상태 코드별 요청 수: {FormatStatuses(item.ExactStatusCounts)}");
            lines.Add($"- 같은 경로 전체의 상태 코드별 요청 수: {FormatStatuses(item.PathStatusCounts)}");
            lines.Add($"- 정확 URI의 상태 코드/IP/User-Agent: {FormatTrafficSources(item.ExactTrafficSources, requestedStatuses)}");
            lines.Add($"- 같은 경로의 질문 관련 상태 코드/IP/User-Agent 예시: {FormatTrafficSources(item.PathTrafficSources, requestedStatuses)}");
        }

        lines.Add("답변에서 정확 URI가 존재하면 그 사실과 상태 코드를 첫 문장에 명시하세요. 해당 상태 코드를 다른 응답 코드의 건수로 추론하지 마세요.");
        foreach (var item in evidence)
        {
            var models = item.DeviceModels.Count > 0 ? item.DeviceModels : ExtractDeviceModels(item.PathTrafficSources);
            if (models.Count > 0)
                lines.Add("- Device models counted from all matching same-path User-Agent rows: " + string.Join(", ", models.Select(model => $"{model.Model}: {model.RequestCount:N0} requests across {model.IpCount:N0} IPs")));
        }
        return "질문 URI 대조 결과:\n" + string.Join("\n", lines);
    }

    private static string FormatStatuses(IReadOnlyList<KeyValuePair<string, long>> statuses)
        => statuses.Count == 0
            ? "없음"
            : string.Join(", ", statuses.Select(item => $"{item.Key}: {item.Value:N0}"));

    private static IReadOnlyList<QuestionUriTrafficSource> CountTrafficSources(IEnumerable<ParsedLogRow> rows)
        => rows
            .GroupBy(row => new
            {
                Status = string.IsNullOrWhiteSpace(row.Status) ? "(empty)" : row.Status.Trim(),
                Ip = row.Ip?.Trim() ?? string.Empty,
                UserAgent = row.UserAgent?.Trim() ?? string.Empty
            })
            .Select(group => new QuestionUriTrafficSource(group.Key.Status, group.Key.Ip, group.Key.UserAgent, group.LongCount()))
            .OrderByDescending(item => item.RequestCount)
            .ThenBy(item => item.Status, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Ip, StringComparer.OrdinalIgnoreCase)
            .GroupBy(item => item.Status, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Take(10))
            .ToList();

    private static string FormatTrafficSources(IReadOnlyList<QuestionUriTrafficSource> sources, HashSet<string> requestedStatuses)
    {
        var relevant = (requestedStatuses.Count == 0
                ? sources
                : sources.Where(item => requestedStatuses.Contains(item.Status)))
            .Take(5)
            .ToList();
        return relevant.Count == 0
            ? "없음"
            : string.Join("; ", relevant.Select(item => $"HTTP {item.Status}, IP {item.Ip}, UA {item.UserAgent}, {item.RequestCount:N0}건"));
    }

    private static string GetPath(string uri)
    {
        var queryIndex = uri.IndexOfAny(['?', '#']);
        return queryIndex < 0 ? uri : uri[..queryIndex];
    }

    private static string NormalizeReference(string reference)
    {
        if (Uri.TryCreate(reference, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.PathAndQuery;
        }

        return reference.StartsWith("/", StringComparison.Ordinal) ? reference : "/" + reference;
    }

    public static string ExtractQuestion(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return string.Empty;
        var index = prompt.LastIndexOf(QuestionMarker, StringComparison.Ordinal);
        return index < 0 ? string.Empty : prompt[(index + QuestionMarker.Length)..].Trim();
    }

}

public sealed record LogQuestionUriEvidence(
    string RequestedUri,
    long ExactUriRequestCount,
    long PathRequestCount,
    IReadOnlyList<KeyValuePair<string, long>> ObservedUriVariants,
    IReadOnlyList<KeyValuePair<string, long>> ExactStatusCounts,
    IReadOnlyList<KeyValuePair<string, long>> PathStatusCounts,
    IReadOnlyList<QuestionUriTrafficSource> ExactTrafficSources,
    IReadOnlyList<QuestionUriTrafficSource> PathTrafficSources)
{
    public IReadOnlyList<LogDeviceModelCount> DeviceModels { get; init; } = [];
}

public sealed record QuestionUriTrafficSource(string Status, string Ip, string UserAgent, long RequestCount);
public sealed record LogDeviceModelCount(string Model, long RequestCount, int IpCount);
