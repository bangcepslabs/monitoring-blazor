namespace Monitoring.Blazor.Services;

internal sealed record CompactLogAnalysisPayload
{
    public DateTime GeneratedUtc { get; init; }
    public int TotalRequestCount { get; init; }
    public int AnalyzedRequestCount { get; init; }
    public int ExcludedRequestCount { get; init; }
    public long ExcludedStaticAssetRequestCount { get; init; }
    public IReadOnlyList<string> ExcludedIpPatterns { get; init; } = [];
    public int UniqueIpCount { get; init; }
    public double RefererMissingRatio { get; init; }
    public AttackSummaryItem AttackSummary { get; init; } = new(string.Empty, 0, 0, string.Empty, 0, 0d, 0d, string.Empty, Array.Empty<LogCountItem>());
    public IReadOnlyList<UrlAttackDetailItem> UrlAttackDetails { get; init; } = [];
    public IReadOnlyList<SuspiciousQueryItem> SuspiciousQueryStrings { get; init; } = [];
    public IReadOnlyList<ScoredIpItem> ScoredIps { get; init; } = [];
    public IReadOnlyList<NotFoundScanIpItem> NotFoundScanIps { get; init; } = [];
    public IReadOnlyList<UrlAttackDetailItem> TopUrlAttackCandidates { get; init; } = [];
    public IReadOnlyList<UrlAttackDetailItem> BoardAttackCandidates { get; init; } = [];
    public IReadOnlyList<LogCountItem> Top404Urls { get; init; } = [];
    public IReadOnlyList<LogCountItem> Top404Ips { get; init; } = [];
    public IReadOnlyList<LogCountItem> AdminPageProbes { get; init; } = [];
    public IReadOnlyList<LogCountItem> BackupFileProbes { get; init; } = [];
    public IReadOnlyList<LogCountItem> ConfigFileProbes { get; init; } = [];
    public IReadOnlyList<LogCountItem> ScriptProbeUrls { get; init; } = [];
}

internal sealed record LogCountItem(string Value, int Count);

internal sealed record ErrorIpItem(string Ip, int Count403, int Count404, int Count500)
{
    public int ErrorCount => Count403 + Count404 + Count500;
}

internal sealed record SuspiciousQueryItem(string QueryString, int Count, IReadOnlyList<string> Reasons);

internal sealed record BotSummary(
    int SearchEngineRequestCount,
    int AiRequestCount,
    int CrawlerRequestCount,
    IReadOnlyList<BotItem> Breakdown);

internal sealed record BotItem(string Name, string Category, int Count);

internal sealed record BotMatch(string Name, string Category);

internal sealed record ScoredIpItem(
    string Ip,
    int RequestCount,
    int Score,
    IReadOnlyList<string> Reasons,
    string TopUrl,
    int TopUrlCount,
    double RefererMissingRatio,
    int ErrorCount,
    int SuspiciousQueryCount,
    int UserAgentCount,
    bool IsBot,
    string RecommendedAction,
    IReadOnlyList<LogCountItem> TopUrls,
    IReadOnlyList<LogCountItem> TopUserAgents)
{
    public int Http200Count { get; init; }
    public string Top200Url { get; init; } = string.Empty;
    public int Top200UrlCount { get; init; }
    public string DominantUrl { get; init; } = string.Empty;
    public int BoardAccessCount { get; init; }
    public int NoReferer200Count { get; init; }
    public double DominantUrlRatio { get; init; }
    public int AdminProbeCount { get; init; }
    public int BackupProbeCount { get; init; }
    public int ConfigProbeCount { get; init; }
    public int ScriptProbeCount { get; init; }
    public int SensitiveProbeCount { get; init; }
    public int PeakSameUrlRequestsPerFiveMinutes { get; init; }
    public int PeakSameUrlRequestsPerFifteenMinutes { get; init; }
    public int UserAgentRotationCount { get; init; }
}

internal sealed record UrlAttackCandidateItem(
    string Url,
    int TotalRequestCount,
    int Http200RequestCount,
    int UniqueIpCount,
    double RefererMissingRatio,
    string TopIp,
    int TopIpCount,
    int UserAgentCount,
    int ErrorCount,
    bool IsBoardUrl,
    string RecommendedAction,
    IReadOnlyList<string> Reasons)
{
    public int Score { get; init; }
    public double TopIpRatio { get; init; }
}

internal sealed record AttackSummaryItem(
    string TopTargetUrl,
    int TopTargetUrlRequestCount,
    int TopTargetUrlUniqueIpCount,
    string TopTargetIp,
    int TopTargetIpRequestCount,
    double TopTargetIpRatio,
    double NoRefererRatio,
    string TopTargetAction,
    IReadOnlyList<LogCountItem> AttackUrlRanks);

internal sealed record UrlIpShareItem(string Ip, int Count, double Share);

internal sealed record UrlAttackDetailItem(
    string Url,
    int TotalRequests,
    int Http200Count,
    int Http404Count,
    int UniqueIpCount,
    int? CountryCount,
    double NoRefererRatio,
    string TopIp,
    int TopIpRequestCount,
    double TopIpRatio,
    int Top10IpRequestCount,
    double Top10IpRatio,
    int Top30IpRequestCount,
    double Top30IpRatio,
    int RemainingIpCount,
    int RemainingRequestCount,
    double AverageRequestsPerIp,
    int DistributedAccessScore,
    bool IsDistributedAccess,
    bool IsDistributedCrawler,
    bool IsDistributedDdosCandidate,
    int UserAgentCount,
    string RecommendedAction,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<UrlIpShareItem> TopIps)
{
    public int Score { get; init; }
    public bool IsBoardUrl { get; init; }
    public bool IsDistributedAttackCandidate { get; init; }
    public int Top3IpRequestCount { get; init; }
    public double Top3IpRatio { get; init; }
}

internal sealed record NotFoundScanIpItem(
    string Ip,
    int NotFoundCount,
    IReadOnlyList<LogCountItem> TopUrls,
    bool HasAdminProbe,
    bool HasBackupProbe,
    bool HasConfigProbe,
    string UserAgent,
    double RefererMissingRatio,
    string RecommendedAction,
    IReadOnlyList<string> Reasons)
{
    public int SensitiveProbeCount { get; init; }
    public int Score { get; init; }
}

internal sealed record IpRepeatItem(string Ip, IReadOnlyList<LogCountItem> Repeats)
{
    public int TotalCount => Repeats.Sum(x => x.Count);
}

internal sealed record IpUrlStatusRepeatItem(string Ip, IReadOnlyList<LogCountItem> Repeats)
{
    public int TotalCount => Repeats.Sum(x => x.Count);
}
