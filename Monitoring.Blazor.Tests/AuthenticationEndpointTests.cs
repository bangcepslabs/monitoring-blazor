using System.Reflection;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AuthenticationEndpointTests
{
    [Fact]
    public async Task DeleteMemberAsync_RemovesRelatedRowsAndPreservesAuditHistory()
    {
        using var factory = new TestDbContextFactory();
        var nowUtc = DateTime.UtcNow;
        long memberId;
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.EnsureCreatedAsync();
            var member = new MemberEntity
            {
                UserName = "rollback-user",
                DisplayName = "Rollback User",
                PasswordHash = "test-hash",
                CreatedUtc = nowUtc,
                IsActive = true
            };
            db.Members.Add(member);
            await db.SaveChangesAsync();
            memberId = member.Id;

            db.EmailVerificationRequests.AddRange(Enumerable.Range(0, 3).Select(index => new EmailVerificationRequestEntity
            {
                MemberId = memberId,
                EmailAddress = $"rollback{index}@example.test",
                TokenHash = $"verification-token-{index}",
                CreatedUtc = nowUtc,
                ExpiresUtc = nowUtc.AddHours(1)
            }));
            db.PasswordResetRequests.AddRange(Enumerable.Range(0, 3).Select(index => new PasswordResetRequestEntity
            {
                UserName = member.UserName,
                TokenHash = $"reset-token-{index}",
                CreatedUtc = nowUtc,
                ExpiresUtc = nowUtc.AddHours(1)
            }));
            db.MemberSessions.AddRange(Enumerable.Range(0, 3).Select(index => new MemberSessionEntity
            {
                SessionId = $"session-hash-{index}",
                MemberId = memberId,
                CreatedUtc = nowUtc,
                LastSeenUtc = nowUtc,
                ExpiresUtc = nowUtc.AddHours(1)
            }));
            db.MemberRecoveryCodes.AddRange(Enumerable.Range(0, 3).Select(index => new MemberRecoveryCodeEntity
            {
                MemberId = memberId,
                CodeHash = $"recovery-hash-{index}",
                CreatedUtc = nowUtc
            }));
            db.MemberAuditLogs.Add(new MemberAuditLogEntity
            {
                ActorUserName = "system",
                TargetUserName = member.UserName,
                Action = "register",
                Success = false,
                CreatedUtc = nowUtc
            });
            await db.SaveChangesAsync();
        }

        var deleteMember = typeof(AuthenticationEndpointExtensions).GetMethod(
            "DeleteMemberAsync",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(deleteMember);
        await ((Task)deleteMember!.Invoke(null, [factory, memberId, CancellationToken.None])!);

        await using var verificationDb = await factory.CreateDbContextAsync();
        Assert.False(await verificationDb.Members.AnyAsync(member => member.Id == memberId));
        Assert.Empty(await verificationDb.EmailVerificationRequests.Where(item => item.MemberId == memberId).ToListAsync());
        Assert.Empty(await verificationDb.PasswordResetRequests.Where(item => item.UserName == "rollback-user").ToListAsync());
        Assert.Empty(await verificationDb.MemberSessions.Where(item => item.MemberId == memberId).ToListAsync());
        Assert.Empty(await verificationDb.MemberRecoveryCodes.Where(item => item.MemberId == memberId).ToListAsync());
        Assert.Single(await verificationDb.MemberAuditLogs.Where(item => item.TargetUserName == "rollback-user").ToListAsync());
    }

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

            foreach (var path in new[] { "/auth/bootstrap", "/auth/login", "/auth/two-factor", "/auth/register", "/auth/password-reset-request", "/auth/logout" })
            {
                Assert.Equal(
                    ApiRequestBodyLimits.AuthenticationMaxBytes,
                    endpoints[path].Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize);
            }

            foreach (var path in new[] { "/auth/bootstrap", "/auth/login", "/auth/two-factor", "/auth/register", "/auth/password-reset-request" })
            {
                Assert.NotNull(endpoints[path].Metadata.GetMetadata<IAllowAnonymous>());
            }
            foreach (var path in new[] { "/auth/bootstrap", "/auth/login", "/auth/two-factor", "/auth/register", "/auth/password-reset-request", "/auth/logout" })
            {
                Assert.NotNull(endpoints[path].Metadata.GetMetadata<RequireAntiforgeryTokenAttribute>());
            }
            Assert.Equal("auth", endpoints["/auth/password-reset-request"].Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName);
            Assert.Equal("two-factor", endpoints["/auth/two-factor"].Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName);
            Assert.Null(endpoints["/auth/logout"].Metadata.GetMetadata<IAllowAnonymous>());
            Assert.NotEmpty(endpoints["/auth/logout"].Metadata.GetOrderedMetadata<IAuthorizeData>());
        }
        finally
        {
            await app.DisposeAsync();
        }
    }
}
