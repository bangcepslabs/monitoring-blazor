using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class AlertWorker(
    AlertDispatcher dispatcher,
    AlertNotificationSender notificationSender,
    IDbContextFactory<MonitoringDbContext> dbFactory,
    ILogger<AlertWorker> logger,
    MonitoringHealthState healthState) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in dispatcher.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await SaveAlertAsync(message, stoppingToken);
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

    private async Task SaveAlertAsync(AlertMessage message, CancellationToken ct)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.AlertEvents.Add(new AlertEventEntity
            {
                Hostname = message.Hostname,
                Ip = message.Ip,
                Os = message.Os,
                Metric = message.Metric,
                Value = message.Value,
                Threshold = message.Threshold,
                Message = message.Message,
                Type = message.Type,
                TimestampUtc = message.TimestampUtc
            });
            await db.SaveChangesAsync(ct);
            healthState.MarkSuccess("alert-persistence");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to persist alert event.");
            healthState.MarkFailure("alert-persistence", ex);
        }
    }
}
