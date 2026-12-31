using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using PulseDesk.Models;

namespace PulseDesk.Services
{
    public class PeripheralBatteryService
    {
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        private static readonly Regex LghubBatteryRegex = new Regex(
            "\"battery/([a-z0-9\\-_]+)/percentage\"\\s*:\\s*\\{[^}]*\"percentage\"\\s*:\\s*(\\d+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private readonly Dictionary<string, CachedPeripheral> _lastKnownCache = new Dictionary<string, CachedPeripheral>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SlotMeta> _slotMetaCache = new Dictionary<string, SlotMeta>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<byte> _activeSlotsSeen = new HashSet<byte> { 1, 2 };
        private readonly object _sync = new object();
        private bool _cacheLoaded;
        private int _scanCount;

        private DateTime _lghubLastWriteUtc = DateTime.MinValue;
        private readonly List<CachedPeripheral> _lghubCachedEntries = new List<CachedPeripheral>();

        public PeripheralBatteryService()
        {
            LoadDiskCache();
        }

        public List<PeripheralBatteryInfo> ScanAll(bool hideDisconnected)
        {
            _scanCount++;
            var results = new List<PeripheralBatteryInfo>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            List<HidInterfaceMatch> allHid = null;
            try { allHid = EnumerateTargetHidInterfaces(); } catch { }

            try { ScanLogitechHidPlusPlus(allHid, results, seenIds); } catch { }
            try { AppendSleepingCachedLogitech(results, seenIds); } catch { }
            try { ScanLghubFallback(results, seenIds); } catch { }
            try { ScanHyperXCloudIII(allHid, results, seenIds); } catch { }
            try { ScanDualSense(allHid, results, seenIds); } catch { }
            try { ScanPnpBatteryDevices(results, seenIds); } catch { }
            try { ScanSystemBattery(results, seenIds); } catch { }

            bool cacheDirty = false;
            lock (_sync)
            {
                for (int i = 0; i < results.Count; i++)
                {
                    var item = results[i];
                    if (item.IsConnected && item.Percentage >= 0 && item.Percentage <= 100 && item.Source == "HID++ 2.0" && !IsGenericReceiverName(item.Name))
                    {
                        _lastKnownCache[item.Id] = new CachedPeripheral
                        {
                            Id = item.Id,
                            Name = item.Name,
                            Kind = (int)item.Kind,
                            Percentage = item.Percentage,
                            Source = item.Source
                        };
                        cacheDirty = true;
                    }
                }
            }
            if (cacheDirty) SaveDiskCache();

            if (hideDisconnected)
            {
                var filtered = new List<PeripheralBatteryInfo>();
                for (int i = 0; i < results.Count; i++)
                {
                    if (results[i].IsConnected || results[i].IsSleeping)
                        filtered.Add(results[i]);
                }
                return filtered;
            }

            return results;
        }

        private static List<HidInterfaceMatch> EnumerateTargetHidInterfaces()
        {
            var list = new List<HidInterfaceMatch>();
            Guid hidGuid;
            Win32Native.HidD_GetHidGuid(out hidGuid);

            IntPtr devInfo = Win32Native.SetupDiGetClassDevs(
                ref hidGuid, null, IntPtr.Zero,
                Win32Native.DIGCF_PRESENT | Win32Native.DIGCF_DEVICEINTERFACE);

            if (devInfo == IntPtr.Zero || devInfo == INVALID_HANDLE_VALUE)
                return list;

            int bufCap = 1024;
            IntPtr detailBuf = Marshal.AllocHGlobal(bufCap);
            try
            {
                var ifData = new Win32Native.SP_DEVICE_INTERFACE_DATA();
                ifData.cbSize = (uint)Marshal.SizeOf(typeof(Win32Native.SP_DEVICE_INTERFACE_DATA));
                uint idx = 0;

                while (Win32Native.SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, idx++, ref ifData))
                {
                    uint reqSize;
                    Win32Native.SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, IntPtr.Zero, 0, out reqSize, IntPtr.Zero);
                    if (reqSize < 6 || reqSize > 16384) continue;

                    if ((int)reqSize > bufCap)
                    {
                        Marshal.FreeHGlobal(detailBuf);
                        bufCap = (int)reqSize + 256;
                        detailBuf = Marshal.AllocHGlobal(bufCap);
                    }

                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!Win32Native.SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, detailBuf, reqSize, out reqSize, IntPtr.Zero))
                        continue;

                    string path = Marshal.PtrToStringUni(new IntPtr(detailBuf.ToInt64() + 4));
                    if (string.IsNullOrEmpty(path)) continue;

