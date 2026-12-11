namespace Monitoring.Blazor.Models;

public sealed class AdminMemberSummary
{
    public long Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Role { get; set; } = "User";
    public bool IsActive { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LastFailedLoginUtc { get; set; }
    public DateTime? LockoutUntilUtc { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public DateTime? TwoFactorEnabledUtc { get; set; }
}

public sealed record AdminLoginAttemptSummary(
    DateTime CreatedUtc,
    bool Success,
    string Reason,
    string? IpAddress);
