using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Services;

public sealed class ServerMonitorWorker(
    ILogger<ServerMonitorWorker> logger,
    SystemInfoCollector collector,
    MonitorStateService state,
    MonitoringHealthState healthState) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var serverInfo = await collector.GetServerInfoAsync(stoppingToken);
                await state.UpdateServerAsync(serverInfo, stoppingToken);
                healthState.MarkSuccess("server-monitor");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Failed to collect server info ({ErrorType}).", ex.GetType().Name);
                healthState.MarkFailure("server-monitor", ex);
            }

            await timer.WaitForNextTickAsync(stoppingToken);
        }
    }
}
