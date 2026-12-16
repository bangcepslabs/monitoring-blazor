namespace Monitoring.Blazor.Services;

internal static partial class SqlScripts
{
    internal const string EnsureMembersTable = """
IF OBJECT_ID(N'[dbo].[Members]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Members] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [UserName] nvarchar(100) NOT NULL,
        [DisplayName] nvarchar(200) NOT NULL,
        [EmailAddress] nvarchar(320) NULL,
        [EmailConfirmedUtc] datetime2 NULL,
        [Role] nvarchar(50) NOT NULL,
        [PasswordHash] nvarchar(500) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [LastLoginUtc] datetime2 NULL,
        [FailedLoginCount] int NOT NULL CONSTRAINT [DF_Members_FailedLoginCount] DEFAULT(0),
        [LastFailedLoginUtc] datetime2 NULL,
        [LockoutUntilUtc] datetime2 NULL,
        [LastFailedLoginReason] nvarchar(200) NULL,
        [LastFailedLoginIp] nvarchar(100) NULL,
        [PasswordChangedUtc] datetime2 NULL,
        [MustChangePassword] bit NOT NULL CONSTRAINT [DF_Members_MustChangePassword] DEFAULT(0),
        [TwoFactorEnabled] bit NOT NULL CONSTRAINT [DF_Members_TwoFactorEnabled] DEFAULT(0),
        [TwoFactorSecret] nvarchar(200) NULL,
        [TwoFactorEnabledUtc] datetime2 NULL,
        CONSTRAINT [PK_Members] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_Members_UserName'
      AND object_id = OBJECT_ID(N'[dbo].[Members]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_Members_UserName]
        ON [dbo].[Members] ([UserName]);
END;

IF COL_LENGTH(N'[dbo].[Members]', N'FailedLoginCount') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [FailedLoginCount] int NOT NULL CONSTRAINT [DF_Members_FailedLoginCount] DEFAULT(0);
END;

IF COL_LENGTH(N'[dbo].[Members]', N'LastFailedLoginUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [LastFailedLoginUtc] datetime2 NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'LockoutUntilUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [LockoutUntilUtc] datetime2 NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'LastFailedLoginReason') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [LastFailedLoginReason] nvarchar(200) NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'LastFailedLoginIp') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [LastFailedLoginIp] nvarchar(100) NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'EmailAddress') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [EmailAddress] nvarchar(320) NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'EmailConfirmedUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [EmailConfirmedUtc] datetime2 NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'PasswordChangedUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [PasswordChangedUtc] datetime2 NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'MustChangePassword') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [MustChangePassword] bit NOT NULL CONSTRAINT [DF_Members_MustChangePassword] DEFAULT(0);
END;

IF COL_LENGTH(N'[dbo].[Members]', N'TwoFactorEnabled') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [TwoFactorEnabled] bit NOT NULL CONSTRAINT [DF_Members_TwoFactorEnabled] DEFAULT(0);
END;

IF COL_LENGTH(N'[dbo].[Members]', N'TwoFactorSecret') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [TwoFactorSecret] nvarchar(200) NULL;
END;

IF COL_LENGTH(N'[dbo].[Members]', N'TwoFactorEnabledUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members] ADD [TwoFactorEnabledUtc] datetime2 NULL;
END;
""";

    internal const string EnsureMemberAuditLogsTable = """
IF OBJECT_ID(N'[dbo].[MemberAuditLogs]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MemberAuditLogs] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [ActorUserName] nvarchar(100) NOT NULL,
        [TargetUserName] nvarchar(100) NULL,
        [Action] nvarchar(100) NOT NULL,
        [Details] nvarchar(2000) NULL,
        [Success] bit NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_MemberAuditLogs] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberAuditLogs_CreatedUtc_Action'
      AND object_id = OBJECT_ID(N'[dbo].[MemberAuditLogs]')
)
BEGIN
    CREATE INDEX [IX_MemberAuditLogs_CreatedUtc_Action]
        ON [dbo].[MemberAuditLogs] ([CreatedUtc], [Action]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberAuditLogs_Action_CreatedUtc_Id'
      AND object_id = OBJECT_ID(N'[dbo].[MemberAuditLogs]')
)
BEGIN
    CREATE INDEX [IX_MemberAuditLogs_Action_CreatedUtc_Id]
        ON [dbo].[MemberAuditLogs] ([Action], [CreatedUtc], [Id]);
END;
""";

