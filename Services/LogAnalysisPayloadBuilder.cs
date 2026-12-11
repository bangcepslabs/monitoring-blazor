using System.Globalization;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed class LogAnalysisPayloadBuilder
{
    private static readonly string[] LogTimestampFormats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF"];
    private readonly LogAnalysisDetectionRules _detectionRules;

    public LogAnalysisPayloadBuilder(LogAnalysisRuntimeSettings settings)
    {
        _detectionRules = new LogAnalysisDetectionRules(settings);
    }

    internal bool IsExcludedAnalysisIp(string? ip)
        => _detectionRules.IsExcludedAnalysisIp(ip);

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

        var ipStats = KeepTop(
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

        var urlAttackDetails = BuildUrlAttackDetails(analyzedRows, 30);
        cancellationToken.ThrowIfCancellationRequested();
        var attackSummary = BuildAttackSummary(urlAttackDetails, 10);
        var top404Urls = GetStatusUrlCounts(analyzedRows, "404", 30);
        cancellationToken.ThrowIfCancellationRequested();
        var top404Ips = GetStatusIpCounts(analyzedRows, "404", 30);
        var adminPageProbes = GetProbeUrls(analyzedRows, _detectionRules.AdminProbeTokens.ToArray(), 30);
        var backupFileProbes = GetProbeUrls(analyzedRows, _detectionRules.BackupProbeTokens.ToArray(), 30);
        var configFileProbes = GetProbeUrls(analyzedRows, _detectionRules.ConfigProbeTokens.ToArray(), 30);
        var scriptProbeUrls = GetProbeUrls(analyzedRows, _detectionRules.ScriptProbeTokens.ToArray(), 30);
        var notFoundScanIps = GetNotFoundScanIps(analyzedRows, 50);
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

        var topUrls = KeepTop(urlCounts.Values, 5, MutableLogCountBestFirstComparer.Instance);
        var topHttp200Urls = KeepTop(http200UrlCounts.Values, 1, MutableLogCountBestFirstComparer.Instance);
        var topBoard200Urls = KeepTop(board200UrlCounts.Values, 1, MutableLogCountBestFirstComparer.Instance);
        var topUserAgents = KeepTop(uaCounts.Values, 5, MutableLogCountBestFirstComparer.Instance);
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

    private static void IncrementCount(Dictionary<string, int> counts, string value)
    {
        counts.TryGetValue(value, out var count);
        counts[value] = count + 1;
    }

    private static List<T> KeepTop<T>(IEnumerable<T> candidates, int take, IComparer<T> bestFirstComparer)
    {
        if (take <= 0)
        {
            return [];
        }

        var worstFirstComparer = Comparer<T>.Create((left, right) => bestFirstComparer.Compare(right, left));
        var topItems = new PriorityQueue<T, T>(worstFirstComparer);
        foreach (var candidate in candidates)
        {
            if (topItems.Count < take)
            {
                topItems.Enqueue(candidate, candidate);
            }
            else if (bestFirstComparer.Compare(candidate, topItems.Peek()) < 0)
            {
                topItems.Dequeue();
                topItems.Enqueue(candidate, candidate);
            }
        }

        return topItems.UnorderedItems
            .Select(item => item.Element)
            .OrderBy(item => item, bestFirstComparer)
            .ToList();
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

    private sealed class LogCountBestFirstComparer : IComparer<LogCountItem>
    {
        public static LogCountBestFirstComparer Instance { get; } = new();

        public int Compare(LogCountItem? left, LogCountItem? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left is null) return 1;
            if (right is null) return -1;

            var comparison = right.Count.CompareTo(left.Count);
            return comparison != 0
                ? comparison
                : StringComparer.OrdinalIgnoreCase.Compare(left.Value, right.Value);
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

    private sealed class UrlAttackDetailBestFirstComparer : IComparer<UrlAttackDetailItem>
    {
        public static UrlAttackDetailBestFirstComparer Instance { get; } = new();

        public int Compare(UrlAttackDetailItem? left, UrlAttackDetailItem? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left is null) return 1;
            if (right is null) return -1;

            var comparison = right.Score.CompareTo(left.Score);
            if (comparison != 0) return comparison;

            comparison = right.TotalRequests.CompareTo(left.TotalRequests);
            return comparison != 0
                ? comparison
                : StringComparer.OrdinalIgnoreCase.Compare(left.Url, right.Url);
        }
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
                IncrementCount(counts, row.Uri.Trim());
            }
        }

        return KeepTop(
            counts.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            take,
            LogCountBestFirstComparer.Instance);
    }

    private static List<LogCountItem> GetStatusIpCounts(List<ParsedLogRow> rows, string statusCode, int take)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.Equals(row.Status?.Trim(), statusCode, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(row.Ip))
            {
                IncrementCount(counts, row.Ip.Trim());
            }
        }

        return KeepTop(
            counts.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            take,
            LogCountBestFirstComparer.Instance);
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

    private List<NotFoundScanIpItem> GetNotFoundScanIps(List<ParsedLogRow> rows, int take)
    {
        return KeepTop(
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
                IncrementCount(urlCountByAddress, row.Uri.Trim());
            }

            if (!string.IsNullOrWhiteSpace(row.UserAgent) && !string.Equals(row.UserAgent.Trim(), "-", StringComparison.Ordinal))
            {
                IncrementCount(userAgentCounts, row.UserAgent.Trim());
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

        var urlCounts = KeepTop(
            urlCountByAddress.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            5,
            LogCountBestFirstComparer.Instance);

        var userAgent = KeepTop(
            userAgentCounts.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            1,
            LogCountBestFirstComparer.Instance)
            .FirstOrDefault()?.Value ?? string.Empty;

        var sensitiveProbeCount = adminCount + backupCount + configCount;

        var reasons = new List<string>();
        var score = 0;

        if (notFoundCount >= 20)
        {
            score += 25;
            reasons.Add($"404 총 건수 과다 ({notFoundCount:N0})");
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

    private List<UrlAttackDetailItem> BuildUrlAttackDetails(List<ParsedLogRow> rows, int take)
    {
        return KeepTop(
            rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Uri))
            .GroupBy(x => x.Uri.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => BuildUrlAttackDetail(group.Key, group, group.Count())),
            take,
            UrlAttackDetailBestFirstComparer.Instance);
    }

    private static AttackSummaryItem BuildAttackSummary(List<UrlAttackDetailItem> details, int take)
    {
        var attackUrls = details
            .Where(x => x.RecommendedAction is "Block" or "RateLimit" or "Monitor")
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.TotalRequests)
            .Take(take)
            .ToList();

        var topAttack = attackUrls.FirstOrDefault();
        var actionRanks = attackUrls
            .GroupBy(x => x.RecommendedAction, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogCountItem(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AttackSummaryItem(
            topAttack?.Url ?? string.Empty,
            topAttack?.TotalRequests ?? 0,
            topAttack?.UniqueIpCount ?? 0,
            topAttack?.TopIp ?? string.Empty,
            topAttack?.TopIpRequestCount ?? 0,
            topAttack?.TopIpRatio ?? 0,
            topAttack?.NoRefererRatio ?? 0,
            topAttack?.RecommendedAction ?? string.Empty,
            actionRanks);
    }

    private UrlAttackDetailItem BuildUrlAttackDetail(string url, IEnumerable<ParsedLogRow> rows, int totalRequestCount)
    {
        var http200RequestCount = 0;
        var http404Count = 0;
        var refererMissingCount = 0;
        var errorCount = 0;
        var ipCountByAddress = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var userAgents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var status = row.Status?.Trim();
            if (string.Equals(status, "200", StringComparison.OrdinalIgnoreCase))
            {
                http200RequestCount++;
            }

            if (string.Equals(status, "404", StringComparison.OrdinalIgnoreCase))
            {
                http404Count++;
            }

            if (IsMissingField(row.Referrer))
            {
                refererMissingCount++;
            }

            if (IsErrorStatus(status))
            {
                errorCount++;
            }

            if (!string.IsNullOrWhiteSpace(row.Ip))
            {
                IncrementCount(ipCountByAddress, row.Ip.Trim());
            }

            if (!string.IsNullOrWhiteSpace(row.UserAgent) && !string.Equals(row.UserAgent.Trim(), "-", StringComparison.Ordinal))
            {
                userAgents.Add(row.UserAgent.Trim());
            }
        }

        var uniqueIpCount = ipCountByAddress.Count;
        var refererMissingRatio = totalRequestCount == 0 ? 0 : refererMissingCount / (double)totalRequestCount;
        var averageRequestsPerIp = uniqueIpCount == 0 ? 0 : totalRequestCount / (double)uniqueIpCount;

        var ipCounts = KeepTop(
            ipCountByAddress.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            30,
            LogCountBestFirstComparer.Instance);

        var top3IpRequestCount = ipCounts.Take(3).Sum(x => x.Count);
        var top10IpRequestCount = ipCounts.Take(10).Sum(x => x.Count);
        var top30IpRequestCount = ipCounts.Sum(x => x.Count);
        var top3IpRatio = totalRequestCount == 0 ? 0 : top3IpRequestCount / (double)totalRequestCount;
        var top10IpRatio = totalRequestCount == 0 ? 0 : top10IpRequestCount / (double)totalRequestCount;
        var top30IpRatio = totalRequestCount == 0 ? 0 : top30IpRequestCount / (double)totalRequestCount;
        var remainingIpCount = Math.Max(0, uniqueIpCount - Math.Min(uniqueIpCount, 30));
        var remainingRequestCount = Math.Max(0, totalRequestCount - top30IpRequestCount);
        var distributedAccessScore = 0;

        if (uniqueIpCount >= 20 && top3IpRatio <= 0.4)
        {
            distributedAccessScore += 30;
        }
        else if (uniqueIpCount >= 10 && top3IpRatio <= 0.55)
        {
            distributedAccessScore += 15;
        }

        if (top10IpRatio <= 0.6 && uniqueIpCount >= 20)
        {
            distributedAccessScore += 20;
        }

        if (top30IpRatio <= 0.75 && remainingIpCount >= 10)
        {
            distributedAccessScore += 20;
        }

        var isBoardUrl = IsBoardUrl(url);
        var priorityUrl = IsPriorityAttackUrl(url);
        var hasAdminProbe = ContainsAny(url, _detectionRules.AdminProbeTokens);
        var hasBackupProbe = ContainsAny(url, _detectionRules.BackupProbeTokens);
        var hasConfigProbe = ContainsAny(url, _detectionRules.ConfigProbeTokens);
        var hasScriptProbe = ContainsAny(url, _detectionRules.ScriptProbeTokens);
        var isDistributedAccess = distributedAccessScore >= 30 && uniqueIpCount >= 15 && totalRequestCount >= 20;
        var isDistributedCrawler = isDistributedAccess && http200RequestCount >= 10 && refererMissingRatio >= 0.5;
        var isDistributedDdosCandidate = isDistributedAccess && totalRequestCount >= 50 && top10IpRatio <= 0.6;
        var isDistributedAttackCandidate = isDistributedCrawler || isDistributedDdosCandidate;

        var topIps = ipCounts
            .Take(3)
            .Select(x => new UrlIpShareItem(x.Value, x.Count, totalRequestCount == 0 ? 0 : x.Count / (double)totalRequestCount))
            .ToList();

        var uaCount = userAgents.Count;

        var topIp = ipCounts.FirstOrDefault();
        var topIpValue = topIp?.Value ?? string.Empty;
        var topIpCount = topIp?.Count ?? 0;
        var topIpRatio = totalRequestCount == 0 ? 0 : topIpCount / (double)totalRequestCount;
        var reasons = new List<string>();
        var score = 0;

        if (totalRequestCount >= 200)
        {
            score += 25;
            reasons.Add($"URL 요청 수 과다 ({totalRequestCount:N0})");
        }
        else if (totalRequestCount >= 50)
        {
            score += 15;
            reasons.Add($"URL 요청 수 증가 ({totalRequestCount:N0})");
        }
        else if (totalRequestCount >= 20)
        {
            score += 8;
            reasons.Add($"URL 접근 다수 ({totalRequestCount:N0})");
        }

        if (http200RequestCount >= 20)
        {
            score += 10;
            reasons.Add($"HTTP 200 요청 다수 ({http200RequestCount:N0})");
        }

        if (refererMissingRatio >= 0.8 && totalRequestCount >= 10)
        {
            score += 15;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }
        else if (refererMissingRatio >= 0.5 && totalRequestCount >= 10)
        {
            score += 8;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }

        if (topIpRatio >= 0.7 && totalRequestCount >= 20)
        {
            score += 20;
            reasons.Add($"상위 IP 집중도 높음 ({topIpValue} x{topIpCount}, {topIpRatio:P0})");
        }
        else if (topIpRatio >= 0.5 && totalRequestCount >= 10)
        {
            score += 10;
            reasons.Add($"상위 IP 집중도 높음 ({topIpValue} x{topIpCount}, {topIpRatio:P0})");
        }

        if (errorCount >= 20)
        {
            score += 15;
            reasons.Add($"4xx/5xx 오류 다수 ({errorCount:N0})");
        }
        else if (errorCount >= 5)
        {
            score += 8;
            reasons.Add($"4xx/5xx 오류 관찰 ({errorCount:N0})");
        }

        if (isBoardUrl)
        {
            if (totalRequestCount >= 50)
            {
                score += 20;
                reasons.Add("게시판 URL 집중 접근");
            }
            else if (totalRequestCount >= 10)
            {
                score += 10;
                reasons.Add("게시판 URL 접근");
            }

            if (topIpRatio >= 0.5 && totalRequestCount >= 20)
            {
                score += 10;
                reasons.Add("게시판 URL에 특정 IP 집중");
            }
        }

        if (priorityUrl)
        {
            score += 10;
            reasons.Add("우선 분석 대상 URL");
        }

        if (hasAdminProbe)
        {
            score += 20;
            reasons.Add("관리자 페이지 탐색 시도");
        }

        if (hasBackupProbe)
        {
            score += 20;
            reasons.Add("백업 파일 탐색 시도");
        }

        if (hasConfigProbe)
        {
            score += 20;
            reasons.Add("설정 파일 탐색 시도");
        }

        if (hasScriptProbe)
        {
            score += 15;
            reasons.Add("스크립트/익스플로잇 탐색 시도");
        }

        if (isDistributedAttackCandidate)
        {
            reasons.Add($"분산 접근 가능성 높음 (Top3={top3IpRatio:P0}, Top10={top10IpRatio:P0}, Top30={top30IpRatio:P0}, 분산점수={distributedAccessScore})");
            score += isDistributedDdosCandidate ? 25 : 15;
        }
        else if (topIpRatio >= 0.7 && totalRequestCount >= 20)
        {
            reasons.Add("단일 IP 집중형 접근");
        }

        var recommendedAction =
            (isDistributedAttackCandidate && topIpRatio < 0.01) || (isBoardUrl && (totalRequestCount >= 100 || topIpRatio >= 0.7)) || totalRequestCount >= 300 || (refererMissingRatio >= 0.8 && totalRequestCount >= 20) || hasAdminProbe || hasBackupProbe || hasConfigProbe
                ? "Block"
                : (isDistributedAttackCandidate || (isBoardUrl && totalRequestCount >= 20) || totalRequestCount >= 80 || topIpRatio >= 0.5 || refererMissingRatio >= 0.5 || (priorityUrl && totalRequestCount >= 30) || hasScriptProbe)
                    ? "RateLimit"
                    : totalRequestCount >= 20
                        ? "Monitor"
                        : "Allow";

        if (topIpRatio < 0.01 && totalRequestCount >= 50 && recommendedAction is "Block")
        {
            recommendedAction = "RateLimit";
            reasons.Add("상위 IP 비율 1% 미만으로 IP 차단보다 URL RateLimit/WAF 우선");
        }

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

        return new UrlAttackDetailItem(
            url,
            totalRequestCount,
            http200RequestCount,
            http404Count,
            uniqueIpCount,
            null,
            refererMissingRatio,
            topIpValue,
            topIpCount,
            topIpRatio,
            top10IpRequestCount,
            top10IpRatio,
            top30IpRequestCount,
            top30IpRatio,
            remainingIpCount,
            remainingRequestCount,
            averageRequestsPerIp,
            distributedAccessScore,
            isDistributedAccess,
            isDistributedCrawler,
            isDistributedDdosCandidate,
            uaCount,
            recommendedAction,
            reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            topIps)
        {
            Score = score,
            IsBoardUrl = isBoardUrl,
            Top3IpRequestCount = top3IpRequestCount,
            Top3IpRatio = top3IpRatio,
            Top10IpRequestCount = top10IpRequestCount,
            Top10IpRatio = top10IpRatio,
            Top30IpRequestCount = top30IpRequestCount,
            Top30IpRatio = top30IpRatio,
            RemainingIpCount = remainingIpCount,
            RemainingRequestCount = remainingRequestCount,
            DistributedAccessScore = distributedAccessScore,
            IsDistributedAttackCandidate = isDistributedAttackCandidate,
            IsDistributedAccess = isDistributedAccess,
            IsDistributedCrawler = isDistributedCrawler,
            IsDistributedDdosCandidate = isDistributedDdosCandidate
        };
    }

    private bool IsPriorityAttackUrl(string url)
    {
        return ContainsAny(url, _detectionRules.PriorityUrlTokens);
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
