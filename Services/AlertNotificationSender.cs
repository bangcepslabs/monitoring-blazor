using System.Text.Json;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public interface IAlertNotificationSender
{
    IReadOnlyList<string> GetConfiguredChannels();
    Task SendChannelAsync(AlertMessage message, string channel, CancellationToken ct);
}

public sealed class AlertNotificationSender(
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    NotificationSettingsRepository notificationSettingsRepository,
    ILogger<AlertNotificationSender> logger) : IAlertNotificationSender
{
    public IReadOnlyList<string> GetConfiguredChannels()
    {
        var fallback = configuration.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings();
        var settings = notificationSettingsRepository.Load(fallback);
        var channels = new List<string>();

        var doorayEnabled = settings.DoorayEnabled || configuration.GetValue("Monitoring:Dooray:Enabled", false);
        var doorayChannelId = string.IsNullOrWhiteSpace(settings.DoorayChannelId)
            ? configuration["Monitoring:Dooray:ChannelId"] : settings.DoorayChannelId;
        var doorayToken = string.IsNullOrWhiteSpace(settings.DoorayApiToken)
            ? configuration["Monitoring:Dooray:ApiToken"] : settings.DoorayApiToken;
        if (doorayEnabled && !string.IsNullOrWhiteSpace(doorayChannelId) && !string.IsNullOrWhiteSpace(doorayToken))
            channels.Add("Dooray");

        if (!settings.Enabled) return channels;
        if (settings.SlackEnabled && !string.IsNullOrWhiteSpace(settings.SlackWebhookUrl)) channels.Add("Slack");
        if (settings.TeamsEnabled && !string.IsNullOrWhiteSpace(settings.TeamsWebhookUrl)) channels.Add("Teams");
        if (settings.DiscordEnabled && !string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl)) channels.Add("Discord");
        if (settings.KakaoWorkEnabled && !string.IsNullOrWhiteSpace(settings.KakaoWorkWebhookUrl)) channels.Add("KakaoWork");
        if (settings.WebhookEnabled && !string.IsNullOrWhiteSpace(settings.WebhookUrl)) channels.Add("Webhook");
        return channels;
    }

    public async Task SendAsync(AlertMessage message, CancellationToken ct)
    {
        var tasks = GetConfiguredChannels().Select(channel => SendChannelAsync(message, channel, ct));
        await Task.WhenAll(tasks);
    }

    public async Task SendChannelAsync(AlertMessage message, string channel, CancellationToken ct)
    {
        var fallback = configuration.GetSection("Monitoring:Notifications").Get<NotificationSettings>() ?? new NotificationSettings();
        var settings = notificationSettingsRepository.Load(fallback);
        if (channel.Equals("Dooray", StringComparison.OrdinalIgnoreCase))
        {
            await SendDoorayAsync(message, settings, ct);
            return;
        }

        if (!settings.Enabled) throw new InvalidOperationException("Notification channels are disabled.");
        var text = BuildNotificationText(message);
        var payload = channel.Equals("Discord", StringComparison.OrdinalIgnoreCase)
            ? JsonSerializer.Serialize(new { content = text })
            : JsonSerializer.Serialize(new { text });
        var endpoint = channel.ToUpperInvariant() switch
        {
            "SLACK" when settings.SlackEnabled => settings.SlackWebhookUrl,
            "TEAMS" when settings.TeamsEnabled => settings.TeamsWebhookUrl,
            "DISCORD" when settings.DiscordEnabled => settings.DiscordWebhookUrl,
            "KAKAOWORK" when settings.KakaoWorkEnabled => settings.KakaoWorkWebhookUrl,
            "WEBHOOK" when settings.WebhookEnabled => settings.WebhookUrl,
            _ => null
        };
        if (string.IsNullOrWhiteSpace(endpoint)) throw new InvalidOperationException($"Notification channel {channel} is not configured.");
        await SendWebhookAsync(channel, endpoint, payload, message.PersistenceId, ct);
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
        request.Headers.TryAddWithoutValidation("Idempotency-Key", $"{message.PersistenceId}:Dooray");
        request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        logger.LogInformation("Dooray alert sent.");
    }

    private async Task SendWebhookAsync(string channelName, string url, string payload, Guid alertId, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(nameof(AlertWorker));
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", $"{alertId}:{channelName}");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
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
