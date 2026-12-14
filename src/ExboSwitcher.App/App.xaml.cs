using Microsoft.UI.Xaml;

namespace ExboSwitcher.App;

public partial class App : Application
{
    private MainWindow? window;
    private InstanceGate? gate;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        gate = new InstanceGate(() => queue.TryEnqueue(() => window?.OpenFromUser()));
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
        var store = new Infrastructure.AccountStore(directory, protector);
#if SYNTHETIC_DESKTOP
        var launcher = new DemoLauncher(directory);
        var startup = new Infrastructure.StartupRegistration(Environment.ProcessPath!, launcher.Branch);
#else
        var launcher = new Infrastructure.LauncherService();
        var startup = new Infrastructure.StartupRegistration(Environment.ProcessPath!);
#endif
        var journal = new Infrastructure.RestartJournal(directory, protector);
        var accounts = new Core.AccountService(store, TimeProvider.System);
#if SYNTHETIC_DESKTOP
        Task.Run(async () =>
        {
            if (await accounts.LoadAsync() != Core.Result.Success || accounts.Profiles.Count != 0) return;
            Core.ImportCard[] cards =
            [
                new("Аврора", null, @"C:\Games\Demo\Aurora", new("Аврора", true, "demo-aurora")),
                new("Вега", null, @"C:\Games\Demo\Vega", new("Вега", false, "demo-vega")),
                new("Орион", null, @"D:\Games\Demo\Orion", new("Орион", true, "demo-orion")),
                new("Сириус", null, @"D:\Games\Demo\Sirius", new("Сириус", false, "demo-sirius"))
            ];
            if (await accounts.ImportCardsAsync(cards) != Core.Result.Success) return;
            foreach (var profile in accounts.Profiles)
            {
                var color = (Core.ProfileColor)Array.FindIndex(cards, c => c.Card.Id == profile.Card.Id);
                await accounts.EditAsync(profile.Id, profile.Name, "Тестовая карточка · " + profile.Card.Id, color);
            }
            await accounts.ToggleFavoriteAsync(accounts.Profiles[0].Id);
        }).GetAwaiter().GetResult();
#endif
        window = new MainWindow(accounts,
            preferences, launcher, new Infrastructure.RegFileImporter(), new Infrastructure.RegFileExporter(),
            new Core.LauncherRestart(launcher, journal), journal,
            startup);
        window.Closed += (_, _) => gate.Dispose();
#if SYNTHETIC_DESKTOP
        window.Title = "EXBO Switcher · Демо";
#endif
        window.Activate();
    }
}
