using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertSettingsPolicyTests
{
    [Theory]
    [InlineData(int.MinValue, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(20, 20)]
    [InlineData(120, 120)]
    [InlineData(121, 120)]
    [InlineData(int.MaxValue, 120)]
    public void Normalize_ConstrainsAnomalyHistoryWindow(int configuredWindow, int expectedWindow)
    {
        var settings = new AlertSettings { AnomalyWindow = configuredWindow };

        AlertSettingsPolicy.Normalize(settings);

        Assert.Equal(expectedWindow, settings.AnomalyWindow);
    }
}
