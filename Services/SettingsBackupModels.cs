namespace Monitoring.Blazor.Services;

public sealed class SettingsBackupPayload
{
    public required AlertSettings Alerts { get; set; } = new();
    public required EmailSettings Email { get; set; } = new();
    public required NotificationSettings Notifications { get; set; } = new();
    public required LogAnalysisRuntimeSettings LogAnalysis { get; set; } = new();
    public required SecuritySettings Security { get; set; } = new();
    public required Dictionary<string, SqlTargetSettings> SqlTargets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public required Dictionary<string, ServerMetadata> ServerCatalog { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal static class SettingsBackupPayloadValidator
{
    public static bool HasAllSections(SettingsBackupPayload? payload) =>
        payload?.Alerts is not null &&
        payload.Email is not null &&
        payload.Notifications is not null &&
        payload.LogAnalysis is not null &&
        payload.Security is not null &&
        payload.SqlTargets is not null &&
        payload.ServerCatalog is not null;
}
