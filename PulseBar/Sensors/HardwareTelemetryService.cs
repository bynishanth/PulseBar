using PulseBar.Models;
using LibreHardwareMonitor.Hardware;

namespace PulseBar.Sensors;

/// <summary>
/// Initializes hardware sensor handles ONCE at startup via LibreHardwareMonitorLib (PawnIO)
/// and falls back gracefully to native Win32 APIs if any sensor or driver is unavailable.
/// </summary>
public sealed class HardwareTelemetryService : IDisposable
{
    private Computer? _computer;
    private bool _disposed;
    private int _initRetries;
    private long _lastInitAttemptTicks;

    // Cached hardware & sensor handles (populated once at startup)
    private IHardware? _cpuHardware;
    private ISensor? _cpuPackageTempSensor;
    private ISensor? _cpuTotalLoadSensor;
    private readonly List<ISensor> _cpuClockSensors = new(16);

    private IHardware? _discreteGpuHardware;
    private ISensor? _dGpuLoadSensor;
    private ISensor? _dGpuTempSensor;
    private ISensor? _dGpuVramUsedSensor;
    private ISensor? _dGpuVramTotalSensor;

    private IHardware? _integratedGpuHardware;
    private ISensor? _iGpuLoadSensor;
    private ISensor? _iGpuTempSensor;
    private ISensor? _iGpuVramUsedSensor;
    private ISensor? _iGpuVramTotalSensor;

    private IHardware? _batteryHardware;
    private ISensor? _batteryPowerSensor;

    private readonly List<IHardware> _storageHardware = new(4);
    private readonly List<ISensor> _storageTempSensors = new(4);

    public bool IsLibreHardwareAvailable { get; private set; }

    public void Initialize()
    {
        try
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsBatteryEnabled = true,
                IsStorageEnabled = true,
                IsMemoryEnabled = false,
                IsNetworkEnabled = false,
                IsMotherboardEnabled = false,
                IsControllerEnabled = false
            };

