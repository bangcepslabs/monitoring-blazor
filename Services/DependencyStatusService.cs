using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public sealed class DependencyStatusService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    RuntimeSettingsRepository runtimeSettingsRepository,
    EmailSettingsRepository emailSettingsRepository,
    NotificationSettingsRepository notificationSettingsRepository,
    SqlTargetSettingsRepository sqlTargetSettingsRepository,
    ILogger<DependencyStatusService> logger)
{
    public async Task<List<DependencyStatusEntry>> GetStatusesAsync(CancellationToken ct = default)
    {
        var databaseCheck = CheckDatabaseAsync(ct);
        var ollamaCheck = CheckOllamaAsync(ct);
        await Task.WhenAll(databaseCheck, ollamaCheck);

        var items = new List<DependencyStatusEntry>
        {
            await databaseCheck,
            await ollamaCheck,
            CheckEmailSettings(),
            CheckNotificationSettings(),
            CheckPaths(),
            CheckSqlTargets()
        };

        return items;
    }

    private async Task<DependencyStatusEntry> CheckDatabaseAsync(CancellationToken ct)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var canConnect = await db.Database.CanConnectAsync(ct);
            return new DependencyStatusEntry("Database", canConnect ? "Healthy" : "Unavailable", canConnect ? "Connected to MonitoringDb." : "Cannot connect to MonitoringDb.", canConnect);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Database dependency check failed ({ErrorType}).", ex.GetType().Name);
            return new DependencyStatusEntry("Database", "Error", "Database check failed.", false);
        }
    }

    private async Task<DependencyStatusEntry> CheckOllamaAsync(CancellationToken ct)
    {
        try
        {
            var fallback = configuration.GetSection("Monitoring:Ollama").Get<OllamaRuntimeSettings>() ?? new OllamaRuntimeSettings();
            var settings = runtimeSettingsRepository.LoadOllama(fallback);
            if (!settings.Enabled)
            {
                return new DependencyStatusEntry("Ollama", "Disabled", "Ollama is disabled.", true);
            }

            if (string.IsNullOrWhiteSpace(settings.BaseUrl))
            {
                return new DependencyStatusEntry("Ollama", "Needs attention", "No Ollama base URL configured.", false);
            }

            if (OllamaRuntimeSettingsValidation.Validate(settings) is not null)
            {
                return new DependencyStatusEntry("Ollama", "Needs attention", "Ollama settings are invalid.", false);
            }

            var client = httpClientFactory.CreateClient();
            client.BaseAddress = OllamaRuntimeSettingsValidation.CreateBaseUri(settings.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(5);
            using var response = await client.GetAsync("api/tags", HttpCompletionOption.ResponseHeadersRead, ct);
            return new DependencyStatusEntry("Ollama", response.IsSuccessStatusCode ? "Healthy" : "Unavailable", $"HTTP {(int)response.StatusCode}", response.IsSuccessStatusCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Ollama dependency check failed ({ErrorType}).", ex.GetType().Name);
            return new DependencyStatusEntry("Ollama", "Error", "Ollama connection check failed.", false);
        }
    }

    private DependencyStatusEntry CheckEmailSettings()
    {
        var fallback = configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
        var emailSettings = emailSettingsRepository.Load(fallback);
        var configured = emailSettings.Enabled && !string.IsNullOrWhiteSpace(emailSettings.SmtpHost) && !string.IsNullOrWhiteSpace(emailSettings.FromAddress);
        return new DependencyStatusEntry("SMTP", configured ? "Configured" : "Needs attention", configured ? "Email/SMTP settings are complete." : "Email/SMTP settings are incomplete.", configured);
    }

    private DependencyStatusEntry CheckNotificationSettings()
    {
        var fallback = configuration.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings();
        var settings = notificationSettingsRepository.Load(fallback);
        var configured = settings.Enabled &&
                         ((settings.SlackEnabled && !string.IsNullOrWhiteSpace(settings.SlackWebhookUrl)) ||
                          (settings.TeamsEnabled && !string.IsNullOrWhiteSpace(settings.TeamsWebhookUrl)) ||
                          (settings.DoorayEnabled && !string.IsNullOrWhiteSpace(settings.DoorayChannelId) && !string.IsNullOrWhiteSpace(settings.DoorayApiToken)) ||
                          (settings.DiscordEnabled && !string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl)) ||
                          (settings.KakaoWorkEnabled && !string.IsNullOrWhiteSpace(settings.KakaoWorkWebhookUrl)) ||
                          (settings.WebhookEnabled && !string.IsNullOrWhiteSpace(settings.WebhookUrl)));

        var activeChannels = new List<string>();
        if (settings.SlackEnabled && !string.IsNullOrWhiteSpace(settings.SlackWebhookUrl))
        {
            activeChannels.Add("Slack");
        }

        if (settings.TeamsEnabled && !string.IsNullOrWhiteSpace(settings.TeamsWebhookUrl))
        {
            activeChannels.Add("Teams");
        }

        if (settings.DoorayEnabled && !string.IsNullOrWhiteSpace(settings.DoorayChannelId) && !string.IsNullOrWhiteSpace(settings.DoorayApiToken))
        {
            activeChannels.Add("Dooray");
        }

        if (settings.DiscordEnabled && !string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl))
        {
            activeChannels.Add("Discord");
        }

        if (settings.KakaoWorkEnabled && !string.IsNullOrWhiteSpace(settings.KakaoWorkWebhookUrl))
        {
            activeChannels.Add("Kakao Work");
        }

        if (settings.WebhookEnabled && !string.IsNullOrWhiteSpace(settings.WebhookUrl))
        {
            activeChannels.Add("Webhook");
        }

        return new DependencyStatusEntry(
            "Notifications",
            configured ? "Configured" : "Needs attention",
            configured ? string.Join(", ", activeChannels) : "Enable at least one notification channel.",
            configured);
    }

    private DependencyStatusEntry CheckPaths()
    {
        var fallback = configuration.GetSection("Monitoring:LogExport").Get<LogExportRuntimeSettings>() ?? new LogExportRuntimeSettings();
        var settings = runtimeSettingsRepository.LoadLogExport(fallback);
        if (!settings.Enabled)
        {
            return new DependencyStatusEntry("Paths", "Disabled", "Log export is disabled.", true);
        }

        var logFolder = settings.LogFolder;
        var outputFolder = settings.OutputFolder;
        var logFolderExists = Directory.Exists(logFolder);
        var outputFolderExists = Directory.Exists(outputFolder);
        var ok = logFolderExists && outputFolderExists;
        var details = ok
            ? "Log and output folders are available."
            : "Log or output folder is unavailable.";
        return new DependencyStatusEntry("Paths", ok ? "Ready" : "Missing", details, ok);
    }

    private DependencyStatusEntry CheckSqlTargets()
    {
        var targets = sqlTargetSettingsRepository.LoadAll().Count;
        return new DependencyStatusEntry("SQL Targets", targets > 0 ? "Configured" : "Missing", targets > 0 ? $"{targets} target(s) configured." : "No SQL target entries configured.", targets > 0);
    }
}

public sealed record DependencyStatusEntry(string Name, string Status, string Details, bool Healthy);
