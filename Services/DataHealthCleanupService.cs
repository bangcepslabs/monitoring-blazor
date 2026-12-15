using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public sealed class DataHealthCleanupService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IConfiguration configuration)
{
    public async Task<DataHealthCleanupResult> CleanupAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var snapshotCutoff = now.AddDays(-Math.Max(1, configuration.GetValue("Monitoring:Retention:SnapshotDays", 30)));
        var alertCutoff = now.AddDays(-Math.Max(1, configuration.GetValue("Monitoring:Retention:AlertDays", 90)));
        var statsCutoff = DateOnly.FromDateTime(now.AddDays(-Math.Max(1, configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365))));

        var snapshots = await RetentionBatchDelete.DeleteAsync(
            db.HostSnapshots.Where(item => item.CreatedUtc < snapshotCutoff), cancellationToken: cancellationToken);
        var alerts = await RetentionBatchDelete.DeleteAsync(
            db.AlertEvents.Where(item => item.TimestampUtc < alertCutoff), cancellationToken: cancellationToken);
        var stats = await RetentionBatchDelete.DeleteAsync(
            db.LogIpDailyStats.Where(item => item.LogDate < statsCutoff), cancellationToken: cancellationToken);
        var suppressions = await RetentionBatchDelete.DeleteAsync(
            db.AlertSuppressions.Where(item => item.UntilUtc <= now), cancellationToken: cancellationToken);

        return new DataHealthCleanupResult(snapshots, alerts, stats, suppressions, now);
    }
}

public sealed record DataHealthCleanupResult(
    int Snapshots,
    int Alerts,
    int Stats,
    int Suppressions,
    DateTime CompletedUtc);
