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
    private TrayMenuWindow? trayMenu;
    private bool openingMenu;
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
        tray.MinimizedChanged += TrackRestore;
        tray.Toggle += () => DispatcherQueue.TryEnqueue(ToggleVisibility);
        tray.MenuRequested += (x, y) => DispatcherQueue.TryEnqueue(() => TrayMenu(x, y));
        tray.Unavailable += () => DispatcherQueue.TryEnqueue(BringForward);
        AppWindow.Closing += OnClosing;
        Closed += (_, _) =>
        {
            trayMenu?.Dismiss();
            tray.Dispose();
        };
    }

    internal void BringForward()
    {
        trayMenu?.Dismiss();
        if (formWindow != null)
        {
            formWindow.Activate();
            TrayIcon.SetForegroundWindow(WindowNative.GetWindowHandle(formWindow));
            return;
        }
        activationRequested = true;
        AppWindow.Show();
        if (presenter.State == OverlappedPresenterState.Minimized)
            presenter.Restore();
        Activate();
        TrayIcon.SetForegroundWindow(WindowNative.GetWindowHandle(this));
    }

    private void ToggleVisibility()
    {
        trayMenu?.Dismiss();
        if (AppWindow.IsVisible && tray?.Available == true && !dialogOpen && !busy &&
            presenter.State != OverlappedPresenterState.Minimized)
            AppWindow.Hide();
        else OpenFromUser();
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
            return;
        }
        args.Cancel = true;
        Shutdown();
    }

    private async void TrayMenu(int x, int y)
    {
        if (exiting || tray is null || openingMenu) return;
        if (!initialized || busy || dialogOpen)
        {
            BringForward();
            return;
        }
        openingMenu = true;
        try
        {
            trayMenu?.Dismiss();
            if (AddButton.IsEnabled && !await Run(service.LoadAsync, loading: true)) return;
            if (exiting || dialogOpen || busy || !tray.Available) return;
            var active = RegistryProfileId();
            ProfileRow[] rows = AddButton.IsEnabled
                ? service.Search("").Where(p => p.Favorite).Take(3)
                    .Select(p => new ProfileRow(p, p.Id == active ? T("ActiveProfile") : null)).ToArray()
                : [];
            var menu = new TrayMenuWindow(rows, T, ExecuteTrayCommand);
            trayMenu = menu;
            menu.Closed += (_, _) => { if (trayMenu == menu) trayMenu = null; };
            menu.ShowAt(x, y, systemSettings.AnimationsEnabled);
        }
        finally { openingMenu = false; }
    }

    private async void ExecuteTrayCommand(TrayCommand command, Guid? id)
    {
        if (exiting || busy || dialogOpen) return;
        switch (command)
        {
            case TrayCommand.Open: OpenFromUser(); break;
            case TrayCommand.Launch: await Launch(); break;
            case TrayCommand.Exit: Shutdown(); break;
            case TrayCommand.Apply when AddButton.IsEnabled:
                if (service.Profiles.FirstOrDefault(p => p.Id == id && p.Favorite) is { } profile)
                    await ApplyProfile(profile);
                break;
        }
    }

    private async void Shutdown()
    {
        exiting = true;
        await Task.Yield();
        await FlushWindowSize();
        Close();
    }

    private async Task LoadPreferences()
    {
#if !SYNTHETIC_DESKTOP
        try { startup.UpgradeExistingEntry(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            await SettingsError("StartupUnavailable");
        }
#endif
        busy = true;
        try
        {
            preferences = await preferencesStore.LoadAsync();
            if (!preferences.InitialSetupCompleted) await preferencesStore.SaveAsync(preferences);
            canSaveSize = true;
            if (Environment.GetCommandLineArgs().Contains(StartupRegistration.TrayArgument)
                && !activationRequested && tray?.Available == true)
                AppWindow.Hide();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or System.Security.SecurityException)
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
        await Notice(T("Settings"), T(key));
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
        if (result is LauncherResult.Started) return;
        BringForward();
        var message = T(result switch
        {
            LauncherResult.Missing => "LauncherMissing",
            LauncherResult.AlreadyRunning => "LauncherRunning",
            _ => "LauncherError"
        });
        if (result == LauncherResult.AlreadyRunning) await Notice(T("OpenLauncher"), message);
        else if (await Confirm(T("OpenLauncher"), message, T("Settings"), T("Close"))) await ShowPreferences();
    }

    private async Task ShowPreferences()
    {
        if (busy || dialogOpen) return;
        if (!canSaveSize) { await SettingsError("BadSettings"); return; }
        CheckBox Option(string key, bool value) => new() { Content = T(key), IsChecked = value };
        var close = Option("CloseToTray", preferences.CloseToTray);
        var favorites = Option("FavoritesFirst", preferences.FavoritesFirst);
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
        var panel = new StackPanel { Spacing = 6, Children = { favorites, close, auto,
            new Border { Height = 1, Margin = new Thickness(0, 6, 0, 6),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 36, 83, 106)) },
            new TextBlock { Text = "ExboLauncher.exe", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
            pathLabel, actions } };
        if (tray?.Available != true)
        {
            close.IsEnabled = false;
            panel.Children.Add(new TextBlock { Text = T("TrayFailure"), TextWrapping = TextWrapping.Wrap });
        }
        var form = new Window { Title = T("Settings") };
        reset.Click += (_, _) =>
        {
            path = null;
            pathLabel.Text = T("AutoPath");
        };
        pick.Click += async (_, _) =>
        {
            try
            {
                var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(form.AppWindow.Id);
                picker.FileTypeFilter.Add(".exe");
                var file = await picker.PickSingleFileAsync();
                if (file == null) return;
                if (launcher.IsValid(file.Path))
                    pathLabel.Text = path = file.Path;
                else await SettingsError("InvalidPath");
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
            {
                await SettingsError("LauncherError");
            }
        };
        var setup = new Button { Content = T("InitialSetup") };
        AutomationProperties.SetAutomationId(setup, "InitialSetupButton");
        setup.Click += async (_, _) =>
        {
            if (formWindow != form) return;
            var applied = await ShowInitialSetup(path, automatic: false);
            if (applied.HasFlag(SetupOption.Startup)) auto.IsChecked = previous = true;
            if (applied.HasFlag(SetupOption.CloseToTray)) close.IsChecked = true;
        };
        panel.Children.Add(setup);
        if (await ShowForm(form, panel, 452) != FormResult.Primary) return;
        busy = true;
        await sizeWrite;
        var next = preferences with
        {
            LauncherPath = path,
            CloseToTray = close.IsChecked == true,
            FavoritesFirst = favorites.IsChecked == true
        };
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
            bool reorder = preferences.FavoritesFirst != next.FavoritesFirst;
            preferences = next;
            canSaveSize = true;
            if (reorder && AddButton.IsEnabled) Refresh(SelectedProfile?.Id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            await SettingsError("StorageError");
        }
        finally { busy = false; }
    }
}
