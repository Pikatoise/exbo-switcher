using ExboSwitcher.Core;

namespace ExboSwitcher.Core.Tests;

public class AccountTests
{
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
        Assert.Equal(Result.Success, await accounts.ImportAsync([" Alpha ", "Бета"]));
        Assert.Equal(Result.Invalid, await accounts.ImportAsync(["Gamma", "бета"]));
        Assert.Equal(Result.Invalid, await accounts.ImportAsync(["Gamma", "gamma"]));
        store.Fail = true;
        Assert.Equal(Result.StorageError, await accounts.ImportAsync(["Delta", "Gamma"]));
        Assert.Equal(new[] { "Alpha", "Бета" }, accounts.Profiles.Select(p => p.Name));
    }

    [Fact]
    public async Task LoginConflictsRejectTheEntireBatchWithoutChangingExistingCards()
    {
        var accounts = new AccountService(new MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        Assert.Equal(Result.Success, await accounts.ImportCardsAsync([new("Alpha", " Test ")]));
        var original = Assert.Single(accounts.Profiles);
        Assert.Equal("Test", original.Login);
        var candidate = new ImportCard("Beta", "Second");
        Assert.DoesNotContain("Second", candidate.ToString());
        Assert.Equal(Result.DuplicateLogin, await accounts.ImportCardsAsync([candidate, new("Gamma", "TEST")]));
        Assert.Equal(Result.DuplicateLogin, await accounts.ImportCardsAsync([candidate, new("Gamma", " second ")]));
        Assert.Equal(Result.Invalid, await accounts.ImportCardsAsync([candidate, new("Gamma", " ")]));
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
        await accounts.ImportAsync(["Alpha", "Zulu"]);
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
        await accounts.ImportAsync(["Alpha"]);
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
        await accounts.ImportAsync(["Alpha"]);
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
        await service.AddAsync("Alpha", "", ProfileColor.Blue);
        await service.AddAsync("Янтарь", "", ProfileColor.Green);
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
        Assert.Equal(Result.Unreadable, await service.AddAsync("Test", "", 0));
        await service.LoadAsync();
        Assert.Equal(Result.Invalid, await service.AddAsync(" ", "", 0));
        Assert.Equal(Result.Invalid, await service.AddAsync("Test", new string('a', 1001), 0));
        Assert.Equal(Result.Missing, await service.DeleteAsync(Guid.NewGuid()));
        store.Fail = true;
        Assert.Equal(Result.StorageError, await service.AddAsync("Test", "", 0));
        Assert.Empty(service.Profiles);
    }

    [Fact]
    public async Task InvalidOrFailedCaptureLeavesCatalogUnchanged()
    {
        var store = new MemoryStore();
        var service = new AccountService(store, TimeProvider.System);
        await service.LoadAsync();
        foreach (var login in new[] { " ", "a\nb", new string('x', 255) })
            Assert.Equal(Result.Invalid, await service.CaptureAsync(new(login, "Test")));
        Assert.Equal(Result.Invalid, await service.CaptureAsync(new("Test", " ")));
        store.Fail = true;
        Assert.Equal(Result.StorageError, await service.CaptureAsync(new("Test", "Name")));
        Assert.Empty(service.Profiles);
    }

    [Fact]
    public async Task ConcurrentRequestsAreSerialized()
    {
        var service = new AccountService(new MemoryStore(), TimeProvider.System);
        await service.LoadAsync();
        await Task.WhenAll(Enumerable.Range(1, 100).Select(i => service.AddAsync($"Test {i}", "", 0)));
        Assert.Equal(100, service.Profiles.Count);
    }
}
