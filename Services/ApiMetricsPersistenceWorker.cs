using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class ApiMetricsPersistenceWorker(
    ApiMetricsState metrics,
    IDbContextFactory<MonitoringDbContext> dbFactory,
    MonitoringHealthState healthState,
    DatabaseInitializationHealthState databaseInitializationHealth,
    ILogger<ApiMetricsPersistenceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await databaseInitializationHealth.WaitUntilReadyAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await PersistAsync(stoppingToken);
                healthState.MarkSuccess("api-metrics-persistence");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                healthState.MarkFailure("api-metrics-persistence", ex);
                logger.LogWarning("Failed to persist API metrics ({ErrorType}).", ex.GetType().Name);
            }
        }
    }

    private async Task PersistAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var bucket = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        var snapshot = metrics.TakeSnapshotAndReset();
        if (snapshot.Count == 0)
        {
            return;
        }

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            foreach (var metric in snapshot)
            {
                var totalMs = (long)Math.Round(metric.AverageMs * metric.Requests);
                if (db.Database.IsSqlServer())
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        MERGE [dbo].[ApiMetricBuckets] WITH (HOLDLOCK) AS target
                        USING (VALUES ({bucket}, {metric.Path}, {metric.Requests}, {metric.Errors}, {totalMs}))
                            AS source ([BucketStartUtc], [Path], [Requests], [Errors], [TotalMs])
                        ON target.[BucketStartUtc] = source.[BucketStartUtc]
                            AND target.[Path] = source.[Path]
                        WHEN MATCHED THEN
                            UPDATE SET
                                [Requests] = target.[Requests] + source.[Requests],
                                [Errors] = target.[Errors] + source.[Errors],
                                [TotalMs] = target.[TotalMs] + source.[TotalMs]
                        WHEN NOT MATCHED BY TARGET THEN
                            INSERT ([BucketStartUtc], [Path], [Requests], [Errors], [TotalMs])
                            VALUES (source.[BucketStartUtc], source.[Path], source.[Requests], source.[Errors], source.[TotalMs]);
                        """, ct);
                }
                else
                {
                    var row = await db.ApiMetricBuckets.SingleOrDefaultAsync(
                        x => x.BucketStartUtc == bucket && x.Path == metric.Path,
                        ct);
                    if (row is null)
                    {
                        db.ApiMetricBuckets.Add(new ApiMetricBucketEntity
                        {
                            BucketStartUtc = bucket,
                            Path = metric.Path,
                            Requests = metric.Requests,
                            Errors = metric.Errors,
                            TotalMs = totalMs
                        });
                    }
                    else
                    {
                        row.Requests += metric.Requests;
                        row.Errors += metric.Errors;
                        row.TotalMs += totalMs;
                    }
                }
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            metrics.Restore(snapshot);
            throw;
        }
    }
}
