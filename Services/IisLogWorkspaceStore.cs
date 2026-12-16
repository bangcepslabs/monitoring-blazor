using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;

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
public sealed partial class IisLogWorkspaceStore
{
    private readonly string _root;
    private readonly IisLogWorkspaceCapacityPolicy _capacityPolicy;
    private readonly SemaphoreSlim _capacityGate = new(1, 1);
    private static readonly TimeSpan WorkspaceLifetime = TimeSpan.FromHours(24);
    private const long DefaultMaxTotalBytes = 10L * 1024 * 1024 * 1024;

    public IisLogWorkspaceStore(IConfiguration configuration)
    {
        var dataDirectory = configuration.GetValue<string>("Monitoring:DataDirectory");
        _root = Path.Combine(
            string.IsNullOrWhiteSpace(dataDirectory) ? AppContext.BaseDirectory : dataDirectory,
            "iis-log-workspaces");
        Directory.CreateDirectory(_root);
        _capacityPolicy = new IisLogWorkspaceCapacityPolicy(
            _root,
            Math.Max(1, configuration.GetValue<long?>("Monitoring:LogWorkspace:MaxTotalBytes") ?? DefaultMaxTotalBytes));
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
            var reservedBytes = IisLogWorkspaceCapacityPolicy.EstimateWorkspaceStorageBytes(sourceBytes);
            _capacityPolicy.EnsureWorkspaceStorageCapacity(reservedBytes);
            _capacityPolicy.EnsureAvailableSpace(sourceBytes);

            var id = Guid.NewGuid().ToString("N");
            var path = GetPath(id);
            var maxPageCount = IisLogWorkspaceCapacityPolicy.GetMaxWorkspacePageCount(reservedBytes);
            SqliteConnection? connection = null;
            try
            {
                connection = await OpenConnectionAsync(path, cancellationToken);
                await using (var command = connection.CreateCommand())
                {
                    command.CommandText = $"""
                        PRAGMA page_size = {IisLogWorkspaceCapacityPolicy.WorkspacePageSize};
                        PRAGMA max_page_count = {maxPageCount};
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
        var query = IisLogWorkspaceQueryBuilder.BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM LogRows {query.Where};";
        IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);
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
        var query = IisLogWorkspaceQueryBuilder.BuildWhere(criteria);
        var orderBy = IisLogWorkspaceQueryBuilder.BuildOrderBy(sorts);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT Date, Time, Ip, Method, Uri, Status, Referrer, UserAgent
            FROM LogRows {query.Where}
            ORDER BY {orderBy}
            LIMIT $limit OFFSET $offset;
            """;
        IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);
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
        var query = IisLogWorkspaceQueryBuilder.BuildWhere(criteria);
        await using var command = connection.CreateCommand();
        var nonStaticAssetPredicate = IisLogWorkspaceQueryBuilder.AddNonStaticAssetPredicate(command);
        command.CommandText = $"""
            SELECT Date, Time, Ip, Method, Uri, Status, Referrer, UserAgent
            FROM LogRows {query.Where} {(query.Where.Length == 0 ? "WHERE" : "AND")} trim(Uri) <> '' AND {nonStaticAssetPredicate}
            ORDER BY CASE WHEN Status LIKE '5%' THEN 0 WHEN Status LIKE '4%' THEN 1 ELSE 2 END, Id DESC
            LIMIT $limit;
            """;
        IisLogWorkspaceQueryBuilder.AddParameters(command, query.Parameters);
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



}
