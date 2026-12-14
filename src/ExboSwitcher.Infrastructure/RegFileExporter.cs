using System.Text;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed class RegFileExporter : IRegFileExporter
{
    private static readonly Encoding Utf16 = new UnicodeEncoding(false, true, true);

    public async Task ExportAsync(string path, string root, EbxoCard card)
    {
        if (!InstallationRoot.IsValid(root) || !card.IsValid ||
            !string.Equals(Path.GetExtension(path), ".exrg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();

        var encrypted = Encode(root, card);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        bool created = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous))
            {
                created = true;
                await stream.WriteAsync(encrypted);
            }
            File.Move(temporary, path, overwrite: true);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temporary);
        }
    }

    private static byte[] Encode(string root, EbxoCard card)
    {
        using var buffer = new MemoryStream(16 * 1024);
        try
        {
            using (var writer = new StreamWriter(buffer, Utf16, leaveOpen: true) { NewLine = "\r\n" })
            {
                writer.WriteLine("Windows Registry Editor Version 5.00");
                writer.WriteLine();
                writer.WriteLine(ExboRegistry.Section);
                writer.WriteLine(Entry("root", root));
                writer.WriteLine(Entry(ExboRegistry.Login, card.Name));
                writer.WriteLine(Entry(ExboRegistry.Auto, card.Reusable ? "true" : "false"));
                writer.WriteLine(Entry(ExboRegistry.Session, card.Id));
            }
            return ExrgFormat.Encrypt(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer.GetBuffer()); }
    }

    private static string Entry(string key, string value)
    {
        if (value.AsSpan().ContainsAny('\u2028', '\u2029')) throw new InvalidDataException();
        var escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{key}\"=\"{escaped}\"";
    }
}
