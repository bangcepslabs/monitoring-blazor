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
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(3);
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
            .Where(item => item.CompletedUtc == null
                && item.DeadLetteredUtc == null
                && item.NextAttemptUtc <= nowUtc
                && (item.LockedUntilUtc == null || item.LockedUntilUtc <= nowUtc))
            .OrderBy(item => item.NextAttemptUtc)
            .ThenBy(item => item.Id)
            .Take(50)
            .ToListAsync(ct);

        var processedCount = 0;
        foreach (var item in due)
        {
            ct.ThrowIfCancellationRequested();
            var leaseId = Guid.NewGuid();
            var lockedUntilUtc = DateTime.UtcNow + LeaseDuration;
            if (!await TryAcquireLeaseAsync(db, item, leaseId, lockedUntilUtc, ct))
            {
                db.Entry(item).State = EntityState.Detached;
                continue;
            }

            processedCount++;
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

            item.LeaseId = null;
            item.LockedUntilUtc = null;
            await db.SaveChangesAsync(ct);
        }

        return processedCount;
    }

    private static async Task<bool> TryAcquireLeaseAsync(
        MonitoringDbContext db,
        AlertNotificationOutboxEntity item,
        Guid leaseId,
        DateTime lockedUntilUtc,
        CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        if (db.Database.IsSqlServer())
        {
            var updated = await db.AlertNotificationOutbox
                .Where(candidate => candidate.Id == item.Id
                    && candidate.CompletedUtc == null
                    && candidate.DeadLetteredUtc == null
                    && candidate.NextAttemptUtc <= nowUtc
                    && (candidate.LockedUntilUtc == null || candidate.LockedUntilUtc <= nowUtc))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(candidate => candidate.LeaseId, (Guid?)leaseId)
                    .SetProperty(candidate => candidate.LockedUntilUtc, (DateTime?)lockedUntilUtc), ct);
            if (updated == 0)
                return false;

            await db.Entry(item).ReloadAsync(ct);
        }

        item.LeaseId = leaseId;
        item.LockedUntilUtc = lockedUntilUtc;
        return true;
    }
}

public sealed class AlertNotificationOutboxWorker(
    AlertNotificationOutboxProcessor processor,
    DatabaseInitializationHealthState databaseInitializationHealth,
    ILogger<AlertNotificationOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await databaseInitializationHealth.WaitUntilReadyAsync(stoppingToken);
        var consecutiveFailures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(WorkerRetryDelayPolicy.PollIntervalSeconds);
            try
            {
                await processor.ProcessDueAsync(stoppingToken);
                consecutiveFailures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                consecutiveFailures = Math.Min(consecutiveFailures + 1, 7);
                delay = WorkerRetryDelayPolicy.ForFailure(consecutiveFailures);
                logger.LogError(
                    "Alert notification outbox processing failed ({ErrorType}, SQL error {SqlErrorNumber}); it will retry in {RetryDelaySeconds} seconds.",
                    ex.GetType().Name,
                    SqlErrorDiagnostics.FindErrorNumber(ex),
                    delay.TotalSeconds);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
