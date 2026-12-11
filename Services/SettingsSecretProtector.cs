using Microsoft.AspNetCore.DataProtection;

namespace Monitoring.Blazor.Services;

public sealed class SettingsSecretProtector
{
    private const string Prefix = "dp1:";
    private readonly IDataProtector _protector;

    public SettingsSecretProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("OpsEye.Settings.Secrets.v1");
    }

    public bool NeedsProtection(string? value) =>
        !string.IsNullOrEmpty(value) && !value.StartsWith(Prefix, StringComparison.Ordinal);

    public string Protect(string? value)
    {
        if (string.IsNullOrEmpty(value) || !NeedsProtection(value))
        {
            return value ?? string.Empty;
        }

        return Prefix + _protector.Protect(value);
    }

    public string? ProtectNullable(string? value) =>
        value is null ? null : Protect(value);

    public string Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value) || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return value ?? string.Empty;
        }

        return _protector.Unprotect(value[Prefix.Length..]);
    }

    public string? UnprotectNullable(string? value) =>
        value is null ? null : Unprotect(value);
}
