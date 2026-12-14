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

    public bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(branch);
            var current = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (current == null) return false;
            if (current is string command && (StringComparer.OrdinalIgnoreCase.Equals(command, Command)
                || StringComparer.OrdinalIgnoreCase.Equals(command, LegacyCommand)))
                return true;
            throw new IOException("Startup entry belongs to another installation.");
        }
    }

    public void Set(bool enabled)
    {
        if (Enabled == enabled) return;
        if (enabled)
        {
            if (Command.Length > 260 || !Path.IsPathFullyQualified(executable) || !File.Exists(executable))
                throw new IOException("Invalid executable path.");
            using var key = Registry.CurrentUser.CreateSubKey(branch);
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(branch, writable: true);
            key?.DeleteValue(ValueName, false);
        }
    }

    public void EnableForSetup(Core.SetupChanges changes)
    {
        if (Enabled) return;
        Set(true);
        changes.Record(() =>
        {
            using var key = Registry.CurrentUser.OpenSubKey(branch, writable: true);
            var current = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (current == null) return;
            if (current as string != Command || key!.GetValueKind(ValueName) != RegistryValueKind.String)
                throw new IOException("Startup changed.");
            key.DeleteValue(ValueName);
        });
        if (!Enabled) throw new IOException("Startup verification failed.");
    }
}
