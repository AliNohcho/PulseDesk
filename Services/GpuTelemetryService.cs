using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using PulseDesk.Models;

namespace PulseDesk.Services
{
    public class GpuTelemetryService : IDisposable
    {
        // AMD ADL2 constants (adl_defines.h)
        private const int ADL_OK = 0;
        private const int ADL_PMLOG_MAX_SENSORS = 256;
        private const int ADL_PMLOG_CLK_GFXCLK = 1;
        private const int ADL_PMLOG_CLK_MEMCLK = 2;
        private const int ADL_PMLOG_TEMPERATURE_EDGE = 8;
        private const int ADL_PMLOG_TEMPERATURE_MEM = 9;
        private const int ADL_PMLOG_FAN_RPM = 14;
        private const int ADL_PMLOG_FAN_PERCENTAGE = 15;
        private const int ADL_PMLOG_INFO_ACTIVITY_GFX = 19;
        private const int ADL_PMLOG_ASIC_POWER = 23;
        private const int ADL_PMLOG_TEMPERATURE_HOTSPOT = 27;
        private const int ADL_PMLOG_TEMPERATURE_SOC = 29;
        private const int ADL_PMLOG_GFX_POWER = 30;
        private const int ADL_PMLOG_TEMPERATURE_CPU = 32;
        private const int ADL_PMLOG_BOARD_POWER = 73;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr AdlMallocDelegate(int size);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct AdapterInfo
        {
            public int iSize;
            public int iAdapterIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strUDID;
            public int iBusNumber;
            public int iDeviceNumber;
            public int iFunctionNumber;
            public int iVendorID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAdapterName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDisplayName;
            public int iPresent;
            public int iExist;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDriverPath;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDriverPathExt;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strPNPString;
            public int iOSDisplayIndex;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ADLSingleSensorData
        {
            public int supported;
            public int value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ADLPMLogDataOutput
        {
            public int size;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = ADL_PMLOG_MAX_SENSORS)]
            public ADLSingleSensorData[] sensors;
        }

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Main_Control_Create(AdlMallocDelegate callback, int enumConnectedAdapters, out IntPtr context);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Main_Control_Destroy(IntPtr context);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr context, out int numAdapters);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr context, [In, Out] AdapterInfo[] info, int inputSize);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_New_QueryPMLogData_Get(IntPtr context, int adapterIndex, ref ADLPMLogDataOutput dataOutput);

        private const uint PDH_FMT_DOUBLE = 0x00000200;

        [StructLayout(LayoutKind.Explicit, Size = 16)]
        private struct PDH_FMT_COUNTERVALUE
        {
            [FieldOffset(0)] public int CStatus;
            [FieldOffset(8)] public double DoubleValue;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhOpenQuery(IntPtr szDataSource, IntPtr dwUserData, out IntPtr phQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhAddEnglishCounter(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhExpandWildCardPath(IntPtr szDataSource, string szWildCardPath, IntPtr mszExpandedPathList, ref uint pcchPathListLength, uint dwFlags);

        [DllImport("pdh.dll")]
        private static extern int PdhCollectQueryData(IntPtr hQuery);

        [DllImport("pdh.dll")]
        private static extern int PdhGetFormattedCounterValue(IntPtr hCounter, uint dwFormat, out uint lpdwType, out PDH_FMT_COUNTERVALUE pValue);

        [DllImport("pdh.dll")]
        private static extern int PdhCloseQuery(IntPtr hQuery);

        private IntPtr _adlContext = IntPtr.Zero;
        private readonly AdlMallocDelegate _adlMalloc;
        private int _adlAdapterIndex = -1;
        private int _adlApuAdapterIndex = -1;
        private bool _apuUsesSocTemp;
        private DateTime _lastCpuTempSampleUtc = DateTime.MinValue;
        private int? _cachedCpuTempC;
        private string _cachedCpuTempSource;
        private string _gpuName = "GPU";
        private double _vramTotalGb;
        private ADLPMLogDataOutput _adlOutData;
        private readonly GpuStats _reusableStats = new GpuStats();

        private IntPtr _pdhQuery = IntPtr.Zero;
        private IntPtr[] _pdhVramCounters = new IntPtr[0];
        private IntPtr[] _pdhThermalCounters = new IntPtr[0];
        private IntPtr _pdhGpuUsageCounter = IntPtr.Zero;
        private bool _disposed;

        public GpuTelemetryService()
        {
            _adlMalloc = new AdlMallocDelegate(AdlAlloc);
            _adlOutData = new ADLPMLogDataOutput
            {
                size = Marshal.SizeOf(typeof(ADLPMLogDataOutput)),
                sensors = new ADLSingleSensorData[ADL_PMLOG_MAX_SENSORS]
            };
            DetectPrimaryGpuFromRegistry();
            InitAdl();
            InitPdhCounters();
        }

        private static IntPtr AdlAlloc(int size)
        {
            return Marshal.AllocHGlobal(size);
        }

        private void DetectPrimaryGpuFromRegistry()
        {
            // Read GPU name and exact 64-bit VRAM size from Display Class registry without loading DXGI/Direct3D drivers
            try
            {
                const string displayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (var root = Registry.LocalMachine.OpenSubKey(displayClassKey))
                {
                    if (root == null) return;
                    ulong bestVram = 0;
                    foreach (string subName in root.GetSubKeyNames())
                    {
                        if (subName.Length != 4) continue;
                        try
                        {
                            using (var sub = root.OpenSubKey(subName))
                            {
                                if (sub == null) continue;
                                string desc = sub.GetValue("DriverDesc") as string;
                                if (string.IsNullOrWhiteSpace(desc)) continue;

                                ulong vramBytes = 0;
                                object qwObj = sub.GetValue("HardwareInformation.qwMemorySize");
                                if (qwObj is long)
                                    vramBytes = (ulong)(long)qwObj;
                                else if (qwObj is int)
                                    vramBytes = (ulong)(uint)(int)qwObj;
                                else
                                {
                                    object memObj = sub.GetValue("HardwareInformation.MemorySize");
                                    if (memObj is int)
                                        vramBytes = (uint)(int)memObj;
                                    else if (memObj is byte[] && ((byte[])memObj).Length >= 4)
                                        vramBytes = BitConverter.ToUInt32((byte[])memObj, 0);
                                }

                                if (vramBytes >= bestVram)
                                {
                                    bestVram = vramBytes;
                                    _gpuName = desc.Trim();
                                    _vramTotalGb = vramBytes / (1024.0 * 1024.0 * 1024.0);
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private void InitAdl()
        {
            try
            {
                IntPtr ctx;
                if (ADL2_Main_Control_Create(_adlMalloc, 1, out ctx) != ADL_OK || ctx == IntPtr.Zero)
                    return;

                _adlContext = ctx;
                int count;
                if (ADL2_Adapter_NumberOfAdapters_Get(_adlContext, out count) != ADL_OK || count <= 0)
                    return;

                var infos = new AdapterInfo[count];
                int structSize = Marshal.SizeOf(typeof(AdapterInfo));
                for (int i = 0; i < count; i++)
                    infos[i].iSize = structSize;

                if (ADL2_Adapter_AdapterInfo_Get(_adlContext, infos, structSize * count) != ADL_OK)
                    return;

                int fallbackIdx = -1;
                for (int i = 0; i < count; i++)
                {
                    if (infos[i].iPresent == 0) continue;
                    string name = infos[i].strAdapterName ?? "";
                    if (fallbackIdx < 0)
                        fallbackIdx = infos[i].iAdapterIndex;

                    if (!string.IsNullOrEmpty(_gpuName) &&
                        name.IndexOf(_gpuName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _adlAdapterIndex = infos[i].iAdapterIndex;
                        break;
                    }
                    if (name.IndexOf("RX ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("GRE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("XT", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _adlAdapterIndex = infos[i].iAdapterIndex;
                        if (string.IsNullOrEmpty(_gpuName) || _gpuName == "GPU")
                            _gpuName = name.Trim();
                        break;
                    }
                }

                if (_adlAdapterIndex < 0)
                    _adlAdapterIndex = fallbackIdx;

                // Probe unique present adapters once for CPU (sensor 32) or Ryzen SoC (sensor 29) temperature
                var seenUdids = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int socCandidate = -1;
                for (int i = 0; i < count; i++)
                {
                    if (infos[i].iPresent == 0) continue;
                    string udidKey = (infos[i].strUDID ?? "") + "|" + (infos[i].strAdapterName ?? "");
                    if (!seenUdids.Add(udidKey)) continue;

                    if (ADL2_New_QueryPMLogData_Get(_adlContext, infos[i].iAdapterIndex, ref _adlOutData) != ADL_OK ||
                        _adlOutData.sensors == null)
                        continue;

                    if (_adlOutData.sensors[ADL_PMLOG_TEMPERATURE_CPU].supported != 0 &&
                        _adlOutData.sensors[ADL_PMLOG_TEMPERATURE_CPU].value > 0 &&
                        _adlOutData.sensors[ADL_PMLOG_TEMPERATURE_CPU].value < 125)
                    {
                        _adlApuAdapterIndex = infos[i].iAdapterIndex;
                        _apuUsesSocTemp = false;
                        break;
                    }
                    if (socCandidate < 0 &&
                        _adlOutData.sensors[ADL_PMLOG_TEMPERATURE_SOC].supported != 0 &&
                        _adlOutData.sensors[ADL_PMLOG_TEMPERATURE_SOC].value > 0 &&
                        _adlOutData.sensors[ADL_PMLOG_TEMPERATURE_SOC].value < 125)
                    {
                        socCandidate = infos[i].iAdapterIndex;
                    }
                }
                if (_adlApuAdapterIndex < 0 && socCandidate >= 0)
                {
                    _adlApuAdapterIndex = socCandidate;
                    _apuUsesSocTemp = true;
                }
            }
            catch
            {
                _adlContext = IntPtr.Zero;
                _adlAdapterIndex = -1;
            }
        }

        private void InitPdhCounters()
        {
            try
            {
                if (PdhOpenQuery(IntPtr.Zero, IntPtr.Zero, out _pdhQuery) != 0 || _pdhQuery == IntPtr.Zero)
                    return;

                string[] paths = ExpandPdhWildcard(@"\GPU Adapter Memory(*)\Dedicated Usage");
                if (paths.Length > 0)
                {
                    var list = new System.Collections.Generic.List<IntPtr>();
                    for (int i = 0; i < paths.Length; i++)
                    {
                        IntPtr c;
                        if (PdhAddEnglishCounter(_pdhQuery, paths[i], IntPtr.Zero, out c) == 0 && c != IntPtr.Zero)
                            list.Add(c);
                    }
                    _pdhVramCounters = list.ToArray();
                }

                if (_adlAdapterIndex < 0)
                    PdhAddEnglishCounter(_pdhQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _pdhGpuUsageCounter);

                if (_adlApuAdapterIndex < 0)
                {
                    string[] tPaths = ExpandPdhWildcard(@"\Thermal Zone Information(*)\Temperature");
                    if (tPaths.Length > 0)
                    {
                        var tList = new System.Collections.Generic.List<IntPtr>();
                        for (int i = 0; i < tPaths.Length; i++)
                        {
                            IntPtr tc;
                            if (PdhAddEnglishCounter(_pdhQuery, tPaths[i], IntPtr.Zero, out tc) == 0 && tc != IntPtr.Zero)
                                tList.Add(tc);
                        }
                        _pdhThermalCounters = tList.ToArray();
                    }
                }

                PdhCollectQueryData(_pdhQuery);
            }
            catch
            {
                ClosePdh();
            }
        }

        private static string[] ExpandPdhWildcard(string pattern)
        {
            uint len = 0;
            PdhExpandWildCardPath(IntPtr.Zero, pattern, IntPtr.Zero, ref len, 0);
            if (len == 0) return new string[0];

            IntPtr buf = Marshal.AllocHGlobal((int)(len * 2));
            try
            {
                if (PdhExpandWildCardPath(IntPtr.Zero, pattern, buf, ref len, 0) != 0)
                    return new string[0];

                var list = new System.Collections.Generic.List<string>();
                long ptr = buf.ToInt64();
                while (true)
                {
                    string s = Marshal.PtrToStringUni(new IntPtr(ptr));
                    if (string.IsNullOrEmpty(s)) break;
                    list.Add(s);
                    ptr += (s.Length + 1) * 2;
                }
                return list.ToArray();
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        private void ClosePdh()
        {
            if (_pdhQuery != IntPtr.Zero)
            {
                try { PdhCloseQuery(_pdhQuery); } catch { }
                _pdhQuery = IntPtr.Zero;
                _pdhVramCounters = new IntPtr[0];
                _pdhThermalCounters = new IntPtr[0];
                _pdhGpuUsageCounter = IntPtr.Zero;
            }
        }

        public GpuStats Collect()
        {
            return Collect(true, true, true);
        }

        public GpuStats Collect(bool includeGpuMetrics, bool includeVram, bool includeCpuTemp)
        {
            var stats = _reusableStats;
            stats.IsAvailable = !string.IsNullOrEmpty(_gpuName);
            stats.Name = _gpuName;
            stats.VramTotalGb = _vramTotalGb;
            stats.UsagePercent = 0;
            stats.EdgeTempC = null;
            stats.HotspotTempC = null;
            stats.MemoryTempC = null;
            stats.CoreClockMhz = null;
            stats.MemoryClockMhz = null;
            stats.FanRpm = null;
            stats.FanPercent = null;
            stats.PowerWatts = null;
            stats.VramUsedGb = 0;

            bool needPdhVram = includeGpuMetrics && includeVram && _pdhVramCounters.Length > 0;
            bool needPdhGpu = includeGpuMetrics && _adlAdapterIndex < 0 && _pdhGpuUsageCounter != IntPtr.Zero;
            bool needPdhTherm = includeCpuTemp && _adlApuAdapterIndex < 0 && _pdhThermalCounters.Length > 0 &&
                                (DateTime.UtcNow - _lastCpuTempSampleUtc).TotalSeconds >= 2.0;

            double pdhFallbackUsage = 0;
            if (_pdhQuery != IntPtr.Zero && (needPdhVram || needPdhGpu || needPdhTherm))
            {
                try
                {
                    if (PdhCollectQueryData(_pdhQuery) == 0)
                    {
                        if (needPdhVram)
                        {
                            double maxVramBytes = 0;
                            for (int i = 0; i < _pdhVramCounters.Length; i++)
                            {
                                uint type;
                                PDH_FMT_COUNTERVALUE val;
                                if (PdhGetFormattedCounterValue(_pdhVramCounters[i], PDH_FMT_DOUBLE, out type, out val) == 0 && val.CStatus == 0)
                                {
                                    if (val.DoubleValue > maxVramBytes)
                                        maxVramBytes = val.DoubleValue;
                                }
                            }
                            stats.VramUsedGb = Math.Max(0.0, maxVramBytes / (1024.0 * 1024.0 * 1024.0));
                        }

                        if (needPdhGpu)
                        {
                            uint type;
                            PDH_FMT_COUNTERVALUE val;
                            if (PdhGetFormattedCounterValue(_pdhGpuUsageCounter, PDH_FMT_DOUBLE, out type, out val) == 0 && val.CStatus == 0)
                                pdhFallbackUsage = Math.Min(100.0, Math.Max(0.0, val.DoubleValue));
                        }

                        if (needPdhTherm)
                        {
                            int maxTempC = 0;
                            for (int i = 0; i < _pdhThermalCounters.Length; i++)
                            {
                                uint type;
                                PDH_FMT_COUNTERVALUE val;
                                if (PdhGetFormattedCounterValue(_pdhThermalCounters[i], PDH_FMT_DOUBLE, out type, out val) == 0 && val.CStatus == 0)
                                {
                                    int c = (int)Math.Round(val.DoubleValue - 273.15);
                                    if (c > maxTempC && c < 125)
                                        maxTempC = c;
                                }
                            }
                            _lastCpuTempSampleUtc = DateTime.UtcNow;
                            if (maxTempC > 0)
                            {
                                _cachedCpuTempC = maxTempC;
                                _cachedCpuTempSource = "cpu_temp_tip_acpi";
                            }
                            else
                            {
                                _cachedCpuTempC = null;
                                _cachedCpuTempSource = null;
                            }
                        }
                    }
                }
                catch { }
            }

            if (includeGpuMetrics)
            {
                bool gotAdlUsage = false;
                if (_adlContext != IntPtr.Zero && _adlAdapterIndex >= 0)
                {
                    try
                    {
                        if (ADL2_New_QueryPMLogData_Get(_adlContext, _adlAdapterIndex, ref _adlOutData) == ADL_OK &&
                            _adlOutData.sensors != null)
                        {
                            stats.IsAvailable = true;
                            var s = _adlOutData.sensors;
                            if (s[ADL_PMLOG_INFO_ACTIVITY_GFX].supported != 0)
                            {
                                stats.UsagePercent = Math.Min(100, Math.Max(0, s[ADL_PMLOG_INFO_ACTIVITY_GFX].value));
                                gotAdlUsage = true;
                            }
                            if (s[ADL_PMLOG_TEMPERATURE_EDGE].supported != 0)
                                stats.EdgeTempC = s[ADL_PMLOG_TEMPERATURE_EDGE].value;
                            if (s[ADL_PMLOG_TEMPERATURE_HOTSPOT].supported != 0)
                                stats.HotspotTempC = s[ADL_PMLOG_TEMPERATURE_HOTSPOT].value;
                            if (s[ADL_PMLOG_TEMPERATURE_MEM].supported != 0)
                                stats.MemoryTempC = s[ADL_PMLOG_TEMPERATURE_MEM].value;
                            if (s[ADL_PMLOG_CLK_GFXCLK].supported != 0)
                                stats.CoreClockMhz = s[ADL_PMLOG_CLK_GFXCLK].value;
                            if (s[ADL_PMLOG_CLK_MEMCLK].supported != 0)
                                stats.MemoryClockMhz = s[ADL_PMLOG_CLK_MEMCLK].value;
                            if (s[ADL_PMLOG_FAN_RPM].supported != 0)
                                stats.FanRpm = s[ADL_PMLOG_FAN_RPM].value;
                            if (s[ADL_PMLOG_FAN_PERCENTAGE].supported != 0)
                                stats.FanPercent = s[ADL_PMLOG_FAN_PERCENTAGE].value;
                            if (s[ADL_PMLOG_BOARD_POWER].supported != 0 && s[ADL_PMLOG_BOARD_POWER].value > 0)
                                stats.PowerWatts = s[ADL_PMLOG_BOARD_POWER].value;
                            else if (s[ADL_PMLOG_ASIC_POWER].supported != 0)
                                stats.PowerWatts = s[ADL_PMLOG_ASIC_POWER].value;
                            else if (s[ADL_PMLOG_GFX_POWER].supported != 0)
                                stats.PowerWatts = s[ADL_PMLOG_GFX_POWER].value;
                        }
                    }
                    catch { }
                }

                if (!gotAdlUsage)
                    stats.UsagePercent = pdhFallbackUsage;
            }

            if (includeCpuTemp && _adlContext != IntPtr.Zero && _adlApuAdapterIndex >= 0)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastCpuTempSampleUtc).TotalSeconds >= 2.0)
                {
                    _lastCpuTempSampleUtc = now;
                    try
                    {
                        if (ADL2_New_QueryPMLogData_Get(_adlContext, _adlApuAdapterIndex, ref _adlOutData) == ADL_OK &&
                            _adlOutData.sensors != null)
                        {
                            int idx = _apuUsesSocTemp ? ADL_PMLOG_TEMPERATURE_SOC : ADL_PMLOG_TEMPERATURE_CPU;
                            if (_adlOutData.sensors[idx].supported != 0)
                            {
                                int t = _adlOutData.sensors[idx].value;
                                if (t > 0 && t < 125)
                                {
                                    _cachedCpuTempC = t;
                                    _cachedCpuTempSource = _apuUsesSocTemp ? "cpu_temp_tip_soc" : "cpu_temp_tip_cpu";
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            stats.CpuTempC = includeCpuTemp ? _cachedCpuTempC : null;
            stats.CpuTempIsSoc = _apuUsesSocTemp;
            stats.CpuTempSource = _cachedCpuTempSource;
            return stats;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_adlContext != IntPtr.Zero)
            {
                try { ADL2_Main_Control_Destroy(_adlContext); }
                catch { }
                _adlContext = IntPtr.Zero;
            }
            ClosePdh();
        }
    }
}
