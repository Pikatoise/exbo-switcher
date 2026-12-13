using System.Security.Cryptography;
using System.Text;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed class RestartJournal(string directory, IDataProtector protector) : IRecoveryStore
{
    private const string Prefix = "Restart/v1\n";
    private readonly string file = Path.Combine(directory, "recovery.dat");

    public string? Read()
    {
        byte[] encrypted;
        try { encrypted = File.ReadAllBytes(file); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        byte[] plain = protector.Unprotect(encrypted);
        try
        {
            var record = Encoding.UTF8.GetString(plain);
            if (!record.StartsWith(Prefix, StringComparison.Ordinal) || record.Length == Prefix.Length)
                throw new IOException();
            return record[Prefix.Length..];
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public void Begin(string path)
    {
        Directory.CreateDirectory(directory);
        var temp = file + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(protector.Protect(Encoding.UTF8.GetBytes(Prefix + path)));
                stream.Flush(true);
            }
            File.Move(temp, file);
        }
        finally { File.Delete(temp); }
    }

    public void Clear() => File.Delete(file);
}
