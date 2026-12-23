using ExboSwitcher.Infrastructure;
using ExboSwitcher.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using WinRT.Interop;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly SettingsViewModel settingsModel;
    private readonly ILauncherService launcher;
    private Preferences preferences => settingsModel.Current;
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
        settingsModel.InitializeTray(settings);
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
            await settingsModel.LoadAsync();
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
            LauncherResult.Missing => preferences.LauncherPath == null ? "LauncherMissing" : "ManualMissing",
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
        public readonly Button Pick = new();
        public readonly CheckBox AutoLaunchGame = new(), LauncherTray = new(), AutoPath = new();
        public readonly Expander AppSection, LauncherSection;
        public readonly TextBlock LauncherWarning = new() { TextWrapping = TextWrapping.Wrap };
        public readonly TextBlock StartupWarning = new() { TextWrapping = TextWrapping.Wrap };
        public readonly StackPanel Panel;

        public PreferencesView(Func<string, string> text)
        {
            Close.Content = text("CloseToTray");
            var favoritesLabel = text("FavoritesFirst");
            Favorites.Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Inlines =
                {
                    new Run { Text = favoritesLabel },
                    new Run { Text = "\u00A0★", Foreground = ProfileColorOption.BrushFor(ProfileColor.Blue) }
                }
            };
            AutomationProperties.SetName(Favorites, favoritesLabel);
            Favorites.HorizontalAlignment = HorizontalAlignment.Stretch;
            Pick.Content = text("PickPath");
            AutoPath.Content = text("AutoPath");
            AutomationProperties.SetAutomationId(Favorites, "SettingsFavorites");
            AutomationProperties.SetAutomationId(AutoPath, "SettingsAutoPath");
            AutomationProperties.SetAutomationId(Pick, "SettingsPickPath");
            AutomationProperties.SetAutomationId(Path, "SettingsPath");
            AutoLaunchGame.Content = new TextBlock { Text = text("AutoLaunchGame"), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(AutoLaunchGame, "SettingsAutoLaunchGame");
            ToolTipService.SetToolTip(AutoLaunchGame, text("AutoLaunchGameHint"));
            LauncherTray.Content = text("CloseToTray");
            StartupWarning.Text = text("StartupUnavailable");
            Warning.Text = text("TrayFailure");
            AutomationProperties.SetAutomationId(Startup, "SettingsStartup");
            AutomationProperties.SetAutomationId(LauncherTray, "SettingsLauncherTray");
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
            Expander Section(string key, string id, params UIElement[] items)
            {
                var content = new StackPanel { Spacing = 4 };
                foreach (var item in items) content.Children.Add(item);
                var section = new Expander
                {
                    Header = text(key), Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 10)
                };
                AutomationProperties.SetAutomationId(section, id);
                return section;
            }
            AppSection = Section("SetupSwitcher", "SettingsAppSection", Favorites, Close, Warning, Startup, StartupWarning);
            LauncherSection = Section("SetupLauncher", "SettingsLauncherSection",
                AutoLaunchGame, LauncherTray, SettingHint(text("LauncherTrayHint")), LauncherWarning, Divider(),
                new TextBlock { Text = "ExboLauncher.exe", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                Path, AutoPath, Pick);
            Panel = new StackPanel { Spacing = 8, Children = { AppSection, LauncherSection, Divider(), project } };
        }
    }

    private async Task ShowPreferences()
    {
        if (busy || dialogOpen) return;
        if (!settingsModel.CanSave) { await SettingsError("BadSettings"); return; }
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
        view.AppSection.IsExpanded = view.LauncherSection.IsExpanded = false;
        string? manualPath = preferences.LauncherPath;
        view.AutoPath.IsChecked = manualPath == null;
        string? path = manualPath;
        var control = (ILauncherControl)launcher;
        string? resolved = null;
        LauncherSettingsService? settings = null;
        SetupState initial = default;
        void ReadLauncher()
        {
            var previousPath = resolved;
            bool preserveTray = initial.CanSetLauncherTray && initial.LauncherTray != view.LauncherTray.IsChecked;
            resolved = null;
            settings = null;
            initial = default;
            try
            {
                if (view.AutoPath.IsChecked == true || path != null) resolved = control.Locate(path);
                if (resolved != null)
                {
                    settings = launcherSettings(resolved);
                    initial = settings.Inspect();
                }
            }
            catch (Exception e) when (SetupError(e)) { }
            view.LauncherTray.IsEnabled = initial.CanSetLauncherTray;
            if (!preserveTray || !initial.CanSetLauncherTray || !StringComparer.OrdinalIgnoreCase.Equals(previousPath, resolved))
                view.LauncherTray.IsChecked = initial.CanSetLauncherTray && initial.LauncherTray;
            view.LauncherWarning.Text = T(resolved != null ? "SetupUnavailable" :
                view.AutoPath.IsChecked == true ? "SetupMissing" : "ManualMissing");
            view.LauncherWarning.Visibility = initial.CanSetLauncherTray ? Visibility.Collapsed : Visibility.Visible;
            view.Pick.IsEnabled = view.AutoPath.IsChecked != true;
            view.Path.Text = view.Pick.IsEnabled ? path ?? T("PathNotFound")
                : string.Format(T("AutoPathLabel"), resolved ?? T("PathNotFound"));
        }
        ReadLauncher();
        var form = FormHost(T("Settings"));
        void TogglePath(object sender, RoutedEventArgs args)
        {
            path = view.AutoPath.IsChecked == true ? null : (manualPath ??= resolved);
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
                    manualPath = path = file.Path;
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
                await settingsModel.PendingResize;
                if (view.AutoPath.IsChecked != true && (path == null || !launcher.IsValid(path)))
                {
                    view.LauncherSection.IsExpanded = true;
                    await Notice(form.Title, T("ManualMissing"));
                    return false;
                }
                bool minimize = view.LauncherTray.IsChecked == true;
                bool update = initial.NeedsLauncherUpdate(minimize);
                if (update)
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
                bool reorder = preferences.FavoritesFirst != next.FavoritesFirst;
                var changes = new SetupChanges();
                await changes.ExecuteAsync(async () =>
                {
                    if (update) settings!.SetTray(minimize, changes, control);
                    error = "StartupUnavailable";
                    if (startupTouched) startup.Set(auto.IsChecked == true, changes);
                    error = "StorageError";
                    await settingsModel.SaveAsync(next);
                });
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
        view.AutoPath.Click += TogglePath;
        view.Pick.Click += Pick;
        auto.Click += TouchStartup;
        var previous = form.Scroll.VerticalScrollBarVisibility;
        form.Scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        try { await ShowForm(form, view.Panel, 604, submit: Submit, splitButtons: true); }
        finally
        {
            form.Scroll.VerticalScrollBarVisibility = previous;
            view.AutoPath.Click -= TogglePath;
            view.Pick.Click -= Pick;
            auto.Click -= TouchStartup;
        }
    }
}
