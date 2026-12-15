using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ServerCatalogRepositoryTests
{
    [Fact]
    public void LoadAll_ReturnsIsolatedSnapshotsAndReloadsExternalFileChanges()
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), $"opseye-server-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dataDirectory);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:DataDirectory"] = dataDirectory
                })
                .Build();
            var repository = new ServerCatalogRepository(configuration);
            repository.Save("node-1", new ServerMetadata { Group = "group-one", Tags = "prod" });

            var callerSnapshot = repository.LoadAll();
            callerSnapshot["node-1"].Group = "caller-modification";

            Assert.Equal("group-one", repository.LoadAll()["node-1"].Group);

            File.WriteAllText(
                Path.Combine(dataDirectory, "server-catalog.json"),
                "{\"node-1\":{\"Group\":\"external-update-with-a-longer-value\",\"Tags\":\"prod,api\"}}");

            var externallyUpdated = repository.LoadAll()["node-1"];
            Assert.Equal("external-update-with-a-longer-value", externallyUpdated.Group);
            Assert.Equal("prod,api", externallyUpdated.Tags);
        }
        finally
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
    }
}
