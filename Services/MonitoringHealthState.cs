using System.Collections.Concurrent;

namespace Monitoring.Blazor.Services;

public sealed record WorkerHealthSnapshot(
    DateTime? LastSuccessUtc,
    DateTime? LastFailureUtc,
    string? LastError,
    bool HasUnresolvedFailure);

public sealed class MonitoringHealthState
{
    private readonly ConcurrentDictionary<string, WorkerHealthSnapshot> _workers = new(StringComparer.OrdinalIgnoreCase);

    public void MarkSuccess(string workerName)
    {
        _workers.AddOrUpdate(
            workerName,
            _ => new WorkerHealthSnapshot(DateTime.UtcNow, null, null, false),
            (_, current) => current with { LastSuccessUtc = DateTime.UtcNow, HasUnresolvedFailure = false });
    }

    public void MarkFailure(string workerName, Exception exception)
    {
        _workers.AddOrUpdate(
            workerName,
            _ => new WorkerHealthSnapshot(null, DateTime.UtcNow, exception.GetType().Name, true),
            (_, current) => current with
            {
                LastFailureUtc = DateTime.UtcNow,
                LastError = exception.GetType().Name,
                HasUnresolvedFailure = true
            });
    }

    public WorkerHealthSnapshot Get(string workerName) =>
        _workers.TryGetValue(workerName, out var snapshot)
            ? snapshot
            : new WorkerHealthSnapshot(null, null, null, false);

    public bool IsReady(string workerName, TimeSpan maximumSuccessAge)
    {
        var snapshot = Get(workerName);
        return !snapshot.HasUnresolvedFailure &&
            snapshot.LastSuccessUtc is { } lastSuccessUtc &&
            DateTime.UtcNow - lastSuccessUtc < maximumSuccessAge;
    }
}
