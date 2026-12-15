using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static class AdminMonitoringEndpointExtensions
{
    internal const string DatabaseTableSizeQuery = """
WITH TableRows AS (
    SELECT object_id, SUM(rows) AS [RowCount]
    FROM sys.partitions
    WHERE index_id IN (0, 1)
    GROUP BY object_id
), TablePages AS (
    SELECT p.object_id, SUM(a.total_pages) AS TotalPages
    FROM sys.partitions p
    JOIN sys.allocation_units a ON
        (a.type IN (1, 3) AND a.container_id = p.hobt_id)
        OR (a.type = 2 AND a.container_id = p.partition_id)
    GROUP BY p.object_id
)
SELECT t.name AS TableName,
       COALESCE(r.[RowCount], CONVERT(bigint, 0)) AS [RowCount],
       CAST(COALESCE(s.TotalPages, 0) * 8.0 / 1024 AS decimal(12,2)) AS SizeMb
FROM sys.tables t
LEFT JOIN TableRows r ON r.object_id = t.object_id
LEFT JOIN TablePages s ON s.object_id = t.object_id
WHERE t.name IN ('HostSnapshots', 'AlertEvents', 'LogIpDailyStats', 'AlertSuppressions', 'ApiMetricBuckets',
                 'MemberSessions', 'MemberLoginAttempts', 'MemberAuditLogs', 'PasswordResetRequests',
                 'MemberRecoveryCodes', 'AlertNotificationOutbox', 'PasswordResetEmailOutbox')
ORDER BY SizeMb DESC
""";

    public static WebApplication MapAdminMonitoringEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/data-health", async (
            IDbContextFactory<MonitoringDbContext> dbFactory,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var tables = await db.DatabaseTableSizes.FromSqlRaw(DatabaseTableSizeQuery).AsNoTracking().ToListAsync(ct);
            return Results.Ok(new
            {
                tables,
                retention = new
                {
                    snapshotDays = configuration.GetValue("Monitoring:Retention:SnapshotDays", 30),
                    alertDays = configuration.GetValue("Monitoring:Retention:AlertDays", 90),
                    logIpDailyStatDays = configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365),
                    apiMetricDays = configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365),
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
