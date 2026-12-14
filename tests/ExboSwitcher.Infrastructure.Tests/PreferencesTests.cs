using System.Text.Json;

namespace ExboSwitcher.Infrastructure.Tests;

public sealed class PreferencesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory().FullName;
    private string FilePath => Path.Combine(folder, "settings.json");
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public async Task DefaultsNeedNoFile()
    {
        var settings = await new PreferencesStore(folder).LoadAsync();
        Assert.True(settings.CloseToTray);
        Assert.True(settings.ConfirmDeletion);
        Assert.True(settings.FavoritesFirst);
        Assert.False(settings.StartMinimized);
        Assert.Null(settings.WindowWidth);
        Assert.Null(settings.WindowHeight);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task WindowDimensionsSurvivePreferenceUpdates()
    {
        var store = new PreferencesStore(folder);
        await store.SaveAsync(new() { WindowWidth = 247.2, WindowHeight = 386.4 });
        var settings = await store.LoadAsync();
        await store.SaveAsync(settings with { CloseToTray = false });
        var restored = await store.LoadAsync();
        Assert.Equal(247.2, restored.WindowWidth);
        Assert.Equal(386.4, restored.WindowHeight);
        Assert.False(restored.CloseToTray);
    }

    [Fact]
    public async Task RoundTripOnlyWritesPreferences()
    {
        var store = new PreferencesStore(folder);
        await store.SaveAsync(new());
        var changed = new Preferences { FavoritesFirst = false, CloseToTray = false };
        await store.SaveAsync(changed);
        Assert.Equal(changed, await new PreferencesStore(folder).LoadAsync());
        Assert.Equal(FilePath, Assert.Single(Directory.GetFiles(folder)));
        using var json = JsonDocument.Parse(File.ReadAllText(FilePath));
        Assert.All(json.RootElement.EnumerateObject(), p =>
            Assert.True(p.Name == "LauncherPath" ? p.Value.ValueKind == JsonValueKind.Null
                : p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyNotificationsAreDroppedWithoutResettingPreferences(bool enabled)
    {
        var store = new PreferencesStore(folder);
        File.WriteAllText(FilePath, $$"""{"Notifications":{{(enabled ? "true" : "false")}},"CloseToTray":false,"Animations":false,"RecentFirst":true,"StartMinimized":true,"ConfirmDeletion":false}""");
        var settings = await store.LoadAsync();
        Assert.False(settings.CloseToTray);
        await store.SaveAsync(settings);
        using var json = JsonDocument.Parse(File.ReadAllText(FilePath));
        Assert.False(json.RootElement.TryGetProperty("Notifications", out _));
        Assert.False(json.RootElement.TryGetProperty("StartMinimized", out _));
        Assert.False(json.RootElement.TryGetProperty("RecentFirst", out _));
        Assert.False(json.RootElement.TryGetProperty("Animations", out _));
        Assert.False(json.RootElement.TryGetProperty("ConfirmDeletion", out _));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("""{"NewFeature":true}""")]
    public async Task RejectsInvalidSettingsWithoutChangingFile(string data)
    {
        File.WriteAllText(FilePath, data);
        await Assert.ThrowsAsync<JsonException>(() => new PreferencesStore(folder).LoadAsync());
        Assert.Equal(data, File.ReadAllText(FilePath));
    }

    [Fact]
    public async Task FailedSavePreservesExistingSettings()
    {
        var store = new PreferencesStore(folder);
        await store.SaveAsync(new());
        using (File.OpenRead(FilePath))
        {
            var failure = await Record.ExceptionAsync(() => store.SaveAsync(new() { CloseToTray = false }));
            Assert.True(failure is IOException or UnauthorizedAccessException);
        }
        Assert.True((await store.LoadAsync()).CloseToTray);
        Assert.Single(Directory.GetFiles(folder));
    }
}