            _computer.Open();
            CacheSensorHandles();
            IsLibreHardwareAvailable = true;
        }
        catch
        {
            IsLibreHardwareAvailable = false;
            try
            {
                _computer?.Close();
            }
            catch
            {
                // Ignore cleanup failure
            }
            _computer = null;
        }
    }

    private void CacheSensorHandles()
    {
        if (_computer is null) return;

        foreach (IHardware hw in _computer.Hardware)
        {
            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    _cpuHardware = hw;
                    hw.Update();
                    CacheCpuSensors(hw);
                    break;

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                    // Treat NVIDIA and discrete AMD GPUs as discrete unless we already have one
                    if (_discreteGpuHardware is null)
                    {
                        _discreteGpuHardware = hw;
                        CacheGpuSensors(hw, out _dGpuLoadSensor, out _dGpuTempSensor, out _dGpuVramUsedSensor, out _dGpuVramTotalSensor);
                    }
                    break;

                case HardwareType.GpuIntel:
                    if (_integratedGpuHardware is null)
                    {
                        _integratedGpuHardware = hw;
                        CacheGpuSensors(hw, out _iGpuLoadSensor, out _iGpuTempSensor, out _iGpuVramUsedSensor, out _iGpuVramTotalSensor);
                    }
                    break;

                case HardwareType.Battery:
                    if (_batteryHardware is null)
                    {
                        _batteryHardware = hw;
                        hw.Update();
                        foreach (ISensor s in hw.Sensors)
                        {
                            if (s.SensorType == SensorType.Power && _batteryPowerSensor is null)
                            {
                                _batteryPowerSensor = s;
                            }
                        }
                    }
                    break;

                case HardwareType.Storage:
                    _storageHardware.Add(hw);
                    hw.Update();
                    foreach (ISensor s in hw.Sensors)
                    {
                        if (s.SensorType == SensorType.Temperature)
                        {
                            _storageTempSensors.Add(s);
                            break;
                        }
                    }
                    break;
            }
        }
    }

    private void CacheCpuSensors(IHardware cpu)
    {
        ISensor? fallbackTemp = null;

        foreach (ISensor s in cpu.Sensors)
        {
            if (s.SensorType == SensorType.Temperature)
            {
                if (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                {
                    _cpuPackageTempSensor ??= s;
                }
                else
                {
                    fallbackTemp ??= s;
                }
            }
            else if (s.SensorType == SensorType.Load &&
                     s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
            {
                _cpuTotalLoadSensor ??= s;
            }
            else if (s.SensorType == SensorType.Clock &&
                     s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
            {
                _cpuClockSensors.Add(s);
            }
        }

        _cpuPackageTempSensor ??= fallbackTemp;
    }

    private static void CacheGpuSensors(
        IHardware gpu,
        out ISensor? loadSensor,
        out ISensor? tempSensor,
        out ISensor? vramUsedSensor,
        out ISensor? vramTotalSensor)
    {
        loadSensor = null;
        tempSensor = null;
        vramUsedSensor = null;
        vramTotalSensor = null;

        try
        {
            gpu.Update();
        }
        catch
        {
            return;
        }

        foreach (ISensor s in gpu.Sensors)
        {
            if (s.SensorType == SensorType.Load &&
                (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                 s.Name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase)))
            {
                loadSensor ??= s;
            }
            else if (s.SensorType == SensorType.Temperature &&
                     (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                      s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ||
                      tempSensor is null))
            {
                tempSensor ??= s;
            }
            else if (s.SensorType == SensorType.SmallData)
            {
                if (s.Name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase))
                {
                    vramUsedSensor ??= s;
                }
                else if (s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase))
                {
                    vramTotalSensor ??= s;
                }
            }
        }
    }

    public void Sample(ref TelemetrySnapshot snapshot, bool includePeekDetails, bool protectDiscreteGpuOnBattery)
    {
        // Retry LibreHardwareMonitor initialization up to 3 times (30s apart) if PawnIO wasn't ready at early boot
        if ((!IsLibreHardwareAvailable || _cpuPackageTempSensor is null) && _initRetries < 3)
        {
            double elapsedSec = (double)(System.Diagnostics.Stopwatch.GetTimestamp() - _lastInitAttemptTicks) / System.Diagnostics.Stopwatch.Frequency;
            if (elapsedSec >= 30.0)
            {
                _initRetries++;
                _lastInitAttemptTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                ReinitializeHardware();
            }
        }
        // 1. Native Power & Battery (always fast, zero-alloc, tells us AC vs Battery first)
        NativeTelemetryFallback.ReadPowerStatus(
            out snapshot.BatteryPresent,
            out snapshot.BatteryPercent,
            out snapshot.BatteryCharging,
            out snapshot.BatteryOnAc,
            out snapshot.BatteryMinutesRemaining);

        // 2. Native RAM (GlobalMemoryStatusEx)
        NativeTelemetryFallback.ReadMemory(
            out snapshot.RamUsedTenthsGb,
            out snapshot.RamTotalTenthsGb,
            out snapshot.RamUsagePercent);

        // 3. Native Network (GetIfTable2)
        NativeTelemetryFallback.ReadNetworkSpeed(
            out snapshot.NetDownKbPerSec,
            out snapshot.NetUpKbPerSec);

        // 4. Native CPU usage & clock baselines
        int nativeCpuUsage = NativeTelemetryFallback.ReadCpuUsagePercent();
        float nativeCpuClock = NativeTelemetryFallback.ReadCpuClockGhz();

        // 5. LibreHardwareMonitor CPU
        snapshot.CpuUsagePercent = nativeCpuUsage;
        snapshot.CpuClockGhz = nativeCpuClock;
        snapshot.CpuTempCelsius = null;

        if (_cpuHardware is not null)
        {
            try
            {
                _cpuHardware.Update();

                if (_cpuTotalLoadSensor?.Value is float cpuLoad)
                {
                    snapshot.CpuUsagePercent = Math.Clamp((int)Math.Round(cpuLoad), 0, 100);
                }

                if (_cpuPackageTempSensor?.Value is float cpuTemp && cpuTemp > 0f && cpuTemp < 150f)
                {
                    snapshot.CpuTempCelsius = (int)Math.Round(cpuTemp);
                }

                if (_cpuClockSensors.Count > 0)
                {
                    float maxMhz = 0f;
                    for (int i = 0; i < _cpuClockSensors.Count; i++)
                    {
                        if (_cpuClockSensors[i].Value is float mhz && mhz > maxMhz)
                        {
                            maxMhz = mhz;
                        }
                    }
                    if (maxMhz > 100f)
                    {
                        snapshot.CpuClockGhz = maxMhz / 1000f;
                    }
                }
            }
            catch
            {
                // Keep native fallback values
            }
        }

        snapshot.CpuTempCelsius ??= NativeTelemetryFallback.ReadAcpiTempCelsius();

        // 6. GPU (with dGPU sleep protection on battery)
        SampleGpu(ref snapshot, protectDiscreteGpuOnBattery);

        // 7. Battery wattage from LibreHardwareMonitor if available
        snapshot.BatteryTenthsWatts = null;
        if (snapshot.BatteryPresent && _batteryHardware is not null)
        {
            try
            {
                _batteryHardware.Update();
                if (_batteryPowerSensor?.Value is float watts)
                {
                    snapshot.BatteryTenthsWatts = (int)Math.Round(Math.Abs(watts) * 10f);
                }
            }
            catch
            {
                // Optional sensor
            }
        }

        // 8. Hover-to-Peek details (only queried when expanded)
        snapshot.HasPeekDetails = includePeekDetails;
        if (includePeekDetails)
        {
            snapshot.NvmeTempCelsius = ReadStorageTemp();
            NativeTelemetryFallback.ReadTopProcesses(
                out snapshot.TopProcess1,
                out snapshot.TopProcess2,
                out snapshot.TopProcess3);
        }
        else
        {
            snapshot.NvmeTempCelsius = null;
            snapshot.TopProcess1 = default;
            snapshot.TopProcess2 = default;
            snapshot.TopProcess3 = default;
        }
    }

    private void SampleGpu(ref TelemetrySnapshot snapshot, bool protectDiscreteGpuOnBattery)
    {
        snapshot.GpuUsagePercent = null;
        snapshot.GpuTempCelsius = null;
        snapshot.GpuVramUsedTenthsGb = null;
        snapshot.GpuVramTotalTenthsGb = null;
        snapshot.GpuSleeping = false;

        bool skipDiscrete = protectDiscreteGpuOnBattery && !snapshot.BatteryOnAc && _discreteGpuHardware is not null;

        if (!skipDiscrete && _discreteGpuHardware is not null)
        {
            try
            {
                _discreteGpuHardware.Update();
                ReadGpuMetrics(
                    _dGpuLoadSensor,
                    _dGpuTempSensor,
                    _dGpuVramUsedSensor,
                    _dGpuVramTotalSensor,
                    ref snapshot);
                return;
            }
            catch
            {
                // Fall back to integrated GPU if available
            }
        }
        else if (skipDiscrete)
        {
            snapshot.GpuSleeping = _integratedGpuHardware is null;
        }

        if (_integratedGpuHardware is not null)
        {
            try
            {
                _integratedGpuHardware.Update();
                ReadGpuMetrics(
                    _iGpuLoadSensor,
                    _iGpuTempSensor,
                    _iGpuVramUsedSensor,
                    _iGpuVramTotalSensor,
                    ref snapshot);
            }
            catch
            {
                // Unavailable
            }
        }
    }

    private static void ReadGpuMetrics(
        ISensor? loadSensor,
        ISensor? tempSensor,
        ISensor? vramUsedSensor,
        ISensor? vramTotalSensor,
        ref TelemetrySnapshot snapshot)
    {
        if (loadSensor?.Value is float load)
        {
            snapshot.GpuUsagePercent = Math.Clamp((int)Math.Round(load), 0, 100);
        }
        if (tempSensor?.Value is float temp && temp > 0f && temp < 150f)
        {
            snapshot.GpuTempCelsius = (int)Math.Round(temp);
        }
        if (vramUsedSensor?.Value is float usedMb && vramTotalSensor?.Value is float totalMb && totalMb > 0f)
        {
            snapshot.GpuVramUsedTenthsGb = (int)Math.Round(usedMb / 1024f * 10f);
            snapshot.GpuVramTotalTenthsGb = (int)Math.Round(totalMb / 1024f * 10f);
        }
    }

    private int? ReadStorageTemp()
    {
        int? maxTemp = null;
        for (int i = 0; i < _storageHardware.Count; i++)
        {
            try
            {
                _storageHardware[i].Update();
            }
            catch
            {
                // Ignore individual drive errors
            }
        }

        for (int i = 0; i < _storageTempSensors.Count; i++)
        {
            if (_storageTempSensors[i].Value is float t && t > 0f && t < 120f)
            {
                int rounded = (int)Math.Round(t);
                if (maxTemp is null || rounded > maxTemp.Value)
                {
                    maxTemp = rounded;
                }
            }
        }

        return maxTemp;
    }

    private void ReinitializeHardware()
    {
        try
        {
            _computer?.Close();
        }
        catch
        {
            // Ignore
        }
        _computer = null;
        _cpuHardware = null;
        _cpuPackageTempSensor = null;
        _cpuTotalLoadSensor = null;
        _cpuClockSensors.Clear();
        _discreteGpuHardware = null;
        _integratedGpuHardware = null;
        _batteryHardware = null;
        _storageHardware.Clear();
        _storageTempSensors.Clear();
        Initialize();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _computer?.Close();
        }
        catch
        {
            // Ignore close errors
        }
        _computer = null;
    }
}
