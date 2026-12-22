using Microsoft.UI.Dispatching;

namespace ExboSwitcher.App;

internal sealed class OpeningCoordinator(DispatcherQueue queue, Func<bool, Task> reload)
{
    private bool queued;
    private bool openingRequested;
    internal bool Checking { get; private set; }

    // Restore, activation and the instance gate can all signal the same opening.
    internal void Request(bool opening)
    {
        openingRequested |= opening;
        if (queued) return;
        queued = queue.TryEnqueue(DispatcherQueuePriority.Low, async () =>
        {
            bool check = openingRequested;
            queued = openingRequested = false;
            if (!Checking) await reload(check);
        });
    }

    internal async Task CheckAsync(Func<Task> check)
    {
        if (Checking) return;
        Checking = true;
        try { await check(); }
        finally { Checking = false; }
    }
}
