using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IpBatchInputLimitsTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(8191, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public void IsWithinLimit_UsesInclusiveCharacterBoundary(int length, bool expected)
    {
        var input = new string('1', length);

        Assert.Equal(expected, IpBatchInputLimits.IsWithinLimit(input));
    }

    [Fact]
    public void IsWithinLimit_AcceptsNullAsEmptyInput()
    {
        Assert.True(IpBatchInputLimits.IsWithinLimit(null));
    }
}
