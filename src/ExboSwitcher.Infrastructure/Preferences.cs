using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExboSwitcher.Infrastructure;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Preferences
{
    // Existing settings predate the setup prompt.
    public bool InitialSetupCompleted { get; init; } = true;
    public bool CloseToTray { get; init; } = true;
    public bool FavoritesFirst { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoLaunchGame { get; init; }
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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? IgnoredProfileHashes { get; init; }

    private static string HashId(string id) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id)));

    public bool IsIgnored(string id) => IgnoredProfileHashes?.Contains(HashId(id)) == true;

    public Preferences WithIgnored(string id, bool ignored)
    {
        if (IsIgnored(id) == ignored) return this;
        var hashes = new HashSet<string>(IgnoredProfileHashes ?? [], StringComparer.Ordinal);
        if (ignored) hashes.Add(HashId(id));
        else hashes.Remove(HashId(id));
        return this with { IgnoredProfileHashes = hashes.Count == 0 ? null : hashes.ToArray() };
    }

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
    internal DateTime LastWriteUtc => File.GetLastWriteTimeUtc(path);
    // Capture before synthetic profile seeding or any first-run writes.
    private readonly bool existing = HasUserData(directory);

    private static bool HasUserData(string folder)
    {
        try
        {
            return File.Exists(Path.Combine(folder, "settings.json")) ||
                File.Exists(Path.Combine(folder, "profiles.dat")) ||
                File.Exists(Path.Combine(folder, "recovery.dat")) ||
                Directory.EnumerateFiles(folder, "profiles.dat*.bak").Any();
        }
        catch (DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    public async Task<Preferences> LoadAsync()
    {
        try
        {
            await using var input = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync(input, PreferencesJson.Default.Preferences)
                ?? throw new JsonException();
        }
        catch (FileNotFoundException) { return new() { InitialSetupCompleted = existing }; }
        catch (DirectoryNotFoundException) { return new() { InitialSetupCompleted = existing }; }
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
