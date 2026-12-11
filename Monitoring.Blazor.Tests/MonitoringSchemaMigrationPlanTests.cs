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
}
