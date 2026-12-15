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
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None);
        await worker.HandleOfflineAsync(host, 15, CancellationToken.None);

        Assert.Equal(2, dbFactory.CreationAttempts);
        Assert.Equal(1, dispatcher.QueuedCount);
        await using var db = await dbFactory.CreateDbContextAsync();
        Assert.Single(await db.AlertSuppressions.ToListAsync());
    }

    [Fact]
    public async Task HandleOfflineAsync_AlertsDuringDatabaseFailureAndRetriesSuppressionWithoutDuplicateAlert()
    {
        var dbFactory = new FailFirstContextFactory();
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

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None);
        Assert.Equal(1, dispatcher.QueuedCount);

        await worker.HandleOfflineAsync(host, 15, CancellationToken.None);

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

        public int CreationAttempts => Volatile.Read(ref _attempts);

        public MonitoringDbContext CreateDbContext()
        {
            if (Interlocked.Increment(ref _attempts) == 1)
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
