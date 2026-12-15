using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Components.Forms;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class IisLogPreviewService(IisLogWorkspaceStore workspaceStore)
{
    private const int ParseBatchSize = 500;
    private const int ParseBatchCharacterLimit = 4 * 1024 * 1024;
    public const int MaxLineCharacters = 1024 * 1024;
    public const int MaxAggregateGroups = 500_000;
    private const long MaxPreviewCharacters = 16L * 1024 * 1024;
    private static readonly SemaphoreSlim ParseGate = new(1, 1);
    public const int MaxPreviewRows = 50_000;

    public sealed record ParseResult(
        string WorkspaceId,
        List<ParsedLogRow> PreviewRows,
        List<LogIpAggregate> Aggregates,
        long TotalRows,
        bool IsPreviewTruncated);

    public async Task<ParseResult> ParseFilesAsync(
        IReadOnlyList<IBrowserFile> files,
        long maxFileSize,
        DateTime fallbackUtc,
        Func<string, double, Task> reportProgressAsync,
        CancellationToken cancellationToken,
        string ownerId,
        bool retainPreviewRows = true,
        bool retainAggregates = true,
        bool createWorkspaceOnlyWhenTruncated = true)
    {
        await reportProgressAsync("Waiting for another IIS log batch to finish", 0);
        await ParseGate.WaitAsync(cancellationToken);
        try
        {
            return await ParseFilesCoreAsync(
                files,
                maxFileSize,
                fallbackUtc,
                reportProgressAsync,
                cancellationToken,
                ownerId,
                retainPreviewRows,
                retainAggregates,
                createWorkspaceOnlyWhenTruncated);
        }
        finally
        {
            ParseGate.Release();
        }
    }

    private async Task<ParseResult> ParseFilesCoreAsync(
        IReadOnlyList<IBrowserFile> files,
        long maxFileSize,
        DateTime fallbackUtc,
        Func<string, double, Task> reportProgressAsync,
        CancellationToken cancellationToken,
        string ownerId,
        bool retainPreviewRows,
        bool retainAggregates,
        bool createWorkspaceOnlyWhenTruncated)
    {
        var state = new ParseState(retainPreviewRows, retainAggregates);
        var totalBytes = files.Sum(file => (long)file.Size);
        var bytesBefore = 0L;

        async Task<IisLogWorkspaceStore.WorkspaceWriter> EnsureWorkspaceWriterAsync()
        {
            state.WorkspaceWriter ??= await workspaceStore.CreateAsync(totalBytes, fallbackUtc, cancellationToken, ownerId);
            return state.WorkspaceWriter;
        }

        try
        {
            if (!createWorkspaceOnlyWhenTruncated)
            {
                await EnsureWorkspaceWriterAsync();
            }

            for (var index = 0; index < files.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = files[index];
                await reportProgressAsync($"Parsing {file.Name}", 5 + (index * 80.0 / Math.Max(files.Count, 1)));

                await ParseFileAsync(
                    file,
                    bytesBefore,
                    totalBytes,
                    maxFileSize,
                    fallbackUtc,
                    state,
                    EnsureWorkspaceWriterAsync,
                    reportProgressAsync,
                    cancellationToken);
                bytesBefore += file.Size;
            }

            if (state.WorkspaceWriter is not null)
            {
                await reportProgressAsync("Building searchable log workspace", 88);
                await state.WorkspaceWriter.CompleteAsync(cancellationToken);
                await reportProgressAsync("Workspace ready", 94);
            }
            else
            {
                await reportProgressAsync("Preview ready", 94);
            }

            return new ParseResult(
                state.WorkspaceWriter?.Id ?? string.Empty,
                state.PreviewRows,
                state.Aggregates.Values.ToList(),
                state.TotalRows,
                state.TotalRows > state.PreviewRows.Count);
        }
        finally
        {
            if (state.WorkspaceWriter is not null)
            {
                await state.WorkspaceWriter.DisposeAsync();
            }
        }
    }

    private async Task ParseFileAsync(
        IBrowserFile file,
        long bytesBefore,
        long totalBytes,
        long maxFileSize,
        DateTime fallbackUtc,
        ParseState state,
        Func<Task<IisLogWorkspaceStore.WorkspaceWriter>> ensureWorkspaceWriterAsync,
        Func<string, double, Task> reportProgressAsync,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>(ParseBatchSize);
        var batchCharacters = 0;
        string[]? fieldOrder = null;
        var lastProgress = -1;

        await using var stream = file.OpenReadStream(maxFileSize, cancellationToken);
        using var reader = new StreamReader(stream);

        async Task ProcessAndAppendBatchAsync(List<string> batch)
        {
            var previewRowsBeforeBatch = state.PreviewRows.Count;
            var rows = ProcessBatch(batch, ref fieldOrder, state, fallbackUtc);
            if (state.WorkspaceWriter is { } currentWriter)
            {
                await currentWriter.AppendAsync(rows, cancellationToken);
            }
            else if (state.TotalRows > state.PreviewRows.Count)
            {
                var writer = await ensureWorkspaceWriterAsync();
                await writer.AppendAsync(state.PreviewRows, cancellationToken);
                var previewRowsAddedFromBatch = state.PreviewRows.Count - previewRowsBeforeBatch;
                if (previewRowsAddedFromBatch < rows.Count)
                {
                    await writer.AppendAsync(rows.Skip(previewRowsAddedFromBatch).ToList(), cancellationToken);
                }
            }
        }

        await foreach (var line in ReadBoundedLinesAsync(reader, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            lines.Add(line);
            batchCharacters += line.Length;
            if (totalBytes > 0)
            {
                var fraction = Math.Clamp((bytesBefore + stream.Position) / (double)totalBytes, 0, 1);
                var current = 5 + (int)(fraction * 80);
                if (current != lastProgress)
                {
                    lastProgress = current;
                    await reportProgressAsync($"Parsing {file.Name}", current);
                }
            }

            if (lines.Count >= ParseBatchSize || batchCharacters >= ParseBatchCharacterLimit)
            {
                await ProcessAndAppendBatchAsync(lines);
                lines.Clear();
                batchCharacters = 0;
            }
        }

        if (lines.Count > 0)
        {
            await ProcessAndAppendBatchAsync(lines);
        }
    }

    private static async IAsyncEnumerable<string> ReadBoundedLinesAsync(
        StreamReader reader,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        const int bufferSize = 8 * 1024;
        var buffer = ArrayPool<char>.Shared.Rent(bufferSize);
        var line = new StringBuilder();
        var hasCharacters = false;
        var skipLineFeed = false;

        try
        {
            while (true)
            {
                var count = await reader.ReadAsync(buffer.AsMemory(0, bufferSize), cancellationToken);
                if (count == 0)
                {
                    if (hasCharacters)
                    {
                        yield return line.ToString();
                    }

                    yield break;
                }

                for (var index = 0; index < count; index++)
                {
                    var character = buffer[index];
                    if (skipLineFeed)
                    {
                        skipLineFeed = false;
                        if (character == '\n')
                        {
                            continue;
                        }
                    }

                    if (character is '\r' or '\n')
                    {
                        yield return line.ToString();
                        line.Clear();
                        hasCharacters = false;
                        skipLineFeed = character == '\r';
                        continue;
                    }

                    if (line.Length >= MaxLineCharacters)
                    {
                        throw new LogLineLimitExceededException(MaxLineCharacters);
                    }

                    line.Append(character);
                    hasCharacters = true;
                }
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    private static List<ParsedLogRow> ProcessBatch(
        IEnumerable<string> lines,
        ref string[]? fieldOrder,
        ParseState state,
        DateTime fallbackUtc)
    {
        var rows = ApacheLogParser.ParseLines(lines, ref fieldOrder);
        if (state.RetainAggregates)
        {
            IisLogAggregationService.AddRows(state.Aggregates, rows, fallbackUtc);
            if (state.Aggregates.Count > MaxAggregateGroups)
            {
                throw new LogAggregateLimitExceededException(MaxAggregateGroups);
            }
        }

        state.TotalRows += rows.Count;

        if (state.CanAddPreview)
        {
            foreach (var row in rows)
            {
                var rowCharacters = (long)row.Date.Length + row.Time.Length + row.Ip.Length + row.Method.Length + row.Uri.Length + row.Status.Length + row.Referrer.Length + row.UserAgent.Length;
                if (state.PreviewRows.Count >= MaxPreviewRows || state.PreviewCharacters + rowCharacters > MaxPreviewCharacters)
                {
                    state.CanAddPreview = false;
                    break;
                }

                state.PreviewRows.Add(row);
                state.PreviewCharacters += rowCharacters;
            }
        }

        return rows;
    }

    private sealed class ParseState(bool retainPreviewRows, bool retainAggregates)
    {
        public List<ParsedLogRow> PreviewRows { get; } = retainPreviewRows ? new(MaxPreviewRows) : [];
        public Dictionary<(DateOnly LogDate, string Ip), LogIpAggregate> Aggregates { get; } = [];
        public bool RetainAggregates { get; } = retainAggregates;
        public IisLogWorkspaceStore.WorkspaceWriter? WorkspaceWriter { get; set; }
        public long TotalRows { get; set; }
        public long PreviewCharacters { get; set; }
        public bool CanAddPreview { get; set; } = retainPreviewRows;
    }
}

public sealed class LogLineLimitExceededException(int limit)
    : Exception($"A log line exceeded the maximum of {limit:N0} characters.")
{
    public int Limit { get; } = limit;
}
