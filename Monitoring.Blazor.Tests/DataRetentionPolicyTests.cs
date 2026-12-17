using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DataRetentionPolicyTests
{
    [Fact]
    public void DefaultConfiguration_ReturnsTheDisplayedRetentionValues()
    {
        var policy = CreateConfiguration();

        Assert.Equal(30, DataRetentionPolicy.GetSnapshotDays(policy));
        Assert.Equal(90, DataRetentionPolicy.GetAlertDays(policy));
        Assert.Equal(365, DataRetentionPolicy.GetLogIpDailyStatDays(policy));
        Assert.Equal(365, DataRetentionPolicy.GetApiMetricDays(policy));
        Assert.Equal(60, DataRetentionPolicy.GetCleanupIntervalMinutes(policy));
    }

    [Fact]
    public void InvalidRetentionConfiguration_IsClampedToTheCleanupMinimums()
    {
        var policy = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Monitoring:Retention:SnapshotDays"] = "0",
            ["Monitoring:Retention:AlertDays"] = "-1",
            ["Monitoring:Retention:LogIpDailyStatDays"] = "0",
            ["Monitoring:Retention:ApiMetricDays"] = "-2",
            ["Monitoring:Retention:CleanupIntervalMinutes"] = "2"
        });

        Assert.Equal(1, DataRetentionPolicy.GetSnapshotDays(policy));
        Assert.Equal(1, DataRetentionPolicy.GetAlertDays(policy));
        Assert.Equal(1, DataRetentionPolicy.GetLogIpDailyStatDays(policy));
        Assert.Equal(1, DataRetentionPolicy.GetApiMetricDays(policy));
        Assert.Equal(5, DataRetentionPolicy.GetCleanupIntervalMinutes(policy));
    }

    [Fact]
    public void ApiMetricRetention_UsesIndependentValueOrLegacyFallback()
    {
        var fallbackPolicy = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Monitoring:Retention:LogIpDailyStatDays"] = "120"
        });
        var independentPolicy = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Monitoring:Retention:LogIpDailyStatDays"] = "120",
            ["Monitoring:Retention:ApiMetricDays"] = "45"
        });

        Assert.Equal(120, DataRetentionPolicy.GetApiMetricDays(fallbackPolicy));
        Assert.Equal(45, DataRetentionPolicy.GetApiMetricDays(independentPolicy));
    }

    private static IConfiguration CreateConfiguration(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values ?? [])
            .Build();
}
