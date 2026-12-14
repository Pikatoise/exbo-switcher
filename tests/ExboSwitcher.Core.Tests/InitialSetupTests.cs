namespace ExboSwitcher.Core.Tests;

public sealed class InitialSetupTests
{
    private sealed class Launcher(bool exits) : ILauncherControl
    {
        public LauncherIdentity? Running = new(1, 1, "demo");
        public int Requests;
        public string Locate(string? selected) => "demo";
        public LauncherIdentity? Find(string path) => Running;
        public Task<bool> OpenExactAsync(string path) => throw new NotSupportedException();
        public Task<bool> CloseAsync(LauncherIdentity process, bool force)
        {
            Assert.False(force);
            Assert.Equal(Running, process);
            Requests++;
            if (exits) Running = null;
            return Task.FromResult(exits);
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    public async Task NeverForcesExit(bool consent, bool exits, bool manual)
    {
        var launcher = new Launcher(exits);
        bool ready = await InitialSetup.PrepareAsync(launcher, "demo", () => Task.FromResult(consent), () =>
        {
            if (manual) launcher.Running = null;
            return Task.FromResult(manual);
        });
        Assert.Equal(consent && (exits || manual), ready);
        Assert.Equal(consent ? 1 : 0, launcher.Requests);
    }

    [Fact]
    public async Task ChangedIdentityIsNeverClosed()
    {
        var launcher = new Launcher(true);
        Assert.False(await InitialSetup.PrepareAsync(launcher, "demo", () =>
        {
            launcher.Running = new(2, 3, "demo");
            return Task.FromResult(true);
        }, () => Task.FromResult(false)));
        Assert.Equal(0, launcher.Requests);
    }

    [Fact]
    public void OnlySelectedUnconfiguredOptionsChange()
    {
        for (int selected = 0; selected <= (int)SetupOption.All; selected++)
        for (int configured = 0; configured <= (int)SetupOption.All; configured++)
        {
            var state = new SetupState(SetupOption.All, (SetupOption)configured);
            Assert.Equal((SetupOption)(selected & ~configured), state.Changes((SetupOption)selected));
        }
    }
}
