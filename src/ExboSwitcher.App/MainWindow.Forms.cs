using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using WinRT.Interop;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private Window? formWindow;

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLong(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern int EnableWindow(nint window, int enable);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint SetActiveWindow(nint window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowStyle(nint window, int index);

    [DllImport("user32.dll")]
    private static extern int SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    private static bool PrepareFade(nint handle)
    {
        const int extendedStyle = -20, layered = 0x80000;
        var style = GetWindowStyle(handle, extendedStyle);
        if (SetWindowLong(handle, extendedStyle, style | layered) == 0 && Marshal.GetLastPInvokeError() != 0)
            return false;
        if (SetLayeredWindowAttributes(handle, 0, 0, 2) != 0) return true;
        SetWindowLong(handle, extendedStyle, style);
        return false;
    }

    private async Task FadeForm(nint handle, bool fadeWindow, bool opening, Task interrupted)
    {
        // Drive both surfaces from the same clock, including early dismissal during fade-in.
        double start = FormShade.Opacity;
        double end = opening ? 1 : 0;
        if (start == end || interrupted.IsCompleted) return;
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(12) };
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Tick(object? sender, object args)
        {
            if (interrupted.IsCompleted) return;
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / (opening ? 210 : 150));
            double progress = t * t * (3 - 2 * t);
            double value = start + (end - start) * progress;
            FormShade.Opacity = value;
            if (fadeWindow) SetLayeredWindowAttributes(handle, 0, (byte)Math.Round(255 * value), 2);
            if (t >= 1) finished.TrySetResult();
        }
        timer.Tick += Tick;
        timer.Start();
        try { await Task.WhenAny(finished.Task, interrupted); }
        finally
        {
            timer.Stop();
            timer.Tick -= Tick;
        }
    }

    private async Task<bool> ShowForm(Window form, FrameworkElement fields, int height, TextBox? name = null,
        Action<Button, Button>? configure = null, Func<Task<bool>>? submit = null)
    {
        var parent = formWindow;
        var owner = WindowNative.GetWindowHandle(parent ?? this);
        var handle = WindowNative.GetWindowHandle(form);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = new Button { Content = T("Save"), MinWidth = 110,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 71, 33, 42)) };
        var cancel = new Button { Content = T("Cancel"), MinWidth = 110 };
        AutomationProperties.SetAutomationId(save, "PrimaryButton");
        AutomationProperties.SetAutomationId(cancel, "CloseButton");
        configure?.Invoke(save, cancel);
        if (name != null)
        {
            void Validate() => save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
            name.TextChanged += (_, _) => Validate();
            Validate();
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10, Children = { save, cancel } };
        Grid.SetRow(buttons, 1);
        var layout = new Grid
        {
            Padding = new Thickness(22, 16, 22, 18), RowSpacing = 16,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 31, 31, 35)),
            RowDefinitions = { new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                new RowDefinition { Height = GridLength.Auto } },
            Children = { new ScrollViewer { Content = fields }, buttons }
        };
        var header = new Grid
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 25, 25, 26)),
            Children = { new TextBlock { Text = form.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(22, 0, 56, 0), TextTrimming = TextTrimming.CharacterEllipsis } }
        };
        AutomationProperties.SetAutomationId(header, "FormTitleBar");
        Grid.SetRow(layout, 1);
        form.Content = new Grid
        {
            RowDefinitions = { new RowDefinition { Height = new GridLength(42) },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } },
            Children = { header, layout }
        };
        var dismiss = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool submitting = false;
        save.Click += async (_, _) =>
        {
            if (submitting || dismiss.Task.IsCompleted) return;
            submitting = true;
            fields.IsHitTestVisible = false;
            save.IsEnabled = cancel.IsEnabled = false;
            try
            {
                if (submit == null || await submit()) dismiss.TrySetResult(true);
            }
            finally
            {
                submitting = false;
                if (!dismiss.Task.IsCompleted)
                {
                    fields.IsHitTestVisible = true;
                    save.IsEnabled = cancel.IsEnabled = true;
                }
            }
        };
        cancel.Click += (_, _) => { if (!submitting) dismiss.TrySetResult(false); };
        layout.KeyDown += (_, e) =>
        {
            if (submitting || e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            dismiss.TrySetResult(false);
        };
        form.Closed += (_, _) =>
        {
            dismiss.TrySetResult(false);
            completed.TrySetResult();
        };
        var dialogPresenter = OverlappedPresenter.Create();
        dialogPresenter.IsResizable = false;
        dialogPresenter.IsMinimizable = false;
        dialogPresenter.IsMaximizable = false;
        form.AppWindow.SetPresenter(dialogPresenter);
        form.ExtendsContentIntoTitleBar = true;
        form.SetTitleBar(header);
        var titleBar = form.AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        titleBar.ButtonInactiveForegroundColor = Microsoft.UI.Colors.LightGray;
        form.AppWindow.IsShownInSwitchers = false;
        const int ownerIndex = -8;
        if (SetWindowLong(handle, ownerIndex, owner) == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            form.Close();
            await Notice(T("Error"), T("FormError"));
            return false;
        }
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        var area = display.WorkArea;
        var scale = Root.XamlRoot.RasterizationScale;
        int w = Math.Min(area.Width, (int)Math.Round(460 * scale));
        int h = Math.Min(area.Height, (int)Math.Round(height * scale));
        int left = display.OuterBounds.X + area.X, top = display.OuterBounds.Y + area.Y;
        form.AppWindow.MoveAndResize(new(
            Math.Clamp(AppWindow.Position.X + (AppWindow.Size.Width - w) / 2, left, left + area.Width - w),
            Math.Clamp(AppWindow.Position.Y + (AppWindow.Size.Height - h) / 2, top, top + area.Height - h), w, h));
        bool allowClose = false;
        form.AppWindow.Closing += (_, args) =>
        {
            if (allowClose) return;
            args.Cancel = true;
            if (!submitting) dismiss.TrySetResult(false);
        };
        bool fadeWindow = PrepareFade(handle);
        dialogOpen = true;
        formWindow = form;
        // Disabling the HWND alone leaves WinUI tracking hover on the invoking button.
        bool wasHitTestVisible = Root.IsHitTestVisible;
        Root.IsHitTestVisible = false;
        EnableWindow(owner, 0);
        try
        {
            if (parent == null) FormShade.Opacity = 0;
            else if (fadeWindow) SetLayeredWindowAttributes(handle, 0, 255, 2);
            FormShade.Visibility = Visibility.Visible;
            form.Activate();
            await FadeForm(handle, fadeWindow, true, dismiss.Task);
            bool accepted = await dismiss.Task;
            if (!completed.Task.IsCompleted)
            {
                layout.IsHitTestVisible = false;
                if (parent == null) await FadeForm(handle, fadeWindow, false, completed.Task);
                allowClose = true;
                // Windows needs an enabled owner when it chooses the next active window.
                EnableWindow(owner, 1);
                if (GetForegroundWindow() == handle) SetActiveWindow(owner);
                if (!completed.Task.IsCompleted) form.Close();
            }
            await completed.Task;
            return accepted;
        }
        finally
        {
            if (parent == null) FormShade.Visibility = Visibility.Collapsed;
            Root.IsHitTestVisible = wasHitTestVisible;
            EnableWindow(owner, 1);
            formWindow = parent;
            dialogOpen = parent != null;
        }
    }
}
