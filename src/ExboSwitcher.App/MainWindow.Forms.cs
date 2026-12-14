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

    private enum FormResult { Cancel, Primary, Secondary }

    private Task Notice(string title, string text) => Prompt(title, text);

    private async Task<bool> Confirm(string title, string text, string action, string? close = null) =>
        await Prompt(title, text, action, close) == FormResult.Primary;

    private Task<FormResult> Prompt(string title, string text, string? action = null, string? close = null,
        string? secondary = null)
    {
        var body = new StackPanel { Spacing = 16, Children = {
            new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } } };
        Button? alternative = null;
        if (secondary != null)
        {
            alternative = new Button { Content = T(secondary), HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(alternative, secondary);
            body.Children.Add(alternative);
        }
        return ShowForm(new Window { Title = title }, body, null, secondary: alternative, configure: (primary, cancel) =>
        {
            if (action == null) primary.Visibility = Visibility.Collapsed;
            else primary.Content = action;
            cancel.Content = close ?? T(action == null ? "Close" : "Cancel");
        });
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint owner, string text, string title, uint flags);

    private async Task<FormResult> ShowForm(Window form, FrameworkElement fields, int? height, TextBox? name = null,
        Action<Button, Button>? configure = null, Func<Task<bool>>? submit = null, Button? secondary = null)
    {
        var parent = formWindow;
        var ownerWindow = parent ?? this;
        var owner = WindowNative.GetWindowHandle(ownerWindow);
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
        var dismiss = new TaskCompletionSource<FormResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (secondary != null) secondary.Click += (_, _) => dismiss.TrySetResult(FormResult.Secondary);
        bool submitting = false;
        save.Click += async (_, _) =>
        {
            if (submitting || dismiss.Task.IsCompleted) return;
            submitting = true;
            fields.IsHitTestVisible = false;
            save.IsEnabled = cancel.IsEnabled = false;
            try
            {
                if (submit == null || await submit()) dismiss.TrySetResult(FormResult.Primary);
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
        cancel.Click += (_, _) => { if (!submitting) dismiss.TrySetResult(FormResult.Cancel); };
        layout.KeyDown += (_, e) =>
        {
            if (submitting || e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            dismiss.TrySetResult(FormResult.Cancel);
        };
        form.Closed += (_, _) =>
        {
            dismiss.TrySetResult(FormResult.Cancel);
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
            // Reporting ownership failure through ShowForm would recurse.
            MessageBoxW(owner, T("FormError"), T("Error"), 0x10);
            return FormResult.Cancel;
        }
        var anchor = ownerWindow.AppWindow;
        var display = DisplayArea.GetFromWindowId(anchor.Id, DisplayAreaFallback.Nearest);
        var area = display.WorkArea;
        var scale = ownerWindow.Content.XamlRoot.RasterizationScale;
        int w = Math.Min(area.Width, (int)Math.Round(460 * scale));
        bool isPrompt = height == null;
        if (isPrompt)
        {
            fields.Measure(new Windows.Foundation.Size(Math.Max(1, w / scale - 76), double.PositiveInfinity));
            // Allow for the title bar, frame, padding, spacing and footer.
            height = Math.Clamp((int)Math.Ceiling(fields.DesiredSize.Height) + 146, 184, 560);
        }
        int h = Math.Min(area.Height, (int)Math.Round(height.GetValueOrDefault() * scale));
        int left = display.OuterBounds.X + area.X, top = display.OuterBounds.Y + area.Y;
        form.AppWindow.MoveAndResize(new(
            Math.Clamp(anchor.Position.X + (anchor.Size.Width - w) / 2, left, left + area.Width - w),
            Math.Clamp(anchor.Position.Y + (anchor.Size.Height - h) / 2, top, top + area.Height - h), w, h));
        bool allowClose = false;
        form.AppWindow.Closing += (_, args) =>
        {
            if (allowClose) return;
            args.Cancel = true;
            if (!submitting) dismiss.TrySetResult(FormResult.Cancel);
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
            if (isPrompt) cancel.Focus(FocusState.Programmatic);
            if (parent == null) await FadeForm(handle, fadeWindow, true, dismiss.Task);
            var accepted = await dismiss.Task;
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
