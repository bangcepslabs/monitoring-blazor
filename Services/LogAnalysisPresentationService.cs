using System.Text.RegularExpressions;
using System.Net;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class AnalysisSection(string title)
{
    public string Title { get; } = title;
    public List<string> Lines { get; } = [];
}

public sealed record LogTrafficPath(string Path, long Requests, long UniqueIps, long ErrorResponses, long UriVariants);

public static class LogAnalysisPresentationService
{
    private static readonly IComparer<LogTrafficPath> TrafficPathBestFirstComparer = Comparer<LogTrafficPath>.Create((left, right) =>
    {
        var requestComparison = right.Requests.CompareTo(left.Requests);
        return requestComparison != 0
            ? requestComparison
            : StringComparer.OrdinalIgnoreCase.Compare(left.Path, right.Path);
    });

    private static readonly string[] StaticAssetExtensionValues =
    [
        ".css", ".js", ".mjs", ".map", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".ico", ".bmp",
        ".woff", ".woff2", ".ttf", ".otf", ".eot", ".mp4", ".webm", ".mp3", ".wav", ".pdf"
    ];
    public static IReadOnlyList<string> StaticAssetExtensions => StaticAssetExtensionValues;
    private static readonly HashSet<string> DisplayedSectionTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "공격 URL", "의심 IP", "차단 후보", "대응 방안"
    };

    private static readonly string[] KnownSectionTitles =
    [
        "전체 요약", "위험도", "공격 URL", "의심 IP", "차단 후보", "대응 후보", "대응 방안",
        "Suspicious IPs", "Block candidates", "Recommended actions"
    ];

    public static List<AnalysisSection> ParseSections(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var sections = new List<AnalysisSection>();
        AnalysisSection? current = null;
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var sectionTitle = NormalizeSectionTitle(line);
            if (sectionTitle is not null)
            {
                current = new AnalysisSection(sectionTitle);
                sections.Add(current);
                continue;
            }

            if (current is null)
            {
                current = new AnalysisSection("분석 결과");
                sections.Add(current);
            }

            current.Lines.Add(line);
        }

        return sections;
    }

    public static List<AnalysisSection> ParseDisplayedSections(string? text) => ParseSections(text)
        .Where(section => DisplayedSectionTitles.Contains(section.Title))
        .ToList();

    public static List<string> GetPreviewLines(AnalysisSection section)
    {
        const int maxCharacters = 150;
        var lines = section.Lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        if (section.Title.Equals("의심 IP", StringComparison.OrdinalIgnoreCase))
        {
            var candidates = lines.Where(line => line.StartsWith("- ", StringComparison.Ordinal)).ToList();
            if (candidates.Count > 0)
            {
                return candidates.Select(line =>
                    Truncate(string.Join(" · ", line[2..].Split('·', StringSplitOptions.TrimEntries).Take(4)), maxCharacters)).ToList();
            }
        }

        if (section.Title.Equals("대응 방안", StringComparison.OrdinalIgnoreCase))
        {
            return lines.SelectMany(line => Regex.Split(line, @"(?<=[.!?])\s+"))
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Take(3)
                .Select(line => Truncate(line.Trim(), maxCharacters))
                .ToList();
        }

        return lines.Take(4).Select(line => Truncate(line.TrimStart('-', ' '), maxCharacters)).ToList();
    }

    private static string Truncate(string value, int maxCharacters) =>
        value.Length <= maxCharacters ? value : value[..maxCharacters].TrimEnd() + "…";

    public static List<string> ParseBlockCandidateIps(string? report)
    {
        return ParseActionCandidateIps(report, rateLimit: false);
    }

    public static List<string> ParseRateLimitCandidateIps(string? report)
    {
        return ParseActionCandidateIps(report, rateLimit: true);
    }

    private static List<string> ParseActionCandidateIps(string? report, bool rateLimit)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in ParseSections(report))
        {
            var candidateSection = section.Title is "차단 후보" or "Block candidates";
            var actionSection = section.Title is "대응 후보" or "Recommended actions";
            var suspiciousSection = section.Title is "의심 IP" or "Suspicious IPs";
            foreach (var line in section.Lines)
            {
                foreach (var segment in line.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!candidateSection && !actionSection && !suspiciousSection && !Regex.IsMatch(segment,
                            @"^[-*]?\s*(?:즉시 차단|차단 검토|차단 후보|차단 대상|차단 IP|속도 제한(?: 검토| 후보| 대상| IP)?|Block(?: candidates| IPs)?|Rate.?limit(?: candidates| IPs)?|Consider blocking|Consider rate limiting)\s*[:：]",
                            RegexOptions.IgnoreCase)) continue;

                    var hasBlock = ContainsAny(segment, "즉시 차단", "차단 검토", "차단 후보", "차단 대상", "차단 IP", "Block", "Consider blocking");
                    var hasRateLimit = ContainsAny(segment, "속도 제한", "RateLimit", "rate limiting", "rate-limit", "rate limit");
                    var hasMonitor = ContainsAny(segment, "모니터링", "Monitor");
                    var matches = rateLimit
                        ? hasRateLimit && !hasBlock && !hasMonitor
                        : hasBlock && !hasRateLimit && !hasMonitor || candidateSection && !hasRateLimit && !hasMonitor;
                    if (!matches) continue;

                    foreach (var token in segment.Split([',', ' ', '\t', '(', ')', '[', ']', '·'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var value = token.TrimStart('-', '*').TrimEnd('.', ':');
                        if ((value.Contains('.') || value.Contains(':')) && IPAddress.TryParse(value, out var address)) candidates.Add(address.ToString());
                    }
                }
            }
        }

        return candidates.ToList();
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));

    public static List<LogTrafficPath> SummarizePaths(
        IEnumerable<ParsedLogRow> rows,
        int take = 15,
        CancellationToken cancellationToken = default)
    {
        var paths = new Dictionary<string, TrafficPathAccumulator>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(row.Uri) || IsStaticAssetPath(row.Uri)) continue;

            var path = NormalizePath(row.Uri);
            if (!paths.TryGetValue(path, out var accumulator))
            {
                accumulator = new TrafficPathAccumulator(path);
                paths.Add(path, accumulator);
            }

            accumulator.Add(row);
        }

        return LogAnalysisAggregationHelpers.KeepTop(
            paths.Values.Select(path => path.ToSummary()),
            Math.Max(1, take),
            TrafficPathBestFirstComparer);
    }

    private sealed class TrafficPathAccumulator(string path)
    {
        private readonly HashSet<string> _ips = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _uris = new(StringComparer.OrdinalIgnoreCase);
        private long _requests;
        private long _errorResponses;

        public void Add(ParsedLogRow row)
        {
            _requests++;
            if (!string.IsNullOrWhiteSpace(row.Ip)) _ips.Add(row.Ip);
            if (!string.IsNullOrWhiteSpace(row.Uri)) _uris.Add(row.Uri);
            if (row.Status.StartsWith("4", StringComparison.Ordinal) || row.Status.StartsWith("5", StringComparison.Ordinal))
            {
                _errorResponses++;
            }
        }

        public LogTrafficPath ToSummary() => new(path, _requests, _ips.Count, _errorResponses, _uris.Count);
    }

    private static string NormalizePath(string uri)
    {
        var path = uri.Trim();
        var queryIndex = path.IndexOf('?');
        var fragmentIndex = path.IndexOf('#');
        var endIndex = queryIndex < 0 ? fragmentIndex : fragmentIndex < 0 ? queryIndex : Math.Min(queryIndex, fragmentIndex);
        return endIndex >= 0 ? path[..endIndex] : path;
    }

    public static bool IsStaticAssetPath(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        var path = NormalizePath(uri);
        return StaticAssetExtensionValues.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    public static List<string> ParseCandidateIps(string? report, string label)
    {
        if (string.IsNullOrWhiteSpace(report) || string.IsNullOrWhiteSpace(label))
            return [];

        var line = report
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(value => value.Trim())
            .FirstOrDefault(value => value.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(line))
            return [];

        var value = line[(label.Length + 1)..].Trim();
        if (string.Equals(value, "없음", StringComparison.OrdinalIgnoreCase))
            return [];

        return value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? NormalizeSectionTitle(string line)
    {
        var normalized = line.Trim();
        while (normalized.StartsWith('#') || normalized.StartsWith('*') || normalized.StartsWith('_') || normalized.StartsWith('`'))
            normalized = normalized[1..].TrimStart();

        while (normalized.EndsWith('*') || normalized.EndsWith('_') || normalized.EndsWith('`'))
            normalized = normalized[..^1].TrimEnd();

        if (normalized.StartsWith('[') && normalized.EndsWith(']') && normalized.Length > 2)
            return normalized[1..^1].Trim();

        return KnownSectionTitles.FirstOrDefault(title =>
            string.Equals(normalized, title, StringComparison.OrdinalIgnoreCase));
    }
}
