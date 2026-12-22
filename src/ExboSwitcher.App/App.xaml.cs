using Microsoft.UI.Xaml;

namespace ExboSwitcher.App;

public partial class App : Application
{
    private MainWindow? window;
    private InstanceGate? gate;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        bool openingRequested = false;
        Action? open = null;
        gate = new InstanceGate(() => queue.TryEnqueue(() =>
        {
            openingRequested = true;
            open?.Invoke();
        }));
        if (!gate.Primary)
        {
            gate.Dispose();
            Exit();
            return;
        }
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExboSwitcher");
#if SYNTHETIC_DESKTOP
        directory = Path.Combine(directory, "Demo");
        if (Guid.TryParse(Environment.GetEnvironmentVariable("EXBO_DEMO_SESSION"), out var session))
            directory = Path.Combine(directory, session.ToString("N"));
#endif
        var preferences = new Infrastructure.PreferencesStore(directory);
        var protector = new Infrastructure.UserProtector();
        Core.IAccountStore store = new Infrastructure.AccountStore(directory, protector);
#if CATALOG_BENCHMARK
        store = new CountingStore(store);
#endif
#if SYNTHETIC_DESKTOP
        var launcher = new DemoLauncher(directory);
        var startup = new Infrastructure.StartupRegistration(Environment.ProcessPath!, launcher.Branch);
#else
        var launcher = new Infrastructure.LauncherService();
        var startup = new Infrastructure.StartupRegistration(Environment.ProcessPath!);
        var stopMonitor = new CancellationTokenSource();
        var monitor = new Infrastructure.GameExitMonitor(launcher, preferences);
        var monitorTask = Task.Run(() => monitor.RunAsync(stopMonitor.Token));
#endif
        var journal = new Infrastructure.RestartJournal(directory, protector);
        var accounts = new Core.AccountService(store, TimeProvider.System);
#if SYNTHETIC_DESKTOP
        Task.Run(async () =>
        {
            if (await accounts.LoadAsync() != Core.Result.Success || accounts.Profiles.Count != 0) return;
            Core.ImportCard[] cards =
            [
                new("RiftWalker", null, @"C:\Games\Demo\EXBO", new("RiftWalker", true, "demo-riftwalker")),
                new("Krot_74", null, @"C:\Games\Demo\EXBO", new("Krot_74", false, "demo-krot")),
                new("SilentFox", null, @"D:\Games\Demo\EXBO", new("SilentFox", true, "demo-fox")),
                new("VektorX", null, @"D:\Games\Demo\EXBO", new("VektorX", false, "demo-vektor"))
            ];
            if (await accounts.ImportCardsAsync(cards) != Core.Result.Success) return;
            string[] notes = ["Основной профиль", "Для игры с друзьями", "Для одиночных вылазок", "Запасной профиль"];
            foreach (var profile in accounts.Profiles)
            {
                int index = Array.FindIndex(cards, c => c.Card.Id == profile.Card.Id);
                await accounts.EditAsync(profile.Id, profile.Name, notes[index], (Core.ProfileColor)index);
            }
            await accounts.ToggleFavoriteAsync(accounts.Profiles[0].Id);
        }).GetAwaiter().GetResult();
#endif
        TrayIcon? startupIcon = null;
        MainWindow CreateWindow()
        {
            startupIcon?.Dispose();
            startupIcon = null;
#if SYNTHETIC_DESKTOP
            var hive = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DemoLauncher.RegistryRoot);
            var registry = new Infrastructure.EbxoSettings(hive);
#else
            var registry = new Infrastructure.EbxoSettings();
#endif
            window = new MainWindow(accounts,
                preferences, launcher, new Infrastructure.RegFileImporter(), new Infrastructure.RegFileExporter(),
                new Core.LauncherRestart(launcher, journal), journal, startup, registry,
                static path => new Infrastructure.LauncherSettingsService(path));
#if SYNTHETIC_DESKTOP
            window.Closed += (_, _) => hive.Dispose();
#endif
            window.Closed += (_, _) => gate.Dispose();
#if !SYNTHETIC_DESKTOP
            window.Closed += async (_, _) =>
            {
                stopMonitor.Cancel();
                try { await monitorTask.ConfigureAwait(false); }
                catch (OperationCanceledException) when (stopMonitor.IsCancellationRequested) { }
                catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
                finally { stopMonitor.Dispose(); }
            };
#endif
#if SYNTHETIC_DESKTOP
            window.Title = "EXBO Switcher · Демо";
#endif
            open = window.OpenFromUser;
            return window;
        }

        if (Environment.GetCommandLineArgs().Contains(Infrastructure.StartupRegistration.TrayArgument))
        {
            var settings = await PrepareTrayStartup(preferences, startup, accounts, journal);
            if (!openingRequested && settings != null && (startupIcon = TrayIcon.CreateStartupIcon()) != null)
            {
                open = () => CreateWindow().OpenFromUser();
                void Show() => queue.TryEnqueue(() => open());
                startupIcon.Toggle += Show;
                startupIcon.Unavailable += Show;
                startupIcon.MenuRequested += (x, y) => queue.TryEnqueue(() =>
                {
                    if (window == null) CreateWindow().StartWithTrayMenu(settings, x, y);
                });
                return;
            }
        }
        CreateWindow().Activate();
    }

    private static async Task<Infrastructure.Preferences?> PrepareTrayStartup(
        Infrastructure.PreferencesStore preferences, Infrastructure.StartupRegistration startup,
        Core.AccountService accounts, Infrastructure.RestartJournal journal)
    {
        // Fall back to the normal startup flow for all errors and pending recovery.
        try
        {
#if !SYNTHETIC_DESKTOP
            startup.UpgradeExistingEntry();
#endif
            var settings = await preferences.LoadAsync();
            if (!settings.InitialSetupCompleted) await preferences.SaveAsync(settings);
            if (journal.Read() != null || await accounts.LoadAsync() != Core.Result.Success) return null;
            return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or System.Security.SecurityException or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}
