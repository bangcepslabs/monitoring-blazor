using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed class LogAnalysisPayloadBuilder
{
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
        var adminPageProbes = GetProbeUrls(analyzedRows, _detectionRules.AdminProbeTokens.ToArray(), 30);
        var backupFileProbes = GetProbeUrls(analyzedRows, _detectionRules.BackupProbeTokens.ToArray(), 30);
        var configFileProbes = GetProbeUrls(analyzedRows, _detectionRules.ConfigProbeTokens.ToArray(), 30);
        var scriptProbeUrls = GetProbeUrls(analyzedRows, _detectionRules.ScriptProbeTokens.ToArray(), 30);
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
        var compactSuspiciousQueryStrings = GetSuspiciousQueryStrings(analyzedRows, 15);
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
            AdminPageProbes = adminPageProbes.Take(15).ToList(),
            BackupFileProbes = backupFileProbes.Take(15).ToList(),
            ConfigFileProbes = configFileProbes.Take(15).ToList(),
            ScriptProbeUrls = scriptProbeUrls.Take(15).ToList()
        };
    }

    internal ScoredIpItem BuildScoredIp(string ip, IEnumerable<ParsedLogRow> rows, int totalCount)
        => _scoredIpBuilder.Build(ip, rows, totalCount);

    private static List<IpRepeatItem> BuildIpRepeats(List<ParsedLogRow> rows, Func<ParsedLogRow, string> selector, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var values = g
                    .Select(selector)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value.Trim())
                    .GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
                    .Select(valueGroup => new LogCountItem(valueGroup.Key, valueGroup.Count()))
                    .OrderByDescending(x => x.Count)
                    .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToList();

                return new IpRepeatItem(g.Key, values);
            })
            .Where(x => x.Repeats.Count > 0)
            .OrderByDescending(x => x.TotalCount)
            .ThenBy(x => x.Ip, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<IpUrlStatusRepeatItem> BuildIpUrlStatusRepeats(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var repeats = g
                    .Where(x => !string.IsNullOrWhiteSpace(x.Uri) || !string.IsNullOrWhiteSpace(x.Status))
                    .GroupBy(x => new
                    {
                        Uri = (x.Uri ?? string.Empty).Trim(),
                        Status = (x.Status ?? string.Empty).Trim()
                    })
                    .Select(pair => new LogCountItem($"{pair.Key.Uri} | {pair.Key.Status}", pair.Count()))
                    .OrderByDescending(x => x.Count)
                    .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToList();

                return new IpUrlStatusRepeatItem(g.Key, repeats);
            })
            .Where(x => x.Repeats.Count > 0)
            .OrderByDescending(x => x.TotalCount)
            .ThenBy(x => x.Ip, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetStatusIpUrlRepeats(List<ParsedLogRow> rows, string statusCode, int take)
    {
        return rows
            .Where(x => string.Equals(x.Status?.Trim(), statusCode, StringComparison.OrdinalIgnoreCase))
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip) && !string.IsNullOrWhiteSpace(x.Uri))
            .Select(x => new { Key = $"{x.Ip.Trim()} | {x.Uri.Trim()}", Value = x })
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .Where(x => x.Count >= 3)
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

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

        return LogAnalysisAggregationHelpers.KeepTop(
            counts.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            take,
            LogAnalysisAggregationHelpers.LogCountBestFirstComparer);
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

        return LogAnalysisAggregationHelpers.KeepTop(
            counts.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            take,
            LogAnalysisAggregationHelpers.LogCountBestFirstComparer);
    }

    private static List<LogCountItem> GetRepeatedUrlAccess(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Uri))
            .GroupBy(x => x.Uri.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .Where(x => x.Count >= 5)
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetRepeatedIpUrlAccess(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip) && !string.IsNullOrWhiteSpace(x.Uri))
            .Select(x => new { Key = $"{x.Ip.Trim()} | {x.Uri.Trim()}", Value = x })
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .Where(x => x.Count >= 3)
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetNoRefererIps(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Ip = g.Key,
                Count = g.Count(),
                NoRefererCount = g.Count(x => LogAnalysisRowRules.IsMissingField(x.Referrer))
            })
            .Where(x => x.Count >= 5 && x.NoRefererCount > 0)
            .Select(x => new LogCountItem(x.Ip, x.NoRefererCount))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetStatusNoRefererIps(List<ParsedLogRow> rows, string statusCode, int take)
    {
        return rows
            .Where(x => string.Equals(x.Status?.Trim(), statusCode, StringComparison.OrdinalIgnoreCase))
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count(x => LogAnalysisRowRules.IsMissingField(x.Referrer))))
            .Where(x => x.Count > 0)
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetHighFrequencyIps(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .Where(x => x.Count >= 50)
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetBoardAccessIpCounts(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => string.Equals(x.Status?.Trim(), "200", StringComparison.OrdinalIgnoreCase))
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip) && LogAnalysisRowRules.IsBoardUrl(x.Uri))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .Where(x => x.Count >= 5)
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetTopErrorUrls(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Uri) && LogAnalysisRowRules.IsErrorStatus(x.Status))
            .GroupBy(x => x.Uri.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetProbeUrls(List<ParsedLogRow> rows, string[] tokens, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Uri))
            .Select(x => x.Uri.Trim())
            .Where(uri => LogAnalysisRowRules.ContainsAny(uri, tokens))
            .GroupBy(uri => uri, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetStatusCodeCounts(List<ParsedLogRow> rows)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Status))
            .Select(x => x.Status.Trim())
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<LogCountItem> GetTopUrlsAnalysis(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Uri) && !LogAnalysisPresentationService.IsStaticAssetPath(x.Uri))
            .Select(x => x.Uri.Trim())
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetTopUserAgents(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.UserAgent) && !string.Equals(x.UserAgent.Trim(), "-", StringComparison.Ordinal))
            .Select(x => x.UserAgent.Trim())
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<LogCountItem> GetTopReferers(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !LogAnalysisRowRules.IsMissingField(x.Referrer))
            .Select(x => x.Referrer.Trim())
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static int GetMissingRefererCount(List<ParsedLogRow> rows)
    {
        return rows.Count(x => LogAnalysisRowRules.IsMissingField(x.Referrer));
    }

    private static List<ErrorIpItem> GetErrorIps(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ErrorIpItem(
                g.Key,
                g.Count(x => string.Equals(x.Status, "403", StringComparison.OrdinalIgnoreCase)),
                g.Count(x => string.Equals(x.Status, "404", StringComparison.OrdinalIgnoreCase)),
                g.Count(x => string.Equals(x.Status, "500", StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.ErrorCount > 0)
            .OrderByDescending(x => x.ErrorCount)
            .ThenBy(x => x.Ip, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static List<SuspiciousQueryItem> GetSuspiciousQueryStrings(List<ParsedLogRow> rows, int take)
    {
        var suspiciousEntries = rows
            .Select(row => SuspiciousQueryDetector.Detect(row.Uri))
            .Where(x => x is not null)
            .Select(x => x!)
            .GroupBy(x => x.QueryString, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SuspiciousQueryItem(
                g.Key,
                g.Count(),
                g.SelectMany(x => x.Reasons).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.QueryString, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();

        return suspiciousEntries;
    }

    private static BotSummary GetBotSummary(List<ParsedLogRow> rows, int take)
    {
        var matches = rows
            .Select(row => LogAnalysisBotClassifier.Classify(row.UserAgent))
            .Where(match => match is not null)
            .Select(match => match!)
            .ToList();

        var breakdown = matches
            .GroupBy(x => new { x.Name, x.Category })
            .Select(g => new BotItem(g.Key.Name, g.Key.Category, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();

        return new BotSummary(
            matches.Count(x => string.Equals(x.Category, "search-engine", StringComparison.OrdinalIgnoreCase)),
            matches.Count(x => string.Equals(x.Category, "ai", StringComparison.OrdinalIgnoreCase)),
            matches.Count(x => string.Equals(x.Category, "crawler", StringComparison.OrdinalIgnoreCase)),
            breakdown);
    }

    internal static DateOnly? GetLogDate(List<ParsedLogRow> rows)
    {
        var dates = rows
            .Select(x => x.Date)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToList();

        if (dates.Count == 0)
        {
            return null;
        }

        var first = dates
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

        if (first is null)
        {
            return null;
        }

        if (DateOnly.TryParse(first, out var parsed))
        {
            return parsed;
        }

        return null;
    }



}
