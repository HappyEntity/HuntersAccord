using System.Text;
using HuntersAccord.Core.Diagnostics;

namespace HuntersAccord.Core.Tests;

public sealed class LogTailTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    [Fact]
    public void Copy_uses_file_order_and_only_selected_occurrences_or_all_visible_when_unselected()
    {
        File.WriteAllText(_path, "same\nother\nsame\nignored\n");
        var rows = new LogTail(_path).Read()![..3];
        Assert.Equal($"other{Environment.NewLine}same", LogLine.CopyText(rows, [rows[2], rows[1]]));
        Assert.Equal(string.Join(Environment.NewLine, "same", "other", "same"), LogLine.CopyText(rows, []));
    }

    [Fact]
    public void Very_long_lines_also_have_a_memory_limit()
    {
        var tail = new LogTail(_path);
        for (var i = 0; i < 4; i++)
        {
            File.AppendAllText(_path, new string('x', 800000) + i + "\n");
            var snapshot = tail.Read()!;
            Assert.InRange(snapshot.Length, 1, 2);
            Assert.EndsWith(i.ToString(), snapshot[^1].Text);
        }
    }

    [Fact]
    public void Mod_keeps_only_this_process_and_includes_the_stack_in_error_search()
    {
        File.WriteAllText(_path, "00:00:00.000 [40] [INFO] previous\n00:00:01.001 [42] [ERROR] Failed\r\n   at World.Sync()\r\n" +
            "00:00:01.002 [41] [ERROR] other\n   at Another()\n00:00:01.003 [42] [INFO] OK\n");
        var lines = new LogTail(_path, 42).Read()!;
        Assert.Equal(3, lines.Length);
        Assert.True(lines[0].IsError);
        Assert.True(lines[1].Matches("world.sync", LogLevel.Error));
        Assert.False(lines[1].Matches("another", null));
        Assert.True(lines[2].Matches("", LogLevel.Info));
        Assert.False(lines[2].Matches("OK", LogLevel.Warning));
    }

    [Fact]
    public void Polling_preserves_old_rows_and_reassembles_split_utf8_and_crlf()
    {
        var tail = new LogTail(_path);
        using var writer = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        writer.Write("[Kernel] <Warning> warmup\n[Loader] <Critical> "u8);
        var chars = Encoding.UTF8.GetBytes("Ошибка\r");
        writer.Write(chars.AsSpan(0, 1));
        writer.Flush();
        var first = tail.Read()!;
        Assert.True(first[0].IsWarning);
        Assert.Null(tail.Read());
        writer.Write(chars.AsSpan(1));
        writer.Flush();
        var fragment = tail.Read()!;
        Assert.Equal("[Loader] <Critical> Ошибка", fragment[1].Text);
        writer.Write("\n[Loader] <Info> next\n"u8);
        writer.Flush();
        var last = tail.Read()!;
        Assert.Same(first[0], last[0]);
        Assert.Equal(3, last.Length);
        Assert.True(last[1].IsError);
        Assert.Equal(fragment[1].Text, last[1].Text);
        Assert.Equal(LogLevel.Info, last[2].Level);
        Assert.Null(tail.Read());
    }

    [Fact]
    public void Handles_truncation_replacement_and_a_missing_file_between_polls()
    {
        var tail = new LogTail(_path);
        File.WriteAllText(_path, "[Kernel] <Error> old\n");
        Assert.True(Assert.Single(tail.Read()!).IsError);
        File.WriteAllText(_path, "");
        Assert.Empty(tail.Read()!);
        File.WriteAllText(_path, "new\n");
        Assert.Equal(LogLevel.Info, Assert.Single(tail.Read()!).Level);
        File.Delete(_path);
        Assert.Throws<FileNotFoundException>(() => tail.Read());
        File.WriteAllText(_path, "replaced and already larger\n");
        Assert.Equal("replaced and already larger", Assert.Single(tail.Read()!).Text);
    }

    [Fact]
    public void A_busy_file_is_bounded_even_after_a_long_pause()
    {
        var tail = new LogTail(_path);
        File.WriteAllText(_path, "initial\n");
        Assert.Single(tail.Read()!);
        File.AppendAllLines(_path, Enumerable.Range(0, 15000).Select(i => $"{new string('a', 100)} {i}"));
        var lines = tail.Read()!;
        Assert.Equal(LogTail.MaxLines, lines.Length);
        Assert.EndsWith(" 12000", lines[0].Text);
        File.AppendAllText(_path, "last line");
        var after = tail.Read()!;
        Assert.Equal(LogTail.MaxLines, after.Length);
        Assert.Same(lines[1], after[0]);
        Assert.Equal("last line", after[^1].Text);
    }

    public void Dispose() => File.Delete(_path);
}
