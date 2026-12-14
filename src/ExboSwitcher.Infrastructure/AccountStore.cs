using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public interface IDataProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

public sealed class UserProtector : IDataProtector
{
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
}

internal sealed record Document(int Version, Guid Revision, Profile[] Profiles);

[JsonSerializable(typeof(Document))]
internal partial class StorageJson : JsonSerializerContext;

public sealed class AccountStore(string directory, IDataProtector protector) : IAccountStore
{
    private readonly string path = Path.Combine(directory, "profiles.dat");
    private string Backup => path + ".bak";

    private FileStream Acquire()
    {
        Directory.CreateDirectory(directory);
        return File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public Task<Catalog> LoadAsync() => Task.Run(() =>
    {
        using var lease = Acquire();
        return ReadCurrent();
    });

    private Catalog ReadCurrent()
    {
        try { return Read(path); }
        catch (FileNotFoundException) when (!File.Exists(Backup)) { return Catalog.Empty; }
        catch (FileNotFoundException) { throw new UnreadableCatalogException(); }
    }

    private Catalog Read(string file)
    {
        var bytes = File.ReadAllBytes(file);
        try
        {
            var plain = protector.Unprotect(bytes);
            try
            {
                var doc = JsonSerializer.Deserialize(plain, StorageJson.Default.Document);
                if (doc is not { Version: 1 or 2 or 3, Profiles: not null } || doc.Revision == Guid.Empty ||
                    doc.Profiles.Any(p => p is null))
                    throw new UnreadableCatalogException();

                // Legacy root-only and label-only entries cannot be applied as EBXO cards.
                var profiles = doc.Profiles.Where(p => p.Card != null && p.EbxoRoot != null).ToArray();
                if (profiles.Any(p => !p.IsValid) || profiles.DistinctBy(p => p.Id).Count() != profiles.Length ||
                    profiles.DistinctBy(p => p.Card.Id).Count() != profiles.Length)
                    throw new UnreadableCatalogException();
                var logins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (profiles.Any(p => p.Login != null && !logins.Add(p.Login)))
                    throw new UnreadableCatalogException();
                var catalog = new Catalog(doc.Revision, Array.AsReadOnly(profiles));
                if (profiles.Length != doc.Profiles.Length) Write(file, Encrypt(catalog), null);
                return catalog;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            throw new UnreadableCatalogException();
        }
    }

    public Task SaveAsync(Guid expectedRevision, Catalog next) => Task.Run(() =>
    {
        using var lease = Acquire();
        var old = ReadCurrent();
        if (old.Revision != expectedRevision) throw new CatalogConflictException();
        if (next.Profiles.Any(p => !p.IsValid)) throw new InvalidDataException();
        var encrypted = Encrypt(next);
        var ids = next.Profiles.Select(p => p.Id).ToHashSet();
        bool removed = old.Profiles.Any(p => !ids.Contains(p.Id));
        if (removed) Write(Backup, encrypted);
        Write(path, encrypted, removed ? null : Backup);
    });

    private byte[] Encrypt(Catalog next)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Document(3, next.Revision, [.. next.Profiles]),
            StorageJson.Default.Document);
        try { return protector.Protect(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public Task<Catalog> RestoreBackupAsync() => Task.Run(() =>
    {
        using var lease = Acquire();
        try
        {
            _ = ReadCurrent();
            throw new CatalogConflictException();
        }
        catch (UnreadableCatalogException)
        {
            var recovered = Read(Backup);
            Write(path, File.ReadAllBytes(Backup), path + "." + Guid.NewGuid() + ".bak");
            return recovered;
        }
    });

    private static void Write(string target, byte[] bytes, string? backup = null)
    {
        string temp = target + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(true);
            }
            if (File.Exists(target)) File.Replace(temp, target, backup);
            else File.Move(temp, target);
        }
        finally { File.Delete(temp); }
    }
}
