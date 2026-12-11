using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AuditLogServiceTests
{
    [Fact]
    public async Task WriteChangeAsync_RedactsSecretValuesButKeepsOrdinaryChanges()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<MonitoringDbContext>(options =>
            options.UseInMemoryDatabase($"audit-{Guid.NewGuid():N}"));
        services.AddLogging();
        using var provider = services.BuildServiceProvider();

        var dbFactory = provider.GetRequiredService<IDbContextFactory<MonitoringDbContext>>();
        var logger = provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AuditLogService>>();
        var auditLog = new AuditLogService(dbFactory, new HttpContextAccessor(), logger);

        await auditLog.WriteChangeAsync(
            "notification_settings_update",
            null,
            [
                new AuditChange("DoorayApiToken", "old-token-value", "new-token-value"),
                new AuditChange("WebhookUrl", "https://old.example/secret", "https://new.example/secret"),
                new AuditChange("CpuThreshold", "60", "80")
            ]);

        await using var db = await dbFactory.CreateDbContextAsync();
        var details = await db.MemberAuditLogs.Select(entry => entry.Details).SingleAsync();

        Assert.Contains("DoorayApiToken: configured -> configured", details);
        Assert.Contains("WebhookUrl: configured -> configured", details);
        Assert.Contains("CpuThreshold: 60 -> 80", details);
        Assert.DoesNotContain("old-token-value", details);
        Assert.DoesNotContain("new-token-value", details);
        Assert.DoesNotContain("example/secret", details);
    }
}
