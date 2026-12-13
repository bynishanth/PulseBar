using System.Diagnostics;

namespace PulseBar.Services;

/// <summary>
/// Manages boot-to-shutdown persistence via Windows Task Scheduler (ONLOGON with HIGHEST privileges)
/// so hardware sensor access runs silently without triggering a UAC prompt at login.
/// </summary>
public static class StartupTaskService
{
    private const string TaskName = "PulseBar";

    public static bool IsEnabled()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (proc is null) return false;
            proc.WaitForExit(3000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool Enable(out string? errorMessage)
    {
        errorMessage = null;
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            errorMessage = "Could not determine executable path.";
            return false;
        }

        string highestArgs = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F";

        // 1. Try directly (succeeds if already running elevated)
        if (RunSchtasksHidden(highestArgs, out string stderr) == 0)
        {
            return true;
        }

        // 2. Prompt once via UAC so Task Scheduler stores /RL HIGHEST (future boots have zero UAC)
        if (RunSchtasksElevated(highestArgs) == 0)
        {
            return true;
        }

        // 3. Fallback: standard-user logon task if user declined UAC
        string standardArgs = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /F";
        if (RunSchtasksHidden(standardArgs, out stderr) == 0)
        {
            return true;
        }

        errorMessage = string.IsNullOrWhiteSpace(stderr)
            ? "Failed to create Windows Task Scheduler startup entry."
            : stderr.Trim();
        return false;
    }

    public static bool Disable(out string? errorMessage)
    {
        errorMessage = null;
        string deleteArgs = $"/Delete /TN \"{TaskName}\" /F";

        int code = RunSchtasksHidden(deleteArgs, out string stderr);
        if (code == 0 || stderr.Contains("cannot find", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (RunSchtasksElevated(deleteArgs) == 0)
        {
            return true;
        }

        errorMessage = string.IsNullOrWhiteSpace(stderr)
            ? "Failed to remove Windows Task Scheduler startup entry."
            : stderr.Trim();
        return false;
    }

    private static int RunSchtasksHidden(string args, out string stderr)
    {
        stderr = string.Empty;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (proc is null) return -1;
            stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            return proc.ExitCode;
        }
        catch (Exception ex)
        {
            stderr = ex.Message;
            return -1;
        }
    }

    private static int RunSchtasksElevated(string args)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            });

            if (proc is null) return -1;
            proc.WaitForExit(15000);
            return proc.ExitCode;
        }
        catch
        {
            // User canceled UAC or elevation failed
            return -1;
        }
    }
}
