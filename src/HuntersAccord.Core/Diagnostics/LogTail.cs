using System.Text;

namespace HuntersAccord.Core.Diagnostics;

public enum LogLevel { Info, Warning, Error }

public sealed class LogLine(string text, LogLevel level)
{
    public string Text { get; } = text;
    public LogLevel Level { get; } = level;
    public bool IsWarning => Level == LogLevel.Warning;
    public bool IsError => Level == LogLevel.Error;

    public bool Matches(string search, LogLevel? filter) =>
        (filter is null || Level == filter) && Text.Contains(search, StringComparison.OrdinalIgnoreCase);

    /// <summary>Keep file order, including distinct rows with identical text.</summary>
    public static string CopyText(IEnumerable<LogLine> visible, IEnumerable<LogLine>? selected)
    {
        var selection = selected?.ToHashSet();
        var rows = selection is { Count: > 0 } ? visible.Where(selection.Contains) : visible;
        return string.Join(Environment.NewLine, rows.Select(row => row.Text));
    }
}

/// <summary>One writer at a time. No open handle between polls, including when the game rotates its log.</summary>
public sealed class LogTail(string path, int? modProcessId = null)
{
    public const int MaxLines = 3000;
    private const int MaxRead = 1024 * 1024;
    private const int MaxCharacters = 2 * 1024 * 1024;
    private int _characters;
    private readonly Queue<LogLine> _lines = new();
    private readonly byte[] _anchor = new byte[64];
    private long _end;
    private int _anchorSize;
    private byte[] _partial = [];
    private LogLevel _level;
    private bool _include = modProcessId is null;

    public string Path { get; } = path;

    /// <summary>Returns a bounded snapshot on change. Read the end first on initial open or after a long pause.</summary>
    public LogLine[]? Read()
    {
        using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = stream.Length;
        // A truncated/replaced file may have grown beyond the previous offset between polls.
        var reset = length < _end || length - _end > MaxRead || !SameEnd(stream);
        if (!reset && length == _end) return null;
        var start = reset ? Math.Max(0, length - MaxRead) : _end;
        var prefix = reset ? 0 : _partial.Length;
        var bytes = new byte[prefix + (int)(length - start)];
        if (prefix != 0) _partial.CopyTo(bytes, 0);
        stream.Position = start;
        stream.ReadExactly(bytes.AsSpan(prefix));
        var size = (int)Math.Min(length, _anchor.Length);
        stream.Position = length - size;
        stream.ReadExactly(_anchor.AsSpan(0, size));
        _anchorSize = size;
        _end = length;
        if (reset)
        {
            _lines.Clear();
            _characters = 0;
            _level = LogLevel.Info;
            _include = modProcessId is null;
        }

        var rest = bytes.AsSpan();
        var skipFragment = start > 0 && reset;
        int end;
        while ((end = rest.IndexOf((byte)'\n')) >= 0)
        {
            if (!skipFragment && Parse(rest[..end]) is { } line)
            {
                _lines.Enqueue(line);
                _characters += line.Text.Length;
                while (_lines.Count > MaxLines || _characters > MaxCharacters)
                    _characters -= _lines.Dequeue().Text.Length;
            }
            skipFragment = false;
            rest = rest[(end + 1)..];
        }

        // Keep bytes, not a decoded fragment. A poll may split a UTF-8 character, or a crash may leave no newline.
        _partial = rest.Length > MaxRead ? rest[^MaxRead..].ToArray() : rest.ToArray();
        if (_partial.Length != 0 && Parse(_partial) is { } last)
            return [.. _lines.Skip(Math.Max(0, _lines.Count + 1 - MaxLines)), last];
        return _lines.ToArray();
    }

    private bool SameEnd(FileStream stream)
    {
        if (_anchorSize == 0) return true;
        Span<byte> actual = stackalloc byte[_anchorSize];
        stream.Position = _end - _anchorSize;
        stream.ReadExactly(actual);
        return actual.SequenceEqual(_anchor.AsSpan(0, _anchorSize));
    }

    private LogLine? Parse(ReadOnlySpan<byte> bytes)
    {
        var text = Encoding.UTF8.GetString(bytes).TrimEnd('\r').TrimStart('\uFEFF');
        var span = text.AsSpan();
        // ha-mod.log can contain earlier runs. Stack traces inherit the preceding PID and level.
        if (span.Length > 14 && span[2] == ':' && span[5] == ':' && span[13] == '[' &&
            span.IndexOf("] [") is var pidEnd && pidEnd > 14 && int.TryParse(span[14..pidEnd], out var pid))
        {
            _include = modProcessId is null || modProcessId == pid;
            span = span[(pidEnd + 3)..];
            if (span.IndexOf(']') is var end && end >= 0) _level = Severity(span[..end]);
        }
        else if (span.IndexOf("] <") is var tag && tag >= 0)
        {
            // shadPS4: [component] <Warning> ...
            span = span[(tag + 3)..];
            if (span.IndexOf('>') is var end && end >= 0) _level = Severity(span[..end]);
        }
        return _include ? new LogLine(text, _level) : null;
    }

    private static LogLevel Severity(ReadOnlySpan<char> tag) => tag switch
    {
        "ERROR" or "Error" or "Critical" or "Fatal" => LogLevel.Error,
        "WARN" or "WARNING" or "Warning" => LogLevel.Warning,
        _ => LogLevel.Info,
    };
}
