using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DataHealthCleanupServiceTests
{
    [Fact]
    public async Task CleanupAsyncDeletesExpiredRowsAndKeepsRowsInsideRetentionWindows()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        var factory = new TestDbContextFactory(options);
        var now = DateTime.UtcNow;
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync();
            db.HostSnapshots.AddRange(
                new HostSnapshotEntity { Hostname = "old", CreatedUtc = now.AddDays(-31) },
                new HostSnapshotEntity { Hostname = "recent", CreatedUtc = now.AddDays(-29) });
            db.AlertEvents.AddRange(
                new AlertEventEntity { Hostname = "old", TimestampUtc = now.AddDays(-91) },
                new AlertEventEntity { Hostname = "recent", TimestampUtc = now.AddDays(-89) });
            db.LogIpDailyStats.AddRange(
                new LogIpDailyStatEntity { ServerName = "old", Ip = "192.0.2.1", LogDate = DateOnly.FromDateTime(now.AddDays(-366)) },
                new LogIpDailyStatEntity { ServerName = "recent", Ip = "192.0.2.2", LogDate = DateOnly.FromDateTime(now.AddDays(-364)) });
            db.ApiMetricBuckets.AddRange(
                new ApiMetricBucketEntity { Path = "/old", BucketStartUtc = now.AddDays(-366) },
                new ApiMetricBucketEntity { Path = "/recent", BucketStartUtc = now.AddDays(-364) });
            db.AlertSuppressions.AddRange(
                new AlertSuppressionEntity { Hostname = "expired", Metric = "cpu", UntilUtc = now.AddSeconds(-1) },
                new AlertSuppressionEntity { Hostname = "active", Metric = "cpu", UntilUtc = now.AddDays(1) });
            await db.SaveChangesAsync();
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Monitoring:Retention:SnapshotDays"] = "30",
            ["Monitoring:Retention:AlertDays"] = "90",
            ["Monitoring:Retention:LogIpDailyStatDays"] = "365"
        }).Build();

        var service = new DataHealthCleanupService(factory, configuration);
        var result = await service.CleanupAsync();

        Assert.Equal(1, result.Snapshots);
        Assert.Equal(1, result.Alerts);
        Assert.Equal(1, result.Stats);
        Assert.Equal(1, result.ApiMetrics);
        Assert.Equal(1, result.Suppressions);

        await using var verificationDb = factory.CreateDbContext();
        Assert.Equal(["recent"], await verificationDb.HostSnapshots.Select(item => item.Hostname).ToListAsync());
        Assert.Equal(["recent"], await verificationDb.AlertEvents.Select(item => item.Hostname).ToListAsync());
        Assert.Equal(["recent"], await verificationDb.LogIpDailyStats.Select(item => item.ServerName).ToListAsync());
        Assert.Equal(["/recent"], await verificationDb.ApiMetricBuckets.Select(item => item.Path).ToListAsync());
        Assert.Equal(["active"], await verificationDb.AlertSuppressions.Select(item => item.Hostname).ToListAsync());
    }

    [Fact]
    public async Task CleanupAsyncUsesIndependentApiMetricRetentionWhenConfigured()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        var factory = new TestDbContextFactory(options);
        var now = DateTime.UtcNow;
        await using (var db = factory.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync();
            db.ApiMetricBuckets.AddRange(
                new ApiMetricBucketEntity { Path = "/expired", BucketStartUtc = now.AddDays(-61) },
                new ApiMetricBucketEntity { Path = "/retained", BucketStartUtc = now.AddDays(-59) });
            await db.SaveChangesAsync();
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Monitoring:Retention:LogIpDailyStatDays"] = "365",
            ["Monitoring:Retention:ApiMetricDays"] = "60"
        }).Build();

        var result = await new DataHealthCleanupService(factory, configuration).CleanupAsync();

        Assert.Equal(1, result.ApiMetrics);
        await using var verificationDb = factory.CreateDbContext();
        Assert.Equal(["/retained"], await verificationDb.ApiMetricBuckets.Select(item => item.Path).ToListAsync());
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
}
