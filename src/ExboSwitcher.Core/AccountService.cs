namespace ExboSwitcher.Core;

public enum ProfileColor { Blue, Violet, Green, Amber, Red }
public enum RegistryMatch { None, Duplicate, ByName, ById, Split }

public sealed record Profile(Guid Id, string Name, string Note, ProfileColor Color,
    bool Favorite, DateTimeOffset Created, DateTimeOffset Modified, string EbxoRoot, EbxoCard Card,
    DateTimeOffset? LastUsed = null, string? Login = null, DateTimeOffset? LoginConfirmedAt = null)
{
    public override string ToString() => nameof(Profile);

    public bool MatchesName(string query) => Name.Contains(query, StringComparison.OrdinalIgnoreCase);

    public bool IsValid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name)
        && Card is { IsValid: true } && Card.Name == Name && InstallationRoot.IsValid(EbxoRoot)
        && Name.Length <= 80 && Note is { Length: <= 1000 } && Enum.IsDefined(Color)
        && (Login == null ? LoginConfirmedAt == null : Login.Length <= 254 && !string.IsNullOrWhiteSpace(Login));
}

public sealed record Catalog(Guid Revision, IReadOnlyList<Profile> Profiles)
{
    public static Catalog Empty { get; } = new(Guid.Empty, []);
}

public interface IAccountStore
{
    Task<Catalog> LoadAsync();
    Task SaveAsync(Guid expectedRevision, Catalog next);
    Task<Catalog> RestoreBackupAsync();
}

public enum Result { Success, Invalid, Missing, Conflict, Unreadable, StorageError, DuplicateLogin, DuplicateCard, LoginMismatch }
public sealed class DuplicateCardException : Exception;
public sealed class DuplicateLoginException : Exception;

public sealed class CatalogConflictException : IOException;
public sealed class UnreadableCatalogException : IOException;

public sealed class AccountService(IAccountStore store, TimeProvider clock)
{
    private readonly SemaphoreSlim gate = new(1);
    private Catalog? current;

    public IReadOnlyList<Profile> Profiles => current?.Profiles ?? [];

    public (RegistryMatch Match, Profile? Target, EbxoCard Card) MatchRegistryCard(EbxoCard card)
    {
        var byId = Profiles.FirstOrDefault(p => p.Card.Id == card.Id);
        if (byId != null && StringComparer.OrdinalIgnoreCase.Equals(byId.Name, card.Name))
            return (RegistryMatch.Duplicate, byId, card);

        var byName = Profiles.FirstOrDefault(p => StringComparer.OrdinalIgnoreCase.Equals(p.Name, card.Name));
        if (byId == null)
            return (byName == null ? RegistryMatch.None : RegistryMatch.ByName, byName, card);
        if (byName == null) return (RegistryMatch.ById, byId, card);
        return (RegistryMatch.Split, byId, card with { Name = byId.Name });
    }

    public IEnumerable<Profile> Search(string query, bool favoritesFirst = true, bool recent = false)
    {
        string filter = query.Trim();
        IEnumerable<Profile> matches = Profiles;
        if (filter.Length != 0) matches = matches.Where(p => p.MatchesName(filter));
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        if (!favoritesFirst && !recent) return matches.OrderBy(p => p.Name, comparer);
        var ordered = favoritesFirst
            ? matches.OrderByDescending(p => p.Favorite)
            : matches.OrderByDescending(p => p.LastUsed);
        if (recent && favoritesFirst) ordered = ordered.ThenByDescending(p => p.LastUsed);
        return ordered.ThenBy(p => p.Name, comparer);
    }

    public Task<Result> LoadAsync() => ExecuteAsync(async () => await store.LoadAsync());
    public Task<Result> RestoreAsync() => ExecuteAsync(async () => await store.RestoreBackupAsync());

    private static string? Normalize(string? login) => string.IsNullOrWhiteSpace(login) ? null : login.Trim();

    public Task<Result> AddAsync(string root, EbxoCard card, string note, ProfileColor color, string? login = null) =>
        ChangeAsync(null, _ =>
        {
            var now = clock.GetUtcNow();
            return new(Guid.NewGuid(), card.Name, note.Trim(), color, false, now, now, root, card, Login: Normalize(login));
        });

    public Task<Result> EditAsync(Guid id, string name, string note, ProfileColor color, string? login = null) =>
        ChangeAsync(id, p =>
        {
            var label = login is null ? p!.Login : Normalize(login);
            return p! with { Name = name.Trim(), Card = p.Card with { Name = name.Trim() },
                Note = note.Trim(), Color = color, Login = label,
                LoginConfirmedAt = StringComparer.OrdinalIgnoreCase.Equals(label, p.Login) ? p.LoginConfirmedAt : null,
                Modified = clock.GetUtcNow() };
        });

    public Task<Result> CaptureAsync(LoginCapture input, Profile? expected = null)
    {
        var login = Normalize(input.Login);
        if (login is null || login.Length > 254 || login.Any(char.IsControl))
            return Task.FromResult(Result.Invalid);
        if (expected != null && !StringComparer.OrdinalIgnoreCase.Equals(expected.Login, login))
            return Task.FromResult(Result.LoginMismatch);

        return ChangeAsync(expected?.Id, currentProfile =>
        {
            if (currentProfile != expected) throw new CatalogConflictException();
            var now = clock.GetUtcNow();
            if (expected != null) return expected with { Modified = now, LoginConfirmedAt = now };
            if (input.Card == null || input.Root == null) throw new InvalidDataException();
            return new(Guid.NewGuid(), input.Card.Name, input.Note.Trim(), input.Color, false,
                now, now, input.Root, input.Card, Login: login, LoginConfirmedAt: now);
        });
    }

