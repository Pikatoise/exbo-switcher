using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ExboSwitcher.Infrastructure;

public static class GameLaunchArguments
{
    // EXBO's Java wrapper reads this argument file instead of forwarding argv.
    // A distinct Java comment lets us identify an interrupted Switcher launch.
    private static readonly byte[] Suffix = "\n# ExboSwitcher\n\"--launch stalcraft\"\n"u8.ToArray();

    private static string? Locate(string executable)
    {
        var bin = new FileInfo(executable).Directory;
        if (bin?.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) != true ||
            bin.Parent?.Name.Equals("java", StringComparison.OrdinalIgnoreCase) != true ||
            bin.Parent.Parent is not { } root) return null;
        var file = Path.Combine(root.FullName, "launcher", "args_new.txt");
        return File.Exists(file) ? file : null;
    }

    public static void Recover(string executable)
    {
        if (Locate(executable) is not { } path) return;
        using (var reader = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            if (!HasSuffix(reader)) return;
        using var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (HasSuffix(file)) file.SetLength(file.Length - Suffix.Length);
    }

    private static bool HasSuffix(FileStream file)
    {
        if (file.Length < Suffix.Length) return false;
        file.Seek(-Suffix.Length, SeekOrigin.End);
        Span<byte> tail = stackalloc byte[Suffix.Length];
        file.ReadExactly(tail);
        return tail.SequenceEqual(Suffix);
    }

    internal static bool TryStart(ProcessStartInfo start)
    {
        if (Locate(start.FileName) is not { } path) return false;
        FileStream file;
        try { file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read); }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
        using (file)
        {
            return WithArguments(file, () =>
            {
                start.WindowStyle = ProcessWindowStyle.Minimized;
                using var process = Process.Start(start) ?? throw new IOException("Launcher did not start.");
                // The VM loads after argument expansion, before EXBO checks its files.
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < 500 && !process.WaitForExit(10))
                {
                    try
                    {
                        process.Refresh();
                        if (process.Modules.Cast<ProcessModule>().Any(m =>
                            m.ModuleName.Equals("jvm.dll", StringComparison.OrdinalIgnoreCase))) break;
                    }
                    catch (Win32Exception) { }
                    catch (InvalidOperationException) { break; }
                }
            });
        }
    }

    internal static bool WithArguments(FileStream file, Action launch)
    {
        if (file.Length is 0 or > 65536) return false;
        if (HasSuffix(file)) file.SetLength(file.Length - Suffix.Length);
        file.Position = 0;
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        var args = Encoding.UTF8.GetString(bytes);
        if (!args.TrimEnd().EndsWith(" ru.justagod.bootstrap.Main", StringComparison.Ordinal)
            || args.Contains("--launch", StringComparison.Ordinal)) return false;
        try
        {
            file.Write(Suffix);
            file.Flush();
            launch();
            return true;
        }
        finally
        {
            file.SetLength(bytes.Length);
            file.Flush(true);
        }
    }
}
