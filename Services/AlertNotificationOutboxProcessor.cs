using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class AlertNotificationOutboxProcessor(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IAlertNotificationSender notificationSender,
    ILogger<AlertNotificationOutboxProcessor> logger,
    MonitoringHealthState healthState)
{
    public const int MaxAttempts = 5;
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(15),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15)
    ];

    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var nowUtc = DateTime.UtcNow;
        var due = await db.AlertNotificationOutbox
            .Where(item => item.CompletedUtc == null && item.DeadLetteredUtc == null && item.NextAttemptUtc <= nowUtc)
            .OrderBy(item => item.NextAttemptUtc)
            .ThenBy(item => item.Id)
            .Take(50)
            .ToListAsync(ct);

        foreach (var item in due)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var message = JsonSerializer.Deserialize<AlertMessage>(item.PayloadJson)
                    ?? throw new JsonException("Alert payload was empty.");
                await notificationSender.SendChannelAsync(message, item.Channel, ct);
                item.CompletedUtc = DateTime.UtcNow;
                item.LastError = null;
                healthState.MarkSuccess("alert-delivery");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                item.AttemptCount++;
                item.LastError = ex.GetType().Name;
                if (item.AttemptCount >= MaxAttempts)
                {
                    item.DeadLetteredUtc = DateTime.UtcNow;
                    logger.LogError(
                        "Alert {AlertId} delivery to {Channel} was dead-lettered after {AttemptCount} attempts ({ErrorType}).",
                        item.AlertId,
                        item.Channel,
                        item.AttemptCount,
                        item.LastError);
                }
                else
                {
                    item.NextAttemptUtc = DateTime.UtcNow + RetryDelays[item.AttemptCount - 1];
                    logger.LogWarning(
                        "Alert {AlertId} delivery to {Channel} failed; attempt {AttemptCount} of {MaxAttempts} will retry at {NextAttemptUtc} ({ErrorType}).",
                        item.AlertId,
                        item.Channel,
                        item.AttemptCount,
                        MaxAttempts,
                        item.NextAttemptUtc,
                        item.LastError);
                }
                healthState.MarkFailure("alert-delivery", new InvalidOperationException(item.LastError));
            }
        }

        if (due.Count > 0)
            await db.SaveChangesAsync(ct);
        return due.Count;
    }
}

public sealed class AlertNotificationOutboxWorker(
    AlertNotificationOutboxProcessor processor,
    ILogger<AlertNotificationOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                await processor.ProcessDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError("Alert notification outbox processing failed ({ErrorType}); it will retry on the next poll.", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
