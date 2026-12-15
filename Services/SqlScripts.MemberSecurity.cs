namespace Monitoring.Blazor.Services;

internal static partial class SqlScripts
{
    internal const string EnsureMemberRecoveryCodesTable = """
IF OBJECT_ID(N'[dbo].[MemberRecoveryCodes]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MemberRecoveryCodes] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [MemberId] bigint NOT NULL,
        [CodeHash] nvarchar(128) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [UsedUtc] datetime2 NULL,
        CONSTRAINT [PK_MemberRecoveryCodes] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberRecoveryCodes_MemberId_UsedUtc'
      AND object_id = OBJECT_ID(N'[dbo].[MemberRecoveryCodes]')
)
BEGIN
    CREATE INDEX [IX_MemberRecoveryCodes_MemberId_UsedUtc]
        ON [dbo].[MemberRecoveryCodes] ([MemberId], [UsedUtc]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_MemberRecoveryCodes_CodeHash'
      AND object_id = OBJECT_ID(N'[dbo].[MemberRecoveryCodes]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_MemberRecoveryCodes_CodeHash]
        ON [dbo].[MemberRecoveryCodes] ([CodeHash]);
END;
""";

    internal const string EnsureMemberTwoFactorReplayProtection = """
IF OBJECT_ID(N'[dbo].[Members]', N'U') IS NOT NULL
   AND COL_LENGTH(N'[dbo].[Members]', N'LastTwoFactorTimeStep') IS NULL
BEGIN
    ALTER TABLE [dbo].[Members]
        ADD [LastTwoFactorTimeStep] bigint NOT NULL
        CONSTRAINT [DF_Members_LastTwoFactorTimeStep] DEFAULT(-1);
END;
""";

    internal const string EnsureEmailVerificationRequestsTable = """
IF OBJECT_ID(N'[dbo].[EmailVerificationRequests]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[EmailVerificationRequests] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [MemberId] bigint NOT NULL,
        [EmailAddress] nvarchar(320) NOT NULL,
        [TokenHash] nvarchar(128) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [ExpiresUtc] datetime2 NOT NULL,
        [UsedUtc] datetime2 NULL,
        CONSTRAINT [PK_EmailVerificationRequests] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_EmailVerificationRequests_TokenHash'
      AND object_id = OBJECT_ID(N'[dbo].[EmailVerificationRequests]')
)
BEGIN
    CREATE UNIQUE INDEX [IX_EmailVerificationRequests_TokenHash]
        ON [dbo].[EmailVerificationRequests] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_EmailVerificationRequests_MemberId_UsedUtc'
      AND object_id = OBJECT_ID(N'[dbo].[EmailVerificationRequests]')
)
BEGIN
    CREATE INDEX [IX_EmailVerificationRequests_MemberId_UsedUtc]
        ON [dbo].[EmailVerificationRequests] ([MemberId], [UsedUtc]);
END;
""";

    internal const string EnsurePasswordResetEmailOutboxTable = """
IF OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PasswordResetEmailOutbox] (
        [Id] bigint IDENTITY(1,1) NOT NULL,
        [ProtectedPayload] nvarchar(max) NULL,
        [AttemptCount] int NOT NULL,
        [NextAttemptUtc] datetime2 NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [LeaseId] uniqueidentifier NULL,
        [LockedUntilUtc] datetime2 NULL,
        [LastError] nvarchar(100) NULL,
        [CompletedUtc] datetime2 NULL,
        [DeadLetteredUtc] datetime2 NULL,
        CONSTRAINT [PK_PasswordResetEmailOutbox] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_PasswordResetEmailOutbox_CompletedUtc_DeadLetteredUtc_NextAttemptUtc_LockedUntilUtc'
      AND object_id = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]')
)
BEGIN
    CREATE INDEX [IX_PasswordResetEmailOutbox_CompletedUtc_DeadLetteredUtc_NextAttemptUtc_LockedUntilUtc]
        ON [dbo].[PasswordResetEmailOutbox] ([CompletedUtc], [DeadLetteredUtc], [NextAttemptUtc], [LockedUntilUtc]);
END;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_PasswordResetEmailOutbox_CreatedUtc_CompletedUtc_DeadLetteredUtc'
      AND object_id = OBJECT_ID(N'[dbo].[PasswordResetEmailOutbox]')
)
BEGIN
    CREATE INDEX [IX_PasswordResetEmailOutbox_CreatedUtc_CompletedUtc_DeadLetteredUtc]
        ON [dbo].[PasswordResetEmailOutbox] ([CreatedUtc], [CompletedUtc], [DeadLetteredUtc]);
END;
""";
}
