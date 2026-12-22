using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly LauncherRestart restart;
    private readonly IRecoveryStore journal;
    private readonly StartupRegistration startup;
    private readonly Windows.UI.ViewManagement.UISettings systemSettings = new();

    private async Task<bool> ConfirmForce()
    {
        BringForward();
        return await Confirm(T("StillRunning"), T("ForceWarning"), T("Force"));
    }

    private void AnimateDetails()
    {
        if (!systemSettings.AnimationsEnabled) return;
        var fade = new DoubleAnimation { From = 0.65, To = 1, Duration = TimeSpan.FromMilliseconds(150),
            FillBehavior = FillBehavior.Stop };
        Storyboard.SetTarget(fade, Details);
        Storyboard.SetTargetProperty(fade, "Opacity");
        new Storyboard { Children = { fade } }.Begin();
    }

#if SYNTHETIC_DESKTOP
    private readonly EbxoSettings ebxo = new(Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DemoLauncher.RegistryRoot));
#else
    private readonly EbxoSettings ebxo = new();
#endif

    private void ProfileEntered(object sender, PointerRoutedEventArgs args) => SetProfileMenuVisible((Grid)sender, true);

    private void ProfileExited(object sender, PointerRoutedEventArgs args) => SetProfileMenuVisible((Grid)sender, false);

    private void SetProfileMenuVisible(Grid row, bool visible)
    {
        var menuButton = row.Children.OfType<Button>().Single();
        if (systemSettings.AnimationsEnabled)
            menuButton.OpacityTransition ??= new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) };
        else menuButton.OpacityTransition = null;
        menuButton.IsHitTestVisible = visible;
        menuButton.Opacity = visible ? 1 : 0;
    }

    private void ProfileContext(UIElement sender, ContextRequestedEventArgs args)
    {
        args.Handled = true;
        ShowProfileMenu(sender, args);
    }

    private void ProfileMenuClick(object sender, RoutedEventArgs args) => ShowProfileMenu(sender);

    private void ShowProfileMenu(object sender, ContextRequestedEventArgs? request = null)
    {
        if (busy || dialogOpen || sender is not FrameworkElement { DataContext: ProfileRow row } element) return;
        Profiles.SelectedItem = row;
        var menu = new MenuFlyout();
        void Item(string label, Action action)
        {
            var entry = new MenuFlyoutItem { Text = T(label) };
            AutomationProperties.SetAutomationId(entry, label + "MenuItem");
            entry.Click += (_, _) =>
            {
                if (!busy && SelectedProfile?.Id == row.Value.Id) action();
            };
            menu.Items.Add(entry);
        }
        Item("ApplyRoot", () => ApplySelected(element, new RoutedEventArgs()));
        Item("ManualShort", () => UseSelected(element, new RoutedEventArgs()));
        Item(row.Value.Favorite ? "Unstar" : "Star", () => Toggle(element, new RoutedEventArgs()));
        Item("Edit", () => Edit(element, new RoutedEventArgs()));
        Item("Export", () => ExportSelected(element, new RoutedEventArgs()));
        Item("Delete", () => Delete(element, new RoutedEventArgs()));
        if (request != null && request.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
        else menu.ShowAt(element);
    }

    private async void RestartClick(object sender, RoutedEventArgs args)
    {
        MoreButton.Flyout.Hide();
        if (busy || dialogOpen) return;
        if (!await Confirm(T("Restart"), T("RestartInfo"), T("RestartShort")))
            return;
        busy = true;
        try
        {
            var result = await restart.RestartAsync(preferences.LauncherPath, ConfirmForce);
            await HandleRestart(result);
        }
        finally { busy = false; }
    }

    private async Task CheckRestart()
    {
        busy = true;
        try
        {
            if (launcher is LauncherService installed && installed.Locate(preferences.LauncherPath) is { } path)
            {
                try { await Task.Run(() => GameLaunchArguments.Recover(path)); }
                catch (Exception e) when (SetupError(e))
                {
                    BringForward();
                    await Notice(T("AutoLaunchGame"), T("GameLaunchRecoveryFailed"));
                }
            }
            if (journal.Read() != null) await HandleRestart(RestartResult.Pending);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            BringForward();
            await Notice(T("Restart"), T("BadJournal"));
        }
        finally { busy = false; }
    }

    private async Task<RestartResult> HandleRestart(RestartResult result)
    {
        while (result is RestartResult.Pending or RestartResult.Retry)
        {
            BringForward();
            var response = await Prompt(T("Restart"), T("ResumeRestart"), T("OpenLauncher"), secondary: "Forget");
            if (response == FormResult.Cancel) return result;
            result = await restart.RecoverAsync(preferences.LauncherPath, response == FormResult.Primary);
        }
        if (result is not (RestartResult.Opened or RestartResult.Cancelled))
            await Notice(T("Restart"), T(result switch
            {
                RestartResult.Ambiguous or RestartResult.Changed => "IdentityChanged",
                RestartResult.CloseFailed => "CloseFailed",
                RestartResult.GameRunning => "GameRunning",
                RestartResult.Missing => preferences.LauncherPath == null ? "LauncherMissing" : "ManualMissing",
                _ => "RestartFailed"
            }));
        return result;
    }
}
