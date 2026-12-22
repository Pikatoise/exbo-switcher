using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed partial class GameExitMonitor(ILauncherControl launcher, PreferencesStore preferences)
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, int inherit, int pid);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    private static unsafe partial int QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* path, ref int size);

    // Reading MainModule requires permissions that the game does not grant.
    internal static unsafe string ImagePath(int pid)
    {
        const uint QueryLimitedInformation = 0x1000;
        using var process = OpenProcess(QueryLimitedInformation, 0, pid);
        if (process.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        int size = 32768;
        fixed (char* path = new char[size])
        {
            if (QueryFullProcessImageName(process, 0, path, ref size) == 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            return new string(path, 0, size);
        }
    }

    private readonly long started = DateTime.UtcNow.Ticks;
    private DateTime preferencesWrite;
    private string? selected;
    private (string Path, DateTime Write, bool Enabled)? cached;

    private async Task<bool> EnabledAsync()
    {
        var write = preferences.LastWriteUtc;
        if (preferencesWrite != write)
        {
            selected = (await preferences.LoadAsync()).LauncherPath;
            preferencesWrite = write;
        }
        var path = launcher.Locate(selected);
        if (path == null) return false;
        var settings = new LauncherSettingsService(path);
        var modified = settings.LastWriteUtc;
        if (cached is { } last && last.Path == path && last.Write == modified) return last.Enabled;
        var enabled = settings.Inspect().Configured.HasFlag(SetupOption.ExitOnGameStart);
        cached = (path, modified, enabled);
        return enabled;
    }

    public async Task RunAsync(CancellationToken stop)
    {
        using var self = Process.GetCurrentProcess();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        long observed = started;
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                try
                {
                    if (!await EnabledAsync())
                    {
                        observed = DateTime.UtcNow.Ticks;
                        continue;
                    }
                    var games = Process.GetProcessesByName("stalzoner");
                    try
                    {
                        foreach (var game in games)
                        {
                            if (game.SessionId != self.SessionId || game.MainWindowHandle == 0) continue;
                            var time = game.StartTime.ToUniversalTime().Ticks;
                            if (time <= observed) continue;
                            var file = ImagePath(game.Id);
                            observed = time;
                            await OnGameStartedAsync(file, time, () =>
                            {
                                // HasExited requests synchronization rights that a protected game may deny.
                                using var current = Process.GetProcessById(game.Id);
                                return current.StartTime.ToUniversalTime().Ticks == time &&
                                    current.MainWindowHandle != 0 &&
                                    StringComparer.OrdinalIgnoreCase.Equals(ImagePath(current.Id), file);
                            }, stop);
                        }
                    }
                    finally { foreach (var game in games) game.Dispose(); }
                }
                catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException
                    or InvalidOperationException or ArgumentException or System.Security.SecurityException
                    or System.Text.Json.JsonException or NotSupportedException)
                {
                    // A process may disappear or its configuration may be temporarily unavailable.
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    public async Task OnGameStartedAsync(string file, long time, Func<bool> stillRunning, CancellationToken stop)
    {
        var path = launcher.Locate((await preferences.LoadAsync()).LauncherPath);
        if (path == null || time <= started) return;
        var settings = new LauncherSettingsService(path);
        if (!StringComparer.OrdinalIgnoreCase.Equals(settings.GameExecutable, file)) return;
        var identity = launcher.Find(path);
        if (identity == null || identity.StartedUtc >= time ||
            !settings.Inspect().Configured.HasFlag(SetupOption.ExitOnGameStart)) return;

        await Task.Delay(TimeSpan.FromSeconds(5), stop);
        bool restore = settings.Inspect().Configured.HasFlag(SetupOption.DisableTray);
        async Task<bool> CanClose()
        {
            stop.ThrowIfCancellationRequested();
            if (!stillRunning() || launcher.Locate((await preferences.LoadAsync()).LauncherPath) != path ||
                launcher.Find(path) != identity) return false;
            var flags = settings.Inspect().Configured;
            return flags.HasFlag(SetupOption.ExitOnGameStart) && (!restore || flags.HasFlag(SetupOption.DisableTray));
        }

        // If EXBO hides the stage during the first close, restore and retry once.
        for (int attempt = 0; attempt < (restore ? 2 : 1); attempt++)
        {
            if (!await CanClose()) return;
            if (restore)
            {
                await launcher.RestoreFromTrayAsync(identity, stop);
                if (!await CanClose()) return;
            }
            stop.ThrowIfCancellationRequested();
            if (await launcher.CloseAsync(identity, force: false)) return;
        }
    }
}
