using System.Text.Json;
using System.Text.Json.Nodes;
using ExboSwitcher.Core;

namespace ExboSwitcher.Infrastructure;

public sealed class LauncherSettingsService(string executable)
{
    private readonly string file = SettingsPath(executable);
    internal DateTime LastWriteUtc => File.GetLastWriteTimeUtc(file);
    internal string GameExecutable => Path.Combine(Path.GetDirectoryName(file)!, "stalcraft", "stalzone_rust", "stalzoner.exe");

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
        bool exitOnGameEnd = false;
        if (data["exit_new"] is JsonValue exit && exit.TryGetValue<int>(out int mode) && mode is >= 0 and <= 2)
        {
            available |= SetupOption.ExitOnGameStart;
            exitOnGameEnd = mode == 1;
            if (mode == 0) configured |= SetupOption.ExitOnGameStart;
        }
        if (data["tray"] is JsonValue tray && tray.TryGetValue<bool>(out bool minimize))
        {
            available |= SetupOption.DisableTray;
            if (!minimize) configured |= SetupOption.DisableTray;
        }
        return new(bytes, data, new(available, configured) { ExitOnGameEnd = exitOnGameEnd });
    }

    public SetupState Inspect() => Read().State;

    public void SetTray(bool tray, SetupChanges changes, ILauncherControl launcher) =>
        Apply(SetupOption.Launcher, SetupState.LauncherOptions(tray), changes, launcher);

    public void SynchronizeTray(SetupChanges changes, ILauncherControl launcher)
    {
        var snapshot = Read();
        Apply(snapshot, SetupOption.Launcher, SetupState.LauncherOptions(snapshot.State.LauncherTray),
            changes, launcher);
    }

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

    public void Apply(SetupOption selected, SetupChanges changes, ILauncherControl launcher) =>
        Apply(selected, selected, changes, launcher);

    public void Apply(SetupOption mask, SetupOption desired, SetupChanges changes, ILauncherControl launcher) =>
        Apply(Read(), mask, desired, changes, launcher);

    private void Apply(Snapshot snapshot, SetupOption mask, SetupOption desired, SetupChanges changes, ILauncherControl launcher)
    {
        if ((mask & ~snapshot.State.Available) != 0) throw new IOException("Launcher settings unavailable.");
        var pending = mask & (snapshot.State.Configured ^ desired);
        if (snapshot.State.ExitOnGameEnd) pending |= mask & SetupOption.ExitOnGameStart;
        if (pending == 0) return;
        var data = snapshot.Data;
        // EXBO modes: 0 = on game start, 1 = on game exit, 2 = never.
        if (pending.HasFlag(SetupOption.ExitOnGameStart))
            data["exit_new"] = desired.HasFlag(SetupOption.ExitOnGameStart) ? 0 : 2;
        if (pending.HasFlag(SetupOption.DisableTray)) data["tray"] = !desired.HasFlag(SetupOption.DisableTray);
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
        var state = Inspect();
        if ((state.Available & mask) != mask || ((state.Configured ^ desired) & mask) != 0 ||
            (mask.HasFlag(SetupOption.ExitOnGameStart) && state.ExitOnGameEnd))
            throw new IOException("Launcher settings verification failed.");
    }
}
