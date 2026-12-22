namespace ExboSwitcher.Core;

public sealed record LauncherIdentity(int Pid, long StartedUtc, string Path);
public enum RestartResult { Opened, OpenFailed, Missing, Ambiguous, Cancelled, Changed, CloseFailed, Retry, Pending, Failed, Closed, RootWriteFailed, GameRunning }

public interface ILauncherControl
{
    string? Locate(string? selected);
    LauncherIdentity? Find(string path);
    Task<bool> CloseAsync(LauncherIdentity process, bool force);
    void CloseVisibleWindow(LauncherIdentity process) => throw new NotSupportedException();
    Task RestoreFromTrayAsync(LauncherIdentity process, CancellationToken stop) => Task.CompletedTask;
    Task<bool> OpenExactAsync(string path);
    Task<bool> OpenGameAsync(string path) => OpenExactAsync(path);
    bool GameRunning() => false;
}

public interface IRecoveryStore
{
    string? Read();
    void Begin(string path);
    void Clear();
}

// The journal contains only the path needed to resume a launcher restart.
public sealed class LauncherRestart(ILauncherControl control, IRecoveryStore recovery)
{
    private readonly SemaphoreSlim gate = new(1);

    public Task<RestartResult> RestartAsync(string? selected, Func<Task<bool>> consent) =>
        StopAsync(selected, consent, reopen: true);

    public Task<RestartResult> CloseAsync(string? selected, Func<Task<bool>> consent) =>
        StopAsync(selected, consent, reopen: false);

    public Task<RestartResult> ApplyCardAsync(string? selected, Func<Task<bool>> consent, Func<Task<bool>> writeCard,
        bool launchGame = false, Action<string>? beforeOpen = null) =>
        StopAsync(selected, consent, reopen: true, writeCard: writeCard, launchGame: launchGame, beforeOpen: beforeOpen);

    private Task<RestartResult> StopAsync(string? selected, Func<Task<bool>> consent, bool reopen,
        Func<Task<bool>>? writeCard = null, bool launchGame = false, Action<string>? beforeOpen = null) =>
        Execute(async () =>
        {
            if (recovery.Read() != null) return RestartResult.Pending;
            var path = control.Locate(selected);
            if (path == null) return RestartResult.Missing;
            if (launchGame && control.GameRunning()) return RestartResult.GameRunning;
            var process = control.Find(path);
            if (!reopen && process == null) return RestartResult.Closed;
            if (process == null)
            {
                if (writeCard != null && !await writeCard()) return RestartResult.RootWriteFailed;
                beforeOpen?.Invoke(path);
                return await Open(path, launchGame) ? RestartResult.Opened : RestartResult.OpenFailed;
            }

            RestartResult Abort(RestartResult result) => reopen ? Finish(result) : result;
            if (reopen) recovery.Begin(path);
            if (!await control.CloseAsync(process, false))
            {
                var remaining = control.Find(path);
                if (remaining != null)
                {
                    if (remaining != process) return Abort(RestartResult.Changed);
                    if (!await consent()) return Abort(RestartResult.Cancelled);
                    if (control.Find(path) != process) return Abort(RestartResult.Changed);
                    if (!await control.CloseAsync(process, true)) return RestartResult.CloseFailed;
                }
            }
            if (control.Find(path) != null) return Abort(RestartResult.Changed);
            if (launchGame && control.GameRunning()) return Abort(RestartResult.GameRunning);
            if (writeCard != null && !await writeCard()) return Abort(RestartResult.RootWriteFailed);
            beforeOpen?.Invoke(path);
            return reopen ? await Reopen(path, launchGame) : RestartResult.Closed;
        });

    public Task<RestartResult> RecoverAsync(string? selected, bool reopen) =>
        Execute(async () =>
        {
            var path = recovery.Read();
            if (path == null) return RestartResult.Changed;
            if (!reopen) return Finish(RestartResult.Cancelled);
            if (!StringComparer.OrdinalIgnoreCase.Equals(path, control.Locate(selected)))
                return RestartResult.Changed;
            return await Reopen(path);
        });

    private Task<bool> Open(string path, bool launchGame) =>
        launchGame ? control.OpenGameAsync(path) : control.OpenExactAsync(path);

    private async Task<RestartResult> Reopen(string path, bool launchGame = false) =>
        await Open(path, launchGame) ? Finish(RestartResult.Opened) : RestartResult.Retry;

    private RestartResult Finish(RestartResult result)
    {
        recovery.Clear();
        return result;
    }

    private async Task<RestartResult> Execute(Func<Task<RestartResult>> action)
    {
        if (!await gate.WaitAsync(0)) return RestartResult.Pending;
        try { return await action(); }
        catch (AmbiguousLauncherException) { return RestartResult.Ambiguous; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException
            or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return RestartResult.Failed;
        }
        finally { gate.Release(); }
    }
}

public sealed class AmbiguousLauncherException : IOException;
