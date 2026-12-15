using Microsoft.Data.Sqlite;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class IisLogWorkspaceSummaryQuery
{
    internal static async Task<IisLogWorkspaceSummary> GetSummaryAsync(
        SqliteConnection connection,
        IisLogFilterCriteria criteria,
        CancellationToken cancellationToken)
    {
        connection.CreateCollation("OPSEYE_ORDINAL", static (left, right) => StringComparer.Ordinal.Compare(left, right));
        var query = IisLogWorkspaceQueryBuilder.BuildWhere(criteria);
        var nonWhitespaceUri = GetNonWhitespaceUriPredicate();

        long totalRows;
        long uniqueIps;
        long uniqueUrls;
        long applicationRows;
        long applicationUniqueIps;
        long applicationUniqueUrls;
        long staticAssetRequests;
        await using (var command = connection.CreateCommand())
        {
            var nonStaticAsset = IisLogWorkspaceQueryBuilder.AddNonStaticAssetPredicate(command);
            var applicationPredicate = $"{nonWhitespaceUri} AND ({nonStaticAsset})";
            var staticAssetPredicate = $"{nonWhitespaceUri} AND NOT ({nonStaticAsset})";
            command.CommandText = $"""
                SELECT COUNT(*),
                    COUNT(DISTINCT NULLIF(Ip, '')),
                    COUNT(DISTINCT NULLIF(Uri, '')),
                    COALESCE(SUM(CASE WHEN {applicationPredicate} THEN 1 ELSE 0 END), 0),
                    COUNT(DISTINCT CASE WHEN {applicationPredicate} THEN NULLIF(Ip, '') END),
                    COUNT(DISTINCT CASE WHEN {applicationPredicate} THEN NULLIF(Uri, '') END),
                    COALESCE(SUM(CASE WHEN {staticAssetPredicate} THEN 1 ELSE 0 END), 0)
                FROM LogRows {query.Where};
                """;
            IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            totalRows = reader.GetInt64(0);
            uniqueIps = reader.GetInt64(1);
            uniqueUrls = reader.GetInt64(2);
            applicationRows = reader.GetInt64(3);
            applicationUniqueIps = reader.GetInt64(4);
            applicationUniqueUrls = reader.GetInt64(5);
            staticAssetRequests = reader.GetInt64(6);
        }

        var (statusCounts, applicationStatusCounts) = await ReadStatusCountsAsync(connection, query, nonWhitespaceUri, cancellationToken);
        var applicationUrlCounts = await ReadCountsAsync(connection, query, "Uri", cancellationToken, applicationOnly: true, take: 8);
        var applicationIpCounts = await ReadCountsAsync(connection, query, "Ip", cancellationToken, applicationOnly: true, take: 5);

        return IisLogWorkspaceSummaryBuilder.Build(new IisLogWorkspaceSummaryData(
            totalRows,
            uniqueIps,
            uniqueUrls,
            applicationRows,
            applicationUniqueIps,
            applicationUniqueUrls,
            staticAssetRequests,
            statusCounts,
            applicationStatusCounts,
            applicationUrlCounts,
            applicationIpCounts));
    }

    private static async Task<(List<KeyValuePair<string, long>> StatusCounts, List<KeyValuePair<string, long>> ApplicationStatusCounts)> ReadStatusCountsAsync(
        SqliteConnection connection,
        (string Where, List<SqliteParameter> Parameters) query,
        string nonWhitespaceUri,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        var nonStaticAsset = IisLogWorkspaceQueryBuilder.AddNonStaticAssetPredicate(command);
        var applicationPredicate = $"{nonWhitespaceUri} AND ({nonStaticAsset})";
        var where = string.IsNullOrEmpty(query.Where) ? "WHERE Status <> ''" : $"{query.Where} AND Status <> ''";
        command.CommandText = $"""
            SELECT Status,
                COUNT(*) AS StatusCount,
                SUM(CASE WHEN {applicationPredicate} THEN 1 ELSE 0 END) AS ApplicationStatusCount
            FROM LogRows {where}
            GROUP BY Status
            ORDER BY Status COLLATE OPSEYE_ORDINAL;
            """;
        IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);

        var statusCounts = new List<KeyValuePair<string, long>>();
        var applicationStatusCounts = new List<KeyValuePair<string, long>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var status = reader.GetString(0);
            statusCounts.Add(new KeyValuePair<string, long>(status, reader.GetInt64(1)));
            var applicationCount = reader.GetInt64(2);
            if (applicationCount > 0)
            {
                applicationStatusCounts.Add(new KeyValuePair<string, long>(status, applicationCount));
            }
        }
        return (statusCounts, applicationStatusCounts);
    }

    private static async Task<List<KeyValuePair<string, long>>> ReadCountsAsync(
        SqliteConnection connection,
        (string Where, List<SqliteParameter> Parameters) query,
        string column,
        CancellationToken cancellationToken,
        bool applicationOnly = false,
        int take = 0)
    {
        var valuePredicate = column == "Status" ? "Status <> ''" : $"{column} <> ''";
        await using var command = connection.CreateCommand();
        var where = query.Where;
        if (applicationOnly)
        {
            var applicationPredicate = $"{GetNonWhitespaceUriPredicate()} AND ({IisLogWorkspaceQueryBuilder.AddNonStaticAssetPredicate(command)})";
            where = string.IsNullOrEmpty(where) ? "WHERE " : $"{where} AND ";
            where += $"({applicationPredicate})";
        }
        where = string.IsNullOrEmpty(where) ? $"WHERE {valuePredicate}" : $"{where} AND {valuePredicate}";
        command.CommandText = $"""
            SELECT {column}, COUNT(*) AS GroupCount
            FROM LogRows {where}
            GROUP BY {column}
            ORDER BY GroupCount DESC, {column} COLLATE OPSEYE_ORDINAL
            {(take > 0 ? "LIMIT $take" : string.Empty)};
            """;
        IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);
        if (take > 0) command.Parameters.AddWithValue("$take", take);

        var counts = new List<KeyValuePair<string, long>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            counts.Add(new KeyValuePair<string, long>(reader.GetString(0), reader.GetInt64(1)));
        }
        return counts;
    }

    private static string GetNonWhitespaceUriPredicate() =>
        "length(trim(Uri, char(9) || char(10) || char(11) || char(12) || char(13) || char(32) || char(133) || char(160) || char(5760) || char(8192) || char(8193) || char(8194) || char(8195) || char(8196) || char(8197) || char(8198) || char(8199) || char(8200) || char(8201) || char(8202) || char(8232) || char(8233) || char(8239) || char(8287) || char(12288))) > 0";
}
