using System.Diagnostics;
using HuntersAccord.Core.Game;
using HuntersAccord.Core.Input;
using HuntersAccord.Core.Settings;

namespace HuntersAccord.Core.Emulator;

/// <summary>
/// A running shadPS4 process with the Hunters' Accord profile. Keyboard and mouse are handled inside the game by the mod,
/// so shadPS4's own input config only passes a gamepad through.
/// </summary>
public sealed class EmulatorSession : IDisposable
{
    private EmulatorSession(Process process) => Process = process;

    public Process Process { get; }

    /// <summary>Finds running shadPS4 processes under the current Hunters' Accord data root across all channels and versions.
    /// The selected build may have changed since launch. Callers own the returned process handles.</summary>
    public static List<Process> FindRunning()
    {
        var games = new List<Process>();
        foreach (var process in Process.GetProcessesByName("shadPS4"))
        {
            try
            {
                if (process.MainModule?.FileName is { } path && AppPaths.IsInside(path, AppPaths.EmulatorsDir)
                    && !process.HasExited)
                {
                    games.Add(process);
                    continue;
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
                // Already exited, or another user's inaccessible process.
            }
            process.Dispose();
        }
        return games;
    }

    /// <param name="modLayerDir">Hunters' Accord layer folder; null starts plain shadPS4 (no layer) for troubleshooting.</param>
    /// <param name="player">Local player: 2 is a second instance with its own profile, to test co-op on one PC.</param>
    /// <param name="hideConsole">Start shadPS4 without its console window.</param>
    /// <param name="hotkeysOff">shadPS4 hotkeys the player turned off (config names).</param>
    /// <param name="gamepad">The player's gamepad buttons, sticks and light bar; null = as they are.</param>
    /// <param name="resolution">The game's render size; null: the game's own 1920x1080.</param>
    public static EmulatorSession Start(string emulatorExe, GameInstall game, EmulatorProfile profile, string? modLayerDir, int player = 1,
        bool hideConsole = false, IReadOnlyCollection<string>? hotkeysOff = null, SteamLaunch? steam = null, GamepadSettings? gamepad = null,
        Game.ScreenResolution? resolution = null)
    {
        PrepareInput(profile, modLayerDir, hotkeysOff, gamepad);

        // shadPS4 starts its log over: the last run's (a crash's, when the game is started again) kept as .old.
        profile.KeepLastLog();

        var psi = GameLauncher.CreateStartInfo(emulatorExe, game, profile, modLayerDir, player, hideConsole, steam, resolution,
            gamepad?.InputMode ?? GamepadInputMode.Automatic);
        var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start shadPS4.");
        // Reopening after auto-close must also work when only player two is still running.
        try { File.WriteAllText(LaunchInfo(profile), $"{process.Id} {modLayerDir is not null}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new EmulatorSession(process);
    }

    private static string LaunchInfo(EmulatorProfile profile) => Path.Combine(profile.Root, "last-launch.txt");

    public static (int Player, bool WithMod) ReadLaunchInfo(Process game)
    {
        foreach (var player in new[] { 1, 2 })
        {
            try
            {
                var info = File.ReadAllText(LaunchInfo(EmulatorProfile.ForPlayer(player))).Split(' ');
                if (info.Length == 2 && int.TryParse(info[0], out var pid) && pid == game.Id && bool.TryParse(info[1], out var mod))
                    return (player, mod);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return (1, true);
    }

    /// <summary>The profile's shadPS4 input as a start needs it: with the mod only the gamepad passes through, since the default.ini keyboard keys would play beside the mod's.</summary>
    public static void PrepareInput(EmulatorProfile profile, string? modLayerDir, IReadOnlyCollection<string>? hotkeysOff = null,
        GamepadSettings? gamepad = null)
    {
        // Per-game input config: a unified config (shadPS4's default) would make shadPS4 read default.ini instead of
        // <TITLE_ID>.ini: its keyboard keys (touchpad = space, circle = b, the sticks on WASD/IJKL...) beside the mod's.
        profile.SetConfigValue("Input", "use_unified_input_config", false);
        KbmLayout.Write(profile.UserDir, Bloodborne.TitleId, withMod: modLayerDir is not null, gamepad);
        ShadPs4Hotkeys.Write(profile.UserDir, modLayerDir is null ? new HashSet<string>() : ShadPs4Hotkeys.ModKeys(GameSettings.Load()), hotkeysOff);
    }

    public void Dispose() => Process.Dispose();
}
