using Microsoft.Data.Sqlite;

namespace Monitoring.Blazor.Services;

internal sealed class SqliteMonitoringSnapshotQueueStore(string databasePath) : IMonitoringSnapshotQueueStore
{
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public async Task<MonitoringSnapshotQueueState> InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken, configureJournal: true);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS MonitoringSnapshotQueue (
                Sequence INTEGER PRIMARY KEY AUTOINCREMENT,
                PersistenceId TEXT NOT NULL UNIQUE,
                Payload TEXT NOT NULL,
                IsClaimed INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS MonitoringSnapshotQueueMetadata (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                PendingCount INTEGER NOT NULL DEFAULT 0,
                DroppedCount INTEGER NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        if (!await HasColumnAsync(connection, "MonitoringSnapshotQueue", "IsClaimed", cancellationToken))
        {
            await ExecuteSqlAsync(connection, "ALTER TABLE MonitoringSnapshotQueue ADD COLUMN IsClaimed INTEGER NOT NULL DEFAULT 0;", cancellationToken);
        }

        if (!await HasColumnAsync(connection, "MonitoringSnapshotQueueMetadata", "PendingCount", cancellationToken))
        {
            await ExecuteSqlAsync(
                connection,
                "ALTER TABLE MonitoringSnapshotQueueMetadata ADD COLUMN PendingCount INTEGER NOT NULL DEFAULT 0;",
                cancellationToken);
        }

        await ExecuteSqlAsync(
            connection,
            "INSERT OR IGNORE INTO MonitoringSnapshotQueueMetadata (Id, PendingCount, DroppedCount) VALUES (1, 0, 0);",
            cancellationToken);

        await ExecuteSqlAsync(
            connection,
            "CREATE INDEX IF NOT EXISTS IX_MonitoringSnapshotQueue_Unclaimed_Sequence ON MonitoringSnapshotQueue (Sequence) WHERE IsClaimed = 0; " +
            "UPDATE MonitoringSnapshotQueue SET IsClaimed = 0; " +
            "UPDATE MonitoringSnapshotQueueMetadata SET PendingCount = (SELECT COUNT(*) FROM MonitoringSnapshotQueue WHERE IsClaimed = 0) WHERE Id = 1;",
            cancellationToken);

        await using var stateCommand = connection.CreateCommand();
        stateCommand.CommandText = "SELECT PendingCount, DroppedCount FROM MonitoringSnapshotQueueMetadata WHERE Id = 1;";
        await using var reader = await stateCommand.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new MonitoringSnapshotQueueState(0, 0);
        }

        return new MonitoringSnapshotQueueState(reader.GetInt32(0), reader.GetInt64(1));
    }

    public async Task<MonitoringSnapshotQueueEnqueueResult> EnqueueAsync(
        MonitoringSnapshotQueueItem item,
        int capacity,
        CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO MonitoringSnapshotQueue (PersistenceId, Payload) VALUES ($id, $payload);";
                insert.Parameters.AddWithValue("$id", item.PersistenceId.ToString("D"));
                insert.Parameters.AddWithValue("$payload", System.Text.Json.JsonSerializer.Serialize(item));
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            await ExecuteSqlAsync(
                connection,
                "UPDATE MonitoringSnapshotQueueMetadata SET PendingCount = PendingCount + 1 WHERE Id = 1;",
                cancellationToken,
                transaction);

            var droppedCount = 0;
            var pendingCount = await ReadPendingCountAsync(connection, transaction, cancellationToken);
            if (pendingCount > capacity)
            {
                var overflowCount = pendingCount - capacity;
                await using (var trim = connection.CreateCommand())
                {
                    trim.Transaction = transaction;
                    trim.CommandText = """
                    DELETE FROM MonitoringSnapshotQueue
                    WHERE Sequence IN (
                        SELECT Sequence FROM MonitoringSnapshotQueue WHERE IsClaimed = 0
                        ORDER BY Sequence ASC LIMIT $overflowCount
                    );
                    SELECT changes();
                    """;
                    trim.Parameters.AddWithValue("$overflowCount", overflowCount);
                    droppedCount = Convert.ToInt32(await trim.ExecuteScalarAsync(cancellationToken));
                }

                if (droppedCount > 0)
                {
                    await using var updateMetadata = connection.CreateCommand();
                    updateMetadata.Transaction = transaction;
                    updateMetadata.CommandText = "UPDATE MonitoringSnapshotQueueMetadata SET PendingCount = PendingCount - $dropped, DroppedCount = DroppedCount + $dropped WHERE Id = 1;";
                    updateMetadata.Parameters.AddWithValue("$dropped", droppedCount);
                    await updateMetadata.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            var state = await ReadStateAsync(connection, cancellationToken);
            return new MonitoringSnapshotQueueEnqueueResult(state.PendingCount, droppedCount);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<IReadOnlyList<MonitoringSnapshotQueueItem>> ReadBatchAsync(int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            var records = new List<(long Sequence, string PersistenceId, string Payload)>(maxCount);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT Sequence, PersistenceId, Payload FROM MonitoringSnapshotQueue WHERE IsClaimed = 0 ORDER BY Sequence LIMIT $limit;";
                command.Parameters.AddWithValue("$limit", maxCount);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    records.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
                }
            }

            if (records.Count > 0)
            {
                await using var claim = connection.CreateCommand();
                claim.Transaction = transaction;
                var parameters = new string[records.Count];
                for (var index = 0; index < records.Count; index++)
                {
                    var name = $"$seq{index}";
                    parameters[index] = name;
                    claim.Parameters.AddWithValue(name, records[index].Sequence);
                }

                claim.CommandText = $"UPDATE MonitoringSnapshotQueue SET IsClaimed = 1 WHERE Sequence IN ({string.Join(",", parameters)});";
                await claim.ExecuteNonQueryAsync(cancellationToken);

                await using var updatePending = connection.CreateCommand();
                updatePending.Transaction = transaction;
                updatePending.CommandText = "UPDATE MonitoringSnapshotQueueMetadata SET PendingCount = PendingCount - $claimed WHERE Id = 1;";
                updatePending.Parameters.AddWithValue("$claimed", records.Count);
                await updatePending.ExecuteNonQueryAsync(cancellationToken);
            }

            var items = new MonitoringSnapshotQueueItem[records.Count];
            for (var index = 0; index < records.Count; index++)
            {
                var item = System.Text.Json.JsonSerializer.Deserialize<MonitoringSnapshotQueueItem>(records[index].Payload);
                if (item is null ||
                    item.PersistenceId == Guid.Empty ||
                    !Guid.TryParse(records[index].PersistenceId, out var rowPersistenceId) ||
                    item.PersistenceId != rowPersistenceId ||
                    item.Info is null ||
                    string.IsNullOrWhiteSpace(item.Info.Hostname) ||
                    item.Info.Ip is null ||
                    item.Info.Os is null ||
                    item.Info.Dynamic is null ||
                    item.Info.Dynamic.CpuInfo is null ||
                    item.Info.Dynamic.MemoryInfo is null ||
                    item.Info.Dynamic.DiskInfo is null ||
                    item.Info.Dynamic.NetworkInfo is null)
                {
                    throw new System.Text.Json.JsonException("A queued monitoring snapshot payload has an invalid shape.");
                }

                items[index] = item;
            }

            await transaction.CommitAsync(cancellationToken);
            return items;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<Guid> persistenceIds, CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            var parameterNames = new string[persistenceIds.Count];
            for (var index = 0; index < persistenceIds.Count; index++)
            {
                parameterNames[index] = $"$id{index}";
            }

            var unclaimedCount = 0;
            await using (var countUnclaimed = connection.CreateCommand())
            {
                countUnclaimed.Transaction = transaction;
                countUnclaimed.CommandText = $"SELECT COUNT(*) FROM MonitoringSnapshotQueue WHERE IsClaimed = 0 AND PersistenceId IN ({string.Join(",", parameterNames)});";
                var index = 0;
                foreach (var id in persistenceIds)
                {
                    countUnclaimed.Parameters.AddWithValue(parameterNames[index++], id.ToString("D"));
                }

                unclaimedCount = Convert.ToInt32(await countUnclaimed.ExecuteScalarAsync(cancellationToken));
            }

            await using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;
                var index = 0;
                foreach (var id in persistenceIds)
                {
                    delete.Parameters.AddWithValue(parameterNames[index++], id.ToString("D"));
                }

                delete.CommandText = $"DELETE FROM MonitoringSnapshotQueue WHERE PersistenceId IN ({string.Join(",", parameterNames)});";
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }

            if (unclaimedCount > 0)
            {
                await using var updatePending = connection.CreateCommand();
                updatePending.Transaction = transaction;
                updatePending.CommandText = "UPDATE MonitoringSnapshotQueueMetadata SET PendingCount = MAX(0, PendingCount - $deleted) WHERE Id = 1;";
                updatePending.Parameters.AddWithValue("$deleted", unclaimedCount);
                await updatePending.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return (await ReadStateAsync(connection, cancellationToken)).PendingCount;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken, bool configureJournal = false)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 10
        }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var pragma = connection.CreateCommand();
            pragma.CommandText = configureJournal
                ? "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;"
                : "PRAGMA synchronous = NORMAL;";
            await pragma.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<MonitoringSnapshotQueueState> ReadStateAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PendingCount, DroppedCount FROM MonitoringSnapshotQueueMetadata WHERE Id = 1;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new MonitoringSnapshotQueueState(reader.GetInt32(0), reader.GetInt64(1))
            : new MonitoringSnapshotQueueState(0, 0);
    }

    private static async Task<int> ReadPendingCountAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT PendingCount FROM MonitoringSnapshotQueueMetadata WHERE Id = 1;";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<bool> HasColumnAsync(
        SqliteConnection connection,
        string tableName,
        string columnName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task ExecuteSqlAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken,
        SqliteTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
