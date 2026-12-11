using System.Text.Json;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class AlertNotificationSender(
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    NotificationSettingsRepository notificationSettingsRepository,
    ILogger<AlertNotificationSender> logger)
{
    public async Task SendAsync(AlertMessage message, CancellationToken ct)
    {
        var fallback = configuration.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings();
        var settings = notificationSettingsRepository.Load(fallback);
        var tasks = new List<Task> { SendDoorayAsync(message, settings, ct) };

        if (!settings.Enabled)
        {
            logger.LogInformation("Notification channels skipped (disabled). Sending configured Dooray channel independently.");
            await Task.WhenAll(tasks);
            return;
        }

        var notificationText = BuildNotificationText(message);
        var payload = JsonSerializer.Serialize(new { text = notificationText });
        var webhookCount = 0;

        if (settings.SlackEnabled && !string.IsNullOrWhiteSpace(settings.SlackWebhookUrl))
        {
            tasks.Add(SendWebhookAsync("Slack", settings.SlackWebhookUrl, payload, ct));
            webhookCount++;
        }

        if (settings.TeamsEnabled && !string.IsNullOrWhiteSpace(settings.TeamsWebhookUrl))
        {
            tasks.Add(SendWebhookAsync("Teams", settings.TeamsWebhookUrl, payload, ct));
            webhookCount++;
        }

        if (settings.DiscordEnabled && !string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl))
        {
            var discordPayload = JsonSerializer.Serialize(new { content = notificationText });
            tasks.Add(SendWebhookAsync("Discord", settings.DiscordWebhookUrl, discordPayload, ct));
            webhookCount++;
        }

        if (settings.KakaoWorkEnabled && !string.IsNullOrWhiteSpace(settings.KakaoWorkWebhookUrl))
        {
            tasks.Add(SendWebhookAsync("KakaoWork", settings.KakaoWorkWebhookUrl, payload, ct));
            webhookCount++;
        }

        if (settings.WebhookEnabled && !string.IsNullOrWhiteSpace(settings.WebhookUrl))
        {
            tasks.Add(SendWebhookAsync("Webhook", settings.WebhookUrl, payload, ct));
            webhookCount++;
        }

        if (webhookCount == 0)
        {
            logger.LogInformation("Notification channels skipped (no webhook endpoints configured).");
        }

        // Await every channel together so one endpoint failure cannot prevent other
        // configured endpoints from receiving the alert.
        await Task.WhenAll(tasks);
    }

    private async Task SendDoorayAsync(AlertMessage message, NotificationSettings settings, CancellationToken ct)
    {
        var enabled = settings.DoorayEnabled || configuration.GetValue("Monitoring:Dooray:Enabled", false);
        var channelId = string.IsNullOrWhiteSpace(settings.DoorayChannelId)
            ? configuration["Monitoring:Dooray:ChannelId"]
            : settings.DoorayChannelId;
        var apiToken = string.IsNullOrWhiteSpace(settings.DoorayApiToken)
            ? configuration["Monitoring:Dooray:ApiToken"]
            : settings.DoorayApiToken;

        if (!enabled || string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(apiToken))
        {
            logger.LogInformation("Dooray alert skipped (not configured).");
            return;
        }

        var url = $"https://api.gov-dooray.com/messenger/v1/channels/{channelId}/logs";
        var title = message.Type switch
        {
            AlertType.Recovery => "[Monitoring Recovery]",
            AlertType.Anomaly => "[Monitoring Anomaly]",
            _ => "[Monitoring Alert]"
        };
        var text = $"{title}\n" +
                   $"Host: {message.Hostname}\n" +
                   $"IP: {message.Ip}\n" +
                   $"OS: {message.Os}\n" +
                   $"Metric: {message.Metric}\n" +
                   $"Value: {message.Value:0.0}%\n" +
                   $"Threshold: {message.Threshold:0.0}%\n" +
                   $"Time(UTC): {message.TimestampUtc:yyyy-MM-dd HH:mm:ss}\n" +
                   $"AlertReason: {message.Message}";
        var payload = JsonSerializer.Serialize(new { text });

        var client = httpClientFactory.CreateClient(nameof(AlertWorker));
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation("Authorization", $"dooray-api {apiToken}");
        request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        logger.LogInformation("Dooray alert sent.");
    }

    private async Task SendWebhookAsync(string channelName, string url, string payload, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(nameof(AlertWorker));
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
        };
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        logger.LogInformation("{Channel} alert sent.", channelName);
    }

    private static string BuildNotificationText(AlertMessage message) =>
        $"[{message.Type}] {message.Hostname}\n" +
        $"IP: {message.Ip}\n" +
        $"OS: {message.Os}\n" +
        $"Metric: {message.Metric}\n" +
        $"Value: {message.Value:0.0}%\n" +
        $"Threshold: {message.Threshold:0.0}%\n" +
        $"Time(UTC): {message.TimestampUtc:yyyy-MM-dd HH:mm:ss}\n" +
        $"Message: {message.Message}";
}
