namespace GlassPulse.Models;

public readonly record struct ProcessMetric(string Name, double RamMb, double CpuPercent);

public struct TelemetrySnapshot
{
    // CPU
    public int CpuUsagePercent;
    public int? CpuTempCelsius;
    public float CpuClockGhz;

    // RAM (stored in tenths of GB for display-equality check)
    public int RamUsedTenthsGb;
    public int RamTotalTenthsGb;
    public int RamUsagePercent;

    // GPU
    public int? GpuUsagePercent;
    public int? GpuTempCelsius;
    public int? GpuVramUsedTenthsGb;
    public int? GpuVramTotalTenthsGb;
    public bool GpuSleeping;

    // Network (quantized to KB/s for display stability)
    public long NetDownKbPerSec;
    public long NetUpKbPerSec;

    // Battery
    public bool BatteryPresent;
    public int BatteryPercent;
    public bool BatteryCharging;
    public bool BatteryOnAc;
    public int? BatteryTenthsWatts;
    public int? BatteryMinutesRemaining;

    // Hover-to-peek details (only populated while expanded)
    public bool HasPeekDetails;
    public int? NvmeTempCelsius;
    public ProcessMetric TopProcess1;
    public ProcessMetric TopProcess2;
    public ProcessMetric TopProcess3;

    public readonly bool DisplayEquals(in TelemetrySnapshot other)
    {
        return CpuUsagePercent == other.CpuUsagePercent
            && CpuTempCelsius == other.CpuTempCelsius
            && (int)(CpuClockGhz * 10f) == (int)(other.CpuClockGhz * 10f)
            && RamUsedTenthsGb == other.RamUsedTenthsGb
            && RamTotalTenthsGb == other.RamTotalTenthsGb
            && RamUsagePercent == other.RamUsagePercent
            && GpuUsagePercent == other.GpuUsagePercent
            && GpuTempCelsius == other.GpuTempCelsius
            && GpuVramUsedTenthsGb == other.GpuVramUsedTenthsGb
            && GpuVramTotalTenthsGb == other.GpuVramTotalTenthsGb
            && GpuSleeping == other.GpuSleeping
            && NetDownKbPerSec == other.NetDownKbPerSec
            && NetUpKbPerSec == other.NetUpKbPerSec
            && BatteryPresent == other.BatteryPresent
            && BatteryPercent == other.BatteryPercent
            && BatteryCharging == other.BatteryCharging
            && BatteryOnAc == other.BatteryOnAc
            && BatteryTenthsWatts == other.BatteryTenthsWatts
            && BatteryMinutesRemaining == other.BatteryMinutesRemaining
            && HasPeekDetails == other.HasPeekDetails
            && NvmeTempCelsius == other.NvmeTempCelsius
            && TopProcess1 == other.TopProcess1
            && TopProcess2 == other.TopProcess2
            && TopProcess3 == other.TopProcess3;
    }
}
