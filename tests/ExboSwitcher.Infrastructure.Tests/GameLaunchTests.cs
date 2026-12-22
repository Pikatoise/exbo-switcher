namespace ExboSwitcher.Infrastructure.Tests;

public sealed class GameLaunchTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private string Launcher => Path.Combine(root, "java", "bin", "ExboLauncher.exe");
    private string Args => Path.Combine(root, "launcher", "args_new.txt");
    private const string Original = "-Xmx256M ru.justagod.bootstrap.Main\r\n";

    public GameLaunchTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Args)!);
        File.WriteAllText(Args, Original);
    }

    public void Dispose() => Directory.Delete(root, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TemporaryArgumentsAreReadableAndRestoredEvenOnFailure(bool fail)
    {
        bool Run()
        {
            using var stream = File.Open(Args, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            return GameLaunchArguments.WithArguments(stream, () =>
            {
                using var reader = new StreamReader(File.Open(Args, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                Assert.Contains("\"--launch stalcraft\"", reader.ReadToEnd());
                if (fail) throw new InvalidOperationException();
            });
        }
        if (fail) Assert.Throws<InvalidOperationException>(() => Run());
        else Assert.True(Run());
        Assert.Equal(Original, File.ReadAllText(Args));
    }

    [Fact]
    public void RecoveryOnlyRemovesSwitcherSuffix()
    {
        File.AppendAllText(Args, "\n# ExboSwitcher\n\"--launch stalcraft\"\n");
        GameLaunchArguments.Recover(Launcher);
        Assert.Equal(Original, File.ReadAllText(Args));
        const string custom = "other.Main \"--launch stalcraft\"";
        File.WriteAllText(Args, custom);
        GameLaunchArguments.Recover(Launcher);
        using (var file = File.Open(Args, FileMode.Open, FileAccess.ReadWrite))
            Assert.False(GameLaunchArguments.WithArguments(file, () => throw new Exception()));
        Assert.Equal(custom, File.ReadAllText(Args));
    }

    [Fact]
    public async Task AutoLaunchIsOptInAndPersists()
    {
        var store = new PreferencesStore(root);
        var settings = await store.LoadAsync();
        Assert.False(settings.AutoLaunchGame);
        await store.SaveAsync(settings with { AutoLaunchGame = true });
        Assert.True((await store.LoadAsync()).AutoLaunchGame);
    }
}
