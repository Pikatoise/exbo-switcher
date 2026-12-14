using System.Text;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class RegFileTests : IDisposable
{
    private const string Valid = """
        Windows Registry Editor Version 5.00

        ; Synthetic fixture
        [HKEY_CURRENT_USER\Software\EBXO]
        "root"="C:\\Test"
        "EXBO_AUTO"=hex(2):31,00,00,00
        "EXBO_LOG"=hex(2):25,00,41,00,\
           25,00,00,00
        "EXBO_ESS"=hex(2):42,00,00,00
        """;
    private const string Ebxo = """
        Windows Registry Editor Version 5.00
        [HKEY_CURRENT_USER\Software\EBXO]
        "root"="C:\\Test"
        "EXBO_AUTO"=hex(2):31,00,00,00
        "EXBO_LOG"=hex(2):42,00,00,00
        "EXBO_ESS"=hex(2):43,00,00,00
        """;
    private readonly string folder = Directory.CreateTempSubdirectory().FullName;
    private readonly RegFileImporter importer = new();
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public async Task EbxoRequiresAllFourParameters()
    {
        var path = Path.Combine(folder, "settings.reg");
        File.WriteAllText(path, Ebxo, Encoding.Unicode);
        Assert.Equal(new ImportInspection(ImportStatus.Valid, EbxoRoot: @"C:\Test", Card: new("B", true, "C")), await importer.InspectAsync(path));
        Assert.Equal(ImportStatus.Format, await Inspect(Ebxo.Replace("31,00", "41,00")));
        Assert.Equal(ImportStatus.Valid, await Inspect(Ebxo.Replace("31,00,00,00", "30,00,00,00")));
        var minimal = Ebxo[..Ebxo.IndexOf("\"EXBO_AUTO\"", StringComparison.Ordinal)];
        Assert.Equal(ImportStatus.Incomplete, await Inspect(minimal, Encoding.UTF8));
        Assert.Equal(ImportStatus.Format, await Inspect(minimal.Replace(@"C:\\Test", @"..\\Test")));
        Assert.Equal(ImportStatus.Incomplete, await Inspect(Ebxo.Replace("\"root\"", ";\"root\"")));
        Assert.Equal(ImportStatus.Parameter, await Inspect(Ebxo.Replace("EXBO_LOG", "EXBO_LOGIN")));
        Assert.Equal(ImportStatus.Format, await Inspect(Ebxo.Replace("hex(2)", "hex(7)")));
        Assert.Equal(ImportStatus.Duplicate, await Inspect(Ebxo.Replace("EXBO_ESS", "EXBO_AUTO")));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task ReadsStringCardAndPreservesLiteralId(string auto, bool reusable)
    {
        var path = Path.Combine(folder, "string.reg");
        File.WriteAllText(path, $$"""
            Windows Registry Editor Version 5.00
            [HKEY_CURRENT_USER\Software\EBXO]
            "EXBO_LOG"="Example \"A\""
            "EXBO_AUTO"="{{auto}}"
            "EXBO_ESS"="%TEMP%"
            "root"="C:\\Test"
            """, Encoding.UTF8);
        var inspection = await importer.InspectAsync(path);
        Assert.Equal(new EbxoCard("Example \"A\"", reusable, "%TEMP%"), inspection.Card);
        Assert.Equal(ImportStatus.Valid, inspection.Status);
    }

    private async Task<ImportStatus> Inspect(string data, Encoding? encoding = null)
    {
        var path = Path.Combine(folder, "test.reg");
        File.WriteAllText(path, data, encoding ?? Encoding.Unicode);
        var original = File.ReadAllBytes(path);
        var result = await importer.InspectAsync(path);
        Assert.Equal(original, File.ReadAllBytes(path));
        if (result.Status != ImportStatus.Valid)
        {
            Assert.Null(result.EbxoRoot);
            Assert.Null(result.Card);
        }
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
    [InlineData("EXBO_LOG", "Other", ImportStatus.Parameter)]
    [InlineData("EXBO_LOG", "EXBO_ESS", ImportStatus.Duplicate)]
    [InlineData(@"Software\EBXO", @"Software\EXBO", ImportStatus.Section)]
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
    public async Task RejectsInvalidCardNames(string hex)
    {
        Assert.Equal(ImportStatus.Format, await Inspect(WithName(hex)));
    }

    private static string WithName(string hex)
    {
        int start = Valid.IndexOf("25,00", StringComparison.Ordinal);
        int end = Valid.IndexOf("\"EXBO_ESS\"", StringComparison.Ordinal);
        return Valid[..start] + hex + ",00,00\n" + Valid[end..];
    }

    [Fact]
    public async Task NameLengthUsesUtf16UnitsAndPreservesUnicode()
    {
        var label = new string('Ж', 78) + "🚀";
        static string Hex(string value) => string.Join(",", Encoding.Unicode.GetBytes(value).Select(b => b.ToString("X2")));
        var path = Path.Combine(folder, "unicode.reg");
        File.WriteAllText(path, WithName(Hex(label)), Encoding.UTF8);
        Assert.Equal(label, (await importer.InspectAsync(path)).Card?.Name);
        Assert.Equal(ImportStatus.Format, await Inspect(WithName(Hex(label + "X"))));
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
        Assert.Equal("%A%", results[0].Card?.Name);
        Assert.DoesNotContain("%A%", results[0].ToString());
    }
}
