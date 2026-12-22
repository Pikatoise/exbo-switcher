namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private readonly CatalogViewModel catalog;
    private bool refreshingProfiles;

    private void Refresh(Guid? id)
    {
        var previous = SelectedProfile?.Id;
        refreshingProfiles = true;
        try
        {
            if (!catalog.Refresh(id, previous, RegistryProfileId(), Search.Text, preferences.FavoritesFirst)) return;
            var selected = catalog.Selection;
            if (Profiles.SelectedItem != selected) Profiles.SelectedItem = selected;
            if (selected != null) Profiles.ScrollIntoView(selected);
        }
        finally { refreshingProfiles = false; }
        ShowDetails(previous != SelectedProfile?.Id);
    }
}
