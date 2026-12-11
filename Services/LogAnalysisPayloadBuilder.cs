using System.Globalization;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed class LogAnalysisPayloadBuilder
{
    private static readonly string[] LogTimestampFormats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF"];
    private readonly LogAnalysisDetectionRules _detectionRules;
    private readonly NotFoundScanIpBuilder _notFoundScanIpBuilder;
    private readonly UrlAttackDetailBuilder _urlAttackDetailBuilder;

    public LogAnalysisPayloadBuilder(LogAnalysisRuntimeSettings settings)
    {
        _detectionRules = new LogAnalysisDetectionRules(settings);
        _notFoundScanIpBuilder = new NotFoundScanIpBuilder(_detectionRules);
        _urlAttackDetailBuilder = new UrlAttackDetailBuilder(_detectionRules);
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

            if (IsMissingField(row.Referrer))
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
            ScoredIpBestFirstComparer.Instance);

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
    {
        var requestCount = rows.Count();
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

            var refererMissing = IsMissingField(row.Referrer);
            if (refererMissing)
            {
                refererMissingCount++;
            }

            if (IsErrorStatus(row.Status))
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
                    if (IsBoardUrl(row.Uri))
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
                if (ContainsAny(row.Uri, _detectionRules.AdminProbeTokens))
                {
                    adminProbeCount++;
                    if (IsErrorStatus(row.Status))
                    {
                        adminProbeErrorCount++;
                    }
                }

                if (ContainsAny(row.Uri, _detectionRules.BackupProbeTokens))
                {
                    backupProbeCount++;
                }

                if (ContainsAny(row.Uri, _detectionRules.ConfigProbeTokens))
                {
                    configProbeCount++;
                }

                if (ContainsAny(row.Uri, _detectionRules.ScriptProbeTokens))
                {
                    scriptProbeCount++;
                }
            }

            if (IsSuspiciousUserAgent(row.UserAgent))
            {
                suspiciousUserAgentCount++;
            }

            if (ClassifyBot(row.UserAgent) is not null)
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

        var reasons = new List<string>();
        var score = 0;

        // 민감 경로 탐색은 단순 트래픽 양보다 우선해 차단 후보에 반영한다.
        if (configProbeCount > 0)
        {
            score += 70;
            reasons.Add($"설정 파일 접근 시도 ({configProbeCount:N0})");
        }

        if (backupProbeCount > 0)
        {
            score += 60;
            reasons.Add($"백업 파일 접근 시도 ({backupProbeCount:N0})");
        }

        if (scriptProbeCount > 0)
        {
            score += 55;
            reasons.Add($"스크립트/관리 도구 탐색 ({scriptProbeCount:N0})");
        }

        if (adminProbeCount > 0)
        {
            score += adminProbeCount >= 2 || adminProbeErrorCount > 0 ? 45 : 25;
            reasons.Add($"관리자 경로 접근 시도 ({adminProbeCount:N0})");
        }

        var requestRatio = totalCount == 0 ? 0 : requestCount / (double)totalCount;
        if (requestCount >= 100)
        {
            score += 25;
            reasons.Add($"요청 수 과다 ({requestCount:N0})");
        }
        else if (requestCount >= 50)
        {
            score += 15;
            reasons.Add($"요청 수 증가 ({requestCount:N0})");
        }

        var refererMissingRatio = requestCount == 0 ? 0 : refererMissingCount / (double)requestCount;
        if (refererMissingRatio >= 0.8 && requestCount >= 20)
        {
            score += 15;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }
        else if (refererMissingRatio >= 0.5 && requestCount >= 10)
        {
            score += 8;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }

        var dominantUrlRows = string.IsNullOrWhiteSpace(topUrlValue)
            ? []
            : rows.Where(x => string.Equals(x.Uri?.Trim(), topUrlValue, StringComparison.OrdinalIgnoreCase)).ToList();
        var (peakSameUrlRequestsPerFiveMinutes, peakSameUrlRequestsPerFifteenMinutes) =
            GetPeakRequestCountsWithinWindows(dominantUrlRows);
        var userAgentRotationCount = dominantUrlRows
            .Where(x => !string.IsNullOrWhiteSpace(x.UserAgent) && !string.Equals(x.UserAgent.Trim(), "-", StringComparison.Ordinal))
            .Select(x => x.UserAgent.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        if (peakSameUrlRequestsPerFifteenMinutes >= 60)
        {
            score += 35;
            reasons.Add($"지속 동일 URL 반복 (15분 내 {peakSameUrlRequestsPerFifteenMinutes:N0}회, {topUrlValue})");
        }
        else if (peakSameUrlRequestsPerFiveMinutes >= 25)
        {
            score += 25;
            reasons.Add($"동일 URL 고빈도 반복 (5분 내 {peakSameUrlRequestsPerFiveMinutes:N0}회, {topUrlValue})");
        }
        else if (peakSameUrlRequestsPerFiveMinutes >= 10)
        {
            score += 8;
            reasons.Add($"동일 URL 반복 관찰 (5분 내 {peakSameUrlRequestsPerFiveMinutes:N0}회, {topUrlValue})");
        }
        else if (repeatUrlCount >= 20)
        {
            score += 8;
            reasons.Add($"동일 URL 누적 반복 ({topUrlValue} x{repeatUrlCount:N0})");
        }

        if (userAgentRotationCount >= 3 && repeatUrlCount >= 10)
        {
            score += 25;
            reasons.Add($"동일 URL에서 User-Agent 변경 반복 ({userAgentRotationCount:N0}종)");
        }

        if (suspiciousUserAgentCount >= 3 && requestCount >= 10)
        {
            score += 20;
            reasons.Add($"자동화/변조 의심 User-Agent 반복 ({suspiciousUserAgentCount:N0}건)");
        }

        if (http200RepeatUrlCount >= 20 && peakSameUrlRequestsPerFiveMinutes >= 10)
        {
            score += 20;
            reasons.Add($"HTTP 200 단기 반복 호출 ({top200UrlValue} x{http200RepeatUrlCount:N0})");
        }

        if (board200Count >= 20 && (boardUrlRatio >= 0.5 || topBoardUrlCount >= 10))
        {
            score += 30;
            reasons.Add($"게시판 URL 집중 접근 ({topBoardUrlValue} x{topBoardUrlCount}, {boardUrlRatio:P0})");
        }
        else if (board200Count >= 10)
        {
            score += 15;
            reasons.Add($"게시판 URL 접근 다수 ({board200Count:N0})");
        }

        if (http200RefererMissingCount >= 20)
        {
            var http200NoRefererRatio = http200Count == 0 ? 0 : http200RefererMissingCount / (double)http200Count;
            score += 20;
            reasons.Add($"Referer 없는 200 요청 다수 ({http200RefererMissingCount:N0}, {http200NoRefererRatio:P0})");
        }
        else if (http200RefererMissingCount >= 10)
        {
            score += 10;
            reasons.Add($"Referer 없는 200 요청 다수 ({http200RefererMissingCount:N0})");
        }

        if (dominantUrlRatio >= 0.7 && requestCount >= 20)
        {
            score += 20;
            reasons.Add($"전체 요청 중 특정 URL 비율 높음 ({topUrlValue}, {dominantUrlRatio:P0})");
        }

        if (errorCount >= 20)
        {
            score += 20;
            reasons.Add($"4xx/5xx 오류 다수 ({errorCount:N0})");
        }
        else if (errorCount >= 10)
        {
            score += 10;
            reasons.Add($"4xx/5xx 오류 다수 ({errorCount:N0})");
        }

        if (suspiciousQueryCount >= 10)
        {
            score += 20;
            reasons.Add($"의심 QueryString 포함 ({suspiciousQueryCount:N0})");
        }
        else if (suspiciousQueryCount >= 3)
        {
            score += 10;
            reasons.Add($"의심 QueryString 포함 ({suspiciousQueryCount:N0})");
        }

        if (requestRatio >= 0.2 && requestCount >= 20)
        {
            score += 5;
            reasons.Add($"전체 트래픽 비중 높음 ({requestRatio:P0})");
        }

        if (repeatUaCount >= 10)
        {
            score += 5;
            reasons.Add($"동일 User-Agent 반복 ({topUserAgents[0].Value} x{repeatUaCount})");
        }

        var isBot = botMatch > 0;

        var recommendedAction = IpRecommendedActionService.Recommend(new IpRiskEvidence(
            score,
            requestCount,
            refererMissingRatio,
            errorCount,
            suspiciousQueryCount,
            isBot,
            adminProbeCount,
            adminProbeErrorCount,
            backupProbeCount,
            configProbeCount,
            scriptProbeCount));
        if (board200Count >= 20 && (boardUrlRatio >= 0.5 || dominantUrlRatio >= 0.7))
        {
            recommendedAction = score >= 80 ? "Block" : "RateLimit";
        }
        else if (http200RepeatUrlCount >= 20 && dominantUrlRatio >= 0.7)
        {
            recommendedAction = score >= 80 ? "Block" : "RateLimit";
        }

        var hasSensitiveProbeEvidence = configProbeCount > 0 || backupProbeCount > 0 || scriptProbeCount > 0 || adminProbeCount >= 2 || adminProbeErrorCount > 0;
        var hasSustainedBlockEvidence = peakSameUrlRequestsPerFifteenMinutes >= 60 &&
            (userAgentRotationCount >= 3 || refererMissingRatio >= 0.9 || suspiciousQueryCount >= 3);
        var hasUserAgentEvasionEvidence = userAgentRotationCount >= 3 && peakSameUrlRequestsPerFiveMinutes >= 25;
        var hasSuspiciousUserAgentEvidence = suspiciousUserAgentCount >= 3 &&
            peakSameUrlRequestsPerFiveMinutes >= 15 &&
            refererMissingRatio >= 0.8;
        var hasSuspiciousQueryBlockEvidence = suspiciousQueryCount >= 10;

        if (hasSensitiveProbeEvidence || hasSustainedBlockEvidence || hasUserAgentEvasionEvidence || hasSuspiciousUserAgentEvidence || hasSuspiciousQueryBlockEvidence)
        {
            recommendedAction = "Block";
        }
        else if (adminProbeCount > 0 || sensitiveProbeCount > 0)
        {
            recommendedAction = "RateLimit";
        }

        // 누적 요청 수, Referer 없음, 장기 반복은 단독으로 즉시 차단 근거가 아니다.
        if (recommendedAction == "Block" && !hasSensitiveProbeEvidence && !hasSustainedBlockEvidence && !hasUserAgentEvasionEvidence && !hasSuspiciousUserAgentEvidence && !hasSuspiciousQueryBlockEvidence)
        {
            recommendedAction = score >= 50 ? "RateLimit" : "Monitor";
        }

        if (score == 0 && requestCount > 0)
        {
            score = Math.Min(5, requestCount);
            reasons.Add("기본 관찰 대상");
            recommendedAction = "Allow";
        }

        return new ScoredIpItem(
            ip,
            requestCount,
            score,
            reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            topUrlValue,
            topUrlCount,
            refererMissingRatio,
            errorCount,
            suspiciousQueryCount,
            uaCounts.Count,
            isBot,
            recommendedAction,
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

    private static (int FiveMinutes, int FifteenMinutes) GetPeakRequestCountsWithinWindows(IEnumerable<ParsedLogRow> rows)
    {
        var timestamps = rows
            .Select(TryGetLogTimestamp)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .OrderBy(x => x)
            .ToList();

        var startFiveMinutes = 0;
        var startFifteenMinutes = 0;
        var peakFiveMinutes = 0;
        var peakFifteenMinutes = 0;
        var fiveMinuteWindow = TimeSpan.FromMinutes(5);
        var fifteenMinuteWindow = TimeSpan.FromMinutes(15);
        for (var end = 0; end < timestamps.Count; end++)
        {
            while (timestamps[end] - timestamps[startFiveMinutes] > fiveMinuteWindow)
            {
                startFiveMinutes++;
            }

            while (timestamps[end] - timestamps[startFifteenMinutes] > fifteenMinuteWindow)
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

    private sealed class ScoredIpBestFirstComparer : IComparer<ScoredIpItem>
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
                NoRefererCount = g.Count(x => IsMissingField(x.Referrer))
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
            .Select(g => new LogCountItem(g.Key, g.Count(x => IsMissingField(x.Referrer))))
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
            .Where(x => !string.IsNullOrWhiteSpace(x.Ip) && IsBoardUrl(x.Uri))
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
            .Where(x => !string.IsNullOrWhiteSpace(x.Uri) && IsErrorStatus(x.Status))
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
            .Where(uri => ContainsAny(uri, tokens))
            .GroupBy(uri => uri, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static bool ContainsAny(string value, IEnumerable<string> tokens)
    {
        return tokens.Any(token => value.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsBoardUrl(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        return uri.Contains("/board/", StringComparison.OrdinalIgnoreCase)
            || uri.Contains("/Board/", StringComparison.OrdinalIgnoreCase)
            || (uri.Contains("inform.aspx", StringComparison.OrdinalIgnoreCase) && uri.Contains("board", StringComparison.OrdinalIgnoreCase));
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
            .Where(x => !IsMissingField(x.Referrer))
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
        return rows.Count(x => IsMissingField(x.Referrer));
    }

    private static bool IsErrorStatus(string? value)
    {
        if (!int.TryParse(value, out var status))
        {
            return false;
        }

        return status is >= 400 and <= 599;
    }

    private static bool IsSuspiciousUserAgent(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent) || userAgent.Trim() == "-")
        {
            return false;
        }

        var value = userAgent.Trim();
        return value.Length < 12 ||
            System.Text.RegularExpressions.Regex.IsMatch(
                value,
                @"(?i)(sqlmap|nikto|nmap|masscan|zgrab|whatweb|acunetix|nessus|wpscan|gobuster|dirbuster|python-requests|python-urllib|curl/|wget/|go-http-client|java/|libwww-perl|scrapy)");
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
            .Select(row => ClassifyBot(row.UserAgent))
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

    private static BotMatch? ClassifyBot(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent) || userAgent == "-")
        {
            return null;
        }

        var ua = userAgent.Trim();
        foreach (var candidate in BotCandidates)
        {
            if (ua.Contains(candidate.Pattern, StringComparison.OrdinalIgnoreCase))
            {
                return new BotMatch(candidate.Name, candidate.Category);
            }
        }

        return null;
    }

    private static bool IsMissingField(string? value)
    {
        return string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "-", StringComparison.Ordinal);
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


    private static readonly (string Pattern, string Name, string Category)[] BotCandidates =
    [
        ("googlebot", "Googlebot", "search-engine"),
        ("bingbot", "Bingbot", "search-engine"),
        ("yandexbot", "YandexBot", "search-engine"),
        ("baiduspider", "BaiduSpider", "search-engine"),
        ("duckduckbot", "DuckDuckBot", "search-engine"),
        ("slurp", "Yahoo Slurp", "search-engine"),
        ("naverbot", "NaverBot", "search-engine"),
        ("yeti", "Naver Yeti", "search-engine"),
        ("daum", "Daum", "search-engine"),
        ("gptbot", "GPTBot", "ai"),
        ("chatgpt-user", "ChatGPT-User", "ai"),
        ("claude", "Claude", "ai"),
        ("perplexitybot", "PerplexityBot", "ai"),
        ("bytespider", "Bytespider", "ai"),
        ("ccbot", "CCBot", "ai"),
        ("anthropic-ai", "Anthropic-AI", "ai"),
        ("applebot", "Applebot", "crawler"),
        ("facebookexternalhit", "FacebookExternalHit", "crawler"),
        ("facebookbot", "FacebookBot", "crawler"),
        ("sogou", "Sogou", "crawler"),
        ("qwantbot", "QwantBot", "crawler"),
        ("mj12bot", "MJ12bot", "crawler")
    ];
}
