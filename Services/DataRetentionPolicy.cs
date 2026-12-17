namespace Monitoring.Blazor.Services;

internal static class DataRetentionPolicy
{
    public static int GetApiMetricDays(IConfiguration configuration)
    {
        var legacyDefault = configuration.GetValue("Monitoring:Retention:LogIpDailyStatDays", 365);
        return Math.Max(1, configuration.GetValue("Monitoring:Retention:ApiMetricDays", legacyDefault));
    }
}
