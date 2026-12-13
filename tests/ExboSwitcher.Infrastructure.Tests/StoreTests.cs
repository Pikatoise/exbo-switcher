using System.Text;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class StoreTests : IDisposable
{
    private sealed class RejectingProtector : IDataProtector
    {
        public byte[] Protect(byte[] data) => throw new InvalidOperationException();
        public byte[] Unprotect(byte[] data) => throw new System.Security.Cryptography.CryptographicException();
    }

    private readonly string folder = Directory.CreateTempSubdirectory().FullName;
    private string FilePath => Path.Combine(folder, "profiles.dat");
    private AccountService Create() => new(new AccountStore(folder, new UserProtector()), TimeProvider.System);
    public void Dispose() => Directory.Delete(folder, true);

    private async Task<AccountService> Seed()
    {
        var service = Create();
        Assert.Equal(Result.Success, await service.LoadAsync());
        Assert.Equal(Result.Success, await service.AddAsync("SyntheticName", "PrivateNote", 0));
        Assert.Equal(Result.Success, await service.AddAsync("Second", "", 0));
        return service;
    }

    [Fact]
    public async Task VersionTwoGainsEncryptedConfirmationOnlyAfterExplicitCapture()
    {
        var protector = new UserProtector();
        var bytes = protector.Protect("""
            {"Version":2,"Revision":"6069dbb5-f644-4196-a979-69a39b55b89b","Profiles":[
              {"Id":"17750f18-34a4-460a-a63e-d1a72785b553","Name":"First","Note":"","Color":1,
               "Login":"SyntheticLabel","Favorite":true,"Created":"2026-01-01T00:00:00Z","Modified":"2026-01-01T00:00:00Z"}]}
            """u8.ToArray());
        File.WriteAllBytes(FilePath, bytes);
        var service = Create();
        Assert.Equal(Result.Success, await service.LoadAsync());
        var original = Assert.Single(service.Profiles);
        Assert.Null(original.LoginConfirmedAt);
        Assert.Equal(bytes, File.ReadAllBytes(FilePath));
        Assert.Equal(Result.Success, await service.CaptureAsync(new("syntheticlabel"), original));
        Assert.True(File.ReadAllBytes(FilePath).AsSpan().IndexOf("SyntheticLabel"u8) < 0);
        Assert.Equal(Result.Success, await service.LoadAsync());
        var updated = Assert.Single(service.Profiles);
        Assert.NotNull(updated.LoginConfirmedAt);
        Assert.Equal(original with { Modified = updated.Modified, LoginConfirmedAt = updated.Modified }, updated);
        await service.EditAsync(updated.Id, "Renamed", "", updated.Color);
        Assert.Equal(updated.LoginConfirmedAt, service.Profiles[0].LoginConfirmedAt);
        await service.EditAsync(updated.Id, "Renamed", "", updated.Color, "Other");
        Assert.Null(service.Profiles[0].LoginConfirmedAt);
    }

    [Fact]
    public async Task RoundTripsAndRejectsStaleWrites()
    {
        var first = await Seed();
        var second = Create();
        await second.LoadAsync();
        Assert.Equal(first.Profiles.ToArray(), second.Profiles.ToArray());
        foreach (var file in Directory.GetFiles(folder))
        {
            var bytes = File.ReadAllBytes(file);
            Assert.False(bytes.AsSpan().IndexOf("SyntheticName"u8) >= 0);
            Assert.False(bytes.AsSpan().IndexOf("PrivateNote"u8) >= 0);
        }
        await first.AddAsync("Third", "", 0);
        Assert.Equal(Result.Conflict, await second.DeleteAsync(second.Profiles.First().Id));
    }

    [Fact]
    public async Task CorruptionRequiresExplicitRestoreAndPreservesOriginal()
    {
        var service = await Seed();
        File.WriteAllText(FilePath, "broken");
        Assert.Equal(Result.Unreadable, await service.LoadAsync());
        Assert.Equal(Result.Unreadable, await service.AddAsync("Third", "", 0));
        Assert.Equal("broken", File.ReadAllText(FilePath));
        Assert.Equal(Result.Success, await service.RestoreAsync());
        Assert.Equal("SyntheticName", Assert.Single(service.Profiles).Name);
        Assert.Equal("broken", File.ReadAllText(Assert.Single(Directory.GetFiles(folder, "*.dat.*.bak"))));
        Assert.Equal(Result.Conflict, await service.RestoreAsync());
    }

    [Fact]
    public async Task DeletionAlsoRemovesProfileFromBackup()
    {
        var service = await Seed();
        await service.DeleteAsync(service.Profiles.First().Id);
        File.Delete(FilePath);
        Assert.Equal(Result.Unreadable, await service.LoadAsync());
        Assert.Equal(Result.Success, await service.RestoreAsync());
        Assert.Equal("Second", Assert.Single(service.Profiles).Name);
    }

    [Fact]
    public async Task DecryptionFailureDoesNotReplaceEitherFile()
    {
        await Seed();
        var original = File.ReadAllBytes(FilePath);
        var backup = File.ReadAllBytes(FilePath + ".bak");
        var store = new AccountStore(folder, new RejectingProtector());
        await Assert.ThrowsAsync<UnreadableCatalogException>(store.LoadAsync);
        await Assert.ThrowsAsync<UnreadableCatalogException>(store.RestoreBackupAsync);
        Assert.Equal(original, File.ReadAllBytes(FilePath));
        Assert.Equal(backup, File.ReadAllBytes(FilePath + ".bak"));
    }

    [Fact]
    public async Task InterruptedWriteAndLockedBackupLeavePrimaryReadable()
    {
        var service = await Seed();
        File.WriteAllText(FilePath + ".interrupted.tmp", "incomplete");
        using var locked = File.Open(FilePath + ".bak", FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(Result.StorageError, await service.DeleteAsync(service.Profiles.First().Id));
        var reopened = Create();
        Assert.Equal(Result.Success, await reopened.LoadAsync());
        Assert.Equal(2, reopened.Profiles.Count);
    }

    [Fact]
    public async Task FutureSchemaIsPreserved()
    {
        var bytes = new UserProtector().Protect(Encoding.UTF8.GetBytes("""{"Version":4,"Profiles":[],"Revision":"2705ae4d-931c-439e-bd59-6649dfddcd20"}"""));
        File.WriteAllBytes(FilePath, bytes);
        Assert.Equal(Result.Unreadable, await Create().LoadAsync());
        Assert.Equal(bytes, File.ReadAllBytes(FilePath));
    }
}
