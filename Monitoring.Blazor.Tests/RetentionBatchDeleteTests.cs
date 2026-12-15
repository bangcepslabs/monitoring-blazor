using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class RetentionBatchDeleteTests
{
    [Fact]
    public async Task DeleteAsync_DeletesExpiredRowsInBoundedBatchesAndKeepsRecentRows()
    {
        var commandCounter = new DeleteCommandCounter();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(commandCounter)
            .Options;
        await using var db = new MonitoringDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var cutoff = DateTime.UtcNow.AddDays(-30);
        db.HostSnapshots.AddRange(
            Enumerable.Range(0, 5).Select(index => new HostSnapshotEntity
            {
                Hostname = $"old-{index}",
                CreatedUtc = cutoff.AddDays(-1)
            }));
        db.HostSnapshots.Add(new HostSnapshotEntity { Hostname = "recent", CreatedUtc = cutoff.AddDays(1) });
        await db.SaveChangesAsync();

        var deleted = await RetentionBatchDelete.DeleteAsync(
            db.HostSnapshots.Where(item => item.CreatedUtc < cutoff),
            batchSize: 2);

        Assert.Equal(5, deleted);
        Assert.Equal(3, commandCounter.DeleteCommands);
        Assert.Equal(["recent"], await db.HostSnapshots.Select(item => item.Hostname).ToListAsync());
    }

    private sealed class DeleteCommandCounter : DbCommandInterceptor
    {
        private int _deleteCommands;

        public int DeleteCommands => Volatile.Read(ref _deleteCommands);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref _deleteCommands);
            }

            return ValueTask.FromResult(result);
        }
    }
}
