using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Components.Pages;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AdminUsersLoadErrorTests
{
    [Fact]
    public async Task LoadMembersAsync_ClearsStaleRowsAndShowsSafeFeedbackWhenQueryFails()
    {
        var component = new AdminUsers();
        SetProperty(component, "MemberDirectoryService", new MemberDirectoryService(new FailingDbContextFactory()));
        SetProperty(component, "Logger", NullLogger<AdminUsers>.Instance);
        SetProperty(component, "Language", new LanguageState());
        GetField<List<AdminMemberSummary>>(component, "_members").Add(new AdminMemberSummary { Id = 1, UserName = "stale-user" });
        SetField(component, "_totalMemberCount", 1);

        var load = typeof(AdminUsers).GetMethod("LoadMembersAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Assert.IsAssignableFrom<Task>(load.Invoke(component, null));

        Assert.Empty(GetField<List<AdminMemberSummary>>(component, "_members"));
        Assert.Equal(0, GetField<int>(component, "_totalMemberCount"));
        Assert.True(GetField<bool>(component, "_isError"));
        var message = GetField<string?>(component, "_message");
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.DoesNotContain("Database details must not leak", message, StringComparison.Ordinal);
    }

    private static void SetProperty<T>(object instance, string name, T value)
    {
        var property = instance.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Property {name} not found.");
        property.SetValue(instance, value);
    }

    private static void SetField<T>(object instance, string name, T value) =>
        GetFieldInfo(instance, name).SetValue(instance, value);

    private static T GetField<T>(object instance, string name) =>
        (T)GetFieldInfo(instance, name).GetValue(instance)!;

    private static FieldInfo GetFieldInfo(object instance, string name) =>
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"Field {name} not found.");

    private sealed class FailingDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        public MonitoringDbContext CreateDbContext() => throw new InvalidOperationException("Database details must not leak");
    }
}
