using Monitoring.Blazor.Services;
using Xunit;
using Xunit.Sdk;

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

    [Fact]
    public async Task WriteAllText_WhenPathIsSymbolicLinkUpdatesTargetAndPreservesLink()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var targetPath = Path.Combine(directory, "target.json");
            var linkPath = Path.Combine(directory, "settings.json");
            await File.WriteAllTextAsync(targetPath, "old");
            try
            {
                File.CreateSymbolicLink(linkPath, targetPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                throw SkipException.ForSkip($"File symbolic links are unavailable: {exception.GetType().Name}");
            }

            AtomicFileWriter.WriteAllText(linkPath, "new");

            Assert.Equal("new", await File.ReadAllTextAsync(targetPath));
            Assert.NotNull(new FileInfo(linkPath).LinkTarget);
            Assert.Equal(["settings.json", "target.json"], Directory.GetFiles(directory).Select(Path.GetFileName).Order());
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