                    // Pre-filter paths by known wireless telemetry VIDs before CreateFile
                    bool isKnownVid =
                        path.IndexOf("vid_046d", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("vid&0002046d", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("vid_03f0", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("vid_054c", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("vid&0002054c", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isKnownVid) continue;

                    IntPtr h = Win32Native.CreateFile(path, 0,
                        Win32Native.FILE_SHARE_READ | Win32Native.FILE_SHARE_WRITE,
                        IntPtr.Zero, Win32Native.OPEN_EXISTING, 0, IntPtr.Zero);
                    if (h == INVALID_HANDLE_VALUE) continue;

                    try
                    {
                        var attrs = new Win32Native.HIDD_ATTRIBUTES();
                        attrs.Size = (uint)Marshal.SizeOf(typeof(Win32Native.HIDD_ATTRIBUTES));
                        if (!Win32Native.HidD_GetAttributes(h, ref attrs))
                            continue;

                        if (attrs.VendorID != 0x046D && attrs.VendorID != 0x03F0 && attrs.VendorID != 0x054C)
                            continue;

                        var sb = new StringBuilder(128);
                        string prod = "";
                        if (Win32Native.HidD_GetProductString(h, sb, 256))
                            prod = sb.ToString();

                        IntPtr ppd;
                        if (Win32Native.HidD_GetPreparsedData(h, out ppd))
                        {
                            try
                            {
                                Win32Native.HIDP_CAPS caps;
                                Win32Native.HidP_GetCaps(ppd, out caps);
                                list.Add(new HidInterfaceMatch
                                {
                                    Path = path,
                                    VendorId = attrs.VendorID,
                                    ProductId = attrs.ProductID,
                                    ProductName = prod,
                                    UsagePage = caps.UsagePage,
                                    Usage = caps.Usage,
                                    InputLen = caps.InputReportByteLength,
                                    OutputLen = caps.OutputReportByteLength
                                });
                            }
                            finally
                            {
                                Win32Native.HidD_FreePreparsedData(ppd);
                            }
                        }
                    }
                    finally
                    {
                        Win32Native.CloseHandle(h);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(detailBuf);
                Win32Native.SetupDiDestroyDeviceInfoList(devInfo);
            }

            return list;
        }

        private static byte[] HidTransact(IntPtr handle, byte[] outReport, int inLen, byte expectedReportId, int expectedDevIdx, int expectedFeatureIdx, int timeoutMs)
        {
            var ovWrite = new Win32Native.OVERLAPPED();
            ovWrite.hEvent = Win32Native.CreateEvent(IntPtr.Zero, true, false, null);
            try
            {
                uint written;
                bool wOk = Win32Native.WriteFile(handle, outReport, (uint)outReport.Length, out written, ref ovWrite);
                if (!wOk && Marshal.GetLastWin32Error() == 997) // ERROR_IO_PENDING
                {
                    if (Win32Native.WaitForSingleObject(ovWrite.hEvent, (uint)timeoutMs) != Win32Native.WAIT_OBJECT_0)
                    {
                        Win32Native.CancelIo(handle);
                        return null;
                    }
                }
            }
            finally
            {
                Win32Native.CloseHandle(ovWrite.hEvent);
            }

            for (int attempt = 0; attempt < 6; attempt++)
            {
                byte[] inBuf = new byte[inLen];
                var ovRead = new Win32Native.OVERLAPPED();
                ovRead.hEvent = Win32Native.CreateEvent(IntPtr.Zero, true, false, null);
                try
                {
                    uint read;
                    bool rOk = Win32Native.ReadFile(handle, inBuf, (uint)inLen, out read, ref ovRead);
                    if (!rOk)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != 997) return null;
                        if (Win32Native.WaitForSingleObject(ovRead.hEvent, (uint)timeoutMs) != Win32Native.WAIT_OBJECT_0)
                        {
                            Win32Native.CancelIo(handle);
                            return null;
                        }
                        Win32Native.GetOverlappedResult(handle, ref ovRead, out read, false);
                    }

                    if (read <= 0) continue;
                    if (expectedReportId != 0 && inBuf[0] != expectedReportId) continue;
                    if (expectedDevIdx >= 0 && inBuf[1] != (byte)expectedDevIdx) continue;
                    if (expectedFeatureIdx >= 0 && inBuf[2] != (byte)expectedFeatureIdx && inBuf[2] != 0xFF) continue;
                    if (expectedReportId == 0x11 && inBuf[2] != 0xFF && (inBuf[3] & 0x0F) != (outReport[3] & 0x0F)) continue;
                    return inBuf;
                }
                finally
                {
                    Win32Native.CloseHandle(ovRead.hEvent);
                }
            }
            return null;
        }

        private void ScanLogitechHidPlusPlus(List<HidInterfaceMatch> allHid, List<PeripheralBatteryInfo> results, HashSet<string> seenIds)
        {
            if (allHid == null || allHid.Count == 0) return;
            var processedReceivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var m in allHid)
            {
                if (m.VendorId != 0x046D || m.UsagePage != 0xFF00 || m.OutputLen != 20 || m.InputLen != 20)
                    continue;

                // Avoid scanning duplicate path
                if (!processedReceivers.Add(m.Path))
                    continue;

                IntPtr h = Win32Native.CreateFile(
                    m.Path,
                    Win32Native.GENERIC_READ | Win32Native.GENERIC_WRITE,
                    Win32Native.FILE_SHARE_READ | Win32Native.FILE_SHARE_WRITE,
                    IntPtr.Zero, Win32Native.OPEN_EXISTING, Win32Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);

                if (h == INVALID_HANDLE_VALUE) continue;

                try
                {
                    bool fullProbe = (_scanCount == 1 || (_scanCount % 5) == 0);
                    byte[] devIndices = fullProbe
                        ? new byte[] { 1, 2, 3, 4, 5, 6, 0xFF }
                        : BuildKnownSlotList();
                    byte[] ping = new byte[20];

                    foreach (byte devIdx in devIndices)
                    {
                        Array.Clear(ping, 0, ping.Length);
                        ping[0] = 0x11;
                        ping[1] = devIdx;
                        ping[2] = 0x00;
                        ping[3] = 0x1A; // IRoot.GetProtocolVersion, sw_id=0x0A
                        ping[6] = 0xAA;

                        byte[] pong = HidTransact(h, ping, 20, 0x11, devIdx, 0x00, 70);
                        if (pong == null)
                            continue;

                        string slotId = string.Format("logi:{0:X4}:{1}", m.ProductId, devIdx);

                        if (pong[2] == 0xFF)
                        {
                            // Paired slot is currently asleep / powered off; restore last live reading if known
                            CachedPeripheral cachedSlot = FindCachedForSlot(slotId);
                            if (cachedSlot != null && !IsGenericReceiverName(cachedSlot.Name) && seenIds.Add(slotId))
                            {
                                _activeSlotsSeen.Add(devIdx);
                                results.Add(new PeripheralBatteryInfo
                                {
                                    Id = slotId,
                                    Name = cachedSlot.Name,
                                    Kind = (PeripheralKind)cachedSlot.Kind,
                                    Percentage = cachedSlot.Percentage,
                                    IsCharging = false,
                                    IsConnected = false,
                                    IsSleeping = true,
                                    Source = cachedSlot.Source,
                                    StatusKey = "note_sleep",
                                    StatusNote = Loc.Get("note_sleep")
                                });
                            }
                            continue;
                        }

                        _activeSlotsSeen.Add(devIdx);

                        SlotMeta meta;
                        if (!_slotMetaCache.TryGetValue(slotId, out meta))
                            meta = new SlotMeta();

                        if (string.IsNullOrEmpty(meta.CleanName) || IsGenericReceiverName(meta.CleanName))
                        {
                            string devName = QueryLogitechName(h, devIdx, null);
                            if (string.IsNullOrWhiteSpace(devName) || IsGenericReceiverName(devName))
                            {
                                CachedPeripheral slotCache = FindCachedForSlot(slotId);
                                devName = (slotCache != null && !IsGenericReceiverName(slotCache.Name)) ? slotCache.Name : m.ProductName;
                            }
                            if (IsGenericReceiverName(devName))
                                continue;

                            meta.CleanName = CleanLogitechName(devName);
                            meta.Kind = QueryLogitechKind(h, devIdx, devName);
                        }

                        int pct = -1;
                        bool charging = false;
                        bool isSleeping = false;

                        byte unifiedIdx = meta.UnifiedBatIdx;
                        if (unifiedIdx == 0 && meta.LegacyBatIdx == 0)
                            unifiedIdx = QueryLogitechFeatureIndex(h, devIdx, 0x10, 0x04);

                        if (unifiedIdx != 0)
                        {
                            byte[] req = new byte[20];
                            req[0] = 0x11; req[1] = devIdx; req[2] = unifiedIdx; req[3] = 0x1A;
                            byte[] resp = HidTransact(h, req, 20, 0x11, devIdx, unifiedIdx, 140);
                            if (resp != null && resp[2] != 0xFF)
                            {
                                meta.UnifiedBatIdx = unifiedIdx;
                                pct = resp[4];
                                if (pct == 0 && resp[5] != 0)
                                    pct = MapLogitechLevelMask(resp[5]);
                                charging = (resp[6] == 1 || resp[6] == 2 || resp[6] == 3 || resp[6] == 4);
                            }
                            else
                            {
                                meta.UnifiedBatIdx = 0;
                            }
                        }

                        if (pct < 0)
                        {
                            byte legacyIdx = meta.LegacyBatIdx != 0 ? meta.LegacyBatIdx : QueryLogitechFeatureIndex(h, devIdx, 0x10, 0x00);
                            if (legacyIdx != 0)
                            {
                                byte[] req = new byte[20];
                                req[0] = 0x11; req[1] = devIdx; req[2] = legacyIdx; req[3] = 0x0A;
                                byte[] resp = HidTransact(h, req, 20, 0x11, devIdx, legacyIdx, 140);
                                if (resp != null && resp[2] != 0xFF)
                                {
                                    meta.LegacyBatIdx = legacyIdx;
                                    pct = resp[4];
                                    charging = (resp[6] == 1 || resp[6] == 2 || resp[6] == 3 || resp[6] == 4);
                                }
                                else
                                {
                                    meta.LegacyBatIdx = 0;
                                }
                            }
                        }

                        _slotMetaCache[slotId] = meta;

                        if (pct < 0 || pct > 100)
                        {
                            CachedPeripheral cached = FindCachedForSlot(slotId);
                            if (cached != null)
                            {
                                pct = cached.Percentage;
                                isSleeping = true;
                            }
                        }

                        if (pct >= 0 && pct <= 100 && seenIds.Add(slotId))
                        {
                            results.Add(new PeripheralBatteryInfo
                            {
                                Id = slotId,
                                Name = meta.CleanName,
                                Kind = meta.Kind,
                                Percentage = pct,
                                IsCharging = charging,
                                IsConnected = !isSleeping,
                                IsSleeping = isSleeping,
                                Source = "HID++ 2.0",
                                StatusKey = isSleeping ? "note_sleep" : (charging ? "note_charge" : ""),
                                StatusNote = isSleeping ? Loc.Get("note_sleep") : (charging ? Loc.Get("note_charge") : "")
                            });
                        }
                    }
                }
                finally
                {
                    Win32Native.CloseHandle(h);
                }
            }
        }

