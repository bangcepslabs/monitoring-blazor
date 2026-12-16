using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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

        var queue = new MonitoringSnapshotQueue();
        var collectedUtc = DateTime.UtcNow;
        Assert.True(queue.Enqueue(new MonitoringInfo { Hostname = "node-1" }, collectedUtc));
        var factory = new FailingOnceDbContextFactory(options);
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
        Assert.Equal(0, queue.PersistenceFailureCount);
        Assert.NotNull(healthState.Get("snapshot-persistence").LastFailureUtc);
        await using var verificationDb = new MonitoringDbContext(options);
        var snapshot = await verificationDb.HostSnapshots.SingleAsync();
        Assert.Equal("node-1", snapshot.Hostname);
        Assert.Equal(collectedUtc, snapshot.CreatedUtc);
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
        var queue = new MonitoringSnapshotQueue();
        Assert.True(queue.Enqueue(new MonitoringInfo { Hostname = "node-1" }, collectedUtc));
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

    private sealed class FailingOnceDbContextFactory(DbContextOptions<MonitoringDbContext> options)
        : IDbContextFactory<MonitoringDbContext>
    {
        private int _failureCount = 1;

        public int FailureCount => 1 - Volatile.Read(ref _failureCount);

        public MonitoringDbContext CreateDbContext() => new(options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Exchange(ref _failureCount, 0) == 1)
            {
                throw new InvalidOperationException("Database unavailable.");
            }

            return Task.FromResult(CreateDbContext());
        }
    }
}
