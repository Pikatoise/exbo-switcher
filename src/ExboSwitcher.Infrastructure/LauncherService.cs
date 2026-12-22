using System.ComponentModel;
using System.Diagnostics;
using ExboSwitcher.Core;
using Microsoft.Win32;

namespace ExboSwitcher.Infrastructure;

public sealed partial class LauncherService : ILauncherService
{
    private const string FileName = "ExboLauncher.exe";

    public bool IsValid(string path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        Path.GetFileName(path).Equals(FileName, StringComparison.OrdinalIgnoreCase) &&
        char.IsAsciiLetter(path[0]) && path[1] == ':' && File.Exists(path);

    public string? Resolve(string? selected, Func<string?> readRoot)
    {
        if (selected != null) return IsValid(selected) ? Path.GetFullPath(selected) : null;
        var root = readRoot();
        if (string.IsNullOrWhiteSpace(root)) return null;
        string candidate = Path.Combine(root, "java", "bin", FileName);
        return IsValid(candidate) ? Path.GetFullPath(candidate) : null;
    }

    private static string? ReadRoot()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ExboRegistry.Path, false);
        if (key?.GetValue("root", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string root &&
            key.GetValueKind("root") == RegistryValueKind.String)
            return root;
        return null;
    }

    public Task<LauncherResult> OpenAsync(string? selectedPath) => OpenResolvedAsync(selectedPath, discover: true);

    public bool GameRunning()
    {
        using var self = Process.GetCurrentProcess();
        foreach (var name in new[] { "stalzoner", "ExensLauncher" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                if (processes.Any(p => p.SessionId == self.SessionId)) return true;
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        return false;
    }

    public async Task<bool> OpenGameAsync(string path) =>
        await OpenResolvedAsync(path, launchGame: true) == LauncherResult.Started;

    private Task<LauncherResult> OpenResolvedAsync(string? selectedPath, bool discover = false, bool launchGame = false) => Task.Run(() =>
    {
        try
        {
            var path = discover ? Resolve(selectedPath, ReadRoot) : selectedPath;
            if (path is null || !IsValid(path)) return LauncherResult.Missing;
            Process[] candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(FileName));
            try
            {
                foreach (var candidate in candidates)
                {
                    if (candidate.HasExited) continue;
                    var actual = candidate.MainModule?.FileName;
                    if (actual == null) return LauncherResult.Failed;
                    if (!StringComparer.OrdinalIgnoreCase.Equals(actual, path)) continue;
                    return LauncherResult.AlreadyRunning;
                }
            }
            finally
            {
                foreach (var candidate in candidates) candidate.Dispose();
            }
            var start = new ProcessStartInfo(path)
            {
                WorkingDirectory = Path.GetDirectoryName(path)!,
                UseShellExecute = false
            };
            if (launchGame && GameLaunchArguments.TryStart(start)) return LauncherResult.Started;
            GameLaunchArguments.Recover(path);
            using var process = Process.Start(start);
            return process == null ? LauncherResult.Failed : LauncherResult.Started;
        }
        catch (Exception e) when (e is IOException or Win32Exception or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or System.Security.SecurityException)
        {
            return LauncherResult.Failed;
        }
    });
}
