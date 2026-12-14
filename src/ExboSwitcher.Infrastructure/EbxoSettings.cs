using ExboSwitcher.Core;
using Microsoft.Win32;

namespace ExboSwitcher.Infrastructure;

public sealed class EbxoSettings : IEbxoCardSettings
{
    private readonly RegistryKey hive;
    public EbxoSettings() : this(Registry.CurrentUser) { }
    public EbxoSettings(RegistryKey hive) => this.hive = hive;

    private static readonly string[] Fields = ["EXBO_LOG", "EXBO_AUTO", "EXBO_ESS"];

    private static object? Raw(RegistryKey key, string name) =>
        key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

    public (string Root, EbxoCard Card)? ReadSettings()
    {
        try
        {
            using var key = hive.OpenSubKey(@"Software\EBXO");
            if (key == null || Raw(key, "root") is not string root ||
                key.GetValueKind("root") != RegistryValueKind.String || !InstallationRoot.IsValid(root)) return null;
            var card = EbxoCard.Parse(Raw(key, Fields[0]) as string, Raw(key, Fields[1]) as string,
                Raw(key, Fields[2]) as string);
            return card == null ? null : (root, card);
        }
        catch (Exception e) when (RegistryError(e)) { return null; }
    }

    public bool TryWriteAutoLogin(bool enabled)
    {
        const string name = "EXBO_AUTO";
        try
        {
            using var key = hive.CreateSubKey(@"Software\EBXO");
            var kind = Raw(key, name) == null ? RegistryValueKind.ExpandString : key.GetValueKind(name);
            if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString)) return false;
            key.SetValue(name, enabled ? "true" : "false", kind);
            return true;
        }
        catch (Exception e) when (RegistryError(e)) { return false; }
    }

    public bool TryWriteCard(string root, EbxoCard card)
    {
        if (!InstallationRoot.IsValid(root) || !card.IsValid) return false;
        try
        {
            using var key = hive.CreateSubKey(@"Software\EBXO");
            string[] names = ["root", .. Fields];
            string[] values = [root, card.Name, card.Reusable ? "true" : "false", card.Id];
            var previous = names.Select(name => Raw(key, name)).ToArray();
            var kinds = new RegistryValueKind[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                kinds[i] = previous[i] != null ? key.GetValueKind(names[i]) :
                    i == 0 ? RegistryValueKind.String : RegistryValueKind.ExpandString;
                if (kinds[i] != RegistryValueKind.String && (i == 0 || kinds[i] != RegistryValueKind.ExpandString))
                    return false;
            }
            int written = 0;
            try
            {
                for (; written < names.Length; written++)
                    key.SetValue(names[written], values[written], kinds[written]);
                return true;
            }
            catch (Exception e) when (RegistryError(e))
            {
                for (int i = written - 1; i >= 0; i--)
                {
                    if (previous[i] is { } old) key.SetValue(names[i], old, kinds[i]);
                    else key.DeleteValue(names[i], false);
                }
                return false;
            }
        }
        catch (Exception e) when (RegistryError(e)) { return false; }
    }

    private static bool RegistryError(Exception e) =>
        e is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
