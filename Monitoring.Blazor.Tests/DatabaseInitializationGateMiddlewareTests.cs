using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DatabaseInitializationGateMiddlewareTests
{
    [Fact]
    public async Task DatabaseRouteReturnsRetryableUnavailableUntilInitializationSucceeds()
    {
        var healthState = new DatabaseInitializationHealthState();
        var nextCalled = false;
        var middleware = new DatabaseInitializationGateMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Path = "/auth/login";
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context, healthState);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal("30", context.Response.Headers.RetryAfter);
        context.Response.Body.Position = 0;
        using var response = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("database_initializing", response.RootElement.GetProperty("code").GetString());

        healthState.MarkSucceeded();
        context = new DefaultHttpContext();
        context.Request.Path = "/auth/login";
        await middleware.InvokeAsync(context, healthState);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task HealthRoutesRemainAvailableWhileDatabaseInitializationIsPending()
    {
        var healthState = new DatabaseInitializationHealthState();
        var nextCalled = false;
        var middleware = new DatabaseInitializationGateMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Path = "/health/ready";

        await middleware.InvokeAsync(context, healthState);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }
}
