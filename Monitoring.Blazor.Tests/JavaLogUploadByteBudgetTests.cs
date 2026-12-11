using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class JavaLogUploadByteBudgetTests
{
    [Fact]
    public async Task Wrap_AllowsReadsUpToTheSharedBudgetAcrossFiles()
    {
        var budget = new JavaLogUploadByteBudget(5);
        await using var first = budget.Wrap(new MemoryStream([1, 2, 3]));
        await using var second = budget.Wrap(new MemoryStream([4, 5]));
        await using var firstCopy = new MemoryStream();
        await using var secondCopy = new MemoryStream();

        await first.CopyToAsync(firstCopy);
        await second.CopyToAsync(secondCopy);

        Assert.Equal(new byte[] { 1, 2, 3 }, firstCopy.ToArray());
        Assert.Equal(new byte[] { 4, 5 }, secondCopy.ToArray());
    }

    [Fact]
    public async Task Wrap_RejectsTheFirstByteBeyondTheSharedBudget()
    {
        var budget = new JavaLogUploadByteBudget(5);
        await using var first = budget.Wrap(new MemoryStream([1, 2, 3]));
        await using var second = budget.Wrap(new MemoryStream([4, 5, 6]));
        await using var firstCopy = new MemoryStream();
        await using var secondCopy = new MemoryStream();

        await first.CopyToAsync(firstCopy);
        await Assert.ThrowsAsync<JavaLogUploadSizeExceededException>(async () => await second.CopyToAsync(secondCopy));

        Assert.Equal(new byte[] { 1, 2, 3 }, firstCopy.ToArray());
        Assert.Empty(secondCopy.ToArray());
    }

    [Fact]
    public async Task Wrap_SupportsBudgetsLargerThanAReadBuffer()
    {
        var budget = new JavaLogUploadByteBudget(long.MaxValue);
        await using var stream = budget.Wrap(new MemoryStream([1, 2, 3]));
        await using var copy = new MemoryStream();

        await stream.CopyToAsync(copy);

        Assert.Equal(new byte[] { 1, 2, 3 }, copy.ToArray());
    }
}
