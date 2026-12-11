using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class TopIpAccessQueryTests
{
    [Fact]
    public async Task QueryTopIpGroupsAsync_ReturnsOnlyTopRowsPerServerWithStableTieOrdering()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        await using var db = new MonitoringDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.LogIpDailyStats.AddRange(
            CreateStat("server-b", "192.0.2.3", 20),
            CreateStat("server-b", "192.0.2.1", 20),
            CreateStat("server-b", "192.0.2.2", 10),
            CreateStat("server-a", "198.51.100.2", 30),
            CreateStat("server-a", "198.51.100.1", 5));
        await db.SaveChangesAsync();

        var rows = await LogEndpointExtensions.QueryTopIpGroupsAsync(db.LogIpDailyStats, 2, CancellationToken.None);

        Assert.Collection(rows,
            group =>
            {
                Assert.Equal("server-a", group.ServerName);
                Assert.Equal(["198.51.100.2", "198.51.100.1"], group.Items.Select(item => item.Ip));
            },
            group =>
            {
                Assert.Equal("server-b", group.ServerName);
                Assert.Equal(["192.0.2.1", "192.0.2.3"], group.Items.Select(item => item.Ip));
            });
    }

    private static LogIpDailyStatEntity CreateStat(string serverName, string ip, long requestCount) => new()
    {
        ServerName = serverName,
        LogDate = new DateOnly(2026, 12, 11),
        Ip = ip,
        RequestCount = requestCount
    };
}
