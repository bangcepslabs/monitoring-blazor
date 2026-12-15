using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using System.Text;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Monitoring.Blazor.Services;

public sealed record IisLogWorkspaceSummary(
    long TotalRows,
    long UniqueIps,
    long UniqueUrls,
    List<KeyValuePair<string, long>> StatusCounts,
    List<KeyValuePair<string, long>> TopUrls,
    List<KeyValuePair<string, long>> TopIps,
    long StaticAssetRequests = 0)
{
    public long ApplicationRequestCount { get; init; }
    public long ApplicationUniqueIps { get; init; }
    public long ApplicationUniqueUrls { get; init; }
    public List<KeyValuePair<string, long>> ApplicationStatusCounts { get; init; } = [];
}

/// <summary>
/// Disk-backed, short-lived storage for parsed IIS rows. Raw rows never enter the main monitoring DB.
/// </summary>
public sealed class IisLogWorkspaceStore
{
    private readonly string _root;
    private readonly long _maxTotalBytes;
    private readonly SemaphoreSlim _capacityGate = new(1, 1);
    private static readonly TimeSpan WorkspaceLifetime = TimeSpan.FromHours(24);
    private const long DefaultMaxTotalBytes = 10L * 1024 * 1024 * 1024;

    public IisLogWorkspaceStore(IConfiguration configuration)
    {
        var dataDirectory = configuration.GetValue<string>("Monitoring:DataDirectory");
        _root = Path.Combine(
            string.IsNullOrWhiteSpace(dataDirectory) ? AppContext.BaseDirectory : dataDirectory,
            "iis-log-workspaces");
        _maxTotalBytes = Math.Max(1, configuration.GetValue<long?>("Monitoring:LogWorkspace:MaxTotalBytes") ?? DefaultMaxTotalBytes);
        Directory.CreateDirectory(_root);
    }

    public async Task<bool> CanAccessAsync(string? workspaceId, string? ownerId, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParseExact(workspaceId, "N", out _) || string.IsNullOrWhiteSpace(ownerId) || !File.Exists(GetPath(workspaceId!)))
        {
            return false;
        }

