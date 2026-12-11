namespace Monitoring.Blazor.Services;

public enum PasswordResetEmailSendResult
{
    Sent,
    Disabled
}

public interface IPasswordResetEmailSender
{
    Task<PasswordResetEmailSendResult> SendPasswordResetEmailAsync(
        string toAddress,
        string resetUrl,
        string? displayName,
        CancellationToken cancellationToken);
}
