namespace Monitoring.Blazor.Services;

internal static class SettingsBackupRetrySchedule
{
    internal static readonly TimeSpan SuccessInterval = TimeSpan.FromHours(24);
    internal static readonly TimeSpan FailureRetryInterval = TimeSpan.FromHours(1);

    internal static TimeSpan GetDelay(bool succeeded)
        => succeeded ? SuccessInterval : FailureRetryInterval;
}
