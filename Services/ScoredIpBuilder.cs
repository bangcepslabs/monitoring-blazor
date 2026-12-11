using System.Globalization;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed class ScoredIpBuilder
{
    private static readonly string[] LogTimestampFormats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF"];
    private readonly LogAnalysisDetectionRules _detectionRules;

    internal ScoredIpBuilder(LogAnalysisDetectionRules detectionRules)
    {
        _detectionRules = detectionRules;
    }
    internal ScoredIpItem Build(string ip, IEnumerable<ParsedLogRow> rows, int totalCount)
    {
        var requestCount = 0;
        var refererMissingCount = 0;
        var errorCount = 0;
        var suspiciousQueryCount = 0;
        var http200RefererMissingCount = 0;
        var adminProbeCount = 0;
        var adminProbeErrorCount = 0;
        var backupProbeCount = 0;
        var configProbeCount = 0;
        var scriptProbeCount = 0;
        var suspiciousUserAgentCount = 0;
        var botMatch = 0;
        var http200Count = 0;
        var board200Count = 0;
        var nextUrlOrder = 0;
        var nextHttp200UrlOrder = 0;
        var nextBoard200UrlOrder = 0;
        var nextUserAgentOrder = 0;
        var urlCounts = new Dictionary<string, MutableLogCount>(StringComparer.OrdinalIgnoreCase);
        var http200UrlCounts = new Dictionary<string, MutableLogCount>(StringComparer.OrdinalIgnoreCase);
        var board200UrlCounts = new Dictionary<string, MutableLogCount>(StringComparer.OrdinalIgnoreCase);
        var uaCounts = new Dictionary<string, MutableLogCount>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            requestCount++;
            if (!string.IsNullOrWhiteSpace(row.Uri))
            {
                IncrementCount(urlCounts, row.Uri.Trim(), ref nextUrlOrder);
            }

            var hasUserAgent = !string.IsNullOrWhiteSpace(row.UserAgent) &&
                !string.Equals(row.UserAgent.Trim(), "-", StringComparison.Ordinal);
            if (hasUserAgent)
            {
                IncrementCount(uaCounts, row.UserAgent!.Trim(), ref nextUserAgentOrder);
            }

            var refererMissing = LogAnalysisRowRules.IsMissingField(row.Referrer);
            if (refererMissing)
            {
                refererMissingCount++;
            }

            if (LogAnalysisRowRules.IsErrorStatus(row.Status))
            {
                errorCount++;
            }

            if (SuspiciousQueryDetector.Detect(row.Uri) is not null)
            {
                suspiciousQueryCount++;
            }

            var isHttp200 = string.Equals(row.Status?.Trim(), "200", StringComparison.OrdinalIgnoreCase);
            if (isHttp200)
            {
                http200Count++;
                if (!string.IsNullOrWhiteSpace(row.Uri))
                {
                    var normalizedUri = row.Uri.Trim();
                    IncrementCount(http200UrlCounts, normalizedUri, ref nextHttp200UrlOrder);
                    if (LogAnalysisRowRules.IsBoardUrl(row.Uri))
                    {
                        board200Count++;
                        IncrementCount(board200UrlCounts, normalizedUri, ref nextBoard200UrlOrder);
                    }
                }

                if (refererMissing)
                {
                    http200RefererMissingCount++;
                }
            }

            if (row.Uri is not null)
            {
                if (LogAnalysisRowRules.ContainsAny(row.Uri, _detectionRules.AdminProbeTokens))
                {
                    adminProbeCount++;
                    if (LogAnalysisRowRules.IsErrorStatus(row.Status))
                    {
                        adminProbeErrorCount++;
                    }
                }

                if (LogAnalysisRowRules.ContainsAny(row.Uri, _detectionRules.BackupProbeTokens))
                {
                    backupProbeCount++;
                }

                if (LogAnalysisRowRules.ContainsAny(row.Uri, _detectionRules.ConfigProbeTokens))
                {
                    configProbeCount++;
                }

                if (LogAnalysisRowRules.ContainsAny(row.Uri, _detectionRules.ScriptProbeTokens))
                {
                    scriptProbeCount++;
                }
            }

            if (LogAnalysisBotClassifier.IsSuspicious(row.UserAgent))
            {
                suspiciousUserAgentCount++;
            }

            if (LogAnalysisBotClassifier.Classify(row.UserAgent) is not null)
            {
                botMatch++;
            }
        }

        var topUrls = LogAnalysisAggregationHelpers.KeepTop(urlCounts.Values, 5, MutableLogCountBestFirstComparer.Instance);
        var topHttp200Urls = LogAnalysisAggregationHelpers.KeepTop(http200UrlCounts.Values, 1, MutableLogCountBestFirstComparer.Instance);
        var topBoard200Urls = LogAnalysisAggregationHelpers.KeepTop(board200UrlCounts.Values, 1, MutableLogCountBestFirstComparer.Instance);
        var topUserAgents = LogAnalysisAggregationHelpers.KeepTop(uaCounts.Values, 5, MutableLogCountBestFirstComparer.Instance);
        var repeatUrlCount = topUrls.FirstOrDefault()?.Count ?? 0;
        var http200RepeatUrlCount = topHttp200Urls.FirstOrDefault()?.Count ?? 0;
        var repeatUaCount = topUserAgents.FirstOrDefault()?.Count ?? 0;
        var topUrl = topUrls.FirstOrDefault();
        var topUrlValue = topUrl?.Value ?? string.Empty;
        var topUrlCount = topUrl?.Count ?? 0;
        var top200Url = topHttp200Urls.FirstOrDefault();
        var top200UrlValue = top200Url?.Value ?? string.Empty;
        var top200UrlCount = top200Url?.Count ?? 0;
        var topBoardUrl = topBoard200Urls.FirstOrDefault();
        var topBoardUrlValue = topBoardUrl?.Value ?? string.Empty;
        var topBoardUrlCount = topBoardUrl?.Count ?? 0;
        var dominantUrlRatio = requestCount == 0 ? 0 : topUrlCount / (double)requestCount;
        var boardUrlRatio = requestCount == 0 ? 0 : board200Count / (double)requestCount;
        var sensitiveProbeCount = adminProbeCount + backupProbeCount + configProbeCount + scriptProbeCount;
        var refererMissingRatio = requestCount == 0 ? 0 : refererMissingCount / (double)requestCount;
        var dominantUrlTimestamps = new List<DateTime>();
        var dominantUrlUserAgents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(topUrlValue))
        {
            foreach (var row in rows)
            {
                if (!string.Equals(row.Uri?.Trim(), topUrlValue, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (TryGetLogTimestamp(row) is { } timestamp)
                {
                    dominantUrlTimestamps.Add(timestamp);
                }

                if (!string.IsNullOrWhiteSpace(row.UserAgent) && !string.Equals(row.UserAgent.Trim(), "-", StringComparison.Ordinal))
                {
                    dominantUrlUserAgents.Add(row.UserAgent.Trim());
                }
            }
        }

        var (peakSameUrlRequestsPerFiveMinutes, peakSameUrlRequestsPerFifteenMinutes) =
            GetPeakRequestCountsWithinWindows(dominantUrlTimestamps);
        var userAgentRotationCount = dominantUrlUserAgents.Count;

        var isBot = botMatch > 0;
        var riskResult = IpRiskScoringService.Evaluate(new IpRiskScoreEvidence
        {
            TotalRequestCount = totalCount,
            RequestCount = requestCount,
            RefererMissingCount = refererMissingCount,
            ErrorCount = errorCount,
            SuspiciousQueryCount = suspiciousQueryCount,
            IsBot = isBot,
            AdminProbeCount = adminProbeCount,
            AdminProbeErrorCount = adminProbeErrorCount,
            BackupProbeCount = backupProbeCount,
            ConfigProbeCount = configProbeCount,
            ScriptProbeCount = scriptProbeCount,
            Http200Count = http200Count,
            Http200RefererMissingCount = http200RefererMissingCount,
            SuspiciousUserAgentCount = suspiciousUserAgentCount,
            RepeatUrlCount = repeatUrlCount,
            PeakSameUrlRequestsPerFiveMinutes = peakSameUrlRequestsPerFiveMinutes,
            PeakSameUrlRequestsPerFifteenMinutes = peakSameUrlRequestsPerFifteenMinutes,
            UserAgentRotationCount = userAgentRotationCount,
            Http200RepeatUrlCount = http200RepeatUrlCount,
            Board200Count = board200Count,
            BoardUrlRatio = boardUrlRatio,
            TopBoardUrlCount = topBoardUrlCount,
            DominantUrlRatio = dominantUrlRatio,
            RepeatUserAgentCount = repeatUaCount,
            TopUrl = topUrlValue,
            Top200Url = top200UrlValue,
            TopBoardUrl = topBoardUrlValue,
            TopUserAgent = topUserAgents.FirstOrDefault()?.Value ?? string.Empty
        });
        return new ScoredIpItem(
            ip,
            requestCount,
            riskResult.Score,
            riskResult.Reasons,
            topUrlValue,
            topUrlCount,
            refererMissingRatio,
            errorCount,
            suspiciousQueryCount,
            uaCounts.Count,
            isBot,
            riskResult.RecommendedAction,
            topUrls.Select(x => new LogCountItem(x.Value, x.Count)).ToList(),
            topUserAgents.Select(x => new LogCountItem(x.Value, x.Count)).ToList())
        {
            RefererMissingRatio = refererMissingRatio,
            Http200Count = http200Count,
            Top200Url = top200UrlValue,
            Top200UrlCount = top200UrlCount,
            DominantUrl = topUrlValue,
            BoardAccessCount = board200Count,
            NoReferer200Count = http200RefererMissingCount,
            DominantUrlRatio = dominantUrlRatio,
            AdminProbeCount = adminProbeCount,
            BackupProbeCount = backupProbeCount,
            ConfigProbeCount = configProbeCount,
            ScriptProbeCount = scriptProbeCount,
            SensitiveProbeCount = sensitiveProbeCount,
            PeakSameUrlRequestsPerFiveMinutes = peakSameUrlRequestsPerFiveMinutes,
            PeakSameUrlRequestsPerFifteenMinutes = peakSameUrlRequestsPerFifteenMinutes,
            UserAgentRotationCount = userAgentRotationCount
        };
    }

    private static (int FiveMinutes, int FifteenMinutes) GetPeakRequestCountsWithinWindows(IEnumerable<DateTime> timestamps)
    {
        var orderedTimestamps = timestamps
            .OrderBy(timestamp => timestamp)
            .ToList();

        var startFiveMinutes = 0;
        var startFifteenMinutes = 0;
        var peakFiveMinutes = 0;
        var peakFifteenMinutes = 0;
        var fiveMinuteWindow = TimeSpan.FromMinutes(5);
        var fifteenMinuteWindow = TimeSpan.FromMinutes(15);
        for (var end = 0; end < orderedTimestamps.Count; end++)
        {
            while (orderedTimestamps[end] - orderedTimestamps[startFiveMinutes] > fiveMinuteWindow)
            {
                startFiveMinutes++;
            }

            while (orderedTimestamps[end] - orderedTimestamps[startFifteenMinutes] > fifteenMinuteWindow)
            {
                startFifteenMinutes++;
            }

            peakFiveMinutes = Math.Max(peakFiveMinutes, end - startFiveMinutes + 1);
            peakFifteenMinutes = Math.Max(peakFifteenMinutes, end - startFifteenMinutes + 1);
        }

        return (peakFiveMinutes, peakFifteenMinutes);
    }

    private static DateTime? TryGetLogTimestamp(ParsedLogRow row)
    {
        var value = $"{row.Date?.Trim()} {row.Time?.Trim()}";
        return DateTime.TryParseExact(value, LogTimestampFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp)
            ? timestamp
            : null;
    }

    private static void IncrementCount(Dictionary<string, MutableLogCount> counts, string value, ref int nextOrder)
    {
        if (counts.TryGetValue(value, out var existing))
        {
            existing.Count++;
            return;
        }

        counts.Add(value, new MutableLogCount(value, nextOrder++));
    }

    private sealed class MutableLogCount(string value, int firstSeenOrder)
    {
        public string Value { get; } = value;
        public int Count { get; set; } = 1;
        public int FirstSeenOrder { get; } = firstSeenOrder;
    }

    private sealed class MutableLogCountBestFirstComparer : IComparer<MutableLogCount>
    {
        public static MutableLogCountBestFirstComparer Instance { get; } = new();

        public int Compare(MutableLogCount? left, MutableLogCount? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left is null) return 1;
            if (right is null) return -1;

            var comparison = right.Count.CompareTo(left.Count);
            return comparison != 0
                ? comparison
                : left.FirstSeenOrder.CompareTo(right.FirstSeenOrder);
        }
    }

    internal sealed class ScoredIpBestFirstComparer : IComparer<ScoredIpItem>
    {
        public static ScoredIpBestFirstComparer Instance { get; } = new();

        public int Compare(ScoredIpItem? left, ScoredIpItem? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left is null) return 1;
            if (right is null) return -1;

            var comparison = right.Score.CompareTo(left.Score);
            if (comparison != 0) return comparison;

            comparison = right.RequestCount.CompareTo(left.RequestCount);
            return comparison != 0
                ? comparison
                : StringComparer.OrdinalIgnoreCase.Compare(left.Ip, right.Ip);
        }
    }
}
