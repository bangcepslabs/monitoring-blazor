using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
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
    public void GetSnapshot_OrdersEqualRequestCountsByPath()
    {
        var metrics = new ApiMetricsState();

        metrics.Record("/api/zeta", 200, 1);
        metrics.Record("/api/Alpha", 200, 1);
        metrics.Record("/api/beta", 200, 1);

        Assert.Equal(
            ["/api/Alpha", "/api/beta", "/api/zeta"],
            metrics.GetSnapshot().Select(snapshot => snapshot.Path));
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
    public async Task ApiMetricsMiddleware_RecordsUnhandledApiExceptionsAsServerErrors()
    {
        var metrics = new ApiMetricsState();
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/test";
        var middleware = new ApiMetricsMiddleware(
            _ => Task.FromException(new InvalidOperationException("test failure")),
            metrics,
            NullLogger<ApiMetricsMiddleware>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(context));

        var snapshot = Assert.Single(metrics.GetSnapshot());
        Assert.Equal("/api/_unmatched", snapshot.Path);
        Assert.Equal(1, snapshot.Requests);
        Assert.Equal(1, snapshot.Errors);
    }

    [Fact]
    public async Task ApiMetricsMiddleware_RecordsCompletedResponseStatus()
    {
        var metrics = new ApiMetricsState();
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        var middleware = new ApiMetricsMiddleware(
            httpContext =>
            {
                httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return Task.CompletedTask;
            },
            metrics,
            NullLogger<ApiMetricsMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        var snapshot = Assert.Single(metrics.GetSnapshot());
        Assert.Equal(1, snapshot.Errors);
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

    [Fact]
    public async Task PersistenceFailure_RestoresMetricsForTheNextAttempt()
    {
        using var factory = new FailOnceDbContextFactory();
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

        metrics.Record("/api/monitor/all", 503, 37);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => (Task)persist!.Invoke(worker, [CancellationToken.None])!);

        var restored = Assert.Single(metrics.GetSnapshot());
        Assert.Equal(1, restored.Requests);
        Assert.Equal(1, restored.Errors);
        Assert.Equal(37, restored.AverageMs);

        await ((Task)persist.Invoke(worker, [CancellationToken.None])!);

        await using var verificationDb = await factory.CreateDbContextAsync();
        var bucket = await verificationDb.ApiMetricBuckets.SingleAsync();
        Assert.Equal(1, bucket.Requests);
        Assert.Equal(1, bucket.Errors);
        Assert.Equal(37, bucket.TotalMs);
        Assert.Empty(metrics.GetSnapshot());
    }

    private sealed class FailOnceDbContextFactory : IDbContextFactory<MonitoringDbContext>, IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly DbContextOptions<MonitoringDbContext> _options;
        private int _failNextContextCreation = 1;

        public FailOnceDbContextFactory()
        {
            _connection.Open();
            _options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlite(_connection)
                .Options;
            using var db = new MonitoringDbContext(_options);
            db.Database.EnsureCreated();
        }

        public MonitoringDbContext CreateDbContext()
        {
            if (Interlocked.Exchange(ref _failNextContextCreation, 0) == 1)
            {
                throw new InvalidOperationException("Synthetic database unavailability.");
            }

            return new MonitoringDbContext(_options);
        }

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }

        public void Dispose() => _connection.Dispose();
    }
}
