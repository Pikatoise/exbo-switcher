using Microsoft.Win32;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class EbxoSettingsTests
{
    [Fact]
    public void RoundTripsCardWithoutExpandingVariablesOrOverwritingOtherValues()
    {
        var branch = @"Software\ExboSwitcherTests-" + Guid.NewGuid().ToString("N");
        using var hive = Registry.CurrentUser.CreateSubKey(branch);
        try
        {
            var settings = new EbxoSettings(hive);
            var card = new Core.EbxoCard("%TEMP%", false, "test-id");
            Assert.True(settings.TryWriteCard(@"C:\Test", card));
            using var key = hive.OpenSubKey(@"Software\EBXO", true)!;
            Assert.Equal("false", key.GetValue("EXBO_AUTO"));
            Assert.Equal("test-id", key.GetValue("EXBO_ESS"));
            Assert.Equal(card, settings.ReadSettings()?.Card);
            key.SetValue("Other", "untouched");
            Assert.True(settings.TryWriteCard(@"D:\Test", card with { Reusable = true }));
            Assert.Equal("true", key.GetValue("EXBO_AUTO"));
            Assert.Equal("untouched", key.GetValue("Other"));
            key.SetValue("EXBO_ESS", 42);
            Assert.Null(settings.ReadSettings());
            Assert.False(settings.TryWriteCard(@"E:\Test", card));
            Assert.Equal(@"D:\Test", key.GetValue("root"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(branch); }
    }

    [Fact]
    public void RejectsRootOnlyAndPartialSettings()
    {
        var branch = @"Software\ExboSwitcherTests-" + Guid.NewGuid().ToString("N");
        using var hive = Registry.CurrentUser.CreateSubKey(branch);
        try
        {
            var settings = new EbxoSettings(hive);
            using var key = hive.CreateSubKey(@"Software\EBXO");
            key.SetValue("root", @"C:\Test");
            Assert.Null(settings.ReadSettings());
            key.SetValue("EXBO_LOG", "Test");
            key.SetValue("EXBO_AUTO", "true");
            Assert.Null(settings.ReadSettings());
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(branch); }
    }
}
