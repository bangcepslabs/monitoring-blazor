using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class PasswordResetEmailOutboxProcessor(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    PasswordResetEmailOutboxService outboxService,
    IPasswordResetEmailSender emailSender,
    ILogger<PasswordResetEmailOutboxProcessor> logger)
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
        var due = await db.PasswordResetEmailOutbox
            .Where(item => item.ProtectedPayload != null
                && item.CompletedUtc == null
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
            if (!await TryAcquireLeaseAsync(db, item, leaseId, DateTime.UtcNow + LeaseDuration, ct))
            {
                db.Entry(item).State = EntityState.Detached;
                continue;
            }

            processedCount++;
            try
            {
                var payload = outboxService.ReadPayload(item);
                if (payload.ExpiresUtc <= DateTime.UtcNow)
                {
                    if (await DiscardExpiredAsync(db, item, leaseId, ct))
                    {
                        logger.LogInformation("Password reset email outbox item {OutboxId} expired before delivery.", item.Id);
                    }
                    continue;
                }

                var result = await emailSender.SendPasswordResetEmailAsync(
                    payload.EmailAddress,
                    payload.ResetUrl,
                    payload.DisplayName,
                    ct);
                if (result == PasswordResetEmailSendResult.Disabled)
                {
                    if (await DeferWhileDisabledAsync(db, item, leaseId, ct))
                    {
                        logger.LogInformation("Password reset email outbox item {OutboxId} is deferred because email delivery is disabled.", item.Id);
                    }
                    continue;
                }

                await CompleteAsync(db, item, leaseId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                await RecordFailureAsync(db, item, leaseId, exception, ct);
            }
        }

        if (processedCount > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return processedCount;
    }

    private static async Task<bool> TryAcquireLeaseAsync(
        MonitoringDbContext db,
        PasswordResetEmailOutboxEntity item,
        Guid leaseId,
        DateTime lockedUntilUtc,
        CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        if (db.Database.IsRelational())
        {
            var updated = await db.PasswordResetEmailOutbox
                .Where(candidate => candidate.Id == item.Id
                    && candidate.ProtectedPayload != null
                    && candidate.CompletedUtc == null
                    && candidate.DeadLetteredUtc == null
                    && candidate.NextAttemptUtc <= nowUtc
                    && (candidate.LockedUntilUtc == null || candidate.LockedUntilUtc <= nowUtc))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(candidate => candidate.LeaseId, (Guid?)leaseId)
                    .SetProperty(candidate => candidate.LockedUntilUtc, (DateTime?)lockedUntilUtc), ct);
            if (updated == 0)
            {
                return false;
            }

            await db.Entry(item).ReloadAsync(ct);
        }

        item.LeaseId = leaseId;
        item.LockedUntilUtc = lockedUntilUtc;
        return true;
    }

    private async Task<bool> CompleteAsync(
        MonitoringDbContext db,
        PasswordResetEmailOutboxEntity item,
        Guid leaseId,
        CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        if (db.Database.IsRelational())
        {
            var updated = await db.PasswordResetEmailOutbox
                .Where(candidate => candidate.Id == item.Id && candidate.LeaseId == leaseId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(candidate => candidate.CompletedUtc, (DateTime?)nowUtc)
                    .SetProperty(candidate => candidate.ProtectedPayload, (string?)null)
                    .SetProperty(candidate => candidate.LastError, (string?)null)
                    .SetProperty(candidate => candidate.LeaseId, (Guid?)null)
                    .SetProperty(candidate => candidate.LockedUntilUtc, (DateTime?)null), ct);
            db.Entry(item).State = EntityState.Detached;
            return updated > 0;
        }

        item.CompletedUtc = nowUtc;
        item.ProtectedPayload = null;
        item.LastError = null;
        item.LeaseId = null;
        item.LockedUntilUtc = null;
        return true;
    }

    private async Task<bool> DeferWhileDisabledAsync(
        MonitoringDbContext db,
        PasswordResetEmailOutboxEntity item,
        Guid leaseId,
        CancellationToken ct)
    {
        var nextAttemptUtc = DateTime.UtcNow.AddMinutes(5);
        const string reason = "EmailDeliveryDisabled";
        if (db.Database.IsRelational())
        {
            var updated = await db.PasswordResetEmailOutbox
                .Where(candidate => candidate.Id == item.Id && candidate.LeaseId == leaseId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(candidate => candidate.NextAttemptUtc, nextAttemptUtc)
                    .SetProperty(candidate => candidate.LastError, reason)
                    .SetProperty(candidate => candidate.LeaseId, (Guid?)null)
                    .SetProperty(candidate => candidate.LockedUntilUtc, (DateTime?)null), ct);
            db.Entry(item).State = EntityState.Detached;
            return updated > 0;
        }

        item.NextAttemptUtc = nextAttemptUtc;
        item.LastError = reason;
        item.LeaseId = null;
        item.LockedUntilUtc = null;
        return true;
    }

    private async Task<bool> DiscardExpiredAsync(
        MonitoringDbContext db,
        PasswordResetEmailOutboxEntity item,
        Guid leaseId,
        CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        const string reason = "ResetTokenExpired";
        if (db.Database.IsRelational())
        {
            var updated = await db.PasswordResetEmailOutbox
                .Where(candidate => candidate.Id == item.Id && candidate.LeaseId == leaseId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(candidate => candidate.DeadLetteredUtc, (DateTime?)nowUtc)
                    .SetProperty(candidate => candidate.ProtectedPayload, (string?)null)
                    .SetProperty(candidate => candidate.LastError, reason)
                    .SetProperty(candidate => candidate.LeaseId, (Guid?)null)
                    .SetProperty(candidate => candidate.LockedUntilUtc, (DateTime?)null), ct);
            db.Entry(item).State = EntityState.Detached;
            return updated > 0;
        }

        item.DeadLetteredUtc = nowUtc;
        item.ProtectedPayload = null;
        item.LastError = reason;
        item.LeaseId = null;
        item.LockedUntilUtc = null;
        return true;
    }

    private async Task<bool> RecordFailureAsync(
        MonitoringDbContext db,
        PasswordResetEmailOutboxEntity item,
        Guid leaseId,
        Exception exception,
        CancellationToken ct)
    {
        var attemptCount = item.AttemptCount + 1;
        var nowUtc = DateTime.UtcNow;
        var deadLettered = attemptCount >= MaxAttempts;
        var nextAttemptUtc = deadLettered ? item.NextAttemptUtc : nowUtc + RetryDelays[attemptCount - 1];
        var errorType = exception.GetType().Name;
        var updated = true;
        if (db.Database.IsRelational())
        {
            var updatedRows = await db.PasswordResetEmailOutbox
                .Where(candidate => candidate.Id == item.Id && candidate.LeaseId == leaseId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(candidate => candidate.AttemptCount, attemptCount)
                    .SetProperty(candidate => candidate.LastError, errorType)
                    .SetProperty(candidate => candidate.NextAttemptUtc, nextAttemptUtc)
                    .SetProperty(candidate => candidate.DeadLetteredUtc, deadLettered ? (DateTime?)nowUtc : null)
                    .SetProperty(candidate => candidate.ProtectedPayload, deadLettered ? (string?)null : item.ProtectedPayload)
                    .SetProperty(candidate => candidate.LeaseId, (Guid?)null)
                    .SetProperty(candidate => candidate.LockedUntilUtc, (DateTime?)null), ct);
            updated = updatedRows > 0;
            db.Entry(item).State = EntityState.Detached;
        }
        else
        {
            item.AttemptCount = attemptCount;
            item.LastError = errorType;
            item.NextAttemptUtc = nextAttemptUtc;
            if (deadLettered)
            {
                item.DeadLetteredUtc = nowUtc;
                item.ProtectedPayload = null;
            }
            item.LeaseId = null;
            item.LockedUntilUtc = null;
        }

        if (!updated)
        {
            return false;
        }

        if (deadLettered)
        {
            logger.LogError(
                "Password reset email outbox item {OutboxId} was dead-lettered after {AttemptCount} attempts ({ErrorType}).",
                item.Id,
                attemptCount,
                errorType);
        }
        else
        {
            logger.LogWarning(
                "Password reset email outbox item {OutboxId} failed; attempt {AttemptCount} of {MaxAttempts} will retry at {NextAttemptUtc} ({ErrorType}).",
                item.Id,
                attemptCount,
                MaxAttempts,
                nextAttemptUtc,
                errorType);
        }

        return true;
    }
}

public sealed class PasswordResetEmailOutboxWorker(
    PasswordResetEmailOutboxProcessor processor,
    DatabaseInitializationHealthState databaseInitializationHealth,
    ILogger<PasswordResetEmailOutboxWorker> logger) : BackgroundService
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
            catch (Exception exception)
            {
                consecutiveFailures = Math.Min(consecutiveFailures + 1, 7);
                delay = WorkerRetryDelayPolicy.ForFailure(consecutiveFailures);
                logger.LogError(
                    "Password reset email outbox processing failed ({ErrorType}, SQL error {SqlErrorNumber}); it will retry in {RetryDelaySeconds} seconds.",
                    exception.GetType().Name,
                    SqlErrorDiagnostics.FindErrorNumber(exception),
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
