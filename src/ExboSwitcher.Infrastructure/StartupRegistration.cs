using Microsoft.Win32;

namespace ExboSwitcher.Infrastructure;

public sealed class StartupRegistration(string executable, string branch = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    private const string ValueName = "ExboSwitcher";
    private string Command => "\"" + executable + "\"";

    public bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(branch);
            var current = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (current == null) return false;
            if (current is string command && StringComparer.OrdinalIgnoreCase.Equals(command, Command))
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
}
