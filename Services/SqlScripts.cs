namespace Monitoring.Blazor.Services;

internal static partial class SqlScripts
{
    internal const string EnsureSchemaMigrationHistory = """
IF OBJECT_ID(N'dbo.OpsEyeSchemaMigrations', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[OpsEyeSchemaMigrations] (
        [Version] int NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [AppliedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_OpsEyeSchemaMigrations] PRIMARY KEY CLUSTERED ([Version] ASC)
    );
END;
""";

    internal const string EnsureMonitoringRetentionIndexes = """
IF OBJECT_ID(N'dbo.HostSnapshots', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.HostSnapshots') AND name = N'IX_HostSnapshots_CreatedUtc')
BEGIN
    CREATE INDEX [IX_HostSnapshots_CreatedUtc] ON [dbo].[HostSnapshots] ([CreatedUtc]);
END;

IF OBJECT_ID(N'dbo.AlertEvents', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.AlertEvents') AND name = N'IX_AlertEvents_TimestampUtc')
BEGIN
    CREATE INDEX [IX_AlertEvents_TimestampUtc] ON [dbo].[AlertEvents] ([TimestampUtc]);
END;
""";

    internal const string EnsureMonitoringHostHistoryIndexes = """
IF OBJECT_ID(N'dbo.HostSnapshots', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.HostSnapshots', N'Hostname') IS NOT NULL
   AND COL_LENGTH(N'dbo.HostSnapshots', N'CreatedUtc') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.indexes
       WHERE object_id = OBJECT_ID(N'dbo.HostSnapshots')
         AND name = N'IX_HostSnapshots_Hostname_CreatedUtc')
BEGIN
    CREATE INDEX [IX_HostSnapshots_Hostname_CreatedUtc]
        ON [dbo].[HostSnapshots] ([Hostname], [CreatedUtc]);
END;

IF OBJECT_ID(N'dbo.AlertEvents', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.AlertEvents', N'Hostname') IS NOT NULL
   AND COL_LENGTH(N'dbo.AlertEvents', N'TimestampUtc') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.indexes
       WHERE object_id = OBJECT_ID(N'dbo.AlertEvents')
         AND name = N'IX_AlertEvents_Hostname_TimestampUtc')
BEGIN
    CREATE INDEX [IX_AlertEvents_Hostname_TimestampUtc]
        ON [dbo].[AlertEvents] ([Hostname], [TimestampUtc]);
END;
""";

    internal const string EnsureHostSnapshotPersistenceId = """
IF OBJECT_ID(N'dbo.HostSnapshots', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.HostSnapshots', N'PersistenceId') IS NULL
BEGIN
    EXEC(N'ALTER TABLE [dbo].[HostSnapshots] ADD [PersistenceId] uniqueidentifier NULL;');
END;

IF OBJECT_ID(N'dbo.HostSnapshots', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.HostSnapshots', N'PersistenceId') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.default_constraints
       WHERE parent_object_id = OBJECT_ID(N'dbo.HostSnapshots')
         AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.HostSnapshots'), N'PersistenceId', 'ColumnId')
   )
BEGIN
    EXEC(N'ALTER TABLE [dbo].[HostSnapshots] ADD CONSTRAINT [DF_HostSnapshots_PersistenceId] DEFAULT (NEWID()) FOR [PersistenceId];');
END;

IF OBJECT_ID(N'dbo.HostSnapshots', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.HostSnapshots', N'PersistenceId') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.indexes
       WHERE object_id = OBJECT_ID(N'dbo.HostSnapshots')
         AND name = N'IX_HostSnapshots_PersistenceId'
   )
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_HostSnapshots_PersistenceId] ON [dbo].[HostSnapshots] ([PersistenceId]) WHERE [PersistenceId] IS NOT NULL;');
END;
""";

    internal const string EnsureApiMetricBucketsTable = """
IF OBJECT_ID(N'[dbo].[ApiMetricBuckets]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ApiMetricBuckets] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [BucketStartUtc] datetime2 NOT NULL,
        [Path] nvarchar(500) NOT NULL,
        [Requests] bigint NOT NULL,
        [Errors] bigint NOT NULL,
        [TotalMs] bigint NOT NULL,
        CONSTRAINT [PK_ApiMetricBuckets] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ApiMetricBuckets_BucketStartUtc_Path' AND object_id = OBJECT_ID(N'[dbo].[ApiMetricBuckets]'))
BEGIN
    CREATE UNIQUE INDEX [IX_ApiMetricBuckets_BucketStartUtc_Path] ON [dbo].[ApiMetricBuckets] ([BucketStartUtc], [Path]);
END;
""";
}
