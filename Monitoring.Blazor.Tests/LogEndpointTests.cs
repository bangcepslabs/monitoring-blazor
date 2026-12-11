using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogEndpointTests
{
    [Fact]
    public async Task MapLogEndpoints_ProtectsLogRoutesAndPreservesPublicAgentIngestOnly()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IDbContextFactory<MonitoringDbContext>, TestDbContextFactory>();
        builder.Services.AddSingleton<LogAutoExportService>();
        builder.Services.AddSingleton<LogAutoImportService>();
        builder.Services.AddSingleton<IisLogWorkspaceStore>();
        builder.Services.AddSingleton<MonitorStateService>();
        var app = builder.Build();
        try
        {
            app.MapLogEndpoints();
            app.MapMonitoringAgentEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .ToDictionary(endpoint => endpoint.RoutePattern.RawText!);

            AssertProtected(endpoints["/api/monitor/parse-logs"]);
            AssertProtected(endpoints["/parse-logs"]);
            AssertProtected(endpoints["/api/log-export/run"]);
            AssertProtected(endpoints["/api/log-import/run"]);
            AssertProtected(endpoints["/api/monitor/history"]);
            AssertProtected(endpoints["/api/logs/top-ip-access"]);
            AssertProtected(endpoints["/api/log-parser/workspaces/{workspaceId}/export"]);
            Assert.NotNull(endpoints["/api/monitor/client-message"].Metadata.GetMetadata<IAllowAnonymous>());
            AssertProtected(endpoints["/trigger-refresh"]);
            AssertProtected(endpoints["/api/monitor/trigger-refresh"]);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    private static void AssertProtected(Endpoint endpoint)
    {
        Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
    }
}
