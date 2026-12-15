using System.Collections.ObjectModel;
using ExboSwitcher.Core;

namespace ExboSwitcher.App;

public sealed partial class MainWindow
{
    private bool refreshingProfiles;
    private ObservableCollection<ProfileRow>? visibleRows;
    private ProfileRow[] orderedRows = [];
    private IReadOnlyList<Profile>? renderedCatalog;
    private Guid? renderedActive;
    private bool renderedFavoritesFirst;
    private string renderedQuery = "";

    private void Refresh(Guid? id)
    {
        var previous = Profiles.SelectedItem as ProfileRow;
        var active = RegistryProfileId();
        string query = Search.Text.Trim();
        var catalog = service.Profiles;
        bool sameCatalog = active == renderedActive && preferences.FavoritesFirst == renderedFavoritesFirst &&
            renderedCatalog != null && (ReferenceEquals(renderedCatalog, catalog) || renderedCatalog.SequenceEqual(catalog));
        if (!sameCatalog)
        {
            var existing = orderedRows.ToDictionary(row => row.Value.Id);
            orderedRows = service.Search("", preferences.FavoritesFirst).Select(profile =>
            {
                bool current = profile.Id == active;
                if (existing.TryGetValue(profile.Id, out var row) &&
                    row.Value == profile && current == (profile.Id == renderedActive)) return row;
                return new ProfileRow(profile, current ? T("ActiveProfile") : null);
            }).ToArray();
            renderedActive = active;
            renderedFavoritesFirst = preferences.FavoritesFirst;
        }
        renderedCatalog = catalog;
        bool sameFilter = sameCatalog && StringComparer.OrdinalIgnoreCase.Equals(query, renderedQuery);
        if (sameFilter && previous?.Value.Id == id) return;
        refreshingProfiles = true;
        try
        {
            if (!sameFilter)
            {
                renderedQuery = query;
                var rows = query.Length == 0 ? orderedRows : orderedRows.Where(row => row.Value.MatchesName(query)).ToArray();
                if (sameCatalog && previous?.Value.Id == id && visibleRows != null && visibleRows.SequenceEqual(rows))
                    return;
                if (visibleRows == null || !TryUpdateRows(visibleRows, rows))
                    Profiles.ItemsSource = visibleRows = new ObservableCollection<ProfileRow>(rows);
            }
            var list = visibleRows!;
            var selected = list.FirstOrDefault(row => row.Value.Id == id) ?? list.FirstOrDefault();
            if (Profiles.SelectedItem != selected) Profiles.SelectedItem = selected;
            if (selected != null) Profiles.ScrollIntoView(selected);
        }
        finally { refreshingProfiles = false; }
        ShowDetails(previous?.Value.Id != SelectedProfile?.Id);
    }

    private static bool TryUpdateRows(ObservableCollection<ProfileRow> current, ProfileRow[] next)
    {
        if (Math.Abs(current.Count - next.Length) > 1) return false;
        int first = 0, oldLast = current.Count - 1, newLast = next.Length - 1;
        while (first <= oldLast && first <= newLast && current[first] == next[first]) first++;
        while (oldLast >= first && newLast >= first && current[oldLast] == next[newLast])
        {
            oldLast--;
            newLast--;
        }
        if (oldLast <= first && newLast <= first)
        {
            if (oldLast < first && newLast == first) current.Insert(first, next[first]);
            else if (oldLast == first && newLast < first) current.RemoveAt(first);
            else if (oldLast == first) current[first] = next[first];
            return true;
        }

        // A rename or favorite toggle can move one row while all intervening rows stay in order.
        if (oldLast != newLast) return false;
        bool down = current[first].Value.Id == next[newLast].Value.Id;
        int from = down ? first : oldLast, to = down ? newLast : first;
        if (current[from].Value.Id != next[to].Value.Id) return false;
        for (int i = first; i < oldLast; i++)
        {
            if (current[down ? i + 1 : i] != next[down ? i : i + 1]) return false;
        }
        current.RemoveAt(from);
        current.Insert(to, next[to]);
        return true;
    }
}
