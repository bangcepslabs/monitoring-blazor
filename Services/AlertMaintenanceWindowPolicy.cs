namespace Monitoring.Blazor.Services;

internal static class AlertMaintenanceWindowPolicy
{
    internal static bool IsActive(AlertSettings settings, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.MaintenanceWindowEnabled)
        {
            return false;
        }

        if (!TimeSpan.TryParse(settings.MaintenanceWindowStart, out var start) ||
            !TimeSpan.TryParse(settings.MaintenanceWindowEnd, out var end) ||
            start == end)
        {
            return false;
        }

        var localTime = nowUtc.ToLocalTime().TimeOfDay;
        return start < end
            ? localTime >= start && localTime < end
            : localTime >= start || localTime < end;
    }
}
