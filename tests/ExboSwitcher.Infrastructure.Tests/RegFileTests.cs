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
    private const string Regedit = """
        Windows Registry Editor Version 5.00

        [HKEY_CURRENT_USER\Software\EXBO]
        "root"="C:\\Users\\Demo\\AppData\\Roaming\\EXBO"
        "EXBO_AUTO_AUTH"=hex(2):74,00,72,00,75,00,65,00,00,00
        "EXBO_LOGIN"=hex(2):44,00,65,00,6d,00,6f,00,50,00,6c,00,61,00,79,00,65,00,72,\
          00,00,00
        "EXBO_SESSION"=hex(2):30,00,31,00,32,00,33,00,34,00,35,00,36,00,37,00,2d,00,38,00,39,\
          00,61,00,62,00,2d,00,34,00,63,00,64,00,65,00,2d,00,38,00,66,00,61,00,62,00,\
          2d,00,30,00,31,00,32,00,33,00,34,00,35,00,36,00,37,00,38,00,39,00,61,00,\
          62,00,00,00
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportsRegeditExportWithSplitUtf16Values(bool reusable)
    {
        var path = Path.Combine(folder, "Regedit.reg");
        var data = reusable ? Regedit : Regedit.Replace("74,00,72,00,75,00,65,00", "66,00,61,00,6c,00,73,00,65,00");
        await File.WriteAllTextAsync(path, data.ReplaceLineEndings("\r\n") + "\r\n\r\n", Encoding.Unicode);
        const string root = @"C:\Users\Demo\AppData\Roaming\EXBO";
        var card = new EbxoCard("DemoPlayer", reusable, "01234567-89ab-4cde-8fab-0123456789ab");
        var result = await importer.InspectAsync(path);
        Assert.Equal(new ImportInspection(ImportStatus.Valid, root, card), result);

        var service = new AccountService(new AccountStore(folder, new UserProtector()), TimeProvider.System);
        Assert.Equal(Result.Success, await service.LoadAsync());
        var item = new ImportCard(result.Card!.Name, null, result.EbxoRoot!, result.Card);
        Assert.Equal(Result.Success, await service.ImportCardsAsync([item]));
        Assert.Equal(Result.Success, await service.LoadAsync());
        var profile = Assert.Single(service.Profiles);
        Assert.Equal(card, profile.Card);
        Assert.Equal(root, profile.EbxoRoot);
        Assert.Equal(Result.DuplicateCard, await service.ImportCardsAsync([item with { Name = "Another" }]));
    }

    [Fact]
    public async Task AcceptsRegeditTerminatorSplitAcrossLines()
    {
        var data = Regedit.Replace("62,00,00,00", "62,00,00,\\\r\n  00");
        Assert.Equal(ImportStatus.Valid, await Inspect(data.ReplaceLineEndings("\r\n")));
    }

    [Theory]
    [InlineData("62,00,\\")]
    [InlineData("62,00,00")]
    [InlineData("62,00,00,00,63,00,00,00")]
    [InlineData("62,00")]
    public async Task RejectsMalformedRegeditSessionWithoutReturningProfileData(string lastLine)
    {
        var data = Regedit[..(Regedit.LastIndexOf('\n') + 1)] + "  " + lastLine;
        Assert.Equal(ImportStatus.Format, await Inspect(data.ReplaceLineEndings("\r\n")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportRoundTripsIntoNewCatalogWithLocalRoot(bool reusable)
    {
        var path = Path.Combine(folder, "Профиль.EXRG");
        var card = new EbxoCard("Профиль \"А\" \\ %TEMP%", reusable, "demo-\\\"test\\");
        const string root = @"C:\Игры\EXBO\";
        await File.WriteAllTextAsync(path, "old");
        await new RegFileExporter().ExportAsync(path, root, card);
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.True(bytes.AsSpan().StartsWith("EXRG\x01"u8));
        foreach (var value in new[] { "Windows Registry Editor", "EXBO_SESSION", "Профиль", "Игры", "demo-" })
        {
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(value)));
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value)));
        }
        await new RegFileExporter().ExportAsync(path, root, card);
        var second = await File.ReadAllBytesAsync(path);
        Assert.False(bytes.AsSpan(5, 12).SequenceEqual(second.AsSpan(5, 12)));
        var result = await importer.InspectAsync(path);
        Assert.Equal(new ImportInspection(ImportStatus.Valid, root, card), result);
        var service = new AccountService(new AccountStore(folder, new UserProtector()), TimeProvider.System);
        Assert.Equal(Result.Success, await service.LoadAsync());
        ImportCard item = new(card.Name, null, @"D:\Games", result.Card!);
        Assert.Equal(Result.Success, await service.ImportCardsAsync([item]));
        Assert.Equal(Result.Success, await service.LoadAsync());
        var profile = Assert.Single(service.Profiles);
        Assert.Equal(item.EbxoRoot, profile.EbxoRoot);
        Assert.Equal(card, profile.Card);
        Assert.Equal(Result.DuplicateCard, await service.ImportCardsAsync([item]));
    }

    [Fact]
    public async Task ImportsMixedFormatsAndRejectsPlaintextExport()
    {
        var legacy = Path.Combine(folder, "plain.reg");
        var encrypted = Path.Combine(folder, "profile.exrg");
        var exporter = new RegFileExporter();
        var card = new EbxoCard("Demo", true, "synthetic");
        await Assert.ThrowsAsync<InvalidDataException>(() => exporter.ExportAsync(legacy, @"C:\Test", card));
        Assert.False(File.Exists(legacy));
        await File.WriteAllTextAsync(legacy, Ebxo, Encoding.Unicode);
        await exporter.ExportAsync(encrypted, @"D:\Games", card);
        var pair = await Task.WhenAll(importer.InspectAsync(legacy), importer.InspectAsync(encrypted));
        Assert.All(pair, result => Assert.Equal(ImportStatus.Valid, result.Status));
        var service = new AccountService(new AccountStore(folder, new UserProtector()), TimeProvider.System);
        Assert.Equal(Result.Success, await service.LoadAsync());
        Assert.Equal(Result.Success, await service.ImportCardsAsync(pair.Select(r =>
            new ImportCard(r.Card!.Name, null, r.EbxoRoot!, r.Card)).ToArray()));
        Assert.Equal(2, service.Profiles.Count);
        File.Copy(legacy, encrypted, true);
        Assert.Equal(ImportStatus.DamagedExport, (await importer.InspectAsync(encrypted)).Status);
    }

    [Fact]
    public async Task RejectsInvalidExrgWithoutReturningProfileData()
    {
        var path = Path.Combine(folder, "profile.exrg");
        await new RegFileExporter().ExportAsync(path, @"C:\Test", new("Test", true, "demo"));
        var bytes = await File.ReadAllBytesAsync(path);
        async Task Reject(byte[] data, ImportStatus expected = ImportStatus.DamagedExport)
        {
            await File.WriteAllBytesAsync(path, data);
            Assert.Equal(new ImportInspection(expected), await importer.InspectAsync(path));
        }
        foreach (var length in new[] { 0, 4, 5, 32, 33, bytes.Length - 1 })
            await Reject(bytes[..length]);
        foreach (var index in new[] { 0, 5, 17, 33, bytes.Length - 1 })
        {
            var changed = bytes.ToArray();
            changed[index] ^= 1;
            await Reject(changed);
        }
        bytes[4] = 2;
        await Reject(bytes, ImportStatus.UnsupportedVersion);
    }

    [Fact]
    public async Task FailedExportPreservesDestinationAndCleansTemporaryFile()
    {
        var path = Path.Combine(folder, "old.exrg");
        await File.WriteAllTextAsync(path, "old");
        var exporter = new RegFileExporter();
        var card = new EbxoCard("Demo", false, "synthetic");
        await Assert.ThrowsAsync<InvalidDataException>(() => exporter.ExportAsync(path, @"..\bad", card));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            exporter.ExportAsync(path, @"C:\Games", card with { Name = "Bad\u2028Name" }));
        using (File.OpenRead(path))
        {
            var error = await Record.ExceptionAsync(() => exporter.ExportAsync(path, @"C:\Games", card));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        Assert.Equal("old", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(folder));
    }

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
            [HKEY_CURRENT_USER\Software\EXBO]
            "EXBO_LOGIN"="Example \"A\""
            "EXBO_AUTO_AUTH"="{{auto}}"
            "EXBO_SESSION"="%TEMP%"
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
    [InlineData("EXBO_LOGIN", "Other", ImportStatus.Parameter)]
    [InlineData("EXBO_LOGIN", "EXBO_SESSION", ImportStatus.Duplicate)]
    [InlineData(@"Software\EXBO", @"Software\Other", ImportStatus.Section)]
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
        int end = Valid.IndexOf("\"EXBO_SESSION\"", StringComparison.Ordinal);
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
