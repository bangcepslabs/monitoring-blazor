using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogEndpointTests
{
    [Fact]
    public async Task ParseLogsEndpoint_PassesRequestCancellationToDatabaseFactory()
    {
        var factory = new CancellationRecordingDbContextFactory();
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IDbContextFactory<MonitoringDbContext>>(factory);
        builder.Services.AddSingleton<LogAutoExportService>();
        builder.Services.AddSingleton<LogAutoImportService>();
        builder.Services.AddSingleton<IisLogWorkspaceStore>();
        builder.Services.AddSingleton<MonitorStateService>();
        var app = builder.Build();
        try
        {
            app.MapLogEndpoints();
            var endpoint = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Single(item => item.RoutePattern.RawText == "/api/monitor/parse-logs");
            using var cancellation = new CancellationTokenSource();
            var context = new DefaultHttpContext
            {
                RequestServices = app.Services,
                RequestAborted = cancellation.Token
            };
            context.Request.Method = "POST";
            context.Request.ContentType = "multipart/form-data; boundary=test";
            context.Request.Form = new FormCollection(new Dictionary<string, StringValues>());

            await endpoint.RequestDelegate!(context);

            Assert.Equal(cancellation.Token, factory.LastCancellationToken);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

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

    private sealed class CancellationRecordingDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        private readonly DbContextOptions<MonitoringDbContext> _options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseInMemoryDatabase($"log-endpoint-{Guid.NewGuid():N}")
            .Options;

        public CancellationToken LastCancellationToken { get; private set; }

        public MonitoringDbContext CreateDbContext() => new(_options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            LastCancellationToken = cancellationToken;
            return Task.FromResult(CreateDbContext());
        }
    }
}
