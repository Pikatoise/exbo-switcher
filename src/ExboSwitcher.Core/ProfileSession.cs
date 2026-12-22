namespace ExboSwitcher.Core;

// Owned by the UI thread. A snapshot is valid only for the catalog it was matched against.
public sealed class ProfileSession(AccountService accounts, Func<(string Root, EbxoCard Card)?> read)
{
    private IReadOnlyList<Profile>? matched;
    private Guid? active;
    public (string Root, EbxoCard Card)? Snapshot { get; private set; }
    public Profile? PendingManual { get; set; }

    public Guid? ActiveId
    {
        get
        {
            if (Snapshot is not { } snapshot) return null;
            if (!ReferenceEquals(matched, accounts.Profiles))
            {
                var match = accounts.MatchRegistryCard(snapshot.Card);
                active = match.Match == RegistryMatch.Duplicate ? match.Target?.Id : null;
                matched = accounts.Profiles;
            }
            return active;
        }
    }

    public void Refresh()
    {
        var next = read();
        if (next == Snapshot) return;
        Snapshot = next;
        matched = null;
    }

    public async Task<Result?> RefreshManualAsync()
    {
        if (PendingManual is not { } applied) return null;
        var outcome = await accounts.RefreshManualAsync(applied, Snapshot, read);
        if (outcome != null) PendingManual = null;
        return outcome;
    }

    public bool IsDifferentAccount(Profile applied) => Snapshot is { } latest &&
        latest.Card.Id != applied.Card.Id &&
        !StringComparer.OrdinalIgnoreCase.Equals(latest.Card.Name, applied.Card.Name);
}
