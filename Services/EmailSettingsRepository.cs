using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class EmailSettingsRepository
{
    private readonly string _path;
    private readonly SettingsSecretProtector _secretProtector;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    private readonly object _lock = new();

    public EmailSettingsRepository(IConfiguration configuration, SettingsSecretProtector secretProtector)
    {
        _path = Path.Combine(ResolveDataDirectory(configuration), "email-settings.json");
        _secretProtector = secretProtector;
    }

    public EmailSettings Load(EmailSettings fallback)
    {
        lock (_lock)
        {
            if (!File.Exists(_path))
            {
                return fallback;
            }

            var json = File.ReadAllText(_path);
            var stored = JsonSerializer.Deserialize<EmailSettings>(json, _options);
            if (stored is null)
            {
                return fallback;
            }

            var migrateLegacySecret = _secretProtector.NeedsProtection(stored.SmtpPassword);
            stored.SmtpPassword = _secretProtector.UnprotectNullable(stored.SmtpPassword);
            if (migrateLegacySecret)
            {
                WriteSettings(stored);
            }

            return stored;
        }
    }

    public void Save(EmailSettings settings)
    {
        lock (_lock)
        {
            WriteSettings(settings);
        }
    }

    private void WriteSettings(EmailSettings settings)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var stored = new EmailSettings
        {
            Enabled = settings.Enabled,
            VerificationEnabled = settings.VerificationEnabled,
            PasswordResetEnabled = settings.PasswordResetEnabled,
            SmtpHost = settings.SmtpHost,
            SmtpPort = settings.SmtpPort,
            EnableSsl = settings.EnableSsl,
            UseDefaultCredentials = settings.UseDefaultCredentials,
            SmtpUsername = settings.SmtpUsername,
            SmtpPassword = _secretProtector.ProtectNullable(settings.SmtpPassword),
            FromAddress = settings.FromAddress,
            FromName = settings.FromName,
            VerificationSubject = settings.VerificationSubject
        };
        File.WriteAllText(_path, JsonSerializer.Serialize(stored, _options));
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
