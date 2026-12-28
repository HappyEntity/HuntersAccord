using Avalonia.Collections;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HuntersAccord.Core;
using HuntersAccord.Core.Diagnostics;
using HuntersAccord.Core.Emulator;
using HuntersAccord.Launcher.Localization;
using HuntersAccord.Platform;

namespace HuntersAccord.Launcher.ViewModels;

public sealed partial class LogsViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<int, int> _players = [];
    private LogTail? _reader;
    private LogLine[] _lines = [];
    private bool _active, _reading, _pending;
    private bool _withMod;

    public LogsViewModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => RequestRead();
    }

    [ObservableProperty] public partial bool Available { get; private set; }
    [ObservableProperty] public partial bool Crashed { get; private set; }
    [ObservableProperty] public partial bool HasSecondPlayer { get; private set; }
    [ObservableProperty] public partial int PlayerIndex { get; set; }
    [ObservableProperty] public partial int SourceIndex { get; set; }
    [ObservableProperty] public partial int LevelIndex { get; set; }
    [ObservableProperty] public partial string? Search { get; set; }
    [ObservableProperty] public partial bool AutoScroll { get; set; } = true;
    [ObservableProperty] public partial bool HasRows { get; private set; }
    [ObservableProperty] public partial string FileName { get; private set; } = "";
    public LocText Empty { get; } = new("Logs.Waiting");
    public LocText Count { get; } = new("Logs.Count", 0, 0);
    public AvaloniaList<LogLine> Rows { get; } = [];
    public event Action? FollowEnd;

    public void Start(int player, int processId, bool withMod)
    {
        if (_players.Count == 0)
        {
            _withMod = withMod;
            Crashed = false;
            PlayerIndex = player - 1;
            SourceIndex = withMod ? 0 : 1;
            LevelIndex = 0;
            Search = null;
            AutoScroll = true;
        }
        _players[player] = processId;
        HasSecondPlayer = _players.Count > 1;
        Available = true;
        if (PlayerIndex + 1 == player) SelectFile();
    }

    public void Finish(bool crashed)
    {
        _timer.Stop();
        Crashed = crashed && Available;
        if (Crashed)
        {
            RequestRead(); // include the last lines flushed at exit
            return;
        }
        Available = false;
        _players.Clear();
        HasSecondPlayer = false;
        _reader = null;
        _lines = [];
        Filter();
    }

    public void Reset()
    {
        if (Crashed) Finish(false);
    }

    public void SetActive(bool active)
    {
        _active = active;
        if (active) RequestRead();
        else _timer.Stop();
    }

    partial void OnSourceIndexChanged(int value) => SelectFile();
    partial void OnPlayerIndexChanged(int value) => SelectFile();
    partial void OnLevelIndexChanged(int value) => Filter();
    partial void OnSearchChanged(string? value) => Filter();
    partial void OnAutoScrollChanged(bool value)
    {
        if (value && HasRows) FollowEnd?.Invoke();
    }

    private void SelectFile()
    {
        if (!_players.TryGetValue(PlayerIndex + 1, out var pid)) return;
        var mod = SourceIndex == 0;
        var path = mod
            ? Path.Combine(AppPaths.LogsDir, PlayerIndex == 0 ? "ha-mod.log" : "ha-mod-2.log")
            : EmulatorProfile.ForPlayer(PlayerIndex + 1).LogFile;
        FileName = Path.GetFileName(path);
        _reader = mod && !_withMod ? null : new LogTail(path, mod ? pid : null);
        if (_reader is null) _timer.Stop();
        _lines = [];
        Filter();
        RequestRead();
    }

    private void RequestRead()
    {
        if (!_active || !Available || _reader is null) return;
        if (!Crashed) _timer.Start();
        if (_reading) _pending = true;
        else _ = ReadAsync(_reader);
    }

    private async Task ReadAsync(LogTail reader)
    {
        _reading = true;
        try
        {
            var snapshot = await Task.Run(reader.Read);
            if (reader != _reader || snapshot is null) return;
            _lines = snapshot;
            Filter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The writer can replace a file between polls. Preserve the last good snapshot.
            if (reader == _reader && _lines.Length == 0 && ex is not (FileNotFoundException or DirectoryNotFoundException))
                Empty.Set("Logs.Unavailable");
        }
        finally
        {
            _reading = false;
            if (_pending)
            {
                _pending = false;
                RequestRead();
            }
        }
    }

    private void Filter()
    {
        LogLevel? level = LevelIndex switch { 1 => LogLevel.Error, 2 => LogLevel.Warning, 3 => LogLevel.Info, _ => null };
        var search = Search?.Trim() ?? "";
        var next = _lines.Where(line => line.Matches(search, level)).ToArray();

        // Preserve the selection and viewport of unchanged rows when the log advances.
        var drop = next.Length > 0 ? Rows.IndexOf(next[0]) : -1;
        if (drop > 0) Rows.RemoveRange(0, drop);
        var same = 0;
        while (same < Rows.Count && same < next.Length && Rows[same] == next[same]) same++;
        if (same < Rows.Count) Rows.RemoveRange(same, Rows.Count - same);
        if (same < next.Length) Rows.AddRange(next[same..]);

        HasRows = Rows.Count > 0;
        Count.Set("Logs.Count", Rows.Count, _lines.Length);
        if (!HasRows) Empty.Set(_lines.Length > 0 ? "Logs.NoMatches" :
            SourceIndex == 0 && !_withMod ? "Logs.NoMod" : Crashed ? "Logs.Empty" : "Logs.Waiting");
        if (_active && HasRows && AutoScroll) FollowEnd?.Invoke();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        var dir = _reader is null ? AppPaths.LogsDir : Path.GetDirectoryName(_reader.Path)!;
        if (Directory.Exists(dir)) PlatformServices.Current.OpenFolder(dir);
    }
}
