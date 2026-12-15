using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class EventTimelineServiceTests
{
    [Fact]
    public async Task GetRecentEventsAsync_UsesOneDatabaseQueryForCombinedTimeline()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var commandCounter = new SelectCommandCounter();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(commandCounter)
            .Options;
        await using (var db = new MonitoringDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var now = DateTime.UtcNow;
            db.AlertEvents.AddRange(
                new AlertEventEntity { Hostname = "node", Metric = "cpu", Message = "alert", Type = AlertType.Threshold, TimestampUtc = now },
                new AlertEventEntity { Hostname = "node", Metric = "memory", Message = "older alert", Type = AlertType.Threshold, TimestampUtc = now.AddMinutes(-1) });
            db.MemberLoginAttempts.Add(new MemberLoginAttemptEntity { UserName = "operator", Reason = "login", IpAddress = "192.0.2.4", Success = true, CreatedUtc = now });
            db.MemberAuditLogs.Add(new MemberAuditLogEntity { ActorUserName = "operator", Action = "settings_changed", Details = "settings", Success = true, CreatedUtc = now });
            await db.SaveChangesAsync();
        }
        commandCounter.Reset();

        var service = new EventTimelineService(new TestDbContextFactory(options));
        var userEvents = await service.GetRecentEventsAsync(take: 3);
        Assert.All(userEvents, item => Assert.Equal("Alert", item.Category));
        Assert.DoesNotContain("MemberLoginAttempts", commandCounter.LastSelectCommand, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MemberAuditLogs", commandCounter.LastSelectCommand, StringComparison.OrdinalIgnoreCase);

        commandCounter.Reset();
        var events = await service.GetRecentEventsAsync(take: 3, includeSecurityEvents: true);

        Assert.Collection(events,
            item => Assert.Equal("Alert", item.Category),
            item => Assert.Equal("Login", item.Category),
            item => Assert.Equal("Audit", item.Category));
        Assert.Equal(1, commandCounter.SelectCount);
        Assert.Equal(4, commandCounter.LastSelectCommand.Split("LIMIT", StringSplitOptions.None).Length - 1);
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

    private sealed class SelectCommandCounter : DbCommandInterceptor
    {
        private int _selectCount;

        public int SelectCount => Volatile.Read(ref _selectCount);
        public string LastSelectCommand { get; private set; } = string.Empty;

        public void Reset()
        {
            Interlocked.Exchange(ref _selectCount, 0);
            LastSelectCommand = string.Empty;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                LastSelectCommand = command.CommandText;
                Interlocked.Increment(ref _selectCount);
            }

            return ValueTask.FromResult(result);
        }
    }
}
