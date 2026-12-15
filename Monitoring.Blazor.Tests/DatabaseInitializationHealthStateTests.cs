using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DatabaseInitializationHealthStateTests
{
    [Fact]
    public void ReadinessRequiresSuccessfulSchemaInitialization()
    {
        var state = new DatabaseInitializationHealthState();

        Assert.False(state.IsReady);
        Assert.Null(state.FailureType);

        state.MarkFailed(new InvalidOperationException("private database details"));

        Assert.False(state.IsReady);
        Assert.Equal(nameof(InvalidOperationException), state.FailureType);

        state.MarkSucceeded();

        Assert.True(state.IsReady);
        Assert.Null(state.FailureType);
    }
}
