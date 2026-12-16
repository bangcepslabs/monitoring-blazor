using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Components.Pages;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DataHealthErrorHandlingTests
{
    [Fact]
    public async Task LoadAsync_ClearsPreviousMetricsWhenStorageQueryFails()
    {
        var component = new DataHealth();
        SetProperty(component, "DbFactory", new FailingDbContextFactory());
        SetProperty(component, "Logger", NullLogger<DataHealth>.Instance);
        SetProperty(component, "Language", new LanguageState());
        SetProperty(component, "Tables", new List<DatabaseTableSizeRow> { new() { TableName = "old-table" } });
        SetProperty(component, "ApiMetrics", new List<ApiMetricSnapshot> { new("/old", 10, 0, 1) });
        SetProperty(component, "StaleHosts", new List<string> { "old-host" });
        SetProperty(component, "StaleHostCount", 1);

        var load = typeof(DataHealth).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Assert.IsAssignableFrom<Task>(load.Invoke(component, null));

        Assert.Empty(GetProperty<List<DatabaseTableSizeRow>>(component, "Tables"));
        Assert.Empty(GetProperty<List<ApiMetricSnapshot>>(component, "ApiMetrics"));
        Assert.Empty(GetProperty<List<string>>(component, "StaleHosts"));
        Assert.Equal(0, GetProperty<int>(component, "StaleHostCount"));
        Assert.False(GetProperty<bool>(component, "IsLoading"));
        Assert.False(string.IsNullOrWhiteSpace(GetProperty<string?>(component, "LoadError")));
    }

    private static void SetProperty<T>(object instance, string name, T value)
    {
        var property = instance.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Property {name} not found.");
        property.SetValue(instance, value);
    }

    private static T GetProperty<T>(object instance, string name)
    {
        var property = instance.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Property {name} not found.");
        return (T)property.GetValue(instance)!;
    }

    private sealed class FailingDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        public MonitoringDbContext CreateDbContext() => throw new InvalidOperationException("Database details must not escape the page.");
    }
}
