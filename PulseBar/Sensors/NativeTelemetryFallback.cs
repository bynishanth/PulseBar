using System.Diagnostics;
using System.Runtime.InteropServices;
using PulseBar.Models;

namespace PulseBar.Sensors;

internal static class NativeTelemetryFallback
{
    #region Memory (GlobalMemoryStatusEx)

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static void ReadMemory(out int usedTenthsGb, out int totalTenthsGb, out int usagePercent)
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
        {
            const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
            double totalGb = mem.ullTotalPhys / bytesPerGb;
            double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / bytesPerGb;
            totalTenthsGb = (int)Math.Round(totalGb * 10.0);
            usedTenthsGb = (int)Math.Round(usedGb * 10.0);
            usagePercent = (int)mem.dwMemoryLoad;
            return;
        }

        usedTenthsGb = 0;
        totalTenthsGb = 0;
        usagePercent = 0;
    }

    #endregion

    #region Battery (GetSystemPowerStatus)

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    public static void ReadPowerStatus(
        out bool batteryPresent,
        out int percent,
        out bool charging,
        out bool onAc,
        out int? minutesRemaining)
    {
        if (GetSystemPowerStatus(out var status))
        {
            // BatteryFlag == 128 means no system battery, 255 means unknown
            batteryPresent = (status.BatteryFlag & 128) == 0 && status.BatteryFlag != 255 && status.BatteryLifePercent <= 100;
            percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : 0;
            onAc = status.ACLineStatus == 1;
            charging = (status.BatteryFlag & 8) != 0;
            minutesRemaining = (!onAc && status.BatteryLifeTime > 0)
                ? status.BatteryLifeTime / 60
                : null;
            return;
        }

        batteryPresent = false;
        percent = 0;
        charging = false;
        onAc = true;
        minutesRemaining = null;
    }

    #endregion

    #region CPU Usage (GetSystemTimes) & Clock Fallback (CallNtPowerInformation)

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

    private static ulong _prevIdleTime;
    private static ulong _prevKernelTime;
    private static ulong _prevUserTime;
    private static bool _hasPrevCpuTimes;

    public static int ReadCpuUsagePercent()
    {
        if (!GetSystemTimes(out ulong idle, out ulong kernel, out ulong user))
        {
            return 0;
        }

        if (!_hasPrevCpuTimes)
        {
            _prevIdleTime = idle;
            _prevKernelTime = kernel;
            _prevUserTime = user;
            _hasPrevCpuTimes = true;
            return 0;
        }

        ulong idleDelta = idle - _prevIdleTime;
        ulong kernelDelta = kernel - _prevKernelTime;
        ulong userDelta = user - _prevUserTime;

        _prevIdleTime = idle;
        _prevKernelTime = kernel;
        _prevUserTime = user;

        ulong total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0;
        }

        double busy = (double)(total - idleDelta) / total * 100.0;
        return Math.Clamp((int)Math.Round(busy), 0, 100);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSOR_POWER_INFORMATION
    {
        public uint Number;
        public uint MaxMhz;
        public uint CurrentMhz;
        public uint MhzLimit;
        public uint MaxIdleState;
        public uint CurrentIdleState;
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint CallNtPowerInformation(
        int InformationLevel,
        IntPtr InputBuffer,
        uint InputBufferLength,
        [Out] PROCESSOR_POWER_INFORMATION[] OutputBuffer,
        uint OutputBufferLength);

    private static readonly PROCESSOR_POWER_INFORMATION[] _powerInfoBuffer =
        new PROCESSOR_POWER_INFORMATION[Math.Max(1, Environment.ProcessorCount)];

    public static float ReadCpuClockGhz()
    {
        const int ProcessorInformation = 11;
        uint size = (uint)(Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>() * _powerInfoBuffer.Length);
        uint status = CallNtPowerInformation(ProcessorInformation, IntPtr.Zero, 0, _powerInfoBuffer, size);
        if (status == 0 && _powerInfoBuffer.Length > 0)
        {
            uint maxMhz = 0;
            for (int i = 0; i < _powerInfoBuffer.Length; i++)
            {
                if (_powerInfoBuffer[i].CurrentMhz > maxMhz)
                {
                    maxMhz = _powerInfoBuffer[i].CurrentMhz;
                }
            }
            return maxMhz / 1000f;
        }
        return 0f;
    }

    #endregion

    #region Network (GetIfTable2)

    private const int IF_TYPE_SOFTWARE_LOOPBACK = 24;
    private const int IF_TYPE_TUNNEL = 131;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MIB_IF_ROW2
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Alias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Description;
        public uint PhysicalAddressLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] PhysicalAddress;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] PermanentPhysicalAddress;
        public uint Mtu;
        public uint Type;
        public uint TunnelType;
        public uint MediaType;
        public uint PhysicalMediumType;
        public uint AccessType;
        public uint DirectionType;
        public byte InterfaceAndOperStatusFlags;
        public uint OperStatus; // 1 = IfOperStatusUp
        public uint AdminStatus;
        public uint MediaConnectState;
        public Guid NetworkGuid;
        public uint ConnectionType;
        public ulong TransmitLinkSpeed;
        public ulong ReceiveLinkSpeed;
        public ulong InOctets;
        public ulong InUcastPkts;
        public ulong InNUcastPkts;
        public ulong InDiscards;
        public ulong InErrors;
        public ulong InUnknownProtos;
        public ulong InUcastOctets;
        public ulong InMulticastOctets;
        public ulong InBroadcastOctets;
        public ulong OutOctets;
        public ulong OutUcastPkts;
        public ulong OutNUcastPkts;
        public ulong OutDiscards;
        public ulong OutErrors;
        public ulong OutUcastOctets;
        public ulong OutMulticastOctets;
        public ulong OutBroadcastOctets;
        public ulong OutQLen;
    }

    [DllImport("iphlpapi.dll")]
    private static extern int GetIfTable2(out IntPtr Table);

    [DllImport("iphlpapi.dll")]
    private static extern void FreeMibTable(IntPtr Memory);

    private static ulong _prevRxBytes;
    private static ulong _prevTxBytes;
    private static long _prevNetTimestampTicks;
    private static bool _hasPrevNet;

    public static void ReadNetworkSpeed(out long downKbPerSec, out long upKbPerSec)
    {
        downKbPerSec = 0;
        upKbPerSec = 0;

        if (GetIfTable2(out IntPtr tablePtr) != 0 || tablePtr == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int numEntries = Marshal.ReadInt32(tablePtr);
            // MIB_IF_TABLE2 has NumEntries (uint) + 4 bytes padding on x64 = offset 8
            IntPtr rowPtr = IntPtr.Add(tablePtr, 8);
            int rowSize = Marshal.SizeOf<MIB_IF_ROW2>();

            ulong totalRx = 0;
            ulong totalTx = 0;

            for (int i = 0; i < numEntries; i++)
            {
                var row = Marshal.PtrToStructure<MIB_IF_ROW2>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);

                if (row.OperStatus != 1) // IfOperStatusUp
                {
                    continue;
                }
                if (row.Type == IF_TYPE_SOFTWARE_LOOPBACK || row.Type == IF_TYPE_TUNNEL)
                {
                    continue;
                }
                // Filter out virtual/filter miniports where InOctets + OutOctets are duplicated:
                // Hardware/physical & primary Wi-Fi/Ethernet adapters have InterfaceAndOperStatusFlags bit 0 (HardwareInterface) set
                if ((row.InterfaceAndOperStatusFlags & 0x01) == 0)
                {
                    continue;
                }

                totalRx += row.InOctets;
                totalTx += row.OutOctets;
            }

            long nowTicks = Stopwatch.GetTimestamp();
            if (_hasPrevNet && totalRx >= _prevRxBytes && totalTx >= _prevTxBytes)
            {
                double elapsedSec = (double)(nowTicks - _prevNetTimestampTicks) / Stopwatch.Frequency;
                if (elapsedSec > 0.1)
                {
                    downKbPerSec = (long)((totalRx - _prevRxBytes) / 1024.0 / elapsedSec);
                    upKbPerSec = (long)((totalTx - _prevTxBytes) / 1024.0 / elapsedSec);
                }
            }

            _prevRxBytes = totalRx;
            _prevTxBytes = totalTx;
            _prevNetTimestampTicks = nowTicks;
            _hasPrevNet = true;
        }
        finally
        {
            FreeMibTable(tablePtr);
        }
    }

    #endregion

    #region Top Processes (Hover-to-Peek only)

    private static readonly Dictionary<int, (TimeSpan Cpu, long Timestamp)> _procCpuCache = new();

    public static void ReadTopProcesses(out ProcessMetric p1, out ProcessMetric p2, out ProcessMetric p3)
    {
        p1 = default;
        p2 = default;
        p3 = default;

        long nowTicks = Stopwatch.GetTimestamp();
        int procCount = Math.Max(1, Environment.ProcessorCount);
        var candidates = new List<ProcessMetric>(32);

        Process[]? processes = null;
        try
        {
            processes = Process.GetProcesses();
            foreach (var proc in processes)
            {
                try
                {
                    if (proc.Id <= 4) continue;
                    double ramMb = proc.WorkingSet64 / (1024.0 * 1024.0);
                    if (ramMb < 25.0) continue;

                    double cpuPct = 0.0;
                    TimeSpan totalCpu = proc.TotalProcessorTime;
                    if (_procCpuCache.TryGetValue(proc.Id, out var prev))
                    {
                        double elapsedMs = (double)(nowTicks - prev.Timestamp) / Stopwatch.Frequency * 1000.0;
                        if (elapsedMs > 50.0)
                        {
                            double cpuMs = (totalCpu - prev.Cpu).TotalMilliseconds;
                            cpuPct = Math.Clamp(cpuMs / (elapsedMs * procCount) * 100.0, 0.0, 100.0);
                        }
                    }
                    _procCpuCache[proc.Id] = (totalCpu, nowTicks);

                    candidates.Add(new ProcessMetric(proc.ProcessName, ramMb, cpuPct));
                }
                catch
                {
                    // Access denied or process exited
                }
                finally
                {
                    proc.Dispose();
                }
            }

            // Sort primarily by RAM + weighted CPU so both memory hogs and CPU spikes surface
            candidates.Sort((a, b) =>
            {
                double scoreA = a.RamMb + a.CpuPercent * 40.0;
                double scoreB = b.RamMb + b.CpuPercent * 40.0;
                return scoreB.CompareTo(scoreA);
            });

            if (candidates.Count > 0) p1 = candidates[0];
            if (candidates.Count > 1) p2 = candidates[1];
            if (candidates.Count > 2) p3 = candidates[2];

            // Prune stale cache entries occasionally
            if (_procCpuCache.Count > 256)
            {
                _procCpuCache.Clear();
            }
        }
        catch
        {
            if (processes is not null)
            {
                foreach (var p in processes) p.Dispose();
            }
        }
    }

    public static void ClearProcessCache() => _procCpuCache.Clear();

    #endregion

    #region Thermal Zone Fallback (root\WMI + root\CIMV2)

    private static System.Management.ManagementObjectSearcher? _wmiThermalSearcher;
    private static System.Management.ManagementObjectSearcher? _cimThermalSearcher;
    private static long _lastThermalFailTicks;

    public static int? ReadAcpiTempCelsius()
    {
        // If both queries failed recently, wait 30s before retrying
        if (_lastThermalFailTicks != 0)
        {
            double elapsedSec = (double)(Stopwatch.GetTimestamp() - _lastThermalFailTicks) / Stopwatch.Frequency;
            if (elapsedSec < 30.0) return null;
        }

        // 1. Try root\WMI MSAcpi_ThermalZoneTemperature (highest precision when elevated)
        int? wmiTemp = TryQueryWmiThermal();
        if (wmiTemp.HasValue)
        {
            _lastThermalFailTicks = 0;
            return wmiTemp;
        }

        // 2. Try root\CIMV2 Win32_PerfFormattedData_Counters_ThermalZoneInformation (works WITHOUT Admin!)
        int? cimTemp = TryQueryCimThermal();
        if (cimTemp.HasValue)
        {
            _lastThermalFailTicks = 0;
            return cimTemp;
        }

        _lastThermalFailTicks = Stopwatch.GetTimestamp();
        return null;
    }

    private static int? TryQueryWmiThermal()
    {
        try
        {
            _wmiThermalSearcher ??= new System.Management.ManagementObjectSearcher(
                @"root\WMI",
                "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");

            int? maxCelsius = null;
            using var results = _wmiThermalSearcher.Get();
            foreach (System.Management.ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    if (obj["CurrentTemperature"] is uint rawTenthsKelvin && rawTenthsKelvin > 2732)
                    {
                        int c = (int)Math.Round(rawTenthsKelvin / 10.0 - 273.15);
                        if (c is > 10 and < 130 && (maxCelsius is null || c > maxCelsius.Value))
                        {
                            maxCelsius = c;
                        }
                    }
                }
            }
            return maxCelsius;
        }
        catch
        {
            return null;
        }
    }

    private static int? TryQueryCimThermal()
    {
        try
        {
            _cimThermalSearcher ??= new System.Management.ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Temperature, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");

            int? maxCelsius = null;
            using var results = _cimThermalSearcher.Get();
            foreach (System.Management.ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    double? celsius = null;
                    if (obj["HighPrecisionTemperature"] is uint hp && hp > 2732)
                    {
                        celsius = hp / 10.0 - 273.15;
                    }
                    else if (obj["Temperature"] is uint k && k > 273)
                    {
                        celsius = k - 273.15;
                    }

                    if (celsius.HasValue)
                    {
                        int c = (int)Math.Round(celsius.Value);
                        if (c is > 10 and < 130 && (maxCelsius is null || c > maxCelsius.Value))
                        {
                            maxCelsius = c;
                        }
                    }
                }
            }
            return maxCelsius;
        }
        catch
        {
            return null;
        }
    }

    #endregion
}
