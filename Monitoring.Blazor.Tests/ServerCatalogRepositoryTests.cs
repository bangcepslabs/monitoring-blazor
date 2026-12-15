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
            repository.Save("node-1", new ServerMetadata { Group = "group-one", Tags = "prod, api, Prod, db, proxy, cache, extra" });

            var readOnlySnapshot = repository.LoadSnapshot();
            Assert.Same(readOnlySnapshot, repository.LoadSnapshot());
            Assert.Equal("group-one", readOnlySnapshot["NODE-1"].Group);
            Assert.Equal(["prod", "api", "db", "proxy", "cache"], readOnlySnapshot["node-1"].TagList);

            var callerSnapshot = repository.LoadAll();
            callerSnapshot["node-1"].Group = "caller-modification";

            Assert.Equal("group-one", repository.LoadAll()["node-1"].Group);
            Assert.Equal("group-one", readOnlySnapshot["node-1"].Group);

            File.WriteAllText(
                Path.Combine(dataDirectory, "server-catalog.json"),
                "{\"node-1\":{\"Group\":\"external-update-with-a-longer-value\",\"Tags\":\"prod,api\"}}");

            var externallyUpdated = repository.LoadAll()["node-1"];
            Assert.Equal("external-update-with-a-longer-value", externallyUpdated.Group);
            Assert.Equal("prod,api", externallyUpdated.Tags);

            var updatedSnapshot = repository.LoadSnapshot();
            Assert.NotSame(readOnlySnapshot, updatedSnapshot);
            Assert.Equal("external-update-with-a-longer-value", updatedSnapshot["node-1"].Group);
            Assert.Equal("prod,api", updatedSnapshot["node-1"].Tags);
        }
        finally
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
    }
}
