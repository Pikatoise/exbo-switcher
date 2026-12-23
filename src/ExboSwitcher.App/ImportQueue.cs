using ExboSwitcher.Core;

namespace ExboSwitcher.App;

internal sealed class ImportQueue
{
    internal sealed class Entry(string path, ImportInspection inspection)
    {
        public string Path { get; } = path;
        public EbxoCard? Card { get; } = inspection.Card;
        public ImportStatus Status { get; } = inspection.Status;
        public string Name { get; set; } = inspection.Card?.Name ?? "";
        public string Root { get; set; } = inspection.EbxoRoot ?? "";
        public bool Checked { get; set; } = true;
        public string? ErrorKey { get; set; }
    }

    private readonly List<Entry> entries = [];
    public IReadOnlyList<Entry> Entries => entries;

    public IEnumerable<string> NewPaths(IEnumerable<string> paths) =>
        paths.Except(entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);

    public Entry Add(string path, ImportInspection inspection)
    {
        var entry = new Entry(path, inspection);
        entries.Add(entry);
        return entry;
    }

    public void Remove(Entry entry) => entries.Remove(entry);
    public void Clear() => entries.Clear();

    public ImportCard[] Validate(IReadOnlyList<Profile> profiles)
    {
        var ids = profiles.Select(p => p.Card.Id).ToHashSet(StringComparer.Ordinal);
        var names = profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected = new List<ImportCard>();
        foreach (var entry in entries)
        {
            string name = entry.Name.Trim();
            entry.ErrorKey = entry.Status != ImportStatus.Valid ? "Import" + entry.Status :
                entry.Card is not { IsValid: true } ? "ImportIncomplete" :
                !ids.Add(entry.Card.Id) ? "DuplicateCard" :
                !InstallationRoot.IsValid(entry.Root) ? "InvalidRoot" :
                name.Length is 0 or > 80 || name.Any(char.IsControl) || names.Contains(name) ? "NameConflict" : null;
            if (entry.ErrorKey != null) entry.Checked = false;
            if (!entry.Checked) continue;
            names.Add(name);
            selected.Add(new ImportCard(name, null, entry.Root, entry.Card!));
        }
        // An unchecked earlier row can conflict with a later selection.
        foreach (var entry in entries)
            if (!entry.Checked && entry.ErrorKey == null && names.Contains(entry.Name.Trim()))
                entry.ErrorKey = "NameConflict";
        return selected.ToArray();
    }
}
