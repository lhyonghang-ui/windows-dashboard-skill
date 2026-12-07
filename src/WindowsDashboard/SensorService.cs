using LibreHardwareMonitor.Hardware;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace DesktopHardwareMonitor;

internal sealed class SensorSnapshot
{
    public float? CpuLoad { get; set; }
    public float? CpuTemp { get; set; }
    public float? CpuPower { get; set; }
    public float? GpuLoad { get; set; }
    public float? GpuTemp { get; set; }
    public float? GpuFan { get; set; }
    public float? GpuMemory { get; set; }
    public float? MemoryLoad { get; set; }
    public float? MemoryUsed { get; set; }
    public float? MemoryTotal { get; set; }
    public float? DiskLoad { get; set; }
    public float? DiskRead { get; set; }
    public float? DiskWrite { get; set; }
    public List<(string Name, float Rpm)> Fans { get; } = [];
}

internal sealed class SensorService : IDisposable
{
    private Computer? _computer;
    private bool _initialized;
    private (ulong Idle, ulong Total)? _previousCpuTimes;

    private void Open()
    {
        _initialized = true;
        bool elevated = IsElevated;
        _computer = new Computer
        {
            IsCpuEnabled = elevated,
            IsGpuEnabled = true,
            IsMotherboardEnabled = elevated,
            IsControllerEnabled = elevated,
            IsStorageEnabled = true
        };
        _computer.Open();
    }

    public SensorSnapshot Read()
    {
        var result = new SensorSnapshot();
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref memory) && memory.TotalPhysical > 0)
        {
            ulong used = memory.TotalPhysical - memory.AvailablePhysical;
            result.MemoryUsed = (float)(used / 1073741824d);
            result.MemoryTotal = (float)(memory.TotalPhysical / 1073741824d);
            result.MemoryLoad = (float)(100d * used / memory.TotalPhysical);
        }
        if (GetSystemTimes(out ulong idle, out ulong kernel, out ulong user))
        {
            ulong total = kernel + user;
            if (_previousCpuTimes is { } previous && total > previous.Total && idle >= previous.Idle)
                result.CpuLoad = (float)Math.Clamp(100d * (1d - (double)(idle - previous.Idle) / (total - previous.Total)), 0, 100);
            _previousCpuTimes = (idle, total);
        }
        if (!_initialized)
        {
            try { Open(); }
            catch (Exception) { Dispose(); }
        }
        if (_computer is not null)
        {
            foreach (var hardware in _computer.Hardware)
                ReadHardware(hardware, result);
        }
        if (result.DiskLoad is null || result.DiskRead is null || result.DiskWrite is null)
            ReadDiskCounters(result);
        return result;
    }

    // Windows' own disk counters: they need no administrator rights, unlike the storage sensors.
    private System.Diagnostics.PerformanceCounter[]? _diskCounters;
    private bool _diskCountersFailed;

    private void ReadDiskCounters(SensorSnapshot result)
    {
        if (_diskCountersFailed) return;
        try
        {
            if (_diskCounters is null)
            {
                _diskCounters =
                [
                    new("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true),
                    new("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true),
                    new("PhysicalDisk", "% Idle Time", "_Total", true)
                ];
                // The first sample of a rate is always 0: take it now, report from the next read.
                foreach (var counter in _diskCounters) counter.NextValue();
                return;
            }
            result.DiskRead ??= Math.Max(0, _diskCounters[0].NextValue());
            result.DiskWrite ??= Math.Max(0, _diskCounters[1].NextValue());
            result.DiskLoad ??= Math.Clamp(100 - _diskCounters[2].NextValue(), 0, 100);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            _diskCountersFailed = true;
            DisposeDiskCounters();
        }
    }

    private void DisposeDiskCounters()
    {
        foreach (var counter in _diskCounters ?? []) counter.Dispose();
        _diskCounters = null;
    }

    /// <summary>Whether this process runs with administrator rights (the CPU sensors need them).</summary>
    internal static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    private static void ReadHardware(IHardware hardware, SensorSnapshot result)
    {
        List<ISensor> sensors;
        try
        {
            hardware.Update();
            sensors = hardware.Sensors.Where(s => s.Value is float value && float.IsFinite(value)).ToList();
        }
        catch (Exception) { return; }

        if (hardware.HardwareType == HardwareType.Cpu)
        {
            result.CpuLoad = Pick(sensors, SensorType.Load, "CPU Total") ?? result.CpuLoad;
            result.CpuTemp = Pick(sensors, SensorType.Temperature, "CPU Package", "Core Max", "Core Average") ?? Max(sensors, SensorType.Temperature);
            result.CpuPower = Pick(sensors, SensorType.Power, "CPU Package") ?? Max(sensors, SensorType.Power);
        }
        else if (hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
        {
            result.GpuLoad ??= Pick(sensors, SensorType.Load, "GPU Core", "D3D 3D") ?? Max(sensors, SensorType.Load);
            result.GpuTemp ??= Pick(sensors, SensorType.Temperature, "GPU Core", "GPU Hot Spot") ?? Max(sensors, SensorType.Temperature);
            result.GpuFan ??= Pick(sensors, SensorType.Fan, "GPU Fan") ?? Max(sensors, SensorType.Fan);
            result.GpuMemory ??= Pick(sensors, SensorType.Load, "GPU Memory");
        }
        else if (hardware.HardwareType == HardwareType.Storage)
        {
            result.DiskLoad = MaxNullable(result.DiskLoad, Pick(sensors, SensorType.Load, "Total Activity", "Activity") ?? Max(sensors, SensorType.Load));
            result.DiskRead = SumNullable(result.DiskRead, Pick(sensors, SensorType.Throughput, "Read Rate", "Read"));
            result.DiskWrite = SumNullable(result.DiskWrite, Pick(sensors, SensorType.Throughput, "Write Rate", "Write"));
        }

        foreach (var sensor in sensors.Where(s => s.SensorType == SensorType.Fan && s.Value >= 0 &&
                 hardware.HardwareType is not (HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)))
            if (!result.Fans.Any(f => f.Name == sensor.Name))
                result.Fans.Add((sensor.Name, sensor.Value!.Value));

        foreach (var sub in hardware.SubHardware)
            ReadHardware(sub, result);
    }

    private static float? Pick(IEnumerable<ISensor> sensors, SensorType type, params string[] names)
    {
        foreach (var name in names)
        {
            var sensor = sensors.FirstOrDefault(s => s.SensorType == type && s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (sensor?.Value is float value) return value;
        }
        return null;
    }

    private static float? Max(IEnumerable<ISensor> sensors, SensorType type)
    {
        var values = sensors.Where(s => s.SensorType == type && s.Value.HasValue).Select(s => s.Value!.Value).ToList();
        return values.Count == 0 ? null : values.Max();
    }

    private static float? MaxNullable(float? left, float? right) => left.HasValue && right.HasValue ? Math.Max(left.Value, right.Value) : left ?? right;
    private static float? SumNullable(float? left, float? right) => left.HasValue || right.HasValue ? (left ?? 0) + (right ?? 0) : null;

    public void Dispose()
    {
        try { _computer?.Close(); }
        catch (Exception) { }
        _computer = null;
        DisposeDiskCounters();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile,
            TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}
