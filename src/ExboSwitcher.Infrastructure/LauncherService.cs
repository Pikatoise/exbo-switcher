using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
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
        if (selected != null && IsValid(selected)) return Path.GetFullPath(selected);
        var root = readRoot();
        if (string.IsNullOrWhiteSpace(root)) return null;
        string candidate = Path.Combine(root, "java", "bin", FileName);
        return IsValid(candidate) ? Path.GetFullPath(candidate) : null;
    }

    private static string? ReadRoot()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\EXBO", false);
        if (key?.GetValue("root", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string root &&
            key.GetValueKind("root") == RegistryValueKind.String)
            return root;
        return null;
    }

    public Task<LauncherResult> OpenAsync(string? selectedPath) => OpenResolvedAsync(selectedPath, discover: true);

    private Task<LauncherResult> OpenResolvedAsync(string? selectedPath, bool discover = false) => Task.Run(() =>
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
                    var window = candidate.MainWindowHandle;
                    if (window == 0) return LauncherResult.AlreadyRunning;
                    if (IsIconic(window) != 0) ShowWindowAsync(window, 9);
                    return SetForegroundWindow(window) != 0 ? LauncherResult.Activated : LauncherResult.AlreadyRunning;
                }
            }
            finally
            {
                foreach (var candidate in candidates) candidate.Dispose();
            }
            using var process = Process.Start(new ProcessStartInfo(path)
            {
                WorkingDirectory = Path.GetDirectoryName(path)!,
                UseShellExecute = false
            });
            return process == null ? LauncherResult.Failed : LauncherResult.Started;
        }
        catch (Exception e) when (e is IOException or Win32Exception or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or System.Security.SecurityException)
        {
            return LauncherResult.Failed;
        }
    });

    [LibraryImport("user32.dll")]
    private static partial int IsIconic(nint hwnd);
    [LibraryImport("user32.dll")]
    private static partial int ShowWindowAsync(nint hwnd, int command);
    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(nint hwnd);
}
