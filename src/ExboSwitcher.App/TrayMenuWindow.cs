using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using WinRT;
using WinRT.Interop;

namespace ExboSwitcher.App;

internal enum TrayCommand { Open, Launch, Apply, Exit }

internal sealed partial class TrayMenuWindow : Window
{
    internal const int FavoriteLimit = 3;
    private readonly StackPanel panel = new();
    private readonly List<Button> items = [];
    private readonly List<Action<ProfileRow?>> favorites = [];
    private readonly TextBlock empty = new() { Text = "—", Foreground = Brush("Muted"),
        VerticalAlignment = VerticalAlignment.Center };
    private readonly Storyboard fade = new();
    private bool dismissed = true;
    private bool shuttingDown;
    private int presentation;

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    internal TrayMenuWindow(Func<string, string> text, Action<TrayCommand, Guid?> execute)
    {
        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        Title = "EXBO Switcher";
        AutomationProperties.SetAutomationId(panel, "TrayMenu");
        var surface = new Border
        {
            Background = Brush("Side"), BorderBrush = Brush("Outline"), BorderThickness = new(1),
            CornerRadius = new(6), Padding = new(8, 6, 8, 6), Child = panel
        };
        Content = surface;
        surface.PreviewKeyDown += Navigate;

        void Item(TrayCommand command, string label, string glyph)
        {
            var line = new Grid { ColumnSpacing = 10 };
            line.ColumnDefinitions.Add(new() { Width = new(18) });
            line.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var name = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name, 1);
            line.Children.Add(name);
            var button = new Button
            {
                Content = line, Style = Application.Current.Resources["TrayItem"].As<Style>(),
                FocusVisualPrimaryBrush = Brush("Accent"), FocusVisualPrimaryThickness = new(1),
                FocusVisualSecondaryThickness = new(0), FocusVisualMargin = new(0), CornerRadius = new(4)
            };
            Guid? profileId = null;
            if (command == TrayCommand.Apply)
            {
                var marker = new Border { Width = 4, Height = 20, CornerRadius = new(2) };
                var check = new FontIcon { Glyph = "\uE73E", FontSize = 14,
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 67, 195, 142)) };
                Grid.SetColumn(check, 2);
                line.Children.Add(marker);
                line.Children.Add(check);
                AutomationProperties.SetAutomationId(button, "TrayProfile");
                favorites.Add(row =>
                {
                    profileId = row?.Value.Id;
                    button.Visibility = row == null ? Visibility.Collapsed : Visibility.Visible;
                    name.Text = row?.Name ?? "";
                    marker.Background = row?.Marker;
                    check.Visibility = row?.ActiveVisibility ?? Visibility.Collapsed;
                    AutomationProperties.SetName(button, row?.ActiveVisibility == Visibility.Visible
                        ? $"{row.Name}, {row.ActiveLabel}" : name.Text);
                    ToolTipService.SetToolTip(button, row?.Name);
                });
            }
            else
            {
                line.Children.Add(new FontIcon { Glyph = glyph, FontSize = 15 });
                AutomationProperties.SetAutomationId(button, $"Tray{command}");
                AutomationProperties.SetName(button, label);
            }
            button.Click += (_, _) =>
            {
                if (dismissed || button.Visibility != Visibility.Visible) return;
                Dismiss();
                execute(command, profileId);
            };
            items.Add(button);
            panel.Children.Add(button);
        }

        void Divider() => panel.Children.Add(new Border { Background = Brush("Outline"), Height = 1,
            Margin = new(6, 3, 6, 3) });

        Item(TrayCommand.Open, text("Open"), "\uE8A7");
        Item(TrayCommand.Launch, text("OpenLauncher"), "\uE768");
        Divider();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
            Height = 24, Margin = new(8, 0, 8, 0) };
        header.Children.Add(new FontIcon { Glyph = "\uE734", FontSize = 15, Width = 18 });
        header.Children.Add(new TextBlock { Text = text("Favorite"), Foreground = Brush("Muted"),
            FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(empty);
        panel.Children.Add(header);
        for (int i = 0; i < FavoriteLimit; i++) Item(TrayCommand.Apply, "", "");
        Divider();
        Item(TrayCommand.Exit, text("Exit"), "\uE7E8");
        var animation = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(120) };
        Storyboard.SetTarget(animation, panel);
        Storyboard.SetTargetProperty(animation, "Opacity");
        fade.Children.Add(animation);
        Activated += (_, e) =>
        {
            if (dismissed || e.WindowActivationState != WindowActivationState.Deactivated) return;
            int current = presentation;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!dismissed && presentation == current && GetForegroundWindow() != WindowNative.GetWindowHandle(this))
                    Dismiss();
            });
        };
        AppWindow.Closing += (_, e) =>
        {
            if (shuttingDown) return;
            e.Cancel = true;
            Dismiss();
        };
    }

    internal void ShowAt(int x, int y, bool animate, ProfileRow[] rows)
    {
        int current = ++presentation;
        dismissed = false;
        empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < favorites.Count; i++) favorites[i](rows.ElementAtOrDefault(i));
        var display = DisplayArea.GetFromPoint(new(x, y), DisplayAreaFallback.Nearest);
        var work = display.WorkArea;
        int left = display.OuterBounds.X + work.X, top = display.OuterBounds.Y + work.Y;
        var hwnd = WindowNative.GetWindowHandle(this);
        // Move the hidden window to the target display before querying its DPI.
        AppWindow.MoveAndResize(new(left, top, 100, 100));
        double scale = GetDpiForWindow(hwnd) / 96d;
        int Px(double value) => (int)Math.Ceiling(value * scale);
        var surface = (Border)Content;
        surface.Measure(new(260, double.PositiveInfinity));
        int width = Math.Min(work.Width, Px(260));
        int height = Math.Min(work.Height, Px(surface.DesiredSize.Height));
        int right = left + work.Width, bottom = top + work.Height;
        int gap = Px(4);
        int originX = x + width <= right ? x : x - width;
        int originY = y - height - gap >= top ? y - height - gap : y + gap;
        AppWindow.MoveAndResize(new(Math.Clamp(originX, left, right - width),
            Math.Clamp(originY, top, bottom - height), width, height));
        // Clip the fixed-size presenter's native frame to the rounded XAML surface.
        void ClipFrame()
        {
            var client = AppWindow.ClientSize;
            int dx = (AppWindow.Size.Width - client.Width) / 2;
            int dy = (AppWindow.Size.Height - client.Height) / 2;
            var region = CreateRoundRectRgn(dx, dy, dx + client.Width + 1, dy + client.Height + 1, Px(12), Px(12));
            if (region != 0 && SetWindowRgn(hwnd, region, 1) == 0) DeleteObject(region);
        }
        ClipFrame();
        void Start()
        {
            if (dismissed || current != presentation) return;
            ClipFrame();
            items[0].Focus(FocusState.Pointer);
            if (animate) fade.Begin();
        }
        void Loaded(object sender, RoutedEventArgs args)
        {
            panel.Loaded -= Loaded;
            Start();
        }
        bool loaded = panel.IsLoaded;
        if (!loaded) panel.Loaded += Loaded;
        Activate();
        TrayIcon.SetForegroundWindow(hwnd);
        if (loaded) Start();
    }

    private void Navigate(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Dismiss();
        }
        else if (e.Key is VirtualKey.Up or VirtualKey.Down)
        {
            e.Handled = true;
            int index = items.FindIndex(b => b.FocusState != FocusState.Unfocused);
            int step = e.Key == VirtualKey.Up ? -1 : 1;
            do { index = (index + step + items.Count) % items.Count; }
            while (items[index].Visibility == Visibility.Collapsed);
            items[index].Focus(FocusState.Keyboard);
        }
    }

    internal void Dismiss()
    {
        if (dismissed) return;
        dismissed = true;
        fade.Stop();
        AppWindow.Hide();
    }

    internal void Shutdown()
    {
        shuttingDown = true;
        Dismiss();
        Close();
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
    [LibraryImport("gdi32.dll")]
    private static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(nint hwnd, nint region, int redraw);
    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint obj);
}
