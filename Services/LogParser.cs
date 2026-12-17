using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public static class ApacheLogParser
{
    private readonly record struct W3cFieldIndexes(
        int Date,
        int Time,
        int Ip,
        int Method,
        int UriStem,
        int UriQuery,
        int Status,
        int Referrer,
        int UserAgent)
    {
        public static W3cFieldIndexes Create(string[] fieldOrder) => new(
            FindLastIndex(fieldOrder, "date"),
            FindLastIndex(fieldOrder, "time"),
            FindLastIndex(fieldOrder, "c-ip"),
            FindLastIndex(fieldOrder, "cs-method"),
            FindLastIndex(fieldOrder, "cs-uri-stem"),
            FindLastIndex(fieldOrder, "cs-uri-query"),
            FindLastIndex(fieldOrder, "sc-status"),
            FindLastIndex(fieldOrder, "cs(Referer)"),
            FindLastIndex(fieldOrder, "cs(User-Agent)"));

        private static int FindLastIndex(string[] fieldOrder, string fieldName)
        {
            var index = -1;
            for (var i = 0; i < fieldOrder.Length; i++)
            {
                if (string.Equals(fieldOrder[i], fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                }
            }

            return index;
        }
    }

    public static List<ParsedLogRow> ParseLines(IEnumerable<string> lines)
    {
        string[]? fieldOrder = null;
        return ParseLines(lines, ref fieldOrder);
    }

    // The IIS #Fields header is written once per file.  Callers that process a
    // file in chunks must carry the discovered field order into the next chunk.
    public static List<ParsedLogRow> ParseLines(IEnumerable<string> lines, ref string[]? fieldOrder)
    {
        var initialCapacity = lines.TryGetNonEnumeratedCount(out var lineCount) ? lineCount : 0;
        var rows = new List<ParsedLogRow>(initialCapacity);
        var fieldIndexes = fieldOrder is null ? default : W3cFieldIndexes.Create(fieldOrder);

        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            // W3C/IIS logs are normally space-delimited, but some exporters
            // write tabs and UTF-8 files may include a BOM before the first
            // header.  Normalize both before checking the directive.
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.StartsWith("#Fields:", StringComparison.OrdinalIgnoreCase))
            {
                var header = line[8..].Trim();
                fieldOrder = SplitFields(header);
                fieldIndexes = W3cFieldIndexes.Create(fieldOrder);
                continue;
            }

            if (line.StartsWith('#'))
            {
                continue;
            }

            var parts = SplitFields(line);
            if (parts.Length == 0)
            {
                continue;
            }

            if (fieldOrder is not null && parts.Length == fieldOrder.Length)
            {
                var uriStem = ReadField(parts, fieldIndexes.UriStem);
                var uriQuery = ReadField(parts, fieldIndexes.UriQuery);
                var uri = uriStem;
                if (!string.IsNullOrWhiteSpace(uriQuery) && uriQuery != "-")
                {
                    uri = $"{uriStem}?{uriQuery}";
                }

                rows.Add(new ParsedLogRow
                {
                    Date = ReadField(parts, fieldIndexes.Date),
                    Time = ReadField(parts, fieldIndexes.Time),
                    Ip = ReadField(parts, fieldIndexes.Ip),
                    Method = ReadField(parts, fieldIndexes.Method),
                    Uri = uri,
                    Status = ReadField(parts, fieldIndexes.Status),
                    Referrer = ReadField(parts, fieldIndexes.Referrer),
                    UserAgent = ReadField(parts, fieldIndexes.UserAgent)
                });

                continue;
            }

            // Legacy fallback for fixed-position parser.
            if (parts.Length < 14)
            {
                continue;
            }

            rows.Add(new ParsedLogRow
            {
                Date = parts[0],
                Time = parts[1],
                Ip = parts[8],
                Method = parts[3],
                Uri = parts[4],
                Status = parts[11],
                Referrer = parts[10],
                UserAgent = parts[9]
            });
        }

        return rows;
    }

    private static string ReadField(string[] parts, int index)
    {
        if ((uint)index >= (uint)parts.Length)
        {
            return string.Empty;
        }

        var value = parts[index];
        return value == "-" ? string.Empty : value;
    }

    private static string[] SplitFields(string value)
    {
        // String.Split with a null separator means all Unicode whitespace
        // characters, which covers both the normal IIS spaces and tab output.
        return value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
