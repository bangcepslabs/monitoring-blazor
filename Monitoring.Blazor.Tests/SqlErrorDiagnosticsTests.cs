using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SqlErrorDiagnosticsTests
{
    [Fact]
    public void FindErrorNumber_ReturnsNullForNonSqlException()
    {
        Assert.Null(SqlErrorDiagnostics.FindErrorNumber(new InvalidOperationException("failure")));
    }
}
