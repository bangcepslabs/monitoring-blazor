using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ConfigurationSecretSourceAuditTests
{
    [Fact]
    public void DataDirectoryAuditReportsWhetherPersistentStorageIsConfigured()
    {
        var missingConfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = "  "
            })
            .Build();
        var configuredConfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = "/var/lib/opseye"
            })
            .Build();

        Assert.False(ConfigurationSecretSourceAudit.IsDataDirectoryConfigured(missingConfiguration));
        Assert.True(ConfigurationSecretSourceAudit.IsDataDirectoryConfigured(configuredConfiguration));
    }

    [Fact]
    public void ReportsOnlyNonEmptySecretKeysWhoseEffectiveValueComesFromJson()
    {
        var filePath = CreateJsonFile("""
            {
              "Monitoring": {
                "Ingest": { "ApiKey": "test-agent-key" },
                "SqlTargets": { "production": "Server=db;Password=test-password" },
                "Retention": { "Days": 30 }
              }
            }
            """);
        try
        {
            var configuration = new ConfigurationBuilder().AddJsonFile(filePath, optional: false, reloadOnChange: false).Build();
            try
            {
                Assert.Equal("test-agent-key", configuration["Monitoring:Ingest:ApiKey"]);
                Assert.Equal("Server=db;Password=test-password", configuration["Monitoring:SqlTargets:production"]);
                var root = Assert.IsAssignableFrom<IConfigurationRoot>(configuration);
                Assert.IsAssignableFrom<JsonConfigurationProvider>(Assert.Single(root.Providers));

                var keys = ConfigurationSecretSourceAudit.FindJsonBackedSecretKeys(configuration);

                Assert.Equal(
                    ["Monitoring:Ingest:ApiKey", "Monitoring:SqlTargets:production"],
                    keys);
            }
            finally
            {
                (configuration as IDisposable)?.Dispose();
            }
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Fact]
    public void DoesNotReportASecretOverriddenByAHigherPriorityProvider()
    {
        var filePath = CreateJsonFile("""
            { "Monitoring": { "Ingest": { "ApiKey": "test-file-key" } } }
            """);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(filePath, optional: false, reloadOnChange: false)
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:Ingest:ApiKey"] = "test-secret-store-key"
                })
                .Build();
            try
            {
                Assert.Empty(ConfigurationSecretSourceAudit.FindJsonBackedSecretKeys(configuration));
            }
            finally
            {
                (configuration as IDisposable)?.Dispose();
            }
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    private static string CreateJsonFile(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"opseye-secret-source-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }
}
