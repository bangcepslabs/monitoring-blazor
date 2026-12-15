namespace Monitoring.Blazor.Services;

internal static class AlertSettingsPolicy
{
    internal const int MinAnomalyWindow = 1;
    internal const int MaxAnomalyWindow = 120;

    internal static AlertSettings Normalize(AlertSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.AnomalyWindow = Math.Clamp(settings.AnomalyWindow, MinAnomalyWindow, MaxAnomalyWindow);
        return settings;
    }
}
