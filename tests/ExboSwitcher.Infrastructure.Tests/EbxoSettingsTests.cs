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
            using var key = hive.OpenSubKey(@"Software\EXBO", true)!;
            Assert.Equal(RegistryValueKind.String, key.GetValueKind("root"));
            foreach (var name in new[] { "EXBO_LOGIN", "EXBO_AUTO_AUTH", "EXBO_SESSION" })
                Assert.Equal(RegistryValueKind.ExpandString, key.GetValueKind(name));
            Assert.Equal("false", key.GetValue("EXBO_AUTO_AUTH"));
            Assert.Equal("test-id", key.GetValue("EXBO_SESSION"));
            Assert.Equal(card, settings.ReadSettings()?.Card);
            key.SetValue("Other", "untouched");
            Assert.True(settings.TryWriteCard(@"D:\Test", card with { Reusable = true }));
            Assert.Equal("true", key.GetValue("EXBO_AUTO_AUTH"));
            Assert.Equal("untouched", key.GetValue("Other"));
            Assert.True(settings.TryWriteAutoLogin(false));
            Assert.Equal("false", key.GetValue("EXBO_AUTO_AUTH"));
            Assert.Equal(RegistryValueKind.ExpandString, key.GetValueKind("EXBO_AUTO_AUTH"));
            Assert.Null(hive.OpenSubKey(@"Software\EBXO"));
            key.SetValue("EXBO_SESSION", 42);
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
            using var key = hive.CreateSubKey(@"Software\EXBO");
            key.SetValue("root", @"C:\Test");
            Assert.Null(settings.ReadSettings());
            key.SetValue("EXBO_LOGIN", "Test");
            key.SetValue("EXBO_AUTO_AUTH", "true");
            Assert.Null(settings.ReadSettings());
            key.SetValue("EXBO_SESSION", "demo");
            Assert.True(settings.TryWriteCard(@"C:\Test", new("Second", false, "next")));
            Assert.Equal(RegistryValueKind.String, key.GetValueKind("EXBO_SESSION"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(branch); }
    }
}
