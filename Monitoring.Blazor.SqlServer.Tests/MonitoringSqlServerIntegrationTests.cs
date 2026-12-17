using System.Data.Common;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.SqlServer.Tests;

public sealed class MonitoringSqlServerIntegrationTests
{
    [Fact]
    public async Task SqlErrorDiagnostics_ExtractsNumberFromNestedSqlException()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM [dbo].[OpsEyeDiagnosticsMissingTable];";

        var sqlException = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteReaderAsync());
        var wrappedException = new InvalidOperationException("Database operation failed.", sqlException);

        Assert.Equal(208, SqlErrorDiagnostics.FindErrorNumber(sqlException));
        Assert.Equal(208, SqlErrorDiagnostics.FindErrorNumber(wrappedException));
    }

    [Fact]
    public async Task SchemaMigration_CreatesEveryEfMappedTableAndColumn()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeModelSchema_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using var db = new MonitoringDbContext(options);
            await MonitoringSchemaMigrator.MigrateAsync(db);
            await db.Database.OpenConnectionAsync();

            var actualColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = db.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = "SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS;";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    actualColumns.Add($"{reader.GetString(0)}.{reader.GetString(1)}.{reader.GetString(2)}");
                }
            }

            var missingColumns = db.Model.GetEntityTypes()
                .Where(entity => entity.FindPrimaryKey() is not null)
                .SelectMany(entity =>
                {
                    var tableName = entity.GetTableName();
                    if (string.IsNullOrWhiteSpace(tableName)) return [];

                    var schema = entity.GetSchema() ?? "dbo";
                    var table = StoreObjectIdentifier.Table(tableName, entity.GetSchema());
                    return entity.GetProperties()
                        .Select(property => property.GetColumnName(table))
                        .Where(column => !string.IsNullOrWhiteSpace(column))
                        .Select(column => new { Schema = schema, Table = tableName, Column = column! });
                })
                .Where(column => !actualColumns.Contains($"{column.Schema}.{column.Table}.{column.Column}"))
                .Select(column => $"[{column.Schema}].[{column.Table}].[{column.Column}]")
                .ToArray();

            Assert.Empty(missingColumns);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task SnapshotPersistenceMigration_PreservesLegacyRowsAndDefaultsNewIds()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeSnapshotPersistence_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using (var initialDb = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(initialDb);
            }

            await ExecuteDatabaseCommandAsync(databaseConnectionString, """
                DROP INDEX [IX_HostSnapshots_PersistenceId] ON [dbo].[HostSnapshots];
                ALTER TABLE [dbo].[HostSnapshots] DROP CONSTRAINT [DF_HostSnapshots_PersistenceId];
                ALTER TABLE [dbo].[HostSnapshots] DROP COLUMN [PersistenceId];
                DELETE FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 11;

                INSERT INTO [dbo].[HostSnapshots]
                    ([Hostname], [Ip], [Os], [CpuUsage], [MemoryUsage], [DiskUsage], [SentMbps], [RecvMbps], [BytesSent], [BytesRecv], [CreatedUtc])
                VALUES
                    (N'legacy-one', N'192.0.2.1', N'Windows', 1, 2, 3, 4, 5, 6, 7, SYSUTCDATETIME()),
                    (N'legacy-two', N'192.0.2.2', N'Windows', 1, 2, 3, 4, 5, 6, 7, SYSUTCDATETIME());
                """);

            await using (var repairedDb = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(repairedDb);

                var legacySnapshots = await repairedDb.HostSnapshots
                    .Where(snapshot => snapshot.Hostname.StartsWith("legacy-"))
                    .OrderBy(snapshot => snapshot.Hostname)
                    .ToListAsync();
                Assert.Equal(["legacy-one", "legacy-two"], legacySnapshots.Select(snapshot => snapshot.Hostname));
                Assert.All(legacySnapshots, snapshot => Assert.Null(snapshot.PersistenceId));

                await ExecuteDatabaseCommandAsync(databaseConnectionString, """
                    INSERT INTO [dbo].[HostSnapshots]
                        ([Hostname], [Ip], [Os], [CpuUsage], [MemoryUsage], [DiskUsage], [SentMbps], [RecvMbps], [BytesSent], [BytesRecv], [CreatedUtc])
                    VALUES
                        (N'new-host', N'192.0.2.3', N'Windows', 1, 2, 3, 4, 5, 6, 7, SYSUTCDATETIME());
                    """);

                var newSnapshot = await repairedDb.HostSnapshots.SingleAsync(snapshot => snapshot.Hostname == "new-host");
                Assert.NotNull(newSnapshot.PersistenceId);

                await repairedDb.Database.OpenConnectionAsync();
                await using var migrationVersionCommand = repairedDb.Database.GetDbConnection().CreateCommand();
                migrationVersionCommand.CommandText = "SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 11;";
                Assert.Equal(1, Convert.ToInt32(await migrationVersionCommand.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));

                await using var duplicateSnapshotCommand = repairedDb.Database.GetDbConnection().CreateCommand();
                duplicateSnapshotCommand.CommandText = """
                    INSERT INTO [dbo].[HostSnapshots]
                        ([PersistenceId], [Hostname], [Ip], [Os], [CpuUsage], [MemoryUsage], [DiskUsage], [SentMbps], [RecvMbps], [BytesSent], [BytesRecv], [CreatedUtc])
                    VALUES
                        (@PersistenceId, N'duplicate-host', N'192.0.2.4', N'Windows', 1, 2, 3, 4, 5, 6, 7, SYSUTCDATETIME());
                    """;
                var duplicateIdParameter = duplicateSnapshotCommand.CreateParameter();
                duplicateIdParameter.ParameterName = "@PersistenceId";
                duplicateIdParameter.DbType = System.Data.DbType.Guid;
                duplicateIdParameter.Value = newSnapshot.PersistenceId!.Value;
                duplicateSnapshotCommand.Parameters.Add(duplicateIdParameter);
                var duplicateIdException = await Assert.ThrowsAsync<SqlException>(
                    () => duplicateSnapshotCommand.ExecuteNonQueryAsync());
                Assert.Contains(duplicateIdException.Errors.Cast<SqlError>(), error => error.Number is 2601 or 2627);
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task ConcurrentAdminChanges_PreserveOneAvailableAdmin()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeAdminInvariant_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var raceBarrier = new AdminCountRaceBarrier();
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(raceBarrier)
                .Options;
            var factory = new SqlServerTestDbContextFactory(options);
            await using (var db = await factory.CreateDbContextAsync())
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
                db.Members.AddRange(
                    new MemberEntity { UserName = "admin-one", DisplayName = "Admin One", PasswordHash = "test", Role = "Admin", IsActive = true, CreatedUtc = DateTime.UtcNow },
                    new MemberEntity { UserName = "admin-two", DisplayName = "Admin Two", PasswordHash = "test", Role = "Admin", IsActive = true, CreatedUtc = DateTime.UtcNow },
                    new MemberEntity { UserName = "admin-three", DisplayName = "Admin Three", PasswordHash = "test", Role = "Admin", IsActive = true, CreatedUtc = DateTime.UtcNow });
                await db.SaveChangesAsync();
            }

            var administration = new MemberAdministrationService(
                factory,
                new PasswordHasher<MemberEntity>(),
                new AuditLogService(factory, new HttpContextAccessor(), NullLogger<AuditLogService>.Instance));
            List<long> adminIds;
            await using (var idDb = await factory.CreateDbContextAsync())
            {
                adminIds = await idDb.Members.OrderBy(member => member.Id).Select(member => member.Id).ToListAsync();
            }
            var operations = new Func<long, Task>[]
            {
                id => administration.SetMemberActiveAsync(id, false),
                id => administration.LockMemberAsync(id),
                id => administration.UpdateRoleAsync(id, "User")
            };
            var outcomes = await Task.WhenAll(adminIds.Select(async (id, index) =>
            {
                try
                {
                    await operations[index](id);
                    return (Id: id, Error: (string?)null);
                }
                catch (InvalidOperationException exception)
                {
                    return (Id: id, Error: exception.Message);
                }
            }));

            Assert.Equal(2, outcomes.Count(outcome => outcome.Error is null));
            Assert.Single(outcomes, outcome => outcome.Error == ActiveAdminInvariant.ViolationMessage);
            Assert.Equal(3, raceBarrier.AvailabilityQueryCount);
            await using var verificationDb = await factory.CreateDbContextAsync();
            Assert.Equal(1, await verificationDb.Members.CountAsync(member =>
                member.IsActive && member.Role == "Admin" && (member.LockoutUntilUtc == null || member.LockoutUntilUtc <= DateTime.UtcNow)));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task ApiMetricsPersistence_AccumulatesConcurrentWritersForSameHourlyBucket()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeApiMetricRace_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var barrier = new ApiMetricReadBarrier();
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(barrier)
                .Options;
            var factory = new SqlServerTestDbContextFactory(options);
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
            }

            var firstMetrics = new ApiMetricsState();
            var secondMetrics = new ApiMetricsState();
            for (var index = 0; index < 3; index++) firstMetrics.Record("/api/race", 200, 20);
            for (var index = 0; index < 4; index++) secondMetrics.Record("/api/race", 500, 30);
            var firstWorker = new ApiMetricsPersistenceWorker(
                firstMetrics, factory, new MonitoringHealthState(), ReadyDatabaseInitializationHealthState(),
                NullLogger<ApiMetricsPersistenceWorker>.Instance);
            var secondWorker = new ApiMetricsPersistenceWorker(
                secondMetrics, factory, new MonitoringHealthState(), ReadyDatabaseInitializationHealthState(),
                NullLogger<ApiMetricsPersistenceWorker>.Instance);
            var persist = typeof(ApiMetricsPersistenceWorker).GetMethod(
                "PersistAsync",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(persist);

            await Task.WhenAll(
                (Task)persist!.Invoke(firstWorker, [CancellationToken.None])!,
                (Task)persist.Invoke(secondWorker, [CancellationToken.None])!);

            barrier.Disable();
            barrier.AssertBothReadsArrivedIfReadsWereUsed();
            await using var verificationDb = new MonitoringDbContext(options);
            var bucket = await verificationDb.ApiMetricBuckets.SingleAsync();
            Assert.Equal(7, bucket.Requests);
            Assert.Equal(4, bucket.Errors);
            Assert.Equal(180, bucket.TotalMs);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task RetentionBatchDelete_UsesBoundedSqlServerDeletesAndKeepsRecentRows()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeRetentionBatches_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var commandCounter = new DeleteCommandCounter();
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(commandCounter)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
                var cutoff = DateTime.UtcNow.AddDays(-30);
                db.HostSnapshots.AddRange(
                    Enumerable.Range(0, 1_001).Select(index => new HostSnapshotEntity
                    {
                        Hostname = $"old-{index}",
                        CreatedUtc = cutoff.AddDays(-1)
                    }));
                db.HostSnapshots.Add(new HostSnapshotEntity { Hostname = "recent", CreatedUtc = cutoff.AddDays(1) });
                await db.SaveChangesAsync();
            }

            var deletionOptions = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(commandCounter)
                .Options;
            await using var cleanupDb = new MonitoringDbContext(deletionOptions);
            commandCounter.Reset();

            var deleted = await RetentionBatchDelete.DeleteAsync(
                cleanupDb.HostSnapshots.Where(item => item.CreatedUtc < DateTime.UtcNow.AddDays(-30)));

            Assert.Equal(1_001, deleted);
            Assert.Equal(3, commandCounter.DeleteCount);
            Assert.Equal(["recent"], await cleanupDb.HostSnapshots.Select(item => item.Hostname).ToListAsync());
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task AdminTableSizeQuery_CountsRowsOnceAndIncludesAuthenticationTables()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeTableSizes_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
                db.HostSnapshots.AddRange(Enumerable.Range(0, 3).Select(index => new HostSnapshotEntity
                {
                    Hostname = $"node-{index}",
                    CreatedUtc = DateTime.UtcNow.AddMinutes(-index)
                }));
                await db.SaveChangesAsync();
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX [IX_HostSnapshots_TableSizeTest] ON [dbo].[HostSnapshots] ([CreatedUtc])");

                var tableSizesBeforeLob = await db.DatabaseTableSizes
                    .FromSqlRaw(AdminMonitoringEndpointExtensions.DatabaseTableSizeQuery)
                    .AsNoTracking()
                    .ToListAsync();

                var hostSnapshotSizeBeforeLob = Assert.Single(tableSizesBeforeLob, row => row.TableName == "HostSnapshots");
                Assert.Equal(3, hostSnapshotSizeBeforeLob.RowCount);
                Assert.True(hostSnapshotSizeBeforeLob.SizeMb > 0);

                await db.Database.ExecuteSqlRawAsync("ALTER TABLE [dbo].[HostSnapshots] ADD [TableSizeLobTest] nvarchar(max) NULL");
                await db.Database.ExecuteSqlRawAsync(
                    "UPDATE [dbo].[HostSnapshots] SET [TableSizeLobTest] = REPLICATE(CONVERT(nvarchar(max), N'x'), 100000) WHERE [Hostname] = N'node-0'");

                var tableSizes = await db.DatabaseTableSizes
                    .FromSqlRaw(AdminMonitoringEndpointExtensions.DatabaseTableSizeQuery)
                    .AsNoTracking()
                    .ToListAsync();
                var hostSnapshotSizeWithLob = Assert.Single(tableSizes, row => row.TableName == "HostSnapshots");
                Assert.Equal(3, hostSnapshotSizeWithLob.RowCount);
                Assert.True(hostSnapshotSizeWithLob.SizeMb > hostSnapshotSizeBeforeLob.SizeMb);
                Assert.Contains(tableSizes, row => row.TableName == "MemberSessions");
                Assert.Contains(tableSizes, row => row.TableName == "MemberLoginAttempts");
                Assert.Contains(tableSizes, row => row.TableName == "MemberAuditLogs");
                Assert.Contains(tableSizes, row => row.TableName == "PasswordResetRequests");
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task DatabaseInitializationRecoveryWorker_RetriesAndAppliesSqlServerSchema()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeDbRecovery_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        var options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseSqlServer(databaseConnectionString)
            .Options;
        var dbFactory = new SqlServerTestDbContextFactory(options);
        var initializer = new FailFirstDatabaseInitializationRunner(
            new DatabaseInitializationRunner(dbFactory, new AlertSuppressor(dbFactory)));
        var healthState = new DatabaseInitializationHealthState();
        var worker = new DatabaseInitializationRecoveryWorker(
            initializer,
            healthState,
            new DatabaseInitializationRetryOptions(TimeSpan.FromMilliseconds(10)),
            NullLogger<DatabaseInitializationRecoveryWorker>.Instance);
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await initializer.SecondAttemptStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(healthState.IsReady);
            Assert.Equal(nameof(InvalidOperationException), healthState.FailureType);

            initializer.AllowSecondAttemptToRun();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!healthState.IsReady)
            {
                await Task.Delay(10, timeout.Token);
            }

            Assert.Null(healthState.FailureType);
            Assert.Equal(2, initializer.Attempts);

            await using var verificationDb = new MonitoringDbContext(options);
            await verificationDb.Database.OpenConnectionAsync();
            await using var command = verificationDb.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 7";
            Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(await verificationDb.Database.CanConnectAsync());
        }
        finally
        {
            initializer.AllowSecondAttemptToRun();
            await worker.StopAsync(CancellationToken.None);
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task EventTimelineQuery_ExecutesCombinedSqlServerQuery()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeTimeline_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var commandCounter = new SelectCommandCounter();
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(commandCounter)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
                var now = DateTime.UtcNow;
                db.AlertEvents.AddRange(
                    new AlertEventEntity { Hostname = "node", Metric = "cpu", Message = "alert", Type = AlertType.Threshold, TimestampUtc = now },
                    new AlertEventEntity { Hostname = "node", Metric = "memory", Message = "older alert", Type = AlertType.Threshold, TimestampUtc = now.AddMinutes(-1) });
                db.MemberLoginAttempts.Add(new MemberLoginAttemptEntity { UserName = "operator", Reason = "login", IpAddress = "192.0.2.4", Success = true, CreatedUtc = now });
                db.MemberAuditLogs.Add(new MemberAuditLogEntity { ActorUserName = "operator", Action = "settings_changed", Details = "settings", Success = true, CreatedUtc = now });
                await db.SaveChangesAsync();
            }
            commandCounter.Reset();

            var service = new EventTimelineService(new SqlServerTestDbContextFactory(options));
            var events = await service.GetRecentEventsAsync(take: 3, includeSecurityEvents: true);

            Assert.Collection(events,
                item => Assert.Equal("Alert", item.Category),
                item => Assert.Equal("Login", item.Category),
                item => Assert.Equal("Audit", item.Category));
            Assert.Equal(1, commandCounter.SelectCount);
            Assert.Equal(4, commandCounter.LastSelectCommand.Split("TOP", StringSplitOptions.None).Length - 1);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task TopIpAccessQuery_ExecutesServerSideAndReturnsOnlyRequestedRows()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeTopIp_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using var db = new MonitoringDbContext(options);
            await MonitoringSchemaMigrator.MigrateAsync(db);
            db.LogIpDailyStats.AddRange(
                new LogIpDailyStatEntity { ServerName = "server-b", LogDate = new DateOnly(2026, 12, 11), Ip = "192.0.2.3", RequestCount = 20 },
                new LogIpDailyStatEntity { ServerName = "server-b", LogDate = new DateOnly(2026, 12, 11), Ip = "192.0.2.1", RequestCount = 20 },
                new LogIpDailyStatEntity { ServerName = "server-b", LogDate = new DateOnly(2026, 12, 11), Ip = "192.0.2.2", RequestCount = 10 },
                new LogIpDailyStatEntity { ServerName = "server-a", LogDate = new DateOnly(2026, 12, 11), Ip = "198.51.100.1", RequestCount = 5 });
            await db.SaveChangesAsync();

            var rows = await LogEndpointExtensions.QueryTopIpGroupsAsync(
                db.LogIpDailyStats.AsNoTracking().Where(item => item.LogDate == new DateOnly(2026, 12, 11)),
                2,
                CancellationToken.None);

            Assert.Collection(rows,
                group =>
                {
                    Assert.Equal("server-a", group.ServerName);
                    Assert.Equal(["198.51.100.1"], group.Items.Select(item => item.Ip));
                },
                group =>
                {
                    Assert.Equal("server-b", group.ServerName);
                    Assert.Equal(["192.0.2.1", "192.0.2.3"], group.Items.Select(item => item.Ip));
                });
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task ConcurrentSchemaMigrations_AreSerializedAndPersistSessionData()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeIntegration_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            var initializationAttempts = 0;
            await using (var firstContext = new MonitoringDbContext(options))
            await using (var secondContext = new MonitoringDbContext(options))
            {
                await Task.WhenAll(
                    DatabaseStartupInitializer.ExecuteWithRetryAsync(firstContext, async cancellationToken =>
                    {
                        if (Interlocked.Increment(ref initializationAttempts) == 1)
                        {
                            throw new TimeoutException("Simulated transient SQL Server startup failure.");
                        }

                        await MonitoringSchemaMigrator.MigrateAsync(firstContext, cancellationToken);
                    }),
                    MonitoringSchemaMigrator.MigrateAsync(secondContext));
            }
            Assert.Equal(2, initializationAttempts);

            var factory = new SqlServerTestDbContextFactory(options);
            const string token = "sql-server-integration-session-token";
            const string resetSessionToken = "sql-server-integration-reset-session-token";
            const string deactivatedSessionToken = "sql-server-integration-deactivated-session-token";
            const string lockedSessionToken = "sql-server-integration-locked-session-token";
            const string changedPasswordSessionToken = "sql-server-integration-changed-password-session-token";
            var passwordHasher = new PasswordHasher<MemberEntity>();
            const string concurrentLoginUserName = "concurrent-login-user";
            long resetMemberId, deactivatedMemberId, lockedMemberId, changedPasswordMemberId;
            await using (var db = await factory.CreateDbContextAsync())
            {
                var nowUtc = DateTime.UtcNow;
                db.Members.Add(new MemberEntity
                {
                    UserName = "integration-user",
                    DisplayName = "Integration User",
                    PasswordHash = "test-hash",
                    CreatedUtc = nowUtc,
                    IsActive = true
                });
                await db.SaveChangesAsync();
                var member = await db.Members.SingleAsync(item => item.UserName == "integration-user");
                var resetMember = new MemberEntity
                {
                    UserName = "reset-session-user",
                    DisplayName = "Reset Session User",
                    CreatedUtc = nowUtc,
                    IsActive = true
                };
                resetMember.PasswordHash = passwordHasher.HashPassword(resetMember, "Strong!Password123");
                db.Members.Add(resetMember);
                await db.SaveChangesAsync();
                resetMemberId = resetMember.Id;
                var deactivatedMember = new MemberEntity
                {
                    UserName = "deactivated-session-user",
                    DisplayName = "Deactivated Session User",
                    CreatedUtc = nowUtc,
                    IsActive = true
                };
                deactivatedMember.PasswordHash = passwordHasher.HashPassword(deactivatedMember, "Strong!Password123");
                var lockedMember = new MemberEntity
                {
                    UserName = "locked-session-user",
                    DisplayName = "Locked Session User",
                    CreatedUtc = nowUtc,
                    IsActive = true
                };
                lockedMember.PasswordHash = passwordHasher.HashPassword(lockedMember, "Strong!Password123");
                var changedPasswordMember = new MemberEntity
                {
                    UserName = "changed-password-session-user",
                    DisplayName = "Changed Password Session User",
                    CreatedUtc = nowUtc,
                    IsActive = true
                };
                changedPasswordMember.PasswordHash = passwordHasher.HashPassword(changedPasswordMember, "Strong!Password123");
                db.Members.AddRange(deactivatedMember, lockedMember, changedPasswordMember);
                await db.SaveChangesAsync();
                deactivatedMemberId = deactivatedMember.Id;
                lockedMemberId = lockedMember.Id;
                changedPasswordMemberId = changedPasswordMember.Id;
                db.MemberSessions.Add(new MemberSessionEntity
                {
                    SessionId = SessionTokenHash.Hash(token),
                    MemberId = member.Id,
                    CreatedUtc = nowUtc,
                    LastSeenUtc = nowUtc,
                    ExpiresUtc = nowUtc.AddHours(1)
                });
                db.MemberSessions.Add(new MemberSessionEntity
                {
                    SessionId = SessionTokenHash.Hash(resetSessionToken),
                    MemberId = resetMember.Id,
                    CreatedUtc = nowUtc,
                    LastSeenUtc = nowUtc,
                    ExpiresUtc = nowUtc.AddHours(1)
                });
                db.MemberSessions.AddRange(
                    CreateSession(deactivatedSessionToken, deactivatedMember.Id, nowUtc),
                    CreateSession(lockedSessionToken, lockedMember.Id, nowUtc),
                    CreateSession(changedPasswordSessionToken, changedPasswordMember.Id, nowUtc));
                db.PasswordResetRequests.Add(new PasswordResetRequestEntity
                {
                    UserName = resetMember.UserName,
                    TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("concurrent-reset-token"))).ToLowerInvariant(),
                    CreatedUtc = nowUtc,
                    ExpiresUtc = nowUtc.AddMinutes(30)
                });
                var concurrentLoginMember = new MemberEntity
                {
                    UserName = concurrentLoginUserName,
                    DisplayName = "Concurrent Login User",
                    PasswordHash = "pending-hash",
                    CreatedUtc = nowUtc,
                    IsActive = true
                };
                concurrentLoginMember.PasswordHash = passwordHasher.HashPassword(concurrentLoginMember, "Strong!Password123");
                db.Members.Add(concurrentLoginMember);
                await db.SaveChangesAsync();
            }

            var validator = new MemberSessionValidator(factory);
            Assert.True(await validator.IsValidAsync(token, 1));
            var memberAdministration = new MemberAdministrationService(
                factory,
                passwordHasher,
                new AuditLogService(factory, new HttpContextAccessor(), NullLogger<AuditLogService>.Instance));
            await memberAdministration.UpdateRoleAsync(1, "Admin");
            Assert.False(await validator.IsValidAsync(token, 1));

            await memberAdministration.SetMemberActiveAsync(deactivatedMemberId, false);
            await memberAdministration.SetMemberActiveAsync(deactivatedMemberId, true);
            Assert.False(await validator.IsValidAsync(deactivatedSessionToken, deactivatedMemberId));

            await memberAdministration.LockMemberAsync(lockedMemberId, "integration test");
            Assert.False(await validator.IsValidAsync(lockedSessionToken, lockedMemberId));

            await memberAdministration.ChangePasswordAsync(changedPasswordMemberId, "Changed!Password456");
            Assert.False(await validator.IsValidAsync(changedPasswordSessionToken, changedPasswordMemberId));

            const string recoveryCode = "a1b2-c3d4-e5f6";
            var recoveryCodeHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("A1B2C3D4E5F6"))).ToLowerInvariant();
            await using (var db = await factory.CreateDbContextAsync())
            {
                var member = await db.Members.SingleAsync(item => item.UserName == "integration-user");
                member.TwoFactorEnabled = true;
                db.MemberRecoveryCodes.Add(new MemberRecoveryCodeEntity
                {
                    MemberId = member.Id,
                    CodeHash = recoveryCodeHash,
                    CreatedUtc = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }

            var recoveryLookupBarrier = new RecoveryCodeLookupBarrier();
            var passwordLoginLookupBarrier = new PasswordLoginLookupBarrier();
            var passwordResetLookupBarrier = new PasswordResetLookupBarrier();
            var authOptions = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(recoveryLookupBarrier, passwordLoginLookupBarrier, passwordResetLookupBarrier)
                .Options;
            var authFactory = new SqlServerTestDbContextFactory(authOptions);
            var dataProtectionProvider = DataProtectionProvider.Create("OpsEye.SqlServer.Tests");
            var authConfiguration = new ConfigurationBuilder().Build();
            var httpContextAccessor = new HttpContextAccessor();
            var authAudit = new AuditLogService(authFactory, httpContextAccessor, NullLogger<AuditLogService>.Instance);
            var emailSettings = new EmailSettingsRepository(
                authConfiguration,
                new SettingsSecretProtector(dataProtectionProvider));
            var authService = new MemberAuthService(
                authFactory,
                passwordHasher,
                httpContextAccessor,
                authConfiguration,
                emailSettings);

            var accountRecoveryService = new MemberAccountRecoveryService(
                authFactory,
                passwordHasher,
                httpContextAccessor,
                authAudit,
                new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider()));
            async Task<bool> TryResetPasswordAsync(string password)
            {
                try
                {
                    await accountRecoveryService.ResetPasswordWithTokenAsync("concurrent-reset-token", password);
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }
            var concurrentResetResults = await Task.WhenAll(
                TryResetPasswordAsync("Concurrent!Password123"),
                TryResetPasswordAsync("Concurrent!Password456"));
            Assert.Single(concurrentResetResults, success => success);
            Assert.False(await validator.IsValidAsync(resetSessionToken, resetMemberId));

            var aggregateDate = new DateOnly(2026, 12, 10);
            int aggregatesSaved;
            await using (var db = await factory.CreateDbContextAsync())
            {
                aggregatesSaved = await LogIpDailyStatsPersistenceService.AddAggregatesAsync(
                    db,
                    "batch-integration-host",
                    Enumerable.Range(0, 501).Select(index => new LogIpAggregate
                    {
                        LogDate = aggregateDate,
                        Ip = $"10.{index / 65536}.{index / 256 % 256}.{index % 256}",
                        RequestCount = 1
                    }),
                    DateTime.UtcNow);
            }
            Assert.Equal(501, aggregatesSaved);
            await using (var db = await factory.CreateDbContextAsync())
            {
                Assert.Equal(501, await db.LogIpDailyStats.CountAsync(row => row.ServerName == "batch-integration-host"));
            }

            var totpAudit = new AuditLogService(factory, httpContextAccessor, NullLogger<AuditLogService>.Instance);
            var totpService = new MemberTwoFactorService(factory, dataProtectionProvider, totpAudit);
            var totpSecret = await totpService.BeginSetupAsync(1);
            var totpTimeStep = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / TimeBasedOtp.PeriodSeconds;
            var totpCode = TimeBasedOtp.GenerateCode(TimeBasedOtp.DecodeBase32(totpSecret), totpTimeStep);
            await totpService.EnableAsync(1, totpCode);
            Assert.False(await totpService.VerifyCodeAsync(1, totpCode));
            var nextTotpCode = TimeBasedOtp.GenerateCode(TimeBasedOtp.DecodeBase32(totpSecret), totpTimeStep + 1);
            var totpReplayResults = await Task.WhenAll(
                totpService.VerifyCodeAsync(1, nextTotpCode),
                totpService.VerifyCodeAsync(1, nextTotpCode));
            Assert.Single(totpReplayResults, success => success);

            var concurrentLoginResults = await Task.WhenAll(
                authService.AuthenticateAsync(concurrentLoginUserName, "Wrong!Password123"),
                authService.AuthenticateAsync(concurrentLoginUserName, "Wrong!Password123"));
            Assert.All(concurrentLoginResults, result => Assert.False(result.Succeeded));
            await using (var db = await factory.CreateDbContextAsync())
            {
                var concurrentLoginMember = await db.Members.SingleAsync(member => member.UserName == concurrentLoginUserName);
                Assert.Equal(2, concurrentLoginMember.FailedLoginCount);
                Assert.Equal(2, await db.MemberLoginAttempts.CountAsync(attempt => attempt.UserName == concurrentLoginUserName && !attempt.Success));
            }

            var recoveryService = new MemberTwoFactorService(authFactory, dataProtectionProvider, authAudit);
            var recoveryResults = await Task.WhenAll(
                recoveryService.VerifyRecoveryCodeAsync(1, recoveryCode),
                recoveryService.VerifyRecoveryCodeAsync(1, recoveryCode));
            Assert.Single(recoveryResults, success => success);

            var alertLookupBarrier = new AlertExistenceLookupBarrier();
            var alertOptions = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(alertLookupBarrier)
                .Options;
            var alertFactory = new SqlServerTestDbContextFactory(alertOptions);
            var alertPersistence = new AlertPersistenceService(
                alertFactory,
                NullLogger<AlertPersistenceService>.Instance,
                new MonitoringHealthState());
            var duplicateAlert = CreateAlert();
            var persistenceResults = await Task.WhenAll(
                alertPersistence.PersistAsync(duplicateAlert, CancellationToken.None),
                alertPersistence.PersistAsync(duplicateAlert, CancellationToken.None));
            Assert.All(persistenceResults, Assert.True);
            await using (var db = await factory.CreateDbContextAsync())
            {
                Assert.Equal(1, await db.AlertEvents.CountAsync(alert => alert.AlertId == duplicateAlert.PersistenceId));
            }

            await using (var db = await factory.CreateDbContextAsync())
            {
                var nowUtc = DateTime.UtcNow.AddSeconds(-1);
                for (var index = 0; index < 5; index++)
                {
                    var alert = CreateAlert();
                    db.AlertNotificationOutbox.Add(new AlertNotificationOutboxEntity
                    {
                        AlertId = alert.PersistenceId,
                        Channel = "Slack",
                        PayloadJson = JsonSerializer.Serialize(alert),
                        AttemptCount = 0,
                        NextAttemptUtc = nowUtc,
                        CreatedUtc = nowUtc
                    });
                }
                await db.SaveChangesAsync();
            }

            var parallelSender = new CountingAlertSender();
            var firstProcessor = CreateOutboxProcessor(factory, parallelSender);
            var secondProcessor = CreateOutboxProcessor(factory, parallelSender);
            var processedCounts = await Task.WhenAll(
                firstProcessor.ProcessDueAsync(CancellationToken.None),
                secondProcessor.ProcessDueAsync(CancellationToken.None));
            Assert.Equal(5, processedCounts.Sum());
            Assert.Equal(5, parallelSender.SendCount);

            var retryAlert = CreateAlert();
            await using (var db = await factory.CreateDbContextAsync())
            {
                var nowUtc = DateTime.UtcNow.AddSeconds(-1);
                db.AlertNotificationOutbox.Add(new AlertNotificationOutboxEntity
                {
                    AlertId = retryAlert.PersistenceId,
                    Channel = "Slack",
                    PayloadJson = JsonSerializer.Serialize(retryAlert),
                    AttemptCount = 0,
                    NextAttemptUtc = nowUtc,
                    CreatedUtc = nowUtc
                });
                await db.SaveChangesAsync();
            }

            var retryProcessor = CreateOutboxProcessor(factory, new CountingAlertSender(new HttpRequestException("offline")));
            Assert.Equal(1, await retryProcessor.ProcessDueAsync(CancellationToken.None));
            await using (var db = await factory.CreateDbContextAsync())
            {
                var failedDelivery = await db.AlertNotificationOutbox.SingleAsync(item => item.AlertId == retryAlert.PersistenceId);
                Assert.Equal(1, failedDelivery.AttemptCount);
                Assert.True(failedDelivery.NextAttemptUtc > DateTime.UtcNow);
                Assert.NotNull(failedDelivery.LastError);
                Assert.Null(failedDelivery.LeaseId);
                Assert.Null(failedDelivery.LockedUntilUtc);
                failedDelivery.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
                await db.SaveChangesAsync();
            }

            var successAfterRetrySender = new CountingAlertSender();
            var successAfterRetryProcessor = CreateOutboxProcessor(factory, successAfterRetrySender);
            Assert.Equal(1, await successAfterRetryProcessor.ProcessDueAsync(CancellationToken.None));
            Assert.Equal(1, successAfterRetrySender.SendCount);

            await using var verificationConnection = new SqlConnection(databaseConnectionString);
            await verificationConnection.OpenAsync();
            await using var verificationCommand = verificationConnection.CreateCommand();
            verificationCommand.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] IN (1, 2, 3, 4, 5, 6, 7)),
                    (SELECT COUNT(*) FROM [dbo].[MemberSessions] WHERE [SessionId] = @sessionHash),
                    (SELECT COUNT(*) FROM [sys].[indexes] WHERE [name] = N'IX_MemberSessions_SessionId' AND [is_unique] = 1),
                    (SELECT COUNT(*) FROM [dbo].[AlertNotificationOutbox] WHERE [CompletedUtc] IS NOT NULL),
                    (SELECT COUNT(*) FROM [dbo].[AlertNotificationOutbox] WHERE [LeaseId] IS NOT NULL OR [LockedUntilUtc] IS NOT NULL);
                """;
            verificationCommand.Parameters.AddWithValue("@sessionHash", SessionTokenHash.Hash(token));
            await using var reader = await verificationCommand.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(7, reader.GetInt32(0));
            Assert.Equal(1, reader.GetInt32(1));
            Assert.Equal(1, reader.GetInt32(2));
            Assert.Equal(6, reader.GetInt32(3));
            Assert.Equal(0, reader.GetInt32(4));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task SchemaMigrationRepairsMissingTotpReplayColumnWhenHistoryIsAtVersionThree()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeSchemaRepair_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            await PrepareDatabaseAtMigrationVersionAsync(databaseConnectionString, 3);
            await ExecuteDatabaseCommandAsync(databaseConnectionString, """
                DECLARE @constraintName sysname;
                SELECT @constraintName = [name]
                FROM sys.default_constraints
                WHERE parent_object_id = OBJECT_ID(N'[dbo].[Members]')
                  AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'[dbo].[Members]'), N'LastTwoFactorTimeStep', 'ColumnId');
                IF @constraintName IS NOT NULL
                BEGIN
                    DECLARE @dropConstraintSql nvarchar(max) = N'ALTER TABLE [dbo].[Members] DROP CONSTRAINT ' + QUOTENAME(@constraintName);
                    EXEC(@dropConstraintSql);
                END;
                ALTER TABLE [dbo].[Members] DROP COLUMN [LastTwoFactorTimeStep];
                """);

            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
            }

            await using var verificationConnection = new SqlConnection(databaseConnectionString);
            await verificationConnection.OpenAsync();
            await using var verificationCommand = verificationConnection.CreateCommand();
            verificationCommand.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM [sys].[columns]
                     WHERE [object_id] = OBJECT_ID(N'[dbo].[Members]') AND [name] = N'LastTwoFactorTimeStep'),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 4),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 5),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 6),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 7),
                    (SELECT COUNT(*) FROM [sys].[tables] WHERE [object_id] = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]'));
                """;
            await using var reader = await verificationCommand.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, reader.GetInt32(0));
            Assert.Equal(1, reader.GetInt32(1));
            Assert.Equal(1, reader.GetInt32(2));
            Assert.Equal(1, reader.GetInt32(3));
            Assert.Equal(1, reader.GetInt32(4));
            Assert.Equal(1, reader.GetInt32(5));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task SchemaMigrationRepairsMissingPasswordResetOutboxWhenHistoryIsAtVersionFive()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeOutboxRepair_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            await PrepareDatabaseAtMigrationVersionAsync(databaseConnectionString, 5);
            await ExecuteDatabaseCommandAsync(databaseConnectionString,
                "DROP TABLE [dbo].[PasswordResetEmailOutbox];");

            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
            }

            await using var verificationConnection = new SqlConnection(databaseConnectionString);
            await verificationConnection.OpenAsync();
            await using var verificationCommand = verificationConnection.CreateCommand();
            verificationCommand.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM [sys].[tables] WHERE [object_id] = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]')),
                    (SELECT COUNT(*) FROM [sys].[indexes] WHERE [object_id] = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]')),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 6),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 7);
                """;
            await using var reader = await verificationCommand.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, reader.GetInt32(0));
            Assert.Equal(3, reader.GetInt32(1));
            Assert.Equal(1, reader.GetInt32(2));
            Assert.Equal(1, reader.GetInt32(3));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task SchemaMigrationRepairsMissingOutboxesWhenHistoryIsAlreadyCurrent()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeOutboxDriftCurrent_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            await PrepareDatabaseAtMigrationVersionAsync(databaseConnectionString, 11);
            await ExecuteDatabaseCommandAsync(databaseConnectionString, """
                DROP TABLE [dbo].[AlertNotificationOutbox];
                DROP TABLE [dbo].[PasswordResetEmailOutbox];
                """);

            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
            }

            await using var verificationConnection = new SqlConnection(databaseConnectionString);
            await verificationConnection.OpenAsync();
            await using var verificationCommand = verificationConnection.CreateCommand();
            verificationCommand.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM [sys].[tables] WHERE [object_id] = OBJECT_ID(N'[dbo].[AlertNotificationOutbox]')),
                    (SELECT COUNT(*) FROM [sys].[tables] WHERE [object_id] = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]')),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations]);
                """;
            await using var reader = await verificationCommand.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, reader.GetInt32(0));
            Assert.Equal(1, reader.GetInt32(1));
            Assert.Equal(11, reader.GetInt32(2));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task SchemaMigrationRepairsKnownDriftWhenHistoryIsAtVersionSixAndPreservesData()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeSchemaRepairV6_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            await PrepareDatabaseAtMigrationVersionAsync(databaseConnectionString, 6);
            await ExecuteDatabaseCommandAsync(databaseConnectionString, """
                INSERT INTO [dbo].[Members] ([UserName], [DisplayName], [Role], [PasswordHash], [IsActive], [CreatedUtc], [FailedLoginCount], [MustChangePassword], [TwoFactorEnabled], [LastTwoFactorTimeStep])
                VALUES (N'preserved-user', N'Preserved User', N'Admin', N'hash', 1, SYSUTCDATETIME(), 0, 0, 0, -1);
                INSERT INTO [dbo].[AlertEvents] ([Hostname], [Ip], [Os], [Metric], [Value], [Threshold], [Message], [Type], [TimestampUtc])
                VALUES (N'preserved-host', N'127.0.0.1', N'test', N'cpu', 1, 2, N'preserved alert', 0, SYSUTCDATETIME());

                DROP TABLE [dbo].[PasswordResetEmailOutbox];
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_AlertEvents_AlertId' AND [object_id] = OBJECT_ID(N'[dbo].[AlertEvents]'))
                    DROP INDEX [IX_AlertEvents_AlertId] ON [dbo].[AlertEvents];
                ALTER TABLE [dbo].[AlertEvents] DROP COLUMN [AlertId], [AcknowledgedUtc], [AcknowledgedBy];

                DECLARE @constraintName sysname;
                SELECT @constraintName = [name]
                FROM sys.default_constraints
                WHERE parent_object_id = OBJECT_ID(N'[dbo].[Members]')
                  AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'[dbo].[Members]'), N'LastTwoFactorTimeStep', 'ColumnId');
                IF @constraintName IS NOT NULL
                BEGIN
                    DECLARE @dropConstraintSql nvarchar(max) = N'ALTER TABLE [dbo].[Members] DROP CONSTRAINT ' + QUOTENAME(@constraintName);
                    EXEC(@dropConstraintSql);
                END;
                ALTER TABLE [dbo].[Members] DROP COLUMN [LastTwoFactorTimeStep];
                """);

            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
            }

            await using var verificationConnection = new SqlConnection(databaseConnectionString);
            await verificationConnection.OpenAsync();
            await using var verificationCommand = verificationConnection.CreateCommand();
            verificationCommand.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 7),
                    (SELECT COUNT(*) FROM [sys].[columns] WHERE [object_id] = OBJECT_ID(N'[dbo].[Members]') AND [name] = N'LastTwoFactorTimeStep'),
                    (SELECT COUNT(*) FROM [sys].[tables] WHERE [object_id] = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]')),
                    (SELECT COUNT(*) FROM [sys].[columns] WHERE [object_id] = OBJECT_ID(N'[dbo].[AlertEvents]') AND [name] = N'AlertId'),
                    (SELECT COUNT(*) FROM [sys].[columns] WHERE [object_id] = OBJECT_ID(N'[dbo].[AlertEvents]') AND [name] = N'AcknowledgedUtc'),
                    (SELECT COUNT(*) FROM [dbo].[Members] WHERE [UserName] = N'preserved-user'),
                    (SELECT COUNT(*) FROM [dbo].[AlertEvents] WHERE [Message] = N'preserved alert');
                """;
            await using var reader = await verificationCommand.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            for (var index = 0; index < 7; index++)
            {
                Assert.Equal(1, reader.GetInt32(index));
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    [Fact]
    public async Task SchemaMigrationCompletesForLegacyAlertTableWithoutAlertId()
    {
        var masterConnectionString = GetIsolatedMasterConnectionString();
        var databaseName = $"OpsEyeLegacySchema_{Guid.NewGuid():N}";
        var databaseConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        await ExecuteMasterCommandAsync(masterConnectionString, $"CREATE DATABASE [{databaseName}]");
        try
        {
            await PrepareCompleteDatabaseSchemaAsync(databaseConnectionString);
            await ExecuteDatabaseCommandAsync(databaseConnectionString, """
                DROP INDEX [IX_AlertEvents_AlertId] ON [dbo].[AlertEvents];
                ALTER TABLE [dbo].[AlertEvents] DROP COLUMN [AlertId];
                """);

            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;
            await using (var db = new MonitoringDbContext(options))
            {
                await MonitoringSchemaMigrator.MigrateAsync(db);
            }

            await using var verificationConnection = new SqlConnection(databaseConnectionString);
            await verificationConnection.OpenAsync();
            await using var verificationCommand = verificationConnection.CreateCommand();
            verificationCommand.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM [sys].[columns]
                     WHERE [object_id] = OBJECT_ID(N'[dbo].[AlertEvents]') AND [name] = N'AlertId'),
                    (SELECT COUNT(*) FROM [sys].[tables] WHERE [object_id] = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]')),
                    (SELECT COUNT(*) FROM [sys].[columns]
                     WHERE [object_id] = OBJECT_ID(N'[dbo].[Members]') AND [name] = N'LastTwoFactorTimeStep'),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 4),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 5),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 6),
                    (SELECT COUNT(*) FROM [dbo].[OpsEyeSchemaMigrations] WHERE [Version] = 7);
                """;
            await using var reader = await verificationCommand.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, reader.GetInt32(0));
            Assert.Equal(1, reader.GetInt32(1));
            Assert.Equal(1, reader.GetInt32(2));
            Assert.Equal(1, reader.GetInt32(3));
            Assert.Equal(1, reader.GetInt32(4));
            Assert.Equal(1, reader.GetInt32(5));
            Assert.Equal(1, reader.GetInt32(6));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ExecuteMasterCommandAsync(masterConnectionString,
                $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
        }
    }

    private static async Task PrepareDatabaseAtMigrationVersionAsync(string connectionString, int version)
    {
        await PrepareCompleteDatabaseSchemaAsync(connectionString);
        await ExecuteDatabaseCommandAsync(connectionString, $"""
            CREATE TABLE [dbo].[OpsEyeSchemaMigrations] (
                [Version] int NOT NULL CONSTRAINT [PK_OpsEyeSchemaMigrations] PRIMARY KEY,
                [Name] nvarchar(200) NOT NULL,
                [AppliedUtc] datetime2 NOT NULL
            );
            INSERT INTO [dbo].[OpsEyeSchemaMigrations] ([Version], [Name], [AppliedUtc])
            VALUES {string.Join(", ", Enumerable.Range(1, version).Select(value => $"({value}, N'test-version-{value}', SYSUTCDATETIME())"))};
            """);
    }

    private static async Task PrepareCompleteDatabaseSchemaAsync(string connectionString)
    {
        var options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        await using var db = new MonitoringDbContext(options);
        await db.Database.EnsureCreatedAsync();
    }

    private static async Task ExecuteDatabaseCommandAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static MemberSessionEntity CreateSession(string token, long memberId, DateTime nowUtc) => new()
    {
        SessionId = SessionTokenHash.Hash(token),
        MemberId = memberId,
        CreatedUtc = nowUtc,
        LastSeenUtc = nowUtc,
        ExpiresUtc = nowUtc.AddHours(1)
    };

    private static DatabaseInitializationHealthState ReadyDatabaseInitializationHealthState()
    {
        var state = new DatabaseInitializationHealthState();
        state.MarkSucceeded();
        return state;
    }

    private static string GetIsolatedMasterConnectionString()
    {
        var connectionString = Environment.GetEnvironmentVariable("OPSEYE_TEST_SQLSERVER_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Set OPSEYE_TEST_SQLSERVER_CONNECTION to the isolated SQL Server test container described in README.md.");
        }

        var builder = new SqlConnectionStringBuilder(connectionString);
        var dataSource = builder.DataSource.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)
            ? builder.DataSource[4..]
            : builder.DataSource;
        var endpoint = dataSource.Split(',', 2, StringSplitOptions.TrimEntries);
        if (endpoint.Length != 2 ||
            endpoint[0] is not ("127.0.0.1" or "localhost") ||
            endpoint[1] != "14331" ||
            !string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase) ||
            builder.IntegratedSecurity)
        {
            throw new InvalidOperationException(
                "SQL Server integration tests only accept a SQL login to localhost:14331 with Initial Catalog=master.");
        }

        return builder.ConnectionString;
    }

    private static async Task ExecuteMasterCommandAsync(string masterConnectionString, string sql)
    {
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static AlertMessage CreateAlert() => new(
        "integration-host", "127.0.0.1", "Windows", "CPU", 95, 80,
        "CPU threshold exceeded", AlertType.Threshold, DateTime.UtcNow);

    private static AlertNotificationOutboxProcessor CreateOutboxProcessor(
        IDbContextFactory<MonitoringDbContext> factory,
        IAlertNotificationSender sender) =>
        new(factory, sender, NullLogger<AlertNotificationOutboxProcessor>.Instance, new MonitoringHealthState());

    private sealed class CountingAlertSender(Exception? failure = null) : IAlertNotificationSender
    {
        private int _sendCount;
        public int SendCount => Volatile.Read(ref _sendCount);
        public IReadOnlyList<string> GetConfiguredChannels() => ["Slack"];

        public async Task SendChannelAsync(AlertMessage message, string channel, CancellationToken ct)
        {
            Interlocked.Increment(ref _sendCount);
            await Task.Delay(TimeSpan.FromMilliseconds(25), ct);
            if (failure is not null)
            {
                throw failure;
            }
        }
    }

    private sealed class FailFirstDatabaseInitializationRunner(IDatabaseInitializationRunner inner)
        : IDatabaseInitializationRunner
    {
        private readonly TaskCompletionSource _secondAttemptStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _allowSecondAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        public TaskCompletionSource SecondAttemptStarted => _secondAttemptStarted;

        public void AllowSecondAttemptToRun() => _allowSecondAttempt.TrySetResult();

        public async Task InitializeAsync(CancellationToken cancellationToken)
        {
            var attempt = Interlocked.Increment(ref _attempts);
            if (attempt == 1)
            {
                throw new InvalidOperationException("Simulated transient initialization failure.");
            }

            _secondAttemptStarted.TrySetResult();
            await _allowSecondAttempt.Task.WaitAsync(cancellationToken);
            await inner.InitializeAsync(cancellationToken);
        }
    }

    private sealed class AdminCountRaceBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _secondCountReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _countQueries;

        public int AvailabilityQueryCount => Volatile.Read(ref _countQueries);

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            var whereIndex = command.CommandText.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase);
            var whereClause = whereIndex >= 0 ? command.CommandText[whereIndex..] : string.Empty;
            var isAvailabilityCount = command.CommandText.Contains("COUNT(*)", StringComparison.OrdinalIgnoreCase);
            var isAvailableAdminLookup =
                whereClause.Contains("[IsActive]", StringComparison.OrdinalIgnoreCase) &&
                whereClause.Contains("[Role]", StringComparison.OrdinalIgnoreCase) &&
                (isAvailabilityCount || whereClause.Contains("[LockoutUntilUtc]", StringComparison.OrdinalIgnoreCase));
            var isAdminAvailabilityQuery =
                command.CommandText.Contains("[Members]", StringComparison.OrdinalIgnoreCase) && isAvailableAdminLookup;
            if (isAdminAvailabilityQuery)
            {
                if (Interlocked.Increment(ref _countQueries) == 1)
                {
                    try
                    {
                        await _secondCountReached.Task.WaitAsync(TimeSpan.FromMilliseconds(300), cancellationToken);
                    }
                    catch (TimeoutException)
                    {
                        // A serialized operation can only issue its count after the first commits.
                    }
                }
                else
                {
                    _secondCountReached.TrySetResult();
                }
            }

            return result;
        }
    }

    private sealed class RecoveryCodeLookupBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothQueriesReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("MemberRecoveryCodes", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Increment(ref _arrivals) == 2)
                {
                    _bothQueriesReached.TrySetResult();
                }
                await _bothQueriesReached.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            return result;
        }
    }

    private sealed class PasswordLoginLookupBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothQueriesReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM [Members]", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Increment(ref _arrivals) == 2)
                {
                    _bothQueriesReached.TrySetResult();
                }

                await _bothQueriesReached.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            return result;
        }
    }

    private sealed class PasswordResetLookupBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothQueriesReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("PasswordResetRequests", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Increment(ref _arrivals) == 2)
                {
                    _bothQueriesReached.TrySetResult();
                }

                await _bothQueriesReached.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            return result;
        }
    }

    private sealed class AlertExistenceLookupBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothQueriesReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("AlertEvents", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Increment(ref _arrivals) == 2)
                {
                    _bothQueriesReached.TrySetResult();
                }
                if (_arrivals <= 2)
                {
                    await _bothQueriesReached.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                }
            }

            return result;
        }
    }

    private sealed class SqlServerTestDbContextFactory(DbContextOptions<MonitoringDbContext> options)
        : IDbContextFactory<MonitoringDbContext>
    {
        public MonitoringDbContext CreateDbContext() => new(options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class SelectCommandCounter : DbCommandInterceptor
    {
        private int _selectCount;

        public int SelectCount => Volatile.Read(ref _selectCount);
        public string LastSelectCommand { get; private set; } = string.Empty;

        public void Reset()
        {
            Interlocked.Exchange(ref _selectCount, 0);
            LastSelectCommand = string.Empty;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                LastSelectCommand = command.CommandText;
                Interlocked.Increment(ref _selectCount);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class ApiMetricReadBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothReadsReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;
        private int _enabled = 1;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _enabled) != 0 &&
                command.CommandText.Contains("ApiMetricBuckets", StringComparison.OrdinalIgnoreCase) &&
                command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Increment(ref _arrivals) == 2)
                {
                    _bothReadsReached.TrySetResult();
                }

                if (Volatile.Read(ref _arrivals) <= 2)
                {
                    await _bothReadsReached.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                }
            }

            return result;
        }

        public void AssertBothReadsArrivedIfReadsWereUsed()
        {
            Assert.True(Volatile.Read(ref _arrivals) is 0 or 2);
        }

        public void Disable() => Interlocked.Exchange(ref _enabled, 0);
    }

    private sealed class DeleteCommandCounter : DbCommandInterceptor
    {
        private int _deleteCount;

        public int DeleteCount => Volatile.Read(ref _deleteCount);

        public void Reset() => Interlocked.Exchange(ref _deleteCount, 0);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref _deleteCount);
            }

            return ValueTask.FromResult(result);
        }
    }
}
