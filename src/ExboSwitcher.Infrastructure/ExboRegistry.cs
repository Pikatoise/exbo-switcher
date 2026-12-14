namespace ExboSwitcher.Infrastructure;

internal static class ExboRegistry
{
    public const string Path = @"Software\EXBO";
    public const string Section = @"[HKEY_CURRENT_USER\" + Path + "]";
    public const string Login = "EXBO_LOGIN";
    public const string Auto = "EXBO_AUTO_AUTH";
    public const string Session = "EXBO_SESSION";
}
