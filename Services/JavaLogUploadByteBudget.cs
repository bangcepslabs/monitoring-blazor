namespace Monitoring.Blazor.Services;

internal sealed class JavaLogUploadByteBudget
{
    private long _remainingBytes;

    internal JavaLogUploadByteBudget(long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        _remainingBytes = maxBytes;
    }

    internal Stream Wrap(Stream source)
        => new BudgetedReadStream(source, this);

    private int GetReadLength(int requestedLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(requestedLength);
        if (requestedLength == 0)
        {
            return 0;
        }

        var remaining = Interlocked.Read(ref _remainingBytes);
        return remaining >= requestedLength
            ? requestedLength
            : (int)remaining + 1;
    }

    private void RecordRead(int bytesRead)
    {
        while (bytesRead > 0)
        {
            var remaining = Interlocked.Read(ref _remainingBytes);
            if (bytesRead > remaining)
            {
                throw new JavaLogUploadSizeExceededException();
            }

            if (Interlocked.CompareExchange(ref _remainingBytes, remaining - bytesRead, remaining) == remaining)
            {
                return;
            }
        }
    }

    private sealed class BudgetedReadStream(Stream source, JavaLogUploadByteBudget budget) : Stream
    {
        private readonly Stream _source = source ?? throw new ArgumentNullException(nameof(source));
        private bool _disposed;

        public override bool CanRead => !_disposed && _source.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var allowedCount = budget.GetReadLength(count);
            var bytesRead = _source.Read(buffer, offset, allowedCount);
            budget.RecordRead(bytesRead);
            return bytesRead;
        }

        public override int Read(Span<byte> buffer)
        {
            var allowedCount = budget.GetReadLength(buffer.Length);
            var bytesRead = _source.Read(buffer[..allowedCount]);
            budget.RecordRead(bytesRead);
            return bytesRead;
        }

        public override async Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            var allowedCount = budget.GetReadLength(count);
            var bytesRead = await _source.ReadAsync(buffer, offset, allowedCount, cancellationToken);
            budget.RecordRead(bytesRead);
            return bytesRead;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var allowedCount = budget.GetReadLength(buffer.Length);
            var bytesRead = await _source.ReadAsync(buffer[..allowedCount], cancellationToken);
            budget.RecordRead(bytesRead);
            return bytesRead;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _source.Dispose();
                _disposed = true;
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                await _source.DisposeAsync();
                _disposed = true;
            }

            GC.SuppressFinalize(this);
        }
    }
}

internal sealed class JavaLogUploadSizeExceededException()
    : IOException("The combined Java log upload size exceeds the configured limit.");
