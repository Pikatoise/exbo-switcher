namespace ExboSwitcher.Core;

public sealed record LoginCapture(string Login, string? Root = null, EbxoCard? Card = null,
    string Note = "", ProfileColor Color = ProfileColor.Blue)
{
    public override string ToString() => nameof(LoginCapture);
}

public interface ISessionOperations
{
    Task<Result> CaptureAsync(LoginCapture input, Profile? existingProfile = null);
    Task<SwitchOutcome> ApplyAsync(Guid profile, string? path, Func<Task<bool>> consent,
        Func<Task<bool>> retry, Func<Profile, Task<bool>> confirm);
}

public sealed class SessionOperations(AccountService accounts, SwitchAccountService switcher, LauncherRestart restart) : ISessionOperations
{
    public Task<Result> CaptureAsync(LoginCapture input, Profile? existingProfile = null) =>
        accounts.CaptureAsync(input, existingProfile);

    // The launcher owns authentication. Restart recovery never confirms a profile on its own.
    public Task<SwitchOutcome> ApplyAsync(Guid profile, string? path, Func<Task<bool>> consent,
        Func<Task<bool>> retry, Func<Profile, Task<bool>> confirm) =>
        switcher.RunAsync(profile, async target =>
        {
            var result = await restart.RestartAsync(path, consent);
            while (result == RestartResult.Retry)
            {
                if (!await retry()) return new(SwitchStatus.Cancelled);
                result = await restart.RecoverAsync(path, true);
            }
            if (result == RestartResult.Cancelled) return new(SwitchStatus.Cancelled);
            if (result == RestartResult.OpenFailed) return new(SwitchStatus.LauncherUnavailable, LauncherResult.Failed);
            if (result == RestartResult.Missing) return new(SwitchStatus.LauncherUnavailable, LauncherResult.Missing);
            if (result != RestartResult.Opened) return new(SwitchStatus.RestartFailed, Restart: result);
            return await switcher.ConfirmAsync(target, await confirm(target));
        });
}
