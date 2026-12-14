using System.Security.Cryptography;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

internal static class ExrgFormat
{
    // Shared by all installations for portability. Keep this key for v1 compatibility.
    private static readonly byte[] V1Key = Convert.FromBase64String("AMPk66mawFCLEQKeZQGXBs3MR+HzNVXMHAU3/6VxSEA=");
    private static ReadOnlySpan<byte> Header => "EXRG\x01"u8;
    private const int NonceSize = 12, TagSize = 16;
    private static int PayloadOffset => Header.Length + NonceSize + TagSize;

    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        var file = new byte[PayloadOffset + plaintext.Length];
        Header.CopyTo(file);
        var nonce = file.AsSpan(Header.Length, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(V1Key, TagSize);
        aes.Encrypt(nonce, plaintext, file.AsSpan(PayloadOffset),
            file.AsSpan(Header.Length + NonceSize, TagSize), Header);
        return file;
    }

    public static ImportStatus Decrypt(ReadOnlySpan<byte> file, out byte[] plaintext)
    {
        plaintext = [];
        if (file.Length < Header.Length || !file.StartsWith("EXRG"u8)) return ImportStatus.DamagedExport;
        if (!file.StartsWith(Header)) return ImportStatus.UnsupportedVersion;
        if (file.Length <= PayloadOffset) return ImportStatus.DamagedExport;
        plaintext = new byte[file.Length - PayloadOffset];
        try
        {
            using var aes = new AesGcm(V1Key, TagSize);
            aes.Decrypt(file.Slice(Header.Length, NonceSize), file[PayloadOffset..],
                file.Slice(Header.Length + NonceSize, TagSize), plaintext, Header);
            return ImportStatus.Valid;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            plaintext = [];
            return ImportStatus.DamagedExport;
        }
    }
}
