using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Monitoring.Blazor.Services;

public static class SettingsDataProtectionRegistration
{
    public static IServiceCollection AddOpsEyeDataProtection(
        this IServiceCollection services,
        IConfiguration configuration,
        string applicationName)
    {
        var dataDirectory = configuration.GetValue<string>("Monitoring:DataDirectory");
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            dataDirectory = AppContext.BaseDirectory;
        }

        var keysDirectory = Path.Combine(dataDirectory, "protection-keys");
        Directory.CreateDirectory(keysDirectory);

        var dataProtection = services.AddDataProtection()
            .SetApplicationName(applicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
        if (OperatingSystem.IsWindows())
        {
            dataProtection.ProtectKeysWithDpapi();
        }
        else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            File.SetUnixFileMode(keysDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        services.AddSingleton<SettingsSecretProtector>();
        return services;
    }
}
