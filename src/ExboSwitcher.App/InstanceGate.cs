namespace ExboSwitcher.App;

internal sealed class InstanceGate : IDisposable
{
    private readonly EventWaitHandle signal;
    private readonly RegisteredWaitHandle? listener;

    public InstanceGate(Action activate)
    {
#if SYNTHETIC_DESKTOP
        const string name = "ExboSwitcher.Demo.Activate.v1";
#else
        const string name = "ExboSwitcher.Activate.v1";
#endif
        signal = new EventWaitHandle(false, EventResetMode.AutoReset, name,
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
