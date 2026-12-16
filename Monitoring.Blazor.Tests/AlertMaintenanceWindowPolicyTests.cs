using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertMaintenanceWindowPolicyTests
{
    [Fact]
    public void IsActive_WhenDisabled_ReturnsFalse()
    {
        var settings = new AlertSettings { MaintenanceWindowEnabled = false };

        Assert.False(AlertMaintenanceWindowPolicy.IsActive(settings, LocalTime(12, 0)));
    }

    [Theory]
    [InlineData(8, 59, false)]
    [InlineData(9, 0, true)]
    [InlineData(12, 0, true)]
    [InlineData(17, 59, true)]
    [InlineData(18, 0, false)]
    public void IsActive_ForSameDayWindow_UsesInclusiveStartAndExclusiveEnd(int hour, int minute, bool expected)
    {
        var settings = new AlertSettings
        {
            MaintenanceWindowEnabled = true,
            MaintenanceWindowStart = "09:00",
            MaintenanceWindowEnd = "18:00"
        };

        Assert.Equal(expected, AlertMaintenanceWindowPolicy.IsActive(settings, LocalTime(hour, minute)));
    }

    [Theory]
    [InlineData(21, 59, false)]
    [InlineData(22, 0, true)]
    [InlineData(23, 30, true)]
    [InlineData(0, 0, true)]
    [InlineData(5, 59, true)]
    [InlineData(6, 0, false)]
    public void IsActive_ForOvernightWindow_SpansMidnight(int hour, int minute, bool expected)
    {
        var settings = new AlertSettings
        {
            MaintenanceWindowEnabled = true,
            MaintenanceWindowStart = "22:00",
            MaintenanceWindowEnd = "06:00"
        };

        Assert.Equal(expected, AlertMaintenanceWindowPolicy.IsActive(settings, LocalTime(hour, minute)));
    }

    [Theory]
    [InlineData("invalid", "18:00")]
    [InlineData("09:00", "invalid")]
    [InlineData("09:00", "09:00")]
    public void IsActive_ForInvalidOrEmptyRange_ReturnsFalse(string start, string end)
    {
        var settings = new AlertSettings
        {
            MaintenanceWindowEnabled = true,
            MaintenanceWindowStart = start,
            MaintenanceWindowEnd = end
        };

        Assert.False(AlertMaintenanceWindowPolicy.IsActive(settings, LocalTime(12, 0)));
    }

    private static DateTime LocalTime(int hour, int minute)
        => new DateTime(2026, 12, 16, hour, minute, 0, DateTimeKind.Local).ToUniversalTime();
}
