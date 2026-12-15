using Microsoft.Data.Sqlite;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class IisLogWorkspaceQuestionEvidenceQuery
{
    internal static async Task<IReadOnlyList<LogQuestionUriEvidence>> GetAsync(
        SqliteConnection connection,
        IisLogFilterCriteria criteria,
        IReadOnlyList<string> references,
        CancellationToken cancellationToken)
    {
        var query = IisLogWorkspaceQueryBuilder.BuildWhere(criteria);
        var evidence = new List<LogQuestionUriEvidence>(Math.Min(references.Count, 10));
        connection.CreateFunction<string?, string?>(
            "opseye_android_model",
            LogAnalysisQuestionPrompt.ExtractAndroidModel,
            isDeterministic: true);
        foreach (var reference in references.Take(10))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = GetUriPath(reference);
            var uriPathSql = IisLogWorkspaceQueryBuilder.GetNormalizedUriPathSql();
            var pathWhere = $"{query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} Uri <> '' AND ({uriPathSql}) COLLATE NOCASE = $path COLLATE NOCASE";

            await using var exactStatusCommand = connection.CreateCommand();
            exactStatusCommand.CommandText = $"SELECT Status, COUNT(*) FROM LogRows {query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} Uri COLLATE NOCASE = $uri COLLATE NOCASE GROUP BY Status COLLATE NOCASE ORDER BY Status COLLATE NOCASE;";
            IisLogWorkspaceQueryBuilder.AddParameters(exactStatusCommand, query.Parameters);
            exactStatusCommand.Parameters.AddWithValue("$uri", reference);
            var exactStatusCounts = await ReadCountPairsAsync(exactStatusCommand, cancellationToken);

            await using var pathStatusCommand = connection.CreateCommand();
            pathStatusCommand.CommandText = $"SELECT Status, COUNT(*) FROM LogRows {pathWhere} GROUP BY Status COLLATE NOCASE ORDER BY Status COLLATE NOCASE;";
            IisLogWorkspaceQueryBuilder.AddParameters(pathStatusCommand, query.Parameters);
            pathStatusCommand.Parameters.AddWithValue("$path", path);
            var pathStatusCounts = await ReadCountPairsAsync(pathStatusCommand, cancellationToken);

            var exactWhere = $"{query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} Uri COLLATE NOCASE = $uri COLLATE NOCASE";
            var exactTrafficSources = await GetTrafficSourcesAsync(
                connection, exactWhere, query.Parameters, "$uri", reference, cancellationToken);
            var pathTrafficSources = await GetTrafficSourcesAsync(
                connection, pathWhere, query.Parameters, "$path", path, cancellationToken);
            var deviceModels = await GetDeviceModelCountsAsync(
                connection, pathWhere, query.Parameters, "$path", path, cancellationToken);

            await using var variantsCommand = connection.CreateCommand();
            variantsCommand.CommandText = $"""
                SELECT Uri, COUNT(*) AS VariantCount
                FROM LogRows {pathWhere}
                GROUP BY Uri COLLATE NOCASE
                ORDER BY VariantCount DESC, Uri COLLATE NOCASE ASC
                LIMIT 10;
                """;
            IisLogWorkspaceQueryBuilder.AddParameters(variantsCommand, query.Parameters);
            variantsCommand.Parameters.AddWithValue("$path", path);

            var variants = new List<KeyValuePair<string, long>>();
            await using (var reader = await variantsCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    variants.Add(new KeyValuePair<string, long>(reader.GetString(0), reader.GetInt64(1)));
                }
            }

            evidence.Add(new LogQuestionUriEvidence(
                reference,
                exactStatusCounts.Sum(item => item.Value),
                pathStatusCounts.Sum(item => item.Value),
                variants,
                exactStatusCounts,
                pathStatusCounts,
                exactTrafficSources,
                pathTrafficSources)
            {
                DeviceModels = deviceModels
            });
        }

        return evidence;
    }

    private static async Task<List<KeyValuePair<string, long>>> ReadCountPairsAsync(
        SqliteCommand command,
        CancellationToken cancellationToken)
    {
        var results = new List<KeyValuePair<string, long>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = reader.IsDBNull(0) || string.IsNullOrWhiteSpace(reader.GetString(0)) ? "(empty)" : reader.GetString(0).Trim();
            results.Add(new KeyValuePair<string, long>(key, reader.GetInt64(1)));
        }

        return results;
    }

    private static async Task<List<QuestionUriTrafficSource>> GetTrafficSourcesAsync(
        SqliteConnection connection,
        string whereClause,
        IEnumerable<SqliteParameter> queryParameters,
        string matchParameterName,
        string matchValue,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            WITH Grouped AS (
                SELECT Status, Ip, UserAgent, COUNT(*) AS RequestCount
                FROM LogRows {whereClause}
                GROUP BY Status COLLATE NOCASE, Ip COLLATE NOCASE, UserAgent COLLATE NOCASE
            ), Ranked AS (
                SELECT Status, Ip, UserAgent, RequestCount,
                       ROW_NUMBER() OVER (PARTITION BY Status COLLATE NOCASE ORDER BY RequestCount DESC) AS StatusRank
                FROM Grouped
            )
            SELECT Status, Ip, UserAgent, RequestCount
            FROM Ranked WHERE StatusRank <= 10
            ORDER BY Status COLLATE NOCASE, RequestCount DESC
            LIMIT 80;
            """;
        IisLogWorkspaceQueryBuilder.AddParameters(command, queryParameters);
        command.Parameters.AddWithValue(matchParameterName, matchValue);

        var results = new List<QuestionUriTrafficSource>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new QuestionUriTrafficSource(
                reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                reader.GetInt64(3)));
        }

        return results;
    }

    private static async Task<List<LogDeviceModelCount>> GetDeviceModelCountsAsync(
        SqliteConnection connection,
        string whereClause,
        IEnumerable<SqliteParameter> queryParameters,
        string matchParameterName,
        string matchValue,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            WITH Classified AS (
                SELECT opseye_android_model(UserAgent) AS Model, Ip, COUNT(*) AS RequestCount
                FROM LogRows {whereClause}
                GROUP BY Ip COLLATE NOCASE, UserAgent COLLATE NOCASE
            ), ByModelIp AS (
                SELECT Model, Ip, SUM(RequestCount) AS RequestCount
                FROM Classified
                WHERE Model IS NOT NULL
                GROUP BY Model COLLATE NOCASE, Ip COLLATE NOCASE
            )
            SELECT Model,
                   SUM(RequestCount) AS RequestCount,
                   SUM(CASE WHEN trim(Ip) <> '' THEN 1 ELSE 0 END) AS IpCount
            FROM ByModelIp
            GROUP BY Model COLLATE NOCASE
            ORDER BY RequestCount DESC, Model COLLATE NOCASE ASC;
            """;
        IisLogWorkspaceQueryBuilder.AddParameters(command, queryParameters);
        command.Parameters.AddWithValue(matchParameterName, matchValue);

        var results = new List<LogDeviceModelCount>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new LogDeviceModelCount(
                reader.GetString(0),
                reader.GetInt64(1),
                (int)Math.Min(reader.GetInt64(2), int.MaxValue)));
        }

        return results;
    }

    private static string GetUriPath(string uri)
    {
        var queryIndex = uri.IndexOfAny(['?', '#']);
        return queryIndex < 0 ? uri : uri[..queryIndex];
    }
}
