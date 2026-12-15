using Microsoft.Extensions.Configuration.Json;

namespace Monitoring.Blazor.Services;

public static class ConfigurationSecretSourceAudit
{
    public static bool IsDataDirectoryConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration["Monitoring:DataDirectory"]);

    public static IReadOnlyList<string> FindJsonBackedSecretKeys(IConfiguration configuration)
    {
        if (configuration is not IConfigurationRoot root)
        {
            return [];
        }

        var providers = root.Providers.ToArray();
        return configuration.AsEnumerable()
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Value) && IsSensitiveKey(entry.Key))
            .Where(entry => FindEffectiveProvider(providers, entry.Key) is JsonConfigurationProvider)
            .Select(entry => entry.Key)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IConfigurationProvider? FindEffectiveProvider(
        IReadOnlyList<IConfigurationProvider> providers,
        string key)
    {
        for (var index = providers.Count - 1; index >= 0; index--)
        {
            if (providers[index].TryGet(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return providers[index];
            }
        }

        return null;
    }

    private static bool IsSensitiveKey(string key)
    {
        if (key.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("Monitoring:SqlTargets:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var settingName = key[(key.LastIndexOf(':') + 1)..];
        return settingName.Contains("password", StringComparison.OrdinalIgnoreCase)
            || settingName.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || settingName.Contains("token", StringComparison.OrdinalIgnoreCase)
            || settingName.Contains("apikey", StringComparison.OrdinalIgnoreCase)
            || settingName.Contains("webhookurl", StringComparison.OrdinalIgnoreCase);
    }
}
