using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HuntersAccord.Core.Diagnostics;
using HuntersAccord.Launcher.Localization;
using HuntersAccord.Launcher.ViewModels;

namespace HuntersAccord.Launcher.Views;

public partial class LogsPage : UserControl
{
    private LogsViewModel? _model;
    private int _copy;

    public LogsPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_model is not null) _model.FollowEnd -= FollowEnd;
            _model = DataContext as LogsViewModel;
            if (_model is not null) _model.FollowEnd += FollowEnd;
        };
    }

    private void FollowEnd() => Dispatcher.UIThread.Post(() =>
    {
        if (IsEffectivelyVisible && _model is { AutoScroll: true, HasRows: true })
            Entries.ScrollIntoView(_model.Rows.Count - 1);
    }, DispatcherPriority.Loaded);

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || e.KeyModifiers != KeyModifiers.Control) return;
        e.Handled = true;
        OnCopy(sender, e);
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (_model is not { HasRows: true } model) return;
        var request = ++_copy;
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard ?? throw new InvalidOperationException();
            await clipboard.SetTextAsync(LogLine.CopyText(model.Rows, Entries.SelectedItems?.Cast<LogLine>()));
            Feedback.Text = Localizer.Instance["Logs.Copied"];
        }
        catch (Exception)
        {
            Feedback.Text = Localizer.Instance["Logs.CopyFailed"];
        }
        await Task.Delay(2000);
        if (request == _copy) Feedback.Text = "";
    }
}
