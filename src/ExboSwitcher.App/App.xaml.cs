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
        gate = new InstanceGate(() => queue.TryEnqueue(() => window?.BringForward()));
        if (!gate.Primary)
        {
            gate.Dispose();
            Exit();
            return;
        }
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExboSwitcher");
#if SYNTHETIC_DESKTOP
        directory = Directory.CreateTempSubdirectory("ExboSwitcher-Test-").FullName;
#endif
        var protector = new Infrastructure.UserProtector();
        var store = new Infrastructure.AccountStore(directory, protector);
        var launcher = new Infrastructure.LauncherService();
        var journal = new Infrastructure.RestartJournal(directory, protector);
        var accounts = new Core.AccountService(store, TimeProvider.System);
#if SYNTHETIC_DESKTOP
        Task.Run(async () =>
        {
            await accounts.LoadAsync();
            await accounts.ImportAsync(Enumerable.Range(1, 100).Select(i => $"Профиль {i:D3} " + new string('Ж', 65)).ToArray());
            await accounts.EditAsync(accounts.Profiles[0].Id, "Профиль 001", "Synthetic note",
                Core.ProfileColor.Violet, "SyntheticLogin");
        }).GetAwaiter().GetResult();
#endif
        window = new MainWindow(accounts,
            new Infrastructure.PreferencesStore(directory), launcher, new Infrastructure.RegFileImporter(),
            new Core.LauncherRestart(launcher, journal), journal,
            new Infrastructure.StartupRegistration(Environment.ProcessPath!));
        window.Closed += (_, _) => gate.Dispose();
        window.Activate();
    }
}
