using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    // Keep the typed presenter available even when Native AOT projects AppWindow.Presenter as its base type.
    private readonly OverlappedPresenter presenter = OverlappedPresenter.Create();
    private readonly DispatcherTimer sizeTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private Task sizeWrite = Task.CompletedTask;
    private bool canSaveSize;
    private (double Width, double Height)? lastSize;

    private void InitializeWindowSize()
    {
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        var area = display.WorkArea;
        var bounds = display.OuterBounds;
        double scale = Root.XamlRoot.RasterizationScale;
        int width = (int)Math.Clamp(Math.Round((preferences.WindowWidth ?? 860) * scale), 0, area.Width);
        int height = (int)Math.Clamp(Math.Round((preferences.WindowHeight ?? 540) * scale), 0, area.Height);
        var minimum = UpdateLayoutLimits(width);
        width = Math.Max(width, minimum.Width);
        height = Math.Max(height, minimum.Height);
        AppWindow.MoveAndResize(new(
            bounds.X + area.X + (area.Width - width) / 2,
            bounds.Y + area.Y + (area.Height - height) / 2,
            width, height));

        sizeTimer.Tick += (_, _) =>
        {
            if (busy || !sizeWrite.IsCompleted) return;
            sizeTimer.Stop();
            sizeWrite = SaveWindowSize();
        };
        // Resizing synchronously inside XamlRoot.Changed can leave the visual tree at the old size.
        AppWindow.Changed += (_, args) =>
        {
            if (args.DidSizeChange || args.DidPresenterChange)
                DispatcherQueue.TryEnqueue(WindowSizeChanged);
        };
        Root.XamlRoot.Changed += (_, _) => DispatcherQueue.TryEnqueue(WindowSizeChanged);
        WindowSizeChanged();
    }

    private SizeInt32 UpdateLayoutLimits(int width)
    {
        double scale = Root.XamlRoot.RasterizationScale;
        int frameWidth = AppWindow.Size.Width - AppWindow.ClientSize.Width;
        // The extended title bar reserves one physical pixel along the top of the client area.
        int frameHeight = AppWindow.Size.Height - AppWindow.ClientSize.Height + 1;
        var border = FrameBorder.BorderThickness;
        bool compact = width - frameWidth < (560 + border.Left + border.Right) * scale;
        if (compact != (ProfilePane.Visibility == Visibility.Collapsed))
        {
            ProfilePane.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetRow(Sidebar, compact ? 1 : 0);
            Grid.SetRowSpan(Sidebar, compact ? 1 : 2);
            Grid.SetColumnSpan(Sidebar, compact ? 2 : 1);
            Grid.SetColumn(DragRegion, compact ? 0 : 1);
            Grid.SetColumnSpan(DragRegion, compact ? 2 : 1);
        }

        var rows = Sidebar.RowDefinitions;
        double minHeight = rows[0].ActualHeight + rows[1].ActualHeight + Profiles.MinHeight
            + rows[3].ActualHeight + rows[4].ActualHeight + border.Top + border.Bottom
            + (compact ? Root.RowDefinitions[0].Height.Value : 0);
        double minWidth = Root.ColumnDefinitions[0].Width.Value + border.Left + border.Right;
        var minimum = new SizeInt32(
            frameWidth + (int)Math.Ceiling(minWidth * scale),
            frameHeight + (int)Math.Ceiling(minHeight * scale));
        if (presenter.PreferredMinimumWidth != minimum.Width)
            presenter.PreferredMinimumWidth = minimum.Width;
        if (presenter.PreferredMinimumHeight != minimum.Height)
            presenter.PreferredMinimumHeight = minimum.Height;
        return minimum;
    }

    private void WindowSizeChanged()
    {
        if (exiting || presenter.State == OverlappedPresenterState.Minimized) return;
        var size = AppWindow.Size;
        var minimum = UpdateLayoutLimits(size.Width);
        if (presenter.State != OverlappedPresenterState.Restored) return;
        if (size.Width < minimum.Width || size.Height < minimum.Height)
        {
            size = new(Math.Max(size.Width, minimum.Width), Math.Max(size.Height, minimum.Height));
            AppWindow.Resize(size);
        }

        double scale = Root.XamlRoot.RasterizationScale;
        var current = (size.Width / scale, size.Height / scale);
        if (current == lastSize) return;
        lastSize = current;
        sizeTimer.Stop();
        sizeTimer.Start();
    }

    private async Task FlushWindowSize()
    {
        sizeTimer.Stop();
        await sizeWrite;
        await SaveWindowSize();
    }

    private async Task SaveWindowSize()
    {
        if (!canSaveSize || lastSize is not { } size ||
            (preferences.WindowWidth == size.Width && preferences.WindowHeight == size.Height)) return;
        var next = preferences with { WindowWidth = size.Width, WindowHeight = size.Height };
        try
        {
            await preferencesStore.SaveAsync(next);
            preferences = next;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
    }
}