        private byte[] BuildKnownSlotList()
        {
            var list = new byte[_activeSlotsSeen.Count];
            _activeSlotsSeen.CopyTo(list);
            Array.Sort(list);
            return list;
        }

        private sealed class SlotMeta
        {
            public string CleanName;
            public PeripheralKind Kind;
            public byte UnifiedBatIdx;
            public byte LegacyBatIdx;
        }

        private static bool IsGenericReceiverName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = name.Trim().ToLowerInvariant();
            if (n == "logitech" || n == "périphérique logitech" || n == "usb receiver")
                return true;
            return n.Contains("receiver") || n.Contains("dongle") || n.Contains("unifying");
        }

        private CachedPeripheral FindCachedForSlot(string slotId)
        {
            lock (_sync)
            {
                CachedPeripheral exact;
                if (_lastKnownCache.TryGetValue(slotId, out exact))
                    return exact;
                string prefix = slotId + ":";
                foreach (var kv in _lastKnownCache)
                {
                    if (kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !IsGenericReceiverName(kv.Value.Name))
                        return kv.Value;
                }
            }
            return null;
        }

        private void AppendSleepingCachedLogitech(List<PeripheralBatteryInfo> results, HashSet<string> seenIds)
        {
            lock (_sync)
            {
                foreach (var kv in _lastKnownCache)
                {
                    var c = kv.Value;
                    if (IsGenericReceiverName(c.Name))
                        continue;
                    if (!seenIds.Contains(c.Id) && !AlreadyHasSimilarName(results, c.Name))
                    {
                        seenIds.Add(c.Id);
                        results.Add(new PeripheralBatteryInfo
                        {
                            Id = c.Id,
                            Name = c.Name,
                            Kind = (PeripheralKind)c.Kind,
                            Percentage = c.Percentage,
                            IsCharging = false,
                            IsConnected = false,
                            IsSleeping = true,
                            Source = c.Source,
                            StatusKey = "note_sleep",
                            StatusNote = Loc.Get("note_sleep")
                        });
                    }
                }
            }
        }

