using ExboSwitcher.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly ProfileSession session;
    private readonly OpeningCoordinator openings;
    private bool checkingOpen => openings.Checking;
    private bool minimized;

    private Guid? RegistryProfileId() => session.ActiveId;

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

    private void QueueReload(bool opening) => openings.Request(opening);

    private async Task ReloadAsync(bool opening)
    {
        if (minimized || exiting || !Root.IsLoaded || !initialized || busy || dialogOpen || !AppWindow.IsVisible) return;
        if (opening || session.PendingManual != null) await CheckOpening();
        else if (AddButton.IsEnabled) await Run(service.LoadAsync, loading: true);
    }

    private Task CheckOpening() => exiting || busy || dialogOpen
        ? Task.CompletedTask : openings.CheckAsync(SynchronizeOnOpenAsync);

    private async Task SynchronizeOnOpenAsync()
    {
        if (!await Run(service.LoadAsync, loading: true, selectActive: session.PendingManual == null)) return;
        if (!AddButton.IsEnabled || !AppWindow.IsVisible || exiting || minimized) return;
        if (settingsModel.CanSave && !preferences.InitialSetupCompleted && !setupOffered)
        {
            setupOffered = true;
            await ShowInitialSetup(preferences.LauncherPath);
            if (!AppWindow.IsVisible || exiting || minimized) return;
        }
        if (session.PendingManual is { } applied)
        {
            Result? outcome = null;
            bool ok = await Run(async () =>
            {
                outcome = await session.RefreshManualAsync();
                return outcome is null or Result.LoginMismatch or Result.Missing or Result.Conflict
                    ? Result.Success : outcome.Value;
            });
            if (!ok || outcome != Result.LoginMismatch) return;
            // Never offer to rename the source when only the launcher login changed.
            if (!session.IsDifferentAccount(applied)) return;
            if (RegistryProfileId() is { } target)
            {
                Search.Text = "";
                Refresh(target);
                return;
            }
        }
        if (RegistryProfileId() == null) await Editor(null, automatic: true);
    }

    private async Task<bool> RegistryUnchanged((string Root, EbxoCard Card) expected)
    {
        session.Refresh();
        if (session.Snapshot == expected) return true;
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
            await settingsModel.PendingResize;
            if (!settingsModel.CanSave) { await SettingsError("BadSettings"); return; }
            var next = preferences.WithIgnored(id, ignored);
            await settingsModel.SaveAsync(next);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            await SettingsError("StorageError");
        }
        finally { busy = false; }
    }
}
