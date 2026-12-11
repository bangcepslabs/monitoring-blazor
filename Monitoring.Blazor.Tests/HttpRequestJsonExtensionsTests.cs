using Microsoft.AspNetCore.Http;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class HttpRequestJsonExtensionsTests
{
    [Fact]
    public async Task ReadJsonOrNullAsync_ReturnsNullForMalformedJson()
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream("{\"value\":"u8.ToArray());

        var result = await context.Request.ReadJsonOrNullAsync<TestPayload>();

        Assert.Null(result);
    }

    [Fact]
    public async Task ReadJsonOrNullAsync_PropagatesRequestCancellationToBodyRead()
    {
        using var cancellation = new CancellationTokenSource();
        var body = new BlockingReadStream();
        var context = new DefaultHttpContext { RequestAborted = cancellation.Token };
        context.Request.ContentType = "application/json";
        context.Request.Body = body;

        var read = context.Request.ReadJsonOrNullAsync<TestPayload>().AsTask();
        var suppliedToken = await body.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancellation.Cancel();

        Assert.True(suppliedToken.CanBeCanceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    private sealed record TestPayload(string Value);

    private sealed class BlockingReadStream : Stream
    {
        public TaskCompletionSource<CancellationToken> ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadStarted.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ReadStarted.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
    }
}
