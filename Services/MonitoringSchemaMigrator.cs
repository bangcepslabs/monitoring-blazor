using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

internal static class MonitoringSchemaMigrator
{
    private const string ApplicationLockResource = "OpsEye.SchemaMigration";

    public static async Task MigrateAsync(MonitoringDbContext db, CancellationToken cancellationToken = default)
    {
        var connection = db.Database.GetDbConnection();
        var wasOpen = connection.State == ConnectionState.Open;
        if (!wasOpen)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
        }

        var lockAcquired = false;
        await MonitoringSchemaMigrationCleanup.RunWithCleanupAsync(async () =>
        {
            await AcquireApplicationLockAsync(connection, cancellationToken);
            lockAcquired = true;

            await db.Database.EnsureCreatedAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(SqlScripts.EnsureSchemaMigrationHistory, cancellationToken);

            var currentVersion = await ReadCurrentVersionAsync(connection, cancellationToken);
            foreach (var migration in MonitoringSchemaMigrationPlan.GetPending(currentVersion))
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                foreach (var command in migration.Commands)
                {
                    await db.Database.ExecuteSqlRawAsync(command, cancellationToken);
                }

                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO [dbo].[OpsEyeSchemaMigrations] ([Version], [Name], [AppliedUtc]) VALUES ({migration.Version}, {migration.Name}, SYSUTCDATETIME())",
                    cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            // These outboxes are polled by hosted workers immediately after startup.
            // Repair them even when migration history claims the database is current,
            // since older or manually modified databases can have schema drift.
            await db.Database.ExecuteSqlRawAsync(SqlScripts.EnsureAlertNotificationOutbox, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(SqlScripts.EnsurePasswordResetEmailOutboxTable, cancellationToken);
            await MonitoringSchemaValidator.ValidateAsync(db, cancellationToken);
        }, () =>
        {
            return MonitoringSchemaMigrationCleanup.ReleaseLockAndCloseAsync(
                token => ReleaseApplicationLockAsync(connection, token),
                lockAcquired,
                wasOpen ? null : () => db.Database.CloseConnectionAsync());
        });
    }

    private static async Task<int> ReadCurrentVersionAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT [Version] FROM [dbo].[OpsEyeSchemaMigrations] ORDER BY [Version];";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var appliedVersions = new List<int>();
        while (await reader.ReadAsync(cancellationToken))
        {
            appliedVersions.Add(reader.GetInt32(0));
        }

        return MonitoringSchemaMigrationPlan.GetCurrentVersion(appliedVersions);
    }

    private static async Task AcquireApplicationLockAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
DECLARE @result int;
EXEC @result = sys.sp_getapplock
    @Resource = @resource,
    @LockMode = N'Exclusive',
    @LockOwner = N'Session',
    @LockTimeout = 120000;
SELECT @result;
""";
        AddResourceParameter(command);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        var result = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        if (result < 0)
        {
            throw new InvalidOperationException($"Could not acquire the database schema migration lock (SQL result {result}).");
        }
    }

    private static async Task ReleaseApplicationLockAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
DECLARE @result int;
EXEC @result = sys.sp_releaseapplock
    @Resource = @resource,
    @LockOwner = N'Session';
SELECT @result;
""";
        AddResourceParameter(command);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        var result = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        if (result < 0)
        {
            throw new InvalidOperationException($"Could not release the database schema migration lock (SQL result {result}).");
        }
    }

    private static void AddResourceParameter(DbCommand command)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@resource";
        parameter.DbType = DbType.String;
        parameter.Size = 255;
        parameter.Value = ApplicationLockResource;
        command.Parameters.Add(parameter);
    }
}
