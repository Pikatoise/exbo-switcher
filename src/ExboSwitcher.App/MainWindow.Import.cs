using ExboSwitcher.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly IRegFileImporter importer;

    private async void ImportFiles(object sender, RoutedEventArgs args)
    {
        MoreButton.Flyout.Hide();
        if (busy || dialogOpen || !AddButton.IsEnabled) return;
        busy = true;
        ImportCard[] cards;
        try
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
            picker.FileTypeFilter.Add(".exrg");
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
            await Notice(T("Import"), T("ImportUnreadable"));
            return;
        }
        finally
        {
            ImportButton.Content = T("Import");
            ImportButton.IsEnabled = AddButton.IsEnabled;
            busy = false;
        }
        if (cards.Length == 0) return;
        await Run(() => service.ImportCardsAsync(cards), adding: true);
    }

    private Task<ContentDialogResult> Notice(string title, string text) =>
        ShowDialog(new ContentDialog { XamlRoot = Root.XamlRoot, Title = title,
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
        var fields = new List<(CheckBox Enabled, TextBox Name, TextBox Root, EbxoCard Card)>();
        var storedIds = service.Profiles.Select(p => p.Card.Id).ToHashSet(StringComparer.Ordinal);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        ImportCard[] SelectedCards() => fields.Where(f => f.Enabled.IsChecked == true)
            .Select(f => new ImportCard(f.Name.Text.Trim(), null, f.Root.Text, f.Card)).ToArray();

        void Validate()
        {
            var cards = SelectedCards();
            var existing = service.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            bool repeatedId = cards.Any(c => !ids.Add(c.Card.Id));
            bool invalidRoot = cards.Any(c => !InstallationRoot.IsValid(c.EbxoRoot));
            bool valid = !repeatedId && !invalidRoot && cards.All(c => c.Name.Length > 0 && existing.Add(c.Name));
            dialog.IsPrimaryButtonEnabled = valid && cards.Length > 0;
            summary.Text = repeatedId ? T("DuplicateCard") :
                invalidRoot ? T("InvalidRoot") :
                valid ? $"{T("Selected")} {cards.Length} / {results.Count}" : T("NameConflict");
        }
        for (int index = 0; index < results.Count; index++)
        {
            var row = results[index];
            string caption = $"{index + 1}. {row.File}";
            if (row.Inspection is not { Status: ImportStatus.Valid, Card: { } card, EbxoRoot: { } root } ||
                storedIds.Contains(card.Id))
            {
                string key = row.Inspection.Status == ImportStatus.Valid ? "DuplicateCard" : "Import" + row.Inspection.Status;
                list.Children.Add(new TextBlock { Text = caption + " — " + T(key), TextWrapping = TextWrapping.Wrap });
                continue;
            }
            caption += "\n" + T(card.Reusable ? "Reusable" : "SingleUse");
            bool first = seenIds.Add(card.Id);
            var enabled = new CheckBox { Content = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap },
                IsChecked = first, MaxWidth = 350 };
            var name = new TextBox { Text = card.Name, MaxLength = 80, PlaceholderText = T("Name"), IsEnabled = first };
            var path = new TextBox { Text = root, Header = T("ImportRoot"), MaxLength = 1024, IsEnabled = first };
            fields.Add((enabled, name, path, card));
            list.Children.Add(enabled);
            list.Children.Add(name);
            list.Children.Add(path);
            enabled.Click += (_, _) =>
            {
                name.IsEnabled = path.IsEnabled = enabled.IsChecked == true;
                Validate();
            };
            name.TextChanged += (_, _) => Validate();
            path.TextChanged += (_, _) => Validate();
        }
        Validate();
        return await ShowDialog(dialog) == ContentDialogResult.Primary ? SelectedCards() : [];
    }

    private async void UseSelected(object sender, RoutedEventArgs args)
    {
        if (busy || dialogOpen || SelectedProfile is not { } profile) return;
        var start = Dialog(T("ManualSwitch"), profile.Name + "\n\n" + T("SwitchInfo"), T("OpenLauncher"));
        if (await ShowDialog(start) == ContentDialogResult.Primary) await ApplyProfile(profile, manual: true);
    }

    private async void ApplySelected(object sender, RoutedEventArgs args)
    {
        if (SelectedProfile is { } profile) await ApplyProfile(profile);
    }

    private async Task ApplyProfile(Profile profile, bool manual = false)
    {
        if (busy || dialogOpen || !AddButton.IsEnabled) return;
        busy = true;
        SwitchButton.IsEnabled = false;
        try
        {
            var result = await restart.ApplyCardAsync(preferences.LauncherPath, ConfirmForce,
                async () =>
                {
                    pendingManual = null;
                    return await service.ApplyCardAsync(profile, ebxo) == Result.Success;
                });
            registrySnapshot = ebxo.ReadSettings();
            Refresh(profile.Id);
            if (result == RestartResult.RootWriteFailed) await Notice(T("ApplyRoot"), T("RootError"));
            else if (result == RestartResult.Pending) await Notice(T("ApplyRoot"), T("PendingRestart"));
            else if (await HandleRestart(result) == RestartResult.Opened)
            {
                if (manual) pendingManual = service.Profiles.Single(p => p.Id == profile.Id);
                if (tray?.Available == true) AppWindow.Hide();
            }
        }
        finally
        {
            busy = false;
            SwitchButton.IsEnabled = true;
        }
    }
}
