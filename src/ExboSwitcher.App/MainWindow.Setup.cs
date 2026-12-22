using System.Text.Json;
using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private bool setupOffered;

    private static bool SetupError(Exception e) => e is IOException or UnauthorizedAccessException
        or System.Security.SecurityException or JsonException or InvalidOperationException
        or ArgumentException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException;

    private static TextBlock SettingHint(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12,
        Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Muted"],
        Margin = new Thickness(32, -2, 0, 4)
    };

    private async Task ShowInitialSetup(string? selectedPath)
    {
        var control = (ILauncherControl)launcher;
        string? path = null;
        LauncherSettingsService? settings = null;
        bool available = false;
        try
        {
            path = control.Locate(selectedPath);
            if (path != null)
            {
                settings = new(path);
                available = settings.Inspect().CanSetLauncherTray;
            }
        }
        catch (Exception e) when (SetupError(e)) { }

        var form = FormHost(T("InitialSetup"));
        var panel = new StackPanel { Spacing = 4 };
        TextBlock Label(string key) => new() { Text = T(key), TextWrapping = TextWrapping.Wrap };
        void Group(string key)
        {
            var title = Label(key);
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            title.Margin = new Thickness(0, 10, 0, 2);
            panel.Children.Add(title);
        }
        CheckBox Option(string id, string key, bool enabled, bool selected)
        {
            var box = new CheckBox { Content = Label(key), IsEnabled = enabled,
                IsChecked = enabled && selected, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(box, T(key));
            AutomationProperties.SetAutomationId(box, "Setup" + id);
            panel.Children.Add(box);
            return box;
        }
        Group("SetupSwitcher");
        var startupBox = Option("Startup", "Startup", true, true);
        var close = Option("CloseToTray", "CloseToTray", tray?.Available == true, true);
        if (!close.IsEnabled) panel.Children.Add(Label("TrayFailure"));
        Group("SetupLauncher");
        var game = Option("AutoLaunchGame", "AutoLaunchGame", true, preferences.AutoLaunchGame);
        panel.Children.Add(SettingHint(T("SetupGameHint")));
        var launcherTray = Option("LauncherTray", "CloseToTray", available, false);
        panel.Children.Add(SettingHint(T("LauncherTrayHint")));
        if (!available)
            panel.Children.Add(Label(path != null ? "SetupUnavailable" : selectedPath == null ? "SetupMissing" : "ManualMissing"));

        void Configure(Button apply, Button cancel)
        {
            apply.Content = T("SetupApply");
            cancel.Content = T("SetupSkip");
        }

        async Task<bool> Submit()
        {
            bool minimize = launcherTray.IsChecked == true;
            busy = true;
            try
            {
                foreach (var box in panel.Children.OfType<CheckBox>()) box.IsEnabled = false;
                await sizeWrite;
                var changes = new SetupChanges();
                bool update = available && settings!.Inspect().NeedsLauncherUpdate(minimize);
                if (update && !await InitialSetup.PrepareAsync(control, path!,
                    () => Confirm(form.Title, T("SetupConfirmClose"), T("SetupCloseApply")),
                    () => Confirm(form.Title, T("SetupExitManually"), T("SetupRetry")))) return false;

                var next = preferences with { InitialSetupCompleted = true,
                    AutoLaunchGame = game.IsChecked == true,
                    CloseToTray = close.IsChecked == true };
                await changes.ExecuteAsync(async () =>
                {
                    if (update) settings!.SetTray(minimize, changes, control);
                    startup.Set(startupBox.IsChecked == true, changes);
                    if (next != preferences) await preferencesStore.SaveAsync(next);
                    preferences = next;
                });
                return true;
            }
            catch (Exception e) when (SetupError(e))
            {
                await Notice(form.Title, T(e is SetupRollbackException ? "SetupRollbackError" : "SetupFailed"));
                return false;
            }
            finally
            {
                startupBox.IsEnabled = game.IsEnabled = true;
                close.IsEnabled = tray?.Available == true;
                launcherTray.IsEnabled = available;
                busy = false;
            }
        }

        if (await ShowForm(form, panel, 510, configure: Configure, submit: Submit, splitButtons: true) != FormResult.Primary)
        {
            busy = true;
            try
            {
                await sizeWrite;
                var next = preferences with { InitialSetupCompleted = true };
                await preferencesStore.SaveAsync(next);
                preferences = next;
            }
            catch (Exception e) when (SetupError(e)) { await SettingsError("StorageError"); }
            finally { busy = false; }
        }
    }
}
