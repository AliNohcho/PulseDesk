using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace PulseDesk.Models
{
    public enum DisplayModeKind
    {
        Widget = 0,
        Compact = 1,
        TaskbarBar = 2
    }

    [DataContract]
    public class ModeProfile
    {
        [DataMember] public bool ShowClock { get; set; }
        [DataMember] public bool ShowSeconds { get; set; }
        [DataMember] public bool ShowUptime { get; set; }
        [DataMember] public bool ShowFocusTimer { get; set; }
        [DataMember] public bool ShowWeather { get; set; }
        [DataMember] public bool ShowPeripherals { get; set; }
        [DataMember] public bool HideDisconnectedPeripherals { get; set; }
        [DataMember] public bool ShowCpu { get; set; }
        [DataMember] public bool ShowRam { get; set; }
        [DataMember] public bool ShowGpu { get; set; }
        [DataMember] public bool ShowNetwork { get; set; }
        [DataMember] public bool NetworkShowBits { get; set; }
        [DataMember] public bool ShowNetworkSessionTotal { get; set; }
        [DataMember] public bool ShowPing { get; set; }
        [DataMember] public bool ShowStorage { get; set; }
        [DataMember] public bool ShowAudio { get; set; }
        [DataMember] public bool ShowTopProcesses { get; set; }
        [DataMember] public bool ShowQuickActions { get; set; }

        [DataMember] public double Opacity { get; set; }
        [DataMember] public bool AlwaysOnTop { get; set; }
        [DataMember] public bool LockPosition { get; set; }
        [DataMember] public bool ClickThroughMode { get; set; }

        [DataMember] public double WindowLeft { get; set; }
        [DataMember] public double WindowTop { get; set; }
        [DataMember] public double WindowWidth { get; set; }
        [DataMember] public double WindowHeight { get; set; }
        [DataMember] public bool HasSavedPosition { get; set; }
        [DataMember] public int ColumnCountMode { get; set; }
        [DataMember] public double TextScale { get; set; }

        [DataMember] public List<string> ModuleOrder { get; set; }
        [DataMember] public Dictionary<string, int> ModuleColumns { get; set; }
        [DataMember] public Dictionary<string, int> ModuleSizes { get; set; } // 0=S, 1=M, 2=L
        [DataMember] public Dictionary<string, int> ModuleSpans { get; set; } // 1=col, 2=full width

        [DataMember] public int BarPosition { get; set; }
        [DataMember] public bool BarTransparentBg { get; set; }
        [DataMember] public string BarMonitorDevice { get; set; }
        [DataMember] public List<string> BarModuleOrder { get; set; }
        [DataMember] public List<string> BarRightModules { get; set; }

        public static ModeProfile CreateDefault(int mode)
        {
            var p = new ModeProfile();
            p.ApplyDefaults(mode);
            return p;
        }

        public void ApplyDefaults(int mode)
        {
            ShowClock = true;
            ShowSeconds = mode != (int)DisplayModeKind.Compact;
            ShowUptime = mode == (int)DisplayModeKind.Widget;
            ShowFocusTimer = false;
            ShowWeather = true;
            ShowPeripherals = true;
            HideDisconnectedPeripherals = false;
            ShowCpu = true;
            ShowRam = true;
            ShowGpu = true;
            ShowNetwork = mode != (int)DisplayModeKind.Compact;
            NetworkShowBits = false;
            ShowNetworkSessionTotal = mode == (int)DisplayModeKind.Widget;
            ShowPing = true;
            ShowStorage = mode == (int)DisplayModeKind.Widget;
            ShowAudio = mode != (int)DisplayModeKind.Compact;
            ShowTopProcesses = false;
            ShowQuickActions = mode == (int)DisplayModeKind.Widget;

            Opacity = 0.90;
            AlwaysOnTop = mode != (int)DisplayModeKind.Widget;
            LockPosition = false;
            ClickThroughMode = false;

            WindowLeft = 0;
            WindowTop = 0;
            HasSavedPosition = false;
            if (mode == (int)DisplayModeKind.Compact)
            {
                WindowWidth = 360;
                WindowHeight = 148;
            }
            else
            {
                WindowWidth = 348;
                WindowHeight = 790;
            }

            ColumnCountMode = 0;
            TextScale = 1.0;

            ModuleOrder = new List<string>(WidgetConfig.DefaultModuleOrder);
            ModuleColumns = new Dictionary<string, int>();
            ModuleSizes = new Dictionary<string, int>();
            ModuleSpans = new Dictionary<string, int>();

            BarPosition = 1;
            BarTransparentBg = false;
            BarMonitorDevice = "";
            BarModuleOrder = new List<string>(WidgetConfig.DefaultBarModuleOrder);
            BarRightModules = new List<string>(WidgetConfig.DefaultBarRightModules);
        }

        public void Sanitize(int mode)
        {
            if (double.IsNaN(Opacity) || Opacity < 0.45 || Opacity > 1.0) Opacity = 0.90;
            if (double.IsNaN(TextScale) || TextScale < 0.75 || TextScale > 1.40) TextScale = 1.0;

            double minW = mode == (int)DisplayModeKind.Compact ? 220 : 280;
            double defW = mode == (int)DisplayModeKind.Compact ? 360 : 348;
            double minH = mode == (int)DisplayModeKind.TaskbarBar ? 34 : (mode == (int)DisplayModeKind.Compact ? 88 : 130);
            double defH = mode == (int)DisplayModeKind.Compact ? 148 : 790;

            if (double.IsNaN(WindowWidth) || WindowWidth < minW || WindowWidth > 3840) WindowWidth = defW;
            if (double.IsNaN(WindowHeight) || WindowHeight < minH || WindowHeight > 2160) WindowHeight = defH;
            if (ColumnCountMode < 0 || ColumnCountMode > 3) ColumnCountMode = 0;
            if (BarPosition < 0 || BarPosition > 3) BarPosition = 1;
            if (BarMonitorDevice == null) BarMonitorDevice = "";

            ModuleOrder = WidgetConfig.SanitizeOrderList(ModuleOrder, WidgetConfig.DefaultModuleOrder);
            BarModuleOrder = WidgetConfig.SanitizeOrderList(BarModuleOrder, WidgetConfig.DefaultBarModuleOrder);

            if (BarRightModules == null)
                BarRightModules = new List<string>(WidgetConfig.DefaultBarRightModules);
            if (ModuleColumns == null)
                ModuleColumns = new Dictionary<string, int>();
            if (ModuleSizes == null)
                ModuleSizes = new Dictionary<string, int>();
            if (ModuleSpans == null)
                ModuleSpans = new Dictionary<string, int>();
        }
    }

    [DataContract]
    public class WidgetConfig
    {
        public static readonly string[] DefaultModuleOrder = new[]
        {
            "clock", "focus", "weather", "peripherals",
            "cpu", "ram", "gpu", "network",
            "storage", "topprocs", "audio", "actions"
        };

        public static readonly string[] DefaultBarModuleOrder = new[]
        {
            "weather", "peripherals", "cpu", "ram",
            "gpu", "network", "audio", "clock"
        };

        public static readonly string[] DefaultBarRightModules = new[]
        {
            "network", "audio", "clock"
        };

        // Active mode & independent per-mode profiles
        [DataMember] public int DisplayMode { get; set; } // 0=Widget, 1=Compact, 2=TaskbarBar
        [DataMember] public ModeProfile ProfileWidget { get; set; }
        [DataMember] public ModeProfile ProfileCompact { get; set; }
        [DataMember] public ModeProfile ProfileBar { get; set; }

        // Active view of the current mode's properties (synced with ProfileWidget/ProfileCompact/ProfileBar)
        [DataMember] public double WindowLeft { get; set; }
        [DataMember] public double WindowTop { get; set; }
        [DataMember] public double WindowWidth { get; set; }
        [DataMember] public double WindowHeight { get; set; }
        [DataMember] public bool HasSavedPosition { get; set; }
        [DataMember] public bool AlwaysOnTop { get; set; }
        [DataMember] public bool LockPosition { get; set; }
        [DataMember] public bool CompactMode { get; set; }
        [DataMember] public double Opacity { get; set; }
        [DataMember] public int ColumnCountMode { get; set; } // 0=Auto, 1..3 fixed
        [DataMember] public double TextScale { get; set; } // 0.85 .. 1.25

        // Taskbar Overlay Mode options (active profile)
        [DataMember] public int BarPosition { get; set; } // 0=Left, 1=Right, 2=Free, 3=Split (G+D)
        [DataMember] public bool BarTransparentBg { get; set; }
        [DataMember] public string BarMonitorDevice { get; set; }
        [DataMember] public List<string> BarModuleOrder { get; set; }
        [DataMember] public List<string> BarRightModules { get; set; }
        [DataMember] public bool BarFullWidth { get; set; }
        [DataMember] public bool BarReserveSpace { get; set; }

        // Shared global settings across modes
        [DataMember] public string Language { get; set; }
        [DataMember] public string AccentTheme { get; set; }
        [DataMember] public int RefreshIntervalMs { get; set; } // 500, 1000, 2000, 5000
        [DataMember] public bool GlobalHotkeyEnabled { get; set; } // Alt+P
        [DataMember] public bool HideInFullscreen { get; set; }
        [DataMember] public bool ClickThroughMode { get; set; }
        [DataMember] public bool HighGpuTempAlert { get; set; }
        [DataMember] public int HighGpuTempThreshold { get; set; }
        [DataMember] public bool ShowNetworkSessionTotal { get; set; }

        // Layout order, column assignments, per-widget sizes & width spans (active profile)
        [DataMember] public List<string> ModuleOrder { get; set; }
        [DataMember] public Dictionary<string, int> ModuleColumns { get; set; }
        [DataMember] public Dictionary<string, int> ModuleSizes { get; set; }
        [DataMember] public Dictionary<string, int> ModuleSpans { get; set; }

        // Modular visibility toggles (active profile)
        [DataMember] public bool ShowClock { get; set; }
        [DataMember] public bool ShowSeconds { get; set; }
        [DataMember] public bool ShowUptime { get; set; }
        [DataMember] public bool ShowFocusTimer { get; set; }
        [DataMember] public bool ShowWeather { get; set; }
        [DataMember] public bool ShowPeripherals { get; set; }
        [DataMember] public bool ShowCpu { get; set; }
        [DataMember] public bool ShowRam { get; set; }
        [DataMember] public bool ShowGpu { get; set; }
        [DataMember] public bool ShowNetwork { get; set; }
        [DataMember] public bool ShowPing { get; set; }
        [DataMember] public bool NetworkShowBits { get; set; }
        [DataMember] public bool ShowStorage { get; set; }
        [DataMember] public bool ShowAudio { get; set; }
        [DataMember] public bool ShowTopProcesses { get; set; }
        [DataMember] public bool ShowQuickActions { get; set; }

        // Shared Weather & Alert configuration
        [DataMember] public string WeatherCity { get; set; }
        [DataMember] public string WeatherCountry { get; set; }
        [DataMember] public double WeatherLat { get; set; }
        [DataMember] public double WeatherLon { get; set; }

        [DataMember] public bool LowBatteryAlert { get; set; }
        [DataMember] public int LowBatteryThreshold { get; set; }
        [DataMember] public bool HideDisconnectedPeripherals { get; set; }

        [DataMember] public int FocusMinutes { get; set; }

        [IgnoreDataMember]
        private int _loadedProfileMode = -1;

        public WidgetConfig()
        {
            ApplyDefaults();
        }

        public static List<string> SanitizeOrderList(List<string> raw, string[] defaults)
        {
            var valid = new HashSet<string>(defaults, StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var clean = new List<string>();
            if (raw != null)
            {
                for (int i = 0; i < raw.Count; i++)
                {
                    string m = raw[i];
                    if (!string.IsNullOrEmpty(m) && valid.Contains(m) && seen.Add(m))
                        clean.Add(m);
                }
            }
            for (int i = 0; i < defaults.Length; i++)
            {
                if (seen.Add(defaults[i]))
                    clean.Add(defaults[i]);
            }
            return clean;
        }

        public void ApplyDefaults()
        {
            Language = DetectDefaultLanguage();
            WindowWidth = 348;
            WindowHeight = 790;
            Opacity = 0.90;
            AccentTheme = "Cyan";
            AlwaysOnTop = false;
            LockPosition = false;
            CompactMode = false;
            DisplayMode = (int)DisplayModeKind.Widget;
            ColumnCountMode = 0;
            TextScale = 1.0;

            BarPosition = 1;
            BarTransparentBg = false;
            BarMonitorDevice = "";
            BarModuleOrder = new List<string>(DefaultBarModuleOrder);
            BarRightModules = new List<string>(DefaultBarRightModules);
            BarFullWidth = false;
            BarReserveSpace = false;

            RefreshIntervalMs = 1000;
            GlobalHotkeyEnabled = true;
            HideInFullscreen = false;
            ClickThroughMode = false;
            HighGpuTempAlert = false;
            HighGpuTempThreshold = 88;
            ShowNetworkSessionTotal = true;

            ModuleOrder = new List<string>(DefaultModuleOrder);
            ModuleColumns = new Dictionary<string, int>();
            ModuleSizes = new Dictionary<string, int>();
            ModuleSpans = new Dictionary<string, int>();

            ShowClock = true;
            ShowSeconds = true;
            ShowUptime = true;
            ShowFocusTimer = false;
            ShowWeather = true;
            ShowPeripherals = true;
            ShowCpu = true;
            ShowRam = true;
            ShowGpu = true;
            ShowNetwork = true;
            ShowPing = true;
            NetworkShowBits = false;
            ShowStorage = true;
            ShowAudio = true;
            ShowTopProcesses = false;
            ShowQuickActions = true;

            WeatherCity = "Paris";
            WeatherCountry = "France";
            WeatherLat = 48.8566;
            WeatherLon = 2.3522;

            LowBatteryAlert = true;
            LowBatteryThreshold = 15;
            HideDisconnectedPeripherals = false;
            FocusMinutes = 25;

            ProfileWidget = ModeProfile.CreateDefault((int)DisplayModeKind.Widget);
            ProfileCompact = ModeProfile.CreateDefault((int)DisplayModeKind.Compact);
            ProfileBar = ModeProfile.CreateDefault((int)DisplayModeKind.TaskbarBar);
            _loadedProfileMode = DisplayMode;
        }

        public ModeProfile GetProfileForMode(int mode)
        {
            if (mode == (int)DisplayModeKind.Compact) return ProfileCompact;
            if (mode == (int)DisplayModeKind.TaskbarBar) return ProfileBar;
            return ProfileWidget;
        }

        public void CaptureActiveToProfile(int mode)
        {
            EnsureProfilesExist(seedFromFlat: false);
            var p = GetProfileForMode(mode);
            if (p == null) return;

            p.ShowClock = ShowClock;
            p.ShowSeconds = ShowSeconds;
            p.ShowUptime = ShowUptime;
            p.ShowFocusTimer = ShowFocusTimer;
            p.ShowWeather = ShowWeather;
            p.ShowPeripherals = ShowPeripherals;
            p.HideDisconnectedPeripherals = HideDisconnectedPeripherals;
            p.ShowCpu = ShowCpu;
            p.ShowRam = ShowRam;
            p.ShowGpu = ShowGpu;
            p.ShowNetwork = ShowNetwork;
            p.NetworkShowBits = NetworkShowBits;
            p.ShowNetworkSessionTotal = ShowNetworkSessionTotal;
            p.ShowPing = ShowPing;
            p.ShowStorage = ShowStorage;
            p.ShowAudio = ShowAudio;
            p.ShowTopProcesses = ShowTopProcesses;
            p.ShowQuickActions = ShowQuickActions;

            p.Opacity = Opacity;
            p.AlwaysOnTop = AlwaysOnTop;
            p.LockPosition = LockPosition;
            p.ClickThroughMode = ClickThroughMode;

            p.WindowLeft = WindowLeft;
            p.WindowTop = WindowTop;
            p.WindowWidth = WindowWidth;
            p.WindowHeight = WindowHeight;
            p.HasSavedPosition = HasSavedPosition;
            p.ColumnCountMode = ColumnCountMode;
            p.TextScale = TextScale;

            p.ModuleOrder = new List<string>(ModuleOrder ?? new List<string>(DefaultModuleOrder));
            p.ModuleColumns = ModuleColumns != null ? new Dictionary<string, int>(ModuleColumns) : new Dictionary<string, int>();
            p.ModuleSizes = ModuleSizes != null ? new Dictionary<string, int>(ModuleSizes) : new Dictionary<string, int>();
            p.ModuleSpans = ModuleSpans != null ? new Dictionary<string, int>(ModuleSpans) : new Dictionary<string, int>();

            p.BarPosition = BarPosition;
            p.BarTransparentBg = BarTransparentBg;
            p.BarMonitorDevice = BarMonitorDevice ?? "";
            p.BarModuleOrder = new List<string>(BarModuleOrder ?? new List<string>(DefaultBarModuleOrder));
            p.BarRightModules = new List<string>(BarRightModules ?? new List<string>(DefaultBarRightModules));
            p.Sanitize(mode);
        }

        public void ApplyProfileToActive(int mode)
        {
            EnsureProfilesExist(seedFromFlat: false);
            var p = GetProfileForMode(mode);
            if (p == null) return;
            p.Sanitize(mode);

            ShowClock = p.ShowClock;
            ShowSeconds = p.ShowSeconds;
            ShowUptime = p.ShowUptime;
            ShowFocusTimer = p.ShowFocusTimer;
            ShowWeather = p.ShowWeather;
            ShowPeripherals = p.ShowPeripherals;
            HideDisconnectedPeripherals = p.HideDisconnectedPeripherals;
            ShowCpu = p.ShowCpu;
            ShowRam = p.ShowRam;
            ShowGpu = p.ShowGpu;
            ShowNetwork = p.ShowNetwork;
            NetworkShowBits = p.NetworkShowBits;
            ShowNetworkSessionTotal = p.ShowNetworkSessionTotal;
            ShowPing = p.ShowPing;
            ShowStorage = p.ShowStorage;
            ShowAudio = p.ShowAudio;
            ShowTopProcesses = p.ShowTopProcesses;
            ShowQuickActions = p.ShowQuickActions;

            Opacity = p.Opacity;
            AlwaysOnTop = p.AlwaysOnTop;
            LockPosition = p.LockPosition;
            ClickThroughMode = p.ClickThroughMode;

            WindowLeft = p.WindowLeft;
            WindowTop = p.WindowTop;
            WindowWidth = p.WindowWidth;
            WindowHeight = p.WindowHeight;
            HasSavedPosition = p.HasSavedPosition;
            ColumnCountMode = p.ColumnCountMode;
            TextScale = p.TextScale;

            ModuleOrder = new List<string>(p.ModuleOrder);
            ModuleColumns = new Dictionary<string, int>(p.ModuleColumns);
            ModuleSizes = new Dictionary<string, int>(p.ModuleSizes);
            ModuleSpans = new Dictionary<string, int>(p.ModuleSpans);

            BarPosition = p.BarPosition;
            BarTransparentBg = p.BarTransparentBg;
            BarMonitorDevice = p.BarMonitorDevice;
            BarModuleOrder = new List<string>(p.BarModuleOrder);
            BarRightModules = new List<string>(p.BarRightModules);

            _loadedProfileMode = mode;
        }

        public void SwitchDisplayMode(int newMode)
        {
            if (newMode < 0 || newMode > 2) newMode = 0;
            if (_loadedProfileMode >= 0 && _loadedProfileMode <= 2)
                CaptureActiveToProfile(_loadedProfileMode);

            DisplayMode = newMode;
            CompactMode = (newMode == (int)DisplayModeKind.Compact);
            ApplyProfileToActive(newMode);
            Sanitize();
        }

        private void EnsureProfilesExist(bool seedFromFlat)
        {
            bool allNew = ProfileWidget == null && ProfileCompact == null && ProfileBar == null;

            if (ProfileWidget == null)
                ProfileWidget = ModeProfile.CreateDefault((int)DisplayModeKind.Widget);
            if (ProfileCompact == null)
                ProfileCompact = ModeProfile.CreateDefault((int)DisplayModeKind.Compact);
            if (ProfileBar == null)
                ProfileBar = ModeProfile.CreateDefault((int)DisplayModeKind.TaskbarBar);

            if (seedFromFlat && allNew)
            {
                // First migration from single-profile config.json: keep user's current settings in active mode
                // and seed Widget & Bar sensibly without breaking anything
                CaptureActiveToProfile(DisplayMode);
                if (DisplayMode != (int)DisplayModeKind.Widget)
                {
                    int savedMode = DisplayMode;
                    CaptureActiveToProfile((int)DisplayModeKind.Widget);
                    ProfileWidget.HasSavedPosition = false;
                    ProfileWidget.WindowWidth = 348;
                    ProfileWidget.WindowHeight = 790;
                    DisplayMode = savedMode;
                }
                if (DisplayMode != (int)DisplayModeKind.TaskbarBar)
                {
                    ProfileBar.BarPosition = BarPosition;
                    ProfileBar.BarTransparentBg = BarTransparentBg;
                    ProfileBar.BarMonitorDevice = BarMonitorDevice ?? "";
                    ProfileBar.BarModuleOrder = SanitizeOrderList(BarModuleOrder, DefaultBarModuleOrder);
                    ProfileBar.BarRightModules = BarRightModules != null
                        ? new List<string>(BarRightModules)
                        : new List<string>(DefaultBarRightModules);
                    ProfileBar.AlwaysOnTop = true;
                }
            }

            ProfileWidget.Sanitize((int)DisplayModeKind.Widget);
            ProfileCompact.Sanitize((int)DisplayModeKind.Compact);
            ProfileBar.Sanitize((int)DisplayModeKind.TaskbarBar);
        }

        public void Sanitize()
        {
            if (CompactMode && DisplayMode == 0)
                DisplayMode = (int)DisplayModeKind.Compact;
            if (DisplayMode < 0 || DisplayMode > 2)
                DisplayMode = 0;

            EnsureProfilesExist(seedFromFlat: _loadedProfileMode < 0);
            if (_loadedProfileMode < 0)
                ApplyProfileToActive(DisplayMode);

            if (double.IsNaN(WindowWidth) || WindowWidth < 220 || WindowWidth > 3840)
                WindowWidth = 348;
            if (double.IsNaN(WindowHeight) || WindowHeight < 34 || WindowHeight > 2160)
                WindowHeight = 790;
            if (double.IsNaN(Opacity) || Opacity < 0.45 || Opacity > 1.0)
                Opacity = 0.90;
            if (double.IsNaN(TextScale) || TextScale < 0.75 || TextScale > 1.40)
                TextScale = 1.0;

            if (ColumnCountMode < 0 || ColumnCountMode > 3)
                ColumnCountMode = 0;
            if (BarPosition < 0 || BarPosition > 3)
                BarPosition = 1;
            if (BarMonitorDevice == null)
                BarMonitorDevice = "";

            if (string.IsNullOrWhiteSpace(Language))
                Language = DetectDefaultLanguage();
            Language = PulseDesk.Services.Loc.NormalizeLang(Language);
            PulseDesk.Services.Loc.Current = Language;

            if (RefreshIntervalMs != 500 && RefreshIntervalMs != 1000 && RefreshIntervalMs != 2000 && RefreshIntervalMs != 5000)
                RefreshIntervalMs = 1000;
            if (HighGpuTempThreshold < 70 || HighGpuTempThreshold > 105)
                HighGpuTempThreshold = 88;
            if (string.IsNullOrWhiteSpace(AccentTheme))
                AccentTheme = "Cyan";
            if (LowBatteryThreshold < 5 || LowBatteryThreshold > 50)
                LowBatteryThreshold = 15;
            if (FocusMinutes < 1 || FocusMinutes > 180)
                FocusMinutes = 25;

            if (string.IsNullOrWhiteSpace(WeatherCity))
            {
                WeatherCity = "Paris";
                WeatherCountry = "France";
                WeatherLat = 48.8566;
                WeatherLon = 2.3522;
            }
            if (WeatherLat < -90 || WeatherLat > 90 || WeatherLon < -180 || WeatherLon > 180)
            {
                WeatherLat = 48.8566;
                WeatherLon = 2.3522;
            }

            ModuleOrder = SanitizeOrderList(ModuleOrder, DefaultModuleOrder);
            BarModuleOrder = SanitizeOrderList(BarModuleOrder, DefaultBarModuleOrder);
            if (BarRightModules == null)
                BarRightModules = new List<string>(DefaultBarRightModules);
            if (ModuleColumns == null)
                ModuleColumns = new Dictionary<string, int>();
            if (ModuleSizes == null)
                ModuleSizes = new Dictionary<string, int>();
            if (ModuleSpans == null)
                ModuleSpans = new Dictionary<string, int>();
        }

        private static string DetectDefaultLanguage()
        {
            try
            {
                string two = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
                if (two == "fr" || two == "en" || two == "de" || two == "es" || two == "ru")
                    return two;
            }
            catch { }
            return "en";
        }

        private static string GetConfigPath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PulseDesk");
            return Path.Combine(dir, "config.json");
        }

        public static WidgetConfig Load()
        {
            try
            {
                string path = GetConfigPath();
                if (!File.Exists(path))
                    return new WidgetConfig();

                byte[] bytes = File.ReadAllBytes(path);
                using (var ms = new MemoryStream(bytes))
                {
                    var ser = new DataContractJsonSerializer(typeof(WidgetConfig));
                    var cfg = ser.ReadObject(ms) as WidgetConfig;
                    if (cfg == null)
                        return new WidgetConfig();
                    cfg._loadedProfileMode = -1;
                    cfg.Sanitize();
                    return cfg;
                }
            }
            catch
            {
                return new WidgetConfig();
            }
        }

        public void Save()
        {
            try
            {
                if (_loadedProfileMode < 0 || _loadedProfileMode > 2)
                    _loadedProfileMode = DisplayMode;
                CaptureActiveToProfile(_loadedProfileMode);
                Sanitize();

                string path = GetConfigPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string tmp = path + ".tmp";
                using (var ms = new MemoryStream())
                {
                    var ser = new DataContractJsonSerializer(typeof(WidgetConfig));
                    ser.WriteObject(ms, this);
                    File.WriteAllBytes(tmp, ms.ToArray());
                }
                if (File.Exists(path))
                    File.Replace(tmp, path, null);
                else
                    File.Move(tmp, path);
            }
            catch
            {
            }
        }
    }
}
