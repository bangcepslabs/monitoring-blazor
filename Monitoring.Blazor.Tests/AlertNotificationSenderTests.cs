using System.Net;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertNotificationSenderTests
{
    [Fact]
    public void GetConfiguredChannels_ReturnsOnlyEnabledChannelsWithEndpoints()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-alert-channel-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:DataDirectory"] = directory,
                    ["Monitoring:Dooray:Enabled"] = "true",
                    ["Monitoring:Dooray:ChannelId"] = "channel-id",
                    ["Monitoring:Dooray:ApiToken"] = "token"
                })
                .Build();
            var repository = new NotificationSettingsRepository(
                configuration,
                new SettingsSecretProtector(new EphemeralDataProtectionProvider()));
            repository.Save(new NotificationSettings
            {
                Enabled = true,
                SlackEnabled = true,
                SlackWebhookUrl = "https://hooks.example.test/slack",
                TeamsEnabled = true,
                TeamsWebhookUrl = string.Empty,
                WebhookEnabled = false,
                WebhookUrl = "https://hooks.example.test/disabled"
            });
            var sender = new AlertNotificationSender(
                configuration,
                new SingleClientFactory(new HttpClient(new RecordingHandler(_ => HttpStatusCode.OK))),
                repository,
                NullLogger<AlertNotificationSender>.Instance);

            Assert.Equal(["Dooray", "Slack"], sender.GetConfiguredChannels());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SendAsync_WhenDoorayFails_StillAttemptsEnabledWebhookChannels()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-alert-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:DataDirectory"] = directory
                })
                .Build();
            var settingsRepository = new NotificationSettingsRepository(
                configuration,
                new SettingsSecretProtector(new EphemeralDataProtectionProvider()));
            settingsRepository.Save(new NotificationSettings
            {
                Enabled = true,
                DoorayEnabled = true,
                DoorayChannelId = "channel-id",
                DoorayApiToken = "token",
                SlackEnabled = true,
                SlackWebhookUrl = "https://hooks.example.test/slack"
            });

            var handler = new RecordingHandler(request =>
                request.RequestUri!.Host == "api.gov-dooray.com"
                    ? HttpStatusCode.InternalServerError
                    : HttpStatusCode.OK);
            var sender = new AlertNotificationSender(
                configuration,
                new SingleClientFactory(new HttpClient(handler)),
                settingsRepository,
                NullLogger<AlertNotificationSender>.Instance);

            await Assert.ThrowsAsync<HttpRequestException>(() => sender.SendAsync(CreateMessage(), CancellationToken.None));

            Assert.Equal(2, handler.Requests.Count);
            Assert.Contains(handler.Requests, request => request.Host == "api.gov-dooray.com");
            Assert.Contains(handler.Requests, request => request.Host == "hooks.example.test");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SendChannelAsync_DoesNotBufferUnusedResponseBody()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-alert-response-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:DataDirectory"] = directory
                })
                .Build();
            var settingsRepository = new NotificationSettingsRepository(
                configuration,
                new SettingsSecretProtector(new EphemeralDataProtectionProvider()));
            settingsRepository.Save(new NotificationSettings
            {
                Enabled = true,
                SlackEnabled = true,
                SlackWebhookUrl = "https://hooks.example.test/slack"
            });

            var content = new TrackingContent();
            var sender = new AlertNotificationSender(
                configuration,
                new SingleClientFactory(new HttpClient(new ResponseContentHandler(content))),
                settingsRepository,
                NullLogger<AlertNotificationSender>.Instance);

            await sender.SendChannelAsync(CreateMessage(), "Slack", CancellationToken.None);

            Assert.False(content.WasSerialized);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static AlertMessage CreateMessage() => new(
        "host-1", "127.0.0.1", "Windows", "CPU", 95, 80,
        "CPU threshold exceeded", AlertType.Threshold, DateTime.UtcNow);

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpStatusCode> status) : HttpMessageHandler
    {
        public ConcurrentBag<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(status(request)));
        }
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class ResponseContentHandler(HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    private sealed class TrackingContent : HttpContent
    {
        public bool WasSerialized { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            WasSerialized = true;
            return Task.CompletedTask;
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 1024 * 1024 * 100;
            return true;
        }
    }
}
