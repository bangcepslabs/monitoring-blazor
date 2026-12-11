using System.Collections;
using System.Reflection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringSchemaMigrationPlanTests
{
    [Fact]
    public void UnversionedDatabaseStartsWithLegacySchemaBaseline()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");

        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var pending = Assert.IsAssignableFrom<IEnumerable>(getPending!.Invoke(null, [0]));
        var first = pending.Cast<object>().First();
        Assert.Equal(1, first.GetType().GetProperty("Version")!.GetValue(first));
        Assert.Equal("legacy-schema-baseline", first.GetType().GetProperty("Name")!.GetValue(first));
    }

    [Fact]
    public async Task CleanupReleasesWithoutCancellationAndClosesAfterReleaseFailure()
    {
        var cleanupType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationCleanup");
        Assert.NotNull(cleanupType);

        var cleanup = cleanupType!.GetMethod(
            "ReleaseLockAndCloseAsync",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(cleanup);

        var releaseTokenWasCancelable = true;
        var connectionWasClosed = false;
        Task Release(CancellationToken token)
        {
            releaseTokenWasCancelable = token.CanBeCanceled;
            return Task.FromException(new InvalidOperationException("Simulated release failure."));
        }
        Task Close()
        {
            connectionWasClosed = true;
            return Task.CompletedTask;
        }

        var cleanupTask = Assert.IsAssignableFrom<Task>(cleanup!.Invoke(null,
            [(Func<CancellationToken, Task>)Release, true, (Func<Task>)Close]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cleanupTask);

        Assert.False(releaseTokenWasCancelable);
        Assert.True(connectionWasClosed);
    }
}
