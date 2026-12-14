using System.Text;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed class RegFileImporter : IRegFileImporter
{
    private const int Limit = 1024 * 1024;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);

    public Task<ImportInspection> InspectAsync(string path) => Task.Run<ImportInspection>(() =>
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > Limit) return new(ImportStatus.TooLarge);
            byte[] buffer = new byte[(int)file.Length];
            try
            {
                file.ReadExactly(buffer);
                var extension = Path.GetExtension(path);
                if (extension.Equals(".reg", StringComparison.OrdinalIgnoreCase)) return Validate(buffer);
                if (!extension.Equals(".exrg", StringComparison.OrdinalIgnoreCase)) return new(ImportStatus.Format);
                var status = ExrgFormat.Decrypt(buffer, out var plaintext);
                if (status != ImportStatus.Valid) return new(status);
                try { return Validate(plaintext); }
                finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(plaintext); }
            }
            finally { Array.Clear(buffer); }
        }
        catch (DecoderFallbackException) { return new(ImportStatus.Encoding); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException) { return new(ImportStatus.Unreadable); }
    });

    private static ImportInspection Validate(ReadOnlySpan<byte> bytes)
    {
        Encoding encoding;
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) encoding = Utf8;
        else if (bytes.StartsWith(Encoding.Unicode.Preamble)) encoding = Utf16;
        else return new(ImportStatus.Encoding);

        bytes = bytes[(encoding == Utf8 ? 3 : 2)..];
        var chars = new char[encoding.GetCharCount(bytes)];
        try
        {
            encoding.GetChars(bytes, chars);
            var status = Inspect(chars, out var root, out var card);
            return status == ImportStatus.Valid ? new(status, EbxoRoot: root, Card: card) : new(status);
        }
        finally { Array.Clear(chars); }
    }

    private static ImportStatus Inspect(ReadOnlySpan<char> text, out string? root, out EbxoCard? card)
    {
        card = null;
        string? name = null, auto = null, id = null;
        root = null;
        Span<byte> label = stackalloc byte[(1024 + 1) * 2];
        int field = 0;
        if (text.Contains('\0')) return ImportStatus.Format;
        bool header = false, section = false, continued = false, legacy = false;
        int seen = 0, count = 0, trailingZeros = 0;
        foreach (var raw in text.EnumerateLines())
        {
            var line = raw.Trim();
            if (line.IsEmpty || line[0] == ';')
            {
                if (continued) return ImportStatus.Format;
                continue;
            }
            if (!header)
            {
                if (!line.SequenceEqual("Windows Registry Editor Version 5.00")) return ImportStatus.Header;
                header = true;
                continue;
            }
            if (!continued)
            {
                if (line[0] == '[')
                {
                    if (section) return ImportStatus.Section;
                    legacy = line.Equals(@"[HKEY_CURRENT_USER\Software\EBXO]", StringComparison.OrdinalIgnoreCase);
                    if (!legacy && !line.Equals(ExboRegistry.Section, StringComparison.OrdinalIgnoreCase))
                        return ImportStatus.Section;
                    section = true;
                    continue;
                }
                if (!section) return ImportStatus.Section;
                int split = line.IndexOf('=');
                if (split <= 0) return ImportStatus.Parameter;
                var key = line[..split].TrimEnd();
                if (key.Length < 2 || key[0] != '"' || key[^1] != '"') return ImportStatus.Parameter;
                key = key[1..^1];
                int flag = key.Equals("root", StringComparison.OrdinalIgnoreCase) ? 8 :
                    key.Equals(legacy ? "EXBO_AUTO" : ExboRegistry.Auto, StringComparison.OrdinalIgnoreCase) ? 4 :
                    key.Equals(legacy ? "EXBO_LOG" : ExboRegistry.Login, StringComparison.OrdinalIgnoreCase) ? 2 :
                    key.Equals(legacy ? "EXBO_ESS" : ExboRegistry.Session, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                if (flag == 0) return ImportStatus.Parameter;
                if ((seen & flag) != 0) return ImportStatus.Duplicate;
                seen |= flag;
                line = line[(split + 1)..].TrimStart();
                if (flag == 8)
                {
                    if (!Quoted(line)) return ImportStatus.Format;
                    if (line.Length > 2050) return ImportStatus.Format;
                    root = line[1..^1].ToString().Replace(@"\\", @"\");
                    if (!InstallationRoot.IsValid(root)) return ImportStatus.Format;
                    continue;
                }
                if (Quoted(line))
                {
                    if (line.Length > 2050) return ImportStatus.Format;
                    var value = line[1..^1].ToString().Replace(@"\\", @"\").Replace("\\\"", "\"");
                    if (flag == 1) id = value;
                    else if (flag == 2) name = value;
                    else auto = value;
                    continue;
                }
                if (!line.StartsWith("hex(2):", StringComparison.OrdinalIgnoreCase)) return ImportStatus.Format;
                line = line[7..].TrimStart();
                field = flag;
                count = trailingZeros = 0;
            }

            continued = line.EndsWith(",\\");
            if (continued) line = line[..^2];
            foreach (var range in line.Split(','))
            {
                var token = line[range].Trim();
                if (token.Length != 2 || !char.IsAsciiHexDigit(token[0]) || !char.IsAsciiHexDigit(token[1]))
                    return ImportStatus.Format;
                if (count >= label.Length) return ImportStatus.Format;
                label[count] = byte.Parse(token, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture);
                count++;
                trailingZeros = token.SequenceEqual("00") ? trailingZeros + 1 : 0;
                if (count % 2 == 0 && trailingZeros >= 2 && (continued || range.End.Value != line.Length))
                    return ImportStatus.Format;
            }
            if (!continued && (count < 4 || count % 2 != 0 || trailingZeros < 2)) return ImportStatus.Format;
            if (!continued)
            {
                string value;
                try { value = Utf16.GetString(label[..(count - 2)]); }
                catch (DecoderFallbackException) { return ImportStatus.Format; }
                if (field == 1) id = value;
                else if (field == 2) name = value;
                else auto = value;
            }
        }
        if (!header) return ImportStatus.Header;
        if (continued) return ImportStatus.Format;
        if (seen != 15) return ImportStatus.Incomplete;
        card = EbxoCard.Parse(name, auto, id);
        return card == null ? ImportStatus.Format : ImportStatus.Valid;
    }

    private static bool Quoted(ReadOnlySpan<char> value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"') return false;
        for (int i = 1; i < value.Length - 1; i++)
        {
            if (value[i] == '"') return false;
            if (value[i] == '\\' && (++i >= value.Length - 1 || value[i] is not ('\\' or '"'))) return false;
        }
        return true;
    }
}
