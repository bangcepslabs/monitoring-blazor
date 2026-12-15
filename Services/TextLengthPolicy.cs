namespace Monitoring.Blazor.Services;

internal static class TextLengthPolicy
{
    internal static string? Limit(string? value, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);

        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim();
        if (normalized.Length <= maxLength)
        {
            return normalized;
        }

        var length = maxLength;
        if (length > 0 && char.IsHighSurrogate(normalized[length - 1]) && char.IsLowSurrogate(normalized[length]))
        {
            length--;
        }

        return normalized[..length];
    }
}
