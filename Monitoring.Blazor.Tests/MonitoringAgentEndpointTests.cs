using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringAgentEndpointTests
{
    private const int MaxPayloadBytes = 64 * 1024;

    [Fact]
    public async Task ClientMessage_AcceptsValidMonitoringPayloadWithinLimit()
    {
        var app = CreateApp(out var state);
        try
        {
            var endpoint = GetClientMessageEndpoint(app);
            var context = CreateRequestContext(app, CreateValidMonitoringPayload("node-1", "10.0.0.1"));

            await endpoint.RequestDelegate!(context);

            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
            var host = Assert.Single(state.GetSnapshot(TimeSpan.FromMinutes(1)));
            Assert.Equal("node-1", host.Info.Hostname);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task ClientMessage_RejectsOversizedPayload()
    {
        var app = CreateApp(out var state);
        try
        {
            var endpoint = GetClientMessageEndpoint(app);
            var context = CreateRequestContext(app, new byte[MaxPayloadBytes + 1]);

            await endpoint.RequestDelegate!(context);

            Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
            Assert.Empty(state.GetSnapshot(TimeSpan.FromMinutes(1)));
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task ClientMessage_RejectsOversizedPayloadWhenLengthIsUnknown()
    {
        var app = CreateApp(out _);
        try
        {
            var endpoint = GetClientMessageEndpoint(app);
            var context = CreateRequestContext(app, new byte[MaxPayloadBytes + 1]);
            context.Request.ContentLength = null;

            await endpoint.RequestDelegate!(context);

            Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task ClientMessage_ReturnsBadRequestForMalformedJson()
    {
        var app = CreateApp(out _);
        try
        {
            var endpoint = GetClientMessageEndpoint(app);
            var context = CreateRequestContext(app, "not-json");

            await endpoint.RequestDelegate!(context);

            Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task ClientMessage_ReturnsServiceUnavailableWhenHostCapacityIsReached()
    {
        var app = CreateApp(out _, maxHostCount: 1);
        try
        {
            var endpoint = GetClientMessageEndpoint(app);
            var firstContext = CreateRequestContext(app, CreateValidMonitoringPayload("node-1"));
            await endpoint.RequestDelegate!(firstContext);

            var rejectedContext = CreateRequestContext(app, CreateValidMonitoringPayload("node-2"));
            await endpoint.RequestDelegate!(rejectedContext);

            Assert.Equal(StatusCodes.Status200OK, firstContext.Response.StatusCode);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, rejectedContext.Response.StatusCode);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task ClientMessage_ReturnsServiceUnavailableWhenDurableSnapshotQueueFails()
    {
        var app = CreateApp(out _, snapshotQueue: MonitoringSnapshotQueueTestFactory.CreateFailing());
        try
        {
            var endpoint = GetClientMessageEndpoint(app);
            var context = CreateRequestContext(app, CreateValidMonitoringPayload("node-1"));

            await endpoint.RequestDelegate!(context);

            Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    private static WebApplication CreateApp(
        out MonitorStateService state,
        int maxHostCount = MonitorStateService.MaxHostCount,
        MonitoringSnapshotQueue? snapshotQueue = null)
    {
        var configuration = new ConfigurationBuilder().Build();
        var settingsPath = Path.Combine(Path.GetTempPath(), $"opseye-agent-{Guid.NewGuid():N}");
        var settingsRepository = new AlertSettingsRepository(new TestHostEnvironment(settingsPath));
        var evaluator = new AlertEvaluator(
            configuration,
            new AlertDispatcher(NullLogger<AlertDispatcher>.Instance),
            new AlertSuppressor(dbFactory: null!),
            settingsRepository,
            NullLogger<AlertEvaluator>.Instance);
        state = maxHostCount == MonitorStateService.MaxHostCount
            ? new MonitorStateService(evaluator, snapshotQueue ?? MonitoringSnapshotQueueTestFactory.Create())
            : new MonitorStateService(
                evaluator,
                snapshotQueue ?? MonitoringSnapshotQueueTestFactory.Create(),
                maxHostCount,
                MonitorStateService.HostRetention,
                () => DateTime.UtcNow);

        var builder = WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(state);
        var app = builder.Build();
        app.MapMonitoringAgentEndpoints();
        return app;
    }

    private static RouteEndpoint GetClientMessageEndpoint(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(endpoint => endpoint.RoutePattern.RawText == "/api/monitor/client-message");

    private static string CreateValidMonitoringPayload(string hostname, string ip = "unknown") =>
        System.Text.Json.JsonSerializer.Serialize(new MonitoringInfo
        {
            Hostname = hostname,
            Ip = ip,
            Dynamic = new DynamicInfo { CpuInfo = new CpuInfo { Processor = 1 } }
        });

    private static DefaultHttpContext CreateRequestContext(WebApplication app, string body) =>
        CreateRequestContext(app, System.Text.Encoding.UTF8.GetBytes(body));

    private static DefaultHttpContext CreateRequestContext(WebApplication app, byte[] body) => new()
    {
        RequestServices = app.Services,
        Request = { Method = "POST", Body = new MemoryStream(body), ContentLength = body.Length },
        Response = { Body = new MemoryStream() }
    };

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "OpsEye.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
