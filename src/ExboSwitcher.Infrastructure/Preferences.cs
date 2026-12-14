using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExboSwitcher.Infrastructure;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Preferences
{
    public bool CloseToTray { get; init; } = true;
    public bool FavoritesFirst { get; init; } = true;
    // Accept retired keys in older settings without writing them back.
    [JsonIgnore]
    public bool ConfirmDeletion => true;
    [JsonIgnore]
    public bool StartMinimized => false;
    [JsonIgnore]
    public bool RecentFirst => false;
    [JsonIgnore]
    public bool Animations => true;
    [JsonIgnore]
    public bool Notifications => false;
    public bool MaskLogin { get; init; } = true;
    public string? LauncherPath { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? WindowWidth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? WindowHeight { get; init; }
}

[JsonSerializable(typeof(Preferences))]
internal partial class PreferencesJson : JsonSerializerContext;

public sealed class PreferencesStore(string directory)
{
    private readonly string path = Path.Combine(directory, "settings.json");

    public async Task<Preferences> LoadAsync()
    {
        try
        {
            await using var input = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync(input, PreferencesJson.Default.Preferences)
                ?? throw new JsonException();
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
    }

    public async Task SaveAsync(Preferences preferences)
    {
        Directory.CreateDirectory(directory);
        var temporary = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            await using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(output, preferences, PreferencesJson.Default.Preferences);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}
