using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IpBatchInputParserTests
{
    [Fact]
    public void Parse_SplitsAndClassifiesAddressesWithoutChangingFirstOccurrenceOrder()
    {
        var result = IpBatchInputParser.Parse("192.0.2.1, 192.0.2.1\r\ninvalid\t2001:db8::1");

        Assert.Equal(["192.0.2.1", "2001:db8::1"], result.Inputs);
        Assert.Equal(4, result.OriginalCount);
        Assert.Equal(1, result.InvalidCount);
        Assert.Equal(1, result.DuplicateCount);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Parse_KeepsOnlyFirstTwentyUniqueValidAddresses()
    {
        var input = string.Join('\n', Enumerable.Range(1, 25).Select(index => $"198.51.100.{index}"));

        var result = IpBatchInputParser.Parse(input);

        Assert.Equal(20, result.Inputs.Count);
        Assert.Equal("198.51.100.1", result.Inputs[0]);
        Assert.Equal("198.51.100.20", result.Inputs[^1]);
        Assert.Equal(25, result.OriginalCount);
        Assert.True(result.Truncated);
    }

    [Fact]
    public void Parse_RejectsTokensLongerThanTheSharedAddressLimit()
    {
        var result = IpBatchInputParser.Parse(new string('1', IpBatchInputLimits.MaxAddressLength + 1));

        Assert.Empty(result.Inputs);
        Assert.Equal(1, result.OriginalCount);
        Assert.Equal(1, result.InvalidCount);
    }
}
