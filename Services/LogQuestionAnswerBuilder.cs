using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class LogQuestionAnswerBuilder
{
    internal static string Build(List<ParsedLogRow> rows, CompactLogAnalysisPayload payload, string question, LogAnalysisPayloadBuilder analysisPayloadBuilder, LanguageState language)
    {
        string T(string korean, string english) => language.T(korean, english);
        static IReadOnlyList<string> ExtractQuestionIps(string text)
        {
            var matches = System.Text.RegularExpressions.Regex.Matches(text, @"\b(?:\d{1,3}\.){3}\d{1,3}\b");
            return matches.Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static bool ContainsAny(string text, params string[] keywords)
            => keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        static int GetActionRank(string action) => action switch
        {
            "Block" => 4,
            "RateLimit" => 3,
            "Monitor" => 2,
            "Allow" => 1,
            _ => 0
        };

        string GetReviewVerdict(string action) => action switch
        {
            "Block" => T("차단 검토", "Consider blocking"),
            "RateLimit" => T("즉시 차단보다 속도 제한 권고", "Rate limiting is preferable to immediate blocking"),
            "Monitor" => T("즉시 차단 근거가 약해 모니터링 권고", "Evidence for immediate blocking is weak; monitor instead"),
            _ => T("즉시 차단 근거 부족", "Insufficient evidence for immediate blocking")
        };

        string FormatCountItems(IEnumerable<LogCountItem> items, int take = 5)
        {
            var values = items.Take(take).Select(x => $"{x.Value}({x.Count:N0})").ToList();
            return values.Count == 0 ? T("없음", "None") : string.Join(", ", values);
        }

        var normalizedQuestion = question.Trim();
        var questionIps = ExtractQuestionIps(normalizedQuestion);
        var isAdminQuestion = ContainsAny(normalizedQuestion, "관리자", "admin", "console", "dashboard", "manager", "login");
        var isConfigQuestion = ContainsAny(normalizedQuestion, "설정 파일", "config", "web.config", "appsettings", ".env", "credentials", "service-account", "serviceaccount");
        var isBackupQuestion = ContainsAny(normalizedQuestion, "백업", "backup", ".bak", ".old", ".zip");
        var isScriptProbeQuestion = ContainsAny(normalizedQuestion, "스크립트", "script", "shell", "phpmyadmin", "wp-admin", "wp-login", "exploit");
        var isXssQuestion = ContainsAny(normalizedQuestion, "xss", "스크립트 인젝션", "querystring", "쿼리스트링", "sql injection", "sqli", "인젝션");
        var isCrawlingQuestion = ContainsAny(normalizedQuestion, "크롤링", "크롤러", "스크래핑", "스크래퍼", "scraping", "crawler", "봇", "bot", "자동화", "대량 접근", "분산 접근", "ddos", "디도스");

        var lines = new List<string>
        {
            T("[추가 질문 답변]", "[Follow-up answer]"),
            T($"질문: {normalizedQuestion}", $"Question: {normalizedQuestion}")
        };

        if (questionIps.Count > 0)
        {
            lines.Add(T($"질문에서 추출한 IP {questionIps.Count:N0}개를 현재 필터의 원본 로그와 대조해 대응 수준을 다시 평가했습니다.", $"Rechecked {questionIps.Count:N0} IP(s) from your question against the filtered source logs and reassessed the recommended action."));

            var requestedIps = questionIps.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var rowsByRequestedIp = new Dictionary<string, List<ParsedLogRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var rowIp = row.Ip?.Trim();
                if (string.IsNullOrEmpty(rowIp) || !requestedIps.Contains(rowIp))
                {
                    continue;
                }

                if (!rowsByRequestedIp.TryGetValue(rowIp, out var matchingRows))
                {
                    matchingRows = [];
                    rowsByRequestedIp.Add(rowIp, matchingRows);
                }

                matchingRows.Add(row);
            }

            var blockIps = new List<string>();
            var rateLimitIps = new List<string>();
            var monitorIps = new List<string>();
            var matchedRowsIps = new List<string>();
            var existingCandidateIps = payload.ScoredIps.Select(x => x.Ip)
                .Concat(payload.NotFoundScanIps.Select(x => x.Ip))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var ip in questionIps)
            {
                if (!rowsByRequestedIp.TryGetValue(ip, out var ipRows))
                {
                    lines.Add(T($"- {ip}: 현재 분석 로그에서 확인되지 않습니다.", $"- {ip}: Not found in the logs currently being analyzed."));
                    continue;
                }

                matchedRowsIps.Add(ip);

                var total = ipRows.Count;
                var count200 = ipRows.Count(x => string.Equals(x.Status?.Trim(), "200", StringComparison.OrdinalIgnoreCase));
                var count404 = ipRows.Count(x => string.Equals(x.Status?.Trim(), "404", StringComparison.OrdinalIgnoreCase));
                var missingReferer = ipRows.Count(x => string.IsNullOrWhiteSpace(x.Referrer) || x.Referrer == "-");
                var topUrls = ipRows.Where(x => !string.IsNullOrWhiteSpace(x.Uri))
                    .GroupBy(x => x.Uri.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(g => new LogCountItem(g.Key, g.Count()))
                    .OrderByDescending(x => x.Count)
                    .Take(3)
                    .ToList();
                var topUrl = topUrls.FirstOrDefault();
                var rescored = analysisPayloadBuilder.BuildScoredIp(ip, ipRows, rows.Count);
                var rescanned404 = count404 > 0
                    ? analysisPayloadBuilder.BuildNotFoundScanIp(ip, ipRows.Where(x => string.Equals(x.Status?.Trim(), "404", StringComparison.OrdinalIgnoreCase)).ToList())
                    : null;
                var action = GetActionRank(rescored.RecommendedAction) >= GetActionRank(rescanned404?.RecommendedAction ?? string.Empty)
                    ? rescored.RecommendedAction
                    : rescanned404!.RecommendedAction;
                var reasons = rescored.Reasons
                    .Concat(rescanned404?.Reasons ?? Array.Empty<string>())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var dominantUrl = !string.IsNullOrWhiteSpace(rescored.DominantUrl)
                    ? $"{rescored.DominantUrl} {rescored.DominantUrlRatio:P0}"
                    : "-";
                var verdict = GetReviewVerdict(action);

                lines.Add(T($"- {ip}: 총 {total:N0}건, 200={count200:N0}, 404={count404:N0}, 리퍼러 없음 {missingReferer / (double)total:P0}, 재평가 결과: {verdict}.", $"- {ip}: {total:N0} requests; 200={count200:N0}, 404={count404:N0}, no referrer={missingReferer / (double)total:P0}. Assessment: {verdict}."));
                if (topUrl is not null)
                {
                    lines.Add(T($"  주요 URL: {string.Join(", ", topUrls.Select(x => $"{x.Value}({x.Count:N0})"))}", $"  Top URLs: {string.Join(", ", topUrls.Select(x => $"{x.Value} ({x.Count:N0})"))}"));
                }
                lines.Add(T($"  집중도: 상위 URL 비중 {rescored.DominantUrlRatio:P0}, 대표 URL {dominantUrl}", $"  Concentration: top-URL share {rescored.DominantUrlRatio:P0}; leading URL {dominantUrl}"));
                if (reasons.Count > 0)
                {
                    lines.Add(T($"  근거: {string.Join(", ", reasons.Take(4))}", $"  Evidence: {string.Join(", ", reasons.Take(4))}"));
                }
                if (existingCandidateIps.Contains(ip))
                {
                    lines.Add(T("  기존 AI 요약의 대응 후보에도 포함되어 있습니다.", "  This IP was also included in the original AI candidate list."));
                }

                switch (action)
                {
                    case "Block":
                        blockIps.Add(ip);
                        break;
                    case "RateLimit":
                        rateLimitIps.Add(ip);
                        break;
                    default:
                        monitorIps.Add(ip);
                        break;
                }
            }

            if (matchedRowsIps.Count > 0)
            {
                lines.Add(T($"질문에 포함된 IP 중 현재 로그에서 확인된 IP: {string.Join(", ", matchedRowsIps)}", $"IPs from your question found in the current logs: {string.Join(", ", matchedRowsIps)}"));
            }

            if (blockIps.Count > 0)
            {
                lines.Add(T($"결론: 차단을 우선 검토할 IP는 {string.Join(", ", blockIps.Distinct(StringComparer.OrdinalIgnoreCase))}입니다.", $"Conclusion: consider prioritizing blocking for {string.Join(", ", blockIps.Distinct(StringComparer.OrdinalIgnoreCase))}."));
            }
            else if (rateLimitIps.Count > 0)
            {
                lines.Add(T($"결론: 속도 제한을 우선 검토할 IP는 {string.Join(", ", rateLimitIps.Distinct(StringComparer.OrdinalIgnoreCase))}입니다.", $"Conclusion: consider prioritizing rate limits for {string.Join(", ", rateLimitIps.Distinct(StringComparer.OrdinalIgnoreCase))}."));
            }
            else if (monitorIps.Count > 0)
            {
                lines.Add(T($"결론: 우선 모니터링할 IP는 {string.Join(", ", monitorIps.Distinct(StringComparer.OrdinalIgnoreCase))}입니다.", $"Conclusion: prioritize monitoring for {string.Join(", ", monitorIps.Distinct(StringComparer.OrdinalIgnoreCase))}."));
            }

            var likelyOverblocked = monitorIps.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (likelyOverblocked.Count > 0)
            {
                lines.Add(T($"재검토: 즉시 차단보다 모니터링이나 속도 제한이 적절해 보이는 IP는 {string.Join(", ", likelyOverblocked)}입니다.", $"Review: monitoring or rate limiting may be more appropriate than immediate blocking for {string.Join(", ", likelyOverblocked)}."));
            }
        }

        if (isAdminQuestion || isConfigQuestion || isBackupQuestion || isScriptProbeQuestion || isXssQuestion || isCrawlingQuestion)
        {
            if (isAdminQuestion)
            {
                lines.Add(payload.AdminPageProbes.Count > 0
                    ? T($"관리자 페이지 접근 시도가 있습니다. 주요 패턴: {FormatCountItems(payload.AdminPageProbes)}", $"Admin-page probes were detected. Top patterns: {FormatCountItems(payload.AdminPageProbes)}")
                    : T("현재 집계에서 뚜렷한 관리자 페이지 접근 시도는 확인되지 않았습니다.", "No notable admin-page probes were found in the current aggregates."));
            }

            if (isConfigQuestion)
            {
                lines.Add(payload.ConfigFileProbes.Count > 0
                    ? T($"설정 파일 접근 시도가 있습니다. 주요 패턴: {FormatCountItems(payload.ConfigFileProbes)}", $"Configuration-file probes were detected. Top patterns: {FormatCountItems(payload.ConfigFileProbes)}")
                    : T("현재 집계에서 뚜렷한 설정 파일 접근 시도는 확인되지 않았습니다.", "No notable configuration-file probes were found in the current aggregates."));
            }

            if (isBackupQuestion)
            {
                lines.Add(payload.BackupFileProbes.Count > 0
                    ? T($"백업 파일 접근 시도가 있습니다. 주요 패턴: {FormatCountItems(payload.BackupFileProbes)}", $"Backup-file probes were detected. Top patterns: {FormatCountItems(payload.BackupFileProbes)}")
                    : T("현재 집계에서 뚜렷한 백업 파일 접근 시도는 확인되지 않았습니다.", "No notable backup-file probes were found in the current aggregates."));
            }

            if (isScriptProbeQuestion)
            {
                lines.Add(payload.ScriptProbeUrls.Count > 0
                    ? T($"스크립트·관리 도구·익스플로잇 탐색이 감지되었습니다. 주요 패턴: {FormatCountItems(payload.ScriptProbeUrls)}", $"Script, admin-tool, or exploit probes were detected. Top patterns: {FormatCountItems(payload.ScriptProbeUrls)}")
                    : T("현재 집계에서 뚜렷한 스크립트·익스플로잇 탐색은 확인되지 않았습니다.", "No notable script or exploit probes were found in the current aggregates."));
            }

            if (isXssQuestion)
            {
                lines.Add(payload.SuspiciousQueryStrings.Count > 0
                    ? T($"의심스러운 쿼리 문자열 또는 XSS·인젝션 요청 흔적이 있습니다. 주요 패턴: {string.Join(", ", payload.SuspiciousQueryStrings.Take(5).Select(x => $"{x.QueryString}({x.Count:N0}회, {string.Join("/", x.Reasons.Take(2))})"))}", $"Suspicious query strings or possible XSS/injection requests were detected. Top patterns: {string.Join(", ", payload.SuspiciousQueryStrings.Take(5).Select(x => $"{x.QueryString} ({x.Count:N0}, {string.Join("/", x.Reasons.Take(2))})"))}")
                    : T("현재 집계에서 뚜렷한 XSS·인젝션 쿼리 흔적은 확인되지 않았습니다.", "No notable XSS or injection query patterns were found in the current aggregates."));
            }

            if (isCrawlingQuestion)
            {
                var crawlerUrls = payload.UrlAttackDetails
                    .Where(x => x.IsDistributedCrawler || x.IsDistributedDdosCandidate || x.Http200Count > 0 && x.NoRefererRatio >= 0.5)
                    .OrderByDescending(x => x.Score)
                    .ThenByDescending(x => x.TotalRequests)
                    .Take(5)
                    .ToList();
                var singleIpUrls = payload.UrlAttackDetails
                    .Where(x => !x.IsDistributedAccess && x.TopIpRatio >= 0.5)
                    .OrderByDescending(x => x.Score)
                    .ThenByDescending(x => x.TotalRequests)
                    .Take(5)
                    .ToList();
                var crawlerIps = payload.ScoredIps
                    .Where(x => x.RecommendedAction is "Block" or "RateLimit" or "Monitor")
                    .Where(x => x.BoardAccessCount > 0 || x.DominantUrlRatio >= 0.7 || x.RefererMissingRatio >= 0.8)
                    .OrderByDescending(x => x.Score)
                    .Take(8)
                    .ToList();

                if (crawlerUrls.Count > 0)
                {
                    lines.Add(T($"크롤링·자동화 접근 후보 URL: {string.Join("; ", crawlerUrls.Select(x => $"{x.Url}({x.RecommendedAction}, 총 {x.TotalRequests:N0}회, 200={x.Http200Count:N0}, 고유 IP {x.UniqueIpCount:N0}, 리퍼러 없음 {x.NoRefererRatio:P0}, 주요 IP {x.TopIp} {x.TopIpRatio:P0})"))}", $"Potential crawling/automation URLs: {string.Join("; ", crawlerUrls.Select(x => $"{x.Url} ({x.RecommendedAction}, {x.TotalRequests:N0} requests, 200={x.Http200Count:N0}, {x.UniqueIpCount:N0} unique IPs, no referrer={x.NoRefererRatio:P0}, top IP {x.TopIp} {x.TopIpRatio:P0})"))}"));
                    var distributed = crawlerUrls.Where(x => x.IsDistributedCrawler || x.IsDistributedDdosCandidate).ToList();
                    if (distributed.Count > 0)
                    {
                        lines.Add(T($"분산 접근 후보: {string.Join(", ", distributed.Select(x => $"{x.Url}(분산 점수 {x.DistributedAccessScore}, 상위 10개 IP 비중 {x.Top10IpRatio:P0})"))}. 여러 IP가 같은 URL을 반복 요청하므로 단일 IP 차단보다 URL별 속도 제한, 캐시/CDN, WAF를 우선 검토하세요.", $"Distributed-access candidates: {string.Join(", ", distributed.Select(x => $"{x.Url} (score {x.DistributedAccessScore}, top-10 IP share {x.Top10IpRatio:P0})"))}. Since multiple IPs repeatedly requested the same URL, prioritize URL-based rate limits, caching/CDN, and WAF over blocking a single IP."));
                    }
                }
                else
                {
                    lines.Add(T("현재 집계에서 정상 응답(200)을 포함한 반복·분산 크롤링 URL은 뚜렷하게 확인되지 않았습니다.", "No clear repeated or distributed crawling URLs with successful (200) responses were found in the current aggregates."));
                }

                if (singleIpUrls.Count > 0)
                {
                    lines.Add(T($"단일 IP 집중 후보: {string.Join("; ", singleIpUrls.Select(x => $"{x.Url}(주요 IP {x.TopIp} {x.TopIpRatio:P0}, 총 {x.TotalRequests:N0}회)"))}. IP 차단 여부와 함께 해당 URL 보호를 검토하세요.", $"Single-IP concentration candidates: {string.Join("; ", singleIpUrls.Select(x => $"{x.Url} (top IP {x.TopIp} {x.TopIpRatio:P0}, {x.TotalRequests:N0} requests)"))}. Review URL protection alongside any IP blocking."));
                }

                if (crawlerIps.Count > 0)
                {
                    lines.Add(T($"크롤링 의심 IP: {string.Join(", ", crawlerIps.Select(x => $"{x.Ip}({x.RecommendedAction}, 점수={x.Score}, 주요 URL {x.DominantUrl} {x.DominantUrlRatio:P0}, 리퍼러 없음 {x.RefererMissingRatio:P0})"))}", $"Potential crawler IPs: {string.Join(", ", crawlerIps.Select(x => $"{x.Ip} ({x.RecommendedAction}, score={x.Score}, top URL {x.DominantUrl} {x.DominantUrlRatio:P0}, no referrer={x.RefererMissingRatio:P0})"))}"));
                }

                lines.Add(crawlerUrls.Any(x => x.IsDistributedDdosCandidate)
                    ? T("판단: 분산 DDoS 의심 URL이 있어 개별 IP 차단만으로는 부족할 수 있습니다. URL별 속도 제한과 WAF/CDN 방어를 우선 검토하세요.", "Assessment: a URL may be facing distributed DDoS traffic, so blocking individual IPs may not be enough. Prioritize URL-based rate limiting and WAF/CDN protection.")
                    : crawlerUrls.Any(x => x.IsDistributedCrawler)
                        ? T("판단: 분산 크롤링·스크래핑이 의심됩니다. 게시판·조회 URL의 요청 빈도와 리퍼러 없는 정상 응답(200) 요청을 제한하세요.", "Assessment: distributed crawling or scraping is suspected. Rate-limit board/lookup URLs and successful (200) requests without a referrer.")
                        : singleIpUrls.Count > 0
                            ? T("판단: 단일 IP에 집중된 자동화 접근이 더 뚜렷합니다. 해당 IP와 반복 요청 URL을 함께 제한하는 방안을 검토하세요.", "Assessment: automated access is concentrated on one IP. Consider rate-limiting both that IP and the repeatedly requested URLs.")
                            : T("판단: 뚜렷한 크롤링 후보가 적습니다. 모니터링을 유지하며 반복 요청 URL을 살펴보세요.", "Assessment: there are few clear crawling candidates. Continue monitoring repeated URL requests."));
            }

            var related404Ips = payload.NotFoundScanIps
                .Where(x =>
                    (isAdminQuestion && x.HasAdminProbe) ||
                    (isConfigQuestion && x.HasConfigProbe) ||
                    (isBackupQuestion && x.HasBackupProbe))
                .Take(5)
                .ToList();

            if (related404Ips.Count > 0)
            {
                lines.Add(T($"관련 404 대응 후보 IP: {string.Join(", ", related404Ips.Select(x => $"{x.Ip}({x.RecommendedAction}, 404={x.NotFoundCount:N0})"))}", $"Related IPs for 404 activity: {string.Join(", ", related404Ips.Select(x => $"{x.Ip} ({x.RecommendedAction}, 404={x.NotFoundCount:N0})"))}"));
            }
        }

        return lines.Count > 2 ? string.Join(Environment.NewLine, lines) : string.Empty;
    }
}
