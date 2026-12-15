namespace Monitoring.Blazor.Services;

internal static partial class SqlScripts
{
    internal const string EnsureAlertAcknowledgementColumns = """
IF OBJECT_ID(N'[dbo].[AlertEvents]', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'[dbo].[AlertEvents]', N'AcknowledgedUtc') IS NULL
    BEGIN
        ALTER TABLE [dbo].[AlertEvents] ADD [AcknowledgedUtc] datetime2 NULL;
    END;
    IF COL_LENGTH(N'[dbo].[AlertEvents]', N'AcknowledgedBy') IS NULL
    BEGIN
        ALTER TABLE [dbo].[AlertEvents] ADD [AcknowledgedBy] nvarchar(100) NULL;
    END;
END;
""";

    internal const string EnsureAlertIdempotency = """
IF OBJECT_ID(N'[dbo].[AlertEvents]', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'[dbo].[AlertEvents]', N'AlertId') IS NULL
    BEGIN
        ALTER TABLE [dbo].[AlertEvents] ADD [AlertId] uniqueidentifier NULL;
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'IX_AlertEvents_AlertId'
          AND object_id = OBJECT_ID(N'[dbo].[AlertEvents]')
    )
    BEGIN
        EXEC(N'CREATE UNIQUE INDEX [IX_AlertEvents_AlertId]
            ON [dbo].[AlertEvents] ([AlertId])
            WHERE [AlertId] IS NOT NULL;');
    END;
END;
""";

    internal const string EnsureAlertNotificationOutbox = """
IF OBJECT_ID(N'[dbo].[AlertNotificationOutbox]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AlertNotificationOutbox] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [AlertId] uniqueidentifier NOT NULL,
        [Channel] nvarchar(32) NOT NULL,
        [PayloadJson] nvarchar(max) NOT NULL,
        [AttemptCount] int NOT NULL,
        [NextAttemptUtc] datetime2 NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
          [LeaseId] uniqueidentifier NULL,
          [LockedUntilUtc] datetime2 NULL,
        [LastError] nvarchar(100) NULL,
        [CompletedUtc] datetime2 NULL,
        [DeadLetteredUtc] datetime2 NULL,
        CONSTRAINT [PK_AlertNotificationOutbox] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

  IF COL_LENGTH(N'dbo.AlertNotificationOutbox', N'LeaseId') IS NULL
      ALTER TABLE [dbo].[AlertNotificationOutbox] ADD [LeaseId] uniqueidentifier NULL;

  IF COL_LENGTH(N'dbo.AlertNotificationOutbox', N'LockedUntilUtc') IS NULL
      ALTER TABLE [dbo].[AlertNotificationOutbox] ADD [LockedUntilUtc] datetime2 NULL;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_AlertNotificationOutbox_AlertId_Channel'
      AND object_id = OBJECT_ID(N'[dbo].[AlertNotificationOutbox]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_AlertNotificationOutbox_AlertId_Channel]
        ON [dbo].[AlertNotificationOutbox] ([AlertId], [Channel]);
END;

  IF NOT EXISTS (
      SELECT 1
      FROM sys.indexes
      WHERE name = N'IX_AlertNotificationOutbox_Lease'
        AND object_id = OBJECT_ID(N'[dbo].[AlertNotificationOutbox]')
  )
  BEGIN
      CREATE INDEX [IX_AlertNotificationOutbox_Lease]
          ON [dbo].[AlertNotificationOutbox] ([NextAttemptUtc], [LockedUntilUtc])
          WHERE [CompletedUtc] IS NULL AND [DeadLetteredUtc] IS NULL;
  END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_AlertNotificationOutbox_DeliveryDue'
      AND object_id = OBJECT_ID(N'[dbo].[AlertNotificationOutbox]')
)
BEGIN
    CREATE INDEX [IX_AlertNotificationOutbox_DeliveryDue]
        ON [dbo].[AlertNotificationOutbox] ([NextAttemptUtc])
        WHERE [CompletedUtc] IS NULL AND [DeadLetteredUtc] IS NULL;
END;
""";

    internal const string EnsureAlertSuppressionsTable = """
IF OBJECT_ID(N'[dbo].[AlertSuppressions]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AlertSuppressions] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [Hostname] nvarchar(200) NOT NULL,
        [Metric] nvarchar(200) NOT NULL,
        [UntilUtc] datetime2 NOT NULL,
        [Reason] nvarchar(500) NOT NULL,
        [Kind] nvarchar(50) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_AlertSuppressions] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AlertSuppressions_Hostname_Metric' AND object_id = OBJECT_ID(N'[dbo].[AlertSuppressions]'))
BEGIN
    CREATE UNIQUE INDEX [IX_AlertSuppressions_Hostname_Metric] ON [dbo].[AlertSuppressions] ([Hostname], [Metric]);
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AlertSuppressions_UntilUtc' AND object_id = OBJECT_ID(N'[dbo].[AlertSuppressions]'))
BEGIN
    CREATE INDEX [IX_AlertSuppressions_UntilUtc] ON [dbo].[AlertSuppressions] ([UntilUtc]);
END;
""";
}
