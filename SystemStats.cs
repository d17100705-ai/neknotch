using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NekNotch;

/// <summary>
/// Reads CPU, RAM, GPU and battery. CPU/RAM/battery use cheap Win32 calls.
/// GPU uses the "GPU Engine" performance counters (the same source Task Manager uses) on a
/// background thread. Needs the System.Diagnostics.PerformanceCounter NuGet package.
/// </summary>
public sealed class SystemStats : IDisposable
{
    // ---- Win32 ----
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
                     ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    /// <summary>CPU load in percent, or -1 if unknown.</summary>
    public int Cpu { get; private set; } = -1;
    /// <summary>Physical memory in use in percent, or -1 if unknown.</summary>
    public int Ram { get; private set; } = -1;
    /// <summary>GPU load in percent, or -1 if unknown / not sampled yet.</summary>
    public int Gpu => _gpu;
    /// <summary>Battery charge in percent, or -1 if this PC has no battery.</summary>
    public int Battery { get; private set; } = -1;
    /// <summary>True while plugged in.</summary>
    public bool Charging { get; private set; }

    long _idle0, _kernel0, _user0;
    bool _haveCpuBaseline;

    /// <summary>Refreshes CPU, RAM and battery. Cheap enough to call every second.</summary>
    public void Update()
    {
        try
        {
            if (GetSystemTimes(out long idle, out long kernel, out long user))
            {
                if (_haveCpuBaseline)
                {
                    long dIdle = idle - _idle0, dTotal = (kernel - _kernel0) + (user - _user0);
                    if (dTotal > 0) Cpu = (int)Math.Round(Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100));
                }
                _idle0 = idle; _kernel0 = kernel; _user0 = user;
                _haveCpuBaseline = true;
            }
        }
        catch { Cpu = -1; }

        try
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref m)) Ram = (int)m.dwMemoryLoad;
        }
        catch { Ram = -1; }

        try
        {
            if (GetSystemPowerStatus(out var p))
            {
                bool noBattery = (p.BatteryFlag & 128) != 0 || p.BatteryLifePercent == 255;
                Battery = noBattery ? -1 : p.BatteryLifePercent;
                Charging = p.ACLineStatus == 1;
            }
        }
        catch { Battery = -1; }
    }

    // ---- GPU ----
    int _gpu = -1;
    int _gpuBusy;
    DateTime _gpuListRefresh = DateTime.MinValue;
    readonly Dictionary<string, (string Group, PerformanceCounter Counter)> _counters = new();

    /// <summary>Starts a GPU sample on a background thread (ignored if one is already running).</summary>
    public void PollGpu()
    {
        if (Interlocked.Exchange(ref _gpuBusy, 1) == 1) return;
        Task.Run(() =>
        {
            try { ReadGpu(); }
            catch { _gpu = -1; }
            finally { Volatile.Write(ref _gpuBusy, 0); }
        });
    }

    void ReadGpu()
    {
        lock (_counters)
        {
            if ((DateTime.UtcNow - _gpuListRefresh).TotalSeconds > 15) RefreshCounters();

            // Add up each engine type per physical GPU, then take the busiest one (like Task Manager).
            var sums = new Dictionary<string, double>();
            foreach (var (group, counter) in _counters.Values)
            {
                try { sums[group] = sums.GetValueOrDefault(group) + counter.NextValue(); }
                catch { /* instance went away */ }
            }
            _gpu = sums.Count == 0 ? -1 : (int)Math.Round(Math.Min(100, sums.Values.Max()));
        }
    }

    void RefreshCounters()
    {
        _gpuListRefresh = DateTime.UtcNow;
        var names = new PerformanceCounterCategory("GPU Engine").GetInstanceNames().ToHashSet();

        foreach (var gone in _counters.Keys.Where(k => !names.Contains(k)).ToList())
        {
            _counters[gone].Counter.Dispose();
            _counters.Remove(gone);
        }

        foreach (var name in names)
        {
            if (_counters.ContainsKey(name)) continue;
            // e.g. pid_1234_luid_0x00000000_0x0000A1B2_phys_0_eng_0_engtype_3D
            int et = name.IndexOf("engtype_", StringComparison.Ordinal);
            int luid = name.IndexOf("_luid_", StringComparison.Ordinal);
            int eng = name.IndexOf("_eng_", StringComparison.Ordinal);
            if (et < 0 || luid < 0 || eng < luid) continue;
            string group = name[luid..eng] + "|" + name[(et + 8)..];
            try
            {
                _counters[name] = (group, new PerformanceCounter("GPU Engine", "Utilization Percentage", name, true));
            }
            catch { /* skip instances we can't open */ }
        }
    }

    /// <summary>Releases the GPU counters (call when GPU is no longer shown).</summary>
    public void ReleaseGpu()
    {
        if (_counters.Count == 0 && _gpu == -1) return;
        lock (_counters)
        {
            foreach (var c in _counters.Values) c.Counter.Dispose();
            _counters.Clear();
            _gpuListRefresh = DateTime.MinValue;
            _gpu = -1;
        }
    }

    public void Dispose() => ReleaseGpu();
}
