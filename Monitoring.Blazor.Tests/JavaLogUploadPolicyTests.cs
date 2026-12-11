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
}
