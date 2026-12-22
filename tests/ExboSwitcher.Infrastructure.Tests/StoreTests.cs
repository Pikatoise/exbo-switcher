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

    [Fact]
    public async Task IncompleteImportsAreRejectedAndFullCardsPersist()
    {
        var service = await Seed();
        Assert.Equal(Result.Invalid, await service.ImportCardsAsync([new("Partial", null, @"D:\Other", null!)]));
        var card = new EbxoCard("Imported", false, "id");
        Assert.Equal(Result.Invalid, await service.ImportCardsAsync([new("Invalid", null, @"..\Bad", card)]));
        Assert.Equal(Result.Success, await service.ImportCardsAsync([new("Imported", null, @"D:\Other", card)]));
        var original = service.Profiles[2];
        Assert.Equal(Result.Success, await service.SaveCardAsync(original, @"D:\Updated", card));
        Assert.Equal(Result.Conflict, await service.SaveCardAsync(original, @"C:\Stale", card));
        Assert.Equal(Result.Success, await service.LoadAsync());
        Assert.Equal(@"D:\Updated", service.Profiles[2].EbxoRoot);
        Assert.Equal(card, service.Profiles[2].Card);
    }

    [Fact]
    public async Task ApplyingRenamedCardWritesItsCurrentNameToExboLog()
    {
        var service = await Seed();
        var original = service.Profiles[0];
        Assert.Equal(Result.Success, await service.EditAsync(original.Id, "  Новая карточка  ", "", original.Color));
        Assert.Equal(Result.Success, await service.LoadAsync());
        var branch = @"Software\ExboSwitcherTests-" + Guid.NewGuid().ToString("N");
        using var hive = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(branch);
        try
        {
            Assert.Equal(Result.Success, await service.ApplyCardAsync(service.Profiles[0], new EbxoSettings(hive)));
            using var key = hive.OpenSubKey(@"Software\EXBO")!;
            Assert.Equal("Новая карточка", key.GetValue("EXBO_LOGIN"));
            Assert.Equal(original.Card.Id, key.GetValue("EXBO_SESSION"));
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(branch); }
    }

    private sealed class Writer : IEbxoCardSettings
    {
        public bool Allow;
        public int Calls;
        public bool TryWriteCard(string root, EbxoCard card)
        {
            Assert.Equal(@"C:\Test", root);
            Assert.Equal("Renamed", card.Name);
            Calls++;
            return Allow;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EbxoIdentityAndUsageSurviveReload(bool reusable)
    {
        var service = await Seed();
        var card = new EbxoCard("Test", reusable, "unique");
        Assert.Equal(Result.Success, await service.SaveCardAsync(service.Profiles[0], @"C:\Test", card));
        Assert.Equal(Result.DuplicateCard, await service.ImportCardsAsync([new("Other", null, @"C:\Test", card)]));
        Assert.Equal(Result.DuplicateCard, await service.SaveCardAsync(service.Profiles[1], @"C:\Test", card));
        Assert.Equal(Result.Success, await service.EditAsync(service.Profiles[0].Id, "Renamed", "", 0));
        var writer = new Writer();
        Assert.Equal(Result.StorageError, await service.ApplyCardAsync(service.Profiles[0], writer));
        Assert.Null(service.Profiles[0].LastUsed);
        writer.Allow = true;
        Assert.Equal(Result.Success, await service.ApplyCardAsync(service.Profiles[0], writer));
        service = Create();
        Assert.Equal(Result.Success, await service.LoadAsync());
        Assert.Equal(reusable, service.Profiles[0].Card.Reusable);
        Assert.NotNull(service.Profiles[0].LastUsed);
        Assert.Equal(Result.Success, await service.ApplyCardAsync(service.Profiles[0], writer));
        Assert.Equal(3, writer.Calls);
        Assert.Equal(2, service.Profiles.Count);
    }

    private async Task<AccountService> Seed()
    {
        var service = Create();
        Assert.Equal(Result.Success, await service.LoadAsync());
        Assert.Equal(Result.Success, await service.AddAsync(@"C:\Seed", new("SyntheticName", true, "SyntheticName"), "PrivateNote", 0));
        Assert.Equal(Result.Success, await service.AddAsync(@"C:\Seed", new("Second", true, "Second"), "", 0));
        return service;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MigrationDropsOnlyIncompleteCardsAndIgnoresOldUsageLocks(bool restore)
    {
        var protector = new UserProtector();
        var bytes = protector.Protect("""
            {"Version":3,"Revision":"6069dbb5-f644-4196-a979-69a39b55b89b","Profiles":[
              {"Id":"17750f18-34a4-460a-a63e-d1a72785b553","Name":"First","Note":"","Color":1,
               "EbxoRoot":"C:\\Test","Card":{"Name":"First","Reusable":false,"Id":"a"},"Consumed":true,
               "Login":"SyntheticLabel","Favorite":true,"Created":"2026-01-01T00:00:00Z","Modified":"2026-01-01T00:00:00Z"},
              {"Id":"17750f18-34a4-460a-a63e-d1a72785b554","Name":"Old","EbxoRoot":"D:\\Old"},
              {"Id":"17750f18-34a4-460a-a63e-d1a72785b555","Name":"Label"}]}
            """u8.ToArray());
        File.WriteAllBytes(restore ? FilePath + ".bak" : FilePath, bytes);
        var service = Create();
        Assert.Equal(Result.Success, restore ? await service.RestoreAsync() : await service.LoadAsync());
        var original = Assert.Single(service.Profiles);
        Assert.Null(original.LoginConfirmedAt);
        Assert.DoesNotContain("Old", Encoding.UTF8.GetString(protector.Unprotect(File.ReadAllBytes(FilePath))));
        Assert.False(original.Card.Reusable);
        if (restore)
            Assert.Equal(File.ReadAllBytes(FilePath), File.ReadAllBytes(FilePath + ".bak"));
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
        await first.AddAsync(@"C:\Seed", new("Third", true, "Third"), "", 0);
        Assert.Equal(Result.Conflict, await second.DeleteAsync(second.Profiles.First().Id));
    }

    [Fact]
    public async Task CorruptionRequiresExplicitRestoreAndPreservesOriginal()
    {
        var service = await Seed();
        File.WriteAllText(FilePath, "broken");
        Assert.Equal(Result.Unreadable, await service.LoadAsync());
        Assert.Equal(Result.Unreadable, await service.AddAsync(@"C:\Seed", new("Third", true, "Third"), "", 0));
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

    [Theory]
    [InlineData("profile")]
    [InlineData("card")]
    [InlineData("login")]
    public async Task DuplicateIdentitiesLeaveOriginalFileIntact(string duplicate)
    {
        var accounts = await Seed();
        var first = accounts.Profiles[0] with { Login = "Example" };
        var second = accounts.Profiles[1];
        second = duplicate switch
        {
            "profile" => second with { Id = first.Id },
            "card" => second with { Card = second.Card with { Id = first.Card.Id } },
            _ => second with { Login = "EXAMPLE" }
        };
        var document = new { Version = 3, Revision = Guid.NewGuid(), Profiles = new[] { first, second } };
        var bytes = new UserProtector().Protect(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(document));
        File.WriteAllBytes(FilePath, bytes);
        Assert.Equal(Result.Unreadable, await Create().LoadAsync());
        Assert.Equal(bytes, File.ReadAllBytes(FilePath));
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
