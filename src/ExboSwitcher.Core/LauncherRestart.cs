namespace ExboSwitcher.Core;

public sealed record LauncherIdentity(int Pid, long StartedUtc, string Path);
public enum RestartResult { Opened, OpenFailed, Missing, Ambiguous, Cancelled, Changed, CloseFailed, Retry, Pending, Failed }

public interface ILauncherControl
{
    string? Locate(string? selected);
    LauncherIdentity? Find(string path);
    Task<bool> CloseAsync(LauncherIdentity process, bool force);
    Task<bool> OpenExactAsync(string path);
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
        Execute(async () =>
        {
            if (recovery.Read() != null) return RestartResult.Pending;
            var path = control.Locate(selected);
            if (path == null) return RestartResult.Missing;
            var process = control.Find(path);
            if (process == null)
                return await control.OpenExactAsync(path) ? RestartResult.Opened : RestartResult.OpenFailed;

            recovery.Begin(path);
            if (!await control.CloseAsync(process, false))
            {
                var remaining = control.Find(path);
                if (remaining != null)
                {
                    if (remaining != process) return Finish(RestartResult.Changed);
                    if (!await consent()) return Finish(RestartResult.Cancelled);
                    if (control.Find(path) != process) return Finish(RestartResult.Changed);
                    if (!await control.CloseAsync(process, true)) return RestartResult.CloseFailed;
                }
            }
            if (control.Find(path) != null) return Finish(RestartResult.Changed);
            return await Reopen(path);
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

    private async Task<RestartResult> Reopen(string path) =>
        await control.OpenExactAsync(path) ? Finish(RestartResult.Opened) : RestartResult.Retry;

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
