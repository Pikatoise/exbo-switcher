#if SYNTHETIC_DESKTOP
using ExboSwitcher.Core;

namespace ExboSwitcher.App;

internal sealed class DemoLauncher : ILauncherService, ILauncherControl
{
    private LauncherIdentity? running;
    public static string RegistryRoot => Guid.TryParse(Environment.GetEnvironmentVariable("EXBO_DEMO_SESSION"), out var id)
        ? @"Software\ExboSwitcherDemo\" + id.ToString("N") : @"Software\ExboSwitcherDemo";
    private readonly string executable;
    public string Branch { get; }

    public DemoLauncher(string directory)
    {
        Branch = RegistryRoot + @"\Startup";
        executable = Path.Combine(directory, "java", "bin", "ExboLauncher.exe");
        var runtime = Directory.CreateDirectory(Path.Combine(directory, "runtime"));
        var settings = Path.Combine(runtime.FullName, "settings.json");
        if (!File.Exists(settings))
            File.WriteAllText(settings, """{"exit_new":2,"tray":true,"run_on_start":true}""");
    }

    public bool IsValid(string path) => path.EndsWith("ExboLauncher.exe", StringComparison.OrdinalIgnoreCase);
    public string Locate(string? selected) => executable;
    public LauncherIdentity? Find(string path) => running;

    public Task<bool> CloseAsync(LauncherIdentity process, bool force)
    {
        running = null;
        return Task.FromResult(true);
    }

    public Task<bool> OpenExactAsync(string path)
    {
        running = new(1, DateTime.UtcNow.Ticks, path);
        return Task.FromResult(true);
    }

    public async Task<LauncherResult> OpenAsync(string? selectedPath)
    {
        if (running != null) return LauncherResult.AlreadyRunning;
        await OpenExactAsync(Locate(selectedPath));
        return LauncherResult.Started;
    }
}
#endif
