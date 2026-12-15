using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertSettingsRepositoryTests
{
    [Fact]
    public void Save_UsesConfiguredDataDirectoryAndCreatesIt()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opseye-alert-repository-{Guid.NewGuid():N}");
        var dataDirectory = Path.Combine(root, "persistent-data");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = dataDirectory
            })
            .Build();
        var environment = new TestHostEnvironment(root);

        try
        {
            var repository = new AlertSettingsRepository(environment, configuration);
            var settings = new AlertSettings { Enabled = true, CpuThreshold = 72 };

            repository.Save(settings);

            Assert.True(File.Exists(Path.Combine(dataDirectory, "alert-settings.json")));
            Assert.True(repository.Load(new AlertSettings()).Enabled);
            Assert.Equal(72, repository.Load(new AlertSettings()).CpuThreshold);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Monitoring.Blazor.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
