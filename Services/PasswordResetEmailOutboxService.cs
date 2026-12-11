using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed record PasswordResetEmailPayload(string EmailAddress, string? DisplayName, string ResetUrl, DateTime ExpiresUtc);

public sealed class PasswordResetEmailOutboxService
{
    private readonly IDataProtector _protector;

    public PasswordResetEmailOutboxService(IDataProtectionProvider dataProtectionProvider)
    {
        _protector = dataProtectionProvider.CreateProtector("OpsEye.PasswordResetEmailOutbox.v1");
    }

    public PasswordResetEmailOutboxEntity Create(
        string emailAddress,
        string? displayName,
        string resetUrl,
        DateTime expiresUtc,
        DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(emailAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(resetUrl);
        var payload = new PasswordResetEmailPayload(emailAddress, displayName, resetUrl, expiresUtc);
        var json = JsonSerializer.Serialize(payload);
        return new PasswordResetEmailOutboxEntity
        {
            ProtectedPayload = _protector.Protect(json),
            AttemptCount = 0,
            NextAttemptUtc = nowUtc,
            CreatedUtc = nowUtc
        };
    }

    public PasswordResetEmailPayload ReadPayload(PasswordResetEmailOutboxEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (string.IsNullOrWhiteSpace(entity.ProtectedPayload))
        {
            throw new CryptographicException("Password reset email payload was empty.");
        }

        var json = _protector.Unprotect(entity.ProtectedPayload);
        return JsonSerializer.Deserialize<PasswordResetEmailPayload>(json)
            ?? throw new CryptographicException("Password reset email payload was empty.");
    }
}
