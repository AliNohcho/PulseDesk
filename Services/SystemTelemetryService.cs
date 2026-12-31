using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PulseDesk.Models;

namespace PulseDesk.Services
{
    public class SystemTelemetryService : IDisposable
    {
        private static readonly Guid GuidPowerSaver = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a");
        private static readonly Guid GuidBalanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        private static readonly Guid GuidHighPerf = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasCpuSample;

        private readonly string _cpuName;
        private readonly int _logicalCores;
        private readonly Win32Native.PROCESSOR_POWER_INFORMATION[] _powerInfoBuf;

        private DateTime _lastDriveSample = DateTime.MinValue;
        private List<DriveStats> _cachedDrives = new List<DriveStats>();

        // Reusable unmanaged buffer for zero-handle NtQuerySystemInformation(5)
        private IntPtr _procBuf = IntPtr.Zero;
        private int _procBufSize;
        private DateTime _lastTopProcSample = DateTime.MinValue;
        private Dictionary<int, long> _prevProcCpu100ns = new Dictionary<int, long>();
        private Dictionary<int, long> _nextProcCpu100ns = new Dictionary<int, long>();
        private DateTime _prevProcSampleTime = DateTime.MinValue;
        private List<TopProcessInfo> _cachedTopProcesses = new List<TopProcessInfo>();
        private readonly SystemStats _reusableStats = new SystemStats();
        private bool _disposed;

        public SystemTelemetryService()
        {
            _logicalCores = Math.Max(1, Environment.ProcessorCount);
            _powerInfoBuf = new Win32Native.PROCESSOR_POWER_INFORMATION[_logicalCores];
            _cpuName = ReadCpuName();
            SampleCpuDelta();
        }

