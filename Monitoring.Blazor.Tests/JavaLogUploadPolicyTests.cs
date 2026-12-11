using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class JavaLogUploadPolicyTests
{
    [Fact]
    public void ValidateFileCount_RejectsSelectionsAboveTheSupportedLimit()
    {
        Assert.Equal(JavaLogUploadFailure.None, JavaLogUploadPolicy.ValidateFileCount(JavaLogUploadPolicy.MaxFiles));
        Assert.Equal(JavaLogUploadFailure.TooManyFiles, JavaLogUploadPolicy.ValidateFileCount(JavaLogUploadPolicy.MaxFiles + 1));
    }

    [Fact]
    public void ValidateTotalBytes_AllowsTheExactLimitAndRejectsAnOverflowingBatch()
    {
        Assert.Equal(JavaLogUploadFailure.None, JavaLogUploadPolicy.ValidateTotalBytes([JavaLogUploadPolicy.MaxTotalBytes]));
        Assert.Equal(JavaLogUploadFailure.TotalSizeExceeded, JavaLogUploadPolicy.ValidateTotalBytes([JavaLogUploadPolicy.MaxTotalBytes, 1]));
        Assert.Equal(JavaLogUploadFailure.TotalSizeExceeded, JavaLogUploadPolicy.ValidateTotalBytes([long.MaxValue]));
    }
}
