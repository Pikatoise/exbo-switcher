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
            trayMenu?.Shutdown();
            foreach (var form in formHosts.Values.Reverse().ToArray()) form.Close();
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

    internal void StartWithTrayMenu(Preferences settings, int x, int y)
    {
        if (tray?.Available != true)
        {
            OpenFromUser();
            return;
        }
        preferences = settings;
        initialized = true;
        AddButton.IsEnabled = true;
        TrayMenu(x, y);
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
                ? service.Profiles.Where(p => p.Favorite).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(TrayMenuWindow.FavoriteLimit)
                    .Select(p => new ProfileRow(p, p.Id == active ? T("ActiveProfile") : null)).ToArray()
                : [];
            trayMenu ??= new TrayMenuWindow(T, ExecuteTrayCommand);
            trayMenu.ShowAt(x, y, systemSettings.AnimationsEnabled, rows);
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

    private PreferencesView? preferencesView;

    private sealed class PreferencesView
    {
        public readonly CheckBox Close = new(), Favorites = new(), Startup = new();
        public readonly TextBlock Path = new() { TextWrapping = TextWrapping.Wrap };
        public readonly TextBlock Warning = new() { TextWrapping = TextWrapping.Wrap };
        public readonly Button Pick = new(), Reset = new();
        public readonly CheckBox AutoLaunchGame = new(), ExitGame = new(), DisableTray = new();
        public readonly TextBlock LauncherWarning = new() { TextWrapping = TextWrapping.Wrap };
        public readonly TextBlock StartupWarning = new() { TextWrapping = TextWrapping.Wrap };
        public readonly StackPanel Panel;

        public PreferencesView(Func<string, string> text)
        {
            Close.Content = text("CloseToTray");
            Favorites.Content = text("FavoritesFirst");
            Pick.Content = text("PickPath");
            Reset.Content = text("AutoPath");
            AutoLaunchGame.Content = new TextBlock { Text = text("AutoLaunchGame"), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(AutoLaunchGame, "SettingsAutoLaunchGame");
            ToolTipService.SetToolTip(AutoLaunchGame, text("AutoLaunchGameHint"));
            ExitGame.Content = new TextBlock { Text = text("SetupExitGame"), TextWrapping = TextWrapping.Wrap };
            DisableTray.Content = new TextBlock { Text = text("SetupDisableTray"), TextWrapping = TextWrapping.Wrap };
            StartupWarning.Text = text("StartupUnavailable");
            Warning.Text = text("TrayFailure");
            AutomationProperties.SetAutomationId(Startup, "SettingsStartup");
            AutomationProperties.SetAutomationId(ExitGame, "SettingsExitGame");
            AutomationProperties.SetAutomationId(DisableTray, "SettingsDisableTray");
            var project = new HyperlinkButton
            {
                NavigateUri = new Uri("https://github.com/Pikatoise/exbo-switcher"),
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Accent"],
                Padding = new Thickness(8, 6, 8, 6),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children =
                    {
                        new TextBlock { Text = text("GitHubProject") },
                        new FontIcon { Glyph = "\uE8A7", FontSize = 14 }
                    }
                }
            };
            AutomationProperties.SetName(project, text("GitHubProject"));
            AutomationProperties.SetAutomationId(project, "GitHubLink");
            ToolTipService.SetToolTip(project, project.NavigateUri.AbsoluteUri);
            static Border Divider() => new() { Height = 1, Margin = new Thickness(0, 6, 0, 6),
                Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Outline"] };
            Panel = new StackPanel { Spacing = 6, Children = { Favorites, Close, Warning, Startup, StartupWarning,
                Divider(),
                new TextBlock { Text = "ExboLauncher.exe", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                Path, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Pick, Reset } },
                new TextBlock { Text = text("SetupLauncher"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                AutoLaunchGame, ExitGame, DisableTray, LauncherWarning, Divider(), project } };
        }
    }

    private async Task ShowPreferences()
    {
        if (busy || dialogOpen) return;
        if (!canSaveSize) { await SettingsError("BadSettings"); return; }
        var view = preferencesView ??= new PreferencesView(T);
        var close = view.Close;
        var favorites = view.Favorites;
        var auto = view.Startup;
        close.IsChecked = preferences.CloseToTray;
        close.IsEnabled = tray?.Available == true;
        view.Warning.Visibility = close.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
        favorites.IsChecked = preferences.FavoritesFirst;
        view.AutoLaunchGame.IsChecked = preferences.AutoLaunchGame;
        auto.IsEnabled = true;
        auto.IsChecked = false;
        auto.Content = T("Startup");
        view.StartupWarning.Visibility = Visibility.Collapsed;
        try { auto.IsChecked = startup.Enabled; }
        catch (Exception e) when (SetupError(e)) { view.StartupWarning.Visibility = Visibility.Visible; }
        bool startupTouched = false;
        void TouchStartup(object sender, RoutedEventArgs args) => startupTouched = true;
        string? path = preferences.LauncherPath;
        var control = (ILauncherControl)launcher;
        string? resolved = null;
        LauncherSettingsService? settings = null;
        SetupState initial = default;
        void ReadLauncher()
        {
            resolved = null;
            settings = null;
            initial = default;
            try
            {
                resolved = control.Locate(path);
                if (resolved != null)
                {
                    settings = new(resolved);
                    initial = settings.Inspect();
                }
            }
            catch (Exception e) when (SetupError(e)) { }
            view.ExitGame.IsEnabled = initial.Available.HasFlag(SetupOption.ExitOnGameStart);
            view.DisableTray.IsEnabled = initial.Available.HasFlag(SetupOption.DisableTray);
            view.ExitGame.IsChecked = initial.Configured.HasFlag(SetupOption.ExitOnGameStart);
            view.DisableTray.IsChecked = initial.Configured.HasFlag(SetupOption.DisableTray);
            view.LauncherWarning.Text = T(resolved == null ? "SetupMissing" : "SetupUnavailable");
            view.LauncherWarning.Visibility = initial.Available.HasFlag(SetupOption.Launcher)
                ? Visibility.Collapsed : Visibility.Visible;
        }
        ReadLauncher();
        var pathLabel = view.Path;
        pathLabel.Text = path ?? T("AutoPath");
        var form = FormHost(T("Settings"));
        void Reset(object sender, RoutedEventArgs args)
        {
            path = null;
            pathLabel.Text = T("AutoPath");
            ReadLauncher();
        }
        async void Pick(object sender, RoutedEventArgs args)
        {
            try
            {
                var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(form.AppWindow.Id);
                picker.FileTypeFilter.Add(".exe");
                var file = await picker.PickSingleFileAsync();
                if (file == null) return;
                if (launcher.IsValid(file.Path))
                {
                    pathLabel.Text = path = file.Path;
                    ReadLauncher();
                }
                else await SettingsError("InvalidPath");
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
            {
                await SettingsError("LauncherError");
            }
        }
        async Task<bool> Submit()
        {
            busy = true;
            var error = "SetupFailed";
            try
            {
                await sizeWrite;
                var desired = (view.ExitGame.IsChecked == true ? SetupOption.ExitOnGameStart : 0)
                    | (view.DisableTray.IsChecked == true ? SetupOption.DisableTray : 0);
                var mask = (desired ^ initial.Configured) & initial.Available;
                if (mask != 0)
                {
                    if (!StringComparer.OrdinalIgnoreCase.Equals(control.Locate(path), resolved))
                        throw new IOException("Launcher changed.");
                    if (!await InitialSetup.PrepareAsync(control, resolved!,
                        () => Confirm(form.Title, T("SetupConfirmClose"), T("SetupCloseApply")),
                        () => Confirm(form.Title, T("SetupExitManually"), T("SetupRetry")))) return false;
                }
                var next = preferences with
                {
                    LauncherPath = path,
                    AutoLaunchGame = view.AutoLaunchGame.IsChecked == true,
                    CloseToTray = close.IsChecked == true,
                    FavoritesFirst = favorites.IsChecked == true
                };
                var changes = new SetupChanges();
                await changes.ExecuteAsync(async () =>
                {
                    if (mask != 0) settings!.Apply(mask, desired, changes, control);
                    error = "StartupUnavailable";
                    if (startupTouched) startup.Set(auto.IsChecked == true, changes);
                    error = "StorageError";
                    await preferencesStore.SaveAsync(next);
                });
                bool reorder = preferences.FavoritesFirst != next.FavoritesFirst;
                preferences = next;
                if (reorder && AddButton.IsEnabled) Refresh(SelectedProfile?.Id);
                return true;
            }
            catch (Exception e) when (SetupError(e))
            {
                await Notice(form.Title, T(e is SetupRollbackException ? "SetupRollbackError" : error));
                return false;
            }
            finally { busy = false; }
        }
        view.Reset.Click += Reset;
        view.Pick.Click += Pick;
        auto.Click += TouchStartup;
        try { await ShowForm(form, view.Panel, 604, submit: Submit); }
        finally
        {
            view.Reset.Click -= Reset;
            view.Pick.Click -= Pick;
            auto.Click -= TouchStartup;
        }
    }
}
