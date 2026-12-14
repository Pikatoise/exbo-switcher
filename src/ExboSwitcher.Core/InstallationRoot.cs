namespace ExboSwitcher.Core;

public static class InstallationRoot
{
    public static bool IsValid(string? value) =>
        value is { Length: >= 3 and <= 1024 } && char.IsAsciiLetter(value[0]) &&
        value[1] == ':' && value[2] == '\\' && !value.Any(char.IsControl) &&
        !value.AsSpan(3).ContainsAny("<>:\"|?*/") &&
        value[3..].Split('\\').All(part => !part.EndsWith('.') && !part.EndsWith(' '));
}

public sealed record EbxoCard(string Name, bool Reusable, string Id)
{
    public override string ToString() => nameof(EbxoCard);

    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 80 && !Name.Any(char.IsControl)
        && !string.IsNullOrWhiteSpace(Id) && Id.Length <= 1024 && !Id.Any(char.IsControl);

    public static EbxoCard? Parse(string? name, string? auto, string? id)
    {
        if (name == null || id == null) return null;
        if (!bool.TryParse(auto, out bool reusable))
        {
            if (auto is not ("0" or "1")) return null;
            reusable = auto == "1";
        }
        var card = new EbxoCard(name.Trim(), reusable, id);
        return card.IsValid ? card : null;
    }
}

public interface IEbxoCardSettings
{
    bool TryWriteCard(string root, EbxoCard card);
}
