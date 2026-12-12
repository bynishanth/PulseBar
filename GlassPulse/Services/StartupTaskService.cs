using System.Diagnostics;

namespace GlassPulse.Services;

/// <summary>
/// Manages boot-to-shutdown persistence via Windows Task Scheduler (ONLOGON with HIGHEST privileges)
/// so hardware sensor access runs silently without triggering a UAC prompt.
/// </summary>
public static class StartupTaskService
{
    private const string TaskName = "GlassPulse";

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

        try
        {
            string args = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F";
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (proc is null)
            {
                errorMessage = "Failed to launch schtasks.exe.";
                return false;
            }

            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            if (proc.ExitCode != 0)
            {
                errorMessage = string.IsNullOrWhiteSpace(stderr)
                    ? $"schtasks exited with code {proc.ExitCode}. Administrator rights may be required once to create an elevated logon task."
                    : stderr.Trim();
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static bool Disable(out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{TaskName}\" /F",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (proc is null)
            {
                errorMessage = "Failed to launch schtasks.exe.";
                return false;
            }

            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            // ExitCode 0 = deleted; also treat "not found" as cleanly disabled
            if (proc.ExitCode != 0 && !stderr.Contains("cannot find", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = stderr.Trim();
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}
