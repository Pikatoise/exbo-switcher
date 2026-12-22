using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly IRegFileImporter importer;
    private static readonly string[] ImportExtensions = [".exrg", ".reg"];
    private bool CanImport => !exiting && !busy && !dialogOpen && AddButton.IsEnabled;

    private void EnableFileDrop()
    {
        static bool Supported(string path) =>
            ImportExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && !Directory.Exists(path);
        void Highlight(bool active) => DropHighlight.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        void Receive(string[] paths) => DispatcherQueue.TryEnqueue(async () => await ImportAsync(paths));

        var target = new FileDropTarget(Supported, () => CanImport, Highlight, Receive);
        target.Attach(this);

        // WinUI owns the client area, while OLE handles the outer window.
        Task<string[]>? pending = null;
        FrameBorder.AllowDrop = true;
        FrameBorder.AddHandler(UIElement.DragEnterEvent, new DragEventHandler((_, args) => DragFiles(args, false)), true);
        FrameBorder.AddHandler(UIElement.DragOverEvent, new DragEventHandler((_, args) => DragFiles(args, false)), true);
        FrameBorder.AddHandler(UIElement.DropEvent, new DragEventHandler((_, args) => DragFiles(args, true)), true);
        FrameBorder.AddHandler(UIElement.DragLeaveEvent, new DragEventHandler((_, _) =>
        {
            pending = null;
            Highlight(false);
        }), true);

        static async Task<string[]> Paths(DataPackageView data)
        {
            var items = await data.GetStorageItemsAsync();
            return items.OfType<StorageFile>().Select(item => item.Path).Where(Supported).ToArray();
        }
        async void DragFiles(DragEventArgs args, bool drop)
        {
            args.Handled = true;
            args.AcceptedOperation = DataPackageOperation.None;
            var deferral = args.GetDeferral();
            try
            {
                if (!CanImport || !args.DataView.Contains(StandardDataFormats.StorageItems)) return;
                var request = pending ??= Paths(args.DataView);
                var paths = await request;
                if (pending != request || !CanImport || paths.Length == 0) return;
                args.AcceptedOperation = DataPackageOperation.Copy;
                if (drop) Receive(paths);
                else Highlight(true);
            }
            catch (Exception e) when (SetupError(e)) { Highlight(false); }
            finally
            {
                if (drop)
                {
                    pending = null;
                    Highlight(false);
                }
                deferral.Complete();
            }
        }
    }

    private async Task<string[]> PickImportPaths()
    {
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
        foreach (var extension in ImportExtensions) picker.FileTypeFilter.Add(extension);
        var files = await picker.PickMultipleFilesAsync();
        return files?.Select(file => file.Path).ToArray() ?? [];
    }

    private async void ImportFiles(object sender, RoutedEventArgs args) => await ImportAsync();

    private async Task ImportAsync(string[]? drop = null)
    {
        if (!CanImport) return;
        MoreButton.Flyout.Hide();
        busy = true;
        ImportCard[] cards;
        string errorKey = drop is null ? "ImportPickerError" : "DropError";
        try
        {
            var paths = drop ?? await PickImportPaths();
            if (paths.Length == 0) return;
            var results = new List<(string File, ImportInspection Inspection)>();
            ImportButton.IsEnabled = false;
            foreach (var path in paths)
            {
                ImportButton.Content = $"{T("Checking")} {results.Count + 1}/{paths.Length}";
                results.Add((Path.GetFileName(path), await importer.InspectAsync(path)));
            }
            errorKey = "ImportPreviewError";
            cards = await Preview(results);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            await Notice(T("Import"), T(errorKey));
            return;
        }
        finally
        {
            ImportButton.Content = T("ImportAction");
            ImportButton.IsEnabled = AddButton.IsEnabled;
            busy = false;
        }
        if (cards.Length == 0) return;
        await Run(() => service.ImportCardsAsync(cards), adding: true);
    }

    private async Task<ImportCard[]> Preview(List<(string File, ImportInspection Inspection)> results)
    {
        var list = new StackPanel { Spacing = 10 };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(list);
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(summary);
        Button? create = null;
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
            if (create != null) create.IsEnabled = valid && cards.Length > 0;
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
                var error = new TextBlock { Text = caption + " — " + T(key), TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetAutomationId(error, key);
                list.Children.Add(error);
                continue;
            }
            caption += "\n" + T(card.Reusable ? "ImportAutoLoginOn" : "ImportAutoLoginOff");
            bool first = seenIds.Add(card.Id);
            var enabled = new CheckBox { Content = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap },
                IsChecked = first, MaxWidth = 350 };
            var name = new TextBox { Text = card.Name, MaxLength = 80, PlaceholderText = T("Name"), IsEnabled = first };
            var path = new TextBox { Text = root, Header = T("ImportRoot"), MaxLength = 1024, IsEnabled = first };
            AutomationProperties.SetAutomationId(name, "ImportName");
            AutomationProperties.SetAutomationId(path, "ImportRoot");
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
        var result = await ShowForm(FormHost(T("Import")), panel, 540, splitButtons: true, configure: (primary, _) =>
        {
            create = primary;
            primary.Content = T("CreateCards");
            Validate();
        });
        return result == FormResult.Primary ? SelectedCards() : [];
    }

    private async void UseSelected(object sender, RoutedEventArgs args)
    {
        if (busy || dialogOpen || SelectedProfile is not { } profile) return;
        if (await Confirm(T("ManualSwitch"), profile.Name + "\n\n" + T("SwitchInfo"), T("OpenLauncher")))
            await ApplyProfile(profile, manual: true);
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
            bool syncFailed = false;
            void SynchronizeLauncher(string path)
            {
                try { new LauncherSettingsService(path).SynchronizeTray(new(), (ILauncherControl)launcher); }
                catch (Exception e) when (SetupError(e)) { syncFailed = true; }
            }
            var result = await restart.ApplyCardAsync(preferences.LauncherPath, ConfirmForce,
                async () =>
                {
                    pendingManual = null;
                    return await service.ApplyCardAsync(profile, ebxo) == Result.Success;
                }, launchGame: preferences.AutoLaunchGame && !manual && profile.Card.Reusable,
                beforeOpen: SynchronizeLauncher);
            registrySnapshot = ebxo.ReadSettings();
            Refresh(profile.Id);
            if (result is not (RestartResult.Opened or RestartResult.Cancelled)) BringForward();
            if (result == RestartResult.RootWriteFailed) await Notice(T("ApplyRoot"), T("RootError"));
            else if (result == RestartResult.Pending) await Notice(T("ApplyRoot"), T("PendingRestart"));
            else if (await HandleRestart(result) == RestartResult.Opened)
            {
                if (manual) pendingManual = service.Profiles.Single(p => p.Id == profile.Id);
                if (syncFailed) await Notice(T("SetupLauncher"), T("SetupUnavailable"));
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
