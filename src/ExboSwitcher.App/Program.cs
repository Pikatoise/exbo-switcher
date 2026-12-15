using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.DynamicDependency;
using Microsoft.WindowsAppSDK;

namespace ExboSwitcher.App;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        int result = Connect();
        if (result < 0 && !RuntimeDialog.ShowForm(result)) return result;
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new App();
            });
            return 0;
        }
        finally { Bootstrap.Shutdown(); }
    }

    internal static int Connect()
    {
        ulong minimum = Microsoft.WindowsAppSDK.Runtime.Version.UInt64;
#if SYNTHETIC_DESKTOP
        if (!RuntimeInstaller.SimulatedSuccess && RuntimeInstaller.Scenario != null)
            minimum = 0x0002ffff00000000;
#endif
        try
        {
            return Bootstrap.TryInitialize(Release.MajorMinor, Release.VersionTag,
                new PackageVersion(minimum), Bootstrap.InitializeOptions.None, out int hr) ? 0 : hr;
        }
        catch (Exception ex) { return ex.HResult; }
    }
}
