using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringHealthEndpointTests
{
    [Fact]
    public async Task Ready_Returns503WhenEmailLinksAreEnabledWithoutProductionOrigin()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            publicBaseUrl: null,
            emailLinksEnabled: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertMinimalPublicReadiness(body.RootElement, "not_ready");
    }

    [Fact]
    public async Task Ready_Returns200WhenEmailLinksHaveAProductionHttpsOrigin()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            "https://monitor.example.com",
            emailLinksEnabled: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertMinimalPublicReadiness(body.RootElement, "ready");
    }

    [Fact]
    public async Task Ready_Returns503WhenSnapshotPersistenceHasAnUnresolvedFailure()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            "https://monitor.example.com",
            emailLinksEnabled: false,
            snapshotPersistenceFailed: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertMinimalPublicReadiness(body.RootElement, "not_ready");
    }

    [Fact]
    public async Task Ready_Returns503WhenSnapshotSpoolIsUnavailable()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            "https://monitor.example.com",
            emailLinksEnabled: false,
            snapshotQueueFailed: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertMinimalPublicReadiness(body.RootElement, "not_ready");
    }

    [Fact]
    public async Task Ready_Returns503WhenServerMonitorHasAnUnresolvedFailure()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            "https://monitor.example.com",
            emailLinksEnabled: false,
            serverMonitorFailed: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertMinimalPublicReadiness(body.RootElement, "not_ready");
    }

    [Fact]
    public async Task Ready_DoesNotRequireOriginWhenEmailLinksAreDisabled()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            publicBaseUrl: null,
            emailLinksEnabled: false);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertMinimalPublicReadiness(body.RootElement, "ready");
    }

    [Fact]
    public async Task Ready_AllowsDevelopmentHostFallbackForEmailLinks()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Development",
            publicBaseUrl: null,
            emailLinksEnabled: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertMinimalPublicReadiness(body.RootElement, "ready");
    }

    [Fact]
    public async Task Ready_ReturnsDiagnosticsToAdministrator()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            "https://monitor.example.com",
            emailLinksEnabled: true,
            administrator: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ready", body.RootElement.GetProperty("status").GetString());
        Assert.True(body.RootElement.GetProperty("emailLinksEnabled").GetBoolean());
        Assert.True(body.RootElement.GetProperty("emailLinkOriginReady").GetBoolean());
        Assert.True(body.RootElement.GetProperty("workers").GetProperty("snapshotPersistenceReady").GetBoolean());
        Assert.Equal(Environment.ProcessId, body.RootElement.GetProperty("processId").GetInt32());
        Assert.True(body.RootElement.GetProperty("processStartedUtc").GetDateTimeOffset() <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Ready_ReportsSnapshotPersistenceFailureToAdministrator()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            "https://monitor.example.com",
            emailLinksEnabled: false,
            administrator: true,
            snapshotPersistenceFailed: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(body.RootElement.GetProperty("workers").GetProperty("snapshotPersistenceReady").GetBoolean());
    }

    [Fact]
    public async Task Ready_ReportsSnapshotSpoolFailureToAdministrator()
    {
        await using var server = await ReadinessServer.StartAsync(
            "Production",
            "https://monitor.example.com",
            emailLinksEnabled: false,
            administrator: true,
            snapshotQueueFailed: true);

        using var response = await server.Client.GetAsync("/health/ready");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(body.RootElement.GetProperty("workers").GetProperty("snapshotQueueReady").GetBoolean());
    }

    private static void AssertMinimalPublicReadiness(JsonElement body, string expectedStatus)
    {
        Assert.Equal(expectedStatus, body.GetProperty("status").GetString());
        Assert.Equal("status", Assert.Single(body.EnumerateObject()).Name);
    }

    private sealed class ReadinessServer(WebApplication app, HttpClient client, string dataDirectory) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public static async Task<ReadinessServer> StartAsync(
            string environmentName,
            string? publicBaseUrl,
            bool emailLinksEnabled,
            bool administrator = false,
            bool snapshotPersistenceFailed = false,
            bool snapshotQueueFailed = false,
            bool serverMonitorFailed = false)
        {
            var dataDirectory = Path.Combine(Path.GetTempPath(), $"opseye-health-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dataDirectory);
            var appBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = environmentName,
                ContentRootPath = dataDirectory
            });
            appBuilder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            appBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = Path.Combine(dataDirectory, "data"),
                ["Monitoring:Ingest:ApiKey"] = "test-agent-key",
                ["Monitoring:PublicBaseUrl"] = publicBaseUrl,
                ["Monitoring:Email:Enabled"] = "false"
            });
            appBuilder.Services.AddDbContextFactory<MonitoringDbContext>(options =>
                options.UseInMemoryDatabase($"health-{Guid.NewGuid():N}"));
            appBuilder.Services.AddSingleton<AlertDispatcher>();
            appBuilder.Services.AddSingleton<AlertSuppressor>();
            appBuilder.Services.AddSingleton<AlertSettingsRepository>();
            appBuilder.Services.AddSingleton<AlertEvaluator>();
            var snapshotQueue = snapshotQueueFailed
                ? MonitoringSnapshotQueueTestFactory.CreateFailing()
                : MonitoringSnapshotQueueTestFactory.Create();
            if (snapshotQueueFailed)
            {
                await snapshotQueue.EnqueueAsync(new Monitoring.Blazor.Models.MonitoringInfo { Hostname = "health-test" }, DateTime.UtcNow);
            }
            appBuilder.Services.AddSingleton(snapshotQueue);
            appBuilder.Services.AddSingleton<MonitorStateService>();

            var emailSettingsRepository = new EmailSettingsRepository(
                appBuilder.Configuration,
                new SettingsSecretProtector(new EphemeralDataProtectionProvider()));
            emailSettingsRepository.Save(new EmailSettings
            {
                Enabled = emailLinksEnabled,
                VerificationEnabled = emailLinksEnabled
            });
            appBuilder.Services.AddSingleton(emailSettingsRepository);

            var monitoringHealth = new MonitoringHealthState();
            monitoringHealth.MarkSuccess("server-monitor");
            if (serverMonitorFailed)
            {
                monitoringHealth.MarkFailure("server-monitor", new InvalidOperationException("server info collection failed"));
            }
            if (snapshotPersistenceFailed)
            {
                monitoringHealth.MarkFailure("snapshot-persistence", new InvalidOperationException("snapshot write failed"));
            }
            appBuilder.Services.AddSingleton(monitoringHealth);
            var databaseHealth = new DatabaseInitializationHealthState();
            databaseHealth.MarkSucceeded();
            appBuilder.Services.AddSingleton(databaseHealth);

            var app = appBuilder.Build();
            if (administrator)
            {
                app.Use((context, next) =>
                {
                    context.User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.Role, "Admin")],
                        authenticationType: "test"));
                    return next();
                });
            }
            app.MapMonitoringHealthEndpoints();
            await app.StartAsync();

            var server = app.Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new ReadinessServer(app, new HttpClient { BaseAddress = new Uri(address) }, dataDirectory);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
            if (Directory.Exists(dataDirectory))
            {
                Directory.Delete(dataDirectory, recursive: true);
            }
        }
    }
}
