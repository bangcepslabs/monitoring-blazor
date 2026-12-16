namespace Monitoring.Blazor.Services;

internal sealed record MonitoringSchemaMigration(
    int Version,
    string Name,
    IReadOnlyList<string> Commands);

internal static class MonitoringSchemaMigrationPlan
{
    private static readonly IReadOnlyList<MonitoringSchemaMigration> Migrations =
    [
        new(
            1,
            "legacy-schema-baseline",
            [
                SqlScripts.EnsureMonitoringRetentionIndexes,
                SqlScripts.EnsureApiMetricBucketsTable,
                SqlScripts.EnsureAlertIdempotency,
                SqlScripts.EnsureAlertNotificationOutbox,
                SqlScripts.EnsureAlertAcknowledgementColumns,
                SqlScripts.EnsureAlertSuppressionsTable,
                SqlScripts.EnsureLogIpDailyStatsTable,
                SqlScripts.EnsureMembersTable,
                SqlScripts.EnsureMemberAuditLogsTable,
                SqlScripts.EnsureMemberLoginAttemptsTable,
                SqlScripts.EnsureMemberSessionsTable,
                SqlScripts.EnsurePasswordResetRequestsTable,
                SqlScripts.EnsureMemberRecoveryCodesTable,
                SqlScripts.EnsureEmailVerificationRequestsTable
            ]),
        new(
            2,
            "password-reset-email-outbox",
            [SqlScripts.EnsurePasswordResetEmailOutboxTable]),
        new(
            3,
            "two-factor-totp-replay-protection",
            [SqlScripts.EnsureMemberTwoFactorReplayProtection]),
        new(
            4,
            "two-factor-replay-column-drift-repair",
            [SqlScripts.EnsureMemberTwoFactorReplayProtection]),
        new(
            5,
            "alert-idempotency-column-drift-repair",
            [SqlScripts.EnsureAlertIdempotency]),
        new(
            6,
            "password-reset-email-outbox-drift-repair",
            [SqlScripts.EnsurePasswordResetEmailOutboxTable]),
        new(
            7,
            "known-schema-drift-repair",
            [
                SqlScripts.EnsureAlertAcknowledgementColumns,
                SqlScripts.EnsureAlertIdempotency,
                SqlScripts.EnsurePasswordResetEmailOutboxTable,
                SqlScripts.EnsureMemberTwoFactorReplayProtection
            ]),
        new(
            8,
            "log-ip-daily-stats-retention-index",
            [SqlScripts.EnsureLogIpDailyStatsRetentionIndex]),
        new(
            9,
            "monitoring-host-history-indexes",
            [SqlScripts.EnsureMonitoringHostHistoryIndexes]),
        new(
            10,
            "member-audit-action-index",
            [SqlScripts.EnsureMemberAuditLogActionIndex]),
        new(
            11,
            "host-snapshot-idempotency-key",
            [SqlScripts.EnsureHostSnapshotPersistenceId])
    ];

    public static int GetCurrentVersion(IReadOnlyList<int> appliedVersions)
    {
        for (var index = 0; index < appliedVersions.Count; index++)
        {
            var expectedVersion = index + 1;
            if (appliedVersions[index] != expectedVersion)
            {
                throw new InvalidOperationException(
                    $"The schema migration history is incomplete at version {expectedVersion}.");
            }
        }

        return appliedVersions.Count;
    }

    public static IReadOnlyList<MonitoringSchemaMigration> GetPending(int currentVersion)
    {
        if (currentVersion < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(currentVersion));
        }

        var latestVersion = Migrations.Count == 0 ? 0 : Migrations[^1].Version;
        if (currentVersion > latestVersion)
        {
            throw new InvalidOperationException(
                $"Database schema version {currentVersion} is newer than this application supports ({latestVersion}).");
        }

        return Migrations.Where(migration => migration.Version > currentVersion).ToArray();
    }
}
