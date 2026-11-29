using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace DeskVault.Win32;

/// <summary>CPU time counters from GetSystemTimes (100 ns units; kernel time includes idle time).</summary>
public readonly record struct CpuTimes(ulong Idle, ulong Kernel, ulong User);

/// <summary>
/// The top bar's once-a-second readings, read-only and light: GetSystemTimes (CPU use), GlobalMemoryStatusEx (memory
/// load) and the byte counters of the network adapters that are up (.NET NetworkInterface; loopback and tunnels left
/// out). No WMI and no performance counters: nothing that is slow to start or costs CPU while idle.
/// </summary>
public static class SystemMetricsReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Low, High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    public static CpuTimes? ReadCpuTimes() =>
        GetSystemTimes(out var idle, out var kernel, out var user) ? new CpuTimes(Ticks(idle), Ticks(kernel), Ticks(user)) : null;

    /// <summary>Memory in use, in percent (Windows' own "memory load").</summary>
    public static int? MemoryLoadPercent()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? (int)status.dwMemoryLoad : null;
    }

    /// <summary>Bytes sent and received so far by the adapters that are up (loopback and tunnels left out).</summary>
    public static (long Sent, long Received) NetworkTotals()
    {
        long sent = 0, received = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                sent += stats.BytesSent;
                received += stats.BytesReceived;
            }
        }
        catch (NetworkInformationException)
        {
            // An adapter going away mid-read: the next second reads again.
        }
        return (sent, received);
    }

    private static ulong Ticks(FILETIME t) => ((ulong)t.High << 32) | t.Low;
}
