using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AuthenticationEndpointTests
{
    [Fact]
    public async Task MapAuthenticationEndpoints_PreservesAuthenticationRouteContract()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<MemberAuthService>();
        builder.Services.AddScoped<MemberAdministrationService>();
        builder.Services.AddScoped<MemberAccountRecoveryService>();
        builder.Services.AddScoped<MemberSessionService>();
        builder.Services.AddScoped<MemberTwoFactorService>();
        builder.Services.AddSingleton<IDbContextFactory<MonitoringDbContext>, TestDbContextFactory>();
        builder.Services.AddSingleton<EmailSenderService>();
        builder.Services.AddSingleton<SecuritySettingsRepository>();
        var app = builder.Build();
        try
        {
            app.MapAuthenticationEndpoints();

            var endpoints = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .ToDictionary(endpoint => endpoint.RoutePattern.RawText!);

            Assert.Equal("POST", Assert.Single(endpoints["/auth/bootstrap"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods));
            Assert.Equal("POST", Assert.Single(endpoints["/auth/login"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods));
            Assert.Equal("POST", Assert.Single(endpoints["/auth/two-factor"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods));
            Assert.Equal("POST", Assert.Single(endpoints["/auth/register"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods));
            Assert.Equal("POST", Assert.Single(endpoints["/auth/password-reset-request"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods));
            Assert.Equal("POST", Assert.Single(endpoints["/auth/logout"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods));

            foreach (var path in new[] { "/auth/bootstrap", "/auth/login", "/auth/two-factor", "/auth/register", "/auth/password-reset-request" })
            {
                Assert.NotNull(endpoints[path].Metadata.GetMetadata<IAllowAnonymous>());
            }
            Assert.Equal("auth", endpoints["/auth/password-reset-request"].Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName);
            Assert.Equal("two-factor", endpoints["/auth/two-factor"].Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName);
            Assert.Null(endpoints["/auth/logout"].Metadata.GetMetadata<IAllowAnonymous>());
        }
        finally
        {
            await app.DisposeAsync();
        }
    }
}
