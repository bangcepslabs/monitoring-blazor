using Microsoft.Data.SqlClient;

namespace Monitoring.Blazor.Services;

internal static class SqlErrorDiagnostics
{
    public static int? FindErrorNumber(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlException)
            {
                return sqlException.Number;
            }
        }

        return null;
    }
}
