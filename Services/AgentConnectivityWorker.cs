using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class AgentConnectivityWorker(
    MonitorStateService monitorState,
    AlertDispatcher dispatcher,
    AlertSuppressor suppressor,
    IConfiguration configuration,
    DatabaseInitializationHealthState databaseInitializationHealth,
    ILogger<AgentConnectivityWorker> logger) : BackgroundService
{
    private const int InitialSuppressionRetrySeconds = 30;
    private const int MaximumSuppressionRetrySeconds = 300;
    private readonly HashSet<string> _offlineHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _persistedOfflineSuppressions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SuppressionRetryState> _suppressionRetries = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var thresholdSeconds = Math.Max(15, configuration.GetValue("Monitoring:Ingest:OfflineThresholdSeconds", 15));
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(10, thresholdSeconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var hosts = monitorState.GetSnapshot(TimeSpan.FromSeconds(thresholdSeconds));
            var activeHostnames = hosts
                .Select(host => host.Info.Hostname)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _offlineHosts.RemoveWhere(hostname => !activeHostnames.Contains(hostname));
            _persistedOfflineSuppressions.RemoveWhere(hostname => !activeHostnames.Contains(hostname));
            foreach (var hostname in _suppressionRetries.Keys.Where(hostname => !activeHostnames.Contains(hostname)).ToArray())
            {
                _suppressionRetries.Remove(hostname);
            }

            foreach (var host in hosts)
            {
                if (!host.IsOnline)
                {
                    await HandleOfflineAsync(host, thresholdSeconds, stoppingToken);
                }
                else
                {
                    _persistedOfflineSuppressions.Remove(host.Info.Hostname);
                    _suppressionRetries.Remove(host.Info.Hostname);
                    if (_offlineHosts.Remove(host.Info.Hostname))
                    {
                        dispatcher.Enqueue(BuildMessage(host.Info, "Agent recovered", AlertType.Recovery, "Agent resumed sending monitoring data."));
                    }
                }
            }
        }
    }

    internal async Task HandleOfflineAsync(HostState host, int thresholdSeconds, CancellationToken ct, DateTime? nowUtc = null)
    {
        var currentTimeUtc = nowUtc ?? DateTime.UtcNow;
        _suppressionRetries.TryGetValue(host.Info.Hostname, out var retry);
        if (!_persistedOfflineSuppressions.Contains(host.Info.Hostname) &&
            databaseInitializationHealth.IsReady &&
            (retry is null || currentTimeUtc >= retry.NextAttemptUtc))
        {
            try
            {
                var cached = await suppressor.SetPersistedAsync(host.Info.Hostname, "AGENT", currentTimeUtc.AddMinutes(30), "Agent connectivity alert cooldown", "agent-offline", ct);
                if (!cached)
                {
                    DeferSuppressionRetry(host.Info.Hostname, currentTimeUtc, retry, "cache capacity limit");
                }
                else
                {
                    _persistedOfflineSuppressions.Add(host.Info.Hostname);
                    _suppressionRetries.Remove(host.Info.Hostname);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                DeferSuppressionRetry(host.Info.Hostname, currentTimeUtc, retry, ex.GetType().Name);
            }
        }

        if (_offlineHosts.Add(host.Info.Hostname))
        {
            dispatcher.Enqueue(BuildMessage(host.Info, "Agent offline", AlertType.Threshold, $"No monitoring data received for more than {thresholdSeconds} seconds."));
            logger.LogWarning("Monitoring agent {Host} is offline.", host.Info.Hostname);
        }
    }

    private void DeferSuppressionRetry(string hostname, DateTime currentTimeUtc, SuppressionRetryState? retry, string reason)
    {
        var failureCount = (retry?.FailureCount ?? 0) + 1;
        var exponent = Math.Min(failureCount - 1, 4);
        var retrySeconds = Math.Min(MaximumSuppressionRetrySeconds, InitialSuppressionRetrySeconds * (1 << exponent));
        _suppressionRetries[hostname] = new SuppressionRetryState(
            currentTimeUtc.AddSeconds(retrySeconds),
            failureCount);
        logger.LogWarning(
            "Agent offline suppression for {Host} could not be saved and will retry after {RetrySeconds} seconds ({Reason}).",
            hostname,
            retrySeconds,
            reason);
    }

    private static AlertMessage BuildMessage(MonitoringInfo info, string metric, AlertType type, string message) =>
        new(info.Hostname, info.Ip, info.Os, metric, 0, 0, message, type, DateTime.UtcNow);

    private sealed record SuppressionRetryState(DateTime NextAttemptUtc, int FailureCount);
}
