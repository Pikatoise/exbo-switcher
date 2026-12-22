using ExboSwitcher.Core;

namespace ExboSwitcher.App;

internal sealed class ProfileEditorViewModel(AccountService accounts, Profile? original, string root, EbxoCard card)
{
    internal string Name { get; set; } = card.Name;
    internal string Note { get; set; } = original?.Note ?? "";
    internal bool Reusable { get; set; } = card.Reusable;
    internal ProfileColor Color { get; set; } = original?.Color ?? ProfileColor.Blue;
    internal bool IsNew => original == null;
    internal bool HasChanges => original == null || Name.Trim() != original.Name ||
        Note.Trim() != original.Note || Color != original.Color;

    internal Task<Result> SaveAsync() => original == null
        ? accounts.AddAsync(root, card with { Reusable = Reusable }, Note, Color)
        : accounts.EditAsync(original.Id, Name, Note, Color);
}
