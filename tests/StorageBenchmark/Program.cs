using System.Diagnostics;
using ExboSwitcher.Core;
using ExboSwitcher.Infrastructure;

foreach (int count in new[] { 4, 100, 1000 })
{
    var directory = Directory.CreateTempSubdirectory("ExboBenchmark-");
    try
    {
        var service = new AccountService(new AccountStore(directory.FullName, new UserProtector()), TimeProvider.System);
        Check(await service.LoadAsync());
        var cards = Enumerable.Range(1, count).Select(i => new ImportCard($"Profile {i}", null,
            @"C:\Demo", new($"Profile {i}", true, $"demo-{i}"))).ToArray();
        Check(await service.ImportCardsAsync(cards));
        var id = service.Profiles[0].Id;
        Console.WriteLine($"{count} profiles, {new FileInfo(Path.Combine(directory.FullName, "profiles.dat")).Length} bytes");
        await Measure("Load", service.LoadAsync);
        var success = Task.FromResult(Result.Success);
        await Measure("List", () => Search(""), 20);
        await Measure("Filter", () => Search(" 1"), 20);
        await Measure("Favorite", () => service.ToggleFavoriteAsync(id));

        Task<Result> Search(string query) => service.Search(query).ToArray().Length > 0
            ? success : throw new InvalidOperationException();
    }
    finally { directory.Delete(recursive: true); }
}

static void Check(Result result)
{
    if (result != Result.Success) throw new InvalidOperationException(result.ToString());
}

static async Task Measure(string name, Func<Task<Result>> action, int repeats = 1)
{
    double[] times = new double[40], bytes = new double[40];
    for (int i = -5; i < times.Length; i++)
    {
        long before = GC.GetTotalAllocatedBytes(true);
        long start = Stopwatch.GetTimestamp();
        for (int j = 0; j < repeats; j++) Check(await action());
        if (i < 0) continue;
        times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeats;
        bytes[i] = (GC.GetTotalAllocatedBytes(true) - before) / (double)repeats;
    }
    Array.Sort(times);
    Array.Sort(bytes);
    Console.WriteLine(FormattableString.Invariant($"{name}: {(times[19]+times[20])/2:F5} / {times[37]:F5} ms, {(bytes[19]+bytes[20])/2:F0} B/op"));
}
