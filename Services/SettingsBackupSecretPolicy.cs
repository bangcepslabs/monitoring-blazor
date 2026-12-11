namespace Monitoring.Blazor.Services;

public static class SettingsBackupSecretPolicy
{
    public static SettingsBackupPayload RedactSecrets(SettingsBackupPayload payload) => new()
    {
        Alerts = payload.Alerts,
        Email = RedactSecrets(payload.Email ?? new EmailSettings()),
        Notifications = RedactSecrets(payload.Notifications ?? new NotificationSettings()),
        LogAnalysis = payload.LogAnalysis,
        Security = payload.Security,
        SqlTargets = (payload.SqlTargets ?? new Dictionary<string, SqlTargetSettings>())
            .ToDictionary(entry => entry.Key, entry => RedactSecrets(entry.Value), StringComparer.OrdinalIgnoreCase),
        ServerCatalog = payload.ServerCatalog
    };

    public static EmailSettings RedactSecrets(EmailSettings settings) => new()
    {
        Enabled = settings.Enabled,
        VerificationEnabled = settings.VerificationEnabled,
        PasswordResetEnabled = settings.PasswordResetEnabled,
        SmtpHost = settings.SmtpHost,
        SmtpPort = settings.SmtpPort,
        EnableSsl = settings.EnableSsl,
        UseDefaultCredentials = settings.UseDefaultCredentials,
        SmtpUsername = settings.SmtpUsername,
        SmtpPassword = string.Empty,
        FromAddress = settings.FromAddress,
        FromName = settings.FromName,
        VerificationSubject = settings.VerificationSubject
    };

    public static NotificationSettings RedactSecrets(NotificationSettings settings) => new()
    {
        Enabled = settings.Enabled,
        SlackEnabled = settings.SlackEnabled,
        SlackWebhookUrl = string.Empty,
        TeamsEnabled = settings.TeamsEnabled,
        TeamsWebhookUrl = string.Empty,
        DoorayEnabled = settings.DoorayEnabled,
        DoorayChannelId = settings.DoorayChannelId,
        DoorayApiToken = string.Empty,
        DiscordEnabled = settings.DiscordEnabled,
        DiscordWebhookUrl = string.Empty,
        KakaoWorkEnabled = settings.KakaoWorkEnabled,
        KakaoWorkWebhookUrl = string.Empty,
        WebhookEnabled = settings.WebhookEnabled,
        WebhookUrl = string.Empty
    };

    public static SqlTargetSettings RedactSecrets(SqlTargetSettings settings) => new()
    {
        Server = settings.Server,
        Port = settings.Port,
        Database = settings.Database,
        Username = settings.Username,
        Password = string.Empty,
        IntegratedSecurity = settings.IntegratedSecurity,
        Encrypt = settings.Encrypt,
        TrustServerCertificate = settings.TrustServerCertificate
    };

    public static EmailSettings PreserveLocalSecrets(EmailSettings restored, EmailSettings current)
    {
        var result = RedactSecrets(restored);
        result.SmtpPassword = HasValue(restored.SmtpPassword) ? restored.SmtpPassword : current.SmtpPassword;
        return result;
    }

    public static NotificationSettings PreserveLocalSecrets(NotificationSettings restored, NotificationSettings current) => new()
    {
        Enabled = restored.Enabled,
        SlackEnabled = restored.SlackEnabled,
        SlackWebhookUrl = Prefer(restored.SlackWebhookUrl, current.SlackWebhookUrl),
        TeamsEnabled = restored.TeamsEnabled,
        TeamsWebhookUrl = Prefer(restored.TeamsWebhookUrl, current.TeamsWebhookUrl),
        DoorayEnabled = restored.DoorayEnabled,
        DoorayChannelId = restored.DoorayChannelId,
        DoorayApiToken = Prefer(restored.DoorayApiToken, current.DoorayApiToken),
        DiscordEnabled = restored.DiscordEnabled,
        DiscordWebhookUrl = Prefer(restored.DiscordWebhookUrl, current.DiscordWebhookUrl),
        KakaoWorkEnabled = restored.KakaoWorkEnabled,
        KakaoWorkWebhookUrl = Prefer(restored.KakaoWorkWebhookUrl, current.KakaoWorkWebhookUrl),
        WebhookEnabled = restored.WebhookEnabled,
        WebhookUrl = Prefer(restored.WebhookUrl, current.WebhookUrl)
    };

    public static Dictionary<string, SqlTargetSettings> PreserveLocalSecrets(
        Dictionary<string, SqlTargetSettings> restored,
        Dictionary<string, SqlTargetSettings> current)
    {
        var result = new Dictionary<string, SqlTargetSettings>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, settings) in restored)
        {
            current.TryGetValue(name, out var existing);
            var copy = RedactSecrets(settings);
            if (HasValue(settings.Password) || HasSameConnection(settings, existing))
            {
                copy.Password = HasValue(settings.Password) ? settings.Password : existing!.Password;
            }
            result[name] = copy;
        }

        return result;
    }

    private static bool HasSameConnection(SqlTargetSettings restored, SqlTargetSettings? current) =>
        current is not null
        && string.Equals(restored.Server, current.Server, StringComparison.OrdinalIgnoreCase)
        && restored.Port == current.Port
        && string.Equals(restored.Database, current.Database, StringComparison.OrdinalIgnoreCase)
        && string.Equals(restored.Username, current.Username, StringComparison.OrdinalIgnoreCase)
        && restored.IntegratedSecurity == current.IntegratedSecurity;

    private static string Prefer(string? restored, string? current) => HasValue(restored) ? restored! : current ?? string.Empty;
    private static bool HasValue(string? value) => !string.IsNullOrWhiteSpace(value);
}
