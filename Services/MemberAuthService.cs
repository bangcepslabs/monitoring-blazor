using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using System.Globalization;

namespace Monitoring.Blazor.Services;

public sealed record LoginResult(
    bool Succeeded,
    MemberSignInIdentity? Member,
    string? ErrorCode,
    string? ErrorMessage,
    bool IsLocked);

public sealed record MemberAccountSummary(
    long Id,
    string UserName,
    string DisplayName,
    string Role,
    DateTime CreatedUtc,
    DateTime? LastLoginUtc,
    bool TwoFactorEnabled,
    DateTime? TwoFactorEnabledUtc);

public sealed record MemberSignInIdentity(long Id, string UserName, string DisplayName, string Role, bool TwoFactorEnabled);

public sealed class MemberAuthService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IPasswordHasher<MemberEntity> passwordHasher,
    IHttpContextAccessor httpContextAccessor,
    IConfiguration configuration,
    EmailSettingsRepository emailSettingsRepository)
{
    private const int MaxFailedLoginAttempts = 5;
    private static readonly TimeSpan DefaultLockoutDuration = TimeSpan.FromMinutes(15);
    public async Task<bool> HasMembersAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members.AnyAsync(ct);
    }

    public async Task<MemberEntity?> FindActiveMemberAsync(string userName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return null;
        }

        var normalized = NormalizeUserName(userName);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members.FirstOrDefaultAsync(x => x.IsActive && x.UserName == normalized, ct);
    }

    public async Task<MemberEntity?> ValidatePasswordAsync(string userName, string password, CancellationToken ct = default)
    {
        var member = await FindActiveMemberAsync(userName, ct);
        if (member is null)
        {
            return null;
        }

        var result = passwordHasher.VerifyHashedPassword(member, member.PasswordHash, password);
        return result == PasswordVerificationResult.Failed ? null : member;
    }

    public async Task<LoginResult> AuthenticateAsync(string userName, string password, CancellationToken ct = default)
    {
        var normalizedUserName = NormalizeUserName(userName);
        var nowUtc = DateTime.UtcNow;
        var requestIp = ResolveRequestIpAddress();
        var requestUserAgent = ResolveRequestUserAgent();

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.UserName == normalizedUserName, ct);
        if (member is null)
        {
            await WriteLoginAttemptAsync(db, normalizedUserName, null, false, "user_not_found", requestIp, requestUserAgent, ct);
            return new LoginResult(false, null, "invalid", "Invalid username or password.", false);
        }

        if (!member.IsActive)
        {
            await WriteLoginAttemptAsync(db, member.UserName, member.Id, false, "inactive", requestIp, requestUserAgent, ct);
            return new LoginResult(false, null, "inactive", "This account is inactive.", false);
        }

        if (member.LockoutUntilUtc is not null && member.LockoutUntilUtc > nowUtc)
        {
            await WriteLoginAttemptAsync(db, member.UserName, member.Id, false, "locked", requestIp, requestUserAgent, ct);
            return new LoginResult(false, null, "locked", $"This account is locked until {member.LockoutUntilUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}.", true);
        }

        var verificationResult = passwordHasher.VerifyHashedPassword(member, member.PasswordHash, password);
        if (verificationResult == PasswordVerificationResult.Failed)
        {
            await db.Members
                .Where(x => x.Id == member.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.FailedLoginCount, x => x.FailedLoginCount < int.MaxValue ? x.FailedLoginCount + 1 : int.MaxValue)
                    .SetProperty(x => x.LastFailedLoginUtc, nowUtc)
                    .SetProperty(x => x.LastFailedLoginReason, x => x.FailedLoginCount >= MaxFailedLoginAttempts - 1 ? "lockout_threshold_reached" : "invalid_password")
                    .SetProperty(x => x.LastFailedLoginIp, requestIp)
                    .SetProperty(x => x.LockoutUntilUtc, x => x.FailedLoginCount >= MaxFailedLoginAttempts - 1 ? nowUtc.Add(DefaultLockoutDuration) : x.LockoutUntilUtc), ct);

            var failureState = await db.Members
                .AsNoTracking()
                .Where(x => x.Id == member.Id)
                .Select(x => new { x.FailedLoginCount, x.LockoutUntilUtc })
                .SingleAsync(ct);
            var isLocked = failureState.LockoutUntilUtc is not null && failureState.LockoutUntilUtc > nowUtc;
            await WriteLoginAttemptAsync(db, member.UserName, member.Id, false, isLocked ? "locked" : "invalid_password", requestIp, requestUserAgent, ct);

            if (isLocked)
            {
                return new LoginResult(false, null, "locked", $"This account is locked until {failureState.LockoutUntilUtc!.Value.ToLocalTime():yyyy-MM-dd HH:mm}.", true);
            }

            return new LoginResult(false, null, "invalid", "Invalid username or password.", false);
        }

        member.FailedLoginCount = 0;
        member.LockoutUntilUtc = null;
        member.LastFailedLoginReason = null;
        member.LastFailedLoginIp = null;
        member.LastFailedLoginUtc = null;
        await db.SaveChangesAsync(ct);

        var emailSettings = GetEmailSettings();
        if (emailSettings.Enabled && emailSettings.VerificationEnabled &&
            !string.IsNullOrWhiteSpace(member.EmailAddress) &&
            member.EmailConfirmedUtc is null)
        {
            await WriteLoginAttemptAsync(db, member.UserName, member.Id, false, "email_unverified", requestIp, requestUserAgent, ct);
            return new LoginResult(false, null, "email_unverified", "Please verify your email address before signing in.", false);
        }

        await WriteLoginAttemptAsync(db, member.UserName, member.Id, true, "ok", requestIp, requestUserAgent, ct);
        return new LoginResult(
            true,
            new MemberSignInIdentity(member.Id, member.UserName, member.DisplayName, member.Role, member.TwoFactorEnabled),
            null,
            null,
            false);
    }

    public async Task<bool> RequiresTwoFactorAsync(string userName, CancellationToken ct = default)
    {
        var normalized = NormalizeUserName(userName);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members.AnyAsync(x => x.UserName == normalized && x.IsActive && x.TwoFactorEnabled, ct);
    }

    public async Task<MemberAccountSummary?> GetAccountSummaryAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members
            .AsNoTracking()
            .Where(member => member.Id == memberId)
            .Select(member => new MemberAccountSummary(
                member.Id,
                member.UserName,
                member.DisplayName,
                member.Role,
                member.CreatedUtc,
                member.LastLoginUtc,
                member.TwoFactorEnabled,
                member.TwoFactorEnabledUtc))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<MemberSignInIdentity?> GetSignInIdentityAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members
            .AsNoTracking()
            .Where(member => member.Id == memberId)
            .Select(member => new MemberSignInIdentity(
                member.Id,
                member.UserName,
                member.DisplayName,
                member.Role,
                member.TwoFactorEnabled))
            .FirstOrDefaultAsync(ct);
    }

    public async Task UpdateLastLoginUtcAsync(long memberId, DateTime utcNow, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        member.LastLoginUtc = utcNow;
        member.FailedLoginCount = 0;
        member.LockoutUntilUtc = null;
        member.LastFailedLoginReason = null;
        member.LastFailedLoginUtc = null;
        member.LastFailedLoginIp = null;
        await db.SaveChangesAsync(ct);
    }

    public static string NormalizeUserName(string value) => value.Trim().ToLowerInvariant();

    public static string NormalizeRole(string? value)
    {
        var role = string.IsNullOrWhiteSpace(value) ? "User" : value.Trim();
        return string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "User";
    }

    public static string? ValidatePasswordPolicy(string userName, string password)
        => PasswordPolicy.Validate(userName, password);

    private string? ResolveRequestIpAddress()
    {
        return httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    }

    private string? ResolveRequestUserAgent()
    {
        return httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();
    }

    private static async Task WriteLoginAttemptAsync(
        MonitoringDbContext db,
        string userName,
        long? memberId,
        bool success,
        string reason,
        string? ipAddress,
        string? userAgent,
        CancellationToken ct)
    {
        db.MemberLoginAttempts.Add(new MemberLoginAttemptEntity
        {
            UserName = NormalizeUserName(userName),
            MemberId = memberId,
            Success = success,
            Reason = reason,
            IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress.Trim(),
            UserAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent.Trim(),
            CreatedUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    private EmailSettings GetEmailSettings()
    {
        var baseSettings = configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
        return emailSettingsRepository.Load(baseSettings);
    }

}
