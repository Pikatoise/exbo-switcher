namespace ExboSwitcher.Infrastructure.Tests;

public sealed class LauncherTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private readonly LauncherService launcher = new();
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void ManualSelectionTakesPriorityWithoutReadingInstallation()
    {
        string path = Path.Combine(root, "EXBOLAUNCHER.EXE");
        File.WriteAllBytes(path, []);
        Assert.Equal(path, launcher.Resolve(path, () => throw new InvalidOperationException()));
    }

    [Fact]
    public void OnlyAutomaticSelectionUsesInstallation()
    {
        string wrong = Path.Combine(root, "Other.exe");
        File.WriteAllBytes(wrong, []);
        Assert.False(launcher.IsValid(wrong));
        Assert.Null(launcher.Resolve(wrong, () => root));
        string bin = Directory.CreateDirectory(Path.Combine(root, "java", "bin")).FullName;
        string file = Path.Combine(bin, "ExboLauncher.exe");
        File.WriteAllBytes(file, []);
        Assert.Null(launcher.Resolve(wrong, () => root));
        Assert.Null(launcher.Resolve(Path.Combine(root, "ExboLauncher.exe"), () => throw new InvalidOperationException()));
        Assert.Equal(file, launcher.Resolve(null, () => root));
    }

    [Theory]
    [InlineData("ExboLauncher.exe")]
    [InlineData(@"..\ExboLauncher.exe")]
    [InlineData(@"\\server\share\ExboLauncher.exe")]
    [InlineData(" ")]
    public void RejectsUnqualifiedOrRemotePaths(string path)
    {
        Assert.False(launcher.IsValid(path));
        Assert.Null(launcher.Resolve(path, () => null));
    }
}
