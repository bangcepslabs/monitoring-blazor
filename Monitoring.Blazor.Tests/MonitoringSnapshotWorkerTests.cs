using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringSnapshotWorkerTests
{
    [Fact]
    public async Task ExecuteAsync_WhenPersistenceRecovers_RetriesTheSameBatch()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        await using (var setupDb = new MonitoringDbContext(options))
        {
            await setupDb.Database.EnsureCreatedAsync();
        }

        var queue = MonitoringSnapshotQueueTestFactory.Create();
        var collectedUtc = DateTime.UtcNow;
        Assert.True(await queue.EnqueueAsync(new MonitoringInfo { Hostname = "node-1" }, collectedUtc));
        var factory = new FailingDbContextFactory(options, failureCount: 1);
        var healthState = new MonitoringHealthState();
        var worker = new MonitoringSnapshotWorker(
            queue,
            factory,
            NullLogger<MonitoringSnapshotWorker>.Instance,
            healthState,
            ReadyDatabaseInitializationHealthState(),
            TimeSpan.FromMilliseconds(10));

        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (!healthState.IsReady("snapshot-persistence", TimeSpan.FromMinutes(1)))
            {
                await Task.Delay(10, timeout.Token);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.Equal(1, factory.FailureCount);
        Assert.Equal(0, queue.PendingCount);
        Assert.Equal(0, queue.PersistenceFailureCount);
        Assert.NotNull(healthState.Get("snapshot-persistence").LastFailureUtc);
        await using var verificationDb = new MonitoringDbContext(options);
        var snapshot = await verificationDb.HostSnapshots.SingleAsync();
        Assert.Equal("node-1", snapshot.Hostname);
        Assert.Equal(collectedUtc, snapshot.CreatedUtc);
    }

    [Fact]
    public async Task ExecuteAsync_WhenPersistenceKeepsFailing_IncreasesRetryDelayUntilSuccess()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        await using (var setupDb = new MonitoringDbContext(options))
        {
            await setupDb.Database.EnsureCreatedAsync();
        }

        var queue = MonitoringSnapshotQueueTestFactory.Create();
        Assert.True(await queue.EnqueueAsync(new MonitoringInfo { Hostname = "node-1" }, DateTime.UtcNow));
        var factory = new FailingDbContextFactory(options, failureCount: 6);
        var logger = new RetryDelayLogger();
        var healthState = new MonitoringHealthState();
        var worker = new MonitoringSnapshotWorker(
            queue,
            factory,
            logger,
            healthState,
            ReadyDatabaseInitializationHealthState(),
            TimeSpan.FromMilliseconds(10));

        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (!healthState.IsReady("snapshot-persistence", TimeSpan.FromMinutes(1)))
            {
                await Task.Delay(10, timeout.Token);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.Equal(6, factory.FailureCount);
        Assert.Equal([0.01, 0.02, 0.04], logger.RetryDelaySeconds);
        await using var verificationDb = new MonitoringDbContext(options);
        Assert.Equal("node-1", (await verificationDb.HostSnapshots.SingleAsync()).Hostname);
    }

    [Fact]
    public async Task ExecuteAsync_PersistsCollectionTimeInsteadOfQueueDrainTime()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        var factory = new TestDbContextFactory(options);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync();
        }

        var collectedUtc = DateTime.UtcNow.AddMinutes(-3);
        var queue = MonitoringSnapshotQueueTestFactory.Create();
        Assert.True(await queue.EnqueueAsync(new MonitoringInfo { Hostname = "node-1" }, collectedUtc));
        var healthState = new MonitoringHealthState();
        var databaseInitializationHealth = new DatabaseInitializationHealthState();
        var worker = new MonitoringSnapshotWorker(
            queue,
            factory,
            NullLogger<MonitoringSnapshotWorker>.Instance,
            healthState,
            databaseInitializationHealth);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            Assert.Equal(1, queue.PendingCount);
            databaseInitializationHealth.MarkSucceeded();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (!healthState.IsReady("snapshot-persistence", TimeSpan.FromMinutes(1)))
            {
                await Task.Delay(10, timeout.Token);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        await using var verificationDb = factory.CreateDbContext();
        var snapshot = await verificationDb.HostSnapshots.SingleAsync();
        Assert.Equal(collectedUtc, snapshot.CreatedUtc);
    }

    private sealed class TestDbContextFactory(DbContextOptions<MonitoringDbContext> options)
        : IDbContextFactory<MonitoringDbContext>
    {
        public MonitoringDbContext CreateDbContext() => new(options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }

    private static DatabaseInitializationHealthState ReadyDatabaseInitializationHealthState()
    {
        var state = new DatabaseInitializationHealthState();
        state.MarkSucceeded();
        return state;
    }

    private sealed class FailingDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        private readonly DbContextOptions<MonitoringDbContext> _options;
        private readonly int _failureCount;
        private int _remainingFailures;

        public FailingDbContextFactory(DbContextOptions<MonitoringDbContext> options, int failureCount)
        {
            _options = options;
            _failureCount = failureCount;
            _remainingFailures = failureCount;
        }

        public int FailureCount => _failureCount - Volatile.Read(ref _remainingFailures);

        public MonitoringDbContext CreateDbContext() => new(_options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Decrement(ref _remainingFailures) >= 0)
            {
                throw new InvalidOperationException("Database unavailable.");
            }

            Interlocked.Exchange(ref _remainingFailures, 0);
            return Task.FromResult(CreateDbContext());
        }
    }

    private sealed class RetryDelayLogger : ILogger<MonitoringSnapshotWorker>
    {
        private readonly ConcurrentQueue<double> _retryDelaySeconds = new();

        public double[] RetryDelaySeconds => _retryDelaySeconds.ToArray();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> properties &&
                properties.FirstOrDefault(property => property.Key == "RetryDelaySeconds").Value is { } delay &&
                double.TryParse(Convert.ToString(delay, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            {
                _retryDelaySeconds.Enqueue(seconds);
            }
        }
    }
}
