namespace ExboSwitcher.Core;

public enum ImportStatus
{
    Valid, Unreadable, TooLarge, Encoding, Header, Section, Parameter, Duplicate, Format, Incomplete,
    DamagedExport, UnsupportedVersion
}

public readonly record struct ImportInspection(ImportStatus Status, string? EbxoRoot = null, EbxoCard? Card = null)
{
    public override string ToString() => Status.ToString();
}

public readonly record struct ImportCard(string Name, string? Login, string EbxoRoot, EbxoCard Card)
{
    public override string ToString() => nameof(ImportCard);
}

public interface IRegFileImporter
{
    Task<ImportInspection> InspectAsync(string path);
}
