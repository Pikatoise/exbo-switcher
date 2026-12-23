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
    private readonly Dictionary<Window, FormWindow> formHosts = [];

    private sealed partial class FormWindow : Window
    {
        public Action? Cancel { get; set; }
        public readonly ScrollViewer Scroll = new();
        public readonly Grid ContentArea = new()
        {
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } }
        };
        public readonly Button Primary = new() {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 71, 33, 42)) };
        public readonly Button CloseButton = new();
        public readonly Grid Body;
        public readonly TextBlock Caption = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(22, 0, 56, 0), TextTrimming = TextTrimming.CharacterEllipsis };

        public FormWindow()
        {
            AutomationProperties.SetAutomationId(Primary, "PrimaryButton");
            AutomationProperties.SetAutomationId(CloseButton, "CloseButton");
            var buttons = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto } },
                ColumnSpacing = 10, Children = { Primary, CloseButton }
            };
            Grid.SetRow(buttons, 1);
            Grid.SetRow(Scroll, 1);
            ContentArea.Children.Add(Scroll);
            Body = new Grid
            {
                RowSpacing = 16,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 31, 31, 35)),
                RowDefinitions = { new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                    new RowDefinition { Height = GridLength.Auto } },
                Children = { ContentArea, buttons }
            };
            var header = new Grid
            {
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 25, 25, 26)),
                Children = { Caption }
            };
            AutomationProperties.SetAutomationId(header, "FormTitleBar");
            Grid.SetRow(Body, 1);
            Content = new Grid
            {
                RowDefinitions = { new RowDefinition { Height = new GridLength(42) },
                    new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } },
                Children = { header, Body }
            };
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(header);
            AppWindow.Closing += (_, args) =>
            {
                if (Cancel == null) return;
                args.Cancel = true;
                Cancel();
            };
        }

        public void ConfigureLayout(bool compact, bool splitButtons)
        {
            Body.Padding = compact ? new Thickness(16) : new Thickness(22, 16, 22, 18);
            Caption.Margin = new Thickness(Body.Padding.Left, 0, 56, 0);
            Primary.MinWidth = CloseButton.MinWidth = compact ? 94 : 110;
            splitButtons |= compact;
            Grid.SetColumn(Primary, splitButtons ? 1 : 0);
            Grid.SetColumn(CloseButton, splitButtons ? 0 : 1);
            Primary.HorizontalAlignment = HorizontalAlignment.Right;
            CloseButton.HorizontalAlignment = splitButtons ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }
    }

    // Keep one native window per nesting level and reset its layout for every dialog.
    private FormWindow FormHost(string title)
    {
        var owner = formWindow ?? this;
        if (!formHosts.TryGetValue(owner, out var form))
        {
            form = new FormWindow();
            var presenter = OverlappedPresenter.Create();
            presenter.IsResizable = presenter.IsMinimizable = presenter.IsMaximizable = false;
            form.AppWindow.SetPresenter(presenter);
            var titleBar = form.AppWindow.TitleBar;
            titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            titleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
            titleBar.ButtonInactiveForegroundColor = Microsoft.UI.Colors.LightGray;
            form.AppWindow.IsShownInSwitchers = false;
            formHosts.Add(owner, form);
            form.Closed += (_, _) => formHosts.Remove(owner);
        }
        form.Caption.Text = form.Title = title;
        return form;
    }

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
        return ShowForm(FormHost(title), body, null, secondary: alternative, configure: (primary, cancel) =>
        {
            if (action == null) primary.Visibility = Visibility.Collapsed;
            else primary.Content = action;
            cancel.Content = close ?? T(action == null ? "Close" : "Cancel");
        });
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint owner, string text, string title, uint flags);

    private async Task<FormResult> ShowForm(FormWindow form, FrameworkElement fields, int? height, TextBox? name = null,
        Action<Button, Button>? configure = null, Func<Task<bool>>? submit = null, Button? secondary = null,
        int? compactWidth = null, bool splitButtons = false, FrameworkElement? header = null,
        Func<bool>? canSubmit = null)
    {
        var parent = formWindow;
        var ownerWindow = parent ?? this;
        var owner = WindowNative.GetWindowHandle(ownerWindow);
        var handle = WindowNative.GetWindowHandle(form);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = form.Primary;
        var cancel = form.CloseButton;
        var layout = form.Body;
        form.ConfigureLayout(compactWidth.HasValue, splitButtons);
        layout.IsHitTestVisible = fields.IsHitTestVisible = true;
        save.IsEnabled = cancel.IsEnabled = true;
        save.Visibility = Visibility.Visible;
        save.Content = T("Save");
        cancel.Content = T("Cancel");
        configure?.Invoke(save, cancel);
        void Validate(object sender, TextChangedEventArgs args) => save.IsEnabled = !string.IsNullOrWhiteSpace(name!.Text);
        if (name != null)
        {
            name.TextChanged += Validate;
            save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        }
        form.Scroll.Content = fields;
        if (header != null) form.ContentArea.Children.Add(header);
        form.Scroll.ChangeView(null, 0, null, true);
        var dismiss = new TaskCompletionSource<FormResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Alternative(object sender, RoutedEventArgs args) => dismiss.TrySetResult(FormResult.Secondary);
        if (secondary != null) secondary.Click += Alternative;
        bool submitting = false;
        async void Save(object sender, RoutedEventArgs args)
        {
            if (submitting || dismiss.Task.IsCompleted || canSubmit?.Invoke() == false) return;
            submitting = true;
            fields.IsHitTestVisible = false;
            if (header != null) header.IsHitTestVisible = false;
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
                    if (header != null) header.IsHitTestVisible = true;
                    cancel.IsEnabled = true;
                    save.IsEnabled = canSubmit?.Invoke() ?? true;
                }
            }
        }
        void Cancel(object sender, RoutedEventArgs args) { if (!submitting) dismiss.TrySetResult(FormResult.Cancel); }
        void KeyDownHandler(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (submitting || e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            dismiss.TrySetResult(FormResult.Cancel);
        }
        save.Click += Save;
        cancel.Click += Cancel;
        layout.KeyDown += KeyDownHandler;
        void OnClosed(object sender, WindowEventArgs args)
        {
            dismiss.TrySetResult(FormResult.Cancel);
            completed.TrySetResult();
        }
        form.Closed += OnClosed;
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
        int w = Math.Min(area.Width, (int)Math.Round((compactWidth ?? 460) * scale));
        bool isPrompt = height == null && name == null;
        int MeasureCompactHeight()
        {
            var window = form.AppWindow;
            int frameWidth = window.Size.Width - window.ClientSize.Width;
            int frameHeight = window.Size.Height - window.ClientSize.Height + 1;
            form.Content.Measure(new Windows.Foundation.Size(Math.Max(1, (w - frameWidth) / scale), double.PositiveInfinity));
            return frameHeight + (int)Math.Ceiling(form.Content.DesiredSize.Height * scale);
        }
        bool fitContent = compactWidth.HasValue && height == null;
        if (!fitContent && height == null)
        {
            fields.Measure(new Windows.Foundation.Size(Math.Max(1, w / scale - 76), double.PositiveInfinity));
            // Allow for the title bar, frame, padding, spacing and footer.
            height = Math.Clamp((int)Math.Ceiling(fields.DesiredSize.Height) + 146, 184, 560);
        }
        int left = display.OuterBounds.X + area.X, top = display.OuterBounds.Y + area.Y;
        void Position(int h) => form.AppWindow.MoveAndResize(new(
            Math.Clamp(anchor.Position.X + (anchor.Size.Width - w) / 2, left, left + area.Width - w),
            Math.Clamp(anchor.Position.Y + (anchor.Size.Height - h) / 2, top, top + area.Height - h), w, h));
        Position(Math.Min(area.Height, fitContent ? MeasureCompactHeight() : (int)Math.Round(height.GetValueOrDefault() * scale)));
        form.Cancel = () =>
        {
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
            if (fitContent)
            {
                // The initial frame metrics and control templates settle on first activation.
                form.Content.UpdateLayout();
                int measured = Math.Min(area.Height, MeasureCompactHeight());
                if (measured != form.AppWindow.Size.Height) Position(measured);
            }
            if (isPrompt) cancel.Focus(FocusState.Programmatic);
            if (parent == null) await FadeForm(handle, fadeWindow, true, dismiss.Task);
            var accepted = await dismiss.Task;
            if (!completed.Task.IsCompleted)
            {
                layout.IsHitTestVisible = false;
                if (parent == null) await FadeForm(handle, fadeWindow, false, completed.Task);
                // Windows needs an enabled owner when it chooses the next active window.
                EnableWindow(owner, 1);
                if (GetForegroundWindow() == handle) SetActiveWindow(owner);
            }
            return accepted;
        }
        finally
        {
            form.Cancel = null;
            if (header != null) form.ContentArea.Children.Remove(header);
            if (secondary != null) secondary.Click -= Alternative;
            if (name != null) name.TextChanged -= Validate;
            save.Click -= Save;
            cancel.Click -= Cancel;
            layout.KeyDown -= KeyDownHandler;
            if (!completed.Task.IsCompleted)
            {
                form.Closed -= OnClosed;
                form.AppWindow.Hide();
                form.Scroll.Content = null;
            }
            if (parent == null) FormShade.Visibility = Visibility.Collapsed;
            Root.IsHitTestVisible = wasHitTestVisible;
            EnableWindow(owner, 1);
            formWindow = parent;
            dialogOpen = parent != null;
        }
    }
}
