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
    private bool reloadQueued;
    private bool openingQueued;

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
            QueueReload(opening: true);
    }

    private void TrackRestore(bool isMinimized)
    {
        bool restored = minimized && !isMinimized;
        minimized = isMinimized;
        if (restored)
            QueueReload(opening: true);
    }

    // Restore, activation and the instance gate can all signal the same opening.
    private void QueueReload(bool opening)
    {
        openingQueued |= opening;
        if (reloadQueued) return;
        reloadQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
        {
            bool check = openingQueued || pendingManual != null;
            reloadQueued = openingQueued = false;
            if (minimized || checkingOpen || exiting || !Root.IsLoaded || !initialized || busy || dialogOpen ||
                !AppWindow.IsVisible) return;
            if (check) await CheckOpening();
            else if (AddButton.IsEnabled) await Run(service.LoadAsync, loading: true);
        });
    }

    private async Task CheckOpening()
    {
        if (checkingOpen || exiting || busy || dialogOpen) return;
        checkingOpen = true;
        try
        {
            if (!await Run(service.LoadAsync, loading: true, selectActive: pendingManual == null)) return;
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
                if (RegistryProfileId() is { } target)
                {
                    Search.Text = "";
                    Refresh(target);
                    return;
                }
            }
            if (RegistryProfileId() == null) await Editor(null, automatic: true);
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

    private Task<FormResult> NewProfilePrompt(string login)
    {
        var ignore = new Button { Content = T("IgnoreProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(ignore, "IgnoreProfile");
        var body = new StackPanel { Spacing = 10, Children =
        {
            new TextBlock { Text = T("DetectedProfile"), FontSize = 16, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = login, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(6, 0, 0, 0), TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = T("NewProfileBody"), FontSize = 18, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(8, 24, 8, 24), TextWrapping = TextWrapping.Wrap },
            ignore
        } };
        return ShowForm(FormHost(T("NewProfile")), body, null, secondary: ignore, compactWidth: 300,
            configure: (_, cancel) => cancel.Content = T("Later"));
    }

    private async Task<bool> Offer(EbxoCard card, string? changedBody = null)
    {
        var result = changedBody == null
            ? await NewProfilePrompt(card.Name)
            : await Prompt(T("ChangedProfile"), changedBody, T("Update"), T("Later"), "IgnoreProfile");
        if (result == FormResult.Secondary) await SetIgnored(card.Id, true);
        return result == FormResult.Primary;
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
