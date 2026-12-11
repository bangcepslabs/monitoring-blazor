namespace Monitoring.Blazor.Services;

internal static class LogAnalysisRowRules
{
    internal static bool ContainsAny(string value, IEnumerable<string> tokens)
        => tokens.Any(token => value.Contains(token, StringComparison.OrdinalIgnoreCase));

    internal static bool IsBoardUrl(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        return uri.Contains("/board/", StringComparison.OrdinalIgnoreCase)
            || uri.Contains("/Board/", StringComparison.OrdinalIgnoreCase)
            || (uri.Contains("inform.aspx", StringComparison.OrdinalIgnoreCase) && uri.Contains("board", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsErrorStatus(string? value)
    {
        if (!int.TryParse(value, out var status))
        {
            return false;
        }

        return status is >= 400 and <= 599;
    }

    internal static bool IsMissingField(string? value)
        => string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "-", StringComparison.Ordinal);
}
