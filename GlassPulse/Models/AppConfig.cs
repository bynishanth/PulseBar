using System.Text.Json.Serialization;

namespace GlassPulse.Models;

public enum LayoutMode
{
    HorizontalPill = 0,
    VerticalCard = 1
}

public sealed class AppConfig
{
    public LayoutMode Layout { get; set; } = LayoutMode.HorizontalPill;

    /// <summary>Opacity percentage between 20 and 90.</summary>
    public int OpacityPercent { get; set; } = 45;

    /// <summary>Polling interval in milliseconds when on AC power (1000, 2000, 3000, 5000).</summary>
    public int PollingIntervalMs { get; set; } = 2000;

    /// <summary>Automatic slower polling interval when unplugged on battery.</summary>
    public int BatteryPollingIntervalMs { get; set; } = 4000;

    public bool AlwaysOnTop { get; set; } = true;
    public bool PinToDesktopLayer { get; set; } = false;
    public bool ClickThrough { get; set; } = false;

    public bool ShowCpu { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowNet { get; set; } = true;
    public bool ShowBattery { get; set; } = true;

    public bool HoverToPeek { get; set; } = true;
    public bool ProtectDiscreteGpuOnBattery { get; set; } = true;
    public bool StartOnBoot { get; set; } = false;

    public int? WindowX { get; set; }
    public int? WindowY { get; set; }

    public string LockHotkey { get; set; } = "Ctrl+Shift+L";
    public string ToggleVisibilityHotkey { get; set; } = "Ctrl+Shift+H";

    public void Normalize()
    {
        OpacityPercent = Math.Clamp(OpacityPercent, 20, 90);
        if (PollingIntervalMs is not (1000 or 2000 or 3000 or 5000))
        {
            PollingIntervalMs = 2000;
        }
        if (BatteryPollingIntervalMs < 2000)
        {
            BatteryPollingIntervalMs = 4000;
        }
        if (PinToDesktopLayer)
        {
            AlwaysOnTop = false;
        }
        if (string.IsNullOrWhiteSpace(LockHotkey))
        {
            LockHotkey = "Ctrl+Shift+L";
        }
        if (string.IsNullOrWhiteSpace(ToggleVisibilityHotkey))
        {
            ToggleVisibilityHotkey = "Ctrl+Shift+H";
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppConfig))]
internal partial class AppConfigJsonContext : JsonSerializerContext
{
}
