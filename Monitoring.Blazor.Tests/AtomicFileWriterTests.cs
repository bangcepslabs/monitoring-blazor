using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AtomicFileWriterTests
{
    [Fact]
    public async Task WriteAllText_ReplacesExistingFileAndRemovesTemporaryFile()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            AtomicFileWriter.WriteAllText(path, "{\"state\":\"old\"}");
            AtomicFileWriter.WriteAllText(path, "{\"state\":\"new\"}");

            Assert.Equal("{\"state\":\"new\"}", await File.ReadAllTextAsync(path));
            Assert.Equal(["settings.json"], Directory.GetFiles(directory).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WriteAllTextAsync_WhenCancelledPreservesExistingFileAndCleansTemporaryFile()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var path = Path.Combine(directory, "state.json");
            AtomicFileWriter.WriteAllText(path, "stable");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => AtomicFileWriter.WriteAllTextAsync(path, "partial", cancellation.Token));

            Assert.Equal("stable", await File.ReadAllTextAsync(path));
            Assert.Equal(["state.json"], Directory.GetFiles(directory).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-atomic-file-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
