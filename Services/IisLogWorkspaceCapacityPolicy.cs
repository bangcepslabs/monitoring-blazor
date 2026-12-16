using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Monitoring.Blazor.Services;

internal sealed class IisLogWorkspaceCapacityPolicy(string root, long maxTotalBytes)
{
    internal const int WorkspacePageSize = 4096;

    internal void EnsureAvailableSpace(long sourceBytes)
    {
        var driveRoot = Path.GetPathRoot(Path.GetFullPath(root)) ?? root;
        var available = new DriveInfo(driveRoot).AvailableFreeSpace;
        var required = Math.Max(1L * 1024 * 1024 * 1024, checked(sourceBytes * 2 + 512L * 1024 * 1024));
        if (available < required)
        {
            throw new IOException($"Not enough free disk space for a disk-backed log workspace. Need about {required / (1024d * 1024 * 1024):0.##} GB free.");
        }
    }

    internal void EnsureWorkspaceStorageCapacity(long reservedBytes)
    {
        var currentBytes = 0L;
        foreach (var path in Directory.EnumerateFiles(root, "*.sqlite"))
        {
            currentBytes = checked(currentBytes + GetReservedBytes(path));
        }

        if (reservedBytes > maxTotalBytes || currentBytes > maxTotalBytes - reservedBytes)
        {
            throw new IOException(
                $"The temporary IIS log workspace limit of {maxTotalBytes / (1024d * 1024 * 1024):0.##} GB would be exceeded.");
        }
    }

    internal static long EstimateWorkspaceStorageBytes(long sourceBytes) =>
        Math.Max(1L * 1024 * 1024, checked(sourceBytes * 4 + 1L * 1024 * 1024));

    internal static long GetMaxWorkspacePageCount(long reservedBytes) =>
        Math.Max(1, reservedBytes / WorkspacePageSize);

    private static long GetReservedBytes(string path)
    {
        var physicalBytes = GetFileSize(path) + GetFileSize(path + "-wal") + GetFileSize(path + "-shm");
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ReservedBytes FROM WorkspaceMetadata LIMIT 1;";
            var reservedBytes = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            return Math.Max(reservedBytes, physicalBytes);
        }
        catch (SqliteException)
        {
            return physicalBytes;
        }
    }

    private static long GetFileSize(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;
}
