using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ApiMetricsStateTests
{
    [Fact]
    public void Record_AggregatesRequestsErrorsAndAverageDuration()
    {
        var metrics = new ApiMetricsState();

        metrics.Record("/api/monitor/all", 200, 10);
        metrics.Record("/api/monitor/all", 500, 30);

        var snapshot = Assert.Single(metrics.GetSnapshot());
        Assert.Equal(2, snapshot.Requests);
        Assert.Equal(1, snapshot.Errors);
        Assert.Equal(20, snapshot.AverageMs);
    }

    [Fact]
    public void GetSnapshot_OrdersEndpointsByRequestCount()
    {
        var metrics = new ApiMetricsState();

        metrics.Record("/api/one", 200, 1);
        metrics.Record("/api/two", 200, 1);
        metrics.Record("/api/two", 200, 1);

        var snapshot = metrics.GetSnapshot();
        Assert.Equal("/api/two", snapshot[0].Path);
        Assert.Equal("/api/one", snapshot[1].Path);
    }

    [Fact]
    public void Record_LimitsUniquePathsAndPreservesAllRequestCounts()
    {
        var metrics = new ApiMetricsState();

        for (var index = 0; index < 2_000; index++)
        {
            metrics.Record($"/api/unmatched/{index}", 404, 1);
        }

        var snapshot = metrics.GetSnapshot();
        Assert.Equal(500, snapshot.Count);
        Assert.Equal(2_000, snapshot.Sum(item => item.Requests));
        Assert.Contains(snapshot, item => item.Path == "/api/_other");
    }

    [Fact]
    public void Restore_MergesFailedSnapshotWithRequestsRecordedSinceReset()
    {
        var metrics = new ApiMetricsState();
        metrics.Record("/api/monitor/all", 200, 10);
        var failedBatch = metrics.TakeSnapshotAndReset();

        metrics.Record("/api/monitor/all", 500, 30);
        metrics.Restore(failedBatch);

        var snapshot = Assert.Single(metrics.GetSnapshot());
        Assert.Equal(2, snapshot.Requests);
        Assert.Equal(1, snapshot.Errors);
        Assert.Equal(20, snapshot.AverageMs);
    }

    [Fact]
    public async Task PersistenceAccumulatesMultipleSnapshotsIntoTheSameHourlyBucket()
    {
        using var factory = new TestDbContextFactory();
        await using (var setupDb = await factory.CreateDbContextAsync())
        {
            await setupDb.Database.EnsureCreatedAsync();
        }

        var metrics = new ApiMetricsState();
        var worker = new ApiMetricsPersistenceWorker(
            metrics,
            factory,
            new MonitoringHealthState(),
            new DatabaseInitializationHealthState(),
            NullLogger<ApiMetricsPersistenceWorker>.Instance);
        var persist = typeof(ApiMetricsPersistenceWorker).GetMethod(
            "PersistAsync",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(persist);

        metrics.Record("/api/monitor/all", 200, 10);
        await ((Task)persist!.Invoke(worker, [CancellationToken.None])!);
        metrics.Record("/api/monitor/all", 500, 30);
        await ((Task)persist.Invoke(worker, [CancellationToken.None])!);

        await using var verificationDb = await factory.CreateDbContextAsync();
        var bucket = await verificationDb.ApiMetricBuckets.SingleAsync();
        Assert.Equal(2, bucket.Requests);
        Assert.Equal(1, bucket.Errors);
        Assert.Equal(40, bucket.TotalMs);
    }
}
