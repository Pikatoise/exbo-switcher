using System.Collections.ObjectModel;
using ExboSwitcher.Core;

namespace ExboSwitcher.App;

internal sealed class CatalogViewModel(AccountService service, string activeLabel) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    internal ObservableCollection<ProfileRow>? Rows
    {
        get => visibleRows;
        private set => SetProperty(ref visibleRows, value);
    }

    internal ProfileRow? Selection { get; private set; }
    private ObservableCollection<ProfileRow>? visibleRows;
    private ProfileRow[] orderedRows = [];
    private IReadOnlyList<Profile>? renderedCatalog;
    private Guid? renderedActive;
    private bool renderedFavoritesFirst;
    private string renderedQuery = "";

    internal void Clear()
    {
        Selection = null;
        orderedRows = [];
        renderedCatalog = null;
        Rows = null;
    }

    internal bool Refresh(Guid? id, Guid? previous, Guid? active, string query, bool favoritesFirst)
    {
        query = query.Trim();
        var catalog = service.Profiles;
        bool sameCatalog = active == renderedActive && favoritesFirst == renderedFavoritesFirst &&
            renderedCatalog != null && (ReferenceEquals(renderedCatalog, catalog) || renderedCatalog.SequenceEqual(catalog));
        if (!sameCatalog)
        {
            var existing = orderedRows.ToDictionary(row => row.Value.Id);
            orderedRows = service.Search("", favoritesFirst).Select(profile =>
            {
                bool current = profile.Id == active;
                if (existing.TryGetValue(profile.Id, out var row) &&
                    row.Value == profile && current == (profile.Id == renderedActive)) return row;
                return new ProfileRow(profile, current ? activeLabel : null);
            }).ToArray();
            renderedActive = active;
            renderedFavoritesFirst = favoritesFirst;
        }
        renderedCatalog = catalog;
        bool sameFilter = sameCatalog && StringComparer.OrdinalIgnoreCase.Equals(query, renderedQuery);
        if (sameFilter && previous == id) return false;
        if (!sameFilter)
        {
            renderedQuery = query;
            var rows = query.Length == 0 ? orderedRows : orderedRows.Where(row => row.Value.MatchesName(query)).ToArray();
            if (sameCatalog && previous == id && visibleRows != null && visibleRows.SequenceEqual(rows))
                return false;
            if (visibleRows == null || !TryUpdateRows(visibleRows, rows))
                Rows = new ObservableCollection<ProfileRow>(rows);
        }
        var list = visibleRows!;
        Selection = list.FirstOrDefault(row => row.Value.Id == id) ?? list.FirstOrDefault();
        return true;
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
