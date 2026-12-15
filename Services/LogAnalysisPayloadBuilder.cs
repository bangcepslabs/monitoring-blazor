using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed class LogAnalysisPayloadBuilder
{
    private static readonly IComparer<SuspiciousQueryAccumulator> SuspiciousQueryBestFirstComparer = Comparer<SuspiciousQueryAccumulator>.Create((left, right) =>
    {
        var countComparison = right.Count.CompareTo(left.Count);
        return countComparison != 0
            ? countComparison
            : StringComparer.OrdinalIgnoreCase.Compare(left.QueryString, right.QueryString);
    });

    private readonly LogAnalysisDetectionRules _detectionRules;
    private readonly NotFoundScanIpBuilder _notFoundScanIpBuilder;
    private readonly UrlAttackDetailBuilder _urlAttackDetailBuilder;
    private readonly ScoredIpBuilder _scoredIpBuilder;

    public LogAnalysisPayloadBuilder(LogAnalysisRuntimeSettings settings)
    {
        _detectionRules = new LogAnalysisDetectionRules(settings);
        _notFoundScanIpBuilder = new NotFoundScanIpBuilder(_detectionRules);
        _urlAttackDetailBuilder = new UrlAttackDetailBuilder(_detectionRules);
        _scoredIpBuilder = new ScoredIpBuilder(_detectionRules);
    }

    internal bool IsExcludedAnalysisIp(string? ip)
        => _detectionRules.IsExcludedAnalysisIp(ip);

    internal NotFoundScanIpItem BuildNotFoundScanIp(string ip, IEnumerable<ParsedLogRow> rows)
        => _notFoundScanIpBuilder.BuildNotFoundScanIp(ip, rows);

    internal CompactLogAnalysisPayload Build(List<ParsedLogRow> rows, CancellationToken cancellationToken, long? totalStaticAssetRequests = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var total = rows.Count;
        var analyzedRows = new List<ParsedLogRow>(Math.Min(rows.Count, 4096));
        var excludedCount = 0;
        var staticAssetCount = 0L;
        var uniqueAnalyzedIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingRefererCount = 0;
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (LogAnalysisPresentationService.IsStaticAssetPath(row.Uri))
            {
                staticAssetCount++;
                continue;
            }

            if (IsExcludedAnalysisIp(row.Ip))
            {
                excludedCount++;
                continue;
            }

            analyzedRows.Add(row);
            if (!string.IsNullOrWhiteSpace(row.Ip))
            {
                uniqueAnalyzedIps.Add(row.Ip.Trim());
            }

            if (LogAnalysisRowRules.IsMissingField(row.Referrer))
            {
                missingRefererCount++;
            }
        }

        var staticAssetRequestCount = totalStaticAssetRequests ?? staticAssetCount;
        var analyzedCount = analyzedRows.Count;
        var excludedPatterns = _detectionRules.AnalysisExcludedIpPatterns.ToArray();

        var ipStats = LogAnalysisAggregationHelpers.KeepTop(
            analyzedRows
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return BuildScoredIp(group.Key, group, analyzedCount);
            }),
            50,
            ScoredIpBuilder.ScoredIpBestFirstComparer.Instance);

        var urlAttackDetails = _urlAttackDetailBuilder.BuildDetails(analyzedRows, 30);
        cancellationToken.ThrowIfCancellationRequested();
        var attackSummary = UrlAttackDetailBuilder.BuildAttackSummary(urlAttackDetails, 10);
        var top404Urls = GetStatusUrlCounts(analyzedRows, "404", 30);
        cancellationToken.ThrowIfCancellationRequested();
        var top404Ips = GetStatusIpCounts(analyzedRows, "404", 30);
        var probeUrls = GetProbeUrls(
            analyzedRows,
            _detectionRules.AdminProbeTokens,
            _detectionRules.BackupProbeTokens,
            _detectionRules.ConfigProbeTokens,
            _detectionRules.ScriptProbeTokens,
            30,
            cancellationToken);
        var notFoundScanIps = _notFoundScanIpBuilder.Build(analyzedRows, 50);
        cancellationToken.ThrowIfCancellationRequested();
        var topUrlAttackCandidates = urlAttackDetails
            .Where(x => x.RecommendedAction is "Block" or "RateLimit")
            .DistinctBy(x => x.Url, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .ToList();
        var boardAttackCandidates = urlAttackDetails
            .Where(x => x.IsBoardUrl && x.RecommendedAction is "Block" or "RateLimit")
            .DistinctBy(x => x.Url, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .ToList();
        var compactScoredIps = ipStats
            .Where(x => x.RecommendedAction is "Block" or "RateLimit" or "Monitor")
            .DistinctBy(x => x.Ip, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => x.SensitiveProbeCount > 0)
            .ThenByDescending(x => x.RecommendedAction == "Block")
            .ThenByDescending(x => x.Score)
            .Take(15)
            .ToList();
        var compactNotFoundScanIps = notFoundScanIps
            .DistinctBy(x => x.Ip, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => x.SensitiveProbeCount > 0)
            .ThenByDescending(x => x.RecommendedAction == "Block")
            .ThenByDescending(x => x.Score)
            .ThenByDescending(x => x.NotFoundCount)
            .Take(15)
            .ToList();
        var compactTop404Urls = top404Urls.Take(15).ToList();
        var compactTop404Ips = top404Ips.Take(15).ToList();
        var compactSuspiciousQueryStrings = GetSuspiciousQueryStrings(analyzedRows, 15, cancellationToken);
        var compactTopUrlAttackCandidates = topUrlAttackCandidates
            .DistinctBy(x => x.Url, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .ToList();
        var compactBoardAttackCandidates = boardAttackCandidates
            .DistinctBy(x => x.Url, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .ToList();

        return new CompactLogAnalysisPayload
        {
            GeneratedUtc = DateTime.UtcNow,
            TotalRequestCount = total,
            AnalyzedRequestCount = analyzedCount,
            ExcludedRequestCount = excludedCount,
            ExcludedStaticAssetRequestCount = staticAssetRequestCount,
            ExcludedIpPatterns = excludedPatterns,
            UniqueIpCount = uniqueAnalyzedIps.Count,
            RefererMissingRatio = analyzedCount == 0 ? 0 : missingRefererCount / (double)analyzedCount,
            AttackSummary = attackSummary,
            UrlAttackDetails = urlAttackDetails,
            ScoredIps = compactScoredIps,
            NotFoundScanIps = compactNotFoundScanIps,
            TopUrlAttackCandidates = compactTopUrlAttackCandidates,
            BoardAttackCandidates = compactBoardAttackCandidates,
            SuspiciousQueryStrings = compactSuspiciousQueryStrings,
            Top404Urls = compactTop404Urls,
            Top404Ips = compactTop404Ips,
            AdminPageProbes = probeUrls.Admin.Take(15).ToList(),
            BackupFileProbes = probeUrls.Backup.Take(15).ToList(),
            ConfigFileProbes = probeUrls.Config.Take(15).ToList(),
            ScriptProbeUrls = probeUrls.Script.Take(15).ToList()
        };
    }

    internal ScoredIpItem BuildScoredIp(string ip, IEnumerable<ParsedLogRow> rows, int totalCount)
        => _scoredIpBuilder.Build(ip, rows, totalCount);

    private static List<LogCountItem> GetStatusUrlCounts(List<ParsedLogRow> rows, string statusCode, int take)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.Equals(row.Status?.Trim(), statusCode, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(row.Uri))
            {
                LogAnalysisAggregationHelpers.IncrementCount(counts, row.Uri.Trim());
            }
        }

        return LogAnalysisAggregationHelpers.KeepTopCounts(counts, take);
    }

    private static List<LogCountItem> GetStatusIpCounts(List<ParsedLogRow> rows, string statusCode, int take)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.Equals(row.Status?.Trim(), statusCode, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(row.Ip))
            {
                LogAnalysisAggregationHelpers.IncrementCount(counts, row.Ip.Trim());
            }
        }

        return LogAnalysisAggregationHelpers.KeepTopCounts(counts, take);
    }

    private sealed record ProbeUrlSummaries(
        List<LogCountItem> Admin,
        List<LogCountItem> Backup,
        List<LogCountItem> Config,
        List<LogCountItem> Script);

    private static ProbeUrlSummaries GetProbeUrls(
        List<ParsedLogRow> rows,
        IReadOnlyList<string> adminTokens,
        IReadOnlyList<string> backupTokens,
        IReadOnlyList<string> configTokens,
        IReadOnlyList<string> scriptTokens,
        int take,
        CancellationToken cancellationToken)
    {
        var adminCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var backupCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var configCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var scriptCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(row.Uri)) continue;

            var uri = row.Uri.Trim();
            if (LogAnalysisRowRules.ContainsAny(uri, adminTokens)) LogAnalysisAggregationHelpers.IncrementCount(adminCounts, uri);
            if (LogAnalysisRowRules.ContainsAny(uri, backupTokens)) LogAnalysisAggregationHelpers.IncrementCount(backupCounts, uri);
            if (LogAnalysisRowRules.ContainsAny(uri, configTokens)) LogAnalysisAggregationHelpers.IncrementCount(configCounts, uri);
            if (LogAnalysisRowRules.ContainsAny(uri, scriptTokens)) LogAnalysisAggregationHelpers.IncrementCount(scriptCounts, uri);
        }

        static List<LogCountItem> ToTopUrls(Dictionary<string, int> counts, int limit)
            => LogAnalysisAggregationHelpers.KeepTopCounts(counts, limit);

        return new ProbeUrlSummaries(
            ToTopUrls(adminCounts, take),
            ToTopUrls(backupCounts, take),
            ToTopUrls(configCounts, take),
            ToTopUrls(scriptCounts, take));
    }

    private sealed class SuspiciousQueryAccumulator(string queryString)
    {
        private readonly HashSet<string> _reasons = new(StringComparer.OrdinalIgnoreCase);
        public string QueryString { get; } = queryString;
        public int Count { get; private set; }

        public void Add(IReadOnlyList<string> reasons)
        {
            Count++;
            _reasons.UnionWith(reasons);
        }

        public SuspiciousQueryItem ToItem() => new(
            QueryString,
            Count,
            _reasons.OrderBy(reason => reason, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static List<SuspiciousQueryItem> GetSuspiciousQueryStrings(List<ParsedLogRow> rows, int take, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, SuspiciousQueryAccumulator>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var match = SuspiciousQueryDetector.Detect(row.Uri);
            if (match is null) continue;

            if (!counts.TryGetValue(match.QueryString, out var accumulator))
            {
                accumulator = new SuspiciousQueryAccumulator(match.QueryString);
                counts.Add(match.QueryString, accumulator);
            }

            accumulator.Add(match.Reasons);
        }

        return LogAnalysisAggregationHelpers.KeepTop(counts.Values, take, SuspiciousQueryBestFirstComparer)
            .Select(accumulator => accumulator.ToItem())
            .ToList();
    }

    internal static DateOnly? GetLogDate(List<ParsedLogRow> rows, CancellationToken cancellationToken = default)
    {
        var dateCounts = new Dictionary<string, (int Count, int FirstSeen)>(StringComparer.OrdinalIgnoreCase);
        var rowIndex = 0;
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(row.Date))
            {
                if (dateCounts.TryGetValue(row.Date, out var existing))
                {
                    dateCounts[row.Date] = (existing.Count + 1, existing.FirstSeen);
                }
                else
                {
                    dateCounts.Add(row.Date, (1, rowIndex));
                }
            }

            rowIndex++;
        }

        string? first = null;
        var bestCount = 0;
        var firstSeen = int.MaxValue;
        foreach (var (date, summary) in dateCounts)
        {
            if (summary.Count < bestCount || summary.Count == bestCount && summary.FirstSeen >= firstSeen) continue;
            first = date;
            bestCount = summary.Count;
            firstSeen = summary.FirstSeen;
        }

        return DateOnly.TryParse(first, out var parsed) ? parsed : null;
    }



}
