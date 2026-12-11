namespace Monitoring.Blazor.Services;

internal sealed record IpRiskScoreEvidence
{
    internal int TotalRequestCount { get; init; }
    internal int RequestCount { get; init; }
    internal int RefererMissingCount { get; init; }
    internal int ErrorCount { get; init; }
    internal int SuspiciousQueryCount { get; init; }
    internal bool IsBot { get; init; }
    internal int AdminProbeCount { get; init; }
    internal int AdminProbeErrorCount { get; init; }
    internal int BackupProbeCount { get; init; }
    internal int ConfigProbeCount { get; init; }
    internal int ScriptProbeCount { get; init; }
    internal int Http200Count { get; init; }
    internal int Http200RefererMissingCount { get; init; }
    internal int SuspiciousUserAgentCount { get; init; }
    internal int RepeatUrlCount { get; init; }
    internal int PeakSameUrlRequestsPerFiveMinutes { get; init; }
    internal int PeakSameUrlRequestsPerFifteenMinutes { get; init; }
    internal int UserAgentRotationCount { get; init; }
    internal int Http200RepeatUrlCount { get; init; }
    internal int Board200Count { get; init; }
    internal double BoardUrlRatio { get; init; }
    internal int TopBoardUrlCount { get; init; }
    internal double DominantUrlRatio { get; init; }
    internal int RepeatUserAgentCount { get; init; }
    internal string TopUrl { get; init; } = string.Empty;
    internal string Top200Url { get; init; } = string.Empty;
    internal string TopBoardUrl { get; init; } = string.Empty;
    internal string TopUserAgent { get; init; } = string.Empty;
}

internal sealed record IpRiskScoreResult(int Score, IReadOnlyList<string> Reasons, string RecommendedAction);

