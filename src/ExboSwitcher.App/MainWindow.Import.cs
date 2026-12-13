using ExboSwitcher.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly IRegFileImporter importer;
    private readonly SwitchAccountService switcher;
    private readonly ISessionOperations sessions;

    private async void ImportFiles(object sender, RoutedEventArgs args)
    {
        MoreButton.Flyout.Hide();
        if (busy || dialogOpen || !AddButton.IsEnabled) return;
        busy = true;
        ImportCard[] cards;
        try
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
            picker.FileTypeFilter.Add(".reg");
            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0) return;
            var results = new List<(string File, ImportInspection Inspection)>();
            ImportButton.IsEnabled = false;
            foreach (var file in files)
            {
                ImportButton.Content = $"{T("Checking")} {results.Count + 1}/{files.Count}";
                results.Add((Path.GetFileName(file.Path), await importer.InspectAsync(file.Path)));
            }
            cards = await Preview(results);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            await Notice("Import", T("ImportUnreadable"));
            return;
        }
        finally
        {
            ImportButton.Content = T("Import");
            ImportButton.IsEnabled = AddButton.IsEnabled;
            busy = false;
        }
        if (cards.Length == 0) return;
        Result? saved = null;
        await Run(async () =>
        {
            var result = await service.ImportCardsAsync(cards);
            saved = result;
            return result;
        }, adding: true);
        if (saved == Result.Success)
            await Notice("Import", $"{T("Imported")} {cards.Length}");
    }

    private Task<ContentDialogResult> Notice(string title, string text) =>
        ShowDialog(new ContentDialog { XamlRoot = Root.XamlRoot, Title = T(title),
            Content = text, CloseButtonText = T("Close") });

    private async Task<ImportCard[]> Preview(List<(string File, ImportInspection Inspection)> results)
    {
        var list = new StackPanel { Spacing = 10 };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = T("ImportInfo"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new ScrollViewer { MaxHeight = Math.Clamp(Root.ActualHeight - 320, 90, 340), Content = list });
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(summary);
        var dialog = Dialog(T("Import"), panel, T("CreateCards"));
        var fields = new List<(CheckBox Enabled, TextBox Name, string Login, TextBlock Warning)>();
        var stored = service.Profiles.Select(p => p.Login).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var firstFiles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        ImportCard[] SelectedCards() => fields.Where(f => f.Enabled.IsChecked == true)
            .Select(f => new ImportCard(f.Name.Text.Trim(), f.Login)).ToArray();

        void Validate()
        {
            var cards = SelectedCards();
            var existing = service.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var repeats = cards.GroupBy(c => c.Login!, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
                field.Warning.Visibility = field.Enabled.IsChecked == true && repeats.Contains(field.Login)
                    ? Visibility.Visible : Visibility.Collapsed;
            bool valid = cards.All(c => c.Name.Length > 0 && existing.Add(c.Name));
            dialog.IsPrimaryButtonEnabled = valid && cards.Length > 0 && repeats.Count == 0;
            summary.Text = repeats.Count > 0 ? T("ImportRepeatedLogin") :
                valid ? $"{T("Selected")} {cards.Length} / {results.Count}" : T("NameConflict");
        }
        for (int index = 0; index < results.Count; index++)
        {
            var row = results[index];
            string caption = $"{index + 1}. {row.File}";
            if (row.Inspection.Login is not { } login || stored.Contains(login))
            {
                string key = row.Inspection.Status == ImportStatus.Valid ? "DuplicateLogin" : "Import" + row.Inspection.Status;
                list.Children.Add(new TextBlock { Text = caption + " — " + T(key),
                    TextWrapping = TextWrapping.Wrap });
                continue;
            }
            bool first = firstFiles.TryAdd(login, index + 1);
            var enabled = new CheckBox { Content = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap },
                IsChecked = first, MaxWidth = 350 };
            var name = new TextBox { MaxLength = 80, PlaceholderText = T("Name"), IsEnabled = first };
            var warning = new TextBlock { Text = T("ImportRepeatedLogin"), TextWrapping = TextWrapping.Wrap };
            fields.Add((enabled, name, login, warning));
            list.Children.Add(enabled);
            if (!first) list.Children.Add(new TextBlock { Text = $"{T("ImportSameLogin")} {firstFiles[login]}",
                TextWrapping = TextWrapping.Wrap });
            list.Children.Add(warning);
            list.Children.Add(name);
            enabled.Click += (_, _) =>
            {
                name.IsEnabled = enabled.IsChecked == true;
                Validate();
            };
            name.TextChanged += (_, _) => Validate();
        }
        Validate();
        return await ShowDialog(dialog) == ContentDialogResult.Primary ? SelectedCards() : [];
    }

    private async void UseSelected(object sender, RoutedEventArgs args)
    {
        if (Active is { } profile) await UseProfile(profile);
    }

    private async Task UseProfile(Profile profile, bool restartLauncher = false)
    {
        if (busy || dialogOpen || !AddButton.IsEnabled) return;
        busy = true;
        SwitchButton.IsEnabled = false;
        SwitchOutcome outcome;
        try
        {
            var start = Dialog(T(restartLauncher ? "SignIn" : "ManualSwitch"),
                profile.Name + "\n\n" + T(restartLauncher ? "ApplyInfo" : "SwitchInfo"),
                T(restartLauncher ? "ContinueSignIn" : "OpenLauncher"));
            if (await ShowDialog(start) != ContentDialogResult.Primary) return;

            async Task<bool> Confirm(Profile target, LauncherResult? result)
            {
                string message = target.Name + "\n\n" + T("ConfirmUse");
                if (result == LauncherResult.AlreadyRunning) message += "\n\n" + T("LauncherRunning");
                var dialog = Dialog(T("ManualSwitch"), message, T("SignedIn"));
                return await ShowDialog(dialog) == ContentDialogResult.Primary;
            }

            async Task<bool> RetryOpen()
            {
                BringForward();
                var prompt = Dialog(T("SignIn"), T("RetryOpenInfo"), T("OpenLauncher"));
                return await ShowDialog(prompt) == ContentDialogResult.Primary;
            }

            outcome = restartLauncher
                ? await sessions.ApplyAsync(profile.Id, preferences.LauncherPath, ConfirmForce, RetryOpen,
                    target => Confirm(target, null))
                : await switcher.SwitchAsync(profile.Id, preferences.LauncherPath, (target, result) => Confirm(target, result));
            if (outcome.Restart is { } failure) await HandleRestart(failure);
        }
        finally
        {
            busy = false;
            SwitchButton.IsEnabled = true;
        }
        switch (outcome.Status)
        {
            case SwitchStatus.Confirmed:
                Refresh(profile.Id);
                Notify("UseRecorded");
                break;
            case SwitchStatus.LauncherUnavailable:
                var key = outcome.Launcher == LauncherResult.Missing ? "LauncherMissing" : "LauncherError";
                var error = Dialog(T("ManualSwitch"), T(key), T("Settings"));
                if (await ShowDialog(error) == ContentDialogResult.Primary) await ShowPreferences();
                break;
            case SwitchStatus.MissingProfile:
            case SwitchStatus.SaveFailed:
                await Notice("ManualSwitch", T("UseFailed"));
                await Run(service.LoadAsync, loading: true);
                break;
        }
    }
}
