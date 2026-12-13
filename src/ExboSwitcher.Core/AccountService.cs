namespace ExboSwitcher.Core;

public enum ProfileColor { Blue, Violet, Green, Amber, Red }

public sealed record Profile(Guid Id, string Name, string Note, ProfileColor Color,
    bool Favorite, DateTimeOffset Created, DateTimeOffset Modified, DateTimeOffset? LastUsed = null,
    string? Login = null, DateTimeOffset? LoginConfirmedAt = null)
{
    public override string ToString() => nameof(Profile);

    public bool IsValid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name)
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

public enum Result { Success, Invalid, Missing, Conflict, Unreadable, StorageError, DuplicateLogin, LoginMismatch }
public sealed class DuplicateLoginException : Exception;

public sealed class CatalogConflictException : IOException;
public sealed class UnreadableCatalogException : IOException;

public sealed class AccountService(IAccountStore store, TimeProvider clock)
{
    private readonly SemaphoreSlim gate = new(1);
    private Catalog? current;

    public IReadOnlyList<Profile> Profiles => current?.Profiles ?? [];

    public IEnumerable<Profile> Search(string query, bool favoritesFirst = true, bool recent = false)
    {
        var matches = Profiles.Where(p => p.Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => favoritesFirst && p.Favorite);
        return (recent ? matches.ThenByDescending(p => p.LastUsed) : matches)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    public Task<Result> LoadAsync() => ExecuteAsync(async () => await store.LoadAsync());
    public Task<Result> RestoreAsync() => ExecuteAsync(async () => await store.RestoreBackupAsync());

    private static string? Normalize(string? login) => string.IsNullOrWhiteSpace(login) ? null : login.Trim();

    public Task<Result> AddAsync(string name, string note, ProfileColor color, string? login = null) =>
        ChangeAsync(null, _ =>
        {
            var now = clock.GetUtcNow();
            return new(Guid.NewGuid(), name.Trim(), note.Trim(), color, false, now, now, Login: Normalize(login));
        });

    public Task<Result> EditAsync(Guid id, string name, string note, ProfileColor color, string? login = null) =>
        ChangeAsync(id, p =>
        {
            var label = login is null ? p!.Login : Normalize(login);
            return p! with { Name = name.Trim(), Note = note.Trim(), Color = color, Login = label,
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
            return new(Guid.NewGuid(), input.Name.Trim(), input.Note.Trim(), input.Color, false,
                now, now, Login: login, LoginConfirmedAt: now);
        });
    }

    public Task<Result> ToggleFavoriteAsync(Guid id) =>
        ChangeAsync(id, p => p! with { Favorite = !p.Favorite, Modified = clock.GetUtcNow() });

    public Task<Result> DeleteAsync(Guid id) => ChangeAsync(id, _ => null);

    internal Task<Result> ConfirmUseAsync(Profile expected) =>
        ChangeAsync(expected.Id, p => p == expected
            ? expected with { LastUsed = clock.GetUtcNow() }
            : throw new CatalogConflictException());

    public Task<Result> ImportAsync(IReadOnlyList<string> aliases) =>
        ImportCardsAsync(aliases.Select(name => new ImportCard(name, null)).ToArray());

    public Task<Result> ImportCardsAsync(IReadOnlyList<ImportCard> cards) => ExecuteAsync(async () =>
    {
        if (current is null) throw new UnreadableCatalogException();
        if (cards.Count == 0) throw new InvalidDataException();
        var names = current.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = current.Profiles.ToList();
        var now = clock.GetUtcNow();
        var logins = current.Profiles.Where(p => p.Login != null).Select(p => p.Login!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (alias, label) in cards)
        {
            string name = alias.Trim();
            if (name.Length is 0 or > 80 || !names.Add(name)) throw new InvalidDataException();
            var login = Normalize(label);
            if (label != null && (login is null || login.Length > 254 || login.Any(char.IsControl)))
                throw new InvalidDataException();
            if (login != null && !logins.Add(login)) throw new DuplicateLoginException();
            list.Add(new(Guid.NewGuid(), name, "", ProfileColor.Blue, false, now, now, Login: login));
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
