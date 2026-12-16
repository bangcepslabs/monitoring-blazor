using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed record MemberCreationResult(long Id, string UserName, string DisplayName);

public sealed class MemberAdministrationService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IPasswordHasher<MemberEntity> passwordHasher,
    AuditLogService auditLogService)
{
    private const int MaxMemberSearchLength = 200;
    private const int MaxFailedLoginAttempts = 5;

    public async Task<MemberCreationResult> CreateBootstrapMemberAsync(
        string userName,
        string displayName,
        string password,
        string role = "Admin",
        string? emailAddress = null,
        CancellationToken ct = default)
    {
        var member = await CreateMemberCoreAsync(userName, displayName, password, role, emailAddress, ct);
        await auditLogService.WriteAsync("member_create", member.UserName, true, $"role={member.Role}; bootstrap=true", ct);
        return ToCreationResult(member);
    }

    public async Task<MemberCreationResult> RegisterMemberAsync(
        string userName,
        string displayName,
        string password,
        string? emailAddress = null,
        CancellationToken ct = default)
    {
        var member = await CreateMemberCoreAsync(userName, displayName, password, "User", emailAddress, ct);
        await auditLogService.WriteAsync("member_register", member.UserName, true, "role=User", ct);
        return ToCreationResult(member);
    }

    public async Task<MemberCreationResult> CreateMemberAsync(
        string userName,
        string displayName,
        string password,
        string role,
        string? emailAddress = null,
        CancellationToken ct = default)
    {
        var member = await CreateMemberCoreAsync(userName, displayName, password, role, emailAddress, ct);
        await auditLogService.WriteAsync("member_create", member.UserName, true, $"role={member.Role}", ct);
        return ToCreationResult(member);
    }

    public async Task<AdminMemberPage> GetMembersAsync(
        string? searchText = null,
        string sortColumn = nameof(AdminMemberSummary.UserName),
        bool sortAscending = true,
        int page = 1,
        int pageSize = 60,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Members.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var search = searchText.Trim();
            if (search.Length > MaxMemberSearchLength)
            {
                search = search[..MaxMemberSearchLength];
            }

            search = search.ToUpperInvariant();
            query = query.Where(member =>
                member.UserName.ToUpper().Contains(search) ||
                member.DisplayName.ToUpper().Contains(search) ||
                member.Role.ToUpper().Contains(search));
        }

        var totalCount = await query.CountAsync(ct);
        var boundedPageSize = Math.Clamp(pageSize, 1, 200);
        var pageCount = Math.Max(1, (int)Math.Ceiling(totalCount / (double)boundedPageSize));
        var currentPage = Math.Clamp(page, 1, pageCount);
        var orderedQuery = sortColumn switch
        {
            nameof(AdminMemberSummary.DisplayName) => sortAscending
                ? query.OrderBy(member => member.DisplayName.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.DisplayName.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id),
            nameof(AdminMemberSummary.Role) => sortAscending
                ? query.OrderBy(member => member.Role.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.Role.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id),
            nameof(AdminMemberSummary.IsActive) => sortAscending
                ? query.OrderBy(member => member.IsActive).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.IsActive).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id),
            _ => sortAscending
                ? query.OrderBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
        };

        var members = await orderedQuery
            .Skip((currentPage - 1) * boundedPageSize)
            .Take(boundedPageSize)
            .Select(member => new AdminMemberSummary
            {
                Id = member.Id,
                UserName = member.UserName,
                DisplayName = member.DisplayName,
                Role = member.Role,
                IsActive = member.IsActive,
                FailedLoginCount = member.FailedLoginCount,
                LastFailedLoginUtc = member.LastFailedLoginUtc,
                LockoutUntilUtc = member.LockoutUntilUtc,
                TwoFactorEnabled = member.TwoFactorEnabled,
                TwoFactorEnabledUtc = member.TwoFactorEnabledUtc
            })
            .ToListAsync(ct);
        return new AdminMemberPage(members, totalCount, currentPage, boundedPageSize);
    }

    public async Task<AdminMemberSummary?> GetMemberSummaryAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members
            .AsNoTracking()
            .Where(member => member.Id == memberId)
            .Select(member => new AdminMemberSummary
            {
                Id = member.Id,
                UserName = member.UserName,
                DisplayName = member.DisplayName,
                Role = member.Role,
                IsActive = member.IsActive,
                FailedLoginCount = member.FailedLoginCount,
                LastFailedLoginUtc = member.LastFailedLoginUtc,
                LockoutUntilUtc = member.LockoutUntilUtc,
                TwoFactorEnabled = member.TwoFactorEnabled,
                TwoFactorEnabledUtc = member.TwoFactorEnabledUtc
            })
            .FirstOrDefaultAsync(ct);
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
        var nowUtc = DateTime.UtcNow;
        await using var transaction = !isActive && db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (!isActive)
        {
            await RevokeActiveSessionsAsync(db, memberId, "account deactivated", nowUtc, ct);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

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
        var nowUtc = DateTime.UtcNow;
        member.LockoutUntilUtc = DateTime.UtcNow.AddYears(10);
        member.FailedLoginCount = MaxFailedLoginAttempts;
        member.LastFailedLoginReason = string.IsNullOrWhiteSpace(reason) ? "manual_lock" : reason.Trim();
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        await RevokeActiveSessionsAsync(db, memberId, "account locked", nowUtc, ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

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
        var normalizedUserName = MemberAuthService.NormalizeUserName(userName);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.IsActive && x.UserName == normalizedUserName, ct);
        if (member is null || passwordHasher.VerifyHashedPassword(member, member.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
        {
            await auditLogService.WriteAsync("password_change_self", normalizedUserName, false, "current password invalid", ct);
            throw new InvalidOperationException("Current password is invalid.");
        }

        var passwordError = MemberAuthService.ValidatePasswordPolicy(member.UserName, newPassword);
        if (passwordError is not null)
        {
            throw new InvalidOperationException(passwordError);
        }

        member.PasswordHash = passwordHasher.HashPassword(member, newPassword);
        var nowUtc = DateTime.UtcNow;
        member.PasswordChangedUtc = nowUtc;
        member.MustChangePassword = false;
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        await RevokeActiveSessionsAsync(db, member.Id, "password changed", nowUtc, ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        await auditLogService.WriteAsync("password_change_self", member.UserName, true, "self service password change", ct);
    }

    public async Task UpdateDisplayNameAsync(long memberId, string displayName, CancellationToken ct = default)
    {
        var normalizedDisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        if (normalizedDisplayName?.Length > MemberInputLimits.DisplayName)
        {
            throw new InvalidOperationException($"Display name cannot exceed {MemberInputLimits.DisplayName} characters.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        var before = member.DisplayName;
        member.DisplayName = normalizedDisplayName ?? member.DisplayName;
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

        var normalizedRole = MemberAuthService.NormalizeRole(role);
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
        var roleChanged = !string.Equals(before, normalizedRole, StringComparison.OrdinalIgnoreCase);
        member.Role = normalizedRole;
        var nowUtc = DateTime.UtcNow;
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (roleChanged)
        {
            await RevokeActiveSessionsAsync(db, memberId, "role changed", nowUtc, ct);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        await auditLogService.WriteChangeAsync(
            "member_role",
            member.UserName,
            [new AuditChange("Role", before, member.Role)],
            true,
            "Member role updated",
            ct);
    }

    public async Task<List<AdminLoginAttemptSummary>> GetRecentLoginAttemptsAsync(string? userName = null, int take = 20, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.MemberLoginAttempts.AsQueryable();
        if (!string.IsNullOrWhiteSpace(userName))
        {
            var normalized = MemberAuthService.NormalizeUserName(userName);
            query = query.Where(x => x.UserName == normalized);
        }

        var limit = take <= 0 ? 20 : Math.Min(take, 100);
        return await query
            .OrderByDescending(x => x.CreatedUtc)
            .Take(limit)
            .Select(attempt => new AdminLoginAttemptSummary(
                attempt.CreatedUtc,
                attempt.Success,
                attempt.Reason,
                attempt.IpAddress))
            .ToListAsync(ct);
    }

    private async Task<MemberEntity> CreateMemberCoreAsync(
        string userName,
        string displayName,
        string password,
        string role,
        string? emailAddress,
        CancellationToken ct)
    {
        var normalizedUserName = MemberAuthService.NormalizeUserName(userName);
        var normalizedDisplayName = string.IsNullOrWhiteSpace(displayName) ? normalizedUserName : displayName.Trim();
        var normalizedEmail = string.IsNullOrWhiteSpace(emailAddress) ? string.Empty : emailAddress.Trim();

        if (string.IsNullOrWhiteSpace(normalizedUserName))
        {
            throw new InvalidOperationException("User name is required.");
        }

        if (normalizedUserName.Length > MemberInputLimits.UserName)
        {
            throw new InvalidOperationException($"User name cannot exceed {MemberInputLimits.UserName} characters.");
        }

        if (normalizedDisplayName.Length > MemberInputLimits.DisplayName)
        {
            throw new InvalidOperationException($"Display name cannot exceed {MemberInputLimits.DisplayName} characters.");
        }

        if (normalizedEmail.Length > MemberInputLimits.EmailAddress)
        {
            throw new InvalidOperationException($"Email address cannot exceed {MemberInputLimits.EmailAddress} characters.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Members.AnyAsync(x => x.UserName == normalizedUserName, ct))
        {
            throw new InvalidOperationException("User name already exists.");
        }

        var passwordError = MemberAuthService.ValidatePasswordPolicy(normalizedUserName, password);
        if (passwordError is not null)
        {
            throw new InvalidOperationException(passwordError);
        }

        var nowUtc = DateTime.UtcNow;
        var member = new MemberEntity
        {
            UserName = normalizedUserName,
            DisplayName = normalizedDisplayName,
            EmailAddress = normalizedEmail,
            EmailConfirmedUtc = null,
            Role = MemberAuthService.NormalizeRole(role),
            CreatedUtc = nowUtc,
            IsActive = true,
            PasswordChangedUtc = nowUtc
        };
        member.PasswordHash = passwordHasher.HashPassword(member, password);
        db.Members.Add(member);
        await db.SaveChangesAsync(ct);
        return member;
    }

    private static MemberCreationResult ToCreationResult(MemberEntity member) =>
        new(member.Id, member.UserName, member.DisplayName);

    private async Task ChangePasswordAsyncInternal(long memberId, string newPassword, bool writeAudit, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct)
            ?? throw new InvalidOperationException("Member not found.");
        var passwordError = MemberAuthService.ValidatePasswordPolicy(member.UserName, newPassword);
        if (passwordError is not null)
        {
            throw new InvalidOperationException(passwordError);
        }

        var before = member.PasswordChangedUtc;
        member.PasswordHash = passwordHasher.HashPassword(member, newPassword);
        var nowUtc = DateTime.UtcNow;
        member.PasswordChangedUtc = nowUtc;
        member.MustChangePassword = false;
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        await RevokeActiveSessionsAsync(db, member.Id, "password changed", nowUtc, ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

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

    private static Task<int> RevokeActiveSessionsAsync(
        MonitoringDbContext db,
        long memberId,
        string reason,
        DateTime nowUtc,
        CancellationToken ct) => db.MemberSessions
        .Where(x => x.MemberId == memberId && x.RevokedUtc == null && x.ExpiresUtc > nowUtc)
        .ExecuteUpdateAsync(setters => setters
            .SetProperty(x => x.RevokedUtc, nowUtc)
            .SetProperty(x => x.RevokeReason, reason), ct);
}
