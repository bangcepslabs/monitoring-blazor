namespace Monitoring.Blazor.Services;

internal enum JavaLogUploadFailure
{
    None,
    TooManyFiles,
    TotalSizeExceeded
}

internal static class JavaLogUploadPolicy
{
    internal const int MaxFiles = 10;
    internal const long MaxFileBytes = 250L * 1024 * 1024;
    internal const long MaxTotalBytes = 250L * 1024 * 1024;

    internal static JavaLogUploadFailure ValidateFileCount(int fileCount)
        => fileCount > MaxFiles ? JavaLogUploadFailure.TooManyFiles : JavaLogUploadFailure.None;

    internal static JavaLogUploadFailure ValidateTotalBytes(IReadOnlyList<long> fileSizes)
    {
        long totalBytes = 0;
        foreach (var fileSize in fileSizes)
        {
            if (fileSize < 0 || fileSize > MaxTotalBytes - totalBytes)
            {
                return JavaLogUploadFailure.TotalSizeExceeded;
            }

            totalBytes += fileSize;
        }

        return JavaLogUploadFailure.None;
    }
}
