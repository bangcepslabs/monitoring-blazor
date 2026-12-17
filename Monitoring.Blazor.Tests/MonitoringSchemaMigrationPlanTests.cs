using System.Collections;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringSchemaMigrationPlanTests
{
    [Fact]
    public void AppliedSchemaHistoryMustBeContiguousFromVersionOne()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");
        Assert.NotNull(planType);
        var getCurrentVersion = planType!.GetMethod(
            "GetCurrentVersion",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getCurrentVersion);

        Assert.Equal(0, getCurrentVersion!.Invoke(null, [Array.Empty<int>()]));
        Assert.Equal(2, getCurrentVersion.Invoke(null, [new[] { 1, 2 }]));
        Assert.Equal(3, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3 }]));
        Assert.Equal(4, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4 }]));
        Assert.Equal(5, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4, 5 }]));
        Assert.Equal(6, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4, 5, 6 }]));
        Assert.Equal(7, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4, 5, 6, 7 }]));
        Assert.Equal(8, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4, 5, 6, 7, 8 }]));
        Assert.Equal(9, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }]));
        Assert.Equal(10, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }]));
        Assert.Equal(11, getCurrentVersion.Invoke(null, [new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }]));
        var exception = Assert.Throws<TargetInvocationException>(() => getCurrentVersion.Invoke(null, [new[] { 1, 3 }]));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Fact]
    public void MigrationPlanRejectsDatabaseVersionsNewerThanTheApplication()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");
        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var exception = Assert.Throws<TargetInvocationException>(() => getPending!.Invoke(null, [12]));

        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Fact]
    public void UnversionedDatabaseStartsWithLegacySchemaBaseline()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");

        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var pending = Assert.IsAssignableFrom<IEnumerable>(getPending!.Invoke(null, [0]));
        var first = pending.Cast<object>().First();
        Assert.Equal(1, first.GetType().GetProperty("Version")!.GetValue(first));
        Assert.Equal("legacy-schema-baseline", first.GetType().GetProperty("Name")!.GetValue(first));
    }

    [Fact]
    public void VersionOneDatabaseAddsPasswordResetEmailOutboxAsVersionTwo()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");
        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var pending = Assert.IsAssignableFrom<IEnumerable>(getPending!.Invoke(null, [1]));
        var migration = pending.Cast<object>().ElementAt(0);

        Assert.Equal(2, migration.GetType().GetProperty("Version")!.GetValue(migration));
        Assert.Equal("password-reset-email-outbox", migration.GetType().GetProperty("Name")!.GetValue(migration));
        var commands = (IEnumerable<string>)migration.GetType().GetProperty("Commands")!.GetValue(migration)!;
        Assert.Contains(commands, command => command.Contains("PasswordResetEmailOutbox", StringComparison.Ordinal));
        Assert.Contains(commands, command => command.Contains("IX_PasswordResetEmailOutbox_CreatedUtc_CompletedUtc_DeadLetteredUtc", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionTwoDatabaseAddsTotpReplayProtectionAsVersionThree()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");
        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var pending = Assert.IsAssignableFrom<IEnumerable>(getPending!.Invoke(null, [2]));
        var migration = pending.Cast<object>().ElementAt(0);

        Assert.Equal(3, migration.GetType().GetProperty("Version")!.GetValue(migration));
        Assert.Equal("two-factor-totp-replay-protection", migration.GetType().GetProperty("Name")!.GetValue(migration));
        var commands = (IEnumerable<string>)migration.GetType().GetProperty("Commands")!.GetValue(migration)!;
        Assert.Contains(commands, command => command.Contains("LastTwoFactorTimeStep", StringComparison.Ordinal));
        Assert.Contains(commands, command => command.Contains("DEFAULT(-1)", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionThreeDatabaseRepairsMissingTotpReplayColumnAsVersionFour()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");
        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var pending = Assert.IsAssignableFrom<IEnumerable>(getPending!.Invoke(null, [3]));
        var migration = pending.Cast<object>().First();

        Assert.Equal(4, migration.GetType().GetProperty("Version")!.GetValue(migration));
        Assert.Equal("two-factor-replay-column-drift-repair", migration.GetType().GetProperty("Name")!.GetValue(migration));
        var commands = (IEnumerable<string>)migration.GetType().GetProperty("Commands")!.GetValue(migration)!;
        Assert.Contains(commands, command => command.Contains("LastTwoFactorTimeStep", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionFourDatabaseRepairsMissingAlertIdAndOutboxDrift()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");
        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var pending = Assert.IsAssignableFrom<IEnumerable>(getPending!.Invoke(null, [4]));
        var migrations = pending.Cast<object>().ToArray();
        var migration = Assert.Single(migrations, item => (int)item.GetType().GetProperty("Version")!.GetValue(item)! == 5);

        Assert.Equal(5, migration.GetType().GetProperty("Version")!.GetValue(migration));
        Assert.Equal("alert-idempotency-column-drift-repair", migration.GetType().GetProperty("Name")!.GetValue(migration));
        var commands = (IEnumerable<string>)migration.GetType().GetProperty("Commands")!.GetValue(migration)!;
        Assert.Contains(commands, command => command.Contains("IX_AlertEvents_AlertId", StringComparison.Ordinal));

        var outboxRepair = Assert.Single(migrations, item => (int)item.GetType().GetProperty("Version")!.GetValue(item)! == 6);
        Assert.Equal("password-reset-email-outbox-drift-repair", outboxRepair.GetType().GetProperty("Name")!.GetValue(outboxRepair));
        var outboxCommands = (IEnumerable<string>)outboxRepair.GetType().GetProperty("Commands")!.GetValue(outboxRepair)!;
        Assert.Contains(outboxCommands, command => command.Contains("PasswordResetEmailOutbox", StringComparison.Ordinal));

        var driftRepair = Assert.Single(migrations, item => (int)item.GetType().GetProperty("Version")!.GetValue(item)! == 7);
        Assert.Equal("known-schema-drift-repair", driftRepair.GetType().GetProperty("Name")!.GetValue(driftRepair));
        var driftCommands = (IEnumerable<string>)driftRepair.GetType().GetProperty("Commands")!.GetValue(driftRepair)!;
        Assert.Contains(driftCommands, command => command.Contains("LastTwoFactorTimeStep", StringComparison.Ordinal));
        Assert.Contains(driftCommands, command => command.Contains("PasswordResetEmailOutbox", StringComparison.Ordinal));
        Assert.Contains(driftCommands, command => command.Contains("IX_AlertEvents_AlertId", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionSevenDatabaseAddsLogDateRetentionIndexAsVersionEight()
    {
        var planType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationPlan");
        Assert.NotNull(planType);
        var getPending = planType!.GetMethod(
            "GetPending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getPending);

        var pending = Assert.IsAssignableFrom<IEnumerable>(getPending!.Invoke(null, [7]));
        var migrations = pending.Cast<object>().ToArray();
        var migration = Assert.Single(migrations, item => (int)item.GetType().GetProperty("Version")!.GetValue(item)! == 8);

        Assert.Equal(8, migration.GetType().GetProperty("Version")!.GetValue(migration));
        Assert.Equal("log-ip-daily-stats-retention-index", migration.GetType().GetProperty("Name")!.GetValue(migration));
        var commands = (IEnumerable<string>)migration.GetType().GetProperty("Commands")!.GetValue(migration)!;
        Assert.Contains(commands, command =>
            command.Contains("IX_LogIpDailyStats_LogDate", StringComparison.Ordinal) &&
            command.Contains("[LogDate]", StringComparison.Ordinal));

        var hostHistoryMigration = Assert.Single(migrations, item => (int)item.GetType().GetProperty("Version")!.GetValue(item)! == 9);
        Assert.Equal("monitoring-host-history-indexes", hostHistoryMigration.GetType().GetProperty("Name")!.GetValue(hostHistoryMigration));
        var hostHistoryCommands = (IEnumerable<string>)hostHistoryMigration.GetType().GetProperty("Commands")!.GetValue(hostHistoryMigration)!;
        Assert.Contains(hostHistoryCommands, command => command.Contains("IX_HostSnapshots_Hostname_CreatedUtc", StringComparison.Ordinal));
        Assert.Contains(hostHistoryCommands, command => command.Contains("IX_AlertEvents_Hostname_TimestampUtc", StringComparison.Ordinal));

        var memberAuditMigration = Assert.Single(migrations, item => (int)item.GetType().GetProperty("Version")!.GetValue(item)! == 10);
        Assert.Equal("member-audit-action-index", memberAuditMigration.GetType().GetProperty("Name")!.GetValue(memberAuditMigration));
        var memberAuditCommands = (IEnumerable<string>)memberAuditMigration.GetType().GetProperty("Commands")!.GetValue(memberAuditMigration)!;
        Assert.Contains(memberAuditCommands, command => command.Contains("IX_MemberAuditLogs_Action_CreatedUtc_Id", StringComparison.Ordinal));
    }

    [Fact]
    public void NewDatabaseModelIncludesLogDateRetentionIndex()
    {
        var options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        using var db = new MonitoringDbContext(options);
        var entity = db.Model.FindEntityType(typeof(LogIpDailyStatEntity));

        Assert.NotNull(entity);
        Assert.Contains(entity!.GetIndexes(), index =>
            index.Properties.Count == 1 &&
            index.Properties[0].Name == nameof(LogIpDailyStatEntity.LogDate));
    }

    [Fact]
    public async Task CleanupReleasesWithoutCancellationAndClosesAfterReleaseFailure()
    {
        var cleanupType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationCleanup");
        Assert.NotNull(cleanupType);

        var cleanup = cleanupType!.GetMethod(
            "ReleaseLockAndCloseAsync",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(cleanup);

        var releaseTokenWasCancelable = true;
        var connectionWasClosed = false;
        Task Release(CancellationToken token)
        {
            releaseTokenWasCancelable = token.CanBeCanceled;
            return Task.FromException(new InvalidOperationException("Simulated release failure."));
        }
        Task Close()
        {
            connectionWasClosed = true;
            return Task.CompletedTask;
        }

        var cleanupTask = Assert.IsAssignableFrom<Task>(cleanup!.Invoke(null,
            [(Func<CancellationToken, Task>)Release, true, (Func<Task>)Close]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cleanupTask);

        Assert.False(releaseTokenWasCancelable);
        Assert.True(connectionWasClosed);
    }

    [Fact]
    public async Task CleanupFailureIsReportedAlongsideMigrationFailure()
    {
        var cleanupType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.MonitoringSchemaMigrationCleanup");
        Assert.NotNull(cleanupType);

        var runWithCleanup = cleanupType!.GetMethod(
            "RunWithCleanupAsync",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(runWithCleanup);

        var cleanupWasRun = false;
        Task Migrate() => Task.FromException(new InvalidOperationException("Migration failed."));
        Task Cleanup()
        {
            cleanupWasRun = true;
            return Task.FromException(new IOException("Cleanup failed."));
        }

        var task = Assert.IsAssignableFrom<Task>(runWithCleanup!.Invoke(null,
            [(Func<Task>)Migrate, (Func<Task>)Cleanup]));
        var exception = await Assert.ThrowsAsync<AggregateException>(() => task);

        Assert.True(cleanupWasRun);
        Assert.Collection(exception.InnerExceptions,
            migrationFailure => Assert.Equal("Migration failed.", migrationFailure.Message),
            cleanupFailure => Assert.Equal("Cleanup failed.", cleanupFailure.Message));
    }

    [Fact]
    public void AnalysisBuildersKeepRuntimeExclusionsIsolatedPerInstance()
    {
        var builderType = typeof(MonitoringDbContext).Assembly.GetType(
            "Monitoring.Blazor.Services.LogAnalysisPayloadBuilder");
        Assert.NotNull(builderType);

        var constructor = builderType!.GetConstructor(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            [typeof(LogAnalysisRuntimeSettings)],
            modifiers: null);
        Assert.NotNull(constructor);
        var build = builderType.GetMethod("Build", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(build);

        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "198.51.100.21", Uri = "/wp-admin", Status = "404", Referrer = "-", UserAgent = "sqlmap/1.0" },
            new() { Ip = "203.0.113.22", Uri = "/wp-admin", Status = "404", Referrer = "-", UserAgent = "sqlmap/1.0" }
        };
        var firstSettings = new LogAnalysisRuntimeSettings { ExcludedIpPatterns = ["198.51.100.21"] };
        var secondSettings = new LogAnalysisRuntimeSettings { ExcludedIpPatterns = ["203.0.113.22"] };

        object Build(LogAnalysisRuntimeSettings settings)
        {
            var builder = constructor!.Invoke([settings]);
            return build!.Invoke(builder, [rows, CancellationToken.None, null])!;
        }

        var firstPayload = Build(firstSettings);
        var secondPayload = Build(secondSettings);
        Assert.Equal(1, firstPayload.GetType().GetProperty("AnalyzedRequestCount")!.GetValue(firstPayload));
        Assert.Equal(1, secondPayload.GetType().GetProperty("AnalyzedRequestCount")!.GetValue(secondPayload));

        string GetSingleScoredIp(object payload)
        {
            var scoredIps = (IEnumerable)payload.GetType().GetProperty("ScoredIps")!.GetValue(payload)!;
            var scoredIp = scoredIps.Cast<object>().Single();
            return (string)scoredIp.GetType().GetProperty("Ip")!.GetValue(scoredIp)!;
        }

        Assert.Equal("203.0.113.22", GetSingleScoredIp(firstPayload));
        Assert.Equal("198.51.100.21", GetSingleScoredIp(secondPayload));
    }
}
