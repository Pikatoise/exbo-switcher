namespace ExboSwitcher.Core;

public enum LauncherResult { Started, Missing, AlreadyRunning, Failed }

public interface ILauncherService
{
    bool IsValid(string path);
    Task<LauncherResult> OpenAsync(string? selectedPath);
}
