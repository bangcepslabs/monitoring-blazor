using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public sealed class DataRetentionWorker(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IConfiguration configuration,
    DatabaseInitializationHealthState databaseInitializationHealth,
    ILogger<DataRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await databaseInitializationHealth.WaitUntilReadyAsync(stoppingToken);
        var intervalMinutes = Math.Max(5, configuration.GetValue("Monitoring:Retention:CleanupIntervalMinutes", 60));
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(intervalMinutes));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CleanupAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Retention cleanup failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        var snapshotDays = Math.Max(1, configuration.GetValue("Monitoring:Retention:SnapshotDays", 30));
        var alertDays = Math.Max(1, configuration.GetValue("Monitoring:Retention:AlertDays", 90));
        var logStatsDays = Math.Max(1, configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365));

        var snapshotCutoff = DateTime.UtcNow.AddDays(-snapshotDays);
        var alertCutoff = DateTime.UtcNow.AddDays(-alertDays);
        var logStatsCutoff = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-logStatsDays));

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var snapshotsDeleted = await RetentionBatchDelete.DeleteAsync(
            db.HostSnapshots.Where(x => x.CreatedUtc < snapshotCutoff), cancellationToken: ct);
        var alertsDeleted = await RetentionBatchDelete.DeleteAsync(
            db.AlertEvents.Where(x => x.TimestampUtc < alertCutoff), cancellationToken: ct);
        var alertDeliveriesDeleted = await RetentionBatchDelete.DeleteAsync(
            db.AlertNotificationOutbox.Where(x => x.CreatedUtc < alertCutoff && (x.CompletedUtc != null || x.DeadLetteredUtc != null)),
            cancellationToken: ct);
        var passwordResetDeliveriesDeleted = await RetentionBatchDelete.DeleteAsync(
            db.PasswordResetEmailOutbox.Where(x => x.CreatedUtc < alertCutoff && (x.CompletedUtc != null || x.DeadLetteredUtc != null)),
            cancellationToken: ct);
        var logStatsDeleted = await RetentionBatchDelete.DeleteAsync(
            db.LogIpDailyStats.Where(x => x.LogDate < logStatsCutoff), cancellationToken: ct);
        var apiMetricCutoff = DateTime.UtcNow.AddDays(-DataRetentionPolicy.GetApiMetricDays(configuration));
        var apiMetricsDeleted = await RetentionBatchDelete.DeleteAsync(
            db.ApiMetricBuckets.Where(x => x.BucketStartUtc < apiMetricCutoff), cancellationToken: ct);
        var suppressionsDeleted = await RetentionBatchDelete.DeleteAsync(
            db.AlertSuppressions.Where(x => x.UntilUtc <= DateTime.UtcNow), cancellationToken: ct);

        logger.LogInformation(
            "Retention cleanup done. Snapshots {Snapshots}, Alerts {Alerts}, AlertDeliveries {AlertDeliveries}, PasswordResetDeliveries {PasswordResetDeliveries}, LogStats {LogStats}, ApiMetrics {ApiMetrics}, Suppressions {Suppressions}.",
            snapshotsDeleted,
            alertsDeleted,
            alertDeliveriesDeleted,
            passwordResetDeliveriesDeleted,
            logStatsDeleted,
            apiMetricsDeleted,
            suppressionsDeleted);
    }
}
