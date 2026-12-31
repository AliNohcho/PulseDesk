using System;
using System.Collections.Generic;

namespace PulseDesk.Models
{
    public enum PeripheralKind
    {
        Mouse,
        Keyboard,
        Headset,
        Controller,
        SystemBattery,
        BluetoothDevice
    }

    public class PeripheralBatteryInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public PeripheralKind Kind { get; set; }
        public int Percentage { get; set; }
        public bool IsCharging { get; set; }
        public bool IsConnected { get; set; }
        public bool IsSleeping { get; set; }
        public string Source { get; set; }
        public string StatusNote { get; set; }
        public string StatusKey { get; set; }
        public string NameKey { get; set; }

        public string KindLabel
        {
            get
            {
                switch (Kind)
                {
                    case PeripheralKind.Mouse: return PulseDesk.Services.Loc.Get("kind_mouse");
                    case PeripheralKind.Keyboard: return PulseDesk.Services.Loc.Get("kind_keyboard");
                    case PeripheralKind.Headset: return PulseDesk.Services.Loc.Get("kind_headset");
                    case PeripheralKind.Controller: return PulseDesk.Services.Loc.Get("kind_controller");
                    case PeripheralKind.SystemBattery: return PulseDesk.Services.Loc.Get("kind_sysbat");
                    default: return "Bluetooth";
                }
            }
        }
    }

    public class TopProcessInfo
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public double CpuPercent { get; set; }
        public double MemoryMb { get; set; }
    }

    public class SystemStats
    {
        public string CpuName { get; set; }
        public double CpuUsagePercent { get; set; }
        public uint CpuCurrentMhz { get; set; }
        public uint CpuMaxMhz { get; set; }
        public int CpuLogicalCores { get; set; }

        public double RamUsedGb { get; set; }
        public double RamTotalGb { get; set; }
        public double RamUsagePercent { get; set; }

        public TimeSpan Uptime { get; set; }
        public List<DriveStats> Drives { get; set; }
        public List<TopProcessInfo> TopProcesses { get; set; }

        public SystemStats()
        {
            Drives = new List<DriveStats>();
            TopProcesses = new List<TopProcessInfo>();
        }
    }

    public class DriveStats
    {
        public string Name { get; set; }
        public string VolumeLabel { get; set; }
        public double UsedGb { get; set; }
        public double FreeGb { get; set; }
        public double TotalGb { get; set; }
        public double UsedPercent { get; set; }
    }

    public class GpuStats
    {
        public bool IsAvailable { get; set; }
        public string Name { get; set; }
        public double UsagePercent { get; set; }
        public int? EdgeTempC { get; set; }
        public int? HotspotTempC { get; set; }
        public int? MemoryTempC { get; set; }
        public int? CoreClockMhz { get; set; }
        public int? MemoryClockMhz { get; set; }
        public int? FanRpm { get; set; }
        public int? FanPercent { get; set; }
        public int? PowerWatts { get; set; }
        public double VramUsedGb { get; set; }
        public double VramTotalGb { get; set; }
        public int? CpuTempC { get; set; }
        public bool CpuTempIsSoc { get; set; }
        public string CpuTempSource { get; set; }
    }

    public class NetworkStats
    {
        public bool IsConnected { get; set; }
        public string AdapterName { get; set; }
        public string LocalIp { get; set; }
        public double DownloadBytesPerSec { get; set; }
        public double UploadBytesPerSec { get; set; }
        public long SessionRxBytes { get; set; }
        public long SessionTxBytes { get; set; }
        public long? PingMs { get; set; }
    }

    public class WeatherInfo
    {
        public bool IsLoaded { get; set; }
        public bool HasError { get; set; }
        public string City { get; set; }
        public double TemperatureC { get; set; }
        public double ApparentTempC { get; set; }
        public double MinTempC { get; set; }
        public double MaxTempC { get; set; }
        public int HumidityPercent { get; set; }
        public double WindKmh { get; set; }
        public int WeatherCode { get; set; }
        public bool IsDay { get; set; }
        public string Description { get; set; }
        public string IconGlyph { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class WeatherLocationResult
    {
        public string Name { get; set; }
        public string Admin1 { get; set; }
        public string Country { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }

        public string DisplayLabel
        {
            get
            {
                if (!string.IsNullOrEmpty(Admin1) && Admin1 != Name)
                    return Name + ", " + Admin1 + " (" + Country + ")";
                return Name + " (" + Country + ")";
            }
        }
    }

    public class AudioState
    {
        public bool IsAvailable { get; set; }
        public int VolumePercent { get; set; }
        public bool IsMuted { get; set; }
        public string DeviceName { get; set; }
    }
}
