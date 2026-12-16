namespace Monitoring.Blazor.Services;

internal static class IpBatchInputLimits
{
    public const int MaxAddressLength = 64;
    public const int MaxCharacters = 8_192;

    public static bool IsWithinLimit(string? input) => (input?.Length ?? 0) <= MaxCharacters;
}
