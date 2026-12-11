using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DatabaseStartupRetryTests
{
    [Fact]
    public async Task SqlServerExecutionStrategy_RetriesTransientStartupFailure()
    {
        var options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseSqlServer("Server=127.0.0.1,14331;Database=master;User Id=sa;Password=not-used;TrustServerCertificate=True;Encrypt=False")
            .Options;
        await using var db = new MonitoringDbContext(options);
        var attempts = 0;

        await DatabaseStartupInitializer.ExecuteWithRetryAsync(db, _ =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new TimeoutException("Simulated transient startup failure.");
            }

            return Task.CompletedTask;
        }, maxRetryCount: 2, maxRetryDelay: TimeSpan.FromMilliseconds(10));

        Assert.Equal(2, attempts);
    }
}
