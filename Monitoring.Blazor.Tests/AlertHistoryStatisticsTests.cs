using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertHistoryStatisticsTests
{
    [Fact]
    public async Task LoadAsync_GroupsFilteredAlertsAndCountsUnknownTypesInTotal()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        await using var db = new MonitoringDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.AlertEvents.AddRange(
            new AlertEventEntity { Hostname = "node-a", Type = AlertType.Threshold },
            new AlertEventEntity { Hostname = "node-a", Type = AlertType.Threshold },
            new AlertEventEntity { Hostname = "node-b", Type = AlertType.Recovery },
            new AlertEventEntity { Hostname = "node-a", Type = AlertType.Anomaly },
            new AlertEventEntity { Hostname = "node-a", Type = (AlertType)99 });
        await db.SaveChangesAsync();

        var filtered = db.AlertEvents.Where(alert => alert.Hostname == "node-a");
        var counts = await AlertHistoryStatistics.LoadAsync(filtered);

        Assert.Equal(4, counts.Total);
        Assert.Equal(2, counts.Threshold);
        Assert.Equal(0, counts.Recovery);
        Assert.Equal(1, counts.Anomaly);
    }
}
