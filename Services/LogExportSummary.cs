using System.Globalization;

namespace Monitoring.Blazor.Services;

public static class LogExportSummary
{
    public static string Completed(int fileCount, double serverErrorRatio) =>
        $"Exported {fileCount.ToString("N0", CultureInfo.InvariantCulture)} file(s) (5xx ratio {serverErrorRatio.ToString("P2", CultureInfo.InvariantCulture)})";
}
