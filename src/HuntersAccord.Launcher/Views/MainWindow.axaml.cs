using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using HuntersAccord.Core.Settings;
using HuntersAccord.Launcher.Localization;
using HuntersAccord.Launcher.ViewModels;

namespace HuntersAccord.Launcher.Views;

/// <summary>The launcher's only window, with one page per title bar tab.</summary>
public partial class MainWindow : Window
{
    private const double SceneWidth = 900, SceneHeight = 560;
    private const int PlayTab = 0, PatchesTab = 1, TrophiesTab = 2, SettingsTab = 3, LogsTab = 4;

    /// <summary>Narrower than this, the pages take the 720x480 layout (labels over controls, a narrower column).</summary>
    private const double NarrowBelow = 800;

    private static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(120);

    public MainWindow()
    {
        InitializeComponent();
        Tabs.SelectionChanged += OnTabChanged;
        // The backdrop scene covers the window at any size and stays anchored to the bottom (the city on the edge).
        SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < NarrowBelow;
            Root.Classes.Set("narrow", narrow);
            var scale = Math.Max(e.NewSize.Width / SceneWidth, e.NewSize.Height / SceneHeight);
            Scene.RenderTransform = new ScaleTransform(scale, scale);
        };
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private TrayIcon? _tray;

    internal void AfterGameStart(LauncherAction action)
    {
        if (action == LauncherAction.Close)
        {
            Close();
            return;
        }
        if (action == LauncherAction.MinimizeToTray) MinimizeToTray();
    }

    private bool UseTray => ViewModel is { IsGameRunning: true, SelectedLauncherAction.Value: LauncherAction.MinimizeToTray };

    private void MinimizeToTray()
    {
        if (_tray is not null) return;
        if (!OperatingSystem.IsWindows())
        {
            WindowState = WindowState.Minimized;
            return;
        }

        var show = new NativeMenuItem(Localizer.Instance["Tray.Show"]);
        var exit = new NativeMenuItem(Localizer.Instance["Tray.Exit"]);
        show.Click += (_, _) => ShowLauncher();
        exit.Click += (_, _) => Close();
        _tray = new TrayIcon
        {
            Icon = Icon,
            ToolTipText = Title,
            Menu = new NativeMenu { Items = { show, exit } },
            IsVisible = true,
        };
        _tray.Clicked += (_, _) => ShowLauncher();
        Hide();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty || change.Property == WindowStateProperty) UpdateLogActivity();
        // Windows can also minimize the launcher from the taskbar. Let that transition finish before hiding it.
        if (change.Property == WindowStateProperty && OperatingSystem.IsWindows() && WindowState == WindowState.Minimized && UseTray)
            Dispatcher.UIThread.Post(() =>
            {
                if (IsVisible && WindowState == WindowState.Minimized && UseTray) MinimizeToTray();
            });
    }

    internal void RestoreFromTray()
    {
        if (Tabs.SelectedIndex == LogsTab && ViewModel?.Logs.Available != true) Tabs.SelectedIndex = PlayTab;
        if (_tray is not null) ShowLauncher();
    }

    internal void ShowLauncher()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        _tray?.Dispose();
        _tray = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        ViewModel?.Logs.SetActive(false);
        _tray?.Dispose();
        _tray = null;
        base.OnClosed(e);
    }

    public void ShowPatches() => Tabs.SelectedIndex = PatchesTab;

    public void ShowTrophies() => Tabs.SelectedIndex = TrophiesTab;

    public void ShowSteamSettings()
    {
        SettingsView.ShowSteam();
        Tabs.SelectedIndex = SettingsTab;
    }

    private void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        var tab = Tabs.SelectedIndex;
        if (ViewModel is { } vm)
        {
            if (tab != PatchesTab) vm.Patches.ShowFeaturedDetails = false; // the sections again next time
            if (tab == PatchesTab) PreparePatches(vm);
            if (tab == SettingsTab) PrepareSettings(vm);
            if (tab == TrophiesTab) vm.Trophies.Refresh();
        }
        // Patches and Settings are working pages: night over the title screen, a hairline under the tabs.
        PageVeil.IsVisible = TitleLine.IsVisible = tab != PlayTab;
        Show(PlayView, tab == PlayTab);
        Show(PatchesView, tab == PatchesTab);
        Show(TrophiesView, tab == TrophiesTab);
        Show(SettingsView, tab == SettingsTab);
        Show(LogsView, tab == LogsTab);
        UpdateLogActivity();
    }

    private void UpdateLogActivity() =>
        ViewModel?.Logs.SetActive(IsVisible && WindowState != WindowState.Minimized && Tabs.SelectedIndex == LogsTab);

    private static void Show(Control page, bool visible)
    {
        if (page.IsVisible == visible) return;
        page.IsVisible = visible;
        if (!visible) return;
        page.Transitions = null;
        page.Opacity = 0;
        page.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = FadeIn }];
        page.Opacity = 1;
    }

    private static void PreparePatches(MainWindowViewModel vm)
    {
        vm.Patches.Game = vm.Game.SelectedInstall?.Install;
        vm.Patches.RefreshKeys();
    }

    private void PrepareSettings(MainWindowViewModel vm)
    {
        vm.Backups.Refresh();
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
            vm.Display.LimitToScreen(screen.Bounds.Width, screen.Bounds.Height);
        vm.Display.RefreshHotkeys();
        _ = vm.Display.RefreshCacheAsync();
    }

    /// <summary>Esc: from the 60 FPS (Hunters' Accord) page back to the patches, from another tab back to Play.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        if (Tabs.SelectedIndex == PatchesTab && ViewModel is { Patches.ShowFeaturedDetails: true } vm)
            vm.Patches.ShowFeaturedDetails = false;
        else if (Tabs.SelectedIndex != PlayTab)
            Tabs.SelectedIndex = PlayTab;
        else
            return;
        e.Handled = true;
    }

    private void OnTitlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void OnMinimize(object? sender, RoutedEventArgs e)
    {
        if (UseTray) MinimizeToTray();
        else WindowState = WindowState.Minimized;
    }

    private void OnCloseWindow(object? sender, RoutedEventArgs e) => Close();
}
