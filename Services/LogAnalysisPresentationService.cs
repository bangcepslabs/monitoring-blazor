using System.Text.RegularExpressions;
using System.Net;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class AnalysisSection(string title)
{
    public string Title { get; } = title;
    public List<string> Lines { get; } = [];
}

public static class LogAnalysisPresentationService
{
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
        return ParseActionCandidateIps(report).BlockCandidates;
    }

    public static List<string> ParseRateLimitCandidateIps(string? report)
    {
        return ParseActionCandidateIps(report).RateLimitCandidates;
    }

    public static (List<string> BlockCandidates, List<string> RateLimitCandidates) ParseActionCandidateIps(string? report)
    {
        var blockCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rateLimitCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                    var matchesBlock = !hasRateLimit && !hasMonitor && (hasBlock || candidateSection);
                    var matchesRateLimit = hasRateLimit && !hasBlock && !hasMonitor;
                    if (!matchesBlock && !matchesRateLimit) continue;

                    foreach (var token in segment.Split([',', ' ', '\t', '(', ')', '[', ']', '·'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var value = token.TrimStart('-', '*').TrimEnd('.', ':');
                        if ((value.Contains('.') || value.Contains(':')) && IPAddress.TryParse(value, out var address))
                        {
                            if (matchesBlock) blockCandidates.Add(address.ToString());
                            if (matchesRateLimit) rateLimitCandidates.Add(address.ToString());
                        }
                    }
                }
            }
        }

        return (blockCandidates.ToList(), rateLimitCandidates.ToList());
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<string> StaticAssetExtensions => LogTrafficPathSummaryService.StaticAssetExtensions;

    public static List<LogTrafficPath> SummarizePaths(
        IEnumerable<ParsedLogRow> rows,
        int take = 15,
        CancellationToken cancellationToken = default) =>
        LogTrafficPathSummaryService.SummarizePaths(rows, take, cancellationToken);

    public static bool IsStaticAssetPath(string? uri) => LogTrafficPathSummaryService.IsStaticAssetPath(uri);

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
