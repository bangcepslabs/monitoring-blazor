using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class OperationalErrorFeedbackTests
{
    [Theory]
    [InlineData("slow queries")]
    [InlineData("blocking sessions")]
    [InlineData("top IO queries")]
    public void SlowQueryErrorsHideUnrecognizedSqlDetails(string queryType)
    {
        var error = new InvalidOperationException("Login failed for user 'ops'; server=sql.internal; password=secret");

        var feedback = SlowQueryFeedback.ForFailure(error, queryType);

        Assert.Contains(queryType, feedback, StringComparison.Ordinal);
        Assert.DoesNotContain("sql.internal", feedback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", feedback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Login failed", feedback, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SlowQueryErrorsKeepActionableServerStatePermissionGuidance()
    {
        var error = new InvalidOperationException("VIEW SERVER PERFORMANCE STATE permission was denied on SQL Server.");

        var feedback = SlowQueryFeedback.ForFailure(error, "slow queries");

        Assert.Contains("VIEW SERVER PERFORMANCE STATE", feedback, StringComparison.Ordinal);
        Assert.Contains("VIEW SERVER STATE", feedback, StringComparison.Ordinal);
        Assert.DoesNotContain("was denied", feedback, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OllamaStreamFailureIsFixedAndDoesNotContainExceptionDetails()
    {
        var error = new InvalidOperationException("Connection to http://private-host:11434 failed with token=secret");

        var feedback = OllamaAnalysisFeedback.StreamFailure;

        Assert.Contains("AI analysis", feedback, StringComparison.Ordinal);
        Assert.DoesNotContain("private-host", feedback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", feedback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(error.Message, feedback, StringComparison.Ordinal);
    }

    [Fact]
    public void OllamaConnectionFailureDoesNotExposeConfiguredUrl()
    {
        Assert.DoesNotContain("private-host", OllamaAnalysisFeedback.ConnectionFailure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("11434", OllamaAnalysisFeedback.ConnectionFailure, StringComparison.Ordinal);
    }
}
