using CommunityToolkit.Mvvm.Input;
using ExboSwitcher.Core;

namespace ExboSwitcher.App;

public sealed partial class SessionViewModel(Func<Profile?> selected,
    Func<Profile?, Task> capture, Func<Profile, Task> apply)
{
    [RelayCommand]
    private Task SaveSessionAsync() => capture(null);

    [RelayCommand]
    private Task RefreshSessionAsync() => selected() is { } profile ? capture(profile) : Task.CompletedTask;

    [RelayCommand]
    private Task SignInAsync() => selected() is { } profile ? apply(profile) : Task.CompletedTask;
}
