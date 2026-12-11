using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class OperationalStatusEndpointTests
{
    [Fact]
    public async Task MapOperationalStatusEndpoints_PreservesReadOnlyRouteContract()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<EventTimelineService>();
        builder.Services.AddSingleton<DependencyStatusService>();
        var app = builder.Build();
        try
        {
            app.MapOperationalStatusEndpoints();

            var routes = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .ToDictionary(
                    endpoint => endpoint.RoutePattern.RawText!,
                    endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single());

            Assert.Equal("GET", routes["/api/events/timeline"]);
            Assert.Equal("GET", routes["/api/dependencies/status"]);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }
}
