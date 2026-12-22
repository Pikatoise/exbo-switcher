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
        public int VisibleCloses;
        public void CloseVisibleWindow(LauncherIdentity process)
        {
            Assert.Equal(Running, process);
            VisibleCloses++;
        }
        public int Restores;
        public int Failures;
        public Action? OnRestore;
        public Task RestoreFromTrayAsync(LauncherIdentity process, CancellationToken stop)
        {
            Assert.Equal(Running, process);
            Restores++;
            OnRestore?.Invoke();
            return Task.CompletedTask;
        }
        public string Locate(string? selected) => path;
        public LauncherIdentity? Find(string executable) => Running;
        public Task<bool> CloseAsync(LauncherIdentity process, bool force)
        {
            Assert.False(force);
            Assert.Equal(Running, process);
            Requests++;
            return Task.FromResult(Requests > Failures);
        }
        public Task<bool> OpenExactAsync(string executable) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("hidden", 1, 1)]
    [InlineData("tray-enabled", 0, 0)]
    [InlineData("retry", 2, 2)]
    [InlineData("unresponsive", 2, 2)]
    [InlineData("replaced", 1, 0)]
    [InlineData("disabled", 1, 0)]
    [InlineData("game-ended", 1, 0)]
    public async Task RestoreTrayWindowOnlyWhileSafe(string scenario, int restores, int closes)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var launcher = new Launcher(Path.Combine(root.FullName, "java", "bin", "ExboLauncher.exe"));
            var runtime = root.CreateSubdirectory("runtime").FullName;
            var settings = Path.Combine(runtime, "settings.json");
            const string enabled = """{"exit_new":2,"tray":true}""";
            File.WriteAllText(settings, scenario == "tray-enabled" ? enabled : """{"exit_new":0,"tray":false}""");
            launcher.Failures = scenario switch { "retry" => 1, "unresponsive" => 3, _ => 0 };
            bool running = true;
            launcher.OnRestore = () =>
            {
                if (scenario == "replaced") launcher.Running = launcher.Running! with { Pid = 2 };
                if (scenario == "disabled") File.WriteAllText(settings, enabled);
                if (scenario == "game-ended") running = false;
            };
            var monitor = new GameExitMonitor(launcher, new(root.FullName));
            await monitor.OnGameStartedAsync(Path.Combine(runtime, "stalcraft", "stalzone_rust", "stalzoner.exe"),
                DateTime.UtcNow.AddSeconds(1).Ticks, () => running, default);
            Assert.Equal(restores, launcher.Restores);
            Assert.Equal(scenario == "tray-enabled" ? 1 : 0, launcher.VisibleCloses);
            Assert.Equal(closes, launcher.Requests);
        }
        finally { root.Delete(true); }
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
            File.WriteAllText(settings, """{"exit_new":0,"tray":false}""");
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
