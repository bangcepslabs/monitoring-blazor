namespace Monitoring.Blazor.Services;

public sealed class AlertWorker(
    AlertDispatcher dispatcher,
    AlertNotificationSender notificationSender,
    AlertPersistenceService persistenceService,
    ILogger<AlertWorker> logger,
    MonitoringHealthState healthState) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in dispatcher.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await persistenceService.PersistAsync(message, stoppingToken);
                await notificationSender.SendAsync(message, stoppingToken);
                healthState.MarkSuccess("alert-worker");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to send alert.");
                healthState.MarkFailure("alert-worker", ex);
            }
        }
    }
}
