namespace ExboSwitcher.Core;

public enum LauncherResult { Started, Activated, Missing, AlreadyRunning, Failed }

public interface ILauncherService
{
    bool IsValid(string path);
    Task<LauncherResult> OpenAsync(string? selectedPath);
}
