using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace Monitoring.Blazor.Services;

internal static class BoundedTextLineReader
{
    internal const int DefaultMaxLineCharacters = 1024 * 1024;

    internal static async IAsyncEnumerable<string> ReadLinesAsync(
        TextReader reader,
        int maxLineCharacters,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        Func<int, TextLineLimitExceededException>? createLimitException = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineCharacters);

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

                    if (line.Length >= maxLineCharacters)
                    {
                        throw createLimitException?.Invoke(maxLineCharacters)
                            ?? new TextLineLimitExceededException(maxLineCharacters);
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
}

public class TextLineLimitExceededException(int limit)
    : Exception($"A text line exceeded the maximum length of {limit:N0} characters.")
{
    public int Limit { get; } = limit;
}

public sealed class LogLineLimitExceededException(int limit)
    : TextLineLimitExceededException(limit);
