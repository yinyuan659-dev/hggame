using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GmPanel.Api.Services;

/// <summary>主机指标快照。Cpu/Memory 百分比为 null 表示当前平台取不到。</summary>
public sealed record SystemMetricsSnapshot(
    double? CpuUsagePercent,
    long MemoryTotalBytes,
    long MemoryUsedBytes,
    double? MemoryUsagePercent);

/// <summary>
/// 后台定时采样本机 CPU / 内存占用（Windows 走 kernel32，Linux 读 /proc，其余平台退化为进程级数据）。
/// 采样的是 GM 后台 API 所在主机；游戏服若与它同机部署，看到的就是同一台机器。
/// </summary>
public sealed class SystemMetricsService : BackgroundService
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(2);

    private readonly ILogger<SystemMetricsService> _logger;
    private volatile SystemMetricsSnapshot _current = new(null, 0, 0, null);
    private bool _cpuFailureLogged;
    private bool _memoryFailureLogged;

    public SystemMetricsService(ILogger<SystemMetricsService> logger)
    {
        _logger = logger;
    }

    public SystemMetricsSnapshot Current => _current;

    public DateTime ProcessStartTimeUtc { get; } = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var previous = ReadCpuTimes();
        var (total, used) = ReadMemory();
        _current = new SystemMetricsSnapshot(null, total, used, Percent(used, total));

        using var timer = new PeriodicTimer(SampleInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var current = ReadCpuTimes();
                double? cpu = null;
                if (previous is { } p && current is { } c)
                {
                    var totalDelta = c.Total - p.Total;
                    var idleDelta = c.Idle - p.Idle;
                    if (totalDelta > 0)
                    {
                        cpu = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
                    }
                }
                previous = current;

                (total, used) = ReadMemory();
                _current = new SystemMetricsSnapshot(
                    cpu is null ? null : Math.Round(cpu.Value, 1),
                    total,
                    used,
                    Percent(used, total));
            }
        }
        catch (OperationCanceledException)
        {
            // 应用正在停止
        }
    }

    private static double? Percent(long used, long total)
        => total > 0 ? Math.Round(100.0 * used / total, 1) : null;

    // ------------------------------------------------------------------ CPU

    private readonly record struct CpuTimes(double Idle, double Total);

    private CpuTimes? ReadCpuTimes()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (!GetSystemTimes(out var idle, out var kernel, out var user))
                {
                    throw new InvalidOperationException($"GetSystemTimes 失败，错误码 {Marshal.GetLastWin32Error()}");
                }
                // kernel 时间已包含 idle
                return new CpuTimes(idle.ToDouble(), kernel.ToDouble() + user.ToDouble());
            }

            if (OperatingSystem.IsLinux())
            {
                // cpu  user nice system idle iowait irq softirq steal guest guest_nice
                var line = File.ReadLines("/proc/stat").First();
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var values = parts.Skip(1).Take(8).Select(double.Parse).ToArray();
                var idleTime = values[3] + (values.Length > 4 ? values[4] : 0);
                return new CpuTimes(idleTime, values.Sum());
            }

            // 其它平台：只能拿到本进程的 CPU 时间，折算成“占全部核心的比例”
            var processCpu = Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;
            var wall = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency * Environment.ProcessorCount;
            return new CpuTimes(wall - processCpu, wall);
        }
        catch (Exception ex)
        {
            if (!_cpuFailureLogged)
            {
                _cpuFailureLogged = true;
                _logger.LogWarning(ex, "读取 CPU 占用失败，仪表盘的 CPU 指标将显示为不可用");
            }
            return null;
        }
    }

    // --------------------------------------------------------------- Memory

    private (long Total, long Used) ReadMemory()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (!GlobalMemoryStatusEx(ref status))
                {
                    throw new InvalidOperationException($"GlobalMemoryStatusEx 失败，错误码 {Marshal.GetLastWin32Error()}");
                }
                return ((long)status.TotalPhys, (long)(status.TotalPhys - status.AvailPhys));
            }

            if (OperatingSystem.IsLinux())
            {
                long total = 0, available = 0;
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemTotal:", StringComparison.Ordinal)) total = ParseMeminfoKb(line);
                    else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal)) available = ParseMeminfoKb(line);
                    if (total > 0 && available > 0) break;
                }
                return (total, total - available);
            }

            var info = GC.GetGCMemoryInfo();
            return (info.TotalAvailableMemoryBytes, info.MemoryLoadBytes);
        }
        catch (Exception ex)
        {
            if (!_memoryFailureLogged)
            {
                _memoryFailureLogged = true;
                _logger.LogWarning(ex, "读取内存占用失败，仪表盘的内存指标将显示为不可用");
            }
            return (0, 0);
        }
    }

    private static long ParseMeminfoKb(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return long.Parse(parts[1]) * 1024;
    }

    // ---------------------------------------------------------------- Win32

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;

        public readonly double ToDouble() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
