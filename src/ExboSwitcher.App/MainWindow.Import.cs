using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using ExboSwitcher.Core;
using Microsoft.UI.Xaml;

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
        void Receive(string[] paths) => DispatcherQueue.TryEnqueue(async () => await ShowAddProfile(paths));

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

    private async void UseSelected(object sender, RoutedEventArgs args)
    {
        if (busy || dialogOpen || SelectedProfile is not { } profile) return;
        if (await Confirm(T("ManualShort"), profile.Name + "\n\n" + T("SwitchInfo"), T("OpenLauncher")))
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
                try { launcherSettings(path).SynchronizeTray(new(), (ILauncherControl)launcher); }
                catch (Exception e) when (SetupError(e)) { syncFailed = true; }
            }
            var result = await restart.ApplyCardAsync(preferences.LauncherPath, ConfirmForce,
                async () =>
                {
                    session.PendingManual = null;
                    return await service.ApplyCardAsync(profile, ebxo) == Result.Success;
                }, launchGame: preferences.AutoLaunchGame && !manual && profile.Card.Reusable,
                beforeOpen: SynchronizeLauncher);
            session.Refresh();
            Refresh(profile.Id);
            if (result is not (RestartResult.Opened or RestartResult.Cancelled)) BringForward();
            if (result == RestartResult.RootWriteFailed) await Notice(T("ApplyRoot"), T("RootError"));
            else if (result == RestartResult.Pending) await Notice(T("ApplyRoot"), T("PendingRestart"));
            else if (await HandleRestart(result) == RestartResult.Opened)
            {
                if (manual) session.PendingManual = service.Profiles.Single(p => p.Id == profile.Id);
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
