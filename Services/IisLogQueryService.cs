using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class IisLogFilterCriteria
{
    public string StatusGroup { get; init; } = string.Empty;
    public string StatusCode { get; init; } = string.Empty;
    public string UrlQuery { get; init; } = string.Empty;
    public string MethodQuery { get; init; } = string.Empty;
    public string TextQuery { get; init; } = string.Empty;
    public string ExcludeIpQuery { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public string Time { get; init; } = string.Empty;
    public string Ip { get; init; } = string.Empty;
    public string Method { get; init; } = string.Empty;
    public string Uri { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Referrer { get; init; } = string.Empty;
    public string UserAgent { get; init; } = string.Empty;
}

public sealed class LogRowSort(string column, bool ascending)
{
    public string Column { get; } = column;
    public bool Ascending { get; set; } = ascending;
}

public static class IisLogQueryService
{
    public const int MaxFilterTextLength = 200;
    public const int MaxExcludeIpQueryLength = 8_192;

    public static List<ParsedLogRow> FilterAndSort(
        IEnumerable<ParsedLogRow> rows,
        IisLogFilterCriteria criteria,
        IReadOnlyList<LogRowSort> sorts)
    {
        IEnumerable<ParsedLogRow> query = rows;

        var statusGroup = LimitFilterText(criteria.StatusGroup).Trim();
        if (!string.IsNullOrWhiteSpace(statusGroup))
            query = query.Where(row => !string.IsNullOrWhiteSpace(row.Status) && row.Status.StartsWith(statusGroup, StringComparison.Ordinal));
        var statusCode = LimitFilterText(criteria.StatusCode).Trim();
        if (!string.IsNullOrWhiteSpace(statusCode))
            query = query.Where(row => string.Equals(row.Status, statusCode, StringComparison.OrdinalIgnoreCase));
        var urlQuery = LimitFilterText(criteria.UrlQuery).Trim();
        if (!string.IsNullOrWhiteSpace(urlQuery))
            query = query.Where(row => row.Uri.Contains(urlQuery, StringComparison.OrdinalIgnoreCase));
        var methodQuery = LimitFilterText(criteria.MethodQuery).Trim();
        if (!string.IsNullOrWhiteSpace(methodQuery))
            query = query.Where(row => row.Method.Contains(methodQuery, StringComparison.OrdinalIgnoreCase));

        var textQuery = LimitFilterText(criteria.TextQuery).Trim();
        if (!string.IsNullOrWhiteSpace(textQuery))
        {
            query = query.Where(row =>
                row.Ip.Contains(textQuery, StringComparison.OrdinalIgnoreCase) ||
                row.Uri.Contains(textQuery, StringComparison.OrdinalIgnoreCase) ||
                row.Referrer.Contains(textQuery, StringComparison.OrdinalIgnoreCase) ||
                row.UserAgent.Contains(textQuery, StringComparison.OrdinalIgnoreCase));
        }

        var excludeIpQuery = LimitFilterText(criteria.ExcludeIpQuery, MaxExcludeIpQueryLength);
        if (!string.IsNullOrWhiteSpace(excludeIpQuery))
        {
            var excludedIps = ParseIpList(excludeIpQuery);
            if (excludedIps.Count > 0)
                query = query.Where(row => !excludedIps.Contains(row.Ip));
        }

        query = ApplyContainsFilter(query, criteria.Date, row => row.Date);
        query = ApplyContainsFilter(query, criteria.Time, row => row.Time);
        query = ApplyContainsFilter(query, criteria.Ip, row => row.Ip);
        query = ApplyContainsFilter(query, criteria.Method, row => row.Method);
        query = ApplyContainsFilter(query, criteria.Uri, row => row.Uri);
        query = ApplyContainsFilter(query, criteria.Status, row => row.Status);
        query = ApplyContainsFilter(query, criteria.Referrer, row => row.Referrer);
        query = ApplyContainsFilter(query, criteria.UserAgent, row => row.UserAgent);

        return ApplySort(query.ToList(), sorts);
    }

    private static IEnumerable<ParsedLogRow> ApplyContainsFilter(
        IEnumerable<ParsedLogRow> rows,
        string value,
        Func<ParsedLogRow, string> selector)
    {
        var key = LimitFilterText(value).Trim();
        if (string.IsNullOrWhiteSpace(key))
            return rows;

        return rows.Where(row => selector(row).Contains(key, StringComparison.OrdinalIgnoreCase));
    }

    private static string LimitFilterText(string? value, int maxLength = MaxFilterTextLength)
    {
        var normalized = value ?? string.Empty;
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }

    private static HashSet<string> ParseIpList(string input) => input
        .Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static List<ParsedLogRow> ApplySort(List<ParsedLogRow> rows, IReadOnlyList<LogRowSort> sorts)
    {
        if (sorts.Count == 0)
            return rows;

        IOrderedEnumerable<ParsedLogRow>? ordered = null;
        foreach (var sort in sorts)
        {
            Func<ParsedLogRow, string> selector = sort.Column switch
            {
                nameof(ParsedLogRow.Time) => row => row.Time,
                nameof(ParsedLogRow.Ip) => row => row.Ip,
                nameof(ParsedLogRow.Method) => row => row.Method,
                nameof(ParsedLogRow.Uri) => row => row.Uri,
                nameof(ParsedLogRow.Status) => row => row.Status,
                nameof(ParsedLogRow.Referrer) => row => row.Referrer,
                nameof(ParsedLogRow.UserAgent) => row => row.UserAgent,
                _ => row => row.Date
            };

            ordered = ordered is null
                ? (sort.Ascending
                    ? rows.OrderBy(selector, StringComparer.OrdinalIgnoreCase)
                    : rows.OrderByDescending(selector, StringComparer.OrdinalIgnoreCase))
                : (sort.Ascending
                    ? ordered.ThenBy(selector, StringComparer.OrdinalIgnoreCase)
                    : ordered.ThenByDescending(selector, StringComparer.OrdinalIgnoreCase));
        }

        return ordered?.ToList() ?? rows;
    }
}
