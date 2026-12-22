namespace ExboSwitcher.Core;

[Flags]
public enum SetupOption
{
    None = 0, Startup = 1, CloseToTray = 2, ExitOnGameStart = 4, DisableTray = 8,
    Launcher = ExitOnGameStart | DisableTray,
    All = Startup | CloseToTray | Launcher
}

public readonly record struct SetupState(SetupOption Available, SetupOption Configured)
{
    public bool ExitOnGameEnd { get; init; }
    public bool CanSetLauncherTray => Available.HasFlag(SetupOption.Launcher);
    public bool LauncherTray => !Configured.HasFlag(SetupOption.DisableTray);
    public bool NeedsLauncherUpdate(bool tray) => CanSetLauncherTray &&
        (ExitOnGameEnd || Configured != LauncherOptions(tray));
    public static SetupOption LauncherOptions(bool tray) => tray ? SetupOption.None : SetupOption.Launcher;

    public SetupOption Changes(SetupOption selected)
    {
        if ((selected & ~Available) != 0) throw new IOException("Settings changed or unavailable.");
        return selected & ~Configured;
    }
}

public sealed class SetupRollbackException(Exception cause) : IOException("Incomplete rollback.", cause);

public sealed class SetupChanges
{
    private readonly Stack<Action> undo = new();

    public void Record(Action rollback) => undo.Push(rollback);

    public async Task ExecuteAsync(Func<Task> apply)
    {
        try { await apply(); }
        catch (Exception error)
        {
            bool failed = false;
            while (undo.TryPop(out var restore))
            {
                try { restore(); }
                catch { failed = true; }
            }
            if (failed) throw new SetupRollbackException(error);
            throw;
        }
        finally { undo.Clear(); }
    }
}

public static class InitialSetup
{
    public static async Task<bool> PrepareAsync(ILauncherControl launcher, string path,
        Func<Task<bool>> confirm, Func<Task<bool>> retry)
    {
        var process = launcher.Find(path);
        if (process == null) return true;
        if (!await confirm()) return false;
        if (launcher.Find(path) == process) await launcher.CloseAsync(process, force: false);
        while (launcher.Find(path) != null)
            if (!await retry()) return false;
        return true;
    }
}
