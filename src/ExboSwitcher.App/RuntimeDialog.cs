using System.Resources;
using System.Runtime.InteropServices;

namespace ExboSwitcher.App;

// WinUI and its resource loader are unavailable until bootstrap succeeds.
// A native modal loop keeps keyboard navigation and cancellation working during download.
internal static unsafe class RuntimeDialog
{
    private static readonly ResourceManager Strings = new("Bootstrap", typeof(RuntimeDialog).Assembly);
    private static string Text(string key) => Strings.GetString(key)!;
    private static nint window, title, body, accept, cancel, background, headingFont, font, icon;
    private static RuntimeInstaller? installer;
    private static Task<string?>? pending;
    private static bool closing, unavailable;
    private static int dpi;

    internal static bool ShowForm(int hr)
    {
        // STATEREPOSITORY_E_DEPENDENCY_NOT_RESOLVED and HRESULT_FROM_WIN32(ERROR_NOT_FOUND).
        unavailable = (uint)hr is not (0x80670016 or 0x80070490);
        // Empty DLGTEMPLATE: popup, caption, system menu, modal frame, centered.
        uint* template = stackalloc uint[6] { 0x80c80880, 0, 0, 0, 0, 0 };
        try { return DialogBoxIndirectParamW(0, template, 0, &DialogProc, 0) == 1; }
        finally
        {
            DeleteObject(background);
            DeleteObject(headingFont);
            DeleteObject(font);
            if (icon != 0) DestroyIcon(icon);
        }
    }

    [UnmanagedCallersOnly]
    private static nint DialogProc(nint hwnd, uint message, nint w, nint l)
    {
        try
        {
            switch (message)
            {
                case 0x110: // WM_INITDIALOG
                    window = hwnd;
                    SetWindowTextW(hwnd, "EXBO Switcher");
                    int dark = 1;
                    DwmSetWindowAttribute(hwnd, 20, &dark, 4);
                    int corners = 2;
                    DwmSetWindowAttribute(hwnd, 33, &corners, 4);
                    icon = ExtractIconW(0, Environment.ProcessPath!, 0);
                    SendMessageW(hwnd, 0x80, 1, icon);
                    background = CreateSolidBrush(0x231f1f);
                    title = Control("STATIC", 10, 0);
                    body = Control("STATIC", 11, 0);
                    accept = Control("BUTTON", 1, 0x1000b);
                    cancel = Control("BUTTON", 2, 0x1000b);
                    Layout(GetDpiForWindow(hwnd), null);
                    SetWindowTextW(cancel, Text("Cancel"));
                    Prompt(unavailable ? "RuntimeUnavailable" : null);
                    return 1;
                case 0x2e0: // WM_DPICHANGED
                    Layout((int)w & 65535, (Rect*)l);
                    return 1;
                case 0x136: // WM_CTLCOLORDLG
                case 0x138: // WM_CTLCOLORSTATIC
                    SetBkMode(w, 1);
                    SetTextColor(w, l == title ? 0xe6b642u : 0xe6e4e5u);
                    return background;
                case 0x2b: // WM_DRAWITEM
                    DrawButton((DrawItem*)l);
                    return 1;
                case 0x111 when (w & 65535) == 1: // IDOK
                    if (pending == null)
                    {
                        if (Program.Connect() == 0) EndDialog(hwnd, 1);
                        else if (!unavailable)
                        {
                            installer = new();
                            ShowWindow(accept, 0);
                            SetTimer(hwnd, 1, 100, 0);
                            pending = Task.Run(installer.Run);
                            Refresh();
                        }
                    }
                    return 1;
                case 0x10: // WM_CLOSE
                case 0x111 when (w & 65535) == 2: // IDCANCEL / Escape
                    if (pending == null) EndDialog(hwnd, 0);
                    else
                    {
                        closing = true;
                        installer!.Cancel();
                        ShowWindow(hwnd, 0);
                    }
                    return 1;
                case 0x113 when pending != null:
                    Refresh();
                    return 1;
            }
        }
        catch (Exception) { EndDialog(hwnd, 0); }
        return 0;
    }

    private static void Prompt(string? error)
    {
        SetWindowTextW(title, Text(error == null ? "RuntimeTitle" : "RuntimeFailed"));
        SetWindowTextW(body, Text(error ?? "RuntimeInfo"));
        SetWindowTextW(accept, Text(error == null ? "RuntimeAccept" : "SetupRetry"));
        ShowWindow(accept, 5);
        ShowWindow(cancel, 5);
        SendMessageW(window, 0x28, accept, 1);
    }

