using ExboSwitcher.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly IRegFileExporter exporter;

    private async void ExportSelected(object sender, RoutedEventArgs args)
    {
        if (busy || dialogOpen || SelectedProfile is not { } profile) return;
        var title = T("ExportTitle");
        var confirm = Dialog(title, profile.Name + "\n\n" + T("ExportWarning"), T("ExportContinue"));
        if (await ShowDialog(confirm) != ContentDialogResult.Primary) return;

        busy = true;
        try
        {
            var picker = new FileSavePicker(AppWindow.Id)
            {
                SuggestedFileName = ExportName(profile.Name),
                DefaultFileExtension = ".exrg"
            };
            picker.FileTypeChoices.Add(T("ExportType"), new List<string> { ".exrg" });
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await exporter.ExportAsync(file.Path, profile.EbxoRoot, profile.Card);
            await Notice(title, T("ExportSuccess"));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or System.Security.SecurityException
            or System.Security.Cryptography.CryptographicException or System.Runtime.InteropServices.COMException)
        {
            await Notice(title, T("ExportError"));
        }
        finally { busy = false; }
    }

    private static string ExportName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.TrimEnd(' ', '.');
        if (name.Length == 0) name = "EXBO";
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
            stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3]))
            name = "_" + name;
        return name + ".exrg";
    }
}
