using ExboSwitcher.Core;

namespace ExboSwitcher.Core.Tests;

public class AccountTests
{
    [Fact]
    public async Task SearchKeepsSnapshotAndActiveMatchAcrossEdits()
    {
        var accounts = new AccountService(new MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        await accounts.AddAsync(@"C:\Demo", new("Beta", true, "beta"), "", ProfileColor.Blue);
        await accounts.AddAsync(@"C:\Demo", new("Alpha", true, "alpha"), "", ProfileColor.Blue);
        var beta = accounts.Profiles.First();
        var snapshot = accounts.Search(" ");
        await accounts.ToggleFavoriteAsync(beta.Id);
        Assert.Equal(["Alpha", "Beta"], snapshot.Select(p => p.Name));
        Assert.Equal(["Beta", "Alpha"], accounts.Search("").Select(p => p.Name));
        Assert.Equal(["Alpha", "Beta"], accounts.Search("", false).Select(p => p.Name));
        Assert.Equal(RegistryMatch.Duplicate, accounts.MatchRegistryCard(beta.Card).Match);
        await accounts.DeleteAsync(beta.Id);
        Assert.Equal(RegistryMatch.None, accounts.MatchRegistryCard(beta.Card).Match);
        Assert.Empty(accounts.Search(" bet "));
    }

    [Theory]
    [InlineData("Alpha", "old", null)]
    [InlineData("Beta", "old", Result.LoginMismatch)]
    [InlineData("Beta", "new", Result.LoginMismatch)]
    [InlineData("Alpha", "taken", Result.DuplicateCard)]
    [InlineData("Alpha", "", null)]
    [InlineData("ALPHA", "new", Result.Success)]
    public async Task ManualRefreshOnlyUpdatesTheAppliedAccount(string name, string id, Result? expected)
    {
        var store = new MemoryStore();
        var accounts = new AccountService(store, TimeProvider.System);
        await accounts.LoadAsync();
        await accounts.AddAsync(@"C:\Old", new("Alpha", false, "old"), "note", ProfileColor.Green);
        await accounts.AddAsync(@"C:\Other", new("Beta", true, "taken"), "", ProfileColor.Red);
        await accounts.ToggleFavoriteAsync(accounts.Profiles[0].Id);
        var before = await store.LoadAsync();
        var applied = before.Profiles[0];
        var snapshot = (@"D:\New", new EbxoCard(name, true, id));
        Assert.Null(await accounts.RefreshManualAsync(applied, null, () => snapshot));
        Assert.Null(await accounts.RefreshManualAsync(applied, (applied.EbxoRoot, applied.Card), () => snapshot));
        Assert.Equal(expected, await accounts.RefreshManualAsync(applied, snapshot, () => snapshot));
        if (expected != Result.Success)
        {
            Assert.Same(before, await store.LoadAsync());
            return;
        }
        await accounts.LoadAsync();
        Assert.Equal(applied with { Card = new("Alpha", true, "new"), EbxoRoot = @"D:\New",
            Modified = accounts.Profiles[0].Modified }, accounts.Profiles[0]);
        Assert.Equal(before.Profiles[1], accounts.Profiles[1]);
    }

    [Fact]
    public async Task ManualRefreshRejectsStaleRegistryOrProfile()
    {
        var accounts = new AccountService(new MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        await accounts.AddAsync(@"C:\Old", new("Alpha", false, "old"), "", ProfileColor.Green);
        var applied = Assert.Single(accounts.Profiles);
        var snapshot = (@"D:\New", new EbxoCard("Alpha", true, "new"));
        Assert.Null(await accounts.RefreshManualAsync(applied, snapshot,
            () => (@"D:\New", new("Alpha", true, "newer"))));
        Assert.Equal(Result.LoginMismatch, await accounts.RefreshManualAsync(applied, snapshot,
            () => (@"D:\New", new("Beta", true, "new"))));
        Assert.Equal(applied, Assert.Single(accounts.Profiles));
        await accounts.EditAsync(applied.Id, "Alpha", "edited", ProfileColor.Blue);
        Assert.Equal(Result.Conflict, await accounts.RefreshManualAsync(applied, snapshot, () => snapshot));
        await accounts.DeleteAsync(applied.Id);
        Assert.Equal(Result.Missing, await accounts.RefreshManualAsync(applied, snapshot, () => snapshot));
    }

    [Theory]
    [InlineData("aLPHA", "id-A", RegistryMatch.Duplicate, "Alpha")]
    [InlineData("aLPHA", "id-a", RegistryMatch.ByName, "Alpha")]
    [InlineData("Gamma", "id-B", RegistryMatch.ById, "Beta")]
    [InlineData("ALPHA", "id-B", RegistryMatch.Split, "Beta")]
    [InlineData("Gamma", "id-b", RegistryMatch.None, null)]
    public async Task RegistryMatchesAreReadOnlyUntilConfirmed(string name, string id, RegistryMatch expected,
        string? targetName)
    {
        var store = new MemoryStore();
        var accounts = new AccountService(store, TimeProvider.System);
        await accounts.LoadAsync();
        foreach (var label in new[] { "Alpha", "Beta" })
        {
            await accounts.AddAsync(@"C:\Old", new(label, false, "id-" + label[0]), "note", ProfileColor.Red);
            await accounts.ToggleFavoriteAsync(accounts.Profiles.Last().Id);
        }
        var before = await store.LoadAsync();
        var input = new EbxoCard(name, true, id);
        var (match, target, card) = accounts.MatchRegistryCard(input);
        Assert.Equal(expected, match);
        Assert.Equal(targetName, target?.Name);
        Assert.Same(before, await store.LoadAsync());
        if (match is RegistryMatch.Duplicate or RegistryMatch.None) return;

        Assert.NotNull(target);
        var expectedName = expected == RegistryMatch.Split ? "Beta" : name;
        Assert.Equal(Result.Success, await accounts.SaveCardAsync(target, @"D:\New", card));
        await accounts.LoadAsync();
        var updated = accounts.Profiles.Single(p => p.Id == target.Id);
        Assert.Equal(target with
        {
            Name = expectedName, Card = input with { Name = expectedName },
            EbxoRoot = @"D:\New", Modified = updated.Modified
        }, updated);
        Assert.True(updated.Modified >= target.Modified);
        Assert.Equal(before.Profiles.Single(p => p.Id != target.Id), accounts.Profiles.Single(p => p.Id != target.Id));
    }

    private static ImportCard Candidate(string name, string? login = null) =>
        new(name, login, @"C:\Test", new(name.Trim(), true, Guid.NewGuid().ToString()));

    private static Task<Result> Import(AccountService service, string[] names) =>
        service.ImportCardsAsync(names.Select(name => Candidate(name)).ToArray());

    internal sealed class FakeLauncher : ILauncherService
    {
        public LauncherResult Outcome = LauncherResult.Started;
        public int Calls;
        public bool IsValid(string path) => true;
        public Task<LauncherResult> OpenAsync(string? selectedPath)
        {
            Calls++;
            return Task.FromResult(Outcome);
        }
    }

    [Fact]
    public async Task BatchIsAtomicAndChecksExistingNames()
    {
        var store = new MemoryStore();
        var accounts = new AccountService(store, TimeProvider.System);
        await accounts.LoadAsync();
        Assert.Equal(Result.Success, await Import(accounts, [" Alpha ", "Бета"]));
        Assert.Equal(Result.Invalid, await Import(accounts, ["Gamma", "бета"]));
        Assert.Equal(Result.Invalid, await Import(accounts, ["Gamma", "gamma"]));
        store.Fail = true;
        Assert.Equal(Result.StorageError, await Import(accounts, ["Delta", "Gamma"]));
        Assert.Equal(new[] { "Alpha", "Бета" }, accounts.Profiles.Select(p => p.Name));
    }

    [Fact]
    public async Task LoginConflictsRejectTheEntireBatchWithoutChangingExistingCards()
    {
        var accounts = new AccountService(new MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        Assert.Equal(Result.Success, await accounts.ImportCardsAsync([Candidate("Alpha", " Test ")]));
        var original = Assert.Single(accounts.Profiles);
        Assert.Equal("Test", original.Login);
        var candidate = Candidate("Beta", "Second");
        Assert.DoesNotContain("Second", candidate.ToString());
        Assert.Equal(Result.DuplicateLogin, await accounts.ImportCardsAsync([candidate, Candidate("Gamma", "TEST")]));
        Assert.Equal(Result.DuplicateLogin, await accounts.ImportCardsAsync([candidate, Candidate("Gamma", " second ")]));
        Assert.Equal(Result.Invalid, await accounts.ImportCardsAsync([candidate, Candidate("Gamma", " ")]));
        await accounts.LoadAsync();
        Assert.Equal(original, Assert.Single(accounts.Profiles));
        Assert.Equal(Result.Success, await accounts.ImportCardsAsync([candidate]));
        Assert.Equal(2, accounts.Profiles.Count);
    }

    [Fact]
    public async Task OnlyConfirmedUseUpdatesHistory()
    {
        var accounts = new AccountService(new MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        await Import(accounts, ["Alpha", "Zulu"]);
        var launcher = new FakeLauncher();
        var switcher = new SwitchAccountService(accounts, launcher);
        var id = accounts.Profiles.Last().Id;
        var cancelled = await switcher.SwitchAsync(id, null, (_, _) => Task.FromResult(false));
        Assert.Equal(SwitchStatus.Cancelled, cancelled.Status);
        Assert.All(accounts.Profiles, profile => Assert.Null(profile.LastUsed));
        var confirmed = await switcher.SwitchAsync(id, null, (_, _) => Task.FromResult(true));
        Assert.Equal(SwitchStatus.Confirmed, confirmed.Status);
        await accounts.LoadAsync();
        Assert.Equal(id, accounts.Search("", recent: true).First().Id);
    }

    [Fact]
    public async Task MissingProfileAndLauncherSkipConfirmation()
    {
        var accounts = new AccountService(new MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        var launcher = new FakeLauncher { Outcome = LauncherResult.Missing };
        var switcher = new SwitchAccountService(accounts, launcher);
        var missing = await switcher.SwitchAsync(Guid.NewGuid(), null, (_, _) => throw new InvalidOperationException());
        Assert.Equal(SwitchStatus.MissingProfile, missing.Status);
        Assert.Equal(0, launcher.Calls);
        await Import(accounts, ["Alpha"]);
        var failed = await switcher.SwitchAsync(accounts.Profiles[0].Id, null, (_, _) => throw new InvalidOperationException());
        Assert.Equal(SwitchStatus.LauncherUnavailable, failed.Status);
        Assert.Null(accounts.Profiles[0].LastUsed);
    }

    [Fact]
    public async Task ConcurrentSwitchIsRejectedAndFailedSaveLeavesHistoryUntouched()
    {
        var store = new MemoryStore();
        var accounts = new AccountService(store, TimeProvider.System);
        await accounts.LoadAsync();
        await Import(accounts, ["Alpha"]);
        var launcher = new FakeLauncher();
        var switcher = new SwitchAccountService(accounts, launcher);
        var id = accounts.Profiles[0].Id;
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = switcher.SwitchAsync(id, null, (_, _) => answer.Task);
        var second = await switcher.SwitchAsync(id, null, (_, _) => Task.FromResult(true));
        Assert.Equal(SwitchStatus.Busy, second.Status);
        Assert.Equal(1, launcher.Calls);
        store.Fail = true;
        answer.SetResult(true);
        Assert.Equal(SwitchStatus.SaveFailed, (await first).Status);
        Assert.Null(accounts.Profiles[0].LastUsed);
        store.Fail = false;
        Assert.Equal(SwitchStatus.Confirmed, (await switcher.SwitchAsync(id, null, (_, _) => Task.FromResult(true))).Status);
    }

    internal sealed class MemoryStore : IAccountStore
    {
        public bool Fail;
        private Catalog catalog = Catalog.Empty;
        public Task<Catalog> LoadAsync() => Task.FromResult(catalog);
        public Task<Catalog> RestoreBackupAsync() => throw new FileNotFoundException();
        public async Task SaveAsync(Guid revision, Catalog next)
        {
            await Task.Yield();
            if (Fail) throw new IOException();
            Assert.Equal(catalog.Revision, revision);
            catalog = next;
        }
    }

    [Fact]
    public async Task EditingPreservesIdentityAndFavorites()
    {
        var service = new AccountService(new MemoryStore(), TimeProvider.System);
        await service.LoadAsync();
        await service.AddAsync(@"C:\Seed", new("Alpha", true, "Alpha"), "", ProfileColor.Blue);
        await service.AddAsync(@"C:\Seed", new("Янтарь", true, "Янтарь"), "", ProfileColor.Green);
        var item = Assert.Single(service.Search(" ЯНТ "));
        await service.ToggleFavoriteAsync(item.Id);
        await service.EditAsync(item.Id, " Zulu ", " note ", ProfileColor.Red);
        var edited = service.Search("").First();
        Assert.Equal(item.Id, edited.Id);
        Assert.Equal(item.Created, edited.Created);
        Assert.Equal("Zulu", edited.Name);
        Assert.Equal("note", edited.Note);
        Assert.Equal("Alpha", service.Search("", false).First().Name);
        Assert.DoesNotContain("note", edited.ToString());
    }

    [Fact]
    public async Task RejectsInvalidChangesAndDoesNotCommitFailedWrites()
    {
        var store = new MemoryStore();
        var service = new AccountService(store, TimeProvider.System);
        Assert.Equal(Result.Unreadable, await service.AddAsync(@"C:\Seed", new("Test", true, "Test"), "", 0));
        await service.LoadAsync();
        Assert.Equal(Result.Invalid, await service.AddAsync(@"C:\Seed", new(" ", true, " "), "", 0));
        Assert.Equal(Result.Invalid, await service.AddAsync(@"C:\Seed", new("Test", true, "Test"), new string('a', 1001), 0));
        Assert.Equal(Result.Missing, await service.DeleteAsync(Guid.NewGuid()));
        store.Fail = true;
        Assert.Equal(Result.StorageError, await service.AddAsync(@"C:\Seed", new("Test", true, "Test"), "", 0));
        Assert.Empty(service.Profiles);
    }

    [Fact]
    public async Task InvalidOrFailedCaptureLeavesCatalogUnchanged()
    {
        var store = new MemoryStore();
        var service = new AccountService(store, TimeProvider.System);
        await service.LoadAsync();
        foreach (var login in new[] { " ", "a\nb", new string('x', 255) })
            Assert.Equal(Result.Invalid, await service.CaptureAsync(new(login, @"C:\Test", new("Test", true, "id"))));
        Assert.Equal(Result.Invalid, await service.CaptureAsync(new("Test", " ")));
        store.Fail = true;
        Assert.Equal(Result.StorageError, await service.CaptureAsync(new("Test", @"C:\Test", new("Name", true, "id"))));
        Assert.Empty(service.Profiles);
    }

    [Fact]
    public async Task ConcurrentRequestsAreSerialized()
    {
        var service = new AccountService(new MemoryStore(), TimeProvider.System);
        await service.LoadAsync();
        await Task.WhenAll(Enumerable.Range(1, 100).Select(i => service.AddAsync(@"C:\Seed", new($"Test {i}", true, $"Test {i}"), "", 0)));
        Assert.Equal(100, service.Profiles.Count);
    }
}
