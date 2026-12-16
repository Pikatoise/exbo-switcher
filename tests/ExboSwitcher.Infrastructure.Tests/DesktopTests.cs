using System.Text;
using ExboSwitcher.Core;
using Microsoft.Win32;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class DesktopTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public async Task StartupRepairsMovedInstallationsAndRestoresDamagedEntriesOnFailure()
    {
        var branch = @"Software\ExboSwitcher.Tests." + Guid.NewGuid();
        try
        {
            string path = Path.Combine(directory, "Sample App.exe");
            File.WriteAllBytes(path, []);
            var startup = new StartupRegistration(path, branch);
            Assert.False(startup.Enabled);
            startup.Set(true, new());
            Assert.True(startup.Enabled);
            using var key = Registry.CurrentUser.OpenSubKey(branch, writable: true)!;
            Assert.Equal($"\"{path}\" --tray", key.GetValue("ExboSwitcher"));
            key.SetValue("ExboSwitcher", $"\"{path}\"");
            Assert.True(startup.Enabled);
            startup.UpgradeExistingEntry();
            Assert.Equal($"\"{path}\" --tray", key.GetValue("ExboSwitcher"));
            startup.Set(false, new());
            Assert.Null(key.GetValue("ExboSwitcher"));
            key.SetValue("ExboSwitcher", "foreign");
            startup.UpgradeExistingEntry();
            Assert.True(startup.Enabled);
            startup.Set(true, new());
            Assert.Equal($"\"{path}\" --tray", key.GetValue("ExboSwitcher"));
            using var approval = Registry.CurrentUser.CreateSubKey(branch + ".Approved");
            approval.SetValue("ExboSwitcher", new byte[] { 3, 0 });
            key.SetValue("ExboSwitcher", 123);
            key.SetValue("Other", "keep");
            Assert.True(startup.Enabled);
            var changes = new SetupChanges();
            await Assert.ThrowsAsync<IOException>(() => changes.ExecuteAsync(() =>
            {
                startup.Set(false, changes);
                Assert.False(startup.Enabled);
                Assert.Null(approval.GetValue("ExboSwitcher"));
                throw new IOException();
            }));
            Assert.Equal(123, key.GetValue("ExboSwitcher"));
            Assert.Equal(new byte[] { 3, 0 }, approval.GetValue("ExboSwitcher"));
            startup.Set(false, new());
            Assert.False(startup.Enabled);
            Assert.Null(approval.GetValue("ExboSwitcher"));
            Assert.Equal("keep", key.GetValue("Other"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(branch, false);
            Registry.CurrentUser.DeleteSubKey(branch + ".Approved", false);
        }
    }

    [Fact]
    public void EncryptedJournalPreservesPendingOrCorruptRecords()
    {
        var store = new RestartJournal(directory, new UserProtector());
        Assert.Null(store.Read());
        store.Begin("SyntheticLauncher");
        var path = Path.Combine(directory, "recovery.dat");
        Assert.True(File.ReadAllBytes(path).AsSpan().IndexOf("SyntheticLauncher"u8) < 0);
        Assert.Throws<IOException>(() => store.Begin("other"));
        Assert.Equal("SyntheticLauncher", store.Read());
        store.Clear();
        Assert.Null(store.Read());
        File.WriteAllText(path, "damaged");
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => store.Read());
        Assert.Equal("damaged", File.ReadAllText(path));
    }

    [Fact]
    public async Task EditingCompleteCardsKeepsLoginPrivate()
    {
        const string original = """
            {"Version":3,"Revision":"6069dbb5-f644-4196-a979-69a39b55b89b","Profiles":[
              {"Id":"17750f18-34a4-460a-a63e-d1a72785b553","Name":"First","Note":"","Color":1,
               "EbxoRoot":"C:\\Test","Card":{"Name":"First","Reusable":true,"Id":"a"},
               "Favorite":true,"Created":"2026-01-01T00:00:00Z","Modified":"2026-01-01T00:00:00Z"}]}
            """;
        var protector = new UserProtector();
        var path = Path.Combine(directory, "profiles.dat");
        var encrypted = protector.Protect(Encoding.UTF8.GetBytes(original));
        File.WriteAllBytes(path, encrypted);
        var accounts = new AccountService(new AccountStore(directory, protector), TimeProvider.System);
        Assert.Equal(Result.Success, await accounts.LoadAsync());
        Assert.Equal(encrypted, File.ReadAllBytes(path));
        var item = Assert.Single(accounts.Profiles);
        Assert.Null(item.Login);
        Assert.Equal(Result.Success, await accounts.EditAsync(item.Id, item.Name, "", item.Color, " SyntheticLogin "));
        Assert.Equal(Result.DuplicateLogin, await accounts.AddAsync(@"C:\Seed", new("Second", true, "Second"), "", 0, "syntheticlogin"));
        Assert.Equal(Result.Success, await accounts.LoadAsync());
        var saved = Assert.Single(accounts.Profiles);
        Assert.True(saved.Favorite);
        Assert.Equal("SyntheticLogin", saved.Login);
        Assert.DoesNotContain("SyntheticLogin", saved.ToString());
        Assert.True(File.ReadAllBytes(path).AsSpan().IndexOf("SyntheticLogin"u8) < 0);
    }
}
