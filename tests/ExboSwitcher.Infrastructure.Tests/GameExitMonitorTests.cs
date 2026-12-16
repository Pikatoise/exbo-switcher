using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class GameExitMonitorTests
{
    [Fact]
    public void ReadsExecutablePathUsingLimitedQueryAccess() =>
        Assert.Equal(Environment.ProcessPath, GameExitMonitor.ImagePath(Environment.ProcessId), ignoreCase: true);

    private sealed class Launcher(string path) : ILauncherControl
    {
        public LauncherIdentity? Running = new(1, 1, path);
        public int Requests;
        public string Locate(string? selected) => path;
        public LauncherIdentity? Find(string executable) => Running;
        public Task<bool> CloseAsync(LauncherIdentity process, bool force)
        {
            Assert.False(force);
            Assert.Equal(Running, process);
            Requests++;
            return Task.FromResult(true);
        }
        public Task<bool> OpenExactAsync(string executable) => throw new NotSupportedException();
    }

    [Fact]
    public Task CloseOnlyOriginalLauncherForConfirmedGame() =>
        Task.WhenAll(new[] { "normal", "closed", "restarted", "failed", "disabled", "other", "old" }.Select(Check));

    private static async Task Check(string scenario)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var launcher = new Launcher(Path.Combine(root.FullName, "java", "bin", "ExboLauncher.exe"));
            var runtime = root.CreateSubdirectory("runtime").FullName;
            var settings = Path.Combine(runtime, "settings.json");
            File.WriteAllText(settings, """{"exit_new":0}""");
            var monitor = new GameExitMonitor(launcher, new(root.FullName));
            var file = Path.Combine(runtime, "stalcraft", "stalzone_rust", "stalzoner.exe");
            bool StillRunning()
            {
                if (scenario == "closed") launcher.Running = null;
                if (scenario == "restarted") launcher.Running = launcher.Running! with { StartedUtc = 2 };
                if (scenario == "disabled") File.WriteAllText(settings, """{"exit_new":2}""");
                return scenario != "failed";
            }
            await monitor.OnGameStartedAsync(scenario == "other" ? file + ".other" : file,
                scenario == "old" ? 3 : DateTime.UtcNow.AddSeconds(1).Ticks, StillRunning, default);
            Assert.Equal(scenario == "normal" ? 1 : 0, launcher.Requests);
        }
        finally { root.Delete(true); }
    }
}
