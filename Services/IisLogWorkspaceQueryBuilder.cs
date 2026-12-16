using Microsoft.Data.Sqlite;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class IisLogWorkspaceQueryBuilder
{
    internal static string AddNonStaticAssetPredicate(SqliteCommand command)
    {
        var pathExpression = GetNormalizedUriPathSql();
        var predicates = new List<string>(LogTrafficPathSummaryService.StaticAssetExtensions.Count);
        for (var index = 0; index < LogTrafficPathSummaryService.StaticAssetExtensions.Count; index++)
        {
            var parameterName = $"$staticAsset{index}";
            command.Parameters.AddWithValue(parameterName, $"%{LogTrafficPathSummaryService.StaticAssetExtensions[index]}");
            predicates.Add($"lower({pathExpression}) NOT LIKE lower({parameterName})");
        }

        return string.Join(" AND ", predicates);
    }

    internal static string GetNormalizedUriPathSql() =>
        "CASE WHEN instr(Uri, '?') > 0 AND (instr(Uri, '#') = 0 OR instr(Uri, '?') < instr(Uri, '#')) THEN substr(Uri, 1, instr(Uri, '?') - 1) WHEN instr(Uri, '#') > 0 THEN substr(Uri, 1, instr(Uri, '#') - 1) ELSE Uri END";

    internal static (string Where, List<SqliteParameter> Parameters) BuildWhere(IisLogFilterCriteria criteria)
    {
        var clauses = new List<string>();
        var parameters = new List<SqliteParameter>();
        AddContains("Date", criteria.Date);
        AddContains("Time", criteria.Time);
        AddContains("Ip", criteria.Ip);
        AddContains("Method", criteria.Method);
        AddContains("Uri", criteria.Uri);
        AddContains("Status", criteria.Status);
        AddContains("Referrer", criteria.Referrer);
        AddContains("UserAgent", criteria.UserAgent);
        AddContains("Uri", criteria.UrlQuery);
        AddContains("Method", criteria.MethodQuery);

        var statusGroup = LimitFilterText(criteria.StatusGroup).Trim();
        if (!string.IsNullOrWhiteSpace(statusGroup))
        {
            clauses.Add("substr(Status, 1, length($statusGroup)) = $statusGroup");
            parameters.Add(new SqliteParameter("$statusGroup", statusGroup));
        }
        var statusCode = LimitFilterText(criteria.StatusCode).Trim();
        if (!string.IsNullOrWhiteSpace(statusCode))
        {
            clauses.Add("Status = $statusCode COLLATE NOCASE");
            parameters.Add(new SqliteParameter("$statusCode", statusCode));
        }
        var textQuery = LimitFilterText(criteria.TextQuery).Trim();
        if (!string.IsNullOrWhiteSpace(textQuery))
        {
            clauses.Add("(instr(lower(Ip), lower($text)) > 0 OR instr(lower(Uri), lower($text)) > 0 OR instr(lower(Referrer), lower($text)) > 0 OR instr(lower(UserAgent), lower($text)) > 0)");
            parameters.Add(new SqliteParameter("$text", textQuery));
        }
        var excludeIpQuery = LimitFilterText(criteria.ExcludeIpQuery, IisLogQueryService.MaxExcludeIpQueryLength);
        if (!string.IsNullOrWhiteSpace(excludeIpQuery))
        {
            var excludedIps = excludeIpQuery
                .Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (excludedIps.Length > 0)
            {
                var names = excludedIps.Select((_, index) => $"$excluded{index}").ToArray();
                clauses.Add($"Ip NOT IN ({string.Join(", ", names)})");
                for (var index = 0; index < excludedIps.Length; index++)
                {
                    parameters.Add(new SqliteParameter(names[index], excludedIps[index]));
                }
            }
        }

        return (clauses.Count == 0 ? string.Empty : $"WHERE {string.Join(" AND ", clauses)}", parameters);

        void AddContains(string column, string value)
        {
            var key = LimitFilterText(value).Trim();
            if (string.IsNullOrWhiteSpace(key)) return;
            var parameterName = $"$p{parameters.Count}";
            clauses.Add($"instr(lower({column}), lower({parameterName})) > 0");
            parameters.Add(new SqliteParameter(parameterName, key));
        }
    }

    private static string LimitFilterText(string? value, int maxLength = IisLogQueryService.MaxFilterTextLength)
    {
        var normalized = value ?? string.Empty;
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }

    internal static string BuildOrderBy(IReadOnlyList<LogRowSort> sorts)
    {
        var items = new List<string>();
        foreach (var sort in sorts)
        {
            var column = sort.Column switch
            {
                nameof(ParsedLogRow.Date) => "Date",
                nameof(ParsedLogRow.Time) => "Time",
                nameof(ParsedLogRow.Ip) => "Ip",
                nameof(ParsedLogRow.Method) => "Method",
                nameof(ParsedLogRow.Uri) => "Uri",
                nameof(ParsedLogRow.Status) => "Status",
                nameof(ParsedLogRow.Referrer) => "Referrer",
                nameof(ParsedLogRow.UserAgent) => "UserAgent",
                _ => null
            };
            if (column is not null) items.Add($"{column} {(sort.Ascending ? "ASC" : "DESC")}");
        }

        items.Add("Id ASC");
        return string.Join(", ", items);
    }

    internal static void AddParameters(SqliteCommand command, IEnumerable<SqliteParameter> parameters)
    {
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter.ParameterName, parameter.Value);
    }
}
