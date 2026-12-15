using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ApiRequestBodyLimitTests
{
    [Fact]
    public async Task SettingsAndAlertMutationEndpoints_UseNarrowBodyLimits()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddDbContextFactory<MonitoringDbContext>(options =>
            options.UseInMemoryDatabase($"request-limits-{Guid.NewGuid():N}"));
        builder.Services.AddSingleton<AlertSuppressor>();
        builder.Services.AddSingleton<AlertSettingsRepository>();
        builder.Services.AddSingleton<EmailSettingsRepository>();
        builder.Services.AddSingleton<NotificationSettingsRepository>();
        builder.Services.AddSingleton<AuditLogService>();
        builder.Services.AddSingleton<RuntimeSettingsRepository>();
        builder.Services.AddSingleton<SecuritySettingsRepository>();
        builder.Services.AddSingleton<OllamaClient>();
        await using var app = builder.Build();
        app.MapAlertEndpoints();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        foreach (var path in new[]
        {
            "/api/alerts/mute",
            "/api/alerts/ack",
            "/api/alerts/unmute"
        })
        {
            AssertBodyLimit(endpoints, path, ApiRequestBodyLimits.SmallJsonMaxBytes);
        }

        foreach (var path in new[]
        {
            "/api/alerts/settings",
            "/api/email/settings",
            "/api/notification/settings",
            "/api/runtime/ollama",
            "/api/runtime/log-export",
            "/api/runtime/log-import",
            "/api/runtime/log-analysis-rules",
            "/api/security/settings"
        })
        {
            AssertBodyLimit(endpoints, path, ApiRequestBodyLimits.SettingsMaxBytes);
        }

        foreach (var path in new[]
        {
            "/api/alerts/history",
            "/api/alerts/settings",
            "/api/email/settings",
            "/api/runtime/ollama"
        })
        {
            AssertBodyLimit(endpoints, path, expectedLimit: null, method: "GET");
        }
    }

    private static void AssertBodyLimit(
        IReadOnlyCollection<RouteEndpoint> endpoints,
        string path,
        long? expectedLimit,
        string method = "POST")
    {
        var endpoint = Assert.Single(endpoints, candidate =>
            candidate.RoutePattern.RawText == path &&
            candidate.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(method) == true);
        Assert.Equal(expectedLimit, endpoint.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize);
    }
}
