using System.Diagnostics;
using System.Runtime.InteropServices;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed partial class LauncherService
{
    // EXBO hides its JavaFX stage on quick launch. This destroys its HWND,
    // leaving only the AWT tray icon until EXBO creates a new main window.
    public async Task RestoreFromTrayAsync(LauncherIdentity identity, CancellationToken stop)
    {
        if (!IsValid(identity.Path) || Find(identity.Path) != identity) return;
        using var process = Process.GetProcessById(identity.Pid);
        _ = process.SafeHandle;
        if (Identify(process) != identity || process.MainWindowHandle != 0) return;
        var java = Directory.GetParent(identity.Path)?.Parent;
        if (java == null || !IsSupportedRuntime(java.FullName)) return;
        var tray = FindTrayWindow(identity.Pid);
        if (tray == 0 || !TryGetIconId(tray, out var id)) return;
        stop.ThrowIfCancellationRequested();
        if (process.HasExited || Find(identity.Path) != identity) return;
        if (!OpenTrayIcon(tray, identity.Pid, id)) return;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(50, stop);
            process.Refresh();
            if (process.HasExited || process.MainWindowHandle != 0) return;
        }
    }

    private static bool IsSupportedRuntime(string java)
    {
        // WM_AWT_TRAY_NOTIFY is specific to the bundled JDK. Do not guess on other versions.
        var file = Path.Combine(java, "lib", "javafx.properties");
        return File.Exists(file) && File.ReadLines(file).Any(line =>
            line.StartsWith("javafx.version=9.", StringComparison.Ordinal));
    }

    private static nint FindTrayWindow(int pid)
    {
        nint result = 0, window = 0;
        while ((window = FindWindowExW(0, window, "SunAwtTrayIcon", null)) != 0)
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != pid) continue;
            if (result != 0) return 0;
            result = window;
        }
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid Guid;
    }

    private static unsafe bool TryGetIconId(nint window, out uint id)
    {
        id = 0;
        IconIdentifier icon = new() { Size = (uint)sizeof(IconIdentifier), Window = window };
        int* rect = stackalloc int[4];
        // AWT assigns sequential IDs starting at one. Require a unique, registered icon.
        for (uint candidate = 1; candidate <= 16; candidate++)
        {
            icon.Id = candidate;
            if (Shell_NotifyIconGetRect(&icon, rect) < 0) continue;
            if (id != 0) return false;
            id = candidate;
        }
        return id != 0;
    }

    private static bool OpenTrayIcon(nint window, int pid, uint id)
    {
        // OpenJDK 9 awtmsg.h, WM_AWT_TRAY_NOTIFY. EXBO listens for two MouseClicked events.
        const uint trayNotify = 0x9834;
        const int leftDown = 0x0201, leftUp = 0x0202;
        for (int i = 0; i < 2; i++)
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != pid || PostMessageW(window, trayNotify, id, leftDown) == 0 ||
                PostMessageW(window, trayNotify, id, leftUp) == 0) return false;
        }
        return true;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint parent, nint after, string className, string? title);

    [LibraryImport("shell32.dll")]
    private static unsafe partial int Shell_NotifyIconGetRect(IconIdentifier* icon, int* rect);
}