    // A null result keeps the manual sign-in pending until the next activation.
    public async Task<Result?> RefreshManualAsync(Profile applied, (string Root, EbxoCard Card)? snapshot,
        Func<(string Root, EbxoCard Card)?> readSettings)
    {
        var currentProfile = Profiles.FirstOrDefault(p => p.Id == applied.Id);
        if (currentProfile == null) return Result.Missing;
        if (currentProfile != applied) return Result.Conflict;
        if (snapshot is not { } observed) return null;
        if (!StringComparer.OrdinalIgnoreCase.Equals(observed.Card.Name, applied.Card.Name))
            return Result.LoginMismatch;
        if (observed.Card.Id == applied.Card.Id || !observed.Card.IsValid ||
            !InstallationRoot.IsValid(observed.Root)) return null;
        var latest = readSettings();
        if (latest is { } changed && !StringComparer.OrdinalIgnoreCase.Equals(changed.Card.Name, applied.Card.Name))
            return Result.LoginMismatch;
        if (latest != observed) return null;
        return await SaveCardAsync(applied, observed.Root, observed.Card with { Name = applied.Name });
    }

    public Task<Result> SaveCardAsync(Profile expected, string root, EbxoCard card) =>
        ChangeAsync(expected.Id, p =>
        {
            if (p != expected) throw new CatalogConflictException();
            return expected with { Name = card.Name, EbxoRoot = root, Card = card, Modified = clock.GetUtcNow() };
        });

    public Task<Result> ApplyCardAsync(Profile expected, IEbxoCardSettings settings) =>
        ChangeAsync(expected.Id, p =>
        {
            if (p != expected) throw new CatalogConflictException();
            if (!settings.TryWriteCard(expected.EbxoRoot, expected.Card)) throw new IOException();
            return expected with { LastUsed = clock.GetUtcNow() };
        });

    public Task<Result> ToggleFavoriteAsync(Guid id) =>
        ChangeAsync(id, p => p! with { Favorite = !p.Favorite, Modified = clock.GetUtcNow() });

    public Task<Result> DeleteAsync(Guid id) => ChangeAsync(id, _ => null);

    internal Task<Result> ConfirmUseAsync(Profile expected) =>
        ChangeAsync(expected.Id, p => p == expected
            ? expected with { LastUsed = clock.GetUtcNow() }
            : throw new CatalogConflictException());

    public Task<Result> ImportCardsAsync(IReadOnlyList<ImportCard> cards) => ExecuteAsync(async () =>
    {
        if (current is null) throw new UnreadableCatalogException();
        if (cards.Count == 0) throw new InvalidDataException();
        var names = current.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = current.Profiles.ToList();
        var now = clock.GetUtcNow();
        var logins = current.Profiles.Where(p => p.Login != null).Select(p => p.Login!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = list.Select(p => p.Card.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (alias, label, root, card) in cards)
        {
            if (!InstallationRoot.IsValid(root) || card is not { IsValid: true }) throw new InvalidDataException();
            if (!ids.Add(card.Id)) throw new DuplicateCardException();
            string name = alias.Trim();
            if (name.Length is 0 or > 80 || name.Any(char.IsControl) || !names.Add(name)) throw new InvalidDataException();
            var login = Normalize(label);
            if (label != null && (login is null || login.Length > 254 || login.Any(char.IsControl)))
                throw new InvalidDataException();
            if (login != null && !logins.Add(login)) throw new DuplicateLoginException();
            list.Add(new(Guid.NewGuid(), name, "", ProfileColor.Blue, false, now, now, Login: login, EbxoRoot: root,
                Card: card with { Name = name }));
        }
        return await CommitAsync(list);
    });

    private async Task<Catalog> CommitAsync(List<Profile> list)
    {
        var next = new Catalog(Guid.NewGuid(), list.AsReadOnly());
        await store.SaveAsync(current!.Revision, next);
        return next;
    }

    private Task<Result> ChangeAsync(Guid? id, Func<Profile?, Profile?> change) =>
        ExecuteAsync(async () =>
        {
            if (current is null) throw new UnreadableCatalogException();
            var list = current.Profiles.ToList();
            int index = list.FindIndex(p => p.Id == id);
            if (id.HasValue && index < 0) return null;
            var updated = change(index < 0 ? null : list[index]);
            if (updated is null) list.RemoveAt(index);
            else if (!updated.IsValid) throw new InvalidDataException();
            else if (list.Any(other => other.Id != updated.Id && other.Card.Id == updated.Card.Id))
                throw new DuplicateCardException();
            else if (updated.Login != null && list.Any(other => other.Id != updated.Id &&
                StringComparer.OrdinalIgnoreCase.Equals(other.Login, updated.Login)))
                throw new DuplicateLoginException();
            else if (index < 0) list.Add(updated);
            else list[index] = updated;
            return await CommitAsync(list);
        });

    private async Task<Result> ExecuteAsync(Func<Task<Catalog?>> operation)
    {
        await gate.WaitAsync();
        try
        {
            var next = await operation();
            if (next is null) return Result.Missing;
            current = next;
            return Result.Success;
        }
        catch (DuplicateCardException) { return Result.DuplicateCard; }
        catch (DuplicateLoginException) { return Result.DuplicateLogin; }
        catch (InvalidDataException) { return Result.Invalid; }
        catch (CatalogConflictException) { return Result.Conflict; }
        catch (UnreadableCatalogException) { return Result.Unreadable; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return Result.StorageError;
        }
        finally { gate.Release(); }
    }
}
