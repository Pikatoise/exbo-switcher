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

    private async Task<SetupOption> ShowInitialSetup(string? selectedPath, bool automatic)
    {
        var control = (ILauncherControl)launcher;
        string? path = null;
        LauncherSettingsService? settings = null;
        var available = SetupOption.None;
        try
        {
            path = control.Locate(selectedPath);
            if (path != null)
            {
                settings = new(path);
                available = settings.Inspect().Available;
            }
        }
        catch (Exception e) when (SetupError(e)) { }
        if (tray?.Available == true) available |= SetupOption.CloseToTray;
        try
        {
            _ = startup.Enabled;
            available |= SetupOption.Startup;
        }
        catch (Exception e) when (SetupError(e)) { }

        var form = new Window { Title = T("InitialSetup") };
        var panel = new StackPanel { Spacing = 4 };
        var choices = new Dictionary<SetupOption, CheckBox>();
        TextBlock Label(string key) => new() { Text = T(key), TextWrapping = TextWrapping.Wrap };
        void Group(string key)
        {
            var title = Label(key);
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            title.Margin = new Thickness(0, 10, 0, 2);
            panel.Children.Add(title);
        }
        void Option(SetupOption option, string key)
        {
            var box = new CheckBox { Content = Label(key), IsEnabled = available.HasFlag(option),
                IsChecked = available.HasFlag(option), HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(box, T(key));
            AutomationProperties.SetAutomationId(box, "Setup" + option);
            choices.Add(option, box);
            panel.Children.Add(box);
        }
        panel.Children.Add(Label("SetupIntro"));
        Group("SetupSwitcher");
        Option(SetupOption.Startup, "Startup");
        Option(SetupOption.CloseToTray, "CloseToTray");
        if (!available.HasFlag(SetupOption.Startup)) panel.Children.Add(Label("StartupUnavailable"));
        if (!available.HasFlag(SetupOption.CloseToTray)) panel.Children.Add(Label("TrayFailure"));
        Group("SetupLauncher");
        Option(SetupOption.ExitOnGameStart, "SetupExitGame");
        Option(SetupOption.DisableTray, "SetupDisableTray");
        if (!available.HasFlag(SetupOption.Launcher))
            panel.Children.Add(Label(path == null ? "SetupMissing" : "SetupUnavailable"));

        async Task<bool> Prompt(string message, string? action)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = panel.XamlRoot, Title = form.Title, Content = T(message),
                PrimaryButtonText = action == null ? "" : T(action),
                CloseButtonText = action == null ? T("Close") : T("Cancel"),
                DefaultButton = ContentDialogButton.Close
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        SetupOption Selected() => choices.Where(pair => pair.Value.IsChecked == true)
            .Aggregate(SetupOption.None, (mask, pair) => mask | pair.Key);
        void Configure(Button apply, Button cancel)
        {
            apply.Content = T("SetupApply");
            cancel.Content = T(automatic ? "SetupSkip" : "Cancel");
            void Update(object? sender, RoutedEventArgs e) => apply.IsEnabled = Selected() != 0;
            foreach (var box in choices.Values)
            {
                box.Checked += Update;
                box.Unchecked += Update;
            }
            apply.IsEnabled = Selected() != 0;
        }

        SetupOption applied = 0;
        async Task<bool> Submit()
        {
            var selected = Selected();
            var external = selected & SetupOption.Launcher;
            busy = true;
            try
            {
                foreach (var box in choices.Values) box.IsEnabled = false;
                await sizeWrite;
                var changes = new SetupChanges();
                bool update = external != 0 && settings!.Inspect().Changes(external) != 0;
                if (update && !await InitialSetup.PrepareAsync(control, path!,
                    () => Prompt("SetupConfirmClose", "SetupCloseApply"),
                    () => Prompt("SetupExitManually", "SetupRetry"))) return false;

                var next = preferences with { InitialSetupCompleted = true,
                    CloseToTray = preferences.CloseToTray || selected.HasFlag(SetupOption.CloseToTray) };
                await changes.ExecuteAsync(async () =>
                {
                    if (update) settings!.Apply(external, changes, control);
                    if (selected.HasFlag(SetupOption.Startup)) startup.EnableForSetup(changes);
                    if (next != preferences) await preferencesStore.SaveAsync(next);
                    preferences = next;
                });
                applied = selected;
                return true;
            }
            catch (Exception e) when (SetupError(e))
            {
                await Prompt(e is SetupRollbackException ? "SetupRollbackError" : "SetupFailed", null);
                return false;
            }
            finally
            {
                foreach (var pair in choices) pair.Value.IsEnabled = available.HasFlag(pair.Key);
                busy = false;
            }
        }

        if (!await ShowForm(form, panel, 440, configure: Configure, submit: Submit) && automatic)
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
        return applied;
    }
}
