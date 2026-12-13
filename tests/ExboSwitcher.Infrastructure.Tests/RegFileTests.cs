using System.Text;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class RegFileTests : IDisposable
{
    private const string Valid = """
        Windows Registry Editor Version 5.00

        ; Synthetic fixture
        [HKEY_CURRENT_USER\Software\EXBO]
        "root"="C:\\Test"
        "EXBO_AUTO_AUTH"=hex(2):31,00,00,00
        "EXBO_LOGIN"=hex(2):25,00,41,00,\
           25,00,00,00
        "EXBO_SESSION"=hex(2):42,00,00,00
        """;
    private readonly string folder = Directory.CreateTempSubdirectory().FullName;
    private readonly RegFileImporter importer = new();
    public void Dispose() => Directory.Delete(folder, true);

    private async Task<ImportStatus> Inspect(string data, Encoding? encoding = null)
    {
        var path = Path.Combine(folder, "test.reg");
        File.WriteAllText(path, data, encoding ?? Encoding.Unicode);
        var original = File.ReadAllBytes(path);
        var result = await importer.InspectAsync(path);
        Assert.Equal(original, File.ReadAllBytes(path));
        if (result.Status != ImportStatus.Valid) Assert.Null(result.Login);
        return result.Status;
    }

    [Theory]
    [InlineData(true, "\r\n")]
    [InlineData(false, "\n")]
    public async Task SupportsBomAndContinuedLines(bool wide, string newline)
    {
        Assert.Equal(ImportStatus.Valid, await Inspect(Valid.ReplaceLineEndings(newline),
            wide ? Encoding.Unicode : Encoding.UTF8));
    }

    [Theory]
    [InlineData("42,00", "ZZ,00", ImportStatus.Format)]
    [InlineData("42,00", "42", ImportStatus.Format)]
    [InlineData("42,00", "00,00", ImportStatus.Format)]
    [InlineData("hex(2)", "hex(7)", ImportStatus.Format)]
    [InlineData("EXBO_LOGIN", "Other", ImportStatus.Parameter)]
    [InlineData("EXBO_LOGIN", "EXBO_SESSION", ImportStatus.Duplicate)]
    [InlineData("[HKEY", "[-HKEY", ImportStatus.Section)]
    [InlineData("5.00", "4.00", ImportStatus.Header)]
    [InlineData("hex(2):42,00,00,00", "-", ImportStatus.Format)]
    public async Task RejectsUnexpectedInput(string from, string to, ImportStatus status)
    {
        Assert.Equal(status, await Inspect(Valid.Replace(from, to)));
    }

    [Theory]
    [InlineData("00,d8")]
    [InlineData("00,dc")]
    [InlineData("20,00")]
    [InlineData("41,00,0a,00,42,00")]
    public async Task RejectsInvalidLoginLabels(string hex)
    {
        Assert.Equal(ImportStatus.Format, await Inspect(WithLogin(hex)));
    }

    private static string WithLogin(string hex)
    {
        int start = Valid.IndexOf("25,00", StringComparison.Ordinal);
        int end = Valid.IndexOf("\"EXBO_SESSION\"", StringComparison.Ordinal);
        return Valid[..start] + hex + ",00,00\n" + Valid[end..];
    }

    [Fact]
    public async Task LoginLengthUsesUtf16UnitsAndPreservesUnicode()
    {
        var label = new string('Ж', 252) + "🚀";
        static string Hex(string value) => string.Join(",", Encoding.Unicode.GetBytes(value).Select(b => b.ToString("X2")));
        var path = Path.Combine(folder, "unicode.reg");
        File.WriteAllText(path, WithLogin(Hex(label)), Encoding.UTF8);
        Assert.Equal(label, (await importer.InspectAsync(path)).Login);
        Assert.Equal(ImportStatus.Format, await Inspect(WithLogin(Hex(label + "X"))));
    }

    [Fact]
    public async Task RejectsIncompleteAndOversizedFiles()
    {
        Assert.Equal(ImportStatus.Incomplete, await Inspect(Valid[..Valid.LastIndexOf('\n')]));
        Assert.Equal(ImportStatus.Section, await Inspect(Valid + "\n[HKEY_CURRENT_USER\\Other]"));
        Assert.Equal(ImportStatus.TooLarge, await Inspect(new string('X', 524288)));
        Assert.Equal(ImportStatus.Encoding, await Inspect(Valid, new UTF8Encoding(false)));
    }

    [Fact]
    public async Task BatchResultsRemainIndependent()
    {
        var path = Path.Combine(folder, "valid.reg");
        File.WriteAllText(path, Valid, Encoding.Unicode);
        var results = await Task.WhenAll(importer.InspectAsync(path), importer.InspectAsync(path + ".missing"));
        Assert.Equal(new[] { ImportStatus.Valid, ImportStatus.Unreadable }, results.Select(r => r.Status));
        Assert.Equal("%A%", results[0].Login);
        Assert.DoesNotContain("%A%", results[0].ToString());
    }
}
