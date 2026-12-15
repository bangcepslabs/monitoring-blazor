using System.Globalization;
using Microsoft.Data.Sqlite;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed partial class IisLogWorkspaceStore
{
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
