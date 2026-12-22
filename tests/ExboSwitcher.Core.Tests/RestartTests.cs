using ExboSwitcher.Core;

namespace ExboSwitcher.Core.Tests;

public sealed class RestartTests
{
    private sealed class Fixture : ILauncherControl, IRecoveryStore
    {
        public LauncherIdentity? Running = new(12, 34, "synthetic");
        public bool CloseOnly, Block, RejectOpen, DenyWrite, Ambiguous;
        public int Closed, Forced, Opened;
        public bool Playing;
        public int GameStarts;
        public bool GameRunning() => Playing;
        public Task<bool> OpenGameAsync(string path)
        {
            GameStarts++;
            return OpenExactAsync(path);
        }
        public string? Entry;

        public string? Locate(string? selected) => selected;
        public LauncherIdentity? Find(string path) => Ambiguous ? throw new AmbiguousLauncherException() : Running;
        public Task<bool> CloseAsync(LauncherIdentity process, bool force)
        {
            Assert.Equal(Running, process);
            if (CloseOnly) Assert.Null(Entry);
            else Assert.Equal("synthetic", Entry);
            if (force) Forced++;
            else Closed++;
            if (!Block || force) Running = null;
            return Task.FromResult(Running == null);
        }

        public Task<bool> OpenExactAsync(string path)
        {
            Assert.Equal("synthetic", path);
            Opened++;
            return Task.FromResult(!RejectOpen);
        }

        public void Begin(string path)
        {
            if (DenyWrite) throw new UnauthorizedAccessException();
            Entry = path;
        }

        public void Clear() => Entry = null;
        public string? Read() => Entry;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task GameLaunchIsLimitedToProfileApplication(bool auto, bool running)
    {
        var f = new Fixture();
        if (!running) f.Running = null;
        var restart = new LauncherRestart(f, f);
        bool applied = false;
        int synchronizations = 0;
        var result = await restart.ApplyCardAsync("synthetic", () => Task.FromResult(false), () =>
        {
            Assert.Null(f.Running);
            Assert.Equal(0, f.Opened);
            applied = true;
            return Task.FromResult(true);
        }, auto, path =>
        {
            Assert.True(applied);
            Assert.Equal("synthetic", path);
            Assert.Null(f.Running);
            Assert.Equal(0, f.Opened);
            synchronizations++;
        });
        Assert.Equal(1, synchronizations);
        Assert.Equal(RestartResult.Opened, result);
        Assert.Equal(1, f.Opened);
        await restart.RestartAsync("synthetic", () => Task.FromResult(false));
        Assert.Equal(auto ? 1 : 0, f.GameStarts);
    }

    [Fact]
    public async Task PlayingPreventsSwitchBeforeClosingOrWriting()
    {
        var f = new Fixture { Playing = true };
        var result = await new LauncherRestart(f, f).ApplyCardAsync("synthetic",
            () => throw new Exception(), () => throw new Exception(), true);
        Assert.Equal(RestartResult.GameRunning, result);
        Assert.Equal(0, f.Closed + f.Opened);
        Assert.Null(f.Entry);
    }

