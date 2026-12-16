using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using System.Security.Claims;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ApiAccessPolicyTests
{
    [Fact]
    public async Task ApiAccessMiddleware_RequiresAuthenticationForProtectedApiRoutes()
    {
        var (context, continued) = await InvokeMiddleware("/api/monitor/all");

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.False(continued);
    }

    [Fact]
    public async Task ApiAccessMiddleware_RequiresAdminRoleForAdminRoutes()
    {
        var (anonymousContext, anonymousContinued) = await InvokeMiddleware("/api/settings/backup");
        var (memberContext, memberContinued) = await InvokeMiddleware("/api/settings/backup", CreatePrincipal("Member"));
        var (adminContext, adminContinued) = await InvokeMiddleware("/api/settings/backup", CreatePrincipal("Admin"));

        Assert.Equal(StatusCodes.Status401Unauthorized, anonymousContext.Response.StatusCode);
        Assert.False(anonymousContinued);
        Assert.Equal(StatusCodes.Status403Forbidden, memberContext.Response.StatusCode);
        Assert.False(memberContinued);
        Assert.True(adminContinued);
    }

    [Fact]
    public async Task ApiAccessMiddleware_AllowsAuthenticatedMemberOnNonAdminApi()
    {
        var (context, continued) = await InvokeMiddleware("/api/alerts/history", CreatePrincipal("Member"));

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.True(continued);
    }

    [Fact]
    public async Task ApiAccessMiddleware_RequiresConfiguredAgentKeyForPublicIngest()
    {
        var (invalidContext, invalidContinued) = await InvokeMiddleware(
            "/api/monitor/client-message",
            agentKey: "wrong-key",
            configuredAgentKey: "correct-agent-key");
        var (validContext, validContinued) = await InvokeMiddleware(
            "/api/monitor/client-message",
            agentKey: "correct-agent-key",
            configuredAgentKey: "correct-agent-key");

        Assert.Equal(StatusCodes.Status401Unauthorized, invalidContext.Response.StatusCode);
        Assert.False(invalidContinued);
        Assert.Equal(StatusCodes.Status200OK, validContext.Response.StatusCode);
        Assert.True(validContinued);
    }

    [Fact]
    public async Task ApiAccessMiddleware_DoesNotApplyApiPolicyToAuthenticationEndpoints()
    {
        var (context, continued) = await InvokeMiddleware("/auth/login");

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.True(continued);
    }

    [Theory]
    [InlineData("/api/settings/backup")]
    [InlineData("/api/sql/slow-queries")]
    [InlineData("/api/sql/blocking-queries")]
    [InlineData("/api/sql/top-io-queries")]
    [InlineData("/api/runtime/ollama")]
    [InlineData("/api/runtime/log-analysis-rules")]
    [InlineData("/api/alerts/settings")]
    [InlineData("/api/alerts/mute")]
    [InlineData("/api/alerts/ack")]
    [InlineData("/api/alerts/unmute")]
    [InlineData("/api/log-export/run")]
    [InlineData("/api/admin/data-health/cleanup")]
    [InlineData("/api/reports/dashboard")]
    public void RequiresAdmin_ProtectsSensitiveRoutes(string path)
    {
        Assert.True(ApiAccessPolicy.RequiresAdmin(new PathString(path)));
    }

    [Fact]
    public void IngestEndpointIsTheOnlyPublicApiPath()
    {
        Assert.True(ApiAccessPolicy.IsPublicIngest(new PathString("/api/monitor/client-message")));
        Assert.False(ApiAccessPolicy.IsPublicIngest(new PathString("/api/monitor/all")));
        Assert.False(ApiAccessPolicy.IsPublicIngest(new PathString("/api/monitor/history")));
        Assert.False(ApiAccessPolicy.IsPublicIngest(new PathString("/api/ollama/history")));
    }

    [Theory]
    [InlineData("/api/alerts/history")]
    [InlineData("/api/alerts/suppressions")]
    public void RequiresAdmin_DoesNotProtectOperationalAlertRoutes(string path)
    {
        Assert.False(ApiAccessPolicy.RequiresAdmin(new PathString(path)));
    }

    private static ClaimsPrincipal CreatePrincipal(string role) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, "1"),
        new Claim(ClaimTypes.Role, role)
    ],
    authenticationType: "test"));

    private static async Task<(DefaultHttpContext Context, bool Continued)> InvokeMiddleware(
        string path,
        ClaimsPrincipal? user = null,
        string? agentKey = null,
        string? configuredAgentKey = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:Ingest:ApiKey"] = configuredAgentKey
            })
            .Build();
        var context = new DefaultHttpContext
        {
            User = user ?? new ClaimsPrincipal(new ClaimsIdentity()),
            Response = { Body = new MemoryStream() }
        };
        context.Request.Path = path;
        if (agentKey is not null)
        {
            context.Request.Headers["X-OpsEye-Agent-Key"] = agentKey;
        }

        var continued = false;
        var middleware = new ApiAccessMiddleware(_ =>
        {
            continued = true;
            return Task.CompletedTask;
        }, configuration);

        await middleware.InvokeAsync(context);
        return (context, continued);
    }
}
