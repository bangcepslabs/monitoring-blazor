namespace Monitoring.Blazor.Services;

public sealed class AlertWorker(
    AlertDispatcher dispatcher,
    IAlertNotificationSender notificationSender,
    AlertPersistenceService persistenceService,
    ILogger<AlertWorker> logger,
    MonitoringHealthState healthState,
    DatabaseInitializationHealthState databaseInitializationHealth) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await databaseInitializationHealth.WaitUntilReadyAsync(stoppingToken);
        await foreach (var message in dispatcher.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                var channels = notificationSender.GetConfiguredChannels();
                var persisted = await persistenceService.PersistAsync(message, channels, stoppingToken);
                if (persisted)
                {
                    healthState.MarkSuccess("alert-worker");
                    continue;
                }

                // Keep live alerts flowing during a database outage. They may be
                // delivered again if persistence later succeeds after a restart.
                await Task.WhenAll(channels.Select(channel => SendLiveFallbackAsync(message, channel, stoppingToken)));
                healthState.MarkFailure("alert-worker", new InvalidOperationException("Alert persistence is unavailable."));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Failed to process alert ({ErrorType}).", ex.GetType().Name);
                healthState.MarkFailure("alert-worker", new InvalidOperationException(ex.GetType().Name));
            }
        }
    }

    private async Task SendLiveFallbackAsync(AlertMessage message, string channel, CancellationToken ct)
    {
        try
        {
            await notificationSender.SendChannelAsync(message, channel, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Live alert delivery failed for channel {Channel} ({ErrorType}).", channel, ex.GetType().Name);
        }
    }
}