    private static void Refresh()
    {
        if (pending!.IsCompleted)
        {
            KillTimer(window, 1);
            string? error = pending.GetAwaiter().GetResult();
            pending = null;
            if (closing) EndDialog(window, 0);
            else if (Program.Connect() == 0) EndDialog(window, 1);
            else Prompt(error ?? "RuntimeError");
            return;
        }
        var phase = installer!.Phase;
        string label = phase switch
        {
            RuntimeInstaller.Stage.Download => Text("RuntimeDownload") + $" {installer.Percent}%",
            RuntimeInstaller.Stage.Check => Text("RuntimeCheck"),
            _ => Text("RuntimeInstall")
        };
        SetWindowTextW(title, label);
        SetWindowTextW(body, Text("RuntimeWait"));
        if (phase == RuntimeInstaller.Stage.Install) ShowWindow(cancel, 0);
    }

    private static nint Control(string type, int id, uint style) =>
        CreateWindowExW(0, type, "", 0x50000000 | style, 0, 0, 0, 0, window, id, 0, 0);

    private static int Px(int value) => (value * dpi + 48) / 96;

    private static void Layout(int scale, Rect* suggested)
    {
        dpi = scale;
        Rect area = default;
        SystemParametersInfoW(48, 0, &area, 0);
        Rect bounds = new() { Right = Px(460), Bottom = Px(218) };
        AdjustWindowRectExForDpi(&bounds, 0x80c80000, 0, 1, dpi);
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        int x = suggested == null ? (area.Right + area.Left - width) / 2 : suggested->Left;
        int y = suggested == null ? (area.Bottom + area.Top - height) / 2 : suggested->Top;
        MoveWindow(window, x, y, width, height, 1);
        var oldHeading = headingFont;
        var oldFont = font;
        headingFont = CreateFontW(-Px(19), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        font = CreateFontW(-Px(15), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        Place(title, 24, 20, 412, 32);
        Place(body, 24, 62, 412, 88);
        Place(accept, 118, 160, 194, 36);
        Place(cancel, 322, 160, 114, 36);
        DeleteObject(oldHeading);
        DeleteObject(oldFont);
    }

    private static void Place(nint control, int x, int y, int width, int height)
    {
        SendMessageW(control, 0x30, control == title ? headingFont : font, 1);
        MoveWindow(control, Px(x), Px(y), Px(width), Px(height), 1);
    }

    private static void DrawButton(DrawItem* item)
    {
        bool primary = item->Id == 1;
        nint dc = item->Dc;
        var rect = item->Bounds;
        SetDCBrushColor(dc, (item->State & 1) != 0 ? 0x453a29u : primary ? 0xe6b642u : 0x403b39u);
        FillRect(dc, &rect, GetStockObject(18));
        SetBkMode(dc, 1);
        SetTextColor(dc, primary && (item->State & 1) == 0 ? 0x231f1fu : 0xffffffu);
        char* label = stackalloc char[128];
        int length = GetWindowTextW(item->Control, label, 128);
        var previous = SelectObject(dc, font);
        DrawTextW(dc, label, length, &rect, 0x25);
        SelectObject(dc, previous);
        if ((item->State & 16) != 0) DrawFocusRect(dc, &rect);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DrawItem
    {
        internal uint Type, Id, Index, Action, State;
        internal nint Control, Dc;
        internal Rect Bounds;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint DialogBoxIndirectParamW(nint instance, uint* template, nint owner, delegate* unmanaged<nint,uint,nint,nint,nint> proc, nint param);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int EndDialog(nint hwnd, nint result);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DestroyIcon(nint icon);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SetWindowTextW(nint hwnd, string text);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ShowWindow(nint hwnd, int cmd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetTimer(nint hwnd, nint id, uint ms, nint proc);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int KillTimer(nint hwnd, nint id);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint ex, string type, string name, uint style, int x, int y, int width, int height, nint owner, nint id, nint module, nint param);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SystemParametersInfoW(uint action, uint param, Rect* area, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int AdjustWindowRectExForDpi(Rect* rect, uint style, int menu, uint ex, int dpi);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int MoveWindow(nint hwnd, int x, int y, int width, int height, int repaint);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int FillRect(nint dc, Rect* rect, nint brush);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowTextW(nint hwnd, char* text, int count);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DrawTextW(nint dc, char* text, int length, Rect* rect, uint format);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DrawFocusRect(nint dc, Rect* rect);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int DeleteObject(nint obj);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateSolidBrush(uint color);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int SetBkMode(nint dc, int mode);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint SetTextColor(nint dc, uint color);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint SetDCBrushColor(nint dc, uint color);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint GetStockObject(int id);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint SelectObject(nint dc, nint obj);

    [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateFontW(int height, int width, int angle, int orientation, int weight, uint italic, uint underline, uint strike, uint charset, uint output, uint clip, uint quality, uint family, string name);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint ExtractIconW(nint module, string path, int index);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, uint attr, int* value, int size);
}
