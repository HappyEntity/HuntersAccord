using Avalonia;
using Avalonia.Media;
using HuntersAccord.Core;

namespace HuntersAccord.Launcher;

internal static class Program
{
    internal static EventWaitHandle? Reopen { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        // Opening the shortcut again should also restore a launcher hidden in the tray.
        // Keep independent data roots independent, including the local test environment.
        if (OperatingSystem.IsWindows())
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppPaths.DataRoot)).ToUpperInvariant();
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(root)));
            Reopen = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HuntersAccord-" + key, out var first);
            if (!first)
            {
                Reopen.Set();
                Reopen.Dispose();
                return;
            }
        }
        using var signal = Reopen;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the IDE previewer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // Text defaults to the theme's EB Garamond, also in pop-ups and tool tips (no Inter font package).
            .With(new FontManagerOptions { DefaultFamilyName = "avares://HuntersAccord/Assets/Fonts#EB Garamond" })
            .LogToTrace();
}
