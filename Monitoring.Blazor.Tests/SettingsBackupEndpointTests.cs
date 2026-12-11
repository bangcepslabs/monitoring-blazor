using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SettingsBackupEndpointTests
{
    [Fact]
    public async Task MapSettingsBackupEndpoints_PreservesBackupRouteContract()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<SettingsBackupService>();
        builder.Services.AddSingleton<AuditLogService>();
        builder.Services.AddSingleton<SettingsBackupArchiveService>();
        var app = builder.Build();
        try
        {
            app.MapSettingsBackupEndpoints();

            var routes = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .ToDictionary(
                    endpoint => endpoint.RoutePattern.RawText!,
                    endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single());

            Assert.Equal("GET", routes["/api/settings/backup"]);
            Assert.Equal("POST", routes["/api/settings/restore"]);
            Assert.Equal("GET", routes["/api/settings/backups"]);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }
}
