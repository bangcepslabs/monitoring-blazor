using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static partial class AuthenticationEndpointExtensions
{
    private static void MapRegistrationEndpoints(WebApplication app)
    {
        app.MapPost("/auth/bootstrap", (
            HttpRequest request,
            HttpContext context,
            MemberAuthService memberAuth,
            MemberAdministrationService memberAdministration,
            MemberAccountRecoveryService accountRecovery,
            IDbContextFactory<MonitoringDbContext> dbFactory,
            EmailSenderService emailSender,
            IConfiguration configuration,
            IHostEnvironment environment,
            CancellationToken ct) =>
        {
            return ProcessRegisterAsync(
                request,
                context,
                memberAuth,
                memberAdministration,
                accountRecovery,
                dbFactory,
                emailSender,
                configuration,
                environment,
                ct,
                bootstrapOnly: true);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));

        app.MapPost("/auth/register", (
            HttpRequest request,
            HttpContext context,
            MemberAuthService memberAuth,
            MemberAdministrationService memberAdministration,
            MemberAccountRecoveryService accountRecovery,
            IDbContextFactory<MonitoringDbContext> dbFactory,
            EmailSenderService emailSender,
            IConfiguration configuration,
            IHostEnvironment environment,
            CancellationToken ct) =>
        {
            return ProcessRegisterAsync(
                request,
                context,
                memberAuth,
                memberAdministration,
                accountRecovery,
                dbFactory,
                emailSender,
                configuration,
                environment,
                ct,
                bootstrapOnly: false);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));
    }
}
