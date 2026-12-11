using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using System.Globalization;
using System.Security.Claims;

namespace Monitoring.Blazor.Services;

public sealed record LoginResult(
    bool Succeeded,
    MemberEntity? Member,
    string? ErrorCode,
    string? ErrorMessage,
    bool IsLocked);

public sealed class MemberAuthService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IPasswordHasher<MemberEntity> passwordHasher,
    IHttpContextAccessor httpContextAccessor,
    IConfiguration configuration,
    EmailSettingsRepository emailSettingsRepository,
    AuditLogService auditLogService)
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

    public async Task<MemberEntity> CreateBootstrapMemberAsync(
        string userName,
        string displayName,
        string password,
        string role = "Admin",
        string? emailAddress = null,
        CancellationToken ct = default)
    {
        var member = await CreateMemberCoreAsync(userName, displayName, password, role, emailAddress, ct);
        await WriteAuditAsync("member_create", member.UserName, true, $"role={member.Role}; bootstrap=true", ct);
        return member;
    }

    public async Task<MemberEntity> RegisterMemberAsync(
        string userName,
        string displayName,
        string password,
        string? emailAddress = null,
        CancellationToken ct = default)
    {
        var member = await CreateMemberCoreAsync(userName, displayName, password, "User", emailAddress, ct);
        await WriteAuditAsync("member_register", member.UserName, true, "role=User", ct);
        return member;
    }

    public async Task<MemberEntity> CreateMemberAsync(
        string userName,
        string displayName,
        string password,
        string role,
        string? emailAddress = null,
        CancellationToken ct = default)
    {
        var member = await CreateMemberCoreAsync(userName, displayName, password, role, emailAddress, ct);
        await WriteAuditAsync("member_create", member.UserName, true, $"role={member.Role}", ct);
        return member;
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
        return new LoginResult(true, member, null, null, false);
    }

    public async Task<bool> RequiresTwoFactorAsync(string userName, CancellationToken ct = default)
    {
        var normalized = NormalizeUserName(userName);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members.AnyAsync(x => x.UserName == normalized && x.IsActive && x.TwoFactorEnabled, ct);
    }

    public async Task<List<MemberEntity>> GetMembersAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members
            .OrderBy(x => x.UserName)
            .ToListAsync(ct);
    }

    public async Task<MemberEntity?> GetMemberByIdAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
    }

    public async Task SetMemberActiveAsync(long memberId, bool isActive, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        if (!isActive && string.Equals(member.Role, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            var activeAdmins = await db.Members.CountAsync(x => x.IsActive && x.Role == "Admin", ct);
            if (activeAdmins <= 1)
            {
                throw new InvalidOperationException("At least one active admin must remain.");
            }
        }

        var before = member.IsActive;
        member.IsActive = isActive;
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteChangeAsync(
            "member_active",
            member.UserName,
            [new AuditChange("IsActive", before.ToString(), isActive.ToString())],
            true,
            "Member active status updated",
            ct);
    }

    public async Task LockMemberAsync(long memberId, string? reason = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        var beforeLockout = member.LockoutUntilUtc;
        var beforeCount = member.FailedLoginCount;
        member.LockoutUntilUtc = DateTime.UtcNow.AddYears(10);
        member.FailedLoginCount = MaxFailedLoginAttempts;
        member.LastFailedLoginReason = string.IsNullOrWhiteSpace(reason) ? "manual_lock" : reason.Trim();
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteChangeAsync(
            "member_lock",
            member.UserName,
            [
                new AuditChange("LockoutUntilUtc", beforeLockout?.ToString("o"), member.LockoutUntilUtc?.ToString("o")),
                new AuditChange("FailedLoginCount", beforeCount.ToString(CultureInfo.InvariantCulture), member.FailedLoginCount.ToString(CultureInfo.InvariantCulture))
            ],
            true,
            reason ?? "manual lock",
            ct);
    }

    public async Task UnlockMemberAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        var beforeLockout = member.LockoutUntilUtc;
        var beforeCount = member.FailedLoginCount;
        member.LockoutUntilUtc = null;
        member.FailedLoginCount = 0;
        member.LastFailedLoginUtc = null;
        member.LastFailedLoginReason = null;
        member.LastFailedLoginIp = null;
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteChangeAsync(
            "member_unlock",
            member.UserName,
            [
                new AuditChange("LockoutUntilUtc", beforeLockout?.ToString("o"), null),
                new AuditChange("FailedLoginCount", beforeCount.ToString(CultureInfo.InvariantCulture), "0")
            ],
            true,
            "manual unlock",
            ct);
    }

    public async Task ChangePasswordAsync(long memberId, string newPassword, CancellationToken ct = default)
    {
        await ChangePasswordAsyncInternal(memberId, newPassword, true, ct);
    }

    public async Task ChangeOwnPasswordAsync(string userName, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var member = await ValidatePasswordAsync(userName, currentPassword, ct);
        if (member is null)
        {
            await WriteAuditAsync("password_change_self", NormalizeUserName(userName), false, "current password invalid", ct);
            throw new InvalidOperationException("Current password is invalid.");
        }

        await ChangePasswordAsyncInternal(member.Id, newPassword, false, ct);
        await WriteAuditAsync("password_change_self", member.UserName, true, "self service password change", ct);
    }

    public async Task UpdateDisplayNameAsync(long memberId, string displayName, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        var before = member.DisplayName;
        member.DisplayName = string.IsNullOrWhiteSpace(displayName) ? member.DisplayName : displayName.Trim();
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteChangeAsync(
            "member_display_name",
            member.UserName,
            [new AuditChange("DisplayName", before, member.DisplayName)],
            true,
            "Member display name updated",
            ct);
    }

    public async Task UpdateRoleAsync(long memberId, string role, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        var normalizedRole = NormalizeRole(role);
        if (string.Equals(member.Role, "Admin", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(normalizedRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            var activeAdmins = await db.Members.CountAsync(x => x.IsActive && x.Role == "Admin", ct);
            if (activeAdmins <= 1)
            {
                throw new InvalidOperationException("At least one active admin must remain.");
            }
        }

        var before = member.Role;
        member.Role = normalizedRole;
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteChangeAsync(
            "member_role",
            member.UserName,
            [new AuditChange("Role", before, member.Role)],
            true,
            "Member role updated",
            ct);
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

    public async Task<List<MemberLoginAttemptEntity>> GetRecentLoginAttemptsAsync(string? userName = null, int take = 20, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.MemberLoginAttempts.AsQueryable();

        if (!string.IsNullOrWhiteSpace(userName))
        {
            var normalized = NormalizeUserName(userName);
            query = query.Where(x => x.UserName == normalized);
        }

        var limit = take <= 0 ? 20 : Math.Min(take, 100);
        return await query
            .OrderByDescending(x => x.CreatedUtc)
            .Take(limit)
            .ToListAsync(ct);
    }

    public static string NormalizeUserName(string value) => value.Trim().ToLowerInvariant();

    public static string NormalizeRole(string? value)
    {
        var role = string.IsNullOrWhiteSpace(value) ? "User" : value.Trim();
        return string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "User";
    }

    public static string? ValidatePasswordPolicy(string userName, string password)
        => PasswordPolicy.Validate(userName, password);

    private async Task<MemberEntity> CreateMemberCoreAsync(
        string userName,
        string displayName,
        string password,
        string role,
        string? emailAddress,
        CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var normalizedUserName = NormalizeUserName(userName);
        var exists = await db.Members.AnyAsync(x => x.UserName == normalizedUserName, ct);
        if (exists)
        {
            throw new InvalidOperationException("User name already exists.");
        }

        var passwordError = ValidatePasswordPolicy(normalizedUserName, password);
        if (passwordError is not null)
        {
            throw new InvalidOperationException(passwordError);
        }

        var normalizedEmail = NormalizeEmailAddress(emailAddress);

        var member = new MemberEntity
        {
            UserName = normalizedUserName,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? normalizedUserName : displayName.Trim(),
            EmailAddress = normalizedEmail,
            EmailConfirmedUtc = null,
            Role = NormalizeRole(role),
            CreatedUtc = DateTime.UtcNow,
            IsActive = true,
            PasswordChangedUtc = DateTime.UtcNow
        };
        member.PasswordHash = passwordHasher.HashPassword(member, password);

        db.Members.Add(member);
        await db.SaveChangesAsync(ct);
        return member;
    }

    private async Task ChangePasswordAsyncInternal(long memberId, string newPassword, bool writeAudit, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            throw new InvalidOperationException("Member not found.");
        }

        var passwordError = ValidatePasswordPolicy(member.UserName, newPassword);
        if (passwordError is not null)
        {
            throw new InvalidOperationException(passwordError);
        }

        var before = member.PasswordChangedUtc;
        member.PasswordHash = passwordHasher.HashPassword(member, newPassword);
        member.PasswordChangedUtc = DateTime.UtcNow;
        member.MustChangePassword = false;
        await db.SaveChangesAsync(ct);

        if (writeAudit)
        {
            await auditLogService.WriteChangeAsync(
                "password_change",
                member.UserName,
                [new AuditChange("PasswordChangedUtc", before?.ToString("o"), member.PasswordChangedUtc?.ToString("o"))],
                true,
                "Password updated",
                ct);
        }
    }

    private async Task WriteAuditAsync(string action, string? targetUserName, bool success, string? details, CancellationToken ct)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.MemberAuditLogs.Add(new MemberAuditLogEntity
            {
                ActorUserName = ResolveActorUserName(),
                TargetUserName = string.IsNullOrWhiteSpace(targetUserName) ? null : targetUserName.Trim(),
                Action = action,
                Details = details,
                Success = success,
                CreatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Audit logs should never block the core operation.
        }
    }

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

    private string ResolveActorUserName()
    {
        var userName = httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.Name);
        return string.IsNullOrWhiteSpace(userName) ? "system" : NormalizeUserName(userName);
    }

    private EmailSettings GetEmailSettings()
    {
        var baseSettings = configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
        return emailSettingsRepository.Load(baseSettings);
    }

    private static string NormalizeEmailAddress(string? emailAddress)
    {
        return string.IsNullOrWhiteSpace(emailAddress) ? string.Empty : emailAddress.Trim();
    }

}
