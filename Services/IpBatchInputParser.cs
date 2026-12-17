using System.Net;

namespace Monitoring.Blazor.Services;

internal static class IpBatchInputParser
{
    public const int MaxResults = 20;

    private static readonly char[] Separators = ['\r', '\n', ',', ';', '\t', ' '];

    public static (List<string> Inputs, int OriginalCount, int InvalidCount, int DuplicateCount, bool Truncated) Parse(string? input)
    {
        var tokens = (input ?? string.Empty)
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var valid = new List<string>(Math.Min(tokens.Length, MaxResults));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalidCount = 0;
        var duplicateCount = 0;
        var truncated = false;

        foreach (var token in tokens)
        {
            if (token.Length > IpBatchInputLimits.MaxAddressLength || !IPAddress.TryParse(token, out _))
            {
                invalidCount++;
                continue;
            }

            if (!seen.Add(token))
            {
                duplicateCount++;
                continue;
            }

            if (valid.Count < MaxResults)
            {
                valid.Add(token);
            }
            else
            {
                truncated = true;
            }
        }

        return (valid, tokens.Length, invalidCount, duplicateCount, truncated);
    }
}
