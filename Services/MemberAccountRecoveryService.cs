using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MemberAccountRecoveryService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IPasswordHasher<MemberEntity> passwordHasher,
    IHttpContextAccessor httpContextAccessor,
    AuditLogService auditLogService,
    PasswordResetEmailOutboxService passwordResetEmailOutboxService)
{
    private static readonly TimeSpan PasswordResetTokenLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan EmailVerificationTokenLifetime = TimeSpan.FromHours(24);

    public async Task<(string Token, DateTime ExpiresUtc)> CreatePasswordResetRequestAsync(string userName, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var normalizedUserName = NormalizeUserName(userName);
        var memberExists = await db.Members.AnyAsync(x => x.UserName == normalizedUserName && x.IsActive, ct);
        if (!memberExists)
        {
            throw new InvalidOperationException("Member not found.");
        }

        var token = GenerateToken();
        var nowUtc = DateTime.UtcNow;
        var expiresUtc = nowUtc.Add(PasswordResetTokenLifetime);
        db.PasswordResetRequests.Add(new PasswordResetRequestEntity
        {
            UserName = normalizedUserName,
            TokenHash = HashToken(token),
            CreatedUtc = nowUtc,
            ExpiresUtc = expiresUtc,
            RequestedIp = RequestMetadataPolicy.Limit(ResolveRequestIpAddress(), 100),
            RequestedUserAgent = RequestMetadataPolicy.Limit(ResolveRequestUserAgent(), 500)
        });
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("password_reset_request", normalizedUserName, true, "reset token generated", ct);
        return (token, expiresUtc);
    }

    public async Task CreatePasswordResetRequestByEmailAsync(string emailAddress, string publicOrigin, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var normalizedEmail = NormalizeEmailAddress(emailAddress);
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            throw new InvalidOperationException("Email address is required.");
        }

        if (normalizedEmail.Length > MemberInputLimits.EmailAddress)
        {
            throw new InvalidOperationException($"Email address cannot exceed {MemberInputLimits.EmailAddress} characters.");
        }

        var member = await db.Members
            .AsNoTracking()
            .Where(x => x.IsActive && x.EmailAddress != null && x.EmailAddress == normalizedEmail)
            .Select(x => new PasswordResetEmailTarget(x.UserName, x.DisplayName))
            .FirstOrDefaultAsync(ct);
        if (member is null)
        {
            throw new InvalidOperationException("Member not found.");
        }

        var recentRequestExists = await db.PasswordResetRequests.AnyAsync(x =>
            x.UserName == member.UserName && x.UsedUtc == null && x.CreatedUtc > DateTime.UtcNow.AddMinutes(-5), ct);
        if (recentRequestExists)
        {
            throw new InvalidOperationException("Please wait a few minutes before requesting another reset link.");
        }

        var token = GenerateToken();
        var nowUtc = DateTime.UtcNow;
        var expiresUtc = nowUtc.Add(PasswordResetTokenLifetime);
        if (!Uri.TryCreate(publicOrigin, UriKind.Absolute, out var origin) ||
            (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("A valid public origin is required to create a password reset link.");
        }

        var resetUrl = $"{origin.GetLeftPart(UriPartial.Authority)}/reset-password?token={Uri.EscapeDataString(token)}";
        db.PasswordResetRequests.Add(new PasswordResetRequestEntity
        {
            UserName = member.UserName,
            TokenHash = HashToken(token),
            CreatedUtc = nowUtc,
            ExpiresUtc = expiresUtc,
            RequestedIp = RequestMetadataPolicy.Limit(ResolveRequestIpAddress(), 100),
            RequestedUserAgent = RequestMetadataPolicy.Limit(ResolveRequestUserAgent(), 500)
        });
        db.PasswordResetEmailOutbox.Add(passwordResetEmailOutboxService.Create(normalizedEmail, member.DisplayName, resetUrl, expiresUtc, nowUtc));
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("password_reset_request", member.UserName, true, "reset token generated via email", ct);
    }

    public async Task<string> CreateEmailVerificationRequestAsync(long memberId, string emailAddress, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            throw new InvalidOperationException("Member not found.");
        }

        var normalizedEmail = NormalizeEmailAddress(emailAddress);
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            throw new InvalidOperationException("Email address is required.");
        }

        if (normalizedEmail.Length > MemberInputLimits.EmailAddress)
        {
            throw new InvalidOperationException($"Email address cannot exceed {MemberInputLimits.EmailAddress} characters.");
        }

        var token = GenerateToken();
        var nowUtc = DateTime.UtcNow;
        member.EmailAddress = normalizedEmail;
        member.EmailConfirmedUtc = null;
        db.EmailVerificationRequests.Add(new EmailVerificationRequestEntity
        {
            MemberId = member.Id,
            EmailAddress = normalizedEmail,
            TokenHash = HashToken(token),
            CreatedUtc = nowUtc,
            ExpiresUtc = nowUtc.Add(EmailVerificationTokenLifetime)
        });
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("email_verification_request", member.UserName, true, "verification token generated", ct);
        return token;
    }

    public async Task<bool> ConfirmEmailVerificationAsync(string token, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var normalizedToken = NormalizeToken(token);
        if (string.IsNullOrWhiteSpace(normalizedToken))
        {
            return false;
        }

        var nowUtc = DateTime.UtcNow;
        var request = await db.EmailVerificationRequests.FirstOrDefaultAsync(x =>
            x.TokenHash == HashToken(normalizedToken) && x.UsedUtc == null && x.ExpiresUtc > nowUtc, ct);
        if (request is null)
        {
            return false;
        }

        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == request.MemberId, ct);
        if (member is null || !member.IsActive)
        {
            return false;
        }

        request.UsedUtc = nowUtc;
        member.EmailAddress = request.EmailAddress;
        member.EmailConfirmedUtc = nowUtc;
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("email_verified", member.UserName, true, "email verified", ct);
        return true;
    }

    public async Task ResetPasswordWithTokenAsync(string token, string newPassword, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("Reset token is required.");
        }

        var passwordError = MemberAuthService.ValidatePasswordPolicy(string.Empty, newPassword);
        if (passwordError is not null)
        {
            throw new InvalidOperationException(passwordError);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var nowUtc = DateTime.UtcNow;
        var tokenHash = HashToken(token);
        var claimed = await db.PasswordResetRequests
            .Where(x => x.TokenHash == tokenHash && x.UsedUtc == null && x.ExpiresUtc > nowUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.UsedUtc, nowUtc), ct);
        if (claimed != 1)
        {
            throw new InvalidOperationException("Reset token is invalid or expired.");
        }

        var request = await db.PasswordResetRequests.SingleAsync(x => x.TokenHash == tokenHash, ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.UserName == request.UserName, ct);
        if (member is null)
        {
            throw new InvalidOperationException("Member not found.");
        }

        member.PasswordHash = passwordHasher.HashPassword(member, newPassword);
        member.PasswordChangedUtc = nowUtc;
        member.MustChangePassword = false;
        await db.MemberSessions
            .Where(x => x.MemberId == member.Id && x.RevokedUtc == null && x.ExpiresUtc > nowUtc)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.RevokedUtc, nowUtc)
                .SetProperty(x => x.RevokeReason, "password reset"), ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await auditLogService.WriteAsync("password_reset_confirm", member.UserName, true, "password reset by token", ct);
    }

    private string? ResolveRequestIpAddress() => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    private string? ResolveRequestUserAgent() => httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();

    private static string NormalizeUserName(string value) => value.Trim().ToLowerInvariant();

    private static string NormalizeEmailAddress(string? emailAddress) => string.IsNullOrWhiteSpace(emailAddress) ? string.Empty : emailAddress.Trim();

    private static string GenerateToken()
    {
        Span<byte> bytes = stackalloc byte[24];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).Replace("+", "-").Replace("/", "_").TrimEnd('=');
    }

    private static string NormalizeToken(string? token) => string.IsNullOrWhiteSpace(token) ? string.Empty : token.Trim();

    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private sealed record PasswordResetEmailTarget(string UserName, string DisplayName);
}
