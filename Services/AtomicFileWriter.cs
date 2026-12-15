using System.Text;

namespace Monitoring.Blazor.Services;

internal static class AtomicFileWriter
{
    private const int MaxSymbolicLinkDepth = 40;
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task WriteAsync(
        string path,
        Func<Stream, CancellationToken, Task> writeContentsAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writeContentsAsync);
        var paths = PreparePaths(path);
        try
        {
            await using (var stream = new FileStream(
                paths.TemporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await writeContentsAsync(stream, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            Replace(paths);
        }
        finally
        {
            TryDelete(paths.TemporaryPath);
        }
    }

    public static void WriteAllText(string path, string contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var paths = PreparePaths(path);
        try
        {
            using (var stream = new FileStream(
                paths.TemporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.WriteThrough))
            {
                using (var writer = new StreamWriter(stream, Utf8WithoutBom, bufferSize: 4096, leaveOpen: true))
                {
                    writer.Write(contents);
                    writer.Flush();
                }

                stream.Flush(flushToDisk: true);
            }

            Replace(paths);
        }
        finally
        {
            TryDelete(paths.TemporaryPath);
        }
    }

    public static async Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var paths = PreparePaths(path);
        try
        {
            await using (var stream = new FileStream(
                paths.TemporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await using (var writer = new StreamWriter(stream, Utf8WithoutBom, bufferSize: 4096, leaveOpen: true))
                {
                    await writer.WriteAsync(contents.AsMemory(), cancellationToken);
                    await writer.FlushAsync(cancellationToken);
                }

                stream.Flush(flushToDisk: true);
            }

            Replace(paths);
        }
        finally
        {
            TryDelete(paths.TemporaryPath);
        }
    }

    private static WritePaths PreparePaths(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = ResolveFinalTarget(Path.GetFullPath(path));
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        var temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        var previousUnixFileMode = !OperatingSystem.IsWindows() && File.Exists(fullPath)
            ? File.GetUnixFileMode(fullPath)
            : (UnixFileMode?)null;

        return new WritePaths(fullPath, temporaryPath, previousUnixFileMode);
    }

    private static string ResolveFinalTarget(string path)
    {
        var currentPath = path;
        for (var depth = 0; depth < MaxSymbolicLinkDepth; depth++)
        {
            var linkTarget = new FileInfo(currentPath).LinkTarget;
            if (linkTarget is null)
            {
                return currentPath;
            }

            var targetPath = Path.IsPathRooted(linkTarget)
                ? linkTarget
                : Path.Combine(Path.GetDirectoryName(currentPath)!, linkTarget);
            currentPath = Path.GetFullPath(targetPath);
        }

        throw new IOException($"File path has more than {MaxSymbolicLinkDepth} symbolic links.");
    }

    private static void Replace(WritePaths paths)
    {
        if (!OperatingSystem.IsWindows() && paths.PreviousUnixFileMode is { } mode)
        {
            File.SetUnixFileMode(paths.TemporaryPath, mode);
        }

        if (OperatingSystem.IsWindows() && File.Exists(paths.DestinationPath))
        {
            File.Replace(paths.TemporaryPath, paths.DestinationPath, destinationBackupFileName: null);
            return;
        }

        File.Move(paths.TemporaryPath, paths.DestinationPath, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed record WritePaths(
        string DestinationPath,
        string TemporaryPath,
        UnixFileMode? PreviousUnixFileMode);
}