        try
        {
            var path = GetPath(workspaceId!);
            await using var connection = await OpenConnectionAsync(path, cancellationToken, refreshLastUse: false, mode: SqliteOpenMode.ReadWrite);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT OwnerId FROM WorkspaceMetadata LIMIT 1;";
            var storedOwner = await command.ExecuteScalarAsync(cancellationToken) as string;
            var isOwner = string.Equals(storedOwner, ownerId, StringComparison.Ordinal);
            if (isOwner) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return isOwner;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public async Task<WorkspaceWriter> CreateAsync(long sourceBytes, DateTime fallbackUtc, CancellationToken cancellationToken, string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            throw new UnauthorizedAccessException("An authenticated workspace owner is required.");
        }

        await _capacityGate.WaitAsync(cancellationToken);
        try
        {
            await CleanupExpiredAsync(cancellationToken);
            var reservedBytes = EstimateWorkspaceStorageBytes(sourceBytes);
            EnsureWorkspaceStorageCapacity(reservedBytes);
            EnsureAvailableSpace(sourceBytes);

            var id = Guid.NewGuid().ToString("N");
            var path = GetPath(id);
            SqliteConnection? connection = null;
            try
            {
                connection = await OpenConnectionAsync(path, cancellationToken);
                await using (var command = connection.CreateCommand())
                {
                    command.CommandText = """
                        PRAGMA journal_mode=WAL;
                        PRAGMA synchronous=NORMAL;
                        CREATE TABLE WorkspaceMetadata (OwnerId TEXT NOT NULL, ReservedBytes INTEGER NOT NULL);
                        INSERT INTO WorkspaceMetadata (OwnerId, ReservedBytes) VALUES ($ownerId, $reservedBytes);
                        CREATE TABLE LogRows (
                            Id INTEGER PRIMARY KEY,
                            Date TEXT NOT NULL,
                            Time TEXT NOT NULL,
                            Ip TEXT NOT NULL,
                            Method TEXT NOT NULL,
                            Uri TEXT NOT NULL,
                            Status TEXT NOT NULL,
                            Referrer TEXT NOT NULL,
                            UserAgent TEXT NOT NULL
                        );
                        """;
                    command.Parameters.AddWithValue("$ownerId", ownerId);
                    command.Parameters.AddWithValue("$reservedBytes", reservedBytes);
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                var writer = new WorkspaceWriter(id, path, connection, DateOnly.FromDateTime(fallbackUtc));
                connection = null;
                return writer;
            }
            catch
            {
                if (connection is not null)
                {
                    await connection.DisposeAsync();
                }

                await DeleteWorkspaceFilesAsync(id, CancellationToken.None);
                throw;
            }
        }
        finally
        {
            _capacityGate.Release();
        }
    }

    public async Task<long> GetCountAsync(string workspaceId, IisLogFilterCriteria criteria, CancellationToken cancellationToken = default, string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        var query = BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM LogRows {query.Where};";
        AddParameters(command, query.Parameters);
        return (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
    }

    public async Task<List<ParsedLogRow>> GetPageAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        IReadOnlyList<LogRowSort> sorts,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        var query = BuildWhere(criteria);
        var orderBy = BuildOrderBy(sorts);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT Date, Time, Ip, Method, Uri, Status, Referrer, UserAgent
            FROM LogRows {query.Where}
            ORDER BY {orderBy}
            LIMIT $limit OFFSET $offset;
            """;
        AddParameters(command, query.Parameters);
        command.Parameters.AddWithValue("$limit", Math.Clamp(pageSize, 1, 500));
        command.Parameters.AddWithValue("$offset", (long)Math.Max(0, page - 1) * Math.Clamp(pageSize, 1, 500));

        var rows = new List<ParsedLogRow>(Math.Clamp(pageSize, 1, 500));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ParsedLogRow
            {
                Date = reader.GetString(0),
                Time = reader.GetString(1),
                Ip = reader.GetString(2),
                Method = reader.GetString(3),
                Uri = reader.GetString(4),
                Status = reader.GetString(5),
                Referrer = reader.GetString(6),
                UserAgent = reader.GetString(7)
            });
        }

        return rows;
    }

    public async Task<List<ParsedLogRow>> GetAnalysisSampleAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        int maxRows,
        CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        var query = BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        var nonStaticAssetPredicate = AddNonStaticAssetPredicate(command);
        command.CommandText = $"""
            SELECT Date, Time, Ip, Method, Uri, Status, Referrer, UserAgent
            FROM LogRows {query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} trim(Uri) <> '' AND {nonStaticAssetPredicate}
            ORDER BY CASE WHEN Status LIKE '5%' THEN 0 WHEN Status LIKE '4%' THEN 1 ELSE 2 END, Id DESC
            LIMIT $limit;
            """;
        AddParameters(command, query.Parameters);
        var limit = Math.Clamp(maxRows, 1, IisLogPreviewService.MaxPreviewRows);
        command.Parameters.AddWithValue("$limit", limit);

        var rows = new List<ParsedLogRow>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ParsedLogRow
            {
                Date = reader.GetString(0),
                Time = reader.GetString(1),
                Ip = reader.GetString(2),
                Method = reader.GetString(3),
                Uri = reader.GetString(4),
                Status = reader.GetString(5),
                Referrer = reader.GetString(6),
                UserAgent = reader.GetString(7)
            });
        }

        return rows;
    }

    public async Task<IReadOnlyList<LogQuestionUriEvidence>> GetQuestionUriEvidenceAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        IReadOnlyList<string> references,
        CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        if (references.Count == 0) return [];

        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        var query = BuildWhere(criteria);
        var evidence = new List<LogQuestionUriEvidence>(references.Count);
        foreach (var reference in references.Take(10))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = GetUriPath(reference);
            var uriPathSql = "CASE WHEN instr(Uri, '?') > 0 AND (instr(Uri, '#') = 0 OR instr(Uri, '?') < instr(Uri, '#')) THEN substr(Uri, 1, instr(Uri, '?') - 1) WHEN instr(Uri, '#') > 0 THEN substr(Uri, 1, instr(Uri, '#') - 1) ELSE Uri END";
            var pathWhere = $"{query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} Uri <> '' AND ({uriPathSql}) COLLATE NOCASE = $path COLLATE NOCASE";

            await using var exactStatusCommand = connection.CreateCommand();
            exactStatusCommand.CommandText = $"SELECT Status, COUNT(*) FROM LogRows {query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} Uri COLLATE NOCASE = $uri COLLATE NOCASE GROUP BY Status COLLATE NOCASE ORDER BY Status COLLATE NOCASE;";
            AddParameters(exactStatusCommand, query.Parameters);
            exactStatusCommand.Parameters.AddWithValue("$uri", reference);
            var exactStatusCounts = await ReadCountPairsAsync(exactStatusCommand, cancellationToken);

            await using var pathStatusCommand = connection.CreateCommand();
            pathStatusCommand.CommandText = $"SELECT Status, COUNT(*) FROM LogRows {pathWhere} GROUP BY Status COLLATE NOCASE ORDER BY Status COLLATE NOCASE;";
            AddParameters(pathStatusCommand, query.Parameters);
            pathStatusCommand.Parameters.AddWithValue("$path", path);
            var pathStatusCounts = await ReadCountPairsAsync(pathStatusCommand, cancellationToken);

            var exactWhere = $"{query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} Uri COLLATE NOCASE = $uri COLLATE NOCASE";
            var exactTrafficSources = await GetTrafficSourcesAsync(
                connection, exactWhere, query.Parameters, "$uri", reference, cancellationToken);
            var pathTrafficSources = await GetTrafficSourcesAsync(
                connection, pathWhere, query.Parameters, "$path", path, cancellationToken);
            var pathUserAgentSources = await GetAllUserAgentSourcesAsync(
                connection, pathWhere, query.Parameters, "$path", path, cancellationToken);

            await using var variantsCommand = connection.CreateCommand();
            variantsCommand.CommandText = $"""
                SELECT Uri, COUNT(*) AS VariantCount
                FROM LogRows {pathWhere}
                GROUP BY Uri COLLATE NOCASE
                ORDER BY VariantCount DESC, Uri COLLATE NOCASE ASC
                LIMIT 10;
                """;
            AddParameters(variantsCommand, query.Parameters);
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
                DeviceModels = LogAnalysisQuestionPrompt.ExtractDeviceModels(pathUserAgentSources)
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
        AddParameters(command, queryParameters);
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

    private static async Task<List<QuestionUriTrafficSource>> GetAllUserAgentSourcesAsync(
        SqliteConnection connection,
        string whereClause,
        IEnumerable<SqliteParameter> queryParameters,
        string matchParameterName,
        string matchValue,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT Ip, UserAgent, COUNT(*) AS RequestCount
            FROM LogRows {whereClause}
            GROUP BY Ip COLLATE NOCASE, UserAgent COLLATE NOCASE;
            """;
        AddParameters(command, queryParameters);
        command.Parameters.AddWithValue(matchParameterName, matchValue);

        var results = new List<QuestionUriTrafficSource>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new QuestionUriTrafficSource(
                string.Empty,
                reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                reader.GetInt64(2)));
        }

