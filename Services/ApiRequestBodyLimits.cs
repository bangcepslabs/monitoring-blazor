namespace Monitoring.Blazor.Services;

internal static class ApiRequestBodyLimits
{
    internal const long AuthenticationMaxBytes = 64L * 1024;
    internal const long SmallJsonMaxBytes = 64L * 1024;
    internal const long SettingsMaxBytes = 256L * 1024;
    internal const long QueuedAnalysisMaxBytes = 1L * 1024 * 1024;
    internal const long DefaultMaxBytes = 16L * 1024 * 1024;
}
