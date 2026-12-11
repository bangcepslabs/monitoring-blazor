using Microsoft.AspNetCore.Http;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SameOriginWriteProtectionMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_RejectsCrossOriginAuthPost()
    {
        var nextCalled = false;
        var middleware = new SameOriginWriteProtectionMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = CreateContext("/auth/login", "POST", "https://other.example");

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_RejectsCrossSiteFetchEvenWithoutOrigin()
    {
        var nextCalled = false;
        var middleware = new SameOriginWriteProtectionMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = CreateContext("/api/settings/restore", "POST", origin: null);
        context.Request.Headers["Sec-Fetch-Site"] = "cross-site";

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_AllowsSameOriginAndNonBrowserPosts()
    {
        var sameOriginContext = CreateContext("/auth/login", "POST", "https://opseye.example");
        var nonBrowserContext = CreateContext("/api/monitor/client-message", "POST", origin: null);
        var sameOriginCalled = false;
        var nonBrowserCalled = false;

        await new SameOriginWriteProtectionMiddleware(_ =>
        {
            sameOriginCalled = true;
            return Task.CompletedTask;
        }).InvokeAsync(sameOriginContext);
        await new SameOriginWriteProtectionMiddleware(_ =>
        {
            nonBrowserCalled = true;
            return Task.CompletedTask;
        }).InvokeAsync(nonBrowserContext);

        Assert.True(sameOriginCalled);
        Assert.True(nonBrowserCalled);
    }

    [Fact]
    public async Task InvokeAsync_AllowsSameOriginBehindTlsTerminatingProxy()
    {
        var nextCalled = false;
        var middleware = new SameOriginWriteProtectionMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = CreateContext("/auth/login", "POST", "https://opseye.example");
        context.Request.Scheme = "http";
        context.Request.Headers["Sec-Fetch-Site"] = "same-origin";

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_RejectsCrossSchemeRequestMarkedCrossSite()
    {
        var nextCalled = false;
        var middleware = new SameOriginWriteProtectionMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = CreateContext("/auth/login", "POST", "http://opseye.example");
        context.Request.Headers["Sec-Fetch-Site"] = "cross-site";

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_DoesNotRejectSafeReadsFromOtherOrigins()
    {
        var nextCalled = false;
        var middleware = new SameOriginWriteProtectionMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = CreateContext("/api/alerts/history", "GET", "https://other.example");

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    private static DefaultHttpContext CreateContext(string path, string method, string? origin)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Method = method;
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("opseye.example");
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        return context;
    }
}
