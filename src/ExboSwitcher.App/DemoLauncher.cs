#if SYNTHETIC_DESKTOP
using ExboSwitcher.Core;

namespace ExboSwitcher.App;

internal sealed class DemoLauncher : ILauncherService, ILauncherControl
{
    private LauncherIdentity? running;

    public bool IsValid(string path) => path.EndsWith("ExboLauncher.exe", StringComparison.OrdinalIgnoreCase);
    public string Locate(string? selected) => selected ?? @"C:\Games\Demo\ExboLauncher.exe";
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
