using ExboSwitcher.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private (string Root, EbxoCard Card)? registrySnapshot;
    private bool checkingOpen;
    private Profile? pendingManual;
    private bool minimized;

    private Guid? RegistryProfileId()
    {
        if (registrySnapshot is not { } snapshot) return null;
        var match = service.MatchRegistryCard(snapshot.Card);
        return match.Match == RegistryMatch.Duplicate ? match.Target?.Id : null;
    }

    internal void OpenFromUser()
    {
        minimized = false;
        BringForward();
        if (initialized && Root.IsLoaded && !busy && !dialogOpen)
            _ = CheckOpening();
    }

    private void TrackRestore(bool isMinimized)
    {
        bool restored = minimized && !isMinimized;
        minimized = isMinimized;
        if (restored)
            DispatcherQueue.TryEnqueue(async () => await CheckOpening());
    }

    private async Task CheckOpening()
    {
        if (checkingOpen || exiting || busy || dialogOpen) return;
        checkingOpen = true;
        try
        {
            if (!await Run(service.LoadAsync, loading: true)) return;
            if (!AddButton.IsEnabled || !AppWindow.IsVisible || exiting || minimized) return;
            if (canSaveSize && !preferences.InitialSetupCompleted && !setupOffered)
            {
                setupOffered = true;
                await ShowInitialSetup(preferences.LauncherPath, automatic: true);
                if (!AppWindow.IsVisible || exiting || minimized) return;
            }
            if (pendingManual is { } applied)
            {
                Result? outcome = null;
                bool ok = await Run(async () =>
                {
                    outcome = await service.RefreshManualAsync(applied, registrySnapshot, ebxo.ReadSettings);
                    return outcome is null or Result.LoginMismatch or Result.Missing or Result.Conflict
                        ? Result.Success : outcome.Value;
                });
                if (outcome != null) pendingManual = null;
                if (!ok || outcome != Result.LoginMismatch) return;
                // Never offer to rename the source when only the launcher login changed.
                if (registrySnapshot is not { } latest || latest.Card.Id == applied.Card.Id ||
                    StringComparer.OrdinalIgnoreCase.Equals(latest.Card.Name, applied.Card.Name)) return;
            }
            if (RegistryProfileId() is { } id)
            {
                Search.Text = "";
                Refresh(id);
            }
            else await Editor(null, automatic: true);
        }
        finally { checkingOpen = false; }
    }

    private async Task<bool> RegistryUnchanged((string Root, EbxoCard Card) expected)
    {
        var current = ebxo.ReadSettings();
        if (current == expected) return true;
        registrySnapshot = current;
        Refresh(SelectedProfile?.Id);
        await Notice(T("Error"), T("RegistryChanged"));
        return false;
    }

    private async Task<bool> Offer(string title, string body, string action, string id)
    {
        // Keep the long opt-out label on its own row in the compact layout.
        var ignore = new Button { Content = T("IgnoreProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(ignore, "IgnoreProfile");
        var prompt = Dialog(title, new StackPanel { Spacing = 16, Children = {
            new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap }, ignore } }, action);
        prompt.CloseButtonText = T("Later");
        bool ignored = false;
        ignore.Click += (_, _) => { ignored = true; prompt.Hide(); };
        var result = await ShowDialog(prompt);
        if (ignored) await SetIgnored(id, true);
        return result == ContentDialogResult.Primary;
    }

    private async Task SetIgnored(string id, bool ignored)
    {
        if (preferences.IsIgnored(id) == ignored) return;
        busy = true;
        try
        {
            await sizeWrite;
            if (!canSaveSize) { await SettingsError("BadSettings"); return; }
            var next = preferences.WithIgnored(id, ignored);
            await preferencesStore.SaveAsync(next);
            preferences = next;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            await SettingsError("StorageError");
        }
        finally { busy = false; }
    }
}