internal static class IpRiskScoringService
{
    internal static IpRiskScoreResult Evaluate(IpRiskScoreEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        var reasons = new List<string>();
        var score = 0;
        var sensitiveProbeCount = evidence.AdminProbeCount + evidence.BackupProbeCount + evidence.ConfigProbeCount + evidence.ScriptProbeCount;

        // 민감 경로 탐색은 단순 트래픽 양보다 우선해 차단 후보에 반영한다.
        if (evidence.ConfigProbeCount > 0)
        {
            score += 70;
            reasons.Add($"설정 파일 접근 시도 ({evidence.ConfigProbeCount:N0})");
        }

        if (evidence.BackupProbeCount > 0)
        {
            score += 60;
            reasons.Add($"백업 파일 접근 시도 ({evidence.BackupProbeCount:N0})");
        }

        if (evidence.ScriptProbeCount > 0)
        {
            score += 55;
            reasons.Add($"스크립트/관리 도구 탐색 ({evidence.ScriptProbeCount:N0})");
        }

        if (evidence.AdminProbeCount > 0)
        {
            score += evidence.AdminProbeCount >= 2 || evidence.AdminProbeErrorCount > 0 ? 45 : 25;
            reasons.Add($"관리자 경로 접근 시도 ({evidence.AdminProbeCount:N0})");
        }

        var requestRatio = evidence.TotalRequestCount == 0 ? 0 : evidence.RequestCount / (double)evidence.TotalRequestCount;
        if (evidence.RequestCount >= 100)
        {
            score += 25;
            reasons.Add($"요청 수 과다 ({evidence.RequestCount:N0})");
        }
        else if (evidence.RequestCount >= 50)
        {
            score += 15;
            reasons.Add($"요청 수 증가 ({evidence.RequestCount:N0})");
        }

        var refererMissingRatio = evidence.RequestCount == 0 ? 0 : evidence.RefererMissingCount / (double)evidence.RequestCount;
        if (refererMissingRatio >= 0.8 && evidence.RequestCount >= 20)
        {
            score += 15;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }
        else if (refererMissingRatio >= 0.5 && evidence.RequestCount >= 10)
        {
            score += 8;
            reasons.Add($"Referer 없음 비율 높음 ({refererMissingRatio:P0})");
        }

        if (evidence.PeakSameUrlRequestsPerFifteenMinutes >= 60)
        {
            score += 35;
            reasons.Add($"지속 동일 URL 반복 (15분 내 {evidence.PeakSameUrlRequestsPerFifteenMinutes:N0}회, {evidence.TopUrl})");
        }
        else if (evidence.PeakSameUrlRequestsPerFiveMinutes >= 25)
        {
            score += 25;
            reasons.Add($"동일 URL 고빈도 반복 (5분 내 {evidence.PeakSameUrlRequestsPerFiveMinutes:N0}회, {evidence.TopUrl})");
        }
        else if (evidence.PeakSameUrlRequestsPerFiveMinutes >= 10)
        {
            score += 8;
            reasons.Add($"동일 URL 반복 관찰 (5분 내 {evidence.PeakSameUrlRequestsPerFiveMinutes:N0}회, {evidence.TopUrl})");
        }
        else if (evidence.RepeatUrlCount >= 20)
        {
            score += 8;
            reasons.Add($"동일 URL 누적 반복 ({evidence.TopUrl} x{evidence.RepeatUrlCount:N0})");
        }

        if (evidence.UserAgentRotationCount >= 3 && evidence.RepeatUrlCount >= 10)
        {
            score += 25;
            reasons.Add($"동일 URL에서 User-Agent 변경 반복 ({evidence.UserAgentRotationCount:N0}종)");
        }

        if (evidence.SuspiciousUserAgentCount >= 3 && evidence.RequestCount >= 10)
        {
            score += 20;
            reasons.Add($"자동화/변조 의심 User-Agent 반복 ({evidence.SuspiciousUserAgentCount:N0}건)");
        }

        if (evidence.Http200RepeatUrlCount >= 20 && evidence.PeakSameUrlRequestsPerFiveMinutes >= 10)
        {
            score += 20;
            reasons.Add($"HTTP 200 단기 반복 호출 ({evidence.Top200Url} x{evidence.Http200RepeatUrlCount:N0})");
        }

        if (evidence.Board200Count >= 20 && (evidence.BoardUrlRatio >= 0.5 || evidence.TopBoardUrlCount >= 10))
        {
            score += 30;
            reasons.Add($"게시판 URL 집중 접근 ({evidence.TopBoardUrl} x{evidence.TopBoardUrlCount}, {evidence.BoardUrlRatio:P0})");
        }
        else if (evidence.Board200Count >= 10)
        {
            score += 15;
            reasons.Add($"게시판 URL 접근 다수 ({evidence.Board200Count:N0})");
        }

        if (evidence.Http200RefererMissingCount >= 20)
        {
            var http200NoRefererRatio = evidence.Http200Count == 0 ? 0 : evidence.Http200RefererMissingCount / (double)evidence.Http200Count;
            score += 20;
            reasons.Add($"Referer 없는 200 요청 다수 ({evidence.Http200RefererMissingCount:N0}, {http200NoRefererRatio:P0})");
        }
        else if (evidence.Http200RefererMissingCount >= 10)
        {
            score += 10;
            reasons.Add($"Referer 없는 200 요청 다수 ({evidence.Http200RefererMissingCount:N0})");
        }

        if (evidence.DominantUrlRatio >= 0.7 && evidence.RequestCount >= 20)
        {
            score += 20;
            reasons.Add($"전체 요청 중 특정 URL 비율 높음 ({evidence.TopUrl}, {evidence.DominantUrlRatio:P0})");
        }

        if (evidence.ErrorCount >= 20)
        {
            score += 20;
            reasons.Add($"4xx/5xx 오류 다수 ({evidence.ErrorCount:N0})");
        }
        else if (evidence.ErrorCount >= 10)
        {
            score += 10;
            reasons.Add($"4xx/5xx 오류 다수 ({evidence.ErrorCount:N0})");
        }

        if (evidence.SuspiciousQueryCount >= 10)
        {
            score += 20;
            reasons.Add($"의심 QueryString 포함 ({evidence.SuspiciousQueryCount:N0})");
        }
        else if (evidence.SuspiciousQueryCount >= 3)
        {
            score += 10;
            reasons.Add($"의심 QueryString 포함 ({evidence.SuspiciousQueryCount:N0})");
        }

        if (requestRatio >= 0.2 && evidence.RequestCount >= 20)
        {
            score += 5;
            reasons.Add($"전체 트래픽 비중 높음 ({requestRatio:P0})");
        }

        if (evidence.RepeatUserAgentCount >= 10)
        {
            score += 5;
            reasons.Add($"동일 User-Agent 반복 ({evidence.TopUserAgent} x{evidence.RepeatUserAgentCount})");
        }

        var recommendedAction = IpRecommendedActionService.Recommend(new IpRiskEvidence(
            score,
            evidence.RequestCount,
            refererMissingRatio,
            evidence.ErrorCount,
            evidence.SuspiciousQueryCount,
            evidence.IsBot,
            evidence.AdminProbeCount,
            evidence.AdminProbeErrorCount,
            evidence.BackupProbeCount,
            evidence.ConfigProbeCount,
            evidence.ScriptProbeCount));

        if (evidence.Board200Count >= 20 && (evidence.BoardUrlRatio >= 0.5 || evidence.DominantUrlRatio >= 0.7))
        {
            recommendedAction = score >= 80 ? "Block" : "RateLimit";
        }
        else if (evidence.Http200RepeatUrlCount >= 20 && evidence.DominantUrlRatio >= 0.7)
        {
            recommendedAction = score >= 80 ? "Block" : "RateLimit";
        }

        var hasSensitiveProbeEvidence = evidence.ConfigProbeCount > 0 || evidence.BackupProbeCount > 0 || evidence.ScriptProbeCount > 0 || evidence.AdminProbeCount >= 2 || evidence.AdminProbeErrorCount > 0;
        var hasSustainedBlockEvidence = evidence.PeakSameUrlRequestsPerFifteenMinutes >= 60 &&
            (evidence.UserAgentRotationCount >= 3 || refererMissingRatio >= 0.9 || evidence.SuspiciousQueryCount >= 3);
        var hasUserAgentEvasionEvidence = evidence.UserAgentRotationCount >= 3 && evidence.PeakSameUrlRequestsPerFiveMinutes >= 25;
        var hasSuspiciousUserAgentEvidence = evidence.SuspiciousUserAgentCount >= 3 &&
            evidence.PeakSameUrlRequestsPerFiveMinutes >= 15 &&
            refererMissingRatio >= 0.8;
        var hasSuspiciousQueryBlockEvidence = evidence.SuspiciousQueryCount >= 10;

        if (hasSensitiveProbeEvidence || hasSustainedBlockEvidence || hasUserAgentEvasionEvidence || hasSuspiciousUserAgentEvidence || hasSuspiciousQueryBlockEvidence)
        {
            recommendedAction = "Block";
        }
        else if (evidence.AdminProbeCount > 0 || sensitiveProbeCount > 0)
        {
            recommendedAction = "RateLimit";
        }

        // 누적 요청 수, Referer 없음, 장기 반복은 단독으로 즉시 차단 근거가 아니다.
        if (recommendedAction == "Block" && !hasSensitiveProbeEvidence && !hasSustainedBlockEvidence && !hasUserAgentEvasionEvidence && !hasSuspiciousUserAgentEvidence && !hasSuspiciousQueryBlockEvidence)
        {
            recommendedAction = score >= 50 ? "RateLimit" : "Monitor";
        }

        if (score == 0 && evidence.RequestCount > 0)
        {
            score = Math.Min(5, evidence.RequestCount);
            reasons.Add("기본 관찰 대상");
            recommendedAction = "Allow";
        }

        return new IpRiskScoreResult(score, reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), recommendedAction);
    }
}
