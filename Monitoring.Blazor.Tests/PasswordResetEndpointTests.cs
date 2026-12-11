using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class PasswordResetEndpointTests
{
    [Fact]
    public async Task PasswordResetRequest_WithoutPublicOriginInProduction_DoesNotCreateResetOrOutboxRecords()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MonitoringDbContext>().UseSqlite(connection).Options;
        var dbFactory = new TestDbContextFactory(options);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            await db.Database.EnsureCreatedAsync();
            db.Members.Add(new MemberEntity
            {
                UserName = "reset-user",
                DisplayName = "Reset User",
                EmailAddress = "reset-user@example.test",
                Role = "User",
                PasswordHash = "test-hash",
                IsActive = true,
                CreatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Monitoring:DataDirectory"] = Path.Combine(Path.GetTempPath(), $"opseye-reset-endpoint-tests-{Guid.NewGuid():N}"),
            ["Monitoring:Email:Enabled"] = "true",
            ["Monitoring:Email:PasswordResetEnabled"] = "true"
        });
        var httpContextAccessor = new HttpContextAccessor();
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        var auditLogService = new AuditLogService(dbFactory, httpContextAccessor, NullLogger<AuditLogService>.Instance);
        builder.Services.AddSingleton<IDbContextFactory<MonitoringDbContext>>(dbFactory);
        builder.Services.AddSingleton(httpContextAccessor);
        builder.Services.AddScoped<MemberAuthService>();
        builder.Services.AddScoped<MemberAdministrationService>();
        builder.Services.AddScoped<MemberSessionService>();
        builder.Services.AddScoped<MemberTwoFactorService>();
        builder.Services.AddSingleton<EmailSenderService>();
        builder.Services.AddSingleton<SecuritySettingsRepository>();
        builder.Services.AddSingleton(new EmailSettingsRepository(
            builder.Configuration,
            new SettingsSecretProtector(new EphemeralDataProtectionProvider())));
        builder.Services.AddSingleton(new MemberAccountRecoveryService(
            dbFactory,
            new Microsoft.AspNetCore.Identity.PasswordHasher<MemberEntity>(),
            httpContextAccessor,
            auditLogService,
            outboxService));
        builder.Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);

        await using var app = builder.Build();
        app.MapAuthenticationEndpoints();
        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(candidate => candidate.RoutePattern.RawText == "/auth/password-reset-request");

        var requestContext = new DefaultHttpContext
        {
            RequestServices = app.Services
        };
        requestContext.Request.Method = HttpMethods.Post;
        requestContext.Request.Scheme = "https";
        requestContext.Request.Host = new HostString("attacker.example");
        requestContext.Request.Path = "/auth/password-reset-request";
        requestContext.Request.ContentType = "application/x-www-form-urlencoded";
        var body = Encoding.UTF8.GetBytes("email=reset-user%40example.test");
        requestContext.Request.Body = new MemoryStream(body);
        requestContext.Request.ContentLength = body.Length;
        requestContext.Response.Body = new MemoryStream();

        await endpoint.RequestDelegate!(requestContext);

        Assert.Equal(StatusCodes.Status302Found, requestContext.Response.StatusCode);
        await using var verificationDb = await dbFactory.CreateDbContextAsync();
        Assert.Empty(await verificationDb.PasswordResetRequests.ToListAsync());
        Assert.Empty(await verificationDb.PasswordResetEmailOutbox.ToListAsync());
    }

    private sealed class TestDbContextFactory(DbContextOptions<MonitoringDbContext> options)
        : IDbContextFactory<MonitoringDbContext>
    {
        public MonitoringDbContext CreateDbContext() => new(options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }
}
