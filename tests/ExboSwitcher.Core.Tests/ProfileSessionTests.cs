using ExboSwitcher.Core;

namespace ExboSwitcher.Core.Tests;

public class ProfileSessionTests
{
    [Fact]
    public async Task ActiveMatchTracksBothSources()
    {
        var accounts = new AccountService(new AccountTests.MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        var card = new EbxoCard("Alpha", true, "alpha");
        (string Root, EbxoCard Card)? source = (@"C:\Demo", card);
        var session = new ProfileSession(accounts, () => source);
        session.Refresh();
        Assert.Null(session.ActiveId);
        await accounts.AddAsync(@"C:\Demo", card, "", ProfileColor.Blue);
        var id = Assert.Single(accounts.Profiles).Id;
        Assert.Equal(id, session.ActiveId);
        source = null;
        session.Refresh();
        Assert.Null(session.ActiveId);
        source = (@"C:\Demo", card);
        session.Refresh();
        Assert.Equal(id, session.ActiveId);
        await accounts.DeleteAsync(id);
        Assert.Null(session.ActiveId);
    }

    [Fact]
    public async Task ManualLoginWaitsForChangeAndDoesNotOverwriteAnotherAccount()
    {
        var accounts = new AccountService(new AccountTests.MemoryStore(), TimeProvider.System);
        await accounts.LoadAsync();
        var card = new EbxoCard("Alpha", true, "alpha");
        await accounts.AddAsync(@"C:\Demo", card, "", ProfileColor.Blue);
        var applied = Assert.Single(accounts.Profiles);
        var session = new ProfileSession(accounts, () => (@"C:\Demo", card)) { PendingManual = applied };
        session.Refresh();
        Assert.Null(await session.RefreshManualAsync());
        Assert.Equal(applied, session.PendingManual);
        card = new("Beta", true, "beta");
        session.Refresh();
        Assert.True(session.IsDifferentAccount(applied));
        Assert.Equal(Result.LoginMismatch, await session.RefreshManualAsync());
        Assert.Null(session.PendingManual);
        Assert.Equal(applied, Assert.Single(accounts.Profiles));
    }
}
