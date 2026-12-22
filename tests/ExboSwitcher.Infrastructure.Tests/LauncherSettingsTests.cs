using System.Text.Json;
using ExboSwitcher.Core;
using Microsoft.Win32;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class LauncherSettingsTests : IDisposable, ILauncherControl
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private readonly string branch = @"Software\ExboSwitcher.Tests." + Guid.NewGuid();
    private readonly RegistryKey key;
    private readonly LauncherSettingsService service;
    private readonly string file;
    private const string Original = """{"tray":true,"exit_new":2,"run_on_start":true,"other":{"items":[1,2]}}""";

    public LauncherSettingsTests()
    {
        var exe = Path.Combine(root, "java", "bin", "ExboLauncher.exe");
        service = new(exe);
        file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "runtime")).FullName, "settings.json");
        File.WriteAllText(file, Original);
        key = Registry.CurrentUser.CreateSubKey(branch);
    }

    public void Dispose()
    {
        key.Dispose();
        Registry.CurrentUser.DeleteSubKey(branch, false);
        Directory.Delete(root, true);
    }

    public LauncherIdentity? Find(string path) => null;
    public string Locate(string? selected) => throw new NotSupportedException();
    public Task<bool> CloseAsync(LauncherIdentity process, bool force) => throw new NotSupportedException();
    public Task<bool> OpenExactAsync(string path) => throw new NotSupportedException();

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    public void SynchronizationKeepsTrayAndIsIdempotent(bool tray, int mode)
    {
        File.WriteAllText(file, JsonSerializer.Serialize(new { tray, exit_new = mode }));
        Assert.Equal(mode != (tray ? 2 : 0), service.Inspect().NeedsLauncherUpdate(tray));
        service.SynchronizeTray(new(), this);
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(tray, doc.RootElement.GetProperty("tray").GetBoolean());
        Assert.Equal(tray ? 2 : 0, doc.RootElement.GetProperty("exit_new").GetInt32());
        using var locked = File.OpenRead(file);
        service.SynchronizeTray(new(), this);
    }

    [Fact]
    public void ClearingOptionsPreservesUntouchedExitMode()
    {
        File.WriteAllText(file, """{"exit_new":1,"tray":false}""");
        service.Apply(SetupOption.DisableTray, SetupOption.None, new(), this);
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(1, doc.RootElement.GetProperty("exit_new").GetInt32());
        Assert.True(doc.RootElement.GetProperty("tray").GetBoolean());
        service.Apply(SetupOption.Launcher, new(), this);
        service.Apply(SetupOption.Launcher, SetupOption.None, new(), this);
        Assert.Equal(SetupOption.None, service.Inspect().Configured);
        using var after = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(2, after.RootElement.GetProperty("exit_new").GetInt32());
    }

    [Fact]
    public void SelectiveChangesPreserveOtherFieldsAndBackup()
    {
        File.WriteAllText(file + ".old", "untouched");
        service.Apply(SetupOption.DisableTray, new(), this);
        Assert.Equal(SetupOption.DisableTray, service.Inspect().Configured);
        service.Apply(SetupOption.Launcher, new(), this);
        Assert.Equal(SetupOption.Launcher, service.Inspect().Configured);
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        Assert.True(doc.RootElement.GetProperty("run_on_start").GetBoolean());
        Assert.Equal(2, doc.RootElement.GetProperty("other").GetProperty("items")[1].GetInt32());
        Assert.Equal("untouched", File.ReadAllText(file + ".old"));
        using var locked = File.OpenRead(file);
        service.Apply(SetupOption.Launcher, new(), this);
    }

    [Fact]
    public async Task StartupRollbackPreservesAnExternallyReplacedEntry()
    {
        var startup = new StartupRegistration(file, branch);
        var changes = new SetupChanges();
        await Assert.ThrowsAsync<SetupRollbackException>(() => changes.ExecuteAsync(() =>
        {
            startup.EnableForSetup(changes);
            key.SetValue("ExboSwitcher", "different installation");
            throw new IOException();
        }));
        Assert.Equal("different installation", key.GetValue("ExboSwitcher"));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("null")]
    public void LauncherStartupIsPreserved(string value)
    {
        File.WriteAllText(file, Original.Replace("start\":true", "start\":" + value));
        service.Apply(SetupOption.Launcher, new(), this);
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(value, doc.RootElement.GetProperty("run_on_start").GetRawText());
    }

    [Fact]
    public void MissingStartupDoesNotBlockSetupOrCreateAKey()
    {
        File.WriteAllText(file, """{"tray":true,"exit_new":2}""");
        service.Apply(SetupOption.Launcher, new(), this);
        Assert.Equal(SetupOption.Launcher, service.Inspect().Configured);
        Assert.DoesNotContain("run_on_start", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RollbackRespectsConcurrentChanges(bool concurrent)
    {
        var changes = new SetupChanges();
        var error = await Record.ExceptionAsync(() => changes.ExecuteAsync(() =>
        {
            service.Apply(SetupOption.Launcher, changes, this);
            if (concurrent) File.WriteAllText(file, "{}");
            throw new IOException();
        }));
        Assert.Equal(concurrent ? typeof(SetupRollbackException) : typeof(IOException), error?.GetType());
        Assert.Equal(concurrent ? "{}" : Original, File.ReadAllText(file));
    }

    [Fact]
    public async Task LockedFileRemainsUnchanged()
    {
        var changes = new SetupChanges();
        using var locked = File.OpenRead(file);
        await Assert.ThrowsAnyAsync<IOException>(() => changes.ExecuteAsync(() =>
        {
            service.Apply(SetupOption.Launcher, changes, this);
            return Task.CompletedTask;
        }));
        Assert.Equal(Original, File.ReadAllText(file));
    }

    [Fact]
    public void MissingOrMalformedSettingsAreNeverReplaced()
    {
        File.Delete(file);
        Assert.Throws<FileNotFoundException>(() => service.Inspect());
        foreach (string invalid in new[] { "{", "[]", """{"tray":true,"tray":false}""" })
        {
            File.WriteAllText(file, invalid);
            Assert.ThrowsAny<JsonException>(() => service.Inspect());
            Assert.Equal(invalid, File.ReadAllText(file));
        }
        File.WriteAllText(file, """{"tray":0,"exit_new":9,"run_on_start":"true"}""");
        Assert.Equal(SetupOption.None, service.Inspect().Available);
    }
}
