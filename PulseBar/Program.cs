using PulseBar.Sensors;
using PulseBar.Services;
using PulseBar.UI;

namespace PulseBar;

internal static class Program
{
    private const string MutexName = @"Local\PulseBar_SingleInstance_Mutex";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Any(a => a.Equals("--install-startup", StringComparison.OrdinalIgnoreCase)))
        {
            bool ok = StartupTaskService.Enable(out _);
            return ok ? 0 : 1;
        }

        if (args.Any(a => a.Equals("--uninstall-startup", StringComparison.OrdinalIgnoreCase)))
        {
            bool ok = StartupTaskService.Disable(out _);
            return ok ? 0 : 1;
        }

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Another instance is already running
            return 0;
        }

        ApplicationConfiguration.Initialize();

        var configService = new ConfigService();
        using var telemetryService = new HardwareTelemetryService();
        telemetryService.Initialize();

        using var hotkeyService = new HotkeyService();
        using var hudForm = new HudForm(configService, telemetryService, hotkeyService);
        using var trayController = new TrayController(configService, hudForm);

        Application.Run(hudForm);
        return 0;
    }
}
