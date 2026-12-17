using System.Text;
using System.Text.RegularExpressions;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class JavaLogParserService
{
    public const int MaxParsedEntries = 250_000;
    private const int MaxMessageCharacters = 1024 * 1024;
    private static readonly TimeSpan RegexMatchTimeout = TimeSpan.FromSeconds(1);

    private static readonly Regex SpringPattern = new(
        @"^(?<timestamp>\d{4}-\d{2}-\d{2}[T\s]\d{2}:\d{2}:\d{2}(?:[.,]\d{3})?)\s+(?<level>TRACE|DEBUG|INFO|WARN|WARNING|ERROR|FATAL)\s+(?<pid>\d+)?\s*---\s+\[(?<thread>[^\]]+)\]\s+(?<logger>[\w.$-]+)\s*:\s*(?<message>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase,
        RegexMatchTimeout);

    private static readonly Regex StandardPattern = new(
        @"^(?<timestamp>\d{4}-\d{2}-\d{2}[T\s]\d{2}:\d{2}:\d{2}(?:[.,]\d{3})?)\s+(?<level>TRACE|DEBUG|INFO|WARN|WARNING|ERROR|FATAL)\s+\[(?<thread>[^\]]+)\]\s+(?<logger>[\w.$-]+)\s*[-:]\s*(?<message>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase,
        RegexMatchTimeout);

    private static readonly Regex TomcatPattern = new(
        @"^(?<timestamp>[A-Z][a-z]{2}\s+\d{1,2},\s+\d{4}\s+\d{1,2}:\d{2}:\d{2}\s+[AP]M)\s+(?<logger>[\w.$-]+)\s+(?<level>TRACE|DEBUG|INFO|WARN|WARNING|ERROR|FATAL):\s*(?<message>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase,
        RegexMatchTimeout);

    public List<JavaLogEntry> ParseLines(IEnumerable<string> lines, string sourceFile)
    {
        var entries = new List<JavaLogEntry>();
        JavaLogEntry? current = null;
        StringBuilder? currentMessage = null;

        foreach (var raw in lines)
        {
            ProcessLine(raw, sourceFile, entries, ref current, ref currentMessage, MaxParsedEntries);
        }

        FinalizeCurrentMessage(current, currentMessage);
        return entries;
    }

    public async Task<List<JavaLogEntry>> ParseAsync(
        TextReader reader,
        string sourceFile,
        int maxEntries = MaxParsedEntries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegative(maxEntries);

        var entries = new List<JavaLogEntry>();
        JavaLogEntry? current = null;
        StringBuilder? currentMessage = null;

        await foreach (var raw in BoundedTextLineReader.ReadLinesAsync(
            reader,
            BoundedTextLineReader.DefaultMaxLineCharacters,
            cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProcessLine(raw, sourceFile, entries, ref current, ref currentMessage, maxEntries);
        }

        cancellationToken.ThrowIfCancellationRequested();
        FinalizeCurrentMessage(current, currentMessage);
        return entries;
    }

    private static void ProcessLine(
        string raw,
        string sourceFile,
        List<JavaLogEntry> entries,
        ref JavaLogEntry? current,
        ref StringBuilder? currentMessage,
        int maxEntries)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var line = raw.TrimEnd();
        if (LooksLikeContinuation(line) && current is not null)
        {
            AppendContinuation(current, ref currentMessage, line.Trim(), Environment.NewLine);
            return;
        }

        if (TryParseLine(line, sourceFile, out var entry))
        {
            if (entries.Count >= maxEntries)
            {
                throw new JavaLogEntryLimitExceededException(maxEntries);
            }

            FinalizeCurrentMessage(current, currentMessage);
            current = entry;
            currentMessage = new StringBuilder(entry.Message);
            entries.Add(entry);
            return;
        }

        if (current is not null)
        {
            AppendContinuation(current, ref currentMessage, line.Trim(), " ");
        }
    }

    private static void AppendContinuation(
        JavaLogEntry current,
        ref StringBuilder? currentMessage,
        string text,
        string separator)
    {
        currentMessage ??= new StringBuilder(current.Message);
        var separatorLength = currentMessage.Length > 0 ? separator.Length : 0;
        if ((long)currentMessage.Length + separatorLength + text.Length > MaxMessageCharacters)
        {
            throw new JavaLogMessageLimitExceededException(MaxMessageCharacters);
        }

        if (currentMessage.Length > 0)
        {
            currentMessage.Append(separator);
        }

        currentMessage.Append(text);
    }

    private static void FinalizeCurrentMessage(JavaLogEntry? current, StringBuilder? currentMessage)
    {
        if (current is not null && currentMessage is not null)
        {
            current.Message = currentMessage.ToString();
        }
    }

    private static bool TryParseLine(string line, string sourceFile, out JavaLogEntry entry)
    {
        var match = SpringPattern.Match(line);
        if (!match.Success)
        {
            match = StandardPattern.Match(line);
        }

        if (!match.Success)
        {
            match = TomcatPattern.Match(line);
        }

        if (!match.Success)
        {
            entry = new JavaLogEntry();
            return false;
        }

        entry = new JavaLogEntry
        {
            Timestamp = match.Groups["timestamp"].Value.Trim(),
            Level = NormalizeLevel(match.Groups["level"].Value),
            Thread = match.Groups["thread"].Success ? match.Groups["thread"].Value.Trim() : string.Empty,
            Logger = match.Groups["logger"].Success ? match.Groups["logger"].Value.Trim() : string.Empty,
            Message = match.Groups["message"].Success ? match.Groups["message"].Value.Trim() : string.Empty,
            SourceFile = sourceFile
        };

        return true;
    }

    private static bool LooksLikeContinuation(string line)
        => line.StartsWith(' ') || line.StartsWith('\t') || line.StartsWith("at ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Caused by:", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeLevel(string? level)
    {
        if (string.IsNullOrWhiteSpace(level))
        {
            return "INFO";
        }

        var normalized = level.Trim().ToUpperInvariant();
        return normalized == "WARNING" ? "WARN" : normalized;
    }
}

public sealed class JavaLogEntryLimitExceededException(int limit)
    : Exception($"Java log upload exceeded the maximum of {limit:N0} parsed entries.")
{
    public int Limit { get; } = limit;
}

public sealed class JavaLogMessageLimitExceededException(int limit)
    : Exception($"A Java log event exceeded the maximum message length of {limit:N0} characters.")
{
    public int Limit { get; } = limit;
}
