using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DesktopHardwareMonitor;

internal sealed class ActivitySnapshot
{
    public double DownloadBytesPerSecond { get; init; }
    public double UploadBytesPerSecond { get; init; }
    public long DiskTotalBytes { get; init; }
    public long DiskUsedBytes { get; init; }
    public string DriveSummary { get; init; } = "--";
    public IReadOnlyList<DriveCapacity> Drives { get; init; } = [];
    public string NetworkName { get; init; } = "--";
}

internal sealed record DriveCapacity(string Name, long TotalBytes, long UsedBytes, long FreeBytes, DriveKind Kind);
internal enum DriveKind { Unknown, Ssd, Hdd }

internal sealed class SystemActivityService
{
    private Dictionary<string, (long Received, long Sent)> _lastNetwork = [];
    private readonly Dictionary<string, DriveKind> _driveKinds = [];
    private long _lastAt = System.Diagnostics.Stopwatch.GetTimestamp();

    public ActivitySnapshot Read()
    {
        long received = 0, sent = 0;
        var currentNetwork = new Dictionary<string, (long Received, long Sent)>();
        var networkNames = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var stats = nic.GetIPStatistics();
                currentNetwork[nic.Id] = (stats.BytesReceived, stats.BytesSent);
                if (_lastNetwork.TryGetValue(nic.Id, out var last))
                {
                    received += Math.Max(0, stats.BytesReceived - last.Received);
                    sent += Math.Max(0, stats.BytesSent - last.Sent);
                }
                networkNames.Add(nic.Name);
            }
            catch (NetworkInformationException) { }
        }
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var seconds = Math.Max(.1, System.Diagnostics.Stopwatch.GetElapsedTime(_lastAt, now).TotalSeconds);
        var down = received / seconds;
        var up = sent / seconds;
        _lastNetwork = currentNetwork;
        _lastAt = now;

        long total = 0, free = 0; var drives = new List<string>(); var capacities = new List<DriveCapacity>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            try
            {
                long size = drive.TotalSize;
                long freeBytes = drive.TotalFreeSpace;
                long used = size - freeBytes;
                if (!_driveKinds.TryGetValue(drive.Name, out var kind))
                    _driveKinds[drive.Name] = kind = DetectDriveKind(drive.Name);
                total += size;
                free += freeBytes;
                drives.Add($"{drive.Name.TrimEnd('\\')} {used / 1073741824d:0}/{size / 1073741824d:0}GB");
                capacities.Add(new DriveCapacity(drive.Name.TrimEnd('\\'), size, used, freeBytes, kind));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        foreach (var missing in _driveKinds.Keys.Where(key => !capacities.Any(d => key == d.Name + "\\")).ToArray())
            _driveKinds.Remove(missing);
        return new ActivitySnapshot { DownloadBytesPerSecond = down, UploadBytesPerSecond = up, DiskTotalBytes = total, DiskUsedBytes = total - free, DriveSummary = drives.Count == 0 ? "--" : string.Join("  ·  ", drives), Drives = capacities, NetworkName = networkNames.FirstOrDefault() ?? "未连接" };
    }

    private static DriveKind DetectDriveKind(string root)
    {
        try
        {
            var volume = @"\\.\" + root.TrimEnd('\\');
            using var handle = CreateFile(volume, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
            if (handle.IsInvalid) return DriveKind.Unknown;
            var query = new StoragePropertyQuery { PropertyId = 7, QueryType = 0, AdditionalParameters = 0 };
            var inputSize = Marshal.SizeOf<StoragePropertyQuery>(); var outputSize = Marshal.SizeOf<DeviceSeekPenaltyDescriptor>();
            var input = Marshal.AllocHGlobal(inputSize); var output = Marshal.AllocHGlobal(outputSize);
            try
            {
                Marshal.StructureToPtr(query, input, false);
                if (!DeviceIoControl(handle, 0x002D1400, input, inputSize, output, outputSize, out _, IntPtr.Zero)) return DriveKind.Unknown;
                var result = Marshal.PtrToStructure<DeviceSeekPenaltyDescriptor>(output);
                return result.IncursSeekPenalty ? DriveKind.Hdd : DriveKind.Ssd;
            }
            finally { Marshal.FreeHGlobal(input); Marshal.FreeHGlobal(output); }
        }
        catch { return DriveKind.Unknown; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct StoragePropertyQuery { public int PropertyId; public int QueryType; public byte AdditionalParameters; }
    [StructLayout(LayoutKind.Sequential)] private struct DeviceSeekPenaltyDescriptor { public int Version; public int Size; [MarshalAs(UnmanagedType.U1)] public bool IncursSeekPenalty; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}
