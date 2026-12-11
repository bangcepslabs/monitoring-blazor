using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed class NotFoundScanIpBuilder
{
    private readonly LogAnalysisDetectionRules _detectionRules;

    internal NotFoundScanIpBuilder(LogAnalysisDetectionRules detectionRules)
    {
        _detectionRules = detectionRules;
    }

    internal List<NotFoundScanIpItem> Build(List<ParsedLogRow> rows, int take)
    {
        return LogAnalysisAggregationHelpers.KeepTop(
            rows
                .Where(x => string.Equals(x.Status?.Trim(), "404", StringComparison.OrdinalIgnoreCase))
                .Where(x => !string.IsNullOrWhiteSpace(x.Ip))
                .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(group => BuildNotFoundScanIp(group.Key, group))
                .Where(item => item.RecommendedAction is not "Allow"),
            take,
            NotFoundScanIpBestFirstComparer.Instance);
    }

    internal NotFoundScanIpItem BuildNotFoundScanIp(string ip, IEnumerable<ParsedLogRow> rows)
    {
        var notFoundCount = rows.Count();
        var refererMissingCount = 0;
        var adminCount = 0;
        var backupCount = 0;
        var configCount = 0;
        var urlCountByAddress = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var userAgentCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (IsMissingField(row.Referrer))
            {
                refererMissingCount++;
            }

            if (!string.IsNullOrWhiteSpace(row.Uri))
            {
                LogAnalysisAggregationHelpers.IncrementCount(urlCountByAddress, row.Uri.Trim());
            }

            if (!string.IsNullOrWhiteSpace(row.UserAgent) && !string.Equals(row.UserAgent.Trim(), "-", StringComparison.Ordinal))
            {
                LogAnalysisAggregationHelpers.IncrementCount(userAgentCounts, row.UserAgent.Trim());
            }

            if (row.Uri is not null)
            {
                if (ContainsAny(row.Uri, _detectionRules.AdminProbeTokens))
                {
                    adminCount++;
                }

                if (ContainsAny(row.Uri, _detectionRules.BackupProbeTokens))
                {
                    backupCount++;
                }

                if (ContainsAny(row.Uri, _detectionRules.ConfigProbeTokens))
                {
                    configCount++;
                }
            }
        }

        var refererMissingRatio = notFoundCount == 0 ? 0 : refererMissingCount / (double)notFoundCount;
        var urlCounts = LogAnalysisAggregationHelpers.KeepTop(
            urlCountByAddress.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            5,
            LogAnalysisAggregationHelpers.LogCountBestFirstComparer);
        var userAgent = LogAnalysisAggregationHelpers.KeepTop(
            userAgentCounts.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            1,
            LogAnalysisAggregationHelpers.LogCountBestFirstComparer)
            .FirstOrDefault()?.Value ?? string.Empty;
        var sensitiveProbeCount = adminCount + backupCount + configCount;

        var reasons = new List<string>();
        var score = 0;
        if (notFoundCount >= 20)
        {
            score += 25;
            reasons.Add($"404 요청 과다 ({notFoundCount:N0})");
        }
        else if (notFoundCount >= 10)
        {
            score += 15;
            reasons.Add($"404 접근 다수 ({notFoundCount:N0})");
        }
        else if (notFoundCount >= 5)
        {
            score += 8;
            reasons.Add($"404 접근 관찰 ({notFoundCount:N0})");
        }

        if (adminCount > 0)
        {
            score += 10;
            reasons.Add($"관리자 경로 탐색 ({adminCount:N0})");
        }

        if (backupCount > 0)
        {
            score += 10;
            reasons.Add($"백업 파일 탐색 ({backupCount:N0})");
        }

        if (configCount > 0)
        {
            score += 10;
            reasons.Add($"설정 파일 탐색 ({configCount:N0})");
        }

        if (refererMissingRatio >= 0.8 && notFoundCount >= 5)
        {
            score += 10;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }
        else if (refererMissingRatio >= 0.5 && notFoundCount >= 5)
        {
            score += 5;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }

        var recommendedAction =
            sensitiveProbeCount >= 1 ? "Block" :
            notFoundCount >= 20 ? "RateLimit" :
            notFoundCount >= 5 ? "Monitor" :
            "Allow";

        if (recommendedAction is "Block" && score < 60)
        {
            score = 60;
        }
        else if (recommendedAction is "RateLimit" && score < 35)
        {
            score = 35;
        }
        else if (recommendedAction is "Monitor" && score < 15)
        {
            score = 15;
        }

        if (!string.IsNullOrWhiteSpace(userAgent))
        {
            reasons.Add($"User-Agent: {userAgent}");
        }

        return new NotFoundScanIpItem(
            ip,
            notFoundCount,
            urlCounts,
            adminCount > 0,
            backupCount > 0,
            configCount > 0,
            userAgent,
            refererMissingRatio,
            recommendedAction,
            reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            SensitiveProbeCount = sensitiveProbeCount,
            Score = score
        };
    }

    private static bool IsMissingField(string? value)
    {
        return string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "-", StringComparison.Ordinal);
    }

    private static bool ContainsAny(string value, IEnumerable<string> tokens)
    {
        return tokens.Any(token => value.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class NotFoundScanIpBestFirstComparer : IComparer<NotFoundScanIpItem>
    {
        public static NotFoundScanIpBestFirstComparer Instance { get; } = new();

        public int Compare(NotFoundScanIpItem? left, NotFoundScanIpItem? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left is null) return 1;
            if (right is null) return -1;

            var comparison = (right.SensitiveProbeCount > 0).CompareTo(left.SensitiveProbeCount > 0);
            if (comparison != 0) return comparison;

            comparison = (right.RecommendedAction == "Block").CompareTo(left.RecommendedAction == "Block");
            if (comparison != 0) return comparison;

            comparison = right.SensitiveProbeCount.CompareTo(left.SensitiveProbeCount);
            if (comparison != 0) return comparison;

            comparison = right.NotFoundCount.CompareTo(left.NotFoundCount);
            return comparison != 0
                ? comparison
                : StringComparer.OrdinalIgnoreCase.Compare(left.Ip, right.Ip);
        }
    }
}
