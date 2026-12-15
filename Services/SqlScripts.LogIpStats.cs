namespace Monitoring.Blazor.Services;

internal static partial class SqlScripts
{
    internal const string EnsureLogIpDailyStatsTable = """
IF OBJECT_ID(N'[dbo].[LogIpDailyStats]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LogIpDailyStats] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [ServerName] nvarchar(200) NOT NULL,
        [LogDate] date NOT NULL,
        [Ip] nvarchar(200) NOT NULL,
        [RequestCount] bigint NOT NULL,
        [Status2xxCount] bigint NOT NULL,
        [Status3xxCount] bigint NOT NULL,
        [Status4xxCount] bigint NOT NULL,
        [Status5xxCount] bigint NOT NULL,
        [FirstSeenUtc] datetime2 NOT NULL,
        [LastSeenUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_LogIpDailyStats] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_LogIpDailyStats_ServerName_LogDate_Ip'
      AND object_id = OBJECT_ID(N'[dbo].[LogIpDailyStats]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_LogIpDailyStats_ServerName_LogDate_Ip]
        ON [dbo].[LogIpDailyStats] ([ServerName], [LogDate], [Ip]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_LogIpDailyStats_ServerName_LogDate_RequestCount'
      AND object_id = OBJECT_ID(N'[dbo].[LogIpDailyStats]')
)
BEGIN
    CREATE INDEX [IX_LogIpDailyStats_ServerName_LogDate_RequestCount]
        ON [dbo].[LogIpDailyStats] ([ServerName], [LogDate], [RequestCount]);
END;
""";

    internal const string EnsureLogIpDailyStatsRetentionIndex = """
IF OBJECT_ID(N'[dbo].[LogIpDailyStats]', N'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.indexes
       WHERE name = N'IX_LogIpDailyStats_LogDate'
         AND object_id = OBJECT_ID(N'[dbo].[LogIpDailyStats]'))
BEGIN
    CREATE INDEX [IX_LogIpDailyStats_LogDate]
        ON [dbo].[LogIpDailyStats] ([LogDate]);
END;
""";
}