    [Theory]
    [InlineData(false, false, false, RestartResult.Closed)]
    [InlineData(true, false, false, RestartResult.Closed)]
    [InlineData(true, true, false, RestartResult.Cancelled)]
    [InlineData(true, true, true, RestartResult.Closed)]
    public async Task CloseNeverSchedulesOrStartsLauncher(bool running, bool block, bool consent, RestartResult expected)
    {
        var f = new Fixture { CloseOnly = true, Block = block, DenyWrite = true };
        if (!running) f.Running = null;
        var service = new LauncherRestart(f, f);
        Assert.Equal(expected, await service.CloseAsync("synthetic", () => Task.FromResult(consent)));
        Assert.Equal(running ? 1 : 0, f.Closed);
        Assert.Equal(block && consent ? 1 : 0, f.Forced);
        Assert.Equal(0, f.Opened);
        Assert.Null(f.Entry);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CardIsWrittenOnlyAfterConfirmedClose(bool consent)
    {
        var f = new Fixture { Block = true };
        int writes = 0;
        var result = await new LauncherRestart(f, f).ApplyCardAsync("synthetic", () => Task.FromResult(consent), () =>
        {
            Assert.Null(f.Running);
            Assert.Equal(0, f.Opened);
            writes++;
            return Task.FromResult(true);
        });
        Assert.Equal(consent ? RestartResult.Opened : RestartResult.Cancelled, result);
        Assert.Equal(consent ? 1 : 0, writes);
    }

    [Fact]
    public async Task PendingRestartAndMissingLauncherSkipCardWrite()
    {
        var f = new Fixture();
        var restart = new LauncherRestart(f, f);
        Assert.Equal(RestartResult.Missing, await restart.ApplyCardAsync(null, Unexpected, Unexpected));
        f.Entry = "synthetic";
        Assert.Equal(RestartResult.Pending, await restart.ApplyCardAsync("synthetic", Unexpected, Unexpected));
    }

    private static Task<bool> Unexpected() => throw new InvalidOperationException();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenOrRestart(bool running)
    {
        var f = new Fixture();
        if (!running) f.Running = null;
        Assert.Equal(RestartResult.Opened, await new LauncherRestart(f, f).RestartAsync("synthetic", Unexpected));
        Assert.Equal(running ? 1 : 0, f.Closed);
        Assert.Equal(1, f.Opened);
        Assert.Equal(0, f.Forced);
        Assert.Null(f.Entry);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TimeoutRequiresSeparateConsent(bool allow)
    {
        var f = new Fixture { Block = true };
        var action = new LauncherRestart(f, f);
        var answer = new TaskCompletionSource<bool>();
        var pending = action.RestartAsync("synthetic", () => answer.Task);
        Assert.Equal(RestartResult.Pending, await action.RestartAsync("synthetic", Unexpected));
        Assert.Equal(0, f.Forced);
        answer.SetResult(allow);
        Assert.Equal(allow ? RestartResult.Opened : RestartResult.Cancelled, await pending);
        Assert.Equal(allow ? 1 : 0, f.Forced);
        Assert.Equal(allow ? 1 : 0, f.Opened);
        Assert.Null(f.Entry);
    }

    [Theory]
    [InlineData(13, 34, "synthetic")]
    [InlineData(12, 35, "synthetic")]
    [InlineData(12, 34, "other")]
    public async Task IdentityChangesInvalidateConsent(int pid, long started, string path)
    {
        var f = new Fixture { Block = true };
        var status = await new LauncherRestart(f, f).RestartAsync("synthetic", () =>
        {
            f.Running = new(pid, started, path);
            return Task.FromResult(true);
        });
        Assert.Equal(RestartResult.Changed, status);
        Assert.Equal(0, f.Forced);
        Assert.Equal(0, f.Opened);
    }

    [Fact]
    public async Task PreflightFailureDoesNotCloseAnything()
    {
        var f = new Fixture { DenyWrite = true };
        var action = new LauncherRestart(f, f);
        Assert.Equal(RestartResult.Missing, await action.RestartAsync(null, Unexpected));
        Assert.Equal(RestartResult.Failed, await action.RestartAsync("synthetic", Unexpected));
        f.Ambiguous = true;
        Assert.Equal(RestartResult.Ambiguous, await action.RestartAsync("synthetic", Unexpected));
        Assert.Equal(0, f.Closed);
    }

    [Fact]
    public async Task InterruptedRestartOnlyResumesWithMatchingPath()
    {
        var f = new Fixture { RejectOpen = true };
        Assert.Equal(RestartResult.Retry, await new LauncherRestart(f, f).RestartAsync("synthetic", Unexpected));
        var resumed = new LauncherRestart(f, f);
        Assert.Equal(RestartResult.Pending, await resumed.RestartAsync("synthetic", Unexpected));
        Assert.Equal(RestartResult.Changed, await resumed.RecoverAsync("other", true));
        Assert.NotNull(f.Entry);
        f.RejectOpen = false;
        Assert.Equal(RestartResult.Opened, await resumed.RecoverAsync("synthetic", true));
        Assert.Null(f.Entry);
    }

    private static async Task<(AccountService Accounts, SwitchAccountService Switcher, ISessionOperations Sessions)> Setup(Fixture f)
    {
        var accounts = new AccountService(new AccountTests.MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        await accounts.AddAsync(@"C:\Seed", new("Alpha", true, "Alpha"), "", ProfileColor.Blue);
        var switcher = new SwitchAccountService(accounts, new AccountTests.FakeLauncher());
        return (accounts, switcher, new SessionOperations(accounts, switcher, new LauncherRestart(f, f)));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ApplyRecordsOnlyConfirmedUse(bool running, bool confirm)
    {
        var f = new Fixture();
        if (!running) f.Running = null;
        var (accounts, _, sessions) = await Setup(f);
        var profile = Assert.Single(accounts.Profiles);
        var outcome = await sessions.ApplyAsync(profile.Id, "synthetic", Unexpected, Unexpected, target =>
        {
            Assert.Equal(profile, target);
            Assert.Equal(1, f.Opened);
            Assert.Null(f.Entry);
            Assert.Null(Assert.Single(accounts.Profiles).LastUsed);
            return Task.FromResult(confirm);
        });
        Assert.Equal(confirm ? SwitchStatus.Confirmed : SwitchStatus.Cancelled, outcome.Status);
        Assert.Equal(running ? 1 : 0, f.Closed);
        Assert.Equal(confirm, Assert.Single(accounts.Profiles).LastUsed.HasValue);
    }

    [Fact]
    public async Task CaptureAndRefreshPreserveMetadataAndNeverLaunch()
    {
        var f = new Fixture();
        var (accounts, _, sessions) = await Setup(f);
        var input = new LoginCapture(" Synthetic ", @"C:\Test", new("Name", true, "capture"), " Note ", ProfileColor.Green);
        Assert.DoesNotContain("Synthetic", input.ToString());
        Assert.Equal(Result.Success, await sessions.CaptureAsync(input));
        var added = accounts.Profiles.Last();
        Assert.Equal("Synthetic", added.Login);
        Assert.Equal("Name", added.Name);
        Assert.Equal("Note", added.Note);
        Assert.NotNull(added.LoginConfirmedAt);
        Assert.Null(added.LastUsed);
        Assert.Equal(Result.DuplicateLogin, await sessions.CaptureAsync(input with { Login = "synthetic", Card = new("Name", true, "other") }));
        await accounts.ToggleFavoriteAsync(added.Id);
        var target = accounts.Profiles.Last();
        Assert.Equal(Result.Conflict, await sessions.CaptureAsync(input, added));
        Assert.Equal(Result.LoginMismatch, await sessions.CaptureAsync(new("different"), target));
        Assert.Equal(Result.LoginMismatch, await sessions.CaptureAsync(input, accounts.Profiles[0]));
        Assert.Equal(target, accounts.Profiles.Last());
        Assert.Equal(Result.Success, await sessions.CaptureAsync(new("SYNTHETIC"), target));
        var updated = accounts.Profiles.Last();
        Assert.Equal(target with { Modified = updated.Modified, LoginConfirmedAt = updated.Modified }, updated);
        Assert.Equal(0, f.Opened + f.Closed + f.Forced);
        Assert.Null(f.Entry);
    }

    [Fact]
    public async Task FailedInitialLaunchDoesNotCreateRecoveryOrRecordUse()
    {
        var f = new Fixture { Running = null, RejectOpen = true };
        var (accounts, _, sessions) = await Setup(f);
        var result = await sessions.ApplyAsync(accounts.Profiles[0].Id, "synthetic", Unexpected, Unexpected, _ => Unexpected());
        Assert.Equal(SwitchStatus.LauncherUnavailable, result.Status);
        Assert.Equal(LauncherResult.Failed, result.Launcher);
        Assert.Null(f.Entry);
        Assert.Null(accounts.Profiles[0].LastUsed);
    }

    [Fact]
    public async Task ApplyChecksProfileAndRecoveryBeforeClosing()
    {
        var f = new Fixture();
        var (accounts, _, sessions) = await Setup(f);
        Task<SwitchOutcome> Apply(Guid id) => sessions.ApplyAsync(id, "synthetic", Unexpected, Unexpected, _ => Unexpected());
        Assert.Equal(SwitchStatus.MissingProfile, (await Apply(Guid.NewGuid())).Status);
        f.Entry = "synthetic";
        Assert.Equal(RestartResult.Pending, (await Apply(accounts.Profiles[0].Id)).Restart);
        Assert.Equal(0, f.Closed);
        Assert.Equal(0, f.Opened);
        Assert.Null(accounts.Profiles[0].LastUsed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApplyRetryNeverClosesTwice(bool retry)
    {
        var f = new Fixture { RejectOpen = true };
        var (accounts, _, sessions) = await Setup(f);
        var outcome = await sessions.ApplyAsync(accounts.Profiles[0].Id, "synthetic", Unexpected, () =>
        {
            f.RejectOpen = false;
            return Task.FromResult(retry);
        }, _ => Task.FromResult(true));
        Assert.Equal(retry ? SwitchStatus.Confirmed : SwitchStatus.Cancelled, outcome.Status);
        Assert.Equal(1, f.Closed);
        Assert.Equal(retry ? 2 : 1, f.Opened);
        Assert.Equal(retry, f.Entry == null);
        Assert.Equal(retry, accounts.Profiles[0].LastUsed.HasValue);
    }

    [Fact]
    public async Task ApplyAndManualSignInShareTheLock()
    {
        var f = new Fixture { Block = true };
        var (accounts, switcher, sessions) = await Setup(f);
        var id = accounts.Profiles[0].Id;
        var answer = new TaskCompletionSource<bool>();
        var pending = sessions.ApplyAsync(id, "synthetic", () => answer.Task, Unexpected, _ => Unexpected());
        Assert.Equal(SwitchStatus.Busy, (await switcher.SwitchAsync(id, null, (_, _) => Unexpected())).Status);
        answer.SetResult(false);
        Assert.Equal(SwitchStatus.Cancelled, (await pending).Status);
        Assert.Null(accounts.Profiles[0].LastUsed);
        Assert.Equal(0, f.Forced);
    }

    [Fact]
    public async Task ChangedTargetCannotReceiveHistory()
    {
        var (accounts, _, sessions) = await Setup(new Fixture());
        var result = await sessions.ApplyAsync(accounts.Profiles[0].Id, "synthetic", Unexpected, Unexpected, async p =>
        {
            await accounts.EditAsync(p.Id, "Updated", "", p.Color, "different");
            return true;
        });
        Assert.Equal(Result.Conflict, result.Storage);
        Assert.Null(accounts.Profiles[0].LastUsed);
    }
}
