namespace Monitoring.Blazor.Services;

internal static class DataRetentionPolicy
{
    public static int GetSnapshotDays(IConfiguration configuration) =>
        Math.Max(1, configuration.GetValue("Monitoring:Retention:SnapshotDays", 30));

    public static int GetAlertDays(IConfiguration configuration) =>
        Math.Max(1, configuration.GetValue("Monitoring:Retention:AlertDays", 90));

    public static int GetLogIpDailyStatDays(IConfiguration configuration) =>
        Math.Max(1, configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365));

    public static int GetApiMetricDays(IConfiguration configuration)
    {
        var legacyDefault = GetLogIpDailyStatDays(configuration);
        return Math.Max(1, configuration.GetValue("Monitoring:Retention:ApiMetricDays", legacyDefault));
    }

    public static int GetCleanupIntervalMinutes(IConfiguration configuration) =>
        Math.Max(5, configuration.GetValue("Monitoring:Retention:CleanupIntervalMinutes", 60));
}
