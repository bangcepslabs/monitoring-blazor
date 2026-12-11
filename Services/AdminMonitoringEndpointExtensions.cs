using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static class AdminMonitoringEndpointExtensions
{
    public static WebApplication MapAdminMonitoringEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/data-health", async (
            IDbContextFactory<MonitoringDbContext> dbFactory,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var tables = await db.DatabaseTableSizes.FromSqlRaw("""
SELECT t.name AS TableName,
       SUM(p.rows) AS RowCount,
       CAST(SUM(a.total_pages) * 8.0 / 1024 AS decimal(12,2)) AS SizeMb
FROM sys.tables t
JOIN sys.indexes i ON t.object_id = i.object_id
JOIN sys.partitions p ON i.object_id = p.object_id AND i.index_id = p.index_id
JOIN sys.allocation_units a ON p.partition_id = a.container_id
WHERE t.name IN ('HostSnapshots', 'AlertEvents', 'LogIpDailyStats', 'AlertSuppressions', 'ApiMetricBuckets')
GROUP BY t.name
ORDER BY SizeMb DESC
""").AsNoTracking().ToListAsync(ct);
            return Results.Ok(new
            {
                tables,
                retention = new
                {
                    snapshotDays = configuration.GetValue("Monitoring:Retention:SnapshotDays", 30),
                    alertDays = configuration.GetValue("Monitoring:Retention:AlertDays", 90),
                    logIpDailyStatDays = configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365),
                    cleanupIntervalMinutes = configuration.GetValue("Monitoring:Retention:CleanupIntervalMinutes", 60)
                }
            });
        });

        app.MapGet("/api/admin/metrics", (ApiMetricsState metrics) => Results.Ok(metrics.GetSnapshot()));

        app.MapPost("/api/admin/data-health/cleanup", async (
            DataHealthCleanupService cleanupService,
            CancellationToken ct) =>
        {
            var result = await cleanupService.CleanupAsync(ct);
            return Results.Ok(result);
        });

        return app;
    }
}