        return results;
    }

    private static string GetUriPath(string uri)
    {
        var queryIndex = uri.IndexOfAny(['?', '#']);
        return queryIndex < 0 ? uri : uri[..queryIndex];
    }

    public async Task<List<LogTrafficPath>> GetTopTrafficPathsAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        int take = 15,
        CancellationToken cancellationToken = default,
        string? ownerId = null)
    {
        await using var connection = await OpenWorkspaceConnectionAsync(workspaceId, ownerId, cancellationToken);
        var query = BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        var nonStaticAssetPredicate = AddNonStaticAssetPredicate(command);
        var normalizedPath = GetNormalizedUriPathSql();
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
        AddParameters(command, query.Parameters);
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
        connection.CreateCollation("OPSEYE_ORDINAL", static (left, right) => StringComparer.Ordinal.Compare(left, right));
        var query = BuildWhere(criteria);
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
            var nonStaticAsset = AddNonStaticAssetPredicate(command);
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
            AddParameters(command, query.Parameters);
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

        var (statusCounts, applicationStatusCounts) = await ReadSummaryStatusCountsAsync(connection, query, nonWhitespaceUri, cancellationToken);
        var applicationUrlCounts = await ReadSummaryCountsAsync(connection, query, "Uri", cancellationToken, applicationOnly: true, take: 8);
        var applicationIpCounts = await ReadSummaryCountsAsync(connection, query, "Ip", cancellationToken, applicationOnly: true, take: 5);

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

    private static async Task<(List<KeyValuePair<string, long>> StatusCounts, List<KeyValuePair<string, long>> ApplicationStatusCounts)> ReadSummaryStatusCountsAsync(
        SqliteConnection connection,
        (string Where, List<SqliteParameter> Parameters) query,
        string nonWhitespaceUri,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        var nonStaticAsset = AddNonStaticAssetPredicate(command);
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
        AddParameters(command, query.Parameters);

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

    private static async Task<List<KeyValuePair<string, long>>> ReadSummaryCountsAsync(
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
            var applicationPredicate = $"{GetNonWhitespaceUriPredicate()} AND ({AddNonStaticAssetPredicate(command)})";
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
        AddParameters(command, query.Parameters);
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

    private static string AddNonStaticAssetPredicate(SqliteCommand command)
    {
        var pathExpression = GetNormalizedUriPathSql();
        var predicates = new List<string>(LogAnalysisPresentationService.StaticAssetExtensions.Count);
        for (var index = 0; index < LogAnalysisPresentationService.StaticAssetExtensions.Count; index++)
        {
            var parameterName = $"$staticAsset{index}";
            command.Parameters.AddWithValue(parameterName, $"%{LogAnalysisPresentationService.StaticAssetExtensions[index]}");
            predicates.Add($"lower({pathExpression}) NOT LIKE lower({parameterName})");
        }

        return string.Join(" AND ", predicates);
    }

    private static string GetNormalizedUriPathSql() =>
        "CASE WHEN instr(Uri, '?') > 0 AND (instr(Uri, '#') = 0 OR instr(Uri, '?') < instr(Uri, '#')) THEN substr(Uri, 1, instr(Uri, '?') - 1) WHEN instr(Uri, '#') > 0 THEN substr(Uri, 1, instr(Uri, '#') - 1) ELSE Uri END";

    private static List<KeyValuePair<string, long>> SortCounts(Dictionary<string, long> counts, int take = 0)
    {
        var ordered = counts.OrderByDescending(item => item.Value).ThenBy(item => item.Key, StringComparer.Ordinal);
        return (take > 0 ? ordered.Take(take) : ordered).ToList();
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
        var query = BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Date, Time, Ip, Method, Uri, Status, Referrer, UserAgent FROM LogRows {query.Where} ORDER BY {BuildOrderBy(sorts)};";
        AddParameters(command, query.Parameters);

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

    public async Task DeleteAsync(string? workspaceId, CancellationToken cancellationToken = default, string? ownerId = null)
    {
        if (!await CanAccessAsync(workspaceId, ownerId, cancellationToken))
        {
            return;
        }

        await DeleteWorkspaceFilesAsync(workspaceId!, cancellationToken);
    }

    private async Task DeleteWorkspaceFilesAsync(string workspaceId, CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = GetPath(workspaceId) + suffix;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
                // An active reader may briefly hold a sidecar; expiry cleanup will retry later.
            }
        }
    }

    public async Task CleanupExpiredAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_root)) return;

        var threshold = DateTime.UtcNow - WorkspaceLifetime;
        foreach (var path in Directory.EnumerateFiles(_root, "*.sqlite"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.GetLastWriteTimeUtc(path) < threshold)
            {
                var id = Path.GetFileNameWithoutExtension(path);
                await DeleteWorkspaceFilesAsync(id, cancellationToken);
            }
        }
    }

    private string GetPath(string workspaceId)
    {
        if (!Guid.TryParseExact(workspaceId, "N", out _))
        {
            throw new InvalidOperationException("Invalid IIS log workspace identifier.");
        }

        return Path.Combine(_root, $"{workspaceId}.sqlite");
    }

    private async Task<SqliteConnection> OpenWorkspaceConnectionAsync(string workspaceId, string? ownerId, CancellationToken cancellationToken)
    {
        var path = GetPath(workspaceId);
        if (!File.Exists(path))
        {
            throw new UnauthorizedAccessException("The log workspace does not exist or does not belong to the current user.");
        }

        var connection = await OpenConnectionAsync(path, cancellationToken, refreshLastUse: false, mode: SqliteOpenMode.ReadWrite);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT OwnerId FROM WorkspaceMetadata LIMIT 1;";
            var storedOwner = await command.ExecuteScalarAsync(cancellationToken) as string;
            if (string.IsNullOrWhiteSpace(ownerId) || !string.Equals(storedOwner, ownerId, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("The log workspace does not belong to the current user.");
            }

            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private void EnsureAvailableSpace(long sourceBytes)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(_root)) ?? _root;
        var available = new DriveInfo(root).AvailableFreeSpace;
        var required = Math.Max(1L * 1024 * 1024 * 1024, checked(sourceBytes * 2 + 512L * 1024 * 1024));
        if (available < required)
        {
            throw new IOException($"Not enough free disk space for a disk-backed log workspace. Need about {required / (1024d * 1024 * 1024):0.##} GB free.");
        }
    }

    private void EnsureWorkspaceStorageCapacity(long reservedBytes)
    {
        var currentBytes = 0L;
        foreach (var path in Directory.EnumerateFiles(_root, "*.sqlite"))
        {
            currentBytes = checked(currentBytes + GetReservedBytes(path));
        }

        if (reservedBytes > _maxTotalBytes || currentBytes > _maxTotalBytes - reservedBytes)
        {
            throw new IOException(
                $"The temporary IIS log workspace limit of {_maxTotalBytes / (1024d * 1024 * 1024):0.##} GB would be exceeded.");
        }
    }

    private static long EstimateWorkspaceStorageBytes(long sourceBytes) =>
        Math.Max(1L * 1024 * 1024, checked(sourceBytes * 2 + 1L * 1024 * 1024));

    private static long GetReservedBytes(string path)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ReservedBytes FROM WorkspaceMetadata LIMIT 1;";
            return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return GetFileSize(path) + GetFileSize(path + "-wal") + GetFileSize(path + "-shm");
        }
    }

    private static long GetFileSize(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    private static async Task<SqliteConnection> OpenConnectionAsync(
        string path,
        CancellationToken cancellationToken,
        bool refreshLastUse = true,
        SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 30
        }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken);
            // Expiry is based on last use, not just upload completion, so actively browsed workspaces survive.
            if (refreshLastUse) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA busy_timeout=30000; PRAGMA temp_store=FILE;";
            await command.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static (string Where, List<SqliteParameter> Parameters) BuildWhere(IisLogFilterCriteria criteria)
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

        if (!string.IsNullOrWhiteSpace(criteria.StatusGroup))
        {
            clauses.Add("substr(Status, 1, length($statusGroup)) = $statusGroup");
            parameters.Add(new SqliteParameter("$statusGroup", criteria.StatusGroup.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(criteria.StatusCode))
        {
            clauses.Add("Status = $statusCode COLLATE NOCASE");
            parameters.Add(new SqliteParameter("$statusCode", criteria.StatusCode.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(criteria.TextQuery))
        {
            clauses.Add("(instr(lower(Ip), lower($text)) > 0 OR instr(lower(Uri), lower($text)) > 0 OR instr(lower(Referrer), lower($text)) > 0 OR instr(lower(UserAgent), lower($text)) > 0)");
            parameters.Add(new SqliteParameter("$text", criteria.TextQuery.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(criteria.ExcludeIpQuery))
        {
            var excludedIps = criteria.ExcludeIpQuery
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
            if (string.IsNullOrWhiteSpace(value)) return;
            var parameterName = $"$p{parameters.Count}";
            clauses.Add($"instr(lower({column}), lower({parameterName})) > 0");
            parameters.Add(new SqliteParameter(parameterName, value.Trim()));
        }
    }

    private static string BuildOrderBy(IReadOnlyList<LogRowSort> sorts)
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

    private static void AddParameters(SqliteCommand command, IEnumerable<SqliteParameter> parameters)
    {
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter.ParameterName, parameter.Value);
    }

    public sealed class WorkspaceWriter : IAsyncDisposable
    {
        private readonly string _path;
        private readonly SqliteConnection _connection;
        private readonly DateOnly _fallbackDate;
        private SqliteTransaction? _transaction;
        private int _uncommitted;
        private bool _completed;

        internal WorkspaceWriter(string id, string path, SqliteConnection connection, DateOnly fallbackDate)
        {
            Id = id;
            _path = path;
            _connection = connection;
            _fallbackDate = fallbackDate;
        }

        public string Id { get; }

        public async Task AppendAsync(IReadOnlyList<ParsedLogRow> rows, CancellationToken cancellationToken)
        {
            if (rows.Count == 0) return;
            _transaction ??= await _connection.BeginTransactionAsync(cancellationToken) as SqliteTransaction
                ?? throw new InvalidOperationException("Could not start IIS workspace transaction.");

            await using var command = _connection.CreateCommand();
            command.Transaction = _transaction;
            command.CommandText = "INSERT INTO LogRows (Date, Time, Ip, Method, Uri, Status, Referrer, UserAgent) VALUES ($date, $time, $ip, $method, $uri, $status, $referrer, $agent);";
            var date = command.Parameters.Add("$date", SqliteType.Text);
            var time = command.Parameters.Add("$time", SqliteType.Text);
            var ip = command.Parameters.Add("$ip", SqliteType.Text);
            var method = command.Parameters.Add("$method", SqliteType.Text);
            var uri = command.Parameters.Add("$uri", SqliteType.Text);
            var status = command.Parameters.Add("$status", SqliteType.Text);
            var referrer = command.Parameters.Add("$referrer", SqliteType.Text);
            var agent = command.Parameters.Add("$agent", SqliteType.Text);
            await command.PrepareAsync(cancellationToken);

            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                date.Value = DateOnly.TryParse(row.Date, out var parsedDate)
                    ? parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : _fallbackDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                time.Value = row.Time;
                ip.Value = row.Ip;
                method.Value = row.Method;
                uri.Value = row.Uri;
                status.Value = row.Status;
                referrer.Value = row.Referrer;
                agent.Value = row.UserAgent;
                await command.ExecuteNonQueryAsync(cancellationToken);
                _uncommitted++;
            }

            if (_uncommitted >= 10_000) await CommitAsync(cancellationToken);
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            await CommitAsync(cancellationToken);
            await using var command = _connection.CreateCommand();
            command.CommandText = """
                CREATE INDEX IX_LogRows_Date_Id ON LogRows(Date, Id);
                CREATE INDEX IX_LogRows_Date_Time_Id ON LogRows(Date, Time, Id);
                CREATE INDEX IX_LogRows_Date_Ip ON LogRows(Date, Ip);
                CREATE INDEX IX_LogRows_Ip_Id ON LogRows(Ip, Id);
                CREATE INDEX IX_LogRows_Status_Id ON LogRows(Status, Id);
                PRAGMA journal_mode=DELETE;
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
            await _connection.CloseAsync();
            _completed = true;
            File.SetLastWriteTimeUtc(_path, DateTime.UtcNow);
        }

        private async Task CommitAsync(CancellationToken cancellationToken)
        {
            if (_transaction is null) return;
            await _transaction.CommitAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;
            _uncommitted = 0;
            File.SetLastWriteTimeUtc(_path, DateTime.UtcNow);
        }

        public async ValueTask DisposeAsync()
        {
            if (_transaction is not null)
            {
                await _transaction.RollbackAsync();
                await _transaction.DisposeAsync();
            }
            await _connection.DisposeAsync();
            if (!_completed)
            {
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                {
                    try
                    {
                        var path = _path + suffix;
                        if (File.Exists(path)) File.Delete(path);
                    }
                    catch (IOException) { }
                }
            }
        }
    }
}
