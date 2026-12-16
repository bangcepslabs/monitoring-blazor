namespace Monitoring.Blazor.Services;

public sealed class LogAnalysisCandidateIpCache
{
    private string? _report;
    private List<string> _blockCandidates = [];
    private List<string> _rateLimitCandidates = [];

    public IReadOnlyList<string> GetBlockCandidates(string? report)
    {
        EnsureCurrent(report);
        return _blockCandidates;
    }

    public IReadOnlyList<string> GetRateLimitCandidates(string? report)
    {
        EnsureCurrent(report);
        return _rateLimitCandidates;
    }

    private void EnsureCurrent(string? report)
    {
        if (ReferenceEquals(_report, report))
        {
            return;
        }

        _report = report;
        var candidates = LogAnalysisPresentationService.ParseActionCandidateIps(report);
        _blockCandidates = candidates.BlockCandidates;
        _rateLimitCandidates = candidates.RateLimitCandidates;
    }
}
