using System.Text.Json;
using System.Text.Json.Nodes;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed class LauncherSettingsService(string executable)
{
    private readonly string file = SettingsPath(executable);

    private static string SettingsPath(string path)
    {
        var bin = new FileInfo(path).Directory;
        if (bin?.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) != true ||
            bin.Parent?.Name.Equals("java", StringComparison.OrdinalIgnoreCase) != true ||
            bin.Parent.Parent == null) throw new IOException("Unknown launcher layout.");
        return Path.Combine(bin.Parent.Parent.FullName, "runtime", "settings.json");
    }

    private sealed record Snapshot(byte[] Bytes, JsonObject Data, SetupState State);

    private Snapshot Read()
    {
        var bytes = File.ReadAllBytes(file);
        if (JsonNode.Parse(bytes, documentOptions: new() { AllowDuplicateProperties = false }) is not JsonObject data)
            throw new JsonException();
        SetupOption available = 0, configured = 0;
        if (data["exit_new"] is JsonValue exit && exit.TryGetValue<int>(out int mode) && mode is >= 0 and <= 2)
        {
            available |= SetupOption.ExitOnGameStart;
            if (mode == 0) configured |= SetupOption.ExitOnGameStart;
        }
        if (data["tray"] is JsonValue tray && tray.TryGetValue<bool>(out bool minimize))
        {
            available |= SetupOption.DisableTray;
            if (!minimize) configured |= SetupOption.DisableTray;
        }
        return new(bytes, data, new(available, configured));
    }

    public SetupState Inspect() => Read().State;

    private void Replace(byte[] expected, byte[] replacement)
    {
        var temporary = file + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, replacement);
            if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(expected))
                throw new IOException("Launcher settings changed.");
            File.Replace(temporary, file, null);
        }
        finally { File.Delete(temporary); }
    }

    public void Apply(SetupOption selected, SetupChanges changes, ILauncherControl launcher)
    {
        var snapshot = Read();
        var pending = snapshot.State.Changes(selected);
        if (pending == 0) return;
        var data = snapshot.Data;
        if (pending.HasFlag(SetupOption.ExitOnGameStart)) data["exit_new"] = 0;
        if (pending.HasFlag(SetupOption.DisableTray)) data["tray"] = false;
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true })) data.WriteTo(writer);
        var bytes = stream.ToArray();
        if (launcher.Find(executable) != null) throw new IOException("Launcher restarted.");
        Replace(snapshot.Bytes, bytes);
        changes.Record(() =>
        {
            if (launcher.Find(executable) != null) throw new IOException("Launcher restarted.");
            Replace(bytes, snapshot.Bytes);
        });
        if (Inspect().Changes(selected) != 0) throw new IOException("Launcher settings verification failed.");
    }
}
