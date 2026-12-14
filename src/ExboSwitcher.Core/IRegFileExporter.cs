namespace ExboSwitcher.Core;

public interface IRegFileExporter
{
    Task ExportAsync(string path, string root, EbxoCard card);
}
