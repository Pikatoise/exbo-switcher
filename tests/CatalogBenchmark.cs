using System.Diagnostics;
using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace ExboSwitcher.App;

internal sealed class CountingStore(IAccountStore inner) : IAccountStore
{
    internal static int Loads;
    public Task<Catalog> LoadAsync()
    {
        Loads++;
        return inner.LoadAsync();
    }
    public Task SaveAsync(Guid expectedRevision, Catalog next) => inner.SaveAsync(expectedRevision, next);
    public Task<Catalog> RestoreBackupAsync() => inner.RestoreBackupAsync();
}

public sealed partial class MainWindow
{
    private async Task BenchmarkCatalog()
    {
        if (!Guid.TryParse(Environment.GetEnvironmentVariable("EXBO_DEMO_SESSION"), out var session)) return;
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ExboSwitcher", "Demo", session.ToString("N"));
        var report = new List<string> { "Count,Action,Loads,Rebinds,Milliseconds" };
        int rebinds = 0;
        var token = Profiles.RegisterPropertyChangedCallback(ItemsControl.ItemsSourceProperty, (_, _) => rebinds++);
        async Task Settle()
        {
            do
            {
                var done = new TaskCompletionSource();
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => done.SetResult());
                await done.Task;
            } while (busy || checkingOpen);
            Root.UpdateLayout();
        }
        async Task Measure(string action, Func<Task> work)
        {
            int start = CountingStore.Loads, binds = rebinds;
            var clock = Stopwatch.StartNew();
            await work();
            await Settle();
            var ms = clock.Elapsed.TotalMilliseconds;
            report.Add(FormattableString.Invariant($"{service.Profiles.Count},{action},{CountingStore.Loads-start},{rebinds-binds},{ms:F3}"));
        }
        try
        {
            int count = int.Parse(Environment.GetEnvironmentVariable("EXBO_BENCH_COUNT")!);
            if (count is not (4 or 100 or 1000) || service.Profiles.Count != 4) throw new InvalidOperationException();
            var extra = Enumerable.Range(5, count - 4).Select(i => new ImportCard($"Profile {i}", null,
                @"C:\Demo\Bench", new($"Profile {i}", true, $"bench-{i}"))).ToArray();
            if (extra.Length > 0 && !await Run(() => service.ImportCardsAsync(extra))) throw new InvalidOperationException();
            var active = service.Profiles[0];
            if (!ebxo.TryWriteCard(active.EbxoRoot, active.Card)) throw new InvalidOperationException();
            await CheckOpening();
            await Settle();
            for (int i = 0; i < 12; i++)
            {
                await Measure("Open", CheckOpening);
                await Measure("Filter", () => { Search.Text = active.Name[..1]; return Task.CompletedTask; });
                await Measure("Refine", () => { Search.Text = active.Name[..2]; return Task.CompletedTask; });
                await Measure("ClearOnOpen", CheckOpening);
                if (SelectedProfile?.Id != active.Id || Search.Text != "") throw new InvalidOperationException("Selection");
                await Measure("Favorite", () => Run(() => service.ToggleFavoriteAsync(active.Id)));
                if (SelectedProfile?.Id != active.Id) throw new InvalidOperationException("Favorite selection");
                VerifyList();
            }
            int before = CountingStore.Loads;
            await Measure("ActivationBurst", () =>
            {
                QueueReload(opening: false);
                QueueReload(opening: true);
                QueueReload(opening: false);
                return Task.CompletedTask;
            });
            if (CountingStore.Loads != before + 1) throw new InvalidOperationException("Redundant activation loads");
            var other = service.Profiles[1];
            if (!ebxo.TryWriteCard(other.EbxoRoot, other.Card)) throw new InvalidOperationException();
            await CheckOpening();
            if (SelectedProfile?.Id != other.Id) throw new InvalidOperationException("Active selection");
            VerifyList();
            if (!ebxo.TryWriteCard(active.EbxoRoot, active.Card)) throw new InvalidOperationException();
            await CheckOpening();
            var writer = new AccountService(new AccountStore(directory, new UserProtector()), TimeProvider.System);
            if (await writer.LoadAsync() != Result.Success ||
                await writer.EditAsync(active.Id, active.Name, "External edit", active.Color) != Result.Success)
                throw new InvalidOperationException("External write");
            await Measure("External", CheckOpening);
            if (SelectedProfile?.Note != "External edit" || Note.Text != "External edit")
                throw new InvalidOperationException("External refresh");
            VerifyList();
            var added = new EbxoCard("Bench extra", false, "bench-extra");
            if (!await Run(() => service.AddAsync(active.EbxoRoot, added, "", active.Color), adding: true) ||
                SelectedProfile is not { } created || created.Card != added)
                throw new InvalidOperationException("Insert selection");
            VerifyList();
            if (!await Run(() => service.EditAsync(created.Id, "ZZ renamed", "", active.Color)) ||
                SelectedProfile?.Id != created.Id) throw new InvalidOperationException("Rename selection");
            VerifyList();
            if (!await Run(() => service.DeleteAsync(created.Id)) || SelectedProfile?.Id != active.Id)
                throw new InvalidOperationException("Delete selection");
            VerifyList();
            Search.Text = "no-demo-profile-matches";
            await Settle();
            if (Profiles.Items.Count != 0 || SelectedProfile != null) throw new InvalidOperationException("Empty filter");
            Search.Text = "  " + active.Name.ToUpperInvariant() + "  ";
            await Settle();
            VerifyList();
        }
        catch (Exception e) { report.Add("ERROR " + e); }
        finally
        {
            Profiles.UnregisterPropertyChangedCallback(ItemsControl.ItemsSourceProperty, token);
            File.WriteAllLines(Path.Combine(directory, "benchmark.csv"), report);
            Shutdown();
        }
    }

    private void VerifyList()
    {
        var rows = Profiles.Items.Cast<ProfileRow>().ToArray();
        if (!rows.Select(row => row.Value).SequenceEqual(service.Search(Search.Text, preferences.FavoritesFirst)) ||
            rows.Single(row => row.ActiveLabel.Length != 0).Value.Id != RegistryProfileId())
            throw new InvalidOperationException("Order, content or active marker");
    }
}
