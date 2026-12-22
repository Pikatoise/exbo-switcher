using ExboSwitcher.Infrastructure;

namespace ExboSwitcher.App;

internal sealed class SettingsViewModel(PreferencesStore store)
{
    internal Preferences Current { get; private set; } = new();
    internal bool CanSave { get; private set; }
    internal Task PendingResize { get; set; } = Task.CompletedTask;

    internal void InitializeTray(Preferences settings) => Current = settings;

    internal async Task LoadAsync()
    {
        Current = await store.LoadAsync();
        if (!Current.InitialSetupCompleted) await store.SaveAsync(Current);
        CanSave = true;
    }

    internal async Task SaveAsync(Preferences next)
    {
        await store.SaveAsync(next);
        Current = next;
    }

    internal async Task SaveSizeAsync(double width, double height)
    {
        if (!CanSave || (Current.WindowWidth == width && Current.WindowHeight == height)) return;
        try { await SaveAsync(Current with { WindowWidth = width, WindowHeight = height }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
    }
}