        private void ScanLghubFallback(List<PeripheralBatteryInfo> results, HashSet<string> seenIds)
        {
            string dbPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"LGHUB\settings.db");
            if (!File.Exists(dbPath))
                return;

            var fi = new FileInfo(dbPath);
            if (fi.Length <= 0 || fi.Length > 10 * 1024 * 1024)
                return;

            if (fi.LastWriteTimeUtc != _lghubLastWriteUtc)
            {
                _lghubLastWriteUtc = fi.LastWriteTimeUtc;
                _lghubCachedEntries.Clear();

                byte[] raw;
                using (var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    raw = new byte[fs.Length];
                    int offset = 0;
                    while (offset < raw.Length)
                    {
                        int r = fs.Read(raw, offset, raw.Length - offset);
                        if (r <= 0) break;
                        offset += r;
                    }
                }

                string text = Encoding.UTF8.GetString(raw);
                var matches = LghubBatteryRegex.Matches(text);
                foreach (Match m in matches)
                {
                    string slug = m.Groups[1].Value;
                    int pct;
                    if (!int.TryParse(m.Groups[2].Value, out pct) || pct < 0 || pct > 100)
                        continue;

                    string pretty = FormatLghubSlug(slug);
                    _lghubCachedEntries.Add(new CachedPeripheral
                    {
                        Id = "lghub:" + slug,
                        Name = pretty,
                        Kind = (int)GuessKindFromName(pretty),
                        Percentage = pct,
                        Source = "LGHUB Cache"
                    });
                }
            }

