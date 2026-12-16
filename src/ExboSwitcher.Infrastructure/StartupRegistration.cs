using Microsoft.Win32;

namespace ExboSwitcher.Infrastructure;

public sealed class StartupRegistration(string executable, string branch = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    private const string ValueName = "ExboSwitcher";
    public const string TrayArgument = "--tray";
    private string LegacyCommand => "\"" + executable + "\"";
    private string Command => LegacyCommand + " " + TrayArgument;

    public void UpgradeExistingEntry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(branch);
        if (key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string value ||
            !StringComparer.OrdinalIgnoreCase.Equals(value, LegacyCommand) || Command.Length > 260) return;
        using var writable = Registry.CurrentUser.OpenSubKey(branch, writable: true);
        if (writable?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string == value)
            writable.SetValue(ValueName, Command, RegistryValueKind.String);
    }

    private string ApprovalBranch => branch == @"Software\Microsoft\Windows\CurrentVersion\Run"
        ? @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
        : branch + ".Approved";

    private sealed record Entry(object Value, RegistryValueKind Kind);

    private static Entry? Read(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        var value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value == null ? null : new(value, key!.GetValueKind(ValueName));
    }

    public bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(branch);
            return key?.GetValueNames().Contains(ValueName, StringComparer.OrdinalIgnoreCase) == true;
        }
    }

    private static void Write(string path, Entry? entry)
    {
        if (entry == null)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
            key?.DeleteValue(ValueName, false);
        }
        else
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue(ValueName, entry.Value, entry.Kind);
        }
    }

    private static void Replace(string path, Entry? next, Core.SetupChanges changes)
    {
        var previous = Read(path);
        if (previous == next) return;
        Write(path, next);
        changes.Record(() =>
        {
            if (Read(path) != next) throw new IOException("Startup changed.");
            Write(path, previous);
        });
        if (Read(path) != next) throw new IOException("Startup verification failed.");
    }

    public void Set(bool enabled, Core.SetupChanges changes)
    {
        if (enabled && (Command.Length > 260 || !Path.IsPathFullyQualified(executable) || !File.Exists(executable)))
            throw new IOException("Invalid executable path.");
        Replace(branch, enabled ? new Entry(Command, RegistryValueKind.String) : null, changes);
        Replace(ApprovalBranch, null, changes);
    }

    public void EnableForSetup(Core.SetupChanges changes) => Set(true, changes);
}
