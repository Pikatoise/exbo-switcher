namespace ExboSwitcher.Core;

public enum SwitchStatus { Confirmed, Busy, MissingProfile, Cancelled, LauncherUnavailable, RestartFailed, SaveFailed }

public readonly record struct SwitchOutcome(SwitchStatus Status, LauncherResult? Launcher = null, Result? Storage = null,
    RestartResult? Restart = null);

// Authentication happens in the official launcher. Only explicit confirmation records local use.
public sealed class SwitchAccountService(AccountService accounts, ILauncherService launcher)
{
    private readonly SemaphoreSlim gate = new(1);

    public Task<SwitchOutcome> SwitchAsync(Guid id, string? path,
        Func<Profile, LauncherResult, Task<bool>> confirm) =>
        RunAsync(id, async profile =>
        {
            var opened = await launcher.OpenAsync(path);
            if (opened is LauncherResult.Missing or LauncherResult.Failed)
                return new(SwitchStatus.LauncherUnavailable, opened);
            return await ConfirmAsync(profile, await confirm(profile, opened), opened);
        });

    internal async Task<SwitchOutcome> ConfirmAsync(Profile profile, bool confirmed, LauncherResult? opened = null)
    {
        if (!confirmed) return new(SwitchStatus.Cancelled, opened);
        var saved = await accounts.ConfirmUseAsync(profile);
        return new(saved == Result.Success ? SwitchStatus.Confirmed : SwitchStatus.SaveFailed, opened, saved);
    }

    internal async Task<SwitchOutcome> RunAsync(Guid id, Func<Profile, Task<SwitchOutcome>> operation)
    {
        if (!await gate.WaitAsync(0)) return new(SwitchStatus.Busy);
        try
        {
            var profile = accounts.Profiles.FirstOrDefault(p => p.Id == id);
            if (profile is null) return new(SwitchStatus.MissingProfile);
            return await operation(profile);
        }
        finally { gate.Release(); }
    }
}
