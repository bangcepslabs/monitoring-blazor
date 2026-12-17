using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertSuppressorTests
{
    [Fact]
    public void IsSuppressed_DoesNotCollideWhenHostAndMetricContainSeparator()
    {
        var suppressor = new AlertSuppressor(dbFactory: null!);
        var now = DateTime.UtcNow;
        suppressor.Set("host::segment", "CPU", now.AddMinutes(5), "test", "mute");

        Assert.False(suppressor.IsSuppressed("host", "segment::CPU", now, out _));
    }

    [Fact]
    public void List_RemovesExpiredEntriesAndKeepsActiveEntries()
    {
        var suppressor = new AlertSuppressor(dbFactory: null!);
        var now = DateTime.UtcNow;
        suppressor.Set("expired-node", "CPU", now.AddSeconds(-1), "expired", "mute");
        suppressor.Set("active-node", "CPU", now.AddMinutes(5), "active", "mute");

        var active = Assert.Single(suppressor.List());

        Assert.Equal("active-node", active.Hostname);
        Assert.False(suppressor.IsSuppressed("expired-node", "CPU", now, out _));
    }

    [Fact]
    public async Task Clear_RemovesPersistedSuppressionForNextProcess()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        var factory = new TestDbContextFactory(options);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync();
            db.AlertSuppressions.Add(new AlertSuppressionEntity
            {
                Hostname = "node-1",
                Metric = "AGENT",
                UntilUtc = DateTime.UtcNow.AddMinutes(30),
                Reason = "Agent connectivity alert cooldown",
                Kind = "agent-offline",
                CreatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var currentProcess = new AlertSuppressor(factory);
        await currentProcess.LoadAsync();
        Assert.True(currentProcess.IsSuppressed("node-1", "AGENT", DateTime.UtcNow, out _));

        Assert.True(await currentProcess.ClearAsync("node-1", "AGENT"));

        var nextProcess = new AlertSuppressor(factory);
        await nextProcess.LoadAsync();
        Assert.False(nextProcess.IsSuppressed("node-1", "AGENT", DateTime.UtcNow, out _));
    }

    [Fact]
    public async Task SetPersistedAsync_DoesNotPersistWhenMemoryCapacityIsFull()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        var factory = new TestDbContextFactory(options);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync();
        }

        var suppressor = new AlertSuppressor(factory);
        var untilUtc = DateTime.UtcNow.AddHours(1);
        for (var index = 0; index < 50_000; index++)
        {
            Assert.True(suppressor.Set($"host-{index}", "CPU", untilUtc, "capacity", "test"));
        }

        Assert.False(await suppressor.SetPersistedAsync("database-only", "CPU", untilUtc, "capacity", "test"));

        await using var verificationDb = factory.CreateDbContext();
        Assert.Empty(await verificationDb.AlertSuppressions.ToListAsync());
        Assert.False(suppressor.IsSuppressed("database-only", "CPU", DateTime.UtcNow, out _));
    }

    [Fact]
    public async Task SetPersistedAsync_ReleasesReservedCapacityWhenDatabaseWriteFails()
    {
        var suppressor = new AlertSuppressor(new ThrowingContextFactory());
        var untilUtc = DateTime.UtcNow.AddHours(1);
        for (var index = 0; index < 49_999; index++)
        {
            Assert.True(suppressor.Set($"host-{index}", "CPU", untilUtc, "capacity", "test"));
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            suppressor.SetPersistedAsync("failed-database-write", "CPU", untilUtc, "capacity", "test"));

        Assert.True(suppressor.Set("after-failure", "CPU", untilUtc, "capacity", "test"));
    }

    [Fact]
    public async Task SetPersistedAsync_SerializesConcurrentUpdatesForTheSameKey()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        var factory = new TestDbContextFactory(options);
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync();
        }

        var suppressor = new AlertSuppressor(factory);
        var baseUtc = DateTime.UtcNow;
        var updates = Enumerable.Range(1, 24)
            .Select(index => suppressor.SetPersistedAsync(
                "concurrent-node",
                "AGENT",
                baseUtc.AddMinutes(index),
                $"update-{index}",
                "agent-offline"));

        Assert.All(await Task.WhenAll(updates), Assert.True);

        await using var verificationDb = factory.CreateDbContext();
        var persisted = await verificationDb.AlertSuppressions.SingleAsync();
        Assert.True(suppressor.IsSuppressed("concurrent-node", "AGENT", baseUtc, out var cached));
        Assert.Equal(persisted.UntilUtc, cached!.UntilUtc);
        Assert.Equal(persisted.Reason, cached.Reason);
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

    private sealed class ThrowingContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        public MonitoringDbContext CreateDbContext() => throw new InvalidOperationException("Simulated database failure.");

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<MonitoringDbContext>(new InvalidOperationException("Simulated database failure."));
    }
}
