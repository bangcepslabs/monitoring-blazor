using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertEndpointTests
{
    [Theory]
    [InlineData("/api/alerts/mute")]
    [InlineData("/api/alerts/ack")]
    [InlineData("/api/alerts/unmute")]
    public async Task AlertMutationEndpoints_ReturnBadRequestForMalformedJson(string path)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(new AlertSuppressor(dbFactory: null!));
        await using var app = builder.Build();
        app.MapAlertMutationEndpoints();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(route => route.RoutePattern.RawText == path);
        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = "POST";
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream("{\"hostname\":"u8.ToArray());
        context.Request.ContentLength = context.Request.Body.Length;

        await endpoint.RequestDelegate!(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
    }
}
