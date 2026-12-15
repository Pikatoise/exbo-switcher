using System.Diagnostics;
using System.Security.Cryptography;

namespace ExboSwitcher.App;

internal sealed class RuntimeInstaller
{
    // Windows App Runtime 2.7.2 x64. Update the URL, size and SHA-256 together
    // after checking the new installer's Microsoft Authenticode signature.
    private const string Url = "https://download.microsoft.com/download/5ac018bb-e41f-46bc-a070-1d2b1672caf6/WindowsAppRuntimeInstall-x64.exe";
    private const string Digest = "868F590FB7C3D714F00DE4131B2C2B7108147FE3F52E4C6CB00A343918305F4F";
    private const int Size = 125485368;
    internal enum Stage { Download, Check, Install }
    internal volatile Stage Phase;
    private readonly Lock gate = new();
    private bool cancelled;
    private string? file;

#if SYNTHETIC_DESKTOP
    internal static readonly string? Scenario = Environment.GetEnvironmentVariable("EXBO_DEMO_RUNTIME");
    internal static bool SimulatedSuccess;
#endif

    internal void Cancel()
    {
        lock (gate)
        {
            if (Phase != Stage.Install) cancelled = true;
        }
    }

    internal int Percent
    {
        get
        {
            try { return file == null ? 0 : (int)Math.Clamp(new FileInfo(file).Length * 100 / Size, 0, 100); }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }
    }

    internal string? Run()
    {
        DirectoryInfo? folder = null;
        try
        {
#if SYNTHETIC_DESKTOP
            if (Scenario != "verify")
            {
                Thread.Sleep(500);
                if (Scenario == "failure") return "RuntimeNetwork";
                lock (gate)
                {
                    if (cancelled) return "Cancel";
                    Phase = Stage.Install;
                }
                Thread.Sleep(400);
                SimulatedSuccess = true;
                return null;
            }
#endif
            folder = Directory.CreateTempSubdirectory("ExboRuntime-");
            file = Path.Combine(folder.FullName, "WindowsAppRuntimeInstall-x64.exe");
            var download = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "curl.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder.FullName,
                ArgumentList = { "-q", "--fail", "--silent", "--proto", "=https", "--connect-timeout", "20",
                    "--max-time", "600", "--max-filesize", Size.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "--output", file, Url }
            };
            using (var curl = Process.Start(download)!)
            {
                while (!curl.WaitForExit(100))
                {
                    lock (gate)
                    {
                        if (!cancelled) continue;
                        curl.Kill();
                        curl.WaitForExit();
                        return "Cancel";
                    }
                }
                if (curl.ExitCode != 0) return "RuntimeNetwork";
            }

            Phase = Stage.Check;
            // Keep the verified file locked against replacement until setup exits.
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != Size || Convert.ToHexString(SHA256.HashData(stream)) != Digest)
                return "RuntimeInvalid";
            lock (gate)
            {
                if (cancelled) return "Cancel";
                Phase = Stage.Install;
            }
#if SYNTHETIC_DESKTOP
            SimulatedSuccess = true;
            return null;
#else
            using var setup = Process.Start(new ProcessStartInfo(file, "--quiet")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder.FullName
            })!;
            setup.WaitForExit();
            return setup.ExitCode == 0 ? null : "RuntimeError";
#endif
        }
        catch (Exception) { return Phase == Stage.Download ? "RuntimeNetwork" : "RuntimeError"; }
        finally
        {
            try
            {
                if (file != null) File.Delete(file);
                folder?.Delete();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
