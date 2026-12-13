namespace ExboSwitcher.App;

internal sealed class InstanceGate : IDisposable
{
    private readonly EventWaitHandle signal;
    private readonly RegisteredWaitHandle? listener;

    public InstanceGate(Action activate)
    {
        signal = new EventWaitHandle(false, EventResetMode.AutoReset, "ExboSwitcher.Activate.v1",
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = true }, out bool primary);
        if (primary)
            listener = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => activate(), null, Timeout.Infinite, false);
        else
            signal.Set();
    }

    public bool Primary => listener != null;

    public void Dispose()
    {
        listener?.Unregister(null);
        signal.Dispose();
    }
}
