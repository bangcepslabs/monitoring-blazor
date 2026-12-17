using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AgentConnectivityWorkerTests
{
    [Fact]
    public async Task HandleOfflineAsync_KeepsAlertFlowingAndDefersSuppressionUntilInitializationCompletes()
    {
        var dbFactory = new FailFirstContextFactory();
        var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
        var databaseInitializationHealth = new DatabaseInitializationHealthState();
        var worker = new AgentConnectivityWorker(
            monitorState: null!,
            dispatcher,
            new AlertSuppressor(dbFactory),
            new ConfigurationBuilder().Build(),
            databaseInitializationHealth,
            NullLogger<AgentConnectivityWorker>.Instance);
        var host = new HostState
        {
            Info = new MonitoringInfo { Hostname = "node-1", Ip = "10.0.0.1", Os = "Linux" },
            IsOnline = false
        };

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None);

        Assert.Equal(1, dispatcher.QueuedCount);
        Assert.Equal(0, dbFactory.CreationAttempts);

        databaseInitializationHealth.MarkSucceeded();
        var retryTimeUtc = DateTime.UtcNow;
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, retryTimeUtc);
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, retryTimeUtc.AddSeconds(30));

        Assert.Equal(2, dbFactory.CreationAttempts);
        Assert.Equal(1, dispatcher.QueuedCount);
        await using var db = await dbFactory.CreateDbContextAsync();
        Assert.Single(await db.AlertSuppressions.ToListAsync());
    }

    [Fact]
    public async Task HandleOfflineAsync_AlertsDuringDatabaseFailureAndRetriesSuppressionWithoutDuplicateAlert()
    {
        var dbFactory = new FailFirstContextFactory(failuresBeforeSuccess: 2);
        var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
        var databaseInitializationHealth = new DatabaseInitializationHealthState();
        databaseInitializationHealth.MarkSucceeded();
        var worker = new AgentConnectivityWorker(
            monitorState: null!,
            dispatcher,
            new AlertSuppressor(dbFactory),
            new ConfigurationBuilder().Build(),
            databaseInitializationHealth,
            NullLogger<AgentConnectivityWorker>.Instance);
        var host = new HostState
        {
            Info = new MonitoringInfo { Hostname = "node-1", Ip = "10.0.0.1", Os = "Linux" },
            IsOnline = false
        };

        var nowUtc = DateTime.UtcNow;
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc);
        Assert.Equal(1, dispatcher.QueuedCount);

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc);
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc.AddSeconds(29));
        Assert.Equal(1, dbFactory.CreationAttempts);

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc.AddSeconds(30));
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc.AddSeconds(89));
        Assert.Equal(2, dbFactory.CreationAttempts);

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc.AddSeconds(90));

        Assert.Equal(3, dbFactory.CreationAttempts);
        Assert.Equal(1, dispatcher.QueuedCount);
        await using var db = await dbFactory.CreateDbContextAsync();
        Assert.Single(await db.AlertSuppressions.ToListAsync());
    }

    [Fact]
    public async Task HandleOfflineAsync_RetriesSuppressionAfterCacheCapacityIsFreed()
    {
        var dbFactory = new FailFirstContextFactory(failuresBeforeSuccess: 0);
        var suppressor = new AlertSuppressor(dbFactory);
        var untilUtc = DateTime.UtcNow.AddHours(1);
        for (var index = 0; index < 50_000; index++)
        {
            Assert.True(suppressor.Set($"capacity-{index}", "CPU", untilUtc, "capacity", "test"));
        }

        var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
        var databaseInitializationHealth = new DatabaseInitializationHealthState();
        databaseInitializationHealth.MarkSucceeded();
        var worker = new AgentConnectivityWorker(
            monitorState: null!,
            dispatcher,
            suppressor,
            new ConfigurationBuilder().Build(),
            databaseInitializationHealth,
            NullLogger<AgentConnectivityWorker>.Instance);
        var host = new HostState
        {
            Info = new MonitoringInfo { Hostname = "node-1", Ip = "10.0.0.1", Os = "Linux" },
            IsOnline = false
        };
        var nowUtc = DateTime.UtcNow;

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc);
        Assert.Equal(0, dbFactory.CreationAttempts);
        Assert.Equal(1, dispatcher.QueuedCount);

        Assert.True(await suppressor.ClearAsync("capacity-0", "CPU"));
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc.AddSeconds(29));
        Assert.Equal(1, dbFactory.CreationAttempts);

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None, nowUtc.AddSeconds(30));
        Assert.Equal(2, dbFactory.CreationAttempts);
        Assert.Equal(1, dispatcher.QueuedCount);

        await using var db = await dbFactory.CreateDbContextAsync();
        Assert.Single(await db.AlertSuppressions.ToListAsync());
    }

    private sealed class FailFirstContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        private readonly DbContextOptions<MonitoringDbContext> _options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseInMemoryDatabase($"agent-connectivity-{Guid.NewGuid():N}")
            .Options;
        private int _attempts;
        private readonly int _failuresBeforeSuccess;

        public FailFirstContextFactory(int failuresBeforeSuccess = 1) => _failuresBeforeSuccess = failuresBeforeSuccess;

        public int CreationAttempts => Volatile.Read(ref _attempts);

        public MonitoringDbContext CreateDbContext()
        {
            if (Interlocked.Increment(ref _attempts) <= _failuresBeforeSuccess)
            {
                throw new InvalidOperationException("Simulated database outage.");
            }

            return new MonitoringDbContext(_options);
        }

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }
}
