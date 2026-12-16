using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SettingsBackupRetryScheduleTests
{
    [Fact]
    public void GetDelay_AfterSuccessfulBackup_UsesDailyInterval()
    {
        Assert.Equal(TimeSpan.FromHours(24), SettingsBackupRetrySchedule.GetDelay(succeeded: true));
    }

    [Fact]
    public void GetDelay_AfterFailedBackup_RetriesWithinAnHour()
    {
        Assert.Equal(TimeSpan.FromHours(1), SettingsBackupRetrySchedule.GetDelay(succeeded: false));
    }
}
