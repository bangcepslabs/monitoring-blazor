using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ForwardedHeadersSetupTests
{
    [Fact]
    public async Task Configure_AcceptsForwardedSchemeAndClientIpFromConfiguredProxy()
    {
        var pipeline = CreatePipeline("10.20.30.40");
        var context = CreateContext("10.20.30.40");
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.25";
        context.Request.Headers["X-Forwarded-Proto"] = "https";

        await pipeline(context);

        Assert.Equal("https", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse("203.0.113.25"), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task Configure_AcceptsForwardedHeadersFromIpv4MappedConfiguredProxy()
    {
        var pipeline = CreatePipeline("10.20.30.40");
        var context = CreateContext("::ffff:10.20.30.40");
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.25";
        context.Request.Headers["X-Forwarded-Proto"] = "https";

        await pipeline(context);

        Assert.Equal("https", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse("203.0.113.25"), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task Configure_IgnoresForwardedHeadersFromUntrustedPeer()
    {
        var pipeline = CreatePipeline("10.20.30.40");
        var context = CreateContext("10.20.30.41");
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.25";
        context.Request.Headers["X-Forwarded-Proto"] = "https";

        await pipeline(context);

        Assert.Equal("http", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse("10.20.30.41"), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task Configure_IgnoresForwardedHeadersWhenNoProxyIsConfigured()
    {
        var pipeline = CreatePipeline(null);
        var context = CreateContext("10.20.30.41");
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.25";
        context.Request.Headers["X-Forwarded-Proto"] = "https";

        await pipeline(context);

        Assert.Equal("http", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse("10.20.30.41"), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task ForwardedHttpsScheme_AllowsSameOriginWriteBehindTrustedProxy()
    {
        var context = CreateContext("10.20.30.40");
        context.Request.Host = new HostString("opseye.example");
        context.Request.Path = "/auth/login";
        context.Request.Method = HttpMethods.Post;
        context.Request.Headers.Origin = "https://opseye.example";
        context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        var nextCalled = false;

        await CreatePipeline("10.20.30.40")(context);
        await new SameOriginWriteProtectionMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }).InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Equal("https", context.Request.Scheme);
    }

    [Fact]
    public void Configure_RejectsInvalidTrustedProxyAddress()
    {
        var options = new ForwardedHeadersOptions();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:TrustedProxyIps"] = "10.20.30.40,not-an-ip"
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => ForwardedHeadersSetup.Configure(options, configuration));

        Assert.Contains("Monitoring:TrustedProxyIps", exception.Message, StringComparison.Ordinal);
    }

    private static RequestDelegate CreatePipeline(string? trustedProxyIp)
    {
        var settings = new Dictionary<string, string?>();
        if (trustedProxyIp is not null)
        {
            settings["Monitoring:TrustedProxyIps"] = trustedProxyIp;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<ForwardedHeadersOptions>(options =>
            ForwardedHeadersSetup.Configure(options, configuration));

        var builder = new ApplicationBuilder(services.BuildServiceProvider());
        builder.UseForwardedHeaders();
        builder.Run(_ => Task.CompletedTask);
        return builder.Build();
    }

    private static DefaultHttpContext CreateContext(string remoteIpAddress)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIpAddress);
        return context;
    }
}
