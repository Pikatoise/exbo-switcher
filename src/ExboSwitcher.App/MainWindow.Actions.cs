using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    public SessionViewModel Sessions { get; }
    private readonly LauncherRestart restart;
    private readonly IRecoveryStore journal;
    private readonly StartupRegistration startup;
    private bool revealed;
    private readonly Windows.UI.ViewManagement.UISettings systemSettings = new();

    private async Task CaptureLogin(Profile? selected)
    {
        if (busy || dialogOpen || !AddButton.IsEnabled) return;
        var title = selected == null ? "SaveSession" : "RefreshSession";
        if (selected is { Login: null })
        {
            await Notice(title, T("LoginRequired"));
            return;
        }

        var login = new TextBox { Header = T("LoginLabel"), MaxLength = 254,
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(login, "CaptureLogin");
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap,
            Text = (selected == null ? "" : selected.Name + "\n") + T("CaptureInfo") };
        var mismatch = new TextBlock { Text = T("LoginMismatch"), TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed };
        var fields = new StackPanel { Spacing = 10, Children = { hint, login, mismatch } };
        var dialog = Dialog(T(title), new ScrollViewer { Content = fields,
            MaxHeight = Math.Max(160, Root.ActualHeight - 208) }, T(selected == null ? "ContinueSignIn" : "ConfirmLogin"));
        dialog.IsPrimaryButtonEnabled = false;
        login.TextChanged += (_, _) =>
        {
            var text = login.Text.Trim();
            bool matches = selected == null || StringComparer.OrdinalIgnoreCase.Equals(selected.Login, text);
            mismatch.Visibility = text.Length > 0 && !matches ? Visibility.Visible : Visibility.Collapsed;
            dialog.IsPrimaryButtonEnabled = text.Length > 0 && matches && !text.Any(char.IsControl);
        };
        if (await ShowDialog(dialog) != ContentDialogResult.Primary) return;

        string label = login.Text.Trim();
        var target = selected ?? service.Profiles.FirstOrDefault(p =>
            StringComparer.OrdinalIgnoreCase.Equals(p.Login, label));
        if (target == null)
        {
            await Editor(null, label);
            return;
        }
        if (selected == null)
        {
            var duplicate = Dialog(T(title), target.Name + "\n\n" + T("ConfirmExisting"), T("ConfirmLogin"));
            duplicate.CloseButtonText = T("SkipLogin");
            if (await ShowDialog(duplicate) != ContentDialogResult.Primary) return;
        }

        Result? saved = null;
        await Run(async () =>
        {
            var result = await sessions.CaptureAsync(new(label), target);
            saved = result;
            return result;
        });
        if (saved == Result.Success)
        {
            Search.Text = "";
            Refresh(target.Id);
            Notify("LoginRecorded");
        }
    }

    private async Task<bool> ConfirmForce()
    {
        BringForward();
        var warning = Dialog(T("StillRunning"), T("ForceWarning"), T("Force"));
        return await ShowDialog(warning) == ContentDialogResult.Primary;
    }

    private void RenderLogin(Profile item, bool show)
    {
        revealed = show;
        LoginRow.Visibility = item.Login == null ? Visibility.Collapsed : Visibility.Visible;
        LoginText.Text = show ? item.Login ?? "" : "••••••••";
        RevealButton.Content = T(show ? "Hide" : "Reveal");
    }

    private void RevealLogin(object sender, RoutedEventArgs args)
    {
        if (Active is { } item) RenderLogin(item, !revealed);
    }

    private void AnimateDetails()
    {
        if (!preferences.Animations || !systemSettings.AnimationsEnabled) return;
        var fade = new DoubleAnimation { From = 0.65, To = 1, Duration = TimeSpan.FromMilliseconds(150),
            FillBehavior = FillBehavior.Stop };
        Storyboard.SetTarget(fade, Details);
        Storyboard.SetTargetProperty(fade, "Opacity");
        new Storyboard { Children = { fade } }.Begin();
    }

    private void ProfileContext(UIElement sender, ContextRequestedEventArgs args)
    {
        if (busy || dialogOpen || sender is not FrameworkElement { DataContext: ProfileRow row } element) return;
        args.Handled = true;
        Profiles.SelectedItem = row;
        var menu = new MenuFlyout();
        void Item(string label, Action action)
        {
            var entry = new MenuFlyoutItem { Text = T(label) };
            entry.Click += (_, _) =>
            {
                if (!busy && Active?.Id == row.Value.Id) action();
            };
            menu.Items.Add(entry);
        }
        Item("SignIn", () => Sessions.SignInCommand.Execute(null));
        Item("ManualShort", () => UseSelected(element, new RoutedEventArgs()));
        Item(row.Value.Favorite ? "Unstar" : "Star", () => Toggle(element, new RoutedEventArgs()));
        Item("Edit", () => Edit(element, new RoutedEventArgs()));
        Item("RefreshSession", () => Sessions.RefreshSessionCommand.Execute(null));
        Item("Delete", () => Delete(element, new RoutedEventArgs()));
        if (args.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
        else menu.ShowAt(element);
    }

    private void Notify(string key)
    {
        if (preferences.Notifications) tray?.Notify(T(key));
    }

    private async void RestartClick(object sender, RoutedEventArgs args)
    {
        MoreButton.Flyout.Hide();
        if (busy || dialogOpen) return;
        if (await ShowDialog(Dialog(T("Restart"), T("RestartInfo"), T("RestartShort"))) != ContentDialogResult.Primary)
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
            if (journal.Read() != null) await HandleRestart(RestartResult.Pending);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            BringForward();
            await Notice("Restart", T("BadJournal"));
        }
        finally { busy = false; }
    }

    private async Task HandleRestart(RestartResult result)
    {
        while (result is RestartResult.Pending or RestartResult.Retry)
        {
            BringForward();
            var prompt = Dialog(T("Restart"), T("ResumeRestart"), T("OpenLauncher"));
            prompt.SecondaryButtonText = T("Forget");
            var response = await ShowDialog(prompt);
            if (response == ContentDialogResult.None) return;
            result = await restart.RecoverAsync(preferences.LauncherPath, response == ContentDialogResult.Primary);
        }
        if (result == RestartResult.Opened) Notify("Opened");
        else if (result != RestartResult.Cancelled)
            await Notice("Restart", T(result switch
            {
                RestartResult.Ambiguous or RestartResult.Changed => "IdentityChanged",
                RestartResult.CloseFailed => "CloseFailed",
                RestartResult.Missing => "LauncherMissing",
                _ => "RestartFailed"
            }));
    }
}
