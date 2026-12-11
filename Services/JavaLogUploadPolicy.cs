namespace Monitoring.Blazor.Services;

internal enum JavaLogUploadFailure
{
    None,
    TooManyFiles
}

internal static class JavaLogUploadPolicy
{
    internal const int MaxFiles = 10;
    internal const long MaxFileBytes = 250L * 1024 * 1024;

    internal static JavaLogUploadFailure ValidateFileCount(int fileCount)
        => fileCount > MaxFiles ? JavaLogUploadFailure.TooManyFiles : JavaLogUploadFailure.None;
}
