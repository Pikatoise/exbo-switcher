using ExboSwitcher.Infrastructure;
using ExboSwitcher.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinRT.Interop;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly PreferencesStore preferencesStore;
    private readonly ILauncherService launcher;
    private Preferences preferences = new();
    private TrayIcon? tray;
    private bool exiting;
    private bool dialogOpen;
    private bool activationRequested;
    private bool initialized;

    private void SetupDesktop()
    {
        LauncherButton.Content = T("OpenLauncher");
        AutomationProperties.SetName(SettingsButton, T("Settings"));
        ToolTipService.SetToolTip(SettingsButton, T("Settings"));
        tray = new TrayIcon(WindowNative.GetWindowHandle(this));
        tray.Toggle += () => DispatcherQueue.TryEnqueue(ToggleVisibility);
        tray.MenuRequested += (x, y) => DispatcherQueue.TryEnqueue(() => TrayMenu(x, y));
        tray.Unavailable += () => DispatcherQueue.TryEnqueue(BringForward);
        AppWindow.Closing += OnClosing;
        Closed += (_, _) => tray.Dispose();
    }

    internal void BringForward()
    {
        activationRequested = true;
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
        TrayIcon.SetForegroundWindow(WindowNative.GetWindowHandle(this));
    }

    private void ToggleVisibility()
    {
        if (AppWindow.IsVisible && tray?.Available == true && !dialogOpen && !busy &&
            AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized })
            AppWindow.Hide();
        else BringForward();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (exiting) return;
        if (busy || dialogOpen)
        {
            args.Cancel = true;
            return;
        }
        if (preferences.CloseToTray && tray?.Available == true)
        {
            args.Cancel = true;
            sender.Hide();
        }
    }

    private async void TrayMenu(int x, int y)
    {
        if (exiting || tray is null) return;
        if (!initialized || busy || dialogOpen)
        {
            BringForward();
            return;
        }
        if (AddButton.IsEnabled) await Run(service.LoadAsync, loading: true);
        if (exiting || dialogOpen || busy) return;
        ProfileRow[] rows = AddButton.IsEnabled
            ? service.Search("").Select(p => new ProfileRow(p)).ToArray() : [];
        uint command = tray.ShowMenu(x, y, T("Open"), T("OpenLauncher"), T("Add"), T("SaveSession"),
            T("Settings"), T("Exit"), T("SignIn"), rows);
        if (command == 0 || busy || dialogOpen) return;
        if (command == 4)
        {
            Shutdown();
            return;
        }
        if (command == 5)
        {
            await Launch();
            return;
        }
        BringForward();
        switch (command)
        {
            case 6:
                await Sessions.SaveSessionCommand.ExecuteAsync(null);
                break;
            case 2 when AddButton.IsEnabled:
                await Editor(null);
                break;
            case 3:
                await ShowPreferences();
                break;
            case >= 100 when command - 100 < rows.Length:
                Search.Text = "";
                Refresh(rows[command - 100].Value.Id);
                await Sessions.SignInCommand.ExecuteAsync(null);
                break;
        }
    }

    private void Shutdown()
    {
        exiting = true;
        Close();
    }

    private async Task LoadPreferences()
    {
        busy = true;
        try
        {
            preferences = await preferencesStore.LoadAsync();
            if (preferences.StartMinimized && !activationRequested && tray?.Available == true)
                AppWindow.Hide();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            await SettingsError("BadSettings");
        }
        finally
        {
            busy = false;
            initialized = true;
        }
    }

    private async Task SettingsError(string key)
    {
        BringForward();
        await ShowDialog(new ContentDialog { XamlRoot = Root.XamlRoot, Title = T("Settings"),
            Content = T(key), CloseButtonText = T("Close") });
    }

    private async Task<ContentDialogResult> ShowDialog(ContentDialog dialog)
    {
        if (dialogOpen) return ContentDialogResult.None;
        dialogOpen = true;
        try { return await dialog.ShowAsync(); }
        finally { dialogOpen = false; }
    }

    private async void OpenPreferences(object sender, RoutedEventArgs args) => await ShowPreferences();

    private async void OpenLauncher(object sender, RoutedEventArgs args) => await Launch();

    private async Task Launch()
    {
        if (busy || dialogOpen || !initialized) return;
        busy = true;
        LauncherButton.IsEnabled = false;
        LauncherResult result;
        try { result = await launcher.OpenAsync(preferences.LauncherPath); }
        finally
        {
            busy = false;
            LauncherButton.IsEnabled = true;
        }
        if (result is LauncherResult.Started or LauncherResult.Activated) return;
        BringForward();
        var message = T(result switch
        {
            LauncherResult.Missing => "LauncherMissing",
            LauncherResult.AlreadyRunning => "LauncherRunning",
            _ => "LauncherError"
        });
        var dialog = Dialog(T("OpenLauncher"), message, T("Settings"));
        dialog.CloseButtonText = T("Close");
        if (result == LauncherResult.AlreadyRunning) dialog.PrimaryButtonText = "";
        if (await ShowDialog(dialog) == ContentDialogResult.Primary) await ShowPreferences();
    }

    private async Task ShowPreferences()
    {
        if (busy || dialogOpen) return;
        CheckBox Option(string key, bool value) => new() { Content = T(key), IsChecked = value };
        var close = Option("CloseToTray", preferences.CloseToTray);
        var minimize = Option("StartMinimized", preferences.StartMinimized);
        var favorites = Option("FavoritesFirst", preferences.FavoritesFirst);
        var recent = Option("RecentFirst", preferences.RecentFirst);
        var confirm = Option("ConfirmDeletion", preferences.ConfirmDeletion);
        var mask = Option("MaskLogin", preferences.MaskLogin);
        var notifications = Option("Notifications", preferences.Notifications);
        var animations = Option("Animations", preferences.Animations);
        var auto = Option("Startup", false);
        bool previous = false;
        try { auto.IsChecked = previous = startup.Enabled; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            auto.IsEnabled = false;
            auto.Content = T("StartupUnavailable");
        }
        string? path = preferences.LauncherPath;
        var pathLabel = new TextBlock { Text = path ?? T("AutoPath"), TextWrapping = TextWrapping.Wrap };
        var pick = new Button { Content = T("PickPath") };
        var reset = new Button { Content = T("AutoPath") };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { pick, reset } };
        var panel = new StackPanel { Spacing = 6, Children = { favorites, recent, confirm, mask, close, minimize,
            auto, notifications, animations,
            new TextBlock { Text = "ExboLauncher.exe", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
            pathLabel, actions } };
        if (tray?.Available != true)
        {
            minimize.IsEnabled = close.IsEnabled = false;
            panel.Children.Add(new TextBlock { Text = T("TrayFailure"), TextWrapping = TextWrapping.Wrap });
        }
        var dialog = Dialog(T("Settings"), new ScrollViewer { Content = panel, MaxHeight = 340 }, T("Save"));
        reset.Click += (_, _) =>
        {
            path = null;
            pathLabel.Text = T("AutoPath");
        };
        pick.Click += async (_, _) =>
        {
            try
            {
                var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
                picker.FileTypeFilter.Add(".exe");
                var file = await picker.PickSingleFileAsync();
                if (file == null) return;
                if (launcher.IsValid(file.Path))
                    pathLabel.Text = path = file.Path;
                else pathLabel.Text = T("InvalidPath") + "\n" + (path ?? T("AutoPath"));
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
            {
                pathLabel.Text = T("LauncherError");
            }
        };
        dialog.SecondaryButtonText = T("ExitShort");
        var result = await ShowDialog(dialog);
        if (result == ContentDialogResult.Secondary)
        {
            Shutdown();
            return;
        }
        if (result != ContentDialogResult.Primary) return;
        var next = preferences with
        {
            LauncherPath = path,
            CloseToTray = close.IsChecked == true,
            StartMinimized = minimize.IsChecked == true,
            FavoritesFirst = favorites.IsChecked == true,
            RecentFirst = recent.IsChecked == true,
            ConfirmDeletion = confirm.IsChecked == true,
            MaskLogin = mask.IsChecked == true,
            Notifications = notifications.IsChecked == true,
            Animations = animations.IsChecked == true
        };
        busy = true;
        try
        {
            bool changed = auto.IsEnabled && previous != (auto.IsChecked == true);
            if (changed) startup.Set(!previous);
            try { await preferencesStore.SaveAsync(next); }
            catch
            {
                if (changed) startup.Set(previous);
                throw;
            }
            preferences = next;
            if (AddButton.IsEnabled) Refresh(Active?.Id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            await SettingsError("StorageError");
        }
        finally { busy = false; }
    }
}
