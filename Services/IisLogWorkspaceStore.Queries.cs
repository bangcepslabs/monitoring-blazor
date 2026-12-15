using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed partial class IisLogWorkspaceStore
{
    public async Task<IReadOnlyList<LogQuestionUriEvidence>> GetQuestionUriEvidenceAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        IReadOnlyList<string> references,
        CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        if (references.Count == 0) return [];

        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        return await IisLogWorkspaceQuestionEvidenceQuery.GetAsync(connection, criteria, references, cancellationToken);
    }

    public async Task<List<LogTrafficPath>> GetTopTrafficPathsAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        int take = 15,
        CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        var query = IisLogWorkspaceQueryBuilder.BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        var nonStaticAssetPredicate = IisLogWorkspaceQueryBuilder.AddNonStaticAssetPredicate(command);
        var normalizedPath = IisLogWorkspaceQueryBuilder.GetNormalizedUriPathSql();
        command.CommandText = $"""
            SELECT {normalizedPath} AS Path,
                   COUNT(*) AS Requests,
                   COUNT(DISTINCT NULLIF(Ip, '')) AS UniqueIps,
                   SUM(CASE WHEN Status LIKE '4%' OR Status LIKE '5%' THEN 1 ELSE 0 END) AS ErrorResponses,
                   COUNT(DISTINCT Uri) AS UriVariants
            FROM LogRows {query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} trim(Uri) <> '' AND {nonStaticAssetPredicate}
            GROUP BY Path COLLATE NOCASE
            ORDER BY Requests DESC, Path COLLATE NOCASE ASC
            LIMIT $take;
            """;
        IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);
        command.Parameters.AddWithValue("$take", Math.Clamp(take, 1, 50));
        var paths = new List<LogTrafficPath>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            paths.Add(new LogTrafficPath(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)));
        }
        return paths;
    }

    public async Task<IisLogWorkspaceSummary> GetSummaryAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        return await IisLogWorkspaceSummaryQuery.GetSummaryAsync(connection, criteria, cancellationToken);
    }

    public async Task<long> GetAggregateGroupCountAsync(string workspaceId, CancellationToken cancellationToken = default, string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM (SELECT Date, Ip FROM LogRows GROUP BY Date, Ip);";
        return (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
    }

    public async IAsyncEnumerable<List<LogIpAggregate>> ReadAggregateBatchesAsync(
        string workspaceId,
        int batchSize = 500,
        [EnumeratorCancellation] CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Date AS LogDate,
                   Ip,
                   COUNT(*) AS RequestCount,
                   SUM(CASE WHEN trim(Status) <> '' AND trim(Status) NOT GLOB '*[^0-9]*' AND CAST(Status AS INTEGER) BETWEEN 200 AND 299 THEN 1 ELSE 0 END) AS Status2xxCount,
                   SUM(CASE WHEN trim(Status) <> '' AND trim(Status) NOT GLOB '*[^0-9]*' AND CAST(Status AS INTEGER) BETWEEN 300 AND 399 THEN 1 ELSE 0 END) AS Status3xxCount,
                   SUM(CASE WHEN trim(Status) <> '' AND trim(Status) NOT GLOB '*[^0-9]*' AND CAST(Status AS INTEGER) BETWEEN 400 AND 499 THEN 1 ELSE 0 END) AS Status4xxCount,
                   SUM(CASE WHEN trim(Status) <> '' AND trim(Status) NOT GLOB '*[^0-9]*' AND CAST(Status AS INTEGER) BETWEEN 500 AND 599 THEN 1 ELSE 0 END) AS Status5xxCount
            FROM LogRows
            GROUP BY Date, Ip
            ORDER BY LogDate, Ip;
            """;
        var boundedBatchSize = Math.Clamp(batchSize, 1, 2_000);
        var batch = new List<LogIpAggregate>(boundedBatchSize);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parsedDate = DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            batch.Add(new LogIpAggregate
            {
                LogDate = parsedDate,
                Ip = reader.GetString(1),
                RequestCount = reader.GetInt64(2),
                Status2xxCount = reader.GetInt64(3),
                Status3xxCount = reader.GetInt64(4),
                Status4xxCount = reader.GetInt64(5),
                Status5xxCount = reader.GetInt64(6)
            });
            if (batch.Count >= boundedBatchSize)
            {
                yield return batch;
                batch = new List<LogIpAggregate>(boundedBatchSize);
            }
        }

        if (batch.Count > 0) yield return batch;
    }

    public async Task WriteCsvAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        IReadOnlyList<LogRowSort> sorts,
        Stream output,
        CancellationToken cancellationToken,
        string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        var query = IisLogWorkspaceQueryBuilder.BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Date, Time, Ip, Method, Uri, Status, Referrer, UserAgent FROM LogRows {query.Where} ORDER BY {IisLogWorkspaceQueryBuilder.BuildOrderBy(sorts)};";
        IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);

        await using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 65536, leaveOpen: true);
        await writer.WriteLineAsync("date,time,ip,method,uri,status,referrer,user_agent".AsMemory(), cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = new string[8];
            for (var column = 0; column < values.Length; column++) values[column] = CsvExportSanitizer.Escape(reader.GetString(column));
            await writer.WriteLineAsync(string.Join(',', values).AsMemory(), cancellationToken);
        }

        await writer.FlushAsync(cancellationToken);
    }

}
