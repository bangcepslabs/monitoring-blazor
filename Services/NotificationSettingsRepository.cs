using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class NotificationSettingsRepository
{
    private readonly string _path;
    private readonly SettingsSecretProtector _secretProtector;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    private readonly object _lock = new();

    public NotificationSettingsRepository(IConfiguration configuration, SettingsSecretProtector secretProtector)
    {
        _path = Path.Combine(ResolveDataDirectory(configuration), "notification-settings.json");
        _secretProtector = secretProtector;
    }

    public NotificationSettings Load(NotificationSettings fallback)
    {
        lock (_lock)
        {
            if (!File.Exists(_path))
            {
                return fallback;
            }

            var json = File.ReadAllText(_path);
            var stored = JsonSerializer.Deserialize<NotificationSettings>(json, _options);
            if (stored is null)
            {
                return fallback;
            }

            var migrateLegacySecrets = new[]
            {
                stored.SlackWebhookUrl, stored.TeamsWebhookUrl, stored.DoorayApiToken,
                stored.DiscordWebhookUrl, stored.KakaoWorkWebhookUrl, stored.WebhookUrl
            }.Any(_secretProtector.NeedsProtection);
            var loaded = CopyWithPlaintextSecrets(stored);
            if (migrateLegacySecrets)
            {
                WriteSettings(loaded);
            }

            return loaded;
        }
    }

    public void Save(NotificationSettings settings)
    {
        lock (_lock)
        {
            WriteSettings(settings);
        }
    }

    private NotificationSettings CopyWithPlaintextSecrets(NotificationSettings settings) => new()
    {
        Enabled = settings.Enabled,
        SlackEnabled = settings.SlackEnabled,
        SlackWebhookUrl = _secretProtector.Unprotect(settings.SlackWebhookUrl),
        TeamsEnabled = settings.TeamsEnabled,
        TeamsWebhookUrl = _secretProtector.Unprotect(settings.TeamsWebhookUrl),
        DoorayEnabled = settings.DoorayEnabled,
        DoorayChannelId = settings.DoorayChannelId,
        DoorayApiToken = _secretProtector.Unprotect(settings.DoorayApiToken),
        DiscordEnabled = settings.DiscordEnabled,
        DiscordWebhookUrl = _secretProtector.Unprotect(settings.DiscordWebhookUrl),
        KakaoWorkEnabled = settings.KakaoWorkEnabled,
        KakaoWorkWebhookUrl = _secretProtector.Unprotect(settings.KakaoWorkWebhookUrl),
        WebhookEnabled = settings.WebhookEnabled,
        WebhookUrl = _secretProtector.Unprotect(settings.WebhookUrl)
    };

    private void WriteSettings(NotificationSettings settings)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var stored = new NotificationSettings
        {
            Enabled = settings.Enabled,
            SlackEnabled = settings.SlackEnabled,
            SlackWebhookUrl = _secretProtector.Protect(settings.SlackWebhookUrl),
            TeamsEnabled = settings.TeamsEnabled,
            TeamsWebhookUrl = _secretProtector.Protect(settings.TeamsWebhookUrl),
            DoorayEnabled = settings.DoorayEnabled,
            DoorayChannelId = settings.DoorayChannelId,
            DoorayApiToken = _secretProtector.Protect(settings.DoorayApiToken),
            DiscordEnabled = settings.DiscordEnabled,
            DiscordWebhookUrl = _secretProtector.Protect(settings.DiscordWebhookUrl),
            KakaoWorkEnabled = settings.KakaoWorkEnabled,
            KakaoWorkWebhookUrl = _secretProtector.Protect(settings.KakaoWorkWebhookUrl),
            WebhookEnabled = settings.WebhookEnabled,
            WebhookUrl = _secretProtector.Protect(settings.WebhookUrl)
        };
        AtomicFileWriter.WriteAllText(_path, JsonSerializer.Serialize(stored, _options));
    }

    private static string ResolveDataDirectory(IConfiguration configuration)
    {
        var configured = configuration.GetValue<string>("Monitoring:DataDirectory");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return AppContext.BaseDirectory;
    }
}

public sealed class NotificationSettings
{
    public bool Enabled { get; set; } = false;
    public bool SlackEnabled { get; set; } = false;
    public string SlackWebhookUrl { get; set; } = string.Empty;
    public bool TeamsEnabled { get; set; } = false;
    public string TeamsWebhookUrl { get; set; } = string.Empty;
    public bool DoorayEnabled { get; set; } = false;
    public string DoorayChannelId { get; set; } = string.Empty;
    public string DoorayApiToken { get; set; } = string.Empty;
    public bool DiscordEnabled { get; set; } = false;
    public string DiscordWebhookUrl { get; set; } = string.Empty;
    public bool KakaoWorkEnabled { get; set; } = false;
    public string KakaoWorkWebhookUrl { get; set; } = string.Empty;
    public bool WebhookEnabled { get; set; } = false;
    public string WebhookUrl { get; set; } = string.Empty;
}
