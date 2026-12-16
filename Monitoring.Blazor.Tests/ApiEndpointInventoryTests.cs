using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ApiEndpointInventoryTests
{
    private static readonly string[] ExpectedApiRoutes =
    [
        "GET /api/admin/data-health",
        "GET /api/admin/metrics",
        "POST /api/admin/data-health/cleanup",
        "GET /api/alerts/history",
        "GET /api/alerts/suppressions",
        "POST /api/alerts/mute",
        "POST /api/alerts/ack",
        "POST /api/alerts/unmute",
        "GET /api/alerts/settings",
        "POST /api/alerts/settings",
        "GET /api/email/settings",
        "POST /api/email/settings",
        "GET /api/notification/settings",
        "POST /api/notification/settings",
        "GET /api/runtime/ollama",
        "GET /api/runtime/ollama/status",
        "POST /api/runtime/ollama",
        "GET /api/runtime/log-export",
        "POST /api/runtime/log-export",
        "GET /api/runtime/log-import",
        "POST /api/runtime/log-import",
        "GET /api/runtime/log-analysis-rules",
        "POST /api/runtime/log-analysis-rules",
        "GET /api/security/settings",
        "POST /api/security/settings",
        "GET /api/settings/backup",
        "POST /api/settings/restore",
        "GET /api/settings/backups",
        "GET /api/reports/dashboard",
        "GET /api/sql/slow-queries",
        "GET /api/sql/blocking-queries",
        "GET /api/sql/top-io-queries",
        "POST /api/monitor/parse-logs",
        "POST /api/log-export/run",
        "POST /api/log-import/run",
        "GET /api/monitor/history",
        "GET /api/logs/top-ip-access",
        "GET /api/log-parser/workspaces/{workspaceId}/export",
        "GET /api/monitor/all",
        "POST /api/monitor/client-message",
        "POST /api/monitor/trigger-refresh",
        "POST /api/ollama/analyze",
        "POST /api/ollama/analyze-async",
        "POST /api/ollama/stream",
        "GET /api/ollama/latest",
        "GET /api/ollama/history",
        "GET /api/events/timeline",
        "GET /api/dependencies/status"
    ];

    private static readonly string[] ExpectedAdminRoutes =
    [
        "GET /api/admin/data-health",
        "GET /api/admin/metrics",
        "POST /api/admin/data-health/cleanup",
        "POST /api/alerts/mute",
        "POST /api/alerts/ack",
        "POST /api/alerts/unmute",
        "GET /api/alerts/settings",
        "POST /api/alerts/settings",
        "GET /api/email/settings",
        "POST /api/email/settings",
        "GET /api/notification/settings",
        "POST /api/notification/settings",
        "GET /api/runtime/ollama",
        "GET /api/runtime/ollama/status",
        "POST /api/runtime/ollama",
        "GET /api/runtime/log-export",
        "POST /api/runtime/log-export",
        "GET /api/runtime/log-import",
        "POST /api/runtime/log-import",
        "GET /api/runtime/log-analysis-rules",
        "POST /api/runtime/log-analysis-rules",
        "GET /api/security/settings",
        "POST /api/security/settings",
        "GET /api/settings/backup",
        "POST /api/settings/restore",
        "GET /api/settings/backups",
        "GET /api/reports/dashboard",
        "GET /api/sql/slow-queries",
        "GET /api/sql/blocking-queries",
        "GET /api/sql/top-io-queries",
        "POST /api/log-export/run",
        "POST /api/log-import/run"
    ];

    [Fact]
    public async Task MappedApiRoutes_HaveReviewedInventoryAndAccessClassification()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        builder.Services.AddDbContextFactory<MonitoringDbContext>(options => options.UseInMemoryDatabase("api-route-inventory"));
        builder.Services.AddSingleton<ApiMetricsState>();
        builder.Services.AddSingleton<MonitorStateService>();
        builder.Services.AddSingleton<ServerCatalogRepository>();
        builder.Services.AddSingleton<AlertSuppressor>();
        builder.Services.AddSingleton<AlertSettingsRepository>();
        builder.Services.AddSingleton<EmailSettingsRepository>();
        builder.Services.AddSingleton<NotificationSettingsRepository>();
        builder.Services.AddSingleton<RuntimeSettingsRepository>();
        builder.Services.AddSingleton<SecuritySettingsRepository>();
        builder.Services.AddSingleton<AuditLogService>();
        builder.Services.AddSingleton<OllamaClient>();
        builder.Services.AddSingleton<OllamaAnalysisQueue>();
        builder.Services.AddSingleton<OllamaAnalysisStore>();
        builder.Services.AddSingleton<SettingsBackupArchiveService>();
        builder.Services.AddSingleton<SettingsBackupService>();
        builder.Services.AddSingleton<SlowQueryService>();
        builder.Services.AddSingleton<EventTimelineService>();
        builder.Services.AddSingleton<DependencyStatusService>();
        builder.Services.AddSingleton<IisLogWorkspaceStore>();
        await using var app = builder.Build();
        app.MapAdminMonitoringEndpoints();
        app.MapMonitoringAgentEndpoints();
        app.MapLogEndpoints();
        app.MapOllamaAnalysisEndpoints();
        app.MapAlertEndpoints();
        app.MapSettingsBackupEndpoints();
        app.MapOperationalStatusEndpoints();
        app.MapDashboardReportEndpoints();

        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/", StringComparison.Ordinal) == true)
            .SelectMany(endpoint =>
            {
                var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"];
                return methods.Select(method => $"{method} {endpoint.RoutePattern.RawText}");
            })
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(ExpectedApiRoutes.Order(StringComparer.Ordinal), routes);

        var adminRoutes = routes
            .Where(route =>
            {
                var path = route[(route.IndexOf(' ') + 1)..];
                return ApiAccessPolicy.RequiresAdmin(new Microsoft.AspNetCore.Http.PathString(path));
            })
            .ToArray();
        Assert.Equal(ExpectedAdminRoutes.Order(StringComparer.Ordinal), adminRoutes);

        var publicIngestRoutes = routes
            .Where(route => ApiAccessPolicy.IsPublicIngest(new Microsoft.AspNetCore.Http.PathString(route[(route.IndexOf(' ') + 1)..])))
            .ToArray();
        Assert.Equal(["POST /api/monitor/client-message"], publicIngestRoutes);
    }

}
