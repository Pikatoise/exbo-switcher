namespace ExboSwitcher.Core;

public enum ImportStatus { Valid, Unreadable, TooLarge, Encoding, Header, Section, Parameter, Duplicate, Format, Incomplete }

public readonly record struct ImportInspection(ImportStatus Status, string? Login = null)
{
    public override string ToString() => Status.ToString();
}

public readonly record struct ImportCard(string Name, string? Login)
{
    public override string ToString() => nameof(ImportCard);
}

public interface IRegFileImporter
{
    Task<ImportInspection> InspectAsync(string path);
}
