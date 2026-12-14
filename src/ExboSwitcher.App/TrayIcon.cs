using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ExboSwitcher.App;

internal sealed unsafe partial class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 154;
    private const ushort Select = 0x400, KeySelect = 0x401, ContextMenu = 0x7B;
    private const uint Add = 0, Delete = 2, SetVersion = 4;
    private const uint Message = 1, Icon = 2, Tip = 4, ShowTip = 128;
    private const uint Separator = 0x800, Popup = 0x10;
    private readonly uint taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private NotifyData data;
    private GCHandle handle;

    internal bool Available { get; private set; }
    internal event Action? Toggle;
    internal event Action<bool>? MinimizedChanged;
    private bool minimized;
    internal event Action? Unavailable;
    internal event Action<int, int>? MenuRequested;

    internal TrayIcon(nint window)
    {
        data.Size = (uint)sizeof(NotifyData);
        data.Window = window;
        data.Id = 1;
        data.Flags = Message | Icon | Tip | ShowTip;
        data.CallbackMessage = Callback;
        if (Environment.ProcessPath is { } executable)
            ExtractIconExW(executable, 0, 0, out data.IconHandle, 1);
        fixed (char* tip = data.Tooltip)
            "EXBO Switcher".AsSpan().CopyTo(new Span<char>(tip, 128));
        if (data.IconHandle == 0 || taskbarCreated == 0) return;
        handle = GCHandle.Alloc(this);
        if (SetWindowSubclass(window, &Procedure, 1, GCHandle.ToIntPtr(handle)) == 0)
        {
            handle.Free();
            return;
        }
        Register();
    }

    private void Register()
    {
        data.Version = 4;
        Available = Shell_NotifyIconW(Add, ref data) != 0;
        if (Available && Shell_NotifyIconW(SetVersion, ref data) == 0)
        {
            Shell_NotifyIconW(Delete, ref data);
            Available = false;
        }
        if (!Available) Unavailable?.Invoke();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Procedure(nint window, uint message, nuint wParam, nint lParam, nuint id, nint context)
    {
        var tray = (TrayIcon)GCHandle.FromIntPtr(context).Target!;
        const uint wmSize = 0x0005;
        const nuint sizeMinimized = 1;
        if (message == wmSize && tray.minimized != (wParam == sizeMinimized))
        {
            tray.minimized = wParam == sizeMinimized;
            tray.MinimizedChanged?.Invoke(tray.minimized);
        }
        else if (message == tray.taskbarCreated)
        {
            tray.Register();
        }
        else if (message == Callback && (ushort)(lParam >> 16) == tray.data.Id)
        {
            switch ((ushort)lParam)
            {
                case Select:
                case KeySelect:
                    tray.Toggle?.Invoke();
                    break;
                case ContextMenu:
                    tray.MenuRequested?.Invoke((short)wParam, (short)(wParam >> 16));
                    break;
            }
            return 0;
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    public uint ShowMenu(int x, int y, string open, string launch, string add, string settings, string exit,
        string profiles, IReadOnlyList<ProfileRow> rows)
    {
        nint menu = CreatePopupMenu();
        if (menu == 0) return 0;
        try
        {
            AppendMenuW(menu, 0, 1, open);
            AppendMenuW(menu, 0, 5, launch);
            AppendMenuW(menu, 0, 2, add);
            if (rows.Count > 0)
            {
                nint sub = CreatePopupMenu();
                if (sub != 0)
                {
                    if (AppendMenuW(menu, Popup, (nuint)sub, profiles) == 0) DestroyMenu(sub);
                    else
                    {
                        for (int i = 0; i < rows.Count; i++)
                        {
                            if (i > 0 && rows[i - 1].Value.Favorite && !rows[i].Value.Favorite)
                                AppendMenuW(sub, Separator, 0, null);
                            string label = rows[i].Name.Replace("&", "&&").Replace('\t', ' ')
                                .Replace('\r', ' ').Replace('\n', ' ');
                            AppendMenuW(sub, 0, (nuint)(100 + i), rows[i].Star + " " + label);
                        }
                    }
                }
            }
            AppendMenuW(menu, 0, 3, settings);
            AppendMenuW(menu, Separator, 0, null);
            AppendMenuW(menu, 0, 4, exit);
            SetForegroundWindow(data.Window);
            const uint returnCommand = 0x100, rightButton = 2;
            uint result = TrackPopupMenuEx(menu, returnCommand | rightButton, x, y, data.Window, 0);
            PostMessageW(data.Window, 0, 0, 0);
            return result;
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (Available) Shell_NotifyIconW(Delete, ref data);
        Available = false;
        if (handle.IsAllocated && RemoveWindowSubclass(data.Window, &Procedure, 1) != 0)
            handle.Free();
        if (data.IconHandle != 0) DestroyIcon(data.IconHandle);
        data.IconHandle = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, CallbackMessage;
        internal nint IconHandle;
        internal fixed char Tooltip[128];
        internal uint State, StateMask;
        internal fixed char Info[256];
        internal uint Version;
        internal fixed char InfoTitle[64];
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    [LibraryImport("comctl32.dll")]
    private static partial int SetWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint,uint,nuint,nint,nuint,nint,nint> callback, nuint id, nint context);
    [LibraryImport("comctl32.dll")]
    private static partial int RemoveWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint,uint,nuint,nint,nuint,nint,nint> callback, nuint id);
    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [LibraryImport("shell32.dll")]
    private static partial int Shell_NotifyIconW(uint operation, ref NotifyData data);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string name);
    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AppendMenuW(nint menu, uint flags, nuint id, string? title);
    [LibraryImport("user32.dll")]
    private static partial uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint parameters);
    [LibraryImport("user32.dll")]
    private static partial int DestroyMenu(nint menu);
    [LibraryImport("user32.dll")]
    internal static partial int SetForegroundWindow(nint hwnd);
    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(nint hwnd, uint msg, nuint w, nint l);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconExW(string file, int index, nint largeIcons, out nint smallIcon, uint count);
    [LibraryImport("user32.dll")]
    private static partial int DestroyIcon(nint icon);
}
