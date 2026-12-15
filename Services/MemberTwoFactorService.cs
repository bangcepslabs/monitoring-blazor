using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using QRCoder;

namespace Monitoring.Blazor.Services;

public enum TwoFactorLoginVerificationResult
{
    Succeeded,
    Invalid,
    Locked
}

public sealed class MemberTwoFactorService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IDataProtectionProvider dataProtectionProvider,
    AuditLogService auditLogService)
{
    private readonly IDataProtector _secretProtector = dataProtectionProvider.CreateProtector("Monitoring.Blazor.MemberAuthService.TwoFactorSecret");

    public async Task<string> BeginSetupAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            throw new InvalidOperationException("Member not found.");
        }

        var secret = TimeBasedOtp.GenerateSecret();
        member.TwoFactorSecret = ProtectSecret(secret);
        member.TwoFactorEnabled = false;
        member.TwoFactorEnabledUtc = null;
        member.LastTwoFactorTimeStep = -1;
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("two_factor_setup_start", member.UserName, true, "2fa secret generated", ct);
        return secret;
    }

    public async Task EnableAsync(long memberId, string code, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            throw new InvalidOperationException("Member not found.");
        }

        var secret = UnprotectSecret(member.TwoFactorSecret);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("Two-factor setup has not been started.");
        }

        if (!TimeBasedOtp.TryVerify(secret, code, nowUtc: null, out var acceptedTimeStep))
        {
            await auditLogService.WriteAsync("two_factor_setup_confirm", member.UserName, false, "invalid code", ct);
            throw new InvalidOperationException("Two-factor verification code is invalid.");
        }

        member.TwoFactorEnabled = true;
        member.TwoFactorEnabledUtc = DateTime.UtcNow;
        member.LastTwoFactorTimeStep = acceptedTimeStep;
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("two_factor_setup_confirm", member.UserName, true, "2fa enabled", ct);
    }

    public async Task DisableAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null)
        {
            return;
        }

        member.TwoFactorEnabled = false;
        member.TwoFactorSecret = null;
        member.TwoFactorEnabledUtc = null;
        member.LastTwoFactorTimeStep = -1;
        var activeRecoveryCodes = await db.MemberRecoveryCodes.Where(x => x.MemberId == memberId && x.UsedUtc == null).ToListAsync(ct);
        db.MemberRecoveryCodes.RemoveRange(activeRecoveryCodes);
        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("two_factor_disabled", member.UserName, true, "2fa disabled", ct);
    }

    public async Task<bool> VerifyCodeAsync(long memberId, string code, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        var secret = member is null ? null : UnprotectSecret(member.TwoFactorSecret);
        if (member is null || !member.IsActive || !member.TwoFactorEnabled || string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        var success = TimeBasedOtp.TryVerify(secret, code, nowUtc: null, out var acceptedTimeStep);
        if (success)
        {
            var updated = await db.Members
                .Where(x => x.Id == memberId && x.IsActive && x.TwoFactorEnabled && x.LastTwoFactorTimeStep < acceptedTimeStep)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LastTwoFactorTimeStep, acceptedTimeStep), ct);
            success = updated == 1;
        }
        await auditLogService.WriteAsync("two_factor_verify", member.UserName, success, success ? "2fa ok" : "invalid 2fa code", ct);
        return success;
    }

    public async Task<TwoFactorLoginVerificationResult> VerifyLoginCodeAsync(
        long memberId,
        string code,
        CancellationToken ct = default)
    {
        var nowUtc = DateTime.UtcNow;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        var secret = member is null ? null : UnprotectSecret(member.TwoFactorSecret);
        if (member is null || !member.IsActive || !member.TwoFactorEnabled || string.IsNullOrWhiteSpace(secret))
        {
            return TwoFactorLoginVerificationResult.Invalid;
        }

        if (member.LockoutUntilUtc is not null && member.LockoutUntilUtc > nowUtc)
        {
            await auditLogService.WriteAsync("two_factor_verify", member.UserName, false, "2fa account locked", ct);
            return TwoFactorLoginVerificationResult.Locked;
        }

        var verified = false;
        if (TimeBasedOtp.TryVerify(secret, code, nowUtc: null, out var acceptedTimeStep))
        {
            var updated = await db.Members
                .Where(x => x.Id == memberId && x.IsActive && x.TwoFactorEnabled &&
                    x.LastTwoFactorTimeStep < acceptedTimeStep &&
                    (x.LockoutUntilUtc == null || x.LockoutUntilUtc <= nowUtc))
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LastTwoFactorTimeStep, acceptedTimeStep), ct);
            verified = updated == 1;
        }

        if (!verified)
        {
            var normalized = NormalizeRecoveryCode(code);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                var codeHash = SessionTokenHash.Hash(normalized);
                var updated = await db.MemberRecoveryCodes
                    .Where(x => x.MemberId == memberId && x.CodeHash == codeHash && x.UsedUtc == null &&
                        db.Members.Any(account => account.Id == memberId && account.IsActive && account.TwoFactorEnabled &&
                            (account.LockoutUntilUtc == null || account.LockoutUntilUtc <= nowUtc)))
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.UsedUtc, nowUtc), ct);
                verified = updated == 1;
            }
        }

        if (verified)
        {
            await auditLogService.WriteAsync("two_factor_verify", member.UserName, true, "2fa ok", ct);
            return TwoFactorLoginVerificationResult.Succeeded;
        }

        await db.Members
            .Where(x => x.Id == memberId && x.IsActive &&
                (x.LockoutUntilUtc == null || x.LockoutUntilUtc <= nowUtc))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.FailedLoginCount, x => x.FailedLoginCount < int.MaxValue ? x.FailedLoginCount + 1 : int.MaxValue)
                .SetProperty(x => x.LastFailedLoginUtc, nowUtc)
                .SetProperty(x => x.LastFailedLoginReason, x => x.FailedLoginCount >= MemberLockoutPolicy.MaxFailedAttempts - 1
                    ? "two_factor_lockout_threshold_reached"
                    : "invalid_two_factor")
                .SetProperty(x => x.LockoutUntilUtc, x => x.FailedLoginCount >= MemberLockoutPolicy.MaxFailedAttempts - 1
                    ? nowUtc.Add(MemberLockoutPolicy.Duration)
                    : x.LockoutUntilUtc), ct);

        var failureState = await db.Members
            .AsNoTracking()
            .Where(x => x.Id == memberId)
            .Select(x => new { x.FailedLoginCount, x.LockoutUntilUtc })
            .SingleAsync(ct);
        var isLocked = failureState.LockoutUntilUtc is not null && failureState.LockoutUntilUtc > nowUtc;
        await auditLogService.WriteAsync(
            "two_factor_verify",
            member.UserName,
            false,
            isLocked ? "2fa lockout threshold reached" : "invalid 2fa code",
            ct);
        return isLocked ? TwoFactorLoginVerificationResult.Locked : TwoFactorLoginVerificationResult.Invalid;
    }

    public async Task<bool> VerifyRecoveryCodeAsync(long memberId, string code, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null || !member.IsActive || !member.TwoFactorEnabled)
        {
            return false;
        }

        var normalized = NormalizeRecoveryCode(code);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        var codeHash = SessionTokenHash.Hash(normalized);
        var usedUtc = DateTime.UtcNow;
        var updated = await db.MemberRecoveryCodes
            .Where(x => x.MemberId == memberId && x.CodeHash == codeHash && x.UsedUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.UsedUtc, usedUtc), ct);

        if (updated == 0)
        {
            await auditLogService.WriteAsync("two_factor_recovery", member.UserName, false, "invalid recovery code", ct);
            return false;
        }

        await auditLogService.WriteAsync("two_factor_recovery", member.UserName, true, "recovery code used", ct);
        return true;
    }

    public async Task<List<string>> GenerateRecoveryCodesAsync(long memberId, int count = 8, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var member = await db.Members.FirstOrDefaultAsync(x => x.Id == memberId, ct);
        if (member is null || !member.TwoFactorEnabled)
        {
            throw new InvalidOperationException("Two-factor authentication must be enabled before generating recovery codes.");
        }

        var codeCount = count <= 0 ? 8 : Math.Min(count, 16);
        var nowUtc = DateTime.UtcNow;
        var codes = new List<string>(codeCount);
        var unusedCodes = await db.MemberRecoveryCodes
            .Where(code => code.MemberId == memberId && code.UsedUtc == null)
            .ToListAsync(ct);
        db.MemberRecoveryCodes.RemoveRange(unusedCodes);

        for (var i = 0; i < codeCount; i++)
        {
            var code = GenerateRecoveryCode();
            codes.Add(code);
            db.MemberRecoveryCodes.Add(new MemberRecoveryCodeEntity
            {
                MemberId = memberId,
                CodeHash = SessionTokenHash.Hash(NormalizeRecoveryCode(code)),
                CreatedUtc = nowUtc
            });
        }

        await db.SaveChangesAsync(ct);
        await auditLogService.WriteAsync("two_factor_recovery_generate", member.UserName, true, $"count={codes.Count}", ct);
        return codes;
    }

    public string GenerateOtpUri(string userName, string secret, string issuer = "OpsEye")
    {
        return $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(userName)}?secret={secret}&issuer={Uri.EscapeDataString(issuer)}&digits={TimeBasedOtp.Digits}&period={TimeBasedOtp.PeriodSeconds}";
    }

    public string GenerateQrCodeDataUrl(string userName, string secret, string issuer = "OpsEye")
    {
        var otpUri = GenerateOtpUri(userName, secret, issuer);
        using var generator = new QRCodeGenerator();
        using var qrData = generator.CreateQrCode(otpUri, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(qrData).GetGraphic(6);
        return $"data:image/svg+xml;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(svg))}";
    }

    private string ProtectSecret(string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        var protectedBytes = _secretProtector.Protect(bytes);
        return Convert.ToBase64String(protectedBytes);
    }

    private string UnprotectSecret(string? storedValue)
    {
        if (string.IsNullOrWhiteSpace(storedValue))
        {
            return string.Empty;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(storedValue);
            var bytes = _secretProtector.Unprotect(protectedBytes);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return storedValue;
        }
    }

    private static string GenerateRecoveryCode()
    {
        Span<byte> bytes = stackalloc byte[10];
        RandomNumberGenerator.Fill(bytes);
        var raw = Convert.ToHexString(bytes).ToLowerInvariant();
        return $"{raw[..4]}-{raw[4..8]}-{raw[8..12]}";
    }

    private static string NormalizeRecoveryCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        var cleaned = new string(code.Where(char.IsLetterOrDigit).ToArray());
        return cleaned.ToUpperInvariant();
    }
}