        private static string ReadCpuName()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (key != null)
                    {
                        string val = key.GetValue("ProcessorNameString") as string;
                        if (!string.IsNullOrWhiteSpace(val))
                            return val.Trim();
                    }
                }
            }
            catch { }
            return "Processeur x64";
        }

        public SystemStats Collect(bool includeCpu, bool includeRam, bool includeDrives, bool includeTopProcesses)
        {
            return Collect(includeCpu, includeCpu, includeRam, includeDrives, includeTopProcesses);
        }

        public SystemStats Collect(bool includeCpu, bool includeCpuFreq, bool includeRam, bool includeDrives, bool includeTopProcesses)
        {
            var stats = _reusableStats;
            stats.CpuName = _cpuName;
            stats.CpuLogicalCores = _logicalCores;
            stats.Uptime = TimeSpan.FromMilliseconds(Win32Native.GetTickCount64());

            if (includeCpu)
            {
                stats.CpuUsagePercent = SampleCpuDelta();
                if (includeCpuFreq)
                    SampleCpuFrequency(stats);
            }

            if (includeRam)
                SampleMemory(stats);

            if (includeDrives)
                stats.Drives = SampleDrives();

            if (includeTopProcesses)
                stats.TopProcesses = SampleTopProcesses();

            return stats;
        }

        public SystemStats Collect(bool includeDrives, bool includeTopProcesses)
        {
            return Collect(true, true, includeDrives, includeTopProcesses);
        }

        private double SampleCpuDelta()
        {
            Win32Native.FILETIME idleFt, kernelFt, userFt;
            if (!Win32Native.GetSystemTimes(out idleFt, out kernelFt, out userFt))
                return 0;

            ulong idle = idleFt.ToUInt64();
            ulong kernel = kernelFt.ToUInt64();
            ulong user = userFt.ToUInt64();

            if (!_hasCpuSample)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasCpuSample = true;
                return 0;
            }

            ulong idleDiff = idle >= _prevIdle ? idle - _prevIdle : 0;
            ulong kernelDiff = kernel >= _prevKernel ? kernel - _prevKernel : 0;
            ulong userDiff = user >= _prevUser ? user - _prevUser : 0;

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;

            ulong total = kernelDiff + userDiff;
            if (total == 0)
                return 0;

            double busy = total > idleDiff ? (double)(total - idleDiff) : 0.0;
            double pct = (busy / total) * 100.0;
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;
            return pct;
        }

        private void SampleCpuFrequency(SystemStats stats)
        {
            try
            {
                uint sz = (uint)(Marshal.SizeOf(typeof(Win32Native.PROCESSOR_POWER_INFORMATION)) * _logicalCores);
                uint rc = Win32Native.CallNtPowerInformation(Win32Native.ProcessorInformation, IntPtr.Zero, 0, _powerInfoBuf, sz);
                if (rc == 0 && _powerInfoBuf.Length > 0)
                {
                    ulong sumCur = 0;
                    uint maxMhz = 0;
                    for (int i = 0; i < _powerInfoBuf.Length; i++)
                    {
                        sumCur += _powerInfoBuf[i].CurrentMhz;
                        if (_powerInfoBuf[i].MaxMhz > maxMhz) maxMhz = _powerInfoBuf[i].MaxMhz;
                    }
                    stats.CpuCurrentMhz = (uint)(sumCur / (ulong)_powerInfoBuf.Length);
                    stats.CpuMaxMhz = maxMhz;
                }
            }
            catch { }
        }

        private static void SampleMemory(SystemStats stats)
        {
            var mem = new Win32Native.MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(Win32Native.MEMORYSTATUSEX));
            if (Win32Native.GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
            {
                double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                double availGb = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                double usedGb = Math.Max(0, totalGb - availGb);
                stats.RamTotalGb = totalGb;
                stats.RamUsedGb = usedGb;
                stats.RamUsagePercent = (usedGb / totalGb) * 100.0;
            }
        }

        private List<DriveStats> SampleDrives()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastDriveSample).TotalSeconds < 8.0 && _cachedDrives.Count > 0)
                return _cachedDrives;

            _lastDriveSample = now;
            var list = new List<DriveStats>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0)
                        continue;

                    double totalGb = d.TotalSize / (1024.0 * 1024.0 * 1024.0);
                    double freeGb = d.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                    double usedGb = Math.Max(0, totalGb - freeGb);
                    list.Add(new DriveStats
                    {
                        Name = d.Name.TrimEnd('\\'),
                        VolumeLabel = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "" : d.VolumeLabel,
                        TotalGb = totalGb,
                        FreeGb = freeGb,
                        UsedGb = usedGb,
                        UsedPercent = (usedGb / totalGb) * 100.0
                    });
                }
            }
            catch { }
            _cachedDrives = list;
            return _cachedDrives;
        }

        private List<TopProcessInfo> SampleTopProcesses()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastTopProcSample).TotalSeconds < 2.5 && _cachedTopProcesses.Count > 0)
                return _cachedTopProcesses;

            _lastTopProcSample = now;
            double elapsed100ns = _prevProcSampleTime == DateTime.MinValue ? 0 : (now - _prevProcSampleTime).Ticks;

            try
            {
                if (_procBuf == IntPtr.Zero)
                {
                    _procBufSize = 256 * 1024;
                    _procBuf = Marshal.AllocHGlobal(_procBufSize);
                }

                int needed;
                int tries = 0;
                const int STATUS_INFO_LENGTH_MISMATCH = unchecked((int)0xC0000004);
                while (Win32Native.NtQuerySystemInformation(5, _procBuf, _procBufSize, out needed) == STATUS_INFO_LENGTH_MISMATCH)
                {
                    if (++tries >= 6 || needed <= 0 || needed > 64 * 1024 * 1024)
                        return _cachedTopProcesses;
                    Marshal.FreeHGlobal(_procBuf);
                    _procBufSize = needed + 65536;
                    _procBuf = Marshal.AllocHGlobal(_procBufSize);
                }

                _nextProcCpu100ns.Clear();
                TopProcessInfo t1 = null, t2 = null, t3 = null;

                long baseAddr = _procBuf.ToInt64();
                int offset = 0;
                while (true)
                {
                    IntPtr cur = new IntPtr(baseAddr + offset);
                    int nextOffset = Marshal.ReadInt32(cur, 0);
                    long pid = Marshal.ReadIntPtr(cur, 80).ToInt64();

                    if (pid > 4)
                    {
                        long cpu100ns = Marshal.ReadInt64(cur, 40) + Marshal.ReadInt64(cur, 48);
                        long privBytes = Marshal.ReadInt64(cur, 8);
                        ushort nameLen = (ushort)Marshal.ReadInt16(cur, 56);
                        IntPtr namePtr = Marshal.ReadIntPtr(cur, 64);

                        int ipid = (int)pid;
                        _nextProcCpu100ns[ipid] = cpu100ns;

                        double cpuPct = 0;
                        long prevCpu;
                        if (elapsed100ns > 1000000 && _prevProcCpu100ns.TryGetValue(ipid, out prevCpu))
                        {
                            long dCpu = cpu100ns - prevCpu;
                            if (dCpu > 0)
                                cpuPct = (dCpu / (elapsed100ns * _logicalCores)) * 100.0;
                            if (cpuPct > 100.0) cpuPct = 100.0;
                        }

                        double memMb = Math.Max(0, privBytes / (1024.0 * 1024.0));

                        // Rank score before allocating name strings or TopProcessInfo instances
                        bool qualifies = t1 == null || t2 == null || t3 == null ||
                                         IsBetterCandidate(cpuPct, memMb, t3);
                        if (qualifies)
                        {
                            string procName = (nameLen > 0 && namePtr != IntPtr.Zero)
                                ? Marshal.PtrToStringUni(namePtr, nameLen / 2)
                                : "Process";
                            if (procName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                procName = procName.Substring(0, procName.Length - 4);

                            var candidate = new TopProcessInfo
                            {
                                Pid = ipid,
                                Name = procName,
                                CpuPercent = cpuPct,
                                MemoryMb = memMb
                            };

                            InsertTop3(ref t1, ref t2, ref t3, candidate);
                        }
                    }

                    if (nextOffset == 0) break;
                    offset += nextOffset;
                }

                var tmp = _prevProcCpu100ns;
                _prevProcCpu100ns = _nextProcCpu100ns;
                _nextProcCpu100ns = tmp;
                _prevProcSampleTime = now;

                var top = new List<TopProcessInfo>(3);
                if (t1 != null) top.Add(t1);
                if (t2 != null) top.Add(t2);
                if (t3 != null) top.Add(t3);
                _cachedTopProcesses = top;
            }
            catch { }

            return _cachedTopProcesses;
        }

        private static void InsertTop3(ref TopProcessInfo t1, ref TopProcessInfo t2, ref TopProcessInfo t3, TopProcessInfo c)
        {
            if (IsBetter(c, t1)) { t3 = t2; t2 = t1; t1 = c; }
            else if (IsBetter(c, t2)) { t3 = t2; t2 = c; }
            else if (IsBetter(c, t3)) { t3 = c; }
        }

        private static bool IsBetter(TopProcessInfo a, TopProcessInfo b)
        {
            if (b == null) return true;
            if (Math.Abs(a.CpuPercent - b.CpuPercent) > 0.05)
                return a.CpuPercent > b.CpuPercent;
            return a.MemoryMb > b.MemoryMb;
        }

        private static bool IsBetterCandidate(double cpuPct, double memMb, TopProcessInfo b)
        {
            if (b == null) return true;
            if (Math.Abs(cpuPct - b.CpuPercent) > 0.05)
                return cpuPct > b.CpuPercent;
            return memMb > b.MemoryMb;
        }

        public static int GetActivePowerPlanMode()
        {
            try
            {
                IntPtr pGuid;
                if (Win32Native.PowerGetActiveScheme(IntPtr.Zero, out pGuid) == 0 && pGuid != IntPtr.Zero)
                {
                    var g = (Guid)Marshal.PtrToStructure(pGuid, typeof(Guid));
                    Win32Native.LocalFree(pGuid);
                    if (g == GuidPowerSaver) return 0;
                    if (g == GuidHighPerf) return 2;
                    return 1;
                }
            }
            catch { }
            return 1;
        }

        public static bool SetPowerPlanMode(int mode)
        {
            try
            {
                Guid g = mode == 0 ? GuidPowerSaver : (mode == 2 ? GuidHighPerf : GuidBalanced);
                return Win32Native.PowerSetActiveScheme(IntPtr.Zero, ref g) == 0;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsForegroundFullscreen()
        {
            try
            {
                int quns;
                if (Win32Native.SHQueryUserNotificationState(out quns) == 0)
                {
                    return quns == Win32Native.QUNS_BUSY ||
                           quns == Win32Native.QUNS_RUNNING_D3D_FULL_SCREEN ||
                           quns == Win32Native.QUNS_PRESENTATION_MODE;
                }
            }
            catch { }
            return false;
        }

        // Detects both exclusive D3D fullscreen AND borderless windowed fullscreen apps/games on ANY monitor
        public static bool IsAnyFullscreenWindowActive()
        {
            if (IsForegroundFullscreen())
                return true;

            try
            {
                IntPtr fg = Win32Native.GetForegroundWindow();
                if (fg == IntPtr.Zero || !Win32Native.IsWindowVisible(fg))
                    return false;

                var sb = new System.Text.StringBuilder(64);
                Win32Native.GetClassName(fg, sb, sb.Capacity);
                string cls = sb.ToString();
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                    return false;

                Win32Native.RECT rc;
                if (!Win32Native.GetWindowRect(fg, out rc))
                    return false;

                var scr = System.Windows.Forms.Screen.FromHandle(fg);
                if (scr != null)
                {
                    var b = scr.Bounds;
                    if (rc.left <= b.Left + 2 && rc.top <= b.Top + 2 &&
                        rc.right >= b.Right - 2 && rc.bottom >= b.Bottom - 2)
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsForegroundFullscreenOnBounds(int left, int top, int right, int bottom)
        {
            if (!IsForegroundFullscreen()) return false;
            try
            {
                IntPtr fg = Win32Native.GetForegroundWindow();
                if (fg == IntPtr.Zero) return true;
                Win32Native.RECT rc;
                if (!Win32Native.GetWindowRect(fg, out rc)) return true;

                int sw = right - left;
                int sh = bottom - top;
                if (sw <= 0 || sh <= 0) return true;

                int ix1 = Math.Max(left, rc.left);
                int iy1 = Math.Max(top, rc.top);
                int ix2 = Math.Min(right, rc.right);
                int iy2 = Math.Min(bottom, rc.bottom);
                if (ix2 <= ix1 || iy2 <= iy1) return false;

                return (ix2 - ix1) >= (int)(sw * 0.75) && (iy2 - iy1) >= (int)(sh * 0.75);
            }
            catch { return true; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_procBuf != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_procBuf);
                _procBuf = IntPtr.Zero;
            }
        }
    }
}