            for (int i = 0; i < _lghubCachedEntries.Count; i++)
            {
                var c = _lghubCachedEntries[i];
                if (AlreadyHasSimilarName(results, c.Name))
                    continue;
                if (!seenIds.Add(c.Id))
                    continue;

                results.Add(new PeripheralBatteryInfo
                {
                    Id = c.Id,
                    Name = c.Name,
                    Kind = (PeripheralKind)c.Kind,
                    Percentage = c.Percentage,
                    IsCharging = false,
                    IsConnected = false,
                    IsSleeping = true,
                    Source = c.Source,
                    StatusKey = "note_sleep",
                    StatusNote = Loc.Get("note_sleep")
                });
            }
        }

        private static bool AlreadyHasSimilarName(List<PeripheralBatteryInfo> list, string name)
        {
            string norm = NormalizeAlphaNum(name);
            if (norm.Length < 4) return false;
            string prefix = norm.Substring(0, Math.Min(6, norm.Length));
            for (int i = 0; i < list.Count; i++)
            {
                string other = NormalizeAlphaNum(list[i].Name);
                if (other.Contains(prefix) || norm.Contains(other.Substring(0, Math.Min(6, other.Length))))
                    return true;
            }
            return false;
        }

        private static string NormalizeAlphaNum(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static string FormatLghubSlug(string slug)
        {
            string s = (slug ?? "").ToLowerInvariant();
            if (s.Contains("g915x")) return "G915 X Lightspeed TKL";
            if (s.Contains("g502x")) return "G502 X Lightspeed";
            return slug.Replace("-", " ").ToUpperInvariant();
        }

        private static string GetCachePath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"PulseDesk\peripherals_cache.json");
        }

        private static string CanonicalizeLogiId(string id)
        {
            if (string.IsNullOrEmpty(id)) return id;
            if (!id.StartsWith("logi:", StringComparison.OrdinalIgnoreCase)) return id;
            string[] parts = id.Split(':');
            if (parts.Length >= 3)
                return string.Format("logi:{0}:{1}", parts[1], parts[2]);
            return id;
        }

        private void LoadDiskCache()
        {
            if (_cacheLoaded) return;
            _cacheLoaded = true;
            bool dirty = false;
            try
            {
                string path = GetCachePath();
                if (!File.Exists(path)) return;
                byte[] bytes = File.ReadAllBytes(path);
                using (var ms = new MemoryStream(bytes))
                {
                    var ser = new DataContractJsonSerializer(typeof(List<CachedPeripheral>));
                    var list = ser.ReadObject(ms) as List<CachedPeripheral>;
                    if (list == null) return;
                    lock (_sync)
                    {
                        foreach (var c in list)
                        {
                            if (c == null || string.IsNullOrEmpty(c.Id) || IsGenericReceiverName(c.Name))
                            {
                                dirty = true;
                                continue;
                            }
                            string canon = CanonicalizeLogiId(c.Id);
                            if (canon != c.Id)
                            {
                                c.Id = canon;
                                dirty = true;
                            }
                            _lastKnownCache[canon] = c;
                        }
                    }
                }
            }
            catch { }
            if (dirty) SaveDiskCache();
        }

        private void SaveDiskCache()
        {
            try
            {
                List<CachedPeripheral> snapshot;
                lock (_sync)
                {
                    snapshot = new List<CachedPeripheral>(_lastKnownCache.Values);
                }
                string path = GetCachePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                using (var ms = new MemoryStream())
                {
                    var ser = new DataContractJsonSerializer(typeof(List<CachedPeripheral>));
                    ser.WriteObject(ms, snapshot);
                    File.WriteAllBytes(path, ms.ToArray());
                }
            }
            catch { }
        }

        [DataContract]
        private sealed class CachedPeripheral
        {
            [DataMember] public string Id { get; set; }
            [DataMember] public string Name { get; set; }
            [DataMember] public int Kind { get; set; }
            [DataMember] public int Percentage { get; set; }
            [DataMember] public string Source { get; set; }
        }

        private static byte QueryLogitechFeatureIndex(IntPtr h, byte devIdx, byte featHi, byte featLo)
        {
            byte[] req = new byte[20];
            req[0] = 0x11; req[1] = devIdx; req[2] = 0x00; req[3] = 0x0A;
            req[4] = featHi; req[5] = featLo;
            byte[] resp = HidTransact(h, req, 20, 0x11, devIdx, 0x00, 180);
            if (resp == null || resp[2] == 0xFF) return 0;
            return resp[4];
        }

        private static string QueryLogitechName(IntPtr h, byte devIdx, string fallback)
        {
            byte nameFeat = QueryLogitechFeatureIndex(h, devIdx, 0x00, 0x05);
            if (nameFeat == 0) return string.IsNullOrWhiteSpace(fallback) ? "Logitech" : fallback;

            byte[] lenReq = new byte[20];
            lenReq[0] = 0x11; lenReq[1] = devIdx; lenReq[2] = nameFeat; lenReq[3] = 0x0A;
            byte[] lenResp = HidTransact(h, lenReq, 20, 0x11, devIdx, nameFeat, 180);
            if (lenResp == null || lenResp[2] == 0xFF) return fallback;

            int totalLen = Math.Min(48, (int)lenResp[4]);
            if (totalLen <= 0) return fallback;

            var bytes = new List<byte>();
            for (int offset = 0; offset < totalLen; offset += 16)
            {
                byte[] nReq = new byte[20];
                nReq[0] = 0x11; nReq[1] = devIdx; nReq[2] = nameFeat; nReq[3] = 0x1A;
                nReq[4] = (byte)offset;
                byte[] nResp = HidTransact(h, nReq, 20, 0x11, devIdx, nameFeat, 180);
                if (nResp == null || nResp[2] == 0xFF) break;

                int take = Math.Min(16, totalLen - offset);
                for (int i = 0; i < take; i++)
                {
                    byte b = nResp[4 + i];
                    if (b == 0) break;
                    bytes.Add(b);
                }
            }

            if (bytes.Count == 0) return fallback;
            return Encoding.UTF8.GetString(bytes.ToArray()).Trim();
        }

        private static PeripheralKind QueryLogitechKind(IntPtr h, byte devIdx, string name)
        {
            byte nameFeat = QueryLogitechFeatureIndex(h, devIdx, 0x00, 0x05);
            if (nameFeat != 0)
            {
                byte[] req = new byte[20];
                req[0] = 0x11; req[1] = devIdx; req[2] = nameFeat; req[3] = 0x2A; // getDeviceType
                byte[] resp = HidTransact(h, req, 20, 0x11, devIdx, nameFeat, 150);
                if (resp != null && resp[2] != 0xFF)
                {
                    switch (resp[4])
                    {
                        case 0: return PeripheralKind.Keyboard;
                        case 3:
                        case 5: return PeripheralKind.Mouse;
                        case 8: return PeripheralKind.Headset;
                    }
                }
            }
            return GuessKindFromName(name);
        }

        private static int MapLogitechLevelMask(byte mask)
        {
            if ((mask & 8) != 0) return 90;
            if ((mask & 4) != 0) return 60;
            if ((mask & 2) != 0) return 20;
            if ((mask & 1) != 0) return 5;
            return -1;
        }

        private static string CleanLogitechName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Loc.Get("name_logi_dev");
            return raw
                .Replace("LS TKL", "Lightspeed TKL")
                .Replace("LIGHTSPEED", "Lightspeed")
                .Trim();
        }

        private void ScanHyperXCloudIII(List<HidInterfaceMatch> allHid, List<PeripheralBatteryInfo> results, HashSet<string> seenIds)
        {
            if (allHid == null || allHid.Count == 0) return;
            foreach (var m in allHid)
            {
                if (m.VendorId != 0x03F0 || m.ProductId != 0x05B7 || m.UsagePage != 0xFF13 || m.OutputLen != 62 || m.InputLen != 62)
                    continue;

                string id = "hyperx:03F0:05B7";
                if (!seenIds.Add(id)) continue;

                IntPtr h = Win32Native.CreateFile(
                    m.Path,
                    Win32Native.GENERIC_READ | Win32Native.GENERIC_WRITE,
                    Win32Native.FILE_SHARE_READ | Win32Native.FILE_SHARE_WRITE,
                    IntPtr.Zero, Win32Native.OPEN_EXISTING, Win32Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);

                if (h == INVALID_HANDLE_VALUE) continue;

                try
                {
                    bool connected = false;
                    int pct = -1;
                    bool charging = false;

                    byte[] connCmd = new byte[62];
                    connCmd[0] = 0x66; connCmd[1] = 0x82;
                    byte[] connResp = HidTransact(h, connCmd, 62, 0x66, 0x82, -1, 220);
                    if (connResp != null && connResp[2] == 1)
                        connected = true;

                    if (connected)
                    {
                        byte[] batCmd = new byte[62];
                        batCmd[0] = 0x66; batCmd[1] = 0x89;
                        byte[] batResp = HidTransact(h, batCmd, 62, 0x66, 0x89, -1, 250);
                        if (batResp != null && batResp[4] <= 100)
                        {
                            pct = batResp[4];
                        }
                        else
                        {
                            connected = false;
                        }

                        byte[] chgCmd = new byte[62];
                        chgCmd[0] = 0x66; chgCmd[1] = 0x8A;
                        byte[] chgResp = HidTransact(h, chgCmd, 62, 0x66, 0x8A, -1, 200);
                        if (chgResp != null && (chgResp[2] == 1 || chgResp[2] == 2))
                            charging = true;
                    }

                    string displayName = string.IsNullOrWhiteSpace(m.ProductName) ? "HyperX Cloud III Wireless" : m.ProductName;
                    results.Add(new PeripheralBatteryInfo
                    {
                        Id = id,
                        Name = displayName,
                        Kind = PeripheralKind.Headset,
                        Percentage = connected ? pct : 0,
                        IsCharging = charging,
                        IsConnected = connected,
                        IsSleeping = false,
                        Source = "HyperX HID",
                        StatusKey = connected ? (charging ? "note_charge" : "") : "note_off",
                        StatusNote = connected ? (charging ? Loc.Get("note_charge") : "") : Loc.Get("note_off")
                    });
                }
                finally
                {
                    Win32Native.CloseHandle(h);
                }
            }
        }

        private void ScanDualSense(List<HidInterfaceMatch> allHid, List<PeripheralBatteryInfo> results, HashSet<string> seenIds)
        {
            if (allHid == null || allHid.Count == 0) return;
            foreach (var m in allHid)
            {
                if (m.VendorId != 0x054C || (m.ProductId != 0x0CE6 && m.ProductId != 0x0DF2))
                    continue;
                if (m.UsagePage != 0x0001 || m.Usage != 0x0005)
                    continue;

                string id = string.Format("sony:{0:X4}:{1:X4}", m.VendorId, m.ProductId);
                if (!seenIds.Add(id)) continue;

                IntPtr h = Win32Native.CreateFile(
                    m.Path,
                    Win32Native.GENERIC_READ,
                    Win32Native.FILE_SHARE_READ | Win32Native.FILE_SHARE_WRITE,
                    IntPtr.Zero, Win32Native.OPEN_EXISTING, Win32Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);

                if (h == INVALID_HANDLE_VALUE) continue;

                try
                {
                    if (m.InputLen < 64) continue;
                    byte[] buf = new byte[m.InputLen];
                    var ov = new Win32Native.OVERLAPPED();
                    ov.hEvent = Win32Native.CreateEvent(IntPtr.Zero, true, false, null);
                    try
                    {
                        uint read;
                        bool ok = Win32Native.ReadFile(h, buf, (uint)buf.Length, out read, ref ov);
                        if (!ok && Marshal.GetLastWin32Error() == 997)
                        {
                            if (Win32Native.WaitForSingleObject(ov.hEvent, 120) == Win32Native.WAIT_OBJECT_0)
                                Win32Native.GetOverlappedResult(h, ref ov, out read, false);
                            else
                            {
                                Win32Native.CancelIo(h);
                                read = 0;
                            }
                        }

                        if (read >= 55)
                        {
                            int idx = (buf[0] == 0x31) ? 54 : (buf[0] == 0x01 ? 53 : -1);
                            if (idx >= 0 && idx < read)
                            {
                                byte b = buf[idx];
                                int rawLevel = b & 0x0F;
                                int state = (b >> 4) & 0x0F;
                                int pct = Math.Min(100, rawLevel * 10 + 5);
                                if (state == 2) pct = 100; // Full
                                bool charging = (state == 1 || state == 2);

                                results.Add(new PeripheralBatteryInfo
                                {
                                    Id = id,
                                    Name = m.ProductId == 0x0DF2 ? "DualSense Edge" : "DualSense Wireless",
                                    Kind = PeripheralKind.Controller,
                                    Percentage = pct,
                                    IsCharging = charging,
                                    IsConnected = true,
                                    Source = "Sony HID",
                                    StatusKey = charging ? "note_charge" : "",
                                    StatusNote = charging ? Loc.Get("note_charge") : ""
                                });
                            }
                        }
                    }
                    finally
                    {
                        Win32Native.CloseHandle(ov.hEvent);
                    }
                }
                finally
                {
                    Win32Native.CloseHandle(h);
                }
            }
        }

        private void ScanPnpBatteryDevices(List<PeripheralBatteryInfo> results, HashSet<string> seenIds)
        {
            IntPtr devInfo = Win32Native.SetupDiGetClassDevs(
                IntPtr.Zero, null, IntPtr.Zero,
                Win32Native.DIGCF_PRESENT | Win32Native.DIGCF_ALLCLASSES);

            if (devInfo == IntPtr.Zero || devInfo == INVALID_HANDLE_VALUE)
                return;

            try
            {
                var batKey = new Win32Native.DEVPROPKEY
                {
                    fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
                    pid = 2
                };
                var nameKey = new Win32Native.DEVPROPKEY
                {
                    fmtid = new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"),
                    pid = 10
                };
                var friendlyKey = new Win32Native.DEVPROPKEY
                {
                    fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                    pid = 14
                };

                var devData = new Win32Native.SP_DEVINFO_DATA();
                devData.cbSize = (uint)Marshal.SizeOf(typeof(Win32Native.SP_DEVINFO_DATA));
                uint idx = 0;

                while (Win32Native.SetupDiEnumDeviceInfo(devInfo, idx++, ref devData))
                {
                    byte[] batBuf = new byte[4];
                    uint propType, reqSize;
                    if (!Win32Native.SetupDiGetDevicePropertyW(devInfo, ref devData, ref batKey, out propType, batBuf, (uint)batBuf.Length, out reqSize, 0))
                        continue;

                    int pct = batBuf[0];
                    if (pct < 0 || pct > 100) continue;

                    string name = ReadPnpStringProp(devInfo, ref devData, friendlyKey);
                    if (string.IsNullOrWhiteSpace(name))
                        name = ReadPnpStringProp(devInfo, ref devData, nameKey);
                    bool unnamedBt = string.IsNullOrWhiteSpace(name);
                    if (unnamedBt)
                        name = Loc.Get("name_bt_dev");

                    string id = "pnp:" + (unnamedBt ? "bt_generic" : name);
                    if (!seenIds.Add(id)) continue;

                    results.Add(new PeripheralBatteryInfo
                    {
                        Id = id,
                        Name = name,
                        NameKey = unnamedBt ? "name_bt_dev" : null,
                        Kind = GuessKindFromName(name),
                        Percentage = pct,
                        IsCharging = false,
                        IsConnected = true,
                        Source = "Bluetooth / PnP",
                        StatusNote = ""
                    });
                }
            }
            finally
            {
                Win32Native.SetupDiDestroyDeviceInfoList(devInfo);
            }
        }

        private static string ReadPnpStringProp(IntPtr devInfo, ref Win32Native.SP_DEVINFO_DATA devData, Win32Native.DEVPROPKEY key)
        {
            uint propType, reqSize;
            byte[] buf = new byte[512];
            if (Win32Native.SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out propType, buf, (uint)buf.Length, out reqSize, 0))
            {
                int len = (int)Math.Min(reqSize, (uint)buf.Length);
                if (len >= 2)
                    return Encoding.Unicode.GetString(buf, 0, len).TrimEnd('\0').Trim();
            }
            return null;
        }

        private static void ScanSystemBattery(List<PeripheralBatteryInfo> results, HashSet<string> seenIds)
        {
            var ps = SystemInformation.PowerStatus;
            if ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0)
                return;

            int pct = (int)Math.Round(ps.BatteryLifePercent * 100.0);
            if (pct < 0 || pct > 100) return;

            bool charging = (ps.PowerLineStatus == PowerLineStatus.Online) ||
                            ((ps.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0);

            if (seenIds.Add("system:battery"))
            {
                results.Add(new PeripheralBatteryInfo
                {
                    Id = "system:battery",
                    Name = Loc.Get("name_sys_bat"),
                    NameKey = "name_sys_bat",
                    Kind = PeripheralKind.SystemBattery,
                    Percentage = pct,
                    IsCharging = charging,
                    IsConnected = true,
                    Source = "Windows ACPI",
                    StatusKey = charging ? "note_ac" : "",
                    StatusNote = charging ? Loc.Get("note_ac") : ""
                });
            }
        }

        private static PeripheralKind GuessKindFromName(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("g915") || n.Contains("clavier") || n.Contains("keyboard") || n.Contains("kbd") || n.Contains("keychron") || n.Contains("mx keys"))
                return PeripheralKind.Keyboard;
            if (n.Contains("g502") || n.Contains("souris") || n.Contains("mouse") || n.Contains("superlight") || n.Contains("master") || n.Contains("viper") || n.Contains("deathadder"))
                return PeripheralKind.Mouse;
            if (n.Contains("cloud") || n.Contains("casque") || n.Contains("headset") || n.Contains("arctis") || n.Contains("airpods") || n.Contains("buds") || n.Contains("g733") || n.Contains("wh-"))
                return PeripheralKind.Headset;
            if (n.Contains("dualsense") || n.Contains("xbox") || n.Contains("controller") || n.Contains("manette"))
                return PeripheralKind.Controller;
            return PeripheralKind.BluetoothDevice;
        }

        private sealed class HidInterfaceMatch
        {
            public string Path { get; set; }
            public ushort VendorId { get; set; }
            public ushort ProductId { get; set; }
            public string ProductName { get; set; }
            public ushort UsagePage { get; set; }
            public ushort Usage { get; set; }
            public ushort InputLen { get; set; }
            public ushort OutputLen { get; set; }
        }
    }
}