    internal const string EnsureMemberAuditLogActionIndex = """
IF OBJECT_ID(N'[dbo].[MemberAuditLogs]', N'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.indexes
       WHERE name = N'IX_MemberAuditLogs_Action_CreatedUtc_Id'
         AND object_id = OBJECT_ID(N'[dbo].[MemberAuditLogs]')
   )
BEGIN
    CREATE INDEX [IX_MemberAuditLogs_Action_CreatedUtc_Id]
        ON [dbo].[MemberAuditLogs] ([Action], [CreatedUtc], [Id]);
END;
""";

    internal const string EnsureMemberLoginAttemptsTable = """
IF OBJECT_ID(N'[dbo].[MemberLoginAttempts]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MemberLoginAttempts] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [UserName] nvarchar(100) NOT NULL,
        [MemberId] bigint NULL,
        [Success] bit NOT NULL,
        [Reason] nvarchar(200) NOT NULL,
        [IpAddress] nvarchar(100) NULL,
        [UserAgent] nvarchar(500) NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_MemberLoginAttempts] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberLoginAttempts_CreatedUtc_UserName'
      AND object_id = OBJECT_ID(N'[dbo].[MemberLoginAttempts]')
)
BEGIN
    CREATE INDEX [IX_MemberLoginAttempts_CreatedUtc_UserName]
        ON [dbo].[MemberLoginAttempts] ([CreatedUtc], [UserName]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberLoginAttempts_UserName_CreatedUtc'
      AND object_id = OBJECT_ID(N'[dbo].[MemberLoginAttempts]')
)
BEGIN
    CREATE INDEX [IX_MemberLoginAttempts_UserName_CreatedUtc]
        ON [dbo].[MemberLoginAttempts] ([UserName], [CreatedUtc]);
END;
""";

    internal const string EnsureMemberSessionsTable = """
IF OBJECT_ID(N'[dbo].[MemberSessions]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MemberSessions] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [SessionId] nvarchar(100) NOT NULL,
        [MemberId] bigint NOT NULL,
        [IpAddress] nvarchar(100) NULL,
        [UserAgent] nvarchar(500) NULL,
        [IsPersistent] bit NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [LastSeenUtc] datetime2 NOT NULL,
        [ExpiresUtc] datetime2 NOT NULL,
        [RevokedUtc] datetime2 NULL,
        [RevokeReason] nvarchar(200) NULL,
        CONSTRAINT [PK_MemberSessions] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberSessions_SessionId'
      AND object_id = OBJECT_ID(N'[dbo].[MemberSessions]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_MemberSessions_SessionId]
        ON [dbo].[MemberSessions] ([SessionId]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberSessions_MemberId_ExpiresUtc'
      AND object_id = OBJECT_ID(N'[dbo].[MemberSessions]')
)
BEGIN
    CREATE INDEX [IX_MemberSessions_MemberId_ExpiresUtc]
        ON [dbo].[MemberSessions] ([MemberId], [ExpiresUtc]);
END;
""";

    internal const string EnsurePasswordResetRequestsTable = """
IF OBJECT_ID(N'[dbo].[PasswordResetRequests]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PasswordResetRequests] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [UserName] nvarchar(100) NOT NULL,
        [TokenHash] nvarchar(128) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [ExpiresUtc] datetime2 NOT NULL,
        [UsedUtc] datetime2 NULL,
        [RequestedIp] nvarchar(100) NULL,
        [RequestedUserAgent] nvarchar(500) NULL,
        CONSTRAINT [PK_PasswordResetRequests] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_PasswordResetRequests_TokenHash'
      AND object_id = OBJECT_ID(N'[dbo].[PasswordResetRequests]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_PasswordResetRequests_TokenHash]
        ON [dbo].[PasswordResetRequests] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_PasswordResetRequests_UserName_CreatedUtc'
      AND object_id = OBJECT_ID(N'[dbo].[PasswordResetRequests]')
)
BEGIN
    CREATE INDEX [IX_PasswordResetRequests_UserName_CreatedUtc]
        ON [dbo].[PasswordResetRequests] ([UserName], [CreatedUtc]);
END;
""";
}
