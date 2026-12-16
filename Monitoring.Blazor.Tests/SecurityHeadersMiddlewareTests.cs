using Microsoft.AspNetCore.Http;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SecurityHeadersMiddlewareTests
{
    [Theory]
    [InlineData("/api/alerts/history")]
    [InlineData("/auth/login")]
    [InlineData("/health/ready")]
    public async Task InvokeAsync_PreventsCachingApiAndHealthResponses(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        Assert.Equal("no-store, max-age=0", context.Response.Headers.CacheControl);
        Assert.Equal("no-cache", context.Response.Headers.Pragma);
    }

    [Fact]
    public async Task InvokeAsync_LeavesStaticAssetCachingUnchanged()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/_framework/blazor.web.js";
        context.Request.Headers.Accept = "text/javascript";
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        Assert.False(context.Response.Headers.ContainsKey("Cache-Control"));
        Assert.False(context.Response.Headers.ContainsKey("Pragma"));
    }

    [Theory]
    [InlineData("/login", "GET")]
    [InlineData("/register", "GET")]
    [InlineData("/login", "HEAD")]
    public async Task InvokeAsync_PreventsCachingHtmlDocuments(string path, string method)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Method = method;
        context.Request.Headers.Accept = "text/html";
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        Assert.Equal("no-store, max-age=0", context.Response.Headers.CacheControl);
        Assert.Equal("no-cache", context.Response.Headers.Pragma);
    }

    [Fact]
    public async Task InvokeAsync_AddsBrowserSecurityHeadersAndContinuesPipeline()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Headers.Accept = "text/html";
        var nextCalled = false;
        var middleware = new SecurityHeadersMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Equal("nosniff", context.Response.Headers["X-Content-Type-Options"]);
        Assert.Equal("SAMEORIGIN", context.Response.Headers["X-Frame-Options"]);
        Assert.Equal("strict-origin-when-cross-origin", context.Response.Headers["Referrer-Policy"]);
        var nonce = Assert.IsType<string>(context.Items[SecurityHeadersMiddleware.CspNonceItemKey]);
        var contentSecurityPolicy = context.Response.Headers["Content-Security-Policy"].ToString();
        Assert.Contains("default-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'; object-src 'none'", contentSecurityPolicy);
        Assert.Contains($"script-src 'self' 'nonce-{nonce}'", contentSecurityPolicy);
        Assert.Contains("style-src 'self' 'unsafe-inline'", contentSecurityPolicy);
        Assert.EndsWith("connect-src 'self'", contentSecurityPolicy);
        Assert.Equal(
            "camera=(), microphone=(), geolocation=()",
            context.Response.Headers["Permissions-Policy"]);
    }

    [Theory]
    [InlineData("/api/monitor/all", "application/json")]
    [InlineData("/_framework/blazor.web.js", "text/javascript")]
    public async Task InvokeAsync_DoesNotCreateHtmlNonceForNonHtmlResponses(string path, string accept)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Headers.Accept = accept;
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        var contentSecurityPolicy = context.Response.Headers["Content-Security-Policy"].ToString();
        Assert.DoesNotContain(SecurityHeadersMiddleware.CspNonceItemKey, context.Items.Keys);
        Assert.Contains("script-src 'self';", contentSecurityPolicy);
        Assert.DoesNotContain("'nonce-", contentSecurityPolicy);
    }

    [Theory]
    [InlineData("http", "localhost", 5081, "ws://localhost:5081")]
    [InlineData("https", "monitor.example.com", 8443, "wss://monitor.example.com:8443")]
    public async Task InvokeAsync_AllowsOnlyTheRequestHostForWebSocketConnections(
        string scheme,
        string host,
        int port,
        string expectedWebSocketSource)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host, port);
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        var contentSecurityPolicy = context.Response.Headers["Content-Security-Policy"].ToString();
        Assert.Equal($"connect-src 'self' {expectedWebSocketSource}", contentSecurityPolicy.Split("; ").Last());
    }
}
