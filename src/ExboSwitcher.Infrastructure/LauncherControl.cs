using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed partial class LauncherService : ILauncherControl
{
    public string? Locate(string? selected) => Resolve(selected, ReadRoot);

    private static LauncherIdentity Identify(Process process)
    {
        using var self = Process.GetCurrentProcess();
        if (process.SessionId != self.SessionId) throw new AmbiguousLauncherException();
        return new(process.Id, process.StartTime.ToUniversalTime().Ticks,
            process.MainModule?.FileName ?? throw new AmbiguousLauncherException());
    }

    public LauncherIdentity? Find(string path)
    {
        LauncherIdentity? match = null;
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(FileName));
        try
        {
            foreach (var process in candidates)
            {
                if (process.HasExited) continue;
                var identity = Identify(process);
                if (!StringComparer.OrdinalIgnoreCase.Equals(identity.Path, path)) continue;
                if (match != null) throw new AmbiguousLauncherException();
                match = identity;
            }
            return match;
        }
        finally { foreach (var process in candidates) process.Dispose(); }
    }

    public void CloseVisibleWindow(LauncherIdentity identity)
    {
        if (!IsValid(identity.Path) || Find(identity.Path) != identity) return;
        using var process = Process.GetProcessById(identity.Pid);
        _ = process.SafeHandle;
        if (Identify(process) == identity && process.MainWindowHandle != 0)
            process.CloseMainWindow();
    }

    public async Task<bool> CloseAsync(LauncherIdentity identity, bool force)
    {
        if (!IsValid(identity.Path) || Find(identity.Path) != identity) throw new AmbiguousLauncherException();
        using var process = Process.GetProcessById(identity.Pid);
        // Keep a handle open from identity verification until exit.
        _ = process.SafeHandle;
        if (Identify(process) != identity) throw new AmbiguousLauncherException();
        if (force) process.Kill(entireProcessTree: false);
        else if (!process.CloseMainWindow() && !process.HasExited) RequestHiddenClose(identity.Pid);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        return process.HasExited;
    }

    public async Task<bool> OpenExactAsync(string path)
    {
        if (!IsValid(path)) return false;
        var result = await OpenResolvedAsync(path);
        return result is LauncherResult.Started or LauncherResult.AlreadyRunning;
    }

    private struct WindowSearch
    {
        public uint Pid;
        public nint Window;
        public int Count;
        public nint LauncherWindow;
        public int LauncherCount;
    }

    private static unsafe void RequestHiddenClose(int pid)
    {
        WindowSearch search = new() { Pid = (uint)pid };
        EnumWindows(&Visit, (nint)(&search));
        // JavaFX may retain several hidden top-level windows during game launch.
        if (search.LauncherCount == 1) search.Window = search.LauncherWindow;
        else if (search.Count != 1) return;
        GetWindowThreadProcessId(search.Window, out uint owner);
        if (owner == search.Pid) PostMessageW(search.Window, 0x10, 0, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int Visit(nint window, nint context)
    {
        var search = (WindowSearch*)context;
        GetWindowThreadProcessId(window, out uint owner);
        if (owner == search->Pid && GetWindow(window, 4) == 0 && GetWindowTextLengthW(window) > 0)
        {
            search->Count++;
            search->Window = window;
            const string title = "EXBO Launcher";
            char* buffer = stackalloc char[title.Length + 2];
            int length = GetWindowTextW(window, buffer, title.Length + 2);
            if (length == title.Length && new ReadOnlySpan<char>(buffer, length).SequenceEqual(title))
            {
                search->LauncherCount++;
                search->LauncherWindow = window;
            }
        }
        return 1;
    }

    [LibraryImport("user32.dll")]
    private static unsafe partial int EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint context);
    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);
    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint command);
    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextLengthW(nint window);
    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint window, char* buffer, int maxCount);
    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(nint window, uint message, nuint wParam, nint lParam);
}
