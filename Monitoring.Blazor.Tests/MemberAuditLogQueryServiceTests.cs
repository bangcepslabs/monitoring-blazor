using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MemberAuditLogQueryServiceTests
{
    [Fact]
    public async Task ChangeReportSummaryAndRestoreFilterUseMatchingActionGroups()
    {
        using var factory = new TestDbContextFactory();
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.EnsureCreatedAsync();
            db.MemberAuditLogs.AddRange(
                CreateLog("member_role"),
                CreateLog("member_active"),
                CreateLog("member_update"),
                CreateLog("member_display_name"),
                CreateLog("member_create"),
                CreateLog("member_register"),
                CreateLog("settings_backup"),
                CreateLog("settings_backup"),
                CreateLog("settings_restore"));
            await db.SaveChangesAsync();
        }

        var service = new MemberAuditLogQueryService(factory);

        var summary = await service.GetChangeReportSummaryAsync();
        var restorePage = await service.GetChangeReportPageAsync(null, "restore", null, null, 1);

        Assert.Equal(6, summary.AccessChanges);
        Assert.Equal(1, summary.Restores);
        Assert.Equal(1, restorePage.TotalCount);
        Assert.Equal("settings_restore", Assert.Single(restorePage.Items).Action);
    }

    private static MemberAuditLogEntity CreateLog(string action) => new()
    {
        ActorUserName = "admin",
        Action = action,
        Success = true,
        CreatedUtc = DateTime.UtcNow
    };
}
