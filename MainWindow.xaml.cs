using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using PulseDesk.Models;
using PulseDesk.Services;

namespace PulseDesk
{
    public partial class MainWindow : Window
    {
        private const int HotkeyToggleVisId = 9001;
        private const int HotkeyToggleGhostId = 9002;
        private const uint VK_P = 0x50;
        private const double DefaultTaskbarHeightDip = 42.0;

        // Pre-frozen brushes for zero per-second UI heap allocations
        private static readonly SolidColorBrush BrushEmerald = Freeze(System.Windows.Media.Color.FromRgb(52, 211, 153));
        private static readonly SolidColorBrush BrushAmber = Freeze(System.Windows.Media.Color.FromRgb(251, 191, 36));
        private static readonly SolidColorBrush BrushRed = Freeze(System.Windows.Media.Color.FromRgb(248, 113, 113));
        private static readonly SolidColorBrush BrushCyan = Freeze(System.Windows.Media.Color.FromRgb(56, 189, 248));
        private static readonly SolidColorBrush BrushMuted = Freeze(System.Windows.Media.Color.FromRgb(148, 163, 184));
        private static readonly SolidColorBrush BrushDimSlate = Freeze(System.Windows.Media.Color.FromRgb(100, 116, 139));
        private static readonly SolidColorBrush BrushBarGrey = Freeze(System.Windows.Media.Color.FromRgb(71, 85, 105));
        private static readonly SolidColorBrush BrushLightText = Freeze(System.Windows.Media.Color.FromRgb(226, 232, 240));
        private static readonly SolidColorBrush BrushCardBorder = Freeze(System.Windows.Media.Color.FromArgb(30, 255, 255, 255));

        // Adaptive transparent-taskbar palette (used when BarTransparentBg=true over light Win11 taskbar)
        private static readonly SolidColorBrush BrushBarPrimaryDefault = Freeze(System.Windows.Media.Color.FromRgb(248, 250, 252));
        private static readonly SolidColorBrush BrushBarIconDefault = Freeze(System.Windows.Media.Color.FromRgb(203, 213, 225));
        private static readonly SolidColorBrush BrushBarVioletDefault = Freeze(System.Windows.Media.Color.FromRgb(167, 139, 250));
        private static readonly SolidColorBrush BrushDarkDivider = Freeze(System.Windows.Media.Color.FromArgb(36, 255, 255, 255));

        private static readonly SolidColorBrush BrushDarkInk = Freeze(System.Windows.Media.Color.FromRgb(15, 23, 42));
        private static readonly SolidColorBrush BrushSlateDark = Freeze(System.Windows.Media.Color.FromRgb(51, 65, 85));
        private static readonly SolidColorBrush BrushDarkIcon = Freeze(System.Windows.Media.Color.FromRgb(30, 41, 59));
        private static readonly SolidColorBrush BrushLightDivider = Freeze(System.Windows.Media.Color.FromArgb(52, 0, 0, 0));
        private static readonly SolidColorBrush BrushDarkCyan = Freeze(System.Windows.Media.Color.FromRgb(3, 105, 161));
        private static readonly SolidColorBrush BrushDarkViolet = Freeze(System.Windows.Media.Color.FromRgb(109, 40, 217));
        private static readonly SolidColorBrush BrushDarkEmerald = Freeze(System.Windows.Media.Color.FromRgb(4, 120, 87));
        private static readonly SolidColorBrush BrushDarkAmber = Freeze(System.Windows.Media.Color.FromRgb(180, 83, 9));
        private static readonly SolidColorBrush BrushDarkRed = Freeze(System.Windows.Media.Color.FromRgb(185, 28, 28));

        private static readonly string[] PctStrings = BuildPctStrings();

        private static string[] BuildPctStrings()
        {
            var arr = new string[101];
            for (int i = 0; i <= 100; i++)
                arr[i] = i + "%";
            return arr;
        }

        private static string PctStr(double pct)
        {
            int idx = (int)Math.Round(pct);
            if (idx < 0) idx = 0;
            else if (idx > 100) idx = 100;
            return PctStrings[idx];
        }

        private static SolidColorBrush Freeze(System.Windows.Media.Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private readonly WidgetConfig _config;
        private readonly SystemTelemetryService _sysService;
        private readonly GpuTelemetryService _gpuService;
        private readonly NetworkTelemetryService _netService;
        private readonly PeripheralBatteryService _batService;
        private readonly WeatherService _weatherService;
        private readonly AudioControlService _audioService;

        private readonly DispatcherTimer _clockTimer;
        private readonly DispatcherTimer _perfTimer;
        private readonly DispatcherTimer _peripheralTimer;
        private readonly DispatcherTimer _weatherTimer;

        // Persistent ObservableCollections (in-place updates, zero ItemsSource tree rebuilds)
        private readonly ObservableCollection<PeripheralViewItem> _periphItems = new ObservableCollection<PeripheralViewItem>();
        private readonly ObservableCollection<DriveViewItem> _driveItems = new ObservableCollection<DriveViewItem>();
        private readonly ObservableCollection<TopProcViewItem> _topProcItems = new ObservableCollection<TopProcViewItem>();

        private Forms.NotifyIcon _trayIcon;
        private Forms.ContextMenuStrip _trayMenu;
        private Forms.ToolStripMenuItem _trayGhostMenuItem;
        private Forms.ToolStripMenuItem _trayMonitorMenuItem;
        private Forms.ToolStripMenuItem _trayLangMenuItem;
        private System.Drawing.Icon _generatedTrayIcon;
        private HwndSource _hwndSource;
        private bool _hotkeyRegistered;
        private IntPtr _fgWinEventHook = IntPtr.Zero;
        private Win32Native.WinEventDelegate _fgHookDelegate;
        private IntPtr _trayHwndCache = IntPtr.Zero;
        private string _cachedTrayClass = "Shell_TrayWnd";
        private System.Drawing.Rectangle _targetMonitorBounds;
        private bool _hasTargetMonitorBounds;
        private TaskbarWingWindow _rightBarWing;
        private TaskbarSafeZones _barSafeZones;
        private bool _barProbeBusy;
        private DateTime _lastBarProbeUtc = DateTime.MinValue;
        private double _splitRightAnchorX;
        private double _splitMinX;
        private double _splitMaxX;
        private double _barLeftStartDip;
        private double _barLeftEndDip;
        private double _appliedMainBarScale = 1.0;
        private double _appliedWingBarScale = 1.0;
        private readonly ScaleTransform _mainBarScaleXf = new ScaleTransform(1.0, 1.0);
        private readonly ScaleTransform _wingBarScaleXf = new ScaleTransform(1.0, 1.0);
        private DispatcherTimer _startupTrimTimer;

        // Cached brushes & text values to minimize per-second allocations and WPF dirty-rect invalidations
        private int _lastBgAlpha = -1;
        private SolidColorBrush _cachedBgBrush;
        private int _lastBarBgAlpha = -1;
        private SolidColorBrush _cachedBarBgBrush;
        private int _lastDateDay = -1;
        private string _lastClockHm;
        private string _lastClockSec;
        private int _lastUptimeMin = -1;
        private int _lastCpuPctInt = -1;
        private int _lastCpuTempInt = -999;
        private string _lastCpuTempSrc;
        private int _lastRamPctInt = -1;
        private int _lastGpuPctInt = -1;
        private int _lastGpuTempInt = -999;
        private int _lastGpuHotspotInt = -999;
        private string _lastNetDown;
        private string _lastNetUp;
        private long _lastNetPingVal = long.MinValue;
        private readonly List<string> _gpuMetaParts = new List<string>(3);
        private readonly List<string> _compactParts = new List<string>(4);
        private readonly List<string> _periphCompactParts = new List<string>(4);

        private bool _isExiting;
        private bool _isApplyingConfig;
        private bool _isSyncingVolumeSlider;
        private bool _caffeineActive;
        private bool _periphScanBusy;
        private bool _weatherFetchBusy;
        private bool _userHidden;
        private bool _autoHiddenFullscreen;
        private bool _gpuAlertedHigh;
        private bool _pendingFocusDoneBalloon;
        private int _lowestPeriphPct = -1;
        private int _perfTickCount;
        private int _clockTickCount;
        private bool _useLightBarPalette;
        private List<PeripheralBatteryInfo> _lastPeripherals;
        private readonly HashSet<string> _alertedLowBatIds = new HashSet<string>();

        private int _focusRemainingSec;
        private bool _focusRunning;
        private WeatherInfo _lastWeather;

        // Cached audio state
        private int _lastVolPct = -1;
        private bool _lastMuted;
        private string _lastAudioDev;

        // Multi-column layout, widget sizing & drag-reorder state
        private readonly Dictionary<string, Border> _moduleCards = new Dictionary<string, Border>();
        private readonly Dictionary<string, StackPanel> _cardEditBars = new Dictionary<string, StackPanel>();
        private readonly Dictionary<string, Button> _cardUpBtns = new Dictionary<string, Button>();
        private readonly Dictionary<string, Button> _cardDownBtns = new Dictionary<string, Button>();
        private readonly Dictionary<string, Button> _cardSizeBtns = new Dictionary<string, Button>();
        private readonly Dictionary<string, Button> _cardSpanBtns = new Dictionary<string, Button>();
        private readonly List<StackPanel> _columnPanels = new List<StackPanel>();
        private int _activeCols = 1;
        private bool _editLayoutMode;
        private Border _dragCard;
        private System.Windows.Point _dragStartPt;
        private bool _isCardDragging;
        private int _dropTargetCol;
        private string _dropTargetCardId;
        private bool _dropInsertAfter;

        public MainWindow()
        {
            InitializeComponent();

            _config = WidgetConfig.Load();
            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
            {
                ShowActivated = false;
                if (_config.BarPosition != 2)
                    Topmost = true;
            }
            else if (_config.AlwaysOnTop)
            {
                Topmost = true;
            }
            _sysService = new SystemTelemetryService();
            _gpuService = new GpuTelemetryService();
            _netService = new NetworkTelemetryService();
            _batService = new PeripheralBatteryService();
            _weatherService = new WeatherService();
            _audioService = new AudioControlService();

            _focusRemainingSec = _config.FocusMinutes * 60;

            ListPeripherals.ItemsSource = _periphItems;
            ListBarPeripherals.ItemsSource = _periphItems;
            ListDrives.ItemsSource = _driveItems;
            ListTopProcesses.ItemsSource = _topProcItems;

            RegisterModuleCards();

            _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clockTimer.Tick += ClockTimer_Tick;

            _perfTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_config.RefreshIntervalMs) };
            _perfTimer.Tick += PerfTimer_Tick;

            _peripheralTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _peripheralTimer.Tick += delegate { RefreshPeripheralsAsync(); };

            _weatherTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
            _weatherTimer.Tick += delegate { RefreshWeatherAsync(); };

            _startupTrimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _startupTrimTimer.Tick += delegate
            {
                _startupTrimTimer.Stop();
                TrimWorkingSet();
            };
        }

        private void RegisterModuleCards()
        {
            _moduleCards["clock"] = CardClock;
            _moduleCards["focus"] = CardFocusTimer;
            _moduleCards["weather"] = CardWeather;
            _moduleCards["peripherals"] = CardPeripherals;
            _moduleCards["cpu"] = CardCpu;
            _moduleCards["ram"] = CardRam;
            _moduleCards["gpu"] = CardGpu;
            _moduleCards["network"] = CardNetwork;
            _moduleCards["storage"] = CardStorage;
            _moduleCards["topprocs"] = CardTopProcesses;
            _moduleCards["audio"] = CardAudio;
            _moduleCards["actions"] = CardQuickActions;

            foreach (var kv in _moduleCards)
            {
                string id = kv.Key;
                Border card = kv.Value;

                UIElement inner = card.Child;
                if (inner != null)
                {
                    card.Child = null;
                    var hostGrid = new Grid();
                    hostGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    hostGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                    var editBar = CreateCardEditToolbar(id);
                    Grid.SetRow(editBar, 0);
                    Grid.SetRow(inner, 1);
                    hostGrid.Children.Add(editBar);
                    hostGrid.Children.Add(inner);
                    card.Child = hostGrid;
                }

                card.PreviewMouseLeftButtonDown += Card_PreviewMouseLeftButtonDown;
            }
        }

        private StackPanel CreateCardEditToolbar(string id)
        {
            var bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 0, 4),
                Visibility = Visibility.Collapsed
            };

            var btnUp = MakeMicroToolBtn("\u25B2", Loc.Get("tip_card_up"), delegate { MoveWidgetOrder(id, -1, false); });
            var btnDown = MakeMicroToolBtn("\u25BC", Loc.Get("tip_card_down"), delegate { MoveWidgetOrder(id, 1, false); });
            var btnSize = MakeMicroToolBtn("M", Loc.Get("tip_card_size"), delegate { CycleWidgetSize(id); });
            var btnSpan = MakeMicroToolBtn(Loc.Get("span_1col"), Loc.Get("tip_card_span"), delegate { ToggleWidgetSpan(id); });

            bar.Children.Add(btnUp);
            bar.Children.Add(btnDown);
            bar.Children.Add(btnSize);
            bar.Children.Add(btnSpan);

            _cardEditBars[id] = bar;
            _cardUpBtns[id] = btnUp;
            _cardDownBtns[id] = btnDown;
            _cardSizeBtns[id] = btnSize;
            _cardSpanBtns[id] = btnSpan;
            return bar;
        }

        private Button MakeMicroToolBtn(string text, string tip, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                ToolTip = tip,
                MinWidth = 20,
                Height = 18,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(3, 0, 0, 0),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushLightText,
                Background = Freeze(System.Windows.Media.Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            var pill = Application.Current.TryFindResource("PillBtnStyle") as Style;
            if (pill != null) btn.Style = pill;
            btn.Click += onClick;
            return btn;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            InitHwndHooksAndFlags();
            InitTrayIcon();
            ApplyLocalization();
            SyncControlsFromConfig();
            ApplyConfigToUi();

            UpdateClockUi();
            UpdateFocusTimerUi();
            RefreshPerfTick(true);
            RefreshAudioUi();
            RefreshPowerPlanHighlight();
            RefreshPeripheralsAsync();
            RefreshWeatherAsync();

            _clockTimer.Start();
            _perfTimer.Start();
            _peripheralTimer.Start();
            _weatherTimer.Start();

            Application.Current.SessionEnding += delegate { CleanupOnExit(); };

            TrimWorkingSet();
            _startupTrimTimer.Start();
        }

        private static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, false);
                Win32Native.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }

        private void InitHwndHooksAndFlags()
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                IntPtr hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero) return;

                _hwndSource = HwndSource.FromHwnd(hwnd);
                if (_hwndSource != null)
                    _hwndSource.AddHook(WndProcHook);

                ApplyWin32ExStyles();
                UpdateGlobalHotkeys();
            }
            catch { }
        }

        private void ApplyWin32ExStyles()
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                IntPtr hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero) return;

                int exStyle = Win32Native.GetWindowLong(hwnd, Win32Native.GWL_EXSTYLE);
                exStyle |= Win32Native.WS_EX_TOOLWINDOW;

                bool ghost = _config.ClickThroughMode && PanelSettings.Visibility != Visibility.Visible;
                if (ghost)
                    exStyle |= Win32Native.WS_EX_TRANSPARENT;
                else
                    exStyle &= ~Win32Native.WS_EX_TRANSPARENT;

                bool isBarOverlay = _config.DisplayMode == (int)DisplayModeKind.TaskbarBar && PanelSettings.Visibility != Visibility.Visible;
                if (isBarOverlay)
                    exStyle |= Win32Native.WS_EX_NOACTIVATE;
                else
                    exStyle &= ~Win32Native.WS_EX_NOACTIVATE;

                Win32Native.SetWindowLong(hwnd, Win32Native.GWL_EXSTYLE, exStyle);
            }
            catch { }
        }

        private void UpdateGlobalHotkeys()
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                IntPtr hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero) return;

                if (_hotkeyRegistered)
                {
                    Win32Native.UnregisterHotKey(hwnd, HotkeyToggleVisId);
                    Win32Native.UnregisterHotKey(hwnd, HotkeyToggleGhostId);
                    _hotkeyRegistered = false;
                }

                if (_config.GlobalHotkeyEnabled)
                {
                    bool ok1 = Win32Native.RegisterHotKey(hwnd, HotkeyToggleVisId, Win32Native.MOD_ALT | Win32Native.MOD_NOREPEAT, VK_P);
                    bool ok2 = Win32Native.RegisterHotKey(hwnd, HotkeyToggleGhostId, Win32Native.MOD_ALT | Win32Native.MOD_CONTROL | Win32Native.MOD_NOREPEAT, VK_P);
                    _hotkeyRegistered = ok1 || ok2;
                }
            }
            catch { }
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Native.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HotkeyToggleVisId)
                {
                    ToggleWidgetVisibility();
                    handled = true;
                }
                else if (id == HotkeyToggleGhostId)
                {
                    _config.ClickThroughMode = !_config.ClickThroughMode;
                    SyncControlsFromConfig();
                    ApplyConfigToUi();
                    SaveConfig();
                    handled = true;
                }
            }
            else if (msg == Win32Native.WM_DISPLAYCHANGE)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (!IsLoaded) return;
                    if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
                        PositionTaskbarBar();
                    else if (_config.DisplayMode == (int)DisplayModeKind.Widget)
                        PositionWidgetWindowSafely();
                    HighlightSettingButtons();
                }));
            }
            return IntPtr.Zero;
        }

        private void PositionWidgetWindowSafely()
        {
            var area = SystemParameters.WorkArea;
            _isApplyingConfig = true;
            try
            {
                Width = _config.WindowWidth;
                Height = _config.WindowHeight;
                if (_config.HasSavedPosition)
                {
                    double x = _config.WindowLeft;
                    double y = _config.WindowTop;
                    if (x < SystemParameters.VirtualScreenLeft - 50 ||
                        x > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100)
                        x = area.Right - Width - 16;
                    if (y < SystemParameters.VirtualScreenTop ||
                        y > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
                        y = area.Top + 16;
                    Left = x;
                    Top = y;
                }
                else
                {
                    Left = area.Right - Width - 18;
                    Top = area.Top + 18;
                }
            }
            finally
            {
                _isApplyingConfig = false;
            }
        }

        // =========================================================================
        // EMBEDDED WINDOWS 11 TASKBAR OVERLAY & Z-ORDER PRESERVATION
        // =========================================================================

        private void EnsureWinEventHook()
        {
            if (_fgWinEventHook != IntPtr.Zero) return;
            try
            {
                _fgHookDelegate = new Win32Native.WinEventDelegate(OnForegroundWinEvent);
                _fgWinEventHook = Win32Native.SetWinEventHook(
                    Win32Native.EVENT_SYSTEM_FOREGROUND,
                    Win32Native.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero,
                    _fgHookDelegate,
                    0,
                    0,
                    Win32Native.WINEVENT_OUTOFCONTEXT);
            }
            catch { }
        }

        private void RemoveWinEventHook()
        {
            if (_fgWinEventHook != IntPtr.Zero)
            {
                try { Win32Native.UnhookWinEvent(_fgWinEventHook); }
                catch { }
                _fgWinEventHook = IntPtr.Zero;
            }
            _fgHookDelegate = null;
        }

        private void OnForegroundWinEvent(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (_isExiting) return;
            if (_config.DisplayMode != (int)DisplayModeKind.TaskbarBar || PanelSettings.Visibility == Visibility.Visible)
                return;

            IntPtr tray = _trayHwndCache;
            if (tray == IntPtr.Zero)
            {
                tray = Win32Native.FindWindow("Shell_TrayWnd", null);
                _trayHwndCache = tray;
            }

            if (tray != IntPtr.Zero && hwnd == tray)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar &&
                        PanelSettings.Visibility != Visibility.Visible &&
                        IsVisible)
                    {
                        EnsureAllTaskbarWindowsAbove(true);
                        ScheduleBarSafeZoneProbe(false);
                    }
                }));
            }
            else if (_config.BarPosition != 2 && (DateTime.UtcNow - _lastBarProbeUtc).TotalSeconds >= 0.9)
            {
                ScheduleBarSafeZoneProbe(false);
            }
        }

        private bool IsFullscreenOnActiveMonitor()
        {
            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar && _hasTargetMonitorBounds)
            {
                return SystemTelemetryService.IsForegroundFullscreenOnBounds(
                    _targetMonitorBounds.Left,
                    _targetMonitorBounds.Top,
                    _targetMonitorBounds.Right,
                    _targetMonitorBounds.Bottom);
            }

            try
            {
                var helper = new WindowInteropHelper(this);
                if (helper.Handle != IntPtr.Zero)
                {
                    var scr = Forms.Screen.FromHandle(helper.Handle);
                    if (scr != null)
                    {
                        return SystemTelemetryService.IsForegroundFullscreenOnBounds(
                            scr.Bounds.Left,
                            scr.Bounds.Top,
                            scr.Bounds.Right,
                            scr.Bounds.Bottom);
                    }
                }
            }
            catch { }

            return SystemTelemetryService.IsForegroundFullscreen();
        }

        private static bool IsWindowInFrontOf(IntPtr targetAbove, IntPtr me)
        {
            if (targetAbove == IntPtr.Zero || me == IntPtr.Zero) return false;
            IntPtr cur = Win32Native.GetWindow(me, Win32Native.GW_HWNDPREV);
            int steps = 0;
            while (cur != IntPtr.Zero && steps < 400)
            {
                if (cur == targetAbove) return true;
                cur = Win32Native.GetWindow(cur, Win32Native.GW_HWNDPREV);
                steps++;
            }
            return false;
        }

        private void EnsureAboveTaskbar(bool force)
        {
            EnsureWindowAboveTaskbar(this, force);
        }

        private void EnsureAllTaskbarWindowsAbove(bool force)
        {
            EnsureWindowAboveTaskbar(this, force);
            if (_rightBarWing != null && _rightBarWing.IsVisible)
                EnsureWindowAboveTaskbar(_rightBarWing, force);
        }

        private void EnsureWindowAboveTaskbar(Window win, bool force)
        {
            if (win == null || !win.IsVisible) return;
            if (_config.HideInFullscreen && IsFullscreenOnActiveMonitor())
                return;

            try
            {
                var helper = new WindowInteropHelper(win);
                IntPtr hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero) return;

                int curEx = Win32Native.GetWindowLong(hwnd, Win32Native.GWL_EXSTYLE);
                bool hasTopmost = (curEx & Win32Native.WS_EX_TOPMOST) != 0;
                if (!force && hasTopmost && (_trayHwndCache == IntPtr.Zero || !IsWindowInFrontOf(_trayHwndCache, hwnd)))
                    return;

                if (!hasTopmost)
                {
                    win.Topmost = false;
                    win.Topmost = true;
                }

                Win32Native.SetWindowPos(
                    hwnd,
                    Win32Native.HWND_TOPMOST,
                    0, 0, 0, 0,
                    Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
            }
            catch { }
        }

        private int ResolveTargetScreenIndex(Forms.Screen[] screens)
        {
            if (screens == null || screens.Length == 0) return -1;

            if (!string.IsNullOrEmpty(_config.BarMonitorDevice))
            {
                for (int i = 0; i < screens.Length; i++)
                {
                    if (string.Equals(screens[i].DeviceName, _config.BarMonitorDevice, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }

            for (int i = 0; i < screens.Length; i++)
            {
                if (screens[i].Primary) return i;
            }
            return 0;
        }

        private void ResolveTargetScreenAndTray(
            out Forms.Screen targetScreen,
            out int activeIdx,
            out Forms.Screen[] allScreens,
            out IntPtr trayHwnd,
            out string trayClass)
        {
            allScreens = Forms.Screen.AllScreens;
            activeIdx = ResolveTargetScreenIndex(allScreens);
            targetScreen = (activeIdx >= 0 && activeIdx < allScreens.Length)
                ? allScreens[activeIdx]
                : Forms.Screen.PrimaryScreen;

            IntPtr bestHwnd = IntPtr.Zero;
            string bestClass = "Shell_TrayWnd";
            long bestOverlap = -1;
            bool bestVisible = false;

            System.Drawing.Rectangle targetBounds = targetScreen != null
                ? targetScreen.Bounds
                : new System.Drawing.Rectangle(0, 0, 1920, 1080);

            Win32Native.EnumWindows(delegate (IntPtr hWnd, IntPtr lParam)
            {
                var sb = new StringBuilder(64);
                Win32Native.GetClassName(hWnd, sb, sb.Capacity);
                string cls = sb.ToString();
                if (cls != "Shell_TrayWnd" && cls != "Shell_SecondaryTrayWnd")
                    return true;

                Win32Native.RECT rc;
                if (!Win32Native.GetWindowRect(hWnd, out rc))
                    return true;

                var rect = System.Drawing.Rectangle.FromLTRB(rc.left, rc.top, rc.right, rc.bottom);
                var inter = System.Drawing.Rectangle.Intersect(rect, targetBounds);
                if (inter.Width <= 0 || inter.Height <= 0)
                    return true;

                long area = (long)inter.Width * (long)inter.Height;
                bool vis = Win32Native.IsWindowVisible(hWnd);

                if (bestHwnd == IntPtr.Zero ||
                    (vis && !bestVisible) ||
                    (vis == bestVisible && area > bestOverlap))
                {
                    bestHwnd = hWnd;
                    bestClass = cls;
                    bestOverlap = area;
                    bestVisible = vis;
                }
                return true;
            }, IntPtr.Zero);

            if (bestHwnd == IntPtr.Zero && (targetScreen == null || targetScreen.Primary))
            {
                bestHwnd = Win32Native.FindWindow("Shell_TrayWnd", null);
                bestClass = "Shell_TrayWnd";
            }

            trayHwnd = bestHwnd;
            trayClass = bestClass;
            _trayHwndCache = trayHwnd;
            _cachedTrayClass = trayClass;
            _targetMonitorBounds = targetBounds;
            _hasTargetMonitorBounds = true;
        }

        private static readonly string[] BarModuleIds = new[]
        {
            "weather", "peripherals", "cpu", "ram", "gpu", "network", "audio", "clock"
        };

        private static string GetBarModuleTitle(string id)
        {
            switch (id)
            {
                case "weather": return Loc.Get("mod_weather");
                case "peripherals": return Loc.Get("mod_peripherals");
                case "cpu": return Loc.Get("mod_cpu");
                case "ram": return Loc.Get("mod_ram");
                case "gpu": return Loc.Get("mod_gpu");
                case "network": return Loc.Get("mod_network");
                case "audio": return Loc.Get("mod_audio");
                case "clock": return Loc.Get("mod_clock_short");
                default: return id;
            }
        }

        private FrameworkElement GetBarSegmentById(string id)
        {
            switch (id)
            {
                case "weather": return BarSegWeather;
                case "peripherals": return BarSegPeripherals;
                case "cpu": return BarSegCpu;
                case "ram": return BarSegRam;
                case "gpu": return BarSegGpu;
                case "network": return BarSegNet;
                case "audio": return BarSegAudio;
                case "clock": return BarSegClock;
                default: return null;
            }
        }

        private Border GetDividerForSegment(UIElement seg)
        {
            if (ReferenceEquals(seg, BarSegPeripherals)) return DivBarPeripherals;
            if (ReferenceEquals(seg, BarSegCpu)) return DivBarCpu;
            if (ReferenceEquals(seg, BarSegRam)) return DivBarRam;
            if (ReferenceEquals(seg, BarSegGpu)) return DivBarGpu;
            if (ReferenceEquals(seg, BarSegNet)) return DivBarNet;
            if (ReferenceEquals(seg, BarSegAudio)) return DivBarAudio;
            if (ReferenceEquals(seg, BarSegClock)) return DivBarClock;
            if (ReferenceEquals(seg, BarSegControls)) return DivBarControls;
            return null;
        }

        private void EnsureRightWingWindow()
        {
            if (_rightBarWing != null) return;
            _rightBarWing = new TaskbarWingWindow();
            _rightBarWing.SizeChanged += RightBarWing_SizeChanged;
            _rightBarWing.MouseLeftButtonUp += delegate { EnsureAllTaskbarWindowsAbove(true); };
            _rightBarWing.Closed += delegate { _rightBarWing = null; };
        }

        private void HideRightBarWing()
        {
            if (_rightBarWing != null && _rightBarWing.IsVisible)
                _rightBarWing.Hide();
        }

        private void ReturnAllSegmentsToLeftBar()
        {
            if (_rightBarWing != null && _rightBarWing.WingHostPanel.Children.Count > 0)
            {
                var moved = new List<UIElement>();
                foreach (UIElement el in _rightBarWing.WingHostPanel.Children)
                    moved.Add(el);
                _rightBarWing.WingHostPanel.Children.Clear();
            }

            CardTaskbarBar.Children.Clear();
            CardTaskbarBar.Children.Add(BarAccentDot);
            List<string> order = _config.BarModuleOrder ?? new List<string>(WidgetConfig.DefaultBarModuleOrder);
            for (int i = 0; i < order.Count; i++)
            {
                var seg = GetBarSegmentById(order[i]);
                if (seg != null) CardTaskbarBar.Children.Add(seg);
            }
            CardTaskbarBar.Children.Add(BarSegControls);
        }

        private void UpdateWingLeadingDividers(StackPanel panel)
        {
            if (panel == null) return;
            bool anyVisibleBefore = false;
            for (int i = 0; i < panel.Children.Count; i++)
            {
                var el = panel.Children[i];
                if (ReferenceEquals(el, BarAccentDot)) continue;
                if (el.Visibility != Visibility.Visible) continue;

                var div = GetDividerForSegment(el);
                if (div != null)
                    div.Visibility = anyVisibleBefore ? Visibility.Visible : Visibility.Collapsed;
                anyVisibleBefore = true;
            }
        }

        private void ApplyRightWingVisualStyle()
        {
            if (_rightBarWing == null) return;
            if (_config.BarTransparentBg)
            {
                _rightBarWing.RootShell.Background = Freeze(System.Windows.Media.Color.FromArgb(2, 0, 0, 0));
                _rightBarWing.RootShell.BorderThickness = new Thickness(0);
                _rightBarWing.ShadowRing.Margin = new Thickness(0);
                _rightBarWing.ShadowRing.BorderThickness = new Thickness(0);
                _rightBarWing.ShadowRing.CornerRadius = new CornerRadius(0);
                _rightBarWing.RootShell.CornerRadius = new CornerRadius(6);
                _rightBarWing.RootContentHost.Padding = new Thickness(4, 1, 4, 1);
            }
            else
            {
                byte barAlpha = (byte)Math.Max(140, Math.Min(248, (int)Math.Round(_config.Opacity * 245.0)));
                _rightBarWing.RootShell.Background = GetCachedBarBgBrush(barAlpha);
                _rightBarWing.RootShell.BorderThickness = new Thickness(1);
                _rightBarWing.ShadowRing.Margin = new Thickness(0);
                _rightBarWing.ShadowRing.BorderThickness = new Thickness(0);
                _rightBarWing.ShadowRing.CornerRadius = new CornerRadius(8);
                _rightBarWing.RootShell.CornerRadius = new CornerRadius(8);
                _rightBarWing.RootContentHost.Padding = new Thickness(5, 1, 5, 1);
            }
            _rightBarWing.ApplyWin32Flags(_config.ClickThroughMode);
        }

        private SolidColorBrush GetCachedBgBrush(byte alpha)
        {
            if (_cachedBgBrush == null || _lastBgAlpha != alpha)
            {
                _lastBgAlpha = alpha;
                _cachedBgBrush = Freeze(System.Windows.Media.Color.FromArgb(alpha, 13, 18, 27));
            }
            return _cachedBgBrush;
        }

        private SolidColorBrush GetCachedBarBgBrush(byte alpha)
        {
            if (_cachedBarBgBrush == null || _lastBarBgAlpha != alpha)
            {
                _lastBarBgAlpha = alpha;
                _cachedBarBgBrush = Freeze(System.Windows.Media.Color.FromArgb(alpha, 18, 22, 31));
            }
            return _cachedBarBgBrush;
        }

        private void ResetTextCaches()
        {
            _lastDateDay = -1;
            _lastClockHm = null;
            _lastClockSec = null;
            _lastUptimeMin = -1;
            _lastCpuPctInt = -1;
            _lastCpuTempInt = -999;
            _lastCpuTempSrc = null;
            _lastRamPctInt = -1;
            _lastGpuPctInt = -1;
            _lastGpuTempInt = -999;
            _lastGpuHotspotInt = -999;
            _lastNetDown = null;
            _lastNetUp = null;
            _lastNetPingVal = long.MinValue;
        }

        private static bool IsDescendantOf(DependencyObject ancestor, DependencyObject node)
        {
            while (node != null)
            {
                if (ReferenceEquals(node, ancestor)) return true;
                node = VisualTreeHelper.GetParent(node);
            }
            return false;
        }

        private void SetPanelScale(StackPanel panel, bool isRightWing, double scale)
        {
            double clamped = Math.Max(0.54, Math.Min(1.22, scale));
            double prev = isRightWing ? _appliedWingBarScale : _appliedMainBarScale;
            if (Math.Abs(clamped - prev) <= 0.008 && panel.LayoutTransform != Transform.Identity && Math.Abs(clamped - 1.0) > 0.008)
                return;

            if (isRightWing) _appliedWingBarScale = clamped;
            else _appliedMainBarScale = clamped;

            if (Math.Abs(clamped - 1.0) <= 0.008)
            {
                panel.LayoutTransform = Transform.Identity;
            }
            else
            {
                var xf = isRightWing ? _wingBarScaleXf : _mainBarScaleXf;
                xf.ScaleX = clamped;
                xf.ScaleY = clamped;
                if (!ReferenceEquals(panel.LayoutTransform, xf))
                    panel.LayoutTransform = xf;
            }
        }

        private double FitBarPanelToWidth(StackPanel panel, bool isRightWing, double chromePad, double userScale, double barH, double availW)
        {
            bool ownsCity = IsDescendantOf(panel, TxtBarWeatherCity);
            bool ownsPing = IsDescendantOf(panel, TxtBarPing);
            bool ownsDot = IsDescendantOf(panel, BarAccentDot);

            bool showCityBase = _config.ShowWeather && !string.IsNullOrEmpty(TxtBarWeatherCity.Text);
            bool showPingBase = _config.ShowPing && !string.IsNullOrEmpty(TxtBarPing.Text);
            bool showDotBase = ownsDot && HasAnyVisibleSegment(panel);

            if (ownsCity) TxtBarWeatherCity.Visibility = showCityBase ? Visibility.Visible : Visibility.Collapsed;
            if (ownsPing) TxtBarPing.Visibility = showPingBase ? Visibility.Visible : Visibility.Collapsed;
            if (ownsDot) BarAccentDot.Visibility = showDotBase ? Visibility.Visible : Visibility.Collapsed;

            // Temporarily measure natural width at identity scale (batched within a single UI tick => zero flicker)
            double contentBudget = Math.Max(30.0, availW - chromePad);
            panel.Measure(new System.Windows.Size(double.PositiveInfinity, barH));
            double curScale = isRightWing ? _appliedWingBarScale : _appliedMainBarScale;
            if (ReferenceEquals(panel.LayoutTransform, Transform.Identity) || curScale <= 0.01)
                curScale = 1.0;

            double natW = panel.DesiredSize.Width / curScale;
            if (natW <= 0.1) natW = 40.0;

            double fitScale = Math.Min(userScale, contentBudget / natW);

            // Progressive graceful decluttering before shrinking text below 88%
            if (fitScale < 0.88 && ownsCity && showCityBase)
            {
                TxtBarWeatherCity.Visibility = Visibility.Collapsed;
                panel.Measure(new System.Windows.Size(double.PositiveInfinity, barH));
                natW = panel.DesiredSize.Width / curScale;
                fitScale = Math.Min(userScale, contentBudget / Math.Max(1.0, natW));
            }

            if (fitScale < 0.82 && ownsPing && showPingBase)
            {
                TxtBarPing.Visibility = Visibility.Collapsed;
                panel.Measure(new System.Windows.Size(double.PositiveInfinity, barH));
                natW = panel.DesiredSize.Width / curScale;
                fitScale = Math.Min(userScale, contentBudget / Math.Max(1.0, natW));
            }

            if (fitScale < 0.80 && ownsDot && showDotBase)
            {
                BarAccentDot.Visibility = Visibility.Collapsed;
                panel.Measure(new System.Windows.Size(double.PositiveInfinity, barH));
                natW = panel.DesiredSize.Width / curScale;
                fitScale = Math.Min(userScale, contentBudget / Math.Max(1.0, natW));
            }

            double finalScale = Math.Max(0.54, Math.Min(userScale, fitScale));
            SetPanelScale(panel, isRightWing, finalScale);
            return Math.Min(availW, Math.Max(36.0, natW * finalScale + chromePad));
        }

        private bool HasAnyVisibleSegment(StackPanel panel)
        {
            for (int i = 0; i < panel.Children.Count; i++)
            {
                var el = panel.Children[i];
                if (!ReferenceEquals(el, BarAccentDot) && el.Visibility == Visibility.Visible)
                    return true;
            }
            return false;
        }

        private void ScheduleBarSafeZoneProbe(bool forceApply)
        {
            if (_barProbeBusy || _isExiting) return;
            if (_config.DisplayMode != (int)DisplayModeKind.TaskbarBar ||
                PanelSettings.Visibility == Visibility.Visible ||
                _config.BarPosition == 2)
                return;

            IntPtr trayHwnd = _trayHwndCache;
            string trayClass = _cachedTrayClass ?? "Shell_TrayWnd";
            if (trayHwnd == IntPtr.Zero) return;

            _barProbeBusy = true;
            _lastBarProbeUtc = DateTime.UtcNow;

            Task.Run(delegate { return TaskbarLayoutProbe.Probe(trayHwnd, trayClass); })
                .ContinueWith(delegate (Task<TaskbarSafeZones> t)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        _barProbeBusy = false;
                        if (_isExiting || t.IsFaulted || !t.Result.IsValid) return;
                        if (_config.DisplayMode != (int)DisplayModeKind.TaskbarBar ||
                            PanelSettings.Visibility == Visibility.Visible ||
                            _config.BarPosition == 2)
                            return;

                        TaskbarSafeZones z = t.Result;
                        if (z.TrayHwnd != _trayHwndCache) return;

                        bool changed = z.DiffersFrom(_barSafeZones);
                        _barSafeZones = z;
                        if (changed || forceApply)
                            ApplyTaskbarBoundsAndFit(z);
                        else
                        {
                            // Guard against silent clipping if text widened since last probe
                            double fromDevX = 1.0;
                            var psrc = PresentationSource.FromVisual(this);
                            if (psrc != null && psrc.CompositionTarget != null)
                                fromDevX = psrc.CompositionTarget.TransformFromDevice.M11;
                            double availMain = (_config.BarPosition == 1 ? (z.RightEndPx - z.RightStartPx) : (z.LeftEndPx - z.LeftStartPx)) * fromDevX;
                            double availWing = (z.RightEndPx - z.RightStartPx) * fromDevX;
                            if (ActualWidth > availMain + 1.0 || (_rightBarWing != null && _rightBarWing.IsVisible && _rightBarWing.ActualWidth > availWing + 1.0))
                                ApplyTaskbarBoundsAndFit(z);
                        }
                    }));
                });
        }

        private void SyncSplitBarSegments(bool isSplit)
        {
            ReturnAllSegmentsToLeftBar();

            if (!isSplit)
            {
                BarAccentDot.Visibility = Visibility.Visible;
                UpdateWingLeadingDividers(CardTaskbarBar);
                HideRightBarWing();
                return;
            }

            EnsureRightWingWindow();
            ApplyRightWingVisualStyle();

            List<string> order = _config.BarModuleOrder ?? new List<string>(WidgetConfig.DefaultBarModuleOrder);
            var rightSet = new HashSet<string>(_config.BarRightModules ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < order.Count; i++)
            {
                string id = order[i];
                if (!rightSet.Contains(id)) continue;
                var seg = GetBarSegmentById(id);
                if (seg != null)
                {
                    CardTaskbarBar.Children.Remove(seg);
                    _rightBarWing.WingHostPanel.Children.Add(seg);
                }
            }

            // Keep action controls cleanly on the right wing in split mode
            CardTaskbarBar.Children.Remove(BarSegControls);
            _rightBarWing.WingHostPanel.Children.Add(BarSegControls);

            bool anyLeftVisible = false;
            for (int i = 0; i < CardTaskbarBar.Children.Count; i++)
            {
                var el = CardTaskbarBar.Children[i];
                if (!ReferenceEquals(el, BarAccentDot) && el.Visibility == Visibility.Visible)
                {
                    anyLeftVisible = true;
                    break;
                }
            }
            BarAccentDot.Visibility = anyLeftVisible ? Visibility.Visible : Visibility.Collapsed;

            UpdateWingLeadingDividers(CardTaskbarBar);
            UpdateWingLeadingDividers(_rightBarWing.WingHostPanel);
        }

        private void RightBarWing_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_isApplyingConfig || _rightBarWing == null || !_rightBarWing.IsVisible) return;
            if (_config.DisplayMode != (int)DisplayModeKind.TaskbarBar ||
                PanelSettings.Visibility == Visibility.Visible ||
                _config.BarPosition != 3)
                return;

            if (Math.Abs(e.PreviousSize.Width - e.NewSize.Width) > 1.5)
            {
                double availR = Math.Max(40.0, _splitMaxX - _splitMinX);
                if (e.NewSize.Width > availR + 0.5 && _barSafeZones.IsValid)
                {
                    ApplyTaskbarBoundsAndFit(_barSafeZones);
                }
                else
                {
                    double newW = Math.Max(36.0, Math.Min(availR, e.NewSize.Width));
                    double maxL = Math.Max(_splitMinX, _splitMaxX - newW);
                    _rightBarWing.Left = Math.Max(_splitMinX, Math.Min(maxL, _splitRightAnchorX - newW));
                }
            }
        }

        private void ApplyTaskbarBoundsAndFit(TaskbarSafeZones z)
        {
            if (_config.DisplayMode != (int)DisplayModeKind.TaskbarBar ||
                PanelSettings.Visibility == Visibility.Visible)
                return;

            double fromDevX = 1.0, fromDevY = 1.0;
            var src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                fromDevX = src.CompositionTarget.TransformFromDevice.M11;
                fromDevY = src.CompositionTarget.TransformFromDevice.M22;
            }

            double trayLeft = z.TrayLeft * fromDevX;
            double trayTop = z.TrayTop * fromDevY;
            double trayRight = z.TrayRight * fromDevX;
            double trayBottom = z.TrayBottom * fromDevY;

            double leftStart = z.LeftStartPx * fromDevX;
            double leftEnd = z.LeftEndPx * fromDevX;
            double rightStart = z.RightStartPx * fromDevX;
            double rightEnd = z.RightEndPx * fromDevX;

            double trayH = Math.Max(36.0, trayBottom - trayTop);
            double userScale = Math.Max(0.82, Math.Min(1.22, _config.TextScale));
            double barH = (userScale > 1.06) ? Math.Max(36.0, trayH - 2.0) : Math.Max(34.0, trayH - 6.0);
            double verticalCenteredTop = trayTop + Math.Max(1.0, (trayH - barH) * 0.5);
            double mainChromePad = _config.BarTransparentBg ? 8.0 : 16.0;
            double wingChromePad = _config.BarTransparentBg ? 8.0 : 12.0;

            _isApplyingConfig = true;
            try
            {
                bool isSplit = _config.BarPosition == 3;
                MinWidth = 36;
                SizeToContent = SizeToContent.Width;
                Height = barH;

                if (_config.BarPosition == 0) // Left docked safely before Start / first icon
                {
                    double availL = Math.Max(48.0, leftEnd - leftStart);
                    MaxWidth = availL;
                    FitBarPanelToWidth(CardTaskbarBar, false, mainChromePad, userScale, barH, availL);
                    Left = leftStart;
                    Top = verticalCenteredTop;
                    _barLeftStartDip = leftStart;
                    _barLeftEndDip = leftEnd;
                }
                else if (_config.BarPosition == 1) // Right docked safely between last icon and clock/bell
                {
                    double availR = Math.Max(48.0, rightEnd - rightStart);
                    MaxWidth = availR;
                    double finalW = FitBarPanelToWidth(CardTaskbarBar, false, mainChromePad, userScale, barH, availR);
                    _splitMinX = rightStart;
                    _splitMaxX = rightEnd;
                    _splitRightAnchorX = rightEnd;
                    Left = Math.Max(rightStart, rightEnd - finalW);
                    Top = verticalCenteredTop;
                }
                else if (isSplit) // Split mode: Left Wing strictly left of Start, Right Wing strictly left of clock/bell
                {
                    double availL = Math.Max(40.0, leftEnd - leftStart);
                    MaxWidth = availL;
                    FitBarPanelToWidth(CardTaskbarBar, false, mainChromePad, userScale, barH, availL);
                    Left = leftStart;
                    Top = verticalCenteredTop;
                    _barLeftStartDip = leftStart;
                    _barLeftEndDip = leftEnd;

                    if (_rightBarWing != null)
                    {
                        if (IsVisible && !_rightBarWing.IsVisible)
                            _rightBarWing.Show();
                        ApplyRightWingVisualStyle();

                        double availR = Math.Max(48.0, rightEnd - rightStart);
                        _rightBarWing.MinWidth = 36;
                        _rightBarWing.MaxWidth = availR;
                        _rightBarWing.SizeToContent = SizeToContent.Width;
                        _rightBarWing.Height = barH;

                        double rw = FitBarPanelToWidth(_rightBarWing.WingHostPanel, true, wingChromePad, userScale, barH, availR);

                        _splitRightAnchorX = rightEnd;
                        _splitMinX = rightStart;
                        _splitMaxX = rightEnd;
                        _rightBarWing.Left = Math.Max(rightStart, rightEnd - rw);
                        _rightBarWing.Top = verticalCenteredTop;
                    }
                }
                else // Free floating placement
                {
                    MaxWidth = double.PositiveInfinity;
                    double maxW = Math.Max(80.0, trayRight - trayLeft - 12.0);
                    double measuredW = FitBarPanelToWidth(CardTaskbarBar, false, mainChromePad, userScale, barH, maxW);
                    if (_config.HasSavedPosition)
                    {
                        Left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - measuredW, _config.WindowLeft));
                        Top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - barH, _config.WindowTop));
                    }
                    else
                    {
                        Left = Math.Max(rightStart, rightEnd - measuredW);
                        Top = verticalCenteredTop;
                    }
                }
            }
            finally
            {
                _isApplyingConfig = false;
            }

            if (IsVisible)
                EnsureAllTaskbarWindowsAbove(true);
        }

        private void PositionTaskbarBar()
        {
            bool settingsOpen = PanelSettings.Visibility == Visibility.Visible;
            if (settingsOpen)
            {
                SyncSplitBarSegments(false);
                _isApplyingConfig = true;
                try
                {
                    double fx = 1.0, fy = 1.0;
                    var psrc = PresentationSource.FromVisual(this);
                    if (psrc != null && psrc.CompositionTarget != null)
                    {
                        fx = psrc.CompositionTarget.TransformFromDevice.M11;
                        fy = psrc.CompositionTarget.TransformFromDevice.M22;
                    }
                    var screens = Forms.Screen.AllScreens;
                    int sIdx = ResolveTargetScreenIndex(screens);
                    var waPx = (sIdx >= 0 && sIdx < screens.Length) ? screens[sIdx].WorkingArea : Forms.Screen.PrimaryScreen.WorkingArea;
                    double waLeft = waPx.Left * fx;
                    double waTop = waPx.Top * fy;
                    double waRight = waPx.Right * fx;
                    double waBottom = waPx.Bottom * fy;

                    SizeToContent = SizeToContent.Manual;
                    MinWidth = 280;
                    MaxWidth = double.PositiveInfinity;
                    Width = Math.Max(360, _config.WindowWidth);
                    Height = Math.Min(Math.Max(320, (waBottom - waTop) - 40), 620);
                    if (Top + Height > waBottom) Top = Math.Max(waTop + 10, waBottom - Height - 10);
                    if (Left + Width > waRight) Left = Math.Max(waLeft + 10, waRight - Width - 10);
                    if (Left < waLeft) Left = waLeft + 10;
                    if (Top < waTop) Top = waTop + 10;
                }
                finally
                {
                    _isApplyingConfig = false;
                }
                return;
            }

            bool isSplit = _config.BarPosition == 3;
            SyncSplitBarSegments(isSplit);
            EnsureWinEventHook();

            Forms.Screen targetScreen;
            int activeIdx;
            Forms.Screen[] allScreens;
            IntPtr trayHwnd;
            string trayClass;
            ResolveTargetScreenAndTray(out targetScreen, out activeIdx, out allScreens, out trayHwnd, out trayClass);

            UpdateBarScreenButton(allScreens, targetScreen, activeIdx);

            // Use cached UIA safe zones immediately if valid for this tray, else fast Win32 initial bounds + async UIA probe
            TaskbarSafeZones z = _barSafeZones;
            if (!z.IsValid || z.TrayHwnd != trayHwnd)
            {
                z = new TaskbarSafeZones { TrayHwnd = trayHwnd };
                Win32Native.RECT trayRc;
                if (trayHwnd != IntPtr.Zero && Win32Native.IsWindowVisible(trayHwnd) &&
                    Win32Native.GetWindowRect(trayHwnd, out trayRc) &&
                    trayRc.right > trayRc.left && trayRc.bottom > trayRc.top)
                {
                    z.IsValid = true;
                    z.TrayLeft = trayRc.left;
                    z.TrayTop = trayRc.top;
                    z.TrayRight = trayRc.right;
                    z.TrayBottom = trayRc.bottom;
                }
                else
                {
                    var sb = targetScreen != null
                        ? targetScreen.Bounds
                        : new System.Drawing.Rectangle(0, 0, (int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight);
                    z.IsValid = true;
                    z.TrayLeft = sb.Left;
                    z.TrayRight = sb.Right;
                    z.TrayBottom = sb.Bottom;
                    z.TrayTop = sb.Bottom - 48;
                }

                int fallbackNotifyLeft;
                if (trayClass == "Shell_SecondaryTrayWnd")
                {
                    fallbackNotifyLeft = z.TrayRight - 108; // Conservative until UIA probe resolves exact bell/clock width
                }
                else
                {
                    IntPtr notifyHwnd = Win32Native.FindWindowEx(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
                    Win32Native.RECT notifyRc;
                    if (notifyHwnd != IntPtr.Zero && Win32Native.GetWindowRect(notifyHwnd, out notifyRc) && notifyRc.right > notifyRc.left)
                        fallbackNotifyLeft = notifyRc.left;
                    else
                        fallbackNotifyLeft = z.TrayRight - 220;
                }

                int w = z.TrayRight - z.TrayLeft;
                z.LeftStartPx = z.TrayLeft + 3;
                z.LeftEndPx = z.TrayLeft + Math.Max(120, w / 3);
                z.RightStartPx = z.TrayLeft + Math.Max(120, (w * 2) / 3);
                z.RightEndPx = Math.Max(z.TrayLeft + 80, fallbackNotifyLeft - 5);
                _barSafeZones = z;
            }

            ApplyTaskbarBoundsAndFit(z);

            if (IsVisible)
                EnsureAllTaskbarWindowsAbove(true);

            if (_config.BarPosition != 2)
                ScheduleBarSafeZoneProbe(true);
        }

        private void InitTrayIcon()
        {
            _generatedTrayIcon = CreateVectorTrayIcon(GetAccentColor(_config.AccentTheme));
            _trayMenu = new Forms.ContextMenuStrip();
            _trayMenu.Opening += delegate
            {
                PopulateTrayMonitorSubmenu();
                PopulateTrayLanguageSubmenu();
            };

            _trayIcon = new Forms.NotifyIcon
            {
                Icon = _generatedTrayIcon,
                Text = Loc.Get("tray_tooltip"),
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.DoubleClick += delegate { ToggleWidgetVisibility(); };
            RebuildTrayMenu();
        }

        private void RebuildTrayMenu()
        {
            if (_trayMenu == null) return;
            _trayMenu.Items.Clear();

            _trayMenu.Items.Add(Loc.Get("tray_toggle"), null, delegate { ToggleWidgetVisibility(); });
            _trayMenu.Items.Add(Loc.Get("tray_mode_widget"), null, delegate { SetDisplayMode(DisplayModeKind.Widget); });
            _trayMenu.Items.Add(Loc.Get("tray_mode_compact"), null, delegate { SetDisplayMode(DisplayModeKind.Compact); });
            _trayMenu.Items.Add(Loc.Get("tray_mode_bar"), null, delegate { SetDisplayMode(DisplayModeKind.TaskbarBar); });
            _trayMenu.Items.Add(Loc.Get("tray_mode_split"), null, delegate
            {
                _config.SwitchDisplayMode((int)DisplayModeKind.TaskbarBar);
                _config.BarPosition = 3;
                SyncControlsFromConfig();
                ShowWidget();
                ApplyConfigToUi();
                SaveConfig();
            });
            _trayMonitorMenuItem = new Forms.ToolStripMenuItem(Loc.Get("tray_screen"));
            _trayMenu.Items.Add(_trayMonitorMenuItem);
            _trayLangMenuItem = new Forms.ToolStripMenuItem(Loc.Get("tray_lang"));
            _trayMenu.Items.Add(_trayLangMenuItem);
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayGhostMenuItem = new Forms.ToolStripMenuItem(Loc.Get("tray_ghost"), null, delegate
            {
                _config.ClickThroughMode = !_config.ClickThroughMode;
                SyncControlsFromConfig();
                ApplyConfigToUi();
                SaveConfig();
            });
            _trayGhostMenuItem.Checked = _config.ClickThroughMode;
            _trayMenu.Items.Add(_trayGhostMenuItem);
            _trayMenu.Items.Add(Loc.Get("tray_reorder"), null, delegate
            {
                SetDisplayMode(DisplayModeKind.Widget);
                ShowWidget();
                _editLayoutMode = !_editLayoutMode;
                ApplyConfigToUi();
            });
            _trayMenu.Items.Add(Loc.Get("tray_refresh_bat"), null, delegate { RefreshPeripheralsAsync(); });
            _trayMenu.Items.Add(Loc.Get("tray_settings"), null, delegate
            {
                ShowWidget();
                PanelSettings.Visibility = Visibility.Visible;
                ApplyConfigToUi();
            });
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add(Loc.Get("tray_quit"), null, delegate { ExitApplication(); });

            if (_trayIcon != null)
                _trayIcon.Text = Loc.Get("tray_tooltip");
        }

        private void PopulateTrayLanguageSubmenu()
        {
            if (_trayLangMenuItem == null) return;
            _trayLangMenuItem.DropDownItems.Clear();

            string[] codes = new[] { "en", "fr", "de", "es", "ru" };
            string[] names = new[] { "English", "Français", "Deutsch", "Español", "Русский" };
            for (int i = 0; i < codes.Length; i++)
            {
                string code = codes[i];
                var mi = new Forms.ToolStripMenuItem(names[i]);
                mi.Checked = string.Equals(Loc.Current, code, StringComparison.OrdinalIgnoreCase);
                mi.Click += delegate { SetLanguage(code); };
                _trayLangMenuItem.DropDownItems.Add(mi);
            }
        }

        private void BtnLanguage_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            string lang = btn != null ? (btn.Tag as string) : null;
            if (string.IsNullOrEmpty(lang)) return;
            SetLanguage(lang);
        }

        private void SetLanguage(string lang)
        {
            _config.Language = Loc.NormalizeLang(lang);
            Loc.Current = _config.Language;
            _lastAudioDev = null;
            ResetTextCaches();
            ApplyLocalization();
            ApplyConfigToUi();
            UpdateClockUi();
            RefreshPerfTick(true);
            if (_lastPeripherals != null) UpdatePeripheralsUi(_lastPeripherals);
            if (_lastWeather != null && _lastWeather.IsLoaded) ApplyWeatherUi(_lastWeather);
            RefreshAudioUi();
            SaveConfig();
        }

        private void ApplyLocalization()
        {
            BtnEditLayout.ToolTip = Loc.Get("tip_edit_layout");
            BtnFitHeight.ToolTip = Loc.Get("tip_fit_height");
            BtnTaskbarMode.ToolTip = Loc.Get("tip_taskbar_mode");
            BtnCompact.ToolTip = Loc.Get("tip_compact_mode");
            BtnLock.ToolTip = Loc.Get("tip_lock");
            BtnPin.ToolTip = Loc.Get("tip_pin");
            BtnSettings.ToolTip = Loc.Get("tip_settings");
            BtnHide.ToolTip = Loc.Get("tip_hide");

            BarSegAudio.ToolTip = Loc.Get("tip_bar_audio");
            BtnBarDockPos.ToolTip = Loc.Get("tip_bar_dock");
            BtnBarToWidget.ToolTip = Loc.Get("tip_bar_to_widget");
            BtnBarSettings.ToolTip = Loc.Get("tip_bar_settings");
            BtnBarHide.ToolTip = Loc.Get("tip_bar_hide");

            TxtFocusTitle.Text = Loc.Get("card_focus_title");
            BtnFocusToggle.ToolTip = Loc.Get("tip_focus_toggle");
            BtnFocusReset.ToolTip = Loc.Get("tip_focus_reset");

            BtnRefreshWeather.ToolTip = Loc.Get("tip_weather_refresh");
            if (_lastWeather == null || !_lastWeather.IsLoaded)
            {
                TxtWeatherDesc.Text = Loc.Get("weather_loading");
                TxtWeatherExtra.Text = Loc.Format("weather_extra_fmt", 0, 0).Replace("0", "--");
            }

            TxtPeriphTitle.Text = Loc.Get("periph_header");
            BtnRefreshPeripherals.ToolTip = Loc.Get("tip_periph_refresh");
            TxtNoPeripherals.Text = Loc.Get("periph_searching");
            if (_periphItems.Count == 0)
                TxtCompactBatt.Text = Loc.Get("periph_short_lbl");

            TxtRamTitle.Text = Loc.Get("ram_header");
            TxtNetDownLabel.Text = Loc.Get("net_down_lbl");
            TxtNetUpLabel.Text = Loc.Get("net_up_lbl");
            TxtStorageTitle.Text = Loc.Get("storage_header");
            TxtTopProcsTitle.Text = Loc.Get("top_procs_header");

            BtnMediaPrev.ToolTip = Loc.Get("tip_media_prev");
            BtnMediaPlay.ToolTip = Loc.Get("tip_media_play");
            BtnMediaNext.ToolTip = Loc.Get("tip_media_next");
            BtnMute.ToolTip = Loc.Get("tip_mute");

            TxtCaffeine.Text = Loc.Get(_caffeineActive ? "act_sleep_keep" : "act_sleep_ok");
            BtnCaffeine.ToolTip = Loc.Get("tip_caffeine");
            BtnTaskMgr.Content = Loc.Get("act_tasks");
            BtnTaskMgr.ToolTip = Loc.Get("tip_tasks");
            BtnLockPc.Content = Loc.Get("act_lock");
            BtnLockPc.ToolTip = Loc.Get("tip_lock_pc");

            BtnPowerEco.Content = Loc.Get("pwr_eco");
            BtnPowerEco.ToolTip = Loc.Get("tip_pwr_eco");
            BtnPowerBal.Content = Loc.Get("pwr_bal");
            BtnPowerBal.ToolTip = Loc.Get("tip_pwr_bal");
            BtnPowerPerf.Content = Loc.Get("pwr_perf");
            BtnPowerPerf.ToolTip = Loc.Get("tip_pwr_perf");

            // Settings Panel
            TxtSettingsTitle.Text = Loc.Get("set_title");
            BtnSettingsDone.Content = Loc.Get("set_done");
            TxtLangSection.Text = Loc.Get("set_lang_header");
            TxtModeSection.Text = Loc.Get("set_mode_header");
            BtnModeWidget.Content = Loc.Get("mode_widget");
            BtnModeCompact.Content = Loc.Get("mode_compact");
            BtnModeBar.Content = Loc.Get("mode_bar");

            TxtScaleLabel.Text = Loc.Get("set_scale");
            BtnScaleS.Content = Loc.Get("scale_s");
            BtnScaleM.Content = Loc.Get("scale_m");
            BtnScaleL.Content = Loc.Get("scale_l");

            TxtBarOptionsHeader.Text = Loc.Get("set_bar_opts");
            BtnBarPosTop.Content = Loc.Get("bar_left");
            BtnBarPosBot.Content = Loc.Get("bar_right");
            BtnBarPosSplit.Content = Loc.Get("bar_split");
            BtnBarPosSplit.ToolTip = Loc.Get("tip_bar_split");
            BtnBarPosFree.Content = Loc.Get("bar_free");
            ChkBarTransparent.Content = Loc.Get("chk_bar_trans");
            TxtBarScreenHeader.Text = Loc.Get("bar_screen");

            TxtPresetsHeader.Text = Loc.Get("set_presets");
            BtnPresetFull.Content = Loc.Get("preset_full");
            BtnPresetGaming.Content = Loc.Get("preset_gaming");
            BtnPresetMinimal.Content = Loc.Get("preset_minimal");

            TxtColsHeader.Text = Loc.Get("set_cols_header");
            TxtColsLabel.Text = Loc.Get("set_cols_lbl");
            BtnColAuto.Content = Loc.Get("col_auto");
            BtnResetOrder.Content = Loc.Get("btn_reset");

            TxtModulesHeader.Text = Loc.Get("set_modules");
            ChkClock.Content = Loc.Get("chk_clock");
            ChkSeconds.Content = Loc.Get("chk_seconds");
            ChkUptime.Content = Loc.Get("chk_uptime");
            ChkFocusTimer.Content = Loc.Get("chk_focus");
            ChkWeather.Content = Loc.Get("chk_weather");
            ChkPeripherals.Content = Loc.Get("chk_periph");
            ChkHideDisconnected.Content = Loc.Get("chk_hidedisc");
            ChkLowBatAlert.Content = Loc.Get("chk_lowbat");
            ChkCpu.Content = Loc.Get("chk_cpu");
            ChkRam.Content = Loc.Get("chk_ram");
            ChkGpu.Content = Loc.Get("chk_gpu");
            ChkHighGpuAlert.Content = Loc.Get("chk_highgpu");
            ChkNetwork.Content = Loc.Get("chk_net");
            ChkNetBits.Content = Loc.Get("chk_netbits");
            ChkNetSession.Content = Loc.Get("chk_netsess");
            ChkPing.Content = Loc.Get("chk_ping");
            ChkStorage.Content = Loc.Get("chk_storage");
            ChkTopProcs.Content = Loc.Get("chk_topprocs");
            ChkAudio.Content = Loc.Get("chk_audio");
            ChkQuickActions.Content = Loc.Get("chk_actions");

            TxtPerfHeader.Text = Loc.Get("set_perf");
            TxtRefreshLabel.Text = Loc.Get("set_refresh");
            ChkGlobalHotkey.Content = Loc.Get("chk_hotkey");
            ChkHideFullscreen.Content = Loc.Get("chk_hidefs");
            ChkClickThrough.Content = Loc.Get("chk_ghost");

            TxtCityHeader.Text = Loc.Get("set_city");
            BtnSearchCity.Content = Loc.Get("btn_search");

            TxtAppearanceHeader.Text = Loc.Get("set_appearance");
            TxtOpacityLabel.Text = Loc.Get("set_opacity");
            TxtThemeLabel.Text = Loc.Get("set_theme");
            BtnThemeCyan.ToolTip = Loc.Get("theme_cyan");
            BtnThemeEmerald.ToolTip = Loc.Get("theme_emerald");
            BtnThemeViolet.ToolTip = Loc.Get("theme_violet");
            BtnThemeAmber.ToolTip = Loc.Get("theme_amber");
            BtnThemeRose.ToolTip = Loc.Get("theme_rose");

            ChkAlwaysOnTop.Content = Loc.Get("chk_topmost");
            ChkLockPos.Content = Loc.Get("chk_lockpos");
            ChkAutoStart.Content = Loc.Get("chk_autostart");
            BtnResetPosition.Content = Loc.Get("btn_recenter");
            BtnExitApp.Content = Loc.Get("btn_quit");

            foreach (var kv in _cardUpBtns) kv.Value.ToolTip = Loc.Get("tip_card_up");
            foreach (var kv in _cardDownBtns) kv.Value.ToolTip = Loc.Get("tip_card_down");
            foreach (var kv in _cardSizeBtns) kv.Value.ToolTip = Loc.Get("tip_card_size");
            foreach (var kv in _cardSpanBtns) kv.Value.ToolTip = Loc.Get("tip_card_span");

            RebuildTrayMenu();
        }

        private static System.Drawing.Icon CreateVectorTrayIcon(System.Windows.Media.Color accent)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);

                using (var bgBrush = new SolidBrush(System.Drawing.Color.FromArgb(240, 15, 23, 42)))
                    g.FillEllipse(bgBrush, 2, 2, 28, 28);

                var c = System.Drawing.Color.FromArgb(255, accent.R, accent.G, accent.B);
                using (var pen = new System.Drawing.Pen(c, 2.6f))
                {
                    g.DrawEllipse(pen, 3, 3, 26, 26);
                    g.DrawLines(pen, new[]
                    {
                        new System.Drawing.PointF(7, 17),
                        new System.Drawing.PointF(12, 17),
                        new System.Drawing.PointF(15, 9),
                        new System.Drawing.PointF(18, 23),
                        new System.Drawing.PointF(21, 15),
                        new System.Drawing.PointF(25, 15)
                    });
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var rawIcon = System.Drawing.Icon.FromHandle(hIcon))
                    {
                        return (System.Drawing.Icon)rawIcon.Clone();
                    }
                }
                finally
                {
                    Win32Native.DestroyIcon(hIcon);
                }
            }
        }

        private void SyncControlsFromConfig()
        {
            _isApplyingConfig = true;
            try
            {
                ChkClock.IsChecked = _config.ShowClock;
                ChkSeconds.IsChecked = _config.ShowSeconds;
                ChkUptime.IsChecked = _config.ShowUptime;
                ChkFocusTimer.IsChecked = _config.ShowFocusTimer;
                ChkWeather.IsChecked = _config.ShowWeather;
                ChkPeripherals.IsChecked = _config.ShowPeripherals;
                ChkHideDisconnected.IsChecked = _config.HideDisconnectedPeripherals;
                ChkLowBatAlert.IsChecked = _config.LowBatteryAlert;
                ChkCpu.IsChecked = _config.ShowCpu;
                ChkRam.IsChecked = _config.ShowRam;
                ChkGpu.IsChecked = _config.ShowGpu;
                ChkHighGpuAlert.IsChecked = _config.HighGpuTempAlert;
                ChkNetwork.IsChecked = _config.ShowNetwork;
                ChkNetBits.IsChecked = _config.NetworkShowBits;
                ChkNetSession.IsChecked = _config.ShowNetworkSessionTotal;
                ChkPing.IsChecked = _config.ShowPing;
                ChkStorage.IsChecked = _config.ShowStorage;
                ChkTopProcs.IsChecked = _config.ShowTopProcesses;
                ChkAudio.IsChecked = _config.ShowAudio;
                ChkQuickActions.IsChecked = _config.ShowQuickActions;

                ChkBarTransparent.IsChecked = _config.BarTransparentBg;
                ChkGlobalHotkey.IsChecked = _config.GlobalHotkeyEnabled;
                ChkHideFullscreen.IsChecked = _config.HideInFullscreen;
                ChkClickThrough.IsChecked = _config.ClickThroughMode;

                ChkAlwaysOnTop.IsChecked = _config.AlwaysOnTop;
                ChkLockPos.IsChecked = _config.LockPosition;
                ChkAutoStart.IsChecked = AutoStartService.IsEnabled();

                SliderOpacity.Value = Math.Round(_config.Opacity * 100.0);
                TxtOpacityPct.Text = ((int)Math.Round(_config.Opacity * 100.0)) + "%";
                TxtCitySearch.Text = _config.WeatherCity;
                HighlightSettingButtons();
            }
            finally
            {
                _isApplyingConfig = false;
            }
        }

        private void HighlightSettingButtons()
        {
            var accentBrush = (System.Windows.Media.Brush)Application.Current.Resources["AccentBrush"];

            Button[] langs = new[] { BtnLangEn, BtnLangFr, BtnLangDe, BtnLangEs, BtnLangRu };
            string[] langCodes = new[] { "en", "fr", "de", "es", "ru" };
            for (int i = 0; i < langs.Length; i++)
                langs[i].Foreground = string.Equals(Loc.Current, langCodes[i], StringComparison.OrdinalIgnoreCase) ? accentBrush : BrushLightText;

            Button[] cols = new[] { BtnColAuto, BtnCol1, BtnCol2, BtnCol3 };
            for (int i = 0; i < cols.Length; i++)
                cols[i].Foreground = (_config.ColumnCountMode == i) ? accentBrush : BrushLightText;

            Button[] modes = new[] { BtnModeWidget, BtnModeCompact, BtnModeBar };
            for (int i = 0; i < modes.Length; i++)
                modes[i].Foreground = (_config.DisplayMode == i) ? accentBrush : BrushLightText;

            Button[] bpos = new[] { BtnBarPosTop, BtnBarPosBot, BtnBarPosFree, BtnBarPosSplit };
            int[] posVals = new[] { 0, 1, 2, 3 };
            for (int i = 0; i < bpos.Length; i++)
                bpos[i].Foreground = (_config.BarPosition == posVals[i]) ? accentBrush : BrushLightText;

            double ts = _config.TextScale;
            BtnScaleS.Foreground = (ts < 0.94) ? accentBrush : BrushLightText;
            BtnScaleM.Foreground = (ts >= 0.94 && ts <= 1.07) ? accentBrush : BrushLightText;
            BtnScaleL.Foreground = (ts > 1.07) ? accentBrush : BrushLightText;

            BtnRate500.Foreground = _config.RefreshIntervalMs == 500 ? accentBrush : BrushLightText;
            BtnRate1000.Foreground = _config.RefreshIntervalMs == 1000 ? accentBrush : BrushLightText;
            BtnRate2000.Foreground = _config.RefreshIntervalMs == 2000 ? accentBrush : BrushLightText;
            BtnRate5000.Foreground = _config.RefreshIntervalMs == 5000 ? accentBrush : BrushLightText;

            UpdateModeSpecificSettingsUi();
            RefreshMonitorChoicesUi();
            RefreshOrderManagerUi();
        }

        private void UpdateModeSpecificSettingsUi()
        {
            int dm = _config.DisplayMode;
            bool isW = dm == (int)DisplayModeKind.Widget;
            bool isC = dm == (int)DisplayModeKind.Compact;
            bool isB = dm == (int)DisplayModeKind.TaskbarBar;

            if (isW)
                TxtSettingsModeBanner.Text = Loc.Get("banner_widget");
            else if (isC)
                TxtSettingsModeBanner.Text = Loc.Get("banner_compact");
            else
                TxtSettingsModeBanner.Text = Loc.Get("banner_bar");

            PanelColumnsSection.Visibility = isW ? Visibility.Visible : Visibility.Collapsed;
            PanelOrderSection.Visibility = (isW || isB) ? Visibility.Visible : Visibility.Collapsed;
            TxtOrderHeader.Text = isB
                ? Loc.Get(_config.BarPosition == 3 ? "order_header_split" : "order_header_bar")
                : Loc.Get("order_header_widget");

            ChkSeconds.Visibility = isC ? Visibility.Collapsed : Visibility.Visible;
            ChkUptime.Visibility = isW ? Visibility.Visible : Visibility.Collapsed;
            ChkFocusTimer.Visibility = isW ? Visibility.Visible : Visibility.Collapsed;
            ChkNetSession.Visibility = isW ? Visibility.Visible : Visibility.Collapsed;
            ChkPing.Visibility = isC ? Visibility.Collapsed : Visibility.Visible;
            ChkStorage.Visibility = isW ? Visibility.Visible : Visibility.Collapsed;
            ChkTopProcs.Visibility = isW ? Visibility.Visible : Visibility.Collapsed;
            ChkAudio.Visibility = isC ? Visibility.Collapsed : Visibility.Visible;
            ChkQuickActions.Visibility = isW ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshOrderManagerUi()
        {
            if (PanelOrderList == null) return;
            PanelOrderList.Children.Clear();

            var accentBrush = (System.Windows.Media.Brush)Application.Current.Resources["AccentBrush"];
            var pillStyle = Application.Current.TryFindResource("PillBtnStyle") as Style;
            bool isBarMode = _config.DisplayMode == (int)DisplayModeKind.TaskbarBar;

            if (isBarMode)
            {
                List<string> order = _config.BarModuleOrder ?? new List<string>(WidgetConfig.DefaultBarModuleOrder);
                var rightSet = new HashSet<string>(_config.BarRightModules ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                bool isSplit = _config.BarPosition == 3;

                for (int i = 0; i < order.Count; i++)
                {
                    string id = order[i];
                    if (!IsModuleEnabled(id)) continue;

                    var row = new Grid { Margin = new Thickness(0, 1.5, 0, 1.5) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var lbl = new TextBlock
                    {
                        Text = GetBarModuleTitle(id),
                        FontSize = 11,
                        Foreground = BrushLightText,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(lbl, 0);
                    row.Children.Add(lbl);

                    string capId = id;
                    var bUp = MakeOrderRowBtn("\u25B2", Loc.Get("tip_up"), pillStyle, delegate { MoveBarModuleOrder(capId, -1); });
                    Grid.SetColumn(bUp, 1);
                    row.Children.Add(bUp);

                    var bDn = MakeOrderRowBtn("\u25BC", Loc.Get("tip_down"), pillStyle, delegate { MoveBarModuleOrder(capId, 1); });
                    Grid.SetColumn(bDn, 2);
                    row.Children.Add(bDn);

                    if (isSplit)
                    {
                        bool isR = rightSet.Contains(id);
                        var bSide = MakeOrderRowBtn(Loc.Get(isR ? "bar_right" : "bar_left"), Loc.Get("tip_side"), pillStyle, delegate { ToggleBarModuleSide(capId); });
                        bSide.MinWidth = 52;
                        bSide.Foreground = isR ? accentBrush : BrushLightText;
                        Grid.SetColumn(bSide, 3);
                        row.Children.Add(bSide);
                    }

                    PanelOrderList.Children.Add(row);
                }
            }
            else if (_config.DisplayMode == (int)DisplayModeKind.Widget)
            {
                List<string> order = _config.ModuleOrder ?? new List<string>(WidgetConfig.DefaultModuleOrder);
                for (int i = 0; i < order.Count; i++)
                {
                    string id = order[i];
                    if (!IsModuleEnabled(id)) continue;

                    int sz = GetModuleSize(id);
                    int span = GetModuleSpan(id);
                    string szLbl = sz == 0 ? "S" : (sz == 2 ? "L" : "M");
                    string spLbl = Loc.Get(span >= 2 ? "span_wide" : "span_1col_full");

                    var row = new Grid { Margin = new Thickness(0, 1.5, 0, 1.5) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var lbl = new TextBlock
                    {
                        Text = GetWidgetModuleTitle(id),
                        FontSize = 11,
                        Foreground = BrushLightText,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(lbl, 0);
                    row.Children.Add(lbl);

                    string capId = id;
                    var bUp = MakeOrderRowBtn("\u25B2", Loc.Get("tip_up"), pillStyle, delegate { MoveWidgetOrder(capId, -1, true); });
                    Grid.SetColumn(bUp, 1);
                    row.Children.Add(bUp);

                    var bDn = MakeOrderRowBtn("\u25BC", Loc.Get("tip_down"), pillStyle, delegate { MoveWidgetOrder(capId, 1, true); });
                    Grid.SetColumn(bDn, 2);
                    row.Children.Add(bDn);

                    var bSz = MakeOrderRowBtn(szLbl, Loc.Get("tip_card_size"), pillStyle, delegate { CycleWidgetSize(capId); });
                    bSz.MinWidth = 24;
                    bSz.Foreground = (sz != 1) ? accentBrush : BrushLightText;
                    Grid.SetColumn(bSz, 3);
                    row.Children.Add(bSz);

                    var bSp = MakeOrderRowBtn(spLbl, Loc.Get("tip_card_span"), pillStyle, delegate { ToggleWidgetSpan(capId); });
                    bSp.MinWidth = 44;
                    bSp.Foreground = (span >= 2) ? accentBrush : BrushLightText;
                    Grid.SetColumn(bSp, 4);
                    row.Children.Add(bSp);

                    PanelOrderList.Children.Add(row);
                }
            }
        }

        private static Button MakeOrderRowBtn(string text, string tip, Style pillStyle, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                ToolTip = tip,
                Padding = new Thickness(5, 2, 5, 2),
                Margin = new Thickness(3, 0, 0, 0),
                FontSize = 10,
                MinWidth = 22,
                Foreground = BrushLightText
            };
            if (pillStyle != null) btn.Style = pillStyle;
            btn.Click += onClick;
            return btn;
        }

        private static string GetWidgetModuleTitle(string id)
        {
            switch (id)
            {
                case "clock": return Loc.Get("mod_clock");
                case "focus": return Loc.Get("mod_focus");
                case "storage": return Loc.Get("mod_storage");
                case "topprocs": return Loc.Get("mod_topprocs");
                case "actions": return Loc.Get("mod_actions");
                default: return GetBarModuleTitle(id);
            }
        }

        private int GetModuleSize(string id)
        {
            int val;
            if (_config.ModuleSizes != null && _config.ModuleSizes.TryGetValue(id, out val))
                return Math.Max(0, Math.Min(2, val));
            return 1;
        }

        private int GetModuleSpan(string id)
        {
            int val;
            if (_config.ModuleSpans != null && _config.ModuleSpans.TryGetValue(id, out val))
                return val >= 2 ? 2 : 1;
            return 1;
        }

        private void MoveWidgetOrder(string id, int dir, bool fromSettings)
        {
            var order = _config.ModuleOrder;
            if (order == null) return;
            int idx = order.IndexOf(id);
            if (idx < 0) return;

            int target = idx + dir;
            while (target >= 0 && target < order.Count && !IsModuleEnabled(order[target]))
                target += dir;
            if (target < 0 || target >= order.Count) return;

            string tmp = order[target];
            order[target] = order[idx];
            order[idx] = tmp;

            if (_activeCols > 1 && _config.ModuleColumns != null)
            {
                _config.ModuleColumns.Remove(id);
                _config.ModuleColumns.Remove(tmp);
            }

            _config.Sanitize();
            SaveConfig();
            RebuildDashboardLayout();
            if (fromSettings) RefreshOrderManagerUi();
        }

        private void MoveBarModuleOrder(string id, int dir)
        {
            var order = _config.BarModuleOrder;
            if (order == null) return;
            int idx = order.IndexOf(id);
            if (idx < 0) return;

            int target = idx + dir;
            while (target >= 0 && target < order.Count && !IsModuleEnabled(order[target]))
                target += dir;
            if (target < 0 || target >= order.Count) return;

            string tmp = order[target];
            order[target] = order[idx];
            order[idx] = tmp;

            _config.Sanitize();
            ApplyConfigToUi();
            SaveConfig();
        }

        private void ToggleBarModuleSide(string id)
        {
            if (_config.BarRightModules == null)
                _config.BarRightModules = new List<string>();

            int existingIdx = -1;
            for (int i = 0; i < _config.BarRightModules.Count; i++)
            {
                if (string.Equals(_config.BarRightModules[i], id, StringComparison.OrdinalIgnoreCase))
                {
                    existingIdx = i;
                    break;
                }
            }
            if (existingIdx >= 0)
                _config.BarRightModules.RemoveAt(existingIdx);
            else
                _config.BarRightModules.Add(id);

            ApplyConfigToUi();
            SaveConfig();
        }

        private void CycleWidgetSize(string id)
        {
            if (_config.ModuleSizes == null) _config.ModuleSizes = new Dictionary<string, int>();
            int next = (GetModuleSize(id) + 1) % 3;
            _config.ModuleSizes[id] = next;
            SaveConfig();
            RebuildDashboardLayout();
            RefreshOrderManagerUi();
        }

        private void ToggleWidgetSpan(string id)
        {
            if (_config.ModuleSpans == null) _config.ModuleSpans = new Dictionary<string, int>();
            int next = GetModuleSpan(id) >= 2 ? 1 : 2;
            _config.ModuleSpans[id] = next;
            SaveConfig();
            RebuildDashboardLayout();
            RefreshOrderManagerUi();
        }

        private void BtnScalePreset_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            double sc;
            if (btn == null || btn.Tag == null || !double.TryParse(btn.Tag.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out sc))
                return;

            _config.TextScale = sc;
            ApplyConfigToUi();
            SaveConfig();
        }

        private static string FormatScreenLabel(Forms.Screen s, int idx)
        {
            if (s == null) return Loc.Format("screen_short_fmt", idx + 1);
            string tag = s.Primary ? Loc.Get("screen_primary_tag") : "";
            return Loc.Format("screen_label_fmt", idx + 1, tag, s.Bounds.Width, s.Bounds.Height);
        }

        private void UpdateBarScreenButton(Forms.Screen[] screens, Forms.Screen targetScreen, int activeIdx)
        {
            if (BtnBarScreen == null) return;
            if (screens == null || screens.Length <= 1)
            {
                BtnBarScreen.Visibility = Visibility.Collapsed;
                return;
            }
            BtnBarScreen.Visibility = Visibility.Visible;
            BtnBarScreen.Content = Loc.Get("screen_btn_prefix") + (activeIdx + 1);
            BtnBarScreen.ToolTip = Loc.Format("tip_bar_screen_fmt", activeIdx + 1, screens.Length, FormatScreenLabel(targetScreen, activeIdx));
        }

        private void RefreshMonitorChoicesUi()
        {
            if (PanelBarScreens == null) return;
            var screens = Forms.Screen.AllScreens;
            int activeIdx = ResolveTargetScreenIndex(screens);
            var accentBrush = (System.Windows.Media.Brush)Application.Current.Resources["AccentBrush"];
            var pillStyle = Application.Current.TryFindResource("PillBtnStyle") as Style;

            PanelBarScreens.Children.Clear();
            for (int i = 0; i < screens.Length; i++)
            {
                var scr = screens[i];
                string dev = scr.DeviceName;
                var btn = new Button
                {
                    Content = FormatScreenLabel(scr, i),
                    Tag = dev,
                    Margin = new Thickness(0, 0, 5, 4),
                    Foreground = (i == activeIdx) ? accentBrush : BrushLightText
                };
                if (pillStyle != null) btn.Style = pillStyle;
                btn.Click += BtnBarScreenPick_Click;
                PanelBarScreens.Children.Add(btn);
            }

            if (activeIdx >= 0 && activeIdx < screens.Length)
                UpdateBarScreenButton(screens, screens[activeIdx], activeIdx);
        }

        private void PopulateTrayMonitorSubmenu()
        {
            if (_trayMonitorMenuItem == null) return;
            _trayMonitorMenuItem.DropDownItems.Clear();

            var screens = Forms.Screen.AllScreens;
            int activeIdx = ResolveTargetScreenIndex(screens);
            for (int i = 0; i < screens.Length; i++)
            {
                var scr = screens[i];
                string dev = scr.DeviceName;
                var mi = new Forms.ToolStripMenuItem(FormatScreenLabel(scr, i));
                mi.Checked = (i == activeIdx);
                mi.Click += delegate
                {
                    _config.SwitchDisplayMode((int)DisplayModeKind.TaskbarBar);
                    _config.BarMonitorDevice = dev;
                    if (_config.BarPosition == 2) _config.BarPosition = 1;
                    SyncControlsFromConfig();
                    ShowWidget();
                    ApplyConfigToUi();
                    SaveConfig();
                };
                _trayMonitorMenuItem.DropDownItems.Add(mi);
            }
        }

        private static bool IsWindowsLightTaskbar()
        {
            try
            {
                object val = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme",
                    0);
                return val is int && ((int)val) == 1;
            }
            catch { return false; }
        }

        private static void UpdateBarAdaptiveBrushes(bool lightBar)
        {
            var res = Application.Current.Resources;
            if (lightBar)
            {
                res["BarPrimaryBrush"] = BrushDarkInk;
                res["BarSecondaryBrush"] = BrushSlateDark;
                res["BarIconBrush"] = BrushDarkIcon;
                res["BarDividerBrush"] = BrushLightDivider;
                res["BarNetDownBrush"] = BrushDarkCyan;
                res["BarNetUpBrush"] = BrushDarkViolet;
                res["BarCtrlBrush"] = BrushDarkIcon;
            }
            else
            {
                res["BarPrimaryBrush"] = BrushBarPrimaryDefault;
                res["BarSecondaryBrush"] = BrushMuted;
                res["BarIconBrush"] = BrushBarIconDefault;
                res["BarDividerBrush"] = BrushDarkDivider;
                res["BarNetDownBrush"] = BrushCyan;
                res["BarNetUpBrush"] = BrushBarVioletDefault;
                res["BarCtrlBrush"] = BrushMuted;
            }
        }

        private void ApplyConfigToUi()
        {
            var mode = (DisplayModeKind)_config.DisplayMode;
            bool settingsOpen = PanelSettings.Visibility == Visibility.Visible;
            bool isBar = (mode == DisplayModeKind.TaskbarBar) && !settingsOpen;
            bool isCompact = (mode == DisplayModeKind.Compact) && !settingsOpen;

            Topmost = _config.AlwaysOnTop || (isBar && _config.BarPosition != 2);
            if (_trayGhostMenuItem != null)
                _trayGhostMenuItem.Checked = _config.ClickThroughMode;

            byte bgAlpha = (byte)Math.Max(110, Math.Min(250, (int)Math.Round(_config.Opacity * 245.0)));
            RootShell.Background = GetCachedBgBrush(bgAlpha);

            var accent = GetAccentColor(_config.AccentTheme);
            var accentBrush = Freeze(accent);
            Application.Current.Resources["AccentBrush"] = accentBrush;
            SparkCpu.AccentColor = accent;
            SparkRam.AccentColor = accent;
            SparkGpu.AccentColor = accent;
            SparkNet.AccentColor = accent;

            BtnLock.Content = _config.LockPosition ? "\uD83D\uDD12" : "\uD83D\uDD13";
            BtnLock.Foreground = _config.LockPosition ? accentBrush : BrushMuted;
            BtnPin.Foreground = _config.AlwaysOnTop ? accentBrush : BrushMuted;
            BtnCompact.Foreground = mode == DisplayModeKind.Compact ? accentBrush : BrushMuted;
            BtnTaskbarMode.Foreground = mode == DisplayModeKind.TaskbarBar ? accentBrush : BrushMuted;
            BtnEditLayout.Foreground = _editLayoutMode ? accentBrush : BrushMuted;

            PanelBarOptions.Visibility = (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar) ? Visibility.Visible : Visibility.Collapsed;
            HighlightSettingButtons();
            ApplyWin32ExStyles();

            if (isBar)
            {
                bool lightBar = _config.BarTransparentBg && IsWindowsLightTaskbar();
                _useLightBarPalette = lightBar;
                UpdateBarAdaptiveBrushes(lightBar);

                if (_config.BarTransparentBg)
                {
                    // Alpha=2 keeps WPF hit-testing alive on buttons while looking flush on the Windows taskbar
                    RootShell.Background = Freeze(System.Windows.Media.Color.FromArgb(2, 0, 0, 0));
                    RootShell.BorderThickness = new Thickness(0);
                    ShadowRing.Margin = new Thickness(0);
                    ShadowRing.BorderThickness = new Thickness(0);
                    ShadowRing.CornerRadius = new CornerRadius(0);
                    RootShell.CornerRadius = new CornerRadius(6);
                    RootContentGrid.Margin = new Thickness(4, 1, 4, 1);
                }
                else
                {
                    byte barAlpha = (byte)Math.Max(140, Math.Min(248, (int)Math.Round(_config.Opacity * 245.0)));
                    RootShell.Background = GetCachedBarBgBrush(barAlpha);
                    RootShell.BorderThickness = new Thickness(1);
                    ShadowRing.Margin = new Thickness(0);
                    ShadowRing.BorderThickness = new Thickness(0);
                    ShadowRing.CornerRadius = new CornerRadius(8);
                    RootShell.CornerRadius = new CornerRadius(8);
                    RootContentGrid.Margin = new Thickness(6, 2, 6, 2);
                }

                HeaderDragBar.Visibility = Visibility.Collapsed;
                CardTaskbarBar.Visibility = Visibility.Visible;
                CardCompact.Visibility = Visibility.Collapsed;
                MainScroller.Visibility = Visibility.Collapsed;

                BtnBarDockPos.Content = _config.BarPosition == 0 ? "\u25C2" : (_config.BarPosition == 1 ? "\u25B8" : (_config.BarPosition == 3 ? "\u2194" : "\u2725"));

                BarSegClock.Visibility = _config.ShowClock ? Visibility.Visible : Visibility.Collapsed;
                BarSegWeather.Visibility = _config.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
                BarSegPeripherals.Visibility = _config.ShowPeripherals ? Visibility.Visible : Visibility.Collapsed;
                BarSegCpu.Visibility = _config.ShowCpu ? Visibility.Visible : Visibility.Collapsed;
                BarSegRam.Visibility = _config.ShowRam ? Visibility.Visible : Visibility.Collapsed;
                BarSegGpu.Visibility = _config.ShowGpu ? Visibility.Visible : Visibility.Collapsed;
                BarSegNet.Visibility = _config.ShowNetwork ? Visibility.Visible : Visibility.Collapsed;
                TxtBarPing.Visibility = _config.ShowPing ? Visibility.Visible : Visibility.Collapsed;
                BarSegAudio.Visibility = _config.ShowAudio ? Visibility.Visible : Visibility.Collapsed;

                SetResizeThumbsEnabled(false, horizontalOnly: true);
                ResizeCornerCue.Visibility = Visibility.Collapsed;
                if (_lastPeripherals != null)
                    UpdatePeripheralsUi(_lastPeripherals);
                PositionTaskbarBar();
                return;
            }

            CardTaskbarBar.LayoutTransform = Transform.Identity;
            _appliedMainBarScale = 1.0;
            _appliedWingBarScale = 1.0;
            MaxWidth = double.PositiveInfinity;
            _useLightBarPalette = false;
            UpdateBarAdaptiveBrushes(false);
            SyncSplitBarSegments(false);

            // Restore standard Widget shell chrome
            ShadowRing.Margin = new Thickness(4);
            ShadowRing.BorderThickness = new Thickness(3);
            ShadowRing.CornerRadius = new CornerRadius(17);
            RootShell.BorderThickness = new Thickness(1);
            RootShell.CornerRadius = new CornerRadius(15);
            RootContentGrid.Margin = new Thickness(12, 10, 12, 8);
            HeaderDragBar.Visibility = Visibility.Visible;
            CardTaskbarBar.Visibility = Visibility.Collapsed;

            if (mode == DisplayModeKind.TaskbarBar && settingsOpen)
                PositionTaskbarBar();
            else
            {
                RemoveWinEventHook();
                _isApplyingConfig = true;
                try
                {
                    SizeToContent = SizeToContent.Manual;
                    MinWidth = 280;
                }
                finally
                {
                    _isApplyingConfig = false;
                }

                if (mode == DisplayModeKind.Compact && !settingsOpen)
                {
                    double cs = Math.Max(0.84, Math.Min(1.30, _config.TextScale));
                    CardCompact.LayoutTransform = (Math.Abs(cs - 1.0) > 0.01)
                        ? new ScaleTransform(cs, cs)
                        : Transform.Identity;
                    MinWidth = 220;
                    PositionWidgetWindowSafely();
                }
                else if (mode == DisplayModeKind.Widget)
                {
                    CardCompact.LayoutTransform = Transform.Identity;
                    PositionWidgetWindowSafely();
                }
            }

            bool canResize = !_config.LockPosition;
            SetResizeThumbsEnabled(canResize, horizontalOnly: false);
            ResizeCornerCue.Visibility = canResize ? Visibility.Visible : Visibility.Collapsed;

            if (settingsOpen)
            {
                CardCompact.Visibility = Visibility.Collapsed;
                MainScroller.Visibility = Visibility.Collapsed;
                TxtCompactHeader.Visibility = Visibility.Collapsed;
            }
            else if (isCompact)
            {
                CardCompact.Visibility = Visibility.Visible;
                MainScroller.Visibility = Visibility.Collapsed;
                CompactLeftCol.Visibility = (_config.ShowClock || _config.ShowWeather) ? Visibility.Visible : Visibility.Collapsed;
                TxtCompactTime.Visibility = _config.ShowClock ? Visibility.Visible : Visibility.Collapsed;
                TxtCompactWeather.Visibility = _config.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
                TxtCompactBatt.Visibility = _config.ShowPeripherals ? Visibility.Visible : Visibility.Collapsed;
                TxtCompactHeader.Visibility = _config.ShowPeripherals ? Visibility.Visible : Visibility.Collapsed;
                TxtCompactHeader.Text = (_config.ShowPeripherals && _lowestPeriphPct >= 0) ? Loc.Format("bat_min_fmt", _lowestPeriphPct) : "";
            }
            else
            {
                CardCompact.Visibility = Visibility.Collapsed;
                MainScroller.Visibility = Visibility.Visible;
                if (_editLayoutMode)
                {
                    TxtCompactHeader.Visibility = Visibility.Visible;
                    TxtCompactHeader.Text = Loc.Get("edit_banner");
                }
                else
                {
                    TxtCompactHeader.Visibility = Visibility.Collapsed;
                }
            }

            TxtClockSec.Visibility = _config.ShowSeconds ? Visibility.Visible : Visibility.Collapsed;
            BadgeUptime.Visibility = _config.ShowUptime ? Visibility.Visible : Visibility.Collapsed;
            BadgePing.Visibility = _config.ShowPing ? Visibility.Visible : Visibility.Collapsed;
            TxtNetSession.Visibility = _config.ShowNetworkSessionTotal ? Visibility.Visible : Visibility.Collapsed;

            RebuildDashboardLayout();
        }

        private void SetResizeThumbsEnabled(bool enabled, bool horizontalOnly)
        {
            ResizeLeft.IsHitTestVisible = enabled;
            ResizeLeft.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            ResizeRight.IsHitTestVisible = enabled;
            ResizeRight.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

            bool vert = enabled && !horizontalOnly;
            Thumb[] vthumbs = new[] { ResizeTop, ResizeBottom, ResizeTopLeft, ResizeTopRight, ResizeBottomLeft, ResizeBottomRight };
            for (int i = 0; i < vthumbs.Length; i++)
            {
                vthumbs[i].IsHitTestVisible = vert;
                vthumbs[i].Visibility = vert ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // =========================================================================
        // RESPONSIVE MULTI-COLUMN MASONRY & DRAG-AND-DROP REORDERING
        // =========================================================================

        private int ComputeActiveColumnCount()
        {
            if (_config.ColumnCountMode > 0)
                return Math.Max(1, Math.Min(3, _config.ColumnCountMode));

            double avail = ActualWidth > 0 ? ActualWidth - 32 : _config.WindowWidth - 32;
            if (avail >= 820) return 3;
            if (avail >= 540) return 2;
            return 1;
        }

        private bool IsModuleEnabled(string id)
        {
            switch (id)
            {
                case "clock": return _config.ShowClock;
                case "focus": return _config.ShowFocusTimer;
                case "weather": return _config.ShowWeather;
                case "peripherals": return _config.ShowPeripherals;
                case "cpu": return _config.ShowCpu;
                case "ram": return _config.ShowRam;
                case "gpu": return _config.ShowGpu;
                case "network": return _config.ShowNetwork;
                case "storage": return _config.ShowStorage;
                case "topprocs": return _config.ShowTopProcesses;
                case "audio": return _config.ShowAudio;
                case "actions": return _config.ShowQuickActions;
                default: return false;
            }
        }

        private void RebuildDashboardLayout()
        {
            _activeCols = ComputeActiveColumnCount();

            foreach (var kv in _moduleCards)
            {
                var parent = kv.Value.Parent as Panel;
                if (parent != null)
                    parent.Children.Remove(kv.Value);
            }

            DashboardColumnsGrid.Children.Clear();
            DashboardColumnsGrid.RowDefinitions.Clear();
            DashboardColumnsGrid.ColumnDefinitions.Clear();
            _columnPanels.Clear();

            double gScale = Math.Max(0.84, Math.Min(1.25, _config.TextScale));
            DashboardColumnsGrid.LayoutTransform = (Math.Abs(gScale - 1.0) > 0.01)
                ? new ScaleTransform(gScale, gScale)
                : Transform.Identity;

            for (int c = 0; c < _activeCols; c++)
                DashboardColumnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var accent = GetAccentColor(_config.AccentTheme);
            var editBorderBrush = Freeze(System.Windows.Media.Color.FromArgb(170, accent.R, accent.G, accent.B));

            List<string> order = _config.ModuleOrder ?? new List<string>(WidgetConfig.DefaultModuleOrder);
            int curRow = -1;
            StackPanel[] curBandCols = null;
            int[] curBandCounts = null;

            for (int i = 0; i < order.Count; i++)
            {
                string id = order[i];
                if (!IsModuleEnabled(id)) continue;

                Border card;
                if (!_moduleCards.TryGetValue(id, out card)) continue;

                int sz = GetModuleSize(id);
                int span = GetModuleSpan(id);
                double cardScale = (sz == 0) ? 0.86 : (sz == 2 ? 1.16 : 1.0);
                card.LayoutTransform = (Math.Abs(cardScale - 1.0) > 0.01)
                    ? new ScaleTransform(cardScale, cardScale)
                    : Transform.Identity;

                UpdateSparkHeightForCard(id, sz);

                StackPanel editBar;
                if (_cardEditBars.TryGetValue(id, out editBar))
                    editBar.Visibility = _editLayoutMode ? Visibility.Visible : Visibility.Collapsed;
                Button btnSz;
                if (_cardSizeBtns.TryGetValue(id, out btnSz))
                    btnSz.Content = sz == 0 ? "S" : (sz == 2 ? "L" : "M");
                Button btnSp;
                if (_cardSpanBtns.TryGetValue(id, out btnSp))
                {
                    btnSp.Content = Loc.Get(span >= 2 ? "span_wide" : "span_1col");
                    btnSp.Visibility = _activeCols > 1 ? Visibility.Visible : Visibility.Collapsed;
                }

                card.Visibility = Visibility.Visible;
                card.BorderBrush = _editLayoutMode ? editBorderBrush : BrushCardBorder;
                card.Cursor = _editLayoutMode ? Cursors.SizeAll : Cursors.Arrow;

                if (span >= 2 && _activeCols > 1)
                {
                    curBandCols = null;
                    curRow++;
                    DashboardColumnsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetRow(card, curRow);
                    Grid.SetColumn(card, 0);
                    Grid.SetColumnSpan(card, _activeCols);
                    card.Margin = new Thickness(0, 0, 0, 7);
                    DashboardColumnsGrid.Children.Add(card);
                    continue;
                }

                if (curBandCols == null)
                {
                    curRow++;
                    DashboardColumnsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    curBandCols = new StackPanel[_activeCols];
                    curBandCounts = new int[_activeCols];
                    for (int c = 0; c < _activeCols; c++)
                    {
                        var sp = new StackPanel
                        {
                            Orientation = Orientation.Vertical,
                            VerticalAlignment = VerticalAlignment.Top,
                            Margin = new Thickness(c > 0 ? 8 : 0, 0, 0, 0)
                        };
                        Grid.SetRow(sp, curRow);
                        Grid.SetColumn(sp, c);
                        DashboardColumnsGrid.Children.Add(sp);
                        _columnPanels.Add(sp);
                        curBandCols[c] = sp;
                    }
                }

                int col = 0;
                if (_activeCols > 1)
                {
                    int savedCol;
                    if (_config.ModuleColumns != null && _config.ModuleColumns.TryGetValue(id, out savedCol))
                        col = Math.Max(0, Math.Min(_activeCols - 1, savedCol));
                    else
                    {
                        int bestCol = 0;
                        for (int c = 1; c < _activeCols; c++)
                            if (curBandCounts[c] < curBandCounts[bestCol]) bestCol = c;
                        col = bestCol;
                    }
                }

                card.ClearValue(Grid.RowProperty);
                card.ClearValue(Grid.ColumnProperty);
                card.ClearValue(Grid.ColumnSpanProperty);
                card.Margin = new Thickness(0, 0, 0, 7);
                curBandCounts[col]++;
                curBandCols[col].Children.Add(card);
            }
        }

        private void UpdateSparkHeightForCard(string id, int sizeTier)
        {
            double h = (sizeTier == 0) ? 26 : (sizeTier == 2 ? 50 : 34);
            if (id == "cpu") SparkCpu.Height = h;
            else if (id == "ram") SparkRam.Height = h;
            else if (id == "gpu") SparkGpu.Height = h;
            else if (id == "network") SparkNet.Height = h;
        }

        private void Card_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            bool ctrlHeld = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (!_editLayoutMode && !ctrlHeld)
                return;

            if (IsInteractiveControl(e.OriginalSource as DependencyObject))
                return;

            var card = sender as Border;
            if (card == null) return;

            _dragCard = card;
            _dragStartPt = e.GetPosition(DashboardStage);
            _isCardDragging = false;
            DashboardStage.CaptureMouse();
            e.Handled = true;
        }

        private static bool IsInteractiveControl(DependencyObject dep)
        {
            while (dep != null)
            {
                if (dep is ButtonBase || dep is Slider || dep is Thumb || dep is TextBox)
                    return true;
                dep = VisualTreeHelper.GetParent(dep);
            }
            return false;
        }

        private void DashboardStage_MouseMove(object sender, MouseEventArgs e)
        {
            if (_dragCard == null) return;

            System.Windows.Point pt = e.GetPosition(DashboardStage);
            if (!_isCardDragging)
            {
                if (Math.Abs(pt.X - _dragStartPt.X) < 5 && Math.Abs(pt.Y - _dragStartPt.Y) < 5)
                    return;
                _isCardDragging = true;
                _dragCard.Opacity = 0.45;
            }

            UpdateDropTarget(pt);
        }

        private void UpdateDropTarget(System.Windows.Point pt)
        {
            if (_activeCols <= 0 || DashboardColumnsGrid.ActualWidth <= 0) return;

            double colTotalW = DashboardColumnsGrid.ActualWidth / _activeCols;
            int targetCol = Math.Max(0, Math.Min(_activeCols - 1, (int)(pt.X / colTotalW)));

            Border bestCard = null;
            double bestDist = double.MaxValue;
            bool bestAfter = false;
            System.Windows.Point bestOrigin = new System.Windows.Point();

            foreach (var kv in _moduleCards)
            {
                Border c = kv.Value;
                if (c == _dragCard || c.Visibility != Visibility.Visible || c.Parent == null) continue;
                if (VisualTreeHelper.GetParent(c) == null) continue;

                System.Windows.Point tl = c.TranslatePoint(new System.Windows.Point(0, 0), DashboardStage);
                if (pt.X < tl.X - 24 || pt.X > tl.X + c.ActualWidth + 24)
                    continue;

                double midY = tl.Y + c.ActualHeight / 2.0;
                double dist = Math.Abs(pt.Y - midY);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestCard = c;
                    bestAfter = pt.Y >= midY;
                    bestOrigin = tl;
                }
            }

            if (bestCard == null)
            {
                foreach (var kv in _moduleCards)
                {
                    Border c = kv.Value;
                    if (c == _dragCard || c.Visibility != Visibility.Visible || c.Parent == null) continue;
                    if (VisualTreeHelper.GetParent(c) == null) continue;
                    System.Windows.Point tl = c.TranslatePoint(new System.Windows.Point(0, 0), DashboardStage);
                    double dist = Math.Abs(pt.Y - (tl.Y + c.ActualHeight / 2.0));
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestCard = c;
                        bestAfter = pt.Y >= (tl.Y + c.ActualHeight / 2.0);
                        bestOrigin = tl;
                    }
                }
            }

            _dropTargetCol = targetCol;
            _dropTargetCardId = bestCard != null ? (bestCard.Tag as string) : null;
            _dropInsertAfter = bestAfter;

            if (bestCard != null)
            {
                double indY = bestAfter ? (bestOrigin.Y + bestCard.ActualHeight + 2) : Math.Max(0, bestOrigin.Y - 4);
                Canvas.SetLeft(DropIndicator, bestOrigin.X);
                Canvas.SetTop(DropIndicator, indY);
                DropIndicator.Width = Math.Max(40, bestCard.ActualWidth);
                DropIndicator.Visibility = Visibility.Visible;
            }
            else
            {
                DropIndicator.Visibility = Visibility.Collapsed;
            }
        }

        private void DashboardStage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragCard == null) return;

            Border dragged = _dragCard;
            bool wasDragging = _isCardDragging;

            _dragCard = null;
            _isCardDragging = false;
            dragged.Opacity = 1.0;
            DropIndicator.Visibility = Visibility.Collapsed;
            DashboardStage.ReleaseMouseCapture();

            if (!wasDragging) return;

            string dragId = dragged.Tag as string;
            if (string.IsNullOrEmpty(dragId)) return;

            ApplyCardDrop(dragId, _dropTargetCol, _dropTargetCardId, _dropInsertAfter);
            e.Handled = true;
        }

        private void ApplyCardDrop(string dragId, int targetCol, string targetCardId, bool insertAfter)
        {
            if (_activeCols > 1 && GetModuleSpan(dragId) < 2)
                _config.ModuleColumns[dragId] = targetCol;

            var newOrder = new List<string>(_config.ModuleOrder);
            newOrder.Remove(dragId);

            int insertIdx = newOrder.Count;
            if (!string.IsNullOrEmpty(targetCardId))
            {
                int tidx = newOrder.IndexOf(targetCardId);
                if (tidx >= 0)
                    insertIdx = insertAfter ? tidx + 1 : tidx;
            }
            newOrder.Insert(Math.Max(0, Math.Min(newOrder.Count, insertIdx)), dragId);

            _config.ModuleOrder = newOrder;
            _config.Sanitize();
            SaveConfig();
            RebuildDashboardLayout();
            RefreshOrderManagerUi();
        }

        // =========================================================================
        // 8-WAY WINDOW RESIZING
        // =========================================================================

        private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            if (_config.LockPosition) return;
            bool isBar = _config.DisplayMode == (int)DisplayModeKind.TaskbarBar && PanelSettings.Visibility != Visibility.Visible;
            bool isCompact = _config.DisplayMode == (int)DisplayModeKind.Compact && PanelSettings.Visibility != Visibility.Visible;
            double minH = isBar ? DefaultTaskbarHeightDip : (isCompact ? 88 : 130);

            var thumb = sender as Thumb;
            string tag = thumb != null ? (thumb.Tag as string) : null;
            if (string.IsNullOrEmpty(tag)) return;

            if (tag.Contains("R"))
                Width = Math.Max(MinWidth, Math.Min(3840, Width + e.HorizontalChange));

            if (!isBar && tag.Contains("B"))
                Height = Math.Max(minH, Math.Min(2160, Height + e.VerticalChange));

            if (tag.Contains("L"))
            {
                double newW = Math.Max(MinWidth, Math.Min(3840, Width - e.HorizontalChange));
                double dx = Width - newW;
                Left += dx;
                Width = newW;
            }

            if (!isBar && tag.Contains("T"))
            {
                double newH = Math.Max(minH, Math.Min(2160, Height - e.VerticalChange));
                double dy = Height - newH;
                Top += dy;
                Height = newH;
            }
        }

        private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            if (_config.LockPosition) return;
            if ((_config.DisplayMode == (int)DisplayModeKind.Widget || _config.DisplayMode == (int)DisplayModeKind.Compact) &&
                PanelSettings.Visibility != Visibility.Visible)
            {
                _config.WindowWidth = Width;
                _config.WindowHeight = Height;
                _config.WindowLeft = Left;
                _config.WindowTop = Top;
                _config.HasSavedPosition = true;
            }
            else if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
            {
                _config.WindowWidth = Width;
            }
            SaveConfig();
        }

        private void ResizeBottom_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            FitWindowHeightToContent();
        }

        private void BtnFitHeight_Click(object sender, RoutedEventArgs e)
        {
            FitWindowHeightToContent();
        }

        private void FitWindowHeightToContent()
        {
            if (_config.DisplayMode == (int)DisplayModeKind.Compact && PanelSettings.Visibility != Visibility.Visible)
            {
                CardCompact.Measure(new System.Windows.Size(Math.Max(200, ActualWidth - 32), double.PositiveInfinity));
                Height = Math.Max(88, Math.Min(420, CardCompact.DesiredSize.Height + 56));
                _config.WindowHeight = Height;
                SaveConfig();
            }
            else if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar && PanelSettings.Visibility != Visibility.Visible)
            {
                Height = DefaultTaskbarHeightDip;
            }
            else if (PanelSettings.Visibility == Visibility.Visible)
            {
                Height = Math.Min(SystemParameters.WorkArea.Height - 40, 620);
            }
            else
            {
                DashboardColumnsGrid.Measure(new System.Windows.Size(Math.Max(200, ActualWidth - 32), double.PositiveInfinity));
                double needed = DashboardColumnsGrid.DesiredSize.Height + 62;
                double maxH = SystemParameters.WorkArea.Height - 24;
                Height = Math.Max(130, Math.Min(maxH, needed));
                _config.WindowHeight = Height;
                SaveConfig();
            }
        }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!IsLoaded || _isApplyingConfig) return;
            if (_config.DisplayMode == (int)DisplayModeKind.Widget && PanelSettings.Visibility != Visibility.Visible)
            {
                int newCols = ComputeActiveColumnCount();
                if (newCols != _activeCols)
                    RebuildDashboardLayout();
            }
            else if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar &&
                     PanelSettings.Visibility != Visibility.Visible &&
                     _config.BarPosition != 2 &&
                     Math.Abs(e.PreviousSize.Width - e.NewSize.Width) > 1.5)
            {
                if (_barSafeZones.IsValid)
                {
                    if (_config.BarPosition == 1)
                    {
                        double availR = Math.Max(48.0, _splitMaxX - _splitMinX);
                        if (e.NewSize.Width > availR + 0.5)
                            ApplyTaskbarBoundsAndFit(_barSafeZones);
                        else
                            Left = Math.Max(_splitMinX, _splitMaxX - e.NewSize.Width);
                    }
                    else if ((_config.BarPosition == 0 || _config.BarPosition == 3) &&
                             e.NewSize.Width > Math.Max(40.0, _barLeftEndDip - _barLeftStartDip) + 0.5)
                    {
                        ApplyTaskbarBoundsAndFit(_barSafeZones);
                    }
                }
            }
        }

        // =========================================================================
        // TELEMETRY, FULLSCREEN AUTO-HIDE & TIMERS
        // =========================================================================

        private static System.Windows.Media.Color GetAccentColor(string theme)
        {
            switch (theme)
            {
                case "Emerald": return System.Windows.Media.Color.FromRgb(52, 211, 153);
                case "Violet": return System.Windows.Media.Color.FromRgb(167, 139, 250);
                case "Amber": return System.Windows.Media.Color.FromRgb(251, 191, 36);
                case "Rose": return System.Windows.Media.Color.FromRgb(251, 113, 133);
                default: return System.Windows.Media.Color.FromRgb(56, 189, 248);
            }
        }

        private bool TryShowSafeBalloonTip(int timeoutMs, string title, string text, Forms.ToolTipIcon icon)
        {
            if (_trayIcon == null) return false;
            // Never emit Windows balloon/toast notifications while any game/app is fullscreen (prevents minimizing fullscreen games)
            if (SystemTelemetryService.IsAnyFullscreenWindowActive())
                return false;
            try
            {
                _trayIcon.ShowBalloonTip(timeoutMs, title, text, icon);
                return true;
            }
            catch { return false; }
        }

        private void ClockTimer_Tick(object sender, EventArgs e)
        {
            _clockTickCount++;

            if (_pendingFocusDoneBalloon && (_clockTickCount % 2 == 0))
            {
                if (TryShowSafeBalloonTip(4000, Loc.Get("focus_done_title"), Loc.Get("focus_done_body"), Forms.ToolTipIcon.Info))
                    _pendingFocusDoneBalloon = false;
            }

            if (_config.HideInFullscreen && !_userHidden && (_clockTickCount % 2 == 0))
            {
                bool fs = IsFullscreenOnActiveMonitor();
                if (fs && !_autoHiddenFullscreen)
                {
                    _autoHiddenFullscreen = true;
                    _perfTimer.Stop();
                    if (IsVisible) Hide();
                    HideRightBarWing();
                }
                else if (!fs && _autoHiddenFullscreen)
                {
                    _autoHiddenFullscreen = false;
                    if (!IsVisible) Show();
                    if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar) PositionTaskbarBar();
                    _perfTimer.Start();
                    RefreshPerfTick(true);
                }
            }

            if (IsVisible)
                UpdateClockUi();

            if (_focusRunning)
            {
                if (_focusRemainingSec > 0)
                {
                    _focusRemainingSec--;
                    if (IsVisible) UpdateFocusTimerUi();
                }
                else
                {
                    _focusRunning = false;
                    BtnFocusToggle.Content = "\u25B6";
                    UpdateFocusTimerUi();
                    if (!TryShowSafeBalloonTip(4000, Loc.Get("focus_done_title"), Loc.Get("focus_done_body"), Forms.ToolTipIcon.Info))
                        _pendingFocusDoneBalloon = true;
                }
            }
        }

        private void UpdateClockUi()
        {
            DateTime now = DateTime.Now;
            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
            {
                if (!_config.ShowClock) return;
                string barClock = _config.ShowSeconds ? now.ToString("HH:mm:ss") : now.ToString("HH:mm");
                if (_lastClockSec != barClock)
                {
                    _lastClockSec = barClock;
                    TxtBarClock.Text = barClock;
                }
                return;
            }

            string hm = now.ToString("HH:mm");
            if (_lastClockHm != hm)
            {
                _lastClockHm = hm;
                TxtClockMain.Text = hm;
                if (_config.DisplayMode == (int)DisplayModeKind.Compact)
                    TxtCompactTime.Text = hm;
            }

            if (_config.ShowSeconds)
            {
                string sec = now.ToString(":ss");
                if (_lastClockSec != sec)
                {
                    _lastClockSec = sec;
                    TxtClockSec.Text = sec;
                }
            }

            if (_lastDateDay != now.DayOfYear)
            {
                _lastDateDay = now.DayOfYear;
                var culture = Loc.GetDateCulture();
                string rawDate = now.ToString("dddd d MMMM", culture);
                if (rawDate.Length > 0)
                    rawDate = char.ToUpper(rawDate[0], culture) + rawDate.Substring(1);
                if (TxtDate.Text != rawDate)
                    TxtDate.Text = rawDate;
            }
        }

        private void UpdateFocusTimerUi()
        {
            int mins = _focusRemainingSec / 60;
            int secs = _focusRemainingSec % 60;
            TxtFocusTime.Text = string.Format("{0:D2}:{1:D2}", mins, secs);

            int total = Math.Max(60, _config.FocusMinutes * 60);
            BarFocus.Value = ((double)_focusRemainingSec / total) * 100.0;
        }

        private void PerfTimer_Tick(object sender, EventArgs e)
        {
            if (!IsVisible || PanelSettings.Visibility == Visibility.Visible)
                return;

            _perfTickCount++;
            RefreshPerfTick(_perfTickCount % 5 == 0);
            if (_config.ShowAudio)
                RefreshAudioUi();
            if (_config.ShowQuickActions && (_perfTickCount % 10 == 0))
                RefreshPowerPlanHighlight();

            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar &&
                _config.BarPosition != 2)
            {
                if (_perfTickCount % 2 == 0)
                    EnsureAllTaskbarWindowsAbove(false);
                if ((DateTime.UtcNow - _lastBarProbeUtc).TotalSeconds >= 2.5)
                    ScheduleBarSafeZoneProbe(false);
            }
        }

        private void RefreshPerfTick(bool refreshDrives)
        {
            var mode = (DisplayModeKind)_config.DisplayMode;
            bool isWidget = (mode == DisplayModeKind.Widget);
            bool isBar = (mode == DisplayModeKind.TaskbarBar);

            bool needCpu = _config.ShowCpu;
            bool needCpuFreq = isWidget && _config.ShowCpu;
            bool needRam = _config.ShowRam;
            bool needUptime = _config.ShowUptime && isWidget;
            bool needDrives = _config.ShowStorage && refreshDrives && isWidget;
            bool needTopProcs = _config.ShowTopProcesses && isWidget;
            bool needGpuMetrics = _config.ShowGpu || _config.HighGpuTempAlert;
            bool needVram = isWidget && _config.ShowGpu;
            bool needNet = _config.ShowNetwork;

            SystemStats sys = (needCpu || needRam || needUptime || needDrives || needTopProcs)
                ? _sysService.Collect(needCpu, needCpuFreq, needRam, needDrives, needTopProcs)
                : null;
            GpuStats gpu = (needGpuMetrics || needCpu) ? _gpuService.Collect(needGpuMetrics, needVram, needCpu) : null;
            NetworkStats net = needNet ? _netService.Collect(_config.ShowPing) : null;

            int? cpuTemp = (gpu != null) ? gpu.CpuTempC : null;
            string cpuTempSrc = (gpu != null) ? gpu.CpuTempSource : null;

            if (sys != null)
            {
                if (needUptime)
                {
                    int upMin = (int)sys.Uptime.TotalMinutes;
                    if (_lastUptimeMin != upMin)
                    {
                        _lastUptimeMin = upMin;
                        TxtUptime.Text = "Up " + FormatUptime(sys.Uptime);
                    }
                }

                int cpuPctInt = (int)Math.Round(sys.CpuUsagePercent);
                int ramPctInt = (int)Math.Round(sys.RamUsagePercent);

                if (isWidget && _config.ShowCpu)
                {
                    string cpuTitle = ShortenCpuName(sys.CpuName);
                    if (TxtCpuTitle.Text != cpuTitle) TxtCpuTitle.Text = cpuTitle;
                    if (_lastCpuPctInt != cpuPctInt)
                    {
                        _lastCpuPctInt = cpuPctInt;
                        TxtCpuPct.Text = PctStr(cpuPctInt);
                    }
                    if (cpuTemp.HasValue)
                    {
                        int ct = cpuTemp.Value;
                        if (_lastCpuTempInt != ct || _lastCpuTempSrc != cpuTempSrc)
                        {
                            _lastCpuTempInt = ct;
                            _lastCpuTempSrc = cpuTempSrc;
                            TxtCpuTemp.Text = ct + "°C";
                            TxtCpuTemp.Foreground = GetThresholdBrush(ct, 72, 85);
                            TxtCpuTemp.ToolTip = !string.IsNullOrEmpty(cpuTempSrc) ? Loc.Get(cpuTempSrc) : null;
                            TxtCpuTemp.Visibility = Visibility.Visible;
                        }
                    }
                    else if (_lastCpuTempInt != -1)
                    {
                        _lastCpuTempInt = -1;
                        _lastCpuTempSrc = null;
                        TxtCpuTemp.Text = "";
                        TxtCpuTemp.Visibility = Visibility.Collapsed;
                    }
                    TxtCpuFreq.Text = sys.CpuCurrentMhz > 0
                        ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} GHz", sys.CpuCurrentMhz / 1000.0)
                        : (sys.CpuLogicalCores + " " + Loc.Get("threads_lbl"));
                    BarCpu.Value = sys.CpuUsagePercent;
                    SparkCpu.AddSample(sys.CpuUsagePercent);
                }

                if (isWidget && _config.ShowRam)
                {
                    if (_lastRamPctInt != ramPctInt)
                    {
                        _lastRamPctInt = ramPctInt;
                        TxtRamPct.Text = PctStr(ramPctInt);
                    }
                    TxtRamDetail.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} {2}", sys.RamUsedGb, sys.RamTotalGb, Loc.Get("unit_gb"));
                    BarRam.Value = sys.RamUsagePercent;
                    SparkRam.AddSample(sys.RamUsagePercent);
                }

                if (needDrives)
                    SyncDrivesInPlace(sys.Drives);

                if (needTopProcs && (_perfTickCount % 3 == 1))
                    SyncTopProcessesInPlace(sys.TopProcesses);

                if (isBar)
                {
                    if (_config.ShowCpu)
                    {
                        if (_lastCpuPctInt != cpuPctInt)
                        {
                            _lastCpuPctInt = cpuPctInt;
                            TxtBarCpu.Text = PctStr(cpuPctInt);
                        }
                        if (cpuTemp.HasValue)
                        {
                            int ct = cpuTemp.Value;
                        if (_lastCpuTempInt != ct || _lastCpuTempSrc != cpuTempSrc)
                        {
                            bool grew = _lastCpuTempInt < 0;
                            _lastCpuTempInt = ct;
                            _lastCpuTempSrc = cpuTempSrc;
                            TxtBarCpuTemp.Text = ct + "°";
                            TxtBarCpuTemp.Foreground = GetThresholdBrush(ct, 72, 85, _useLightBarPalette);
                            BarSegCpu.ToolTip = !string.IsNullOrEmpty(cpuTempSrc) ? Loc.Get(cpuTempSrc) : null;
                            if (grew && _config.BarPosition != 2 && _barSafeZones.IsValid)
                                ApplyTaskbarBoundsAndFit(_barSafeZones);
                        }
                        }
                        else if (_lastCpuTempInt != -1)
                        {
                            _lastCpuTempInt = -1;
                            _lastCpuTempSrc = null;
                            TxtBarCpuTemp.Text = "";
                            BarSegCpu.ToolTip = null;
                        }
                    }

                    if (_config.ShowRam && _lastRamPctInt != ramPctInt)
                    {
                        _lastRamPctInt = ramPctInt;
                        TxtBarRam.Text = PctStr(ramPctInt);
                    }
                }
            }

            if (gpu != null && needGpuMetrics)
            {
                if (_config.HighGpuTempAlert && gpu.IsAvailable && gpu.EdgeTempC.HasValue)
                {
                    int t = gpu.EdgeTempC.Value;
                    if (t >= _config.HighGpuTempThreshold && !_gpuAlertedHigh)
                    {
                        if (TryShowSafeBalloonTip(5000, Loc.Get("gpu_high_title"), Loc.Format("gpu_high_body_fmt", t), Forms.ToolTipIcon.Warning))
                            _gpuAlertedHigh = true;
                    }
                    else if (t < _config.HighGpuTempThreshold - 6)
                    {
                        _gpuAlertedHigh = false;
                    }
                }

                int gpuPctInt = (int)Math.Round(gpu.UsagePercent);
                if (isWidget && _config.ShowGpu)
                {
                    if (gpu.IsAvailable)
                    {
                        string gpuTitle = ShortenGpuName(gpu.Name);
                        if (TxtGpuTitle.Text != gpuTitle) TxtGpuTitle.Text = gpuTitle;
                        if (_lastGpuPctInt != gpuPctInt)
                        {
                            _lastGpuPctInt = gpuPctInt;
                            TxtGpuPct.Text = PctStr(gpuPctInt);
                        }
                        BarGpu.Value = gpu.UsagePercent;
                        SparkGpu.AddSample(gpu.UsagePercent);

                        if (gpu.EdgeTempC.HasValue)
                        {
                            int t = gpu.EdgeTempC.Value;
                            int hs = gpu.HotspotTempC.HasValue ? gpu.HotspotTempC.Value : -1;
                            if (_lastGpuTempInt != t || _lastGpuHotspotInt != hs)
                            {
                                _lastGpuTempInt = t;
                                _lastGpuHotspotInt = hs;
                                TxtGpuTemp.Text = hs >= 0 ? string.Format("{0}°C ({1}°)", t, hs) : (t + "°C");
                                TxtGpuTemp.Foreground = GetThresholdBrush(t, 72, 85);
                            }
                        }
                        else if (_lastGpuTempInt != -1)
                        {
                            _lastGpuTempInt = -1;
                            _lastGpuHotspotInt = -1;
                            TxtGpuTemp.Text = "";
                        }

                        TxtGpuVram.Text = gpu.VramTotalGb > 0
                            ? string.Format(CultureInfo.InvariantCulture, "VRAM {0:0.0}/{1:0} {2}", gpu.VramUsedGb, gpu.VramTotalGb, Loc.Get("unit_gb"))
                            : "";

                        _gpuMetaParts.Clear();
                        if (gpu.CoreClockMhz.HasValue) _gpuMetaParts.Add(gpu.CoreClockMhz.Value + " MHz");
                        if (gpu.FanPercent.HasValue)
                        {
                            string fan = Loc.Get("gpu_fan_prefix") + " " + gpu.FanPercent.Value + "%";
                            if (gpu.FanRpm.HasValue && gpu.FanRpm.Value > 0)
                                fan += " (" + gpu.FanRpm.Value + " " + Loc.Get("gpu_rpm") + ")";
                            _gpuMetaParts.Add(fan);
                        }
                        if (gpu.PowerWatts.HasValue && gpu.PowerWatts.Value > 0)
                            _gpuMetaParts.Add(gpu.PowerWatts.Value + " W");

                        TxtGpuMeta.Text = _gpuMetaParts.Count > 0 ? string.Join("  •  ", _gpuMetaParts.ToArray()) : "";
                        TxtGpuMeta.Visibility = _gpuMetaParts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                    }
                    else
                    {
                        TxtGpuTitle.Text = Loc.Get("gpu_header");
                        TxtGpuPct.Text = "--";
                        TxtGpuTemp.Text = "";
                        TxtGpuVram.Text = Loc.Get("gpu_unavail");
                    }
                }
                else if (isBar && _config.ShowGpu)
                {
                    if (gpu.IsAvailable)
                    {
                        if (_lastGpuPctInt != gpuPctInt)
                        {
                            _lastGpuPctInt = gpuPctInt;
                            TxtBarGpu.Text = PctStr(gpuPctInt);
                        }
                        if (gpu.EdgeTempC.HasValue)
                        {
                            int t = gpu.EdgeTempC.Value;
                            if (_lastGpuTempInt != t)
                            {
                                bool grew = _lastGpuTempInt < 0;
                                _lastGpuTempInt = t;
                                TxtBarGpuTemp.Text = t + "°";
                                TxtBarGpuTemp.Foreground = GetThresholdBrush(t, 72, 85, _useLightBarPalette);
                                if (grew && _config.BarPosition != 2 && _barSafeZones.IsValid)
                                    ApplyTaskbarBoundsAndFit(_barSafeZones);
                            }
                        }
                        else if (_lastGpuTempInt != -1)
                        {
                            _lastGpuTempInt = -1;
                            TxtBarGpuTemp.Text = "";
                        }
                    }
                    else
                    {
                        TxtBarGpu.Text = "--";
                        TxtBarGpuTemp.Text = "";
                        _lastGpuPctInt = -1;
                        _lastGpuTempInt = -1;
                    }
                }
            }

            if (net != null)
            {
                if (isWidget)
                {
                    if (net.IsConnected)
                    {
                        string nt = string.IsNullOrEmpty(net.LocalIp)
                            ? net.AdapterName.ToUpperInvariant()
                            : string.Format("{0}  •  {1}", net.AdapterName, net.LocalIp);
                        if (TxtNetTitle.Text != nt) TxtNetTitle.Text = nt;

                        string dStr = FormatRate(net.DownloadBytesPerSec, _config.NetworkShowBits);
                        string uStr = FormatRate(net.UploadBytesPerSec, _config.NetworkShowBits);
                        if (_lastNetDown != dStr) { _lastNetDown = dStr; TxtNetDown.Text = dStr; }
                        if (_lastNetUp != uStr) { _lastNetUp = uStr; TxtNetUp.Text = uStr; }
                        SparkNet.AddSample((net.DownloadBytesPerSec + net.UploadBytesPerSec) / 1024.0);

                        if (_config.ShowNetworkSessionTotal)
                            TxtNetSession.Text = Loc.Format("net_session_fmt", FormatBytes(net.SessionRxBytes), FormatBytes(net.SessionTxBytes));

                        long pingKey = net.PingMs.HasValue ? net.PingMs.Value : -1;
                        if (_lastNetPingVal != pingKey)
                        {
                            _lastNetPingVal = pingKey;
                            if (pingKey >= 0)
                            {
                                TxtNetPing.Text = "Ping " + pingKey + " ms";
                                TxtNetPing.Foreground = GetThresholdBrush(pingKey, 60, 120);
                            }
                            else
                            {
                                TxtNetPing.Text = "Ping -- ms";
                                TxtNetPing.Foreground = BrushMuted;
                            }
                        }
                    }
                    else
                    {
                        TxtNetTitle.Text = Loc.Get("net_offline_header");
                        string zeroRate = "0 " + Loc.Get(_config.NetworkShowBits ? "unit_kbps" : "unit_kbs");
                        TxtNetDown.Text = zeroRate;
                        TxtNetUp.Text = zeroRate;
                        TxtNetPing.Text = Loc.Get("offline_short");
                        _lastNetDown = zeroRate;
                        _lastNetUp = zeroRate;
                        _lastNetPingVal = -2;
                    }
                }
                else if (isBar)
                {
                    if (net.IsConnected)
                    {
                        string dStr = "\u2193 " + FormatRate(net.DownloadBytesPerSec, _config.NetworkShowBits);
                        string uStr = "\u2191 " + FormatRate(net.UploadBytesPerSec, _config.NetworkShowBits);
                        bool netLenGrew = (_lastNetDown != null && dStr.Length > _lastNetDown.Length) ||
                                          (_lastNetUp != null && uStr.Length > _lastNetUp.Length);
                        if (_lastNetDown != dStr) { _lastNetDown = dStr; TxtBarNetDown.Text = dStr; }
                        if (_lastNetUp != uStr) { _lastNetUp = uStr; TxtBarNetUp.Text = uStr; }

                        long pingKey = (_config.ShowPing && net.PingMs.HasValue) ? net.PingMs.Value : -1;
                        bool pingAppeared = _lastNetPingVal < 0 && pingKey >= 0;
                        if (_lastNetPingVal != pingKey)
                        {
                            _lastNetPingVal = pingKey;
                            if (pingKey >= 0)
                            {
                                TxtBarPing.Text = pingKey + "ms";
                                TxtBarPing.Foreground = GetThresholdBrush(pingKey, 60, 120, _useLightBarPalette);
                            }
                            else
                                TxtBarPing.Text = "";
                        }
                        if ((netLenGrew || pingAppeared) && _config.BarPosition != 2 && _barSafeZones.IsValid)
                            ApplyTaskbarBoundsAndFit(_barSafeZones);
                    }
                    else
                    {
                        string off = Loc.Get("offline_short");
                        if (_lastNetDown != off) { _lastNetDown = off; TxtBarNetDown.Text = off; }
                        if (_lastNetUp != "") { _lastNetUp = ""; TxtBarNetUp.Text = ""; }
                        if (_lastNetPingVal != -1) { _lastNetPingVal = -1; TxtBarPing.Text = ""; }
                    }
                }
            }

            if (mode == DisplayModeKind.Compact && sys != null)
            {
                _compactParts.Clear();
                if (_config.ShowCpu)
                {
                    string cpuStr = cpuTemp.HasValue
                        ? string.Format("CPU {0:0}% {1}°", sys.CpuUsagePercent, cpuTemp.Value)
                        : string.Format("CPU {0:0}%", sys.CpuUsagePercent);
                    _compactParts.Add(cpuStr);
                }
                if (_config.ShowRam) _compactParts.Add("RAM " + PctStr(sys.RamUsagePercent));
                if (_config.ShowGpu)
                {
                    string gpuStr = (gpu != null && gpu.IsAvailable)
                        ? string.Format("GPU {0:0}%{1}", gpu.UsagePercent, gpu.EdgeTempC.HasValue ? (" " + gpu.EdgeTempC.Value + "°") : "")
                        : "GPU --";
                    _compactParts.Add(gpuStr);
                }
                if (_config.ShowNetwork && net != null && net.IsConnected)
                    _compactParts.Add("\u2193 " + FormatRate(net.DownloadBytesPerSec, _config.NetworkShowBits));

                TxtCompactPerf.Text = _compactParts.Count > 0 ? string.Join("  \u2022  ", _compactParts.ToArray()) : "";
                TxtCompactPerf.Visibility = _compactParts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                TxtCompactHeader.Text = (_config.ShowPeripherals && _lowestPeriphPct >= 0) ? Loc.Format("bat_min_fmt", _lowestPeriphPct) : "";
                if (_config.ShowWeather && _lastWeather != null && _lastWeather.IsLoaded)
                    TxtCompactWeather.Text = string.Format("{0} {1:0}°C {2}", MapWeatherGlyph(_lastWeather.IconGlyph), _lastWeather.TemperatureC, _lastWeather.City);
            }
        }

        private void SyncDrivesInPlace(List<DriveStats> drives)
        {
            while (_driveItems.Count > drives.Count)
                _driveItems.RemoveAt(_driveItems.Count - 1);

            for (int i = 0; i < drives.Count; i++)
            {
                var d = drives[i];
                string vol = string.IsNullOrWhiteSpace(d.VolumeLabel) ? Loc.Get("disk_default") : d.VolumeLabel;
                string label = string.Format("{0} ({1})", d.Name, vol);
                string freeText = string.Format(CultureInfo.InvariantCulture, Loc.Get("drive_free_fmt"), d.FreeGb, d.TotalGb, Loc.Get("unit_gb"));
                var barBrush = GetThresholdBrush(d.UsedPercent, 75, 90);

                if (i < _driveItems.Count)
                {
                    _driveItems[i].Update(label, freeText, d.UsedPercent, barBrush);
                }
                else
                {
                    var item = new DriveViewItem();
                    item.Update(label, freeText, d.UsedPercent, barBrush);
                    _driveItems.Add(item);
                }
            }
        }

        private void SyncTopProcessesInPlace(List<TopProcessInfo> procs)
        {
            while (_topProcItems.Count > procs.Count)
                _topProcItems.RemoveAt(_topProcItems.Count - 1);

            for (int i = 0; i < procs.Count; i++)
            {
                var p = procs[i];
                string statsTxt = string.Format(CultureInfo.InvariantCulture, "{0:0.0}%  •  {1:0} {2}", p.CpuPercent, p.MemoryMb, Loc.Get("unit_mb"));
                if (i < _topProcItems.Count)
                {
                    _topProcItems[i].Update(p.Name, statsTxt);
                }
                else
                {
                    var item = new TopProcViewItem();
                    item.Update(p.Name, statsTxt);
                    _topProcItems.Add(item);
                }
            }
        }

        private void RefreshPeripheralsAsync()
        {
            if (_periphScanBusy) return;
            _periphScanBusy = true;
            bool hideOff = _config.HideDisconnectedPeripherals;

            Task.Run(delegate { return _batService.ScanAll(hideOff); }).ContinueWith(delegate (Task<List<PeripheralBatteryInfo>> t)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _periphScanBusy = false;
                    if (t.IsFaulted || t.Result == null) return;
                    UpdatePeripheralsUi(t.Result);
                }));
            });
        }

        private void UpdatePeripheralsUi(List<PeripheralBatteryInfo> items)
        {
            _lastPeripherals = items;
            int prevCount = _periphItems.Count;
            _periphCompactParts.Clear();
            int lowest = -1;

            while (_periphItems.Count > items.Count)
                _periphItems.RemoveAt(_periphItems.Count - 1);

            for (int i = 0; i < items.Count; i++)
            {
                var p = items[i];
                bool online = p.IsConnected || p.IsSleeping;
                System.Windows.Media.Brush pctBrush;
                System.Windows.Media.Brush barBrush;
                System.Windows.Media.Brush barPctBrush;

                string displayName = !string.IsNullOrEmpty(p.NameKey) ? Loc.Get(p.NameKey) : p.Name;

                if (!online)
                {
                    pctBrush = BrushDimSlate;
                    barBrush = BrushBarGrey;
                    barPctBrush = _useLightBarPalette ? BrushSlateDark : BrushDimSlate;
                }
                else
                {
                    pctBrush = GetBatteryBrush(p.Percentage, p.IsCharging, false);
                    barBrush = pctBrush;
                    barPctBrush = GetBatteryBrush(p.Percentage, p.IsCharging, _useLightBarPalette);

                    if (p.IsConnected && (lowest < 0 || p.Percentage < lowest))
                        lowest = p.Percentage;

                    if (_config.LowBatteryAlert && p.IsConnected && !p.IsCharging && p.Percentage <= _config.LowBatteryThreshold)
                    {
                        if (!_alertedLowBatIds.Contains(p.Id))
                        {
                            if (TryShowSafeBalloonTip(5000,
                                Loc.Format("low_bat_title_fmt", displayName),
                                Loc.Format("low_bat_body_fmt", p.Percentage),
                                Forms.ToolTipIcon.Warning))
                            {
                                _alertedLowBatIds.Add(p.Id);
                            }
                        }
                    }
                    else if (p.Percentage > _config.LowBatteryThreshold + 5 || p.IsCharging)
                    {
                        _alertedLowBatIds.Remove(p.Id);
                    }
                }

                string rawNote = !string.IsNullOrEmpty(p.StatusKey) ? Loc.Get(p.StatusKey) : p.StatusNote;
                string glyph = GetPeripheralGlyph(p.Kind);
                string basePct = PctStr(p.Percentage);
                string pctLabel = !online
                    ? "--"
                    : (p.IsCharging ? ("\u26A1 " + basePct) : basePct);
                string barPctLabel = !online
                    ? "--"
                    : (p.IsCharging ? ("\u26A1" + basePct) : basePct);
                string note = !string.IsNullOrEmpty(rawNote) ? ("(" + rawNote + ")") : "";
                int val = online ? p.Percentage : 0;

                if (i < _periphItems.Count)
                {
                    _periphItems[i].Update(glyph, displayName, note, val, pctLabel, barPctLabel, pctBrush, barBrush, barPctBrush);
                }
                else
                {
                    var vm = new PeripheralViewItem();
                    vm.Update(glyph, displayName, note, val, pctLabel, barPctLabel, pctBrush, barBrush, barPctBrush);
                    _periphItems.Add(vm);
                }

                if (online)
                    _periphCompactParts.Add(glyph + " " + basePct);
            }

            _lowestPeriphPct = lowest;
            TxtNoPeripherals.Visibility = _periphItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
            {
                BarSegPeripherals.Visibility = (_config.ShowPeripherals && _periphItems.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
                if (PanelSettings.Visibility != Visibility.Visible)
                {
                    UpdateWingLeadingDividers(CardTaskbarBar);
                    if (_rightBarWing != null) UpdateWingLeadingDividers(_rightBarWing.WingHostPanel);
                    if (prevCount != _periphItems.Count && _barSafeZones.IsValid)
                        ApplyTaskbarBoundsAndFit(_barSafeZones);
                }
            }
            TxtCompactBatt.Text = _periphCompactParts.Count > 0 ? string.Join("  ", _periphCompactParts.ToArray()) : Loc.Get("periph_none");
        }

        private void RefreshWeatherAsync()
        {
            if (!_config.ShowWeather || _weatherFetchBusy) return;
            _weatherFetchBusy = true;

            string city = _config.WeatherCity;
            double lat = _config.WeatherLat;
            double lon = _config.WeatherLon;

            _weatherService.FetchWeatherAsync(city, lat, lon).ContinueWith(delegate (Task<WeatherInfo> t)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _weatherFetchBusy = false;
                    if (t.IsFaulted || t.Result == null || t.Result.HasError)
                    {
                        TxtWeatherDesc.Text = Loc.Get("weather_offline");
                        TxtBarWeatherTemp.Text = "--°";
                        TxtBarWeatherCity.Text = "";
                        return;
                    }

                    var w = t.Result;
                    _lastWeather = w;
                    ApplyWeatherUi(w);
                }));
            });
        }

        private void ApplyWeatherUi(WeatherInfo w)
        {
            if (w == null || !w.IsLoaded) return;
            string glyph = MapWeatherGlyph(w.IconGlyph);
            string desc = WeatherService.GetWmoDescription(w.WeatherCode, w.IsDay);
            TxtWeatherGlyph.Text = glyph;
            TxtWeatherTemp.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.#}°C", w.TemperatureC);
            TxtWeatherCity.Text = w.City;
            TxtWeatherDesc.Text = string.Format(CultureInfo.InvariantCulture, Loc.Get("weather_feels_fmt"), desc, w.ApparentTempC);
            TxtWeatherMinMax.Text = string.Format(CultureInfo.InvariantCulture, "{0:0}° / {1:0}°", w.MinTempC, w.MaxTempC);
            TxtWeatherExtra.Text = string.Format(CultureInfo.InvariantCulture, Loc.Get("weather_extra_fmt"), w.HumidityPercent, w.WindKmh);

            TxtBarWeatherGlyph.Text = glyph;
            TxtBarWeatherTemp.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.#}°", w.TemperatureC);
            TxtBarWeatherCity.Text = w.City;
        }

        private static string MapWeatherGlyph(string key)
        {
            switch (key)
            {
                case "sun": return "\u2600";
                case "moon": return "\u263D";
                case "partly": return "\u26C5";
                case "rain": return "\u2614";
                case "snow": return "\u2744";
                case "storm": return "\u26A1";
                default: return "\u2601";
            }
        }

        private void RefreshAudioUi()
        {
            var st = _audioService.GetState();
            if (!st.IsAvailable)
            {
                if (_lastAudioDev != "UNAVAIL")
                {
                    _lastAudioDev = "UNAVAIL";
                    TxtAudioDevice.Text = Loc.Get("audio_unavail");
                }
                return;
            }

            if (_lastAudioDev == st.DeviceName && _lastVolPct == st.VolumePercent && _lastMuted == st.IsMuted)
                return;

            _lastAudioDev = st.DeviceName;
            _lastVolPct = st.VolumePercent;
            _lastMuted = st.IsMuted;

            TxtAudioDevice.Text = st.DeviceName.ToUpperInvariant();
            string icon = st.IsMuted || st.VolumePercent == 0 ? "\uD83D\uDD07" : "\uD83D\uDD0A";
            TxtBarAudioIcon.Text = icon;
            TxtBarAudioPct.Text = st.VolumePercent + "%";

            _isSyncingVolumeSlider = true;
            try
            {
                SliderVolume.Value = st.VolumePercent;
                TxtVolumePct.Text = st.VolumePercent + "%";
                BtnMute.Content = icon;
            }
            finally
            {
                _isSyncingVolumeSlider = false;
            }
        }

        private void RefreshPowerPlanHighlight()
        {
            int plan = SystemTelemetryService.GetActivePowerPlanMode();
            var accentBrush = (System.Windows.Media.Brush)Application.Current.Resources["AccentBrush"];
            BtnPowerEco.Foreground = plan == 0 ? accentBrush : BrushLightText;
            BtnPowerBal.Foreground = plan == 1 ? accentBrush : BrushLightText;
            BtnPowerPerf.Foreground = plan == 2 ? accentBrush : BrushLightText;
        }

        // --- UI EVENTS ---

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_config.LockPosition || _isCardDragging || _dragCard != null) return;
            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar &&
                PanelSettings.Visibility != Visibility.Visible &&
                _config.BarPosition != 2)
                return;

            if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                    if ((_config.DisplayMode == (int)DisplayModeKind.Widget || _config.DisplayMode == (int)DisplayModeKind.Compact) &&
                        PanelSettings.Visibility != Visibility.Visible)
                    {
                        _config.WindowLeft = Left;
                        _config.WindowTop = Top;
                        _config.HasSavedPosition = true;
                    }
                    else if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar && _config.BarPosition == 2)
                    {
                        _config.WindowLeft = Left;
                        _config.WindowTop = Top;
                        _config.HasSavedPosition = true;
                    }
                    SaveConfig();
                }
                catch { }
            }
        }

        private void SetDisplayMode(DisplayModeKind mode)
        {
            _config.SwitchDisplayMode((int)mode);
            if (mode != DisplayModeKind.Widget)
                _editLayoutMode = false;

            SyncControlsFromConfig();
            ApplyConfigToUi();
            RefreshPerfTick(true);
            UpdateClockUi();
            RefreshPeripheralsAsync();
            if (_config.ShowWeather && (_lastWeather == null || !_lastWeather.IsLoaded))
                RefreshWeatherAsync();
            SaveConfig();
        }

        private void BtnEditLayout_Click(object sender, RoutedEventArgs e)
        {
            _editLayoutMode = !_editLayoutMode;
            if (_editLayoutMode)
            {
                _config.DisplayMode = (int)DisplayModeKind.Widget;
                _config.CompactMode = false;
                PanelSettings.Visibility = Visibility.Collapsed;
            }
            ApplyConfigToUi();
        }

        private void BtnTaskbarMode_Click(object sender, RoutedEventArgs e)
        {
            SetDisplayMode(_config.DisplayMode == (int)DisplayModeKind.TaskbarBar ? DisplayModeKind.Widget : DisplayModeKind.TaskbarBar);
        }

        private void BtnExitBarToWidget_Click(object sender, RoutedEventArgs e)
        {
            SetDisplayMode(DisplayModeKind.Widget);
        }

        private void BtnBarDockPos_Click(object sender, RoutedEventArgs e)
        {
            if (_config.BarPosition == 0) _config.BarPosition = 1;
            else if (_config.BarPosition == 1) _config.BarPosition = 3;
            else if (_config.BarPosition == 3) _config.BarPosition = 2;
            else _config.BarPosition = 0;

            ApplyConfigToUi();
            SaveConfig();
        }

        private void BtnBarScreen_Click(object sender, RoutedEventArgs e)
        {
            var screens = Forms.Screen.AllScreens;
            if (screens.Length <= 1) return;
            int idx = ResolveTargetScreenIndex(screens);
            int next = (idx + 1) % screens.Length;
            _config.BarMonitorDevice = screens[next].DeviceName;
            if (_config.BarPosition == 2)
                _config.BarPosition = 1;
            ApplyConfigToUi();
            SaveConfig();
        }

        private void BtnBarScreenPick_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            string dev = btn != null ? (btn.Tag as string) : null;
            if (string.IsNullOrEmpty(dev)) return;
            _config.BarMonitorDevice = dev;
            if (_config.BarPosition == 2)
                _config.BarPosition = 1;
            ApplyConfigToUi();
            SaveConfig();
        }

        private void BtnDisplayMode_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            int m;
            if (btn == null || btn.Tag == null || !int.TryParse(btn.Tag.ToString(), out m)) return;
            SetDisplayMode((DisplayModeKind)m);
        }

        private void BtnBarPos_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            int pos;
            if (btn == null || btn.Tag == null || !int.TryParse(btn.Tag.ToString(), out pos)) return;
            _config.BarPosition = pos;
            ApplyConfigToUi();
            SaveConfig();
        }

        private void BtnPreset_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            string tag = btn != null ? (btn.Tag as string) : null;
            if (string.IsNullOrEmpty(tag)) return;

            if (tag == "full")
            {
                _config.ShowClock = true; _config.ShowSeconds = true; _config.ShowUptime = true;
                _config.ShowWeather = true; _config.ShowPeripherals = true;
                _config.ShowCpu = true; _config.ShowRam = true; _config.ShowGpu = true;
                _config.ShowNetwork = true; _config.ShowPing = true; _config.ShowStorage = true;
                _config.ShowAudio = true; _config.ShowQuickActions = true;
            }
            else if (tag == "gaming")
            {
                _config.ShowClock = true; _config.ShowSeconds = false; _config.ShowUptime = false;
                _config.ShowFocusTimer = false; _config.ShowWeather = false;
                _config.ShowPeripherals = true;
                _config.ShowCpu = true; _config.ShowRam = true; _config.ShowGpu = true;
                _config.ShowNetwork = true; _config.ShowPing = true;
                _config.ShowStorage = false; _config.ShowTopProcesses = false;
                _config.ShowAudio = false; _config.ShowQuickActions = false;
            }
            else if (tag == "minimal")
            {
                _config.ShowClock = true; _config.ShowSeconds = false; _config.ShowUptime = false;
                _config.ShowFocusTimer = false; _config.ShowWeather = true;
                _config.ShowPeripherals = true;
                _config.ShowCpu = false; _config.ShowRam = false; _config.ShowGpu = false;
                _config.ShowNetwork = false; _config.ShowStorage = false; _config.ShowTopProcesses = false;
                _config.ShowAudio = false; _config.ShowQuickActions = false;
            }

            SyncControlsFromConfig();
            ApplyConfigToUi();
            SaveConfig();
            RefreshPerfTick(true);
            RefreshPeripheralsAsync();
            RefreshWeatherAsync();
        }

        private void BtnRefreshRate_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            int ms;
            if (btn == null || btn.Tag == null || !int.TryParse(btn.Tag.ToString(), out ms)) return;
            _config.RefreshIntervalMs = ms;
            _perfTimer.Interval = TimeSpan.FromMilliseconds(ms);
            HighlightSettingButtons();
            SaveConfig();
        }

        private void BtnPowerPlan_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            int mode;
            if (btn == null || btn.Tag == null || !int.TryParse(btn.Tag.ToString(), out mode)) return;
            SystemTelemetryService.SetPowerPlanMode(mode);
            RefreshPowerPlanHighlight();
        }

        private void BtnCompact_Click(object sender, RoutedEventArgs e)
        {
            SetDisplayMode(_config.DisplayMode == (int)DisplayModeKind.Compact ? DisplayModeKind.Widget : DisplayModeKind.Compact);
        }

        private void BtnLock_Click(object sender, RoutedEventArgs e)
        {
            _config.LockPosition = !_config.LockPosition;
            SyncControlsFromConfig();
            ApplyConfigToUi();
            SaveConfig();
        }

        private void BtnPin_Click(object sender, RoutedEventArgs e)
        {
            _config.AlwaysOnTop = !_config.AlwaysOnTop;
            SyncControlsFromConfig();
            ApplyConfigToUi();
            SaveConfig();
        }

        private void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            PanelSettings.Visibility = PanelSettings.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
            if (PanelSettings.Visibility == Visibility.Visible)
                _editLayoutMode = false;

            ApplyConfigToUi();
            if (PanelSettings.Visibility == Visibility.Collapsed)
            {
                UpdateClockUi();
                RefreshPerfTick(true);
                RefreshAudioUi();
                TrimWorkingSet();
            }
        }

        private void BtnHide_Click(object sender, RoutedEventArgs e)
        {
            _userHidden = true;
            _perfTimer.Stop();
            Hide();
            HideRightBarWing();
        }

        private void BtnColMode_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            int mode;
            if (btn == null || btn.Tag == null || !int.TryParse(btn.Tag.ToString(), out mode))
                return;
            _config.ColumnCountMode = mode;
            HighlightSettingButtons();
            SaveConfig();
            RebuildDashboardLayout();
        }

        private void BtnResetOrder_Click(object sender, RoutedEventArgs e)
        {
            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
            {
                _config.BarModuleOrder = new List<string>(WidgetConfig.DefaultBarModuleOrder);
                _config.BarRightModules = new List<string>(WidgetConfig.DefaultBarRightModules);
                ApplyConfigToUi();
                SaveConfig();
                return;
            }

            _config.ModuleOrder = new List<string>(WidgetConfig.DefaultModuleOrder);
            _config.ModuleColumns.Clear();
            _config.ModuleSizes.Clear();
            _config.ModuleSpans.Clear();
            SaveConfig();
            RebuildDashboardLayout();
            RefreshOrderManagerUi();
        }

        private void SettingToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || _isApplyingConfig) return;

            _config.ShowClock = ChkClock.IsChecked == true;
            _config.ShowSeconds = ChkSeconds.IsChecked == true;
            _config.ShowUptime = ChkUptime.IsChecked == true;
            _config.ShowFocusTimer = ChkFocusTimer.IsChecked == true;
            _config.ShowWeather = ChkWeather.IsChecked == true;
            _config.ShowPeripherals = ChkPeripherals.IsChecked == true;
            _config.HideDisconnectedPeripherals = ChkHideDisconnected.IsChecked == true;
            _config.LowBatteryAlert = ChkLowBatAlert.IsChecked == true;
            _config.ShowCpu = ChkCpu.IsChecked == true;
            _config.ShowRam = ChkRam.IsChecked == true;
            _config.ShowGpu = ChkGpu.IsChecked == true;
            _config.HighGpuTempAlert = ChkHighGpuAlert.IsChecked == true;
            _config.ShowNetwork = ChkNetwork.IsChecked == true;
            _config.NetworkShowBits = ChkNetBits.IsChecked == true;
            _config.ShowNetworkSessionTotal = ChkNetSession.IsChecked == true;
            _config.ShowPing = ChkPing.IsChecked == true;
            _config.ShowStorage = ChkStorage.IsChecked == true;
            _config.ShowTopProcesses = ChkTopProcs.IsChecked == true;
            _config.ShowAudio = ChkAudio.IsChecked == true;
            _config.ShowQuickActions = ChkQuickActions.IsChecked == true;

            _config.BarTransparentBg = ChkBarTransparent.IsChecked == true;

            bool prevHotkey = _config.GlobalHotkeyEnabled;
            _config.GlobalHotkeyEnabled = ChkGlobalHotkey.IsChecked == true;
            _config.HideInFullscreen = ChkHideFullscreen.IsChecked == true;
            _config.ClickThroughMode = ChkClickThrough.IsChecked == true;

            _config.AlwaysOnTop = ChkAlwaysOnTop.IsChecked == true;
            _config.LockPosition = ChkLockPos.IsChecked == true;

            if (prevHotkey != _config.GlobalHotkeyEnabled)
                UpdateGlobalHotkeys();

            ApplyConfigToUi();
            SaveConfig();

            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar) RefreshPerfTick(false);
            if (_config.ShowPeripherals) RefreshPeripheralsAsync();
            if (_config.ShowWeather && (_lastWeather == null || !_lastWeather.IsLoaded)) RefreshWeatherAsync();
        }

        private void SliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded || _isApplyingConfig) return;
            int pct = (int)Math.Round(SliderOpacity.Value);
            _config.Opacity = pct / 100.0;
            TxtOpacityPct.Text = pct + "%";
            ApplyConfigToUi();
            SaveConfig();
        }

        private void BtnTheme_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null || btn.Tag == null) return;
            _config.AccentTheme = btn.Tag.ToString();
            ApplyConfigToUi();
            SaveConfig();

            if (_trayIcon != null)
            {
                var old = _generatedTrayIcon;
                _generatedTrayIcon = CreateVectorTrayIcon(GetAccentColor(_config.AccentTheme));
                _trayIcon.Icon = _generatedTrayIcon;
                if (old != null) old.Dispose();
            }
        }

        private void ChkAutoStart_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || _isApplyingConfig) return;
            AutoStartService.SetEnabled(ChkAutoStart.IsChecked == true);
        }

        private void BtnResetPosition_Click(object sender, RoutedEventArgs e)
        {
            _config.HasSavedPosition = false;
            if (_config.DisplayMode == (int)DisplayModeKind.Compact)
            {
                _config.WindowWidth = 360;
                _config.WindowHeight = 148;
                PositionWidgetWindowSafely();
            }
            else if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
            {
                _config.BarPosition = 1;
                ApplyConfigToUi();
            }
            else
            {
                _config.WindowWidth = 348;
                _config.WindowHeight = 790;
                PositionWidgetWindowSafely();
            }
            _config.WindowLeft = Left;
            _config.WindowTop = Top;
            _config.HasSavedPosition = true;
            SaveConfig();
        }

        private void BtnExitApp_Click(object sender, RoutedEventArgs e)
        {
            ExitApplication();
        }

        private void BtnRefreshPeripherals_Click(object sender, RoutedEventArgs e) { RefreshPeripheralsAsync(); }
        private void BarPeripherals_Click(object sender, MouseButtonEventArgs e) { RefreshPeripheralsAsync(); e.Handled = true; }
        private void BtnRefreshWeather_Click(object sender, RoutedEventArgs e) { RefreshWeatherAsync(); }
        private void BarWeather_Click(object sender, MouseButtonEventArgs e) { RefreshWeatherAsync(); e.Handled = true; }

        private void BarAudio_Click(object sender, MouseButtonEventArgs e)
        {
            bool muted = _audioService.ToggleMute();
            _lastMuted = muted;
            TxtBarAudioIcon.Text = muted ? "\uD83D\uDD07" : "\uD83D\uDD0A";
            e.Handled = true;
        }

        private void BarAudio_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            int cur = _lastVolPct >= 0 ? _lastVolPct : 50;
            int next = Math.Max(0, Math.Min(100, cur + (e.Delta > 0 ? 4 : -4)));
            _audioService.SetVolumePercent(next);
            RefreshAudioUi();
            e.Handled = true;
        }

        private void TxtCitySearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) SearchCities();
        }

        private void BtnSearchCity_Click(object sender, RoutedEventArgs e) { SearchCities(); }

        private void SearchCities()
        {
            string query = TxtCitySearch.Text;
            _weatherService.SearchCitiesAsync(query).ContinueWith(delegate (Task<List<WeatherLocationResult>> t)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (t.IsFaulted || t.Result == null || t.Result.Count == 0)
                    {
                        ListCityResults.Visibility = Visibility.Collapsed;
                        return;
                    }
                    ListCityResults.ItemsSource = t.Result;
                    ListCityResults.Visibility = Visibility.Visible;
                }));
            });
        }

        private void ListCityResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var loc = ListCityResults.SelectedItem as WeatherLocationResult;
            if (loc == null) return;

            _config.WeatherCity = loc.Name;
            _config.WeatherCountry = loc.Country;
            _config.WeatherLat = loc.Latitude;
            _config.WeatherLon = loc.Longitude;
            TxtCitySearch.Text = loc.Name;
            ListCityResults.Visibility = Visibility.Collapsed;
            SaveConfig();
            RefreshWeatherAsync();
        }

        private void BtnFocusToggle_Click(object sender, RoutedEventArgs e)
        {
            _focusRunning = !_focusRunning;
            BtnFocusToggle.Content = _focusRunning ? "\u23F8" : "\u25B6";
        }

        private void BtnFocusReset_Click(object sender, RoutedEventArgs e)
        {
            _focusRunning = false;
            BtnFocusToggle.Content = "\u25B6";
            _focusRemainingSec = _config.FocusMinutes * 60;
            UpdateFocusTimerUi();
        }

        private void BtnFocusMinus_Click(object sender, RoutedEventArgs e)
        {
            _config.FocusMinutes = Math.Max(5, _config.FocusMinutes - 5);
            if (!_focusRunning) _focusRemainingSec = _config.FocusMinutes * 60;
            UpdateFocusTimerUi();
            SaveConfig();
        }

        private void BtnFocusPlus_Click(object sender, RoutedEventArgs e)
        {
            _config.FocusMinutes = Math.Min(120, _config.FocusMinutes + 5);
            if (!_focusRunning) _focusRemainingSec = _config.FocusMinutes * 60;
            UpdateFocusTimerUi();
            SaveConfig();
        }

        private void SliderVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded || _isSyncingVolumeSlider || _audioService == null) return;
            int pct = (int)Math.Round(SliderVolume.Value);
            TxtVolumePct.Text = pct + "%";
            _audioService.SetVolumePercent(pct);
            BtnMute.Content = pct == 0 ? "\uD83D\uDD07" : "\uD83D\uDD0A";
        }

        private void BtnMute_Click(object sender, RoutedEventArgs e)
        {
            bool muted = _audioService.ToggleMute();
            BtnMute.Content = muted ? "\uD83D\uDD07" : "\uD83D\uDD0A";
        }

        private void BtnMediaPrev_Click(object sender, RoutedEventArgs e) { _audioService.MediaPrevious(); }
        private void BtnMediaPlayPause_Click(object sender, RoutedEventArgs e) { _audioService.MediaPlayPause(); }
        private void BtnMediaNext_Click(object sender, RoutedEventArgs e) { _audioService.MediaNext(); }

        private void BtnCaffeine_Click(object sender, RoutedEventArgs e)
        {
            _caffeineActive = !_caffeineActive;
            if (_caffeineActive)
            {
                Win32Native.SetThreadExecutionState(
                    Win32Native.EXECUTION_STATE.ES_CONTINUOUS |
                    Win32Native.EXECUTION_STATE.ES_DISPLAY_REQUIRED |
                    Win32Native.EXECUTION_STATE.ES_SYSTEM_REQUIRED);
                TxtCaffeine.Text = Loc.Get("act_sleep_keep");
                BtnCaffeine.Foreground = (System.Windows.Media.Brush)Application.Current.Resources["AccentBrush"];
            }
            else
            {
                Win32Native.SetThreadExecutionState(Win32Native.EXECUTION_STATE.ES_CONTINUOUS);
                TxtCaffeine.Text = Loc.Get("act_sleep_ok");
                BtnCaffeine.Foreground = BrushLightText;
            }
        }

        private void BtnTaskMgr_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start("taskmgr.exe"); } catch { }
        }

        private void BtnLockPc_Click(object sender, RoutedEventArgs e)
        {
            try { Win32Native.LockWorkStation(); } catch { }
        }

        private void ToggleWidgetVisibility()
        {
            if (IsVisible)
            {
                _userHidden = true;
                _perfTimer.Stop();
                Hide();
                HideRightBarWing();
            }
            else
            {
                ShowWidget();
            }
        }

        private void ShowWidget()
        {
            _userHidden = false;
            _autoHiddenFullscreen = false;
            Show();
            if (!_config.ClickThroughMode &&
                (_config.DisplayMode != (int)DisplayModeKind.TaskbarBar || PanelSettings.Visibility == Visibility.Visible))
                Activate();
            if (_config.DisplayMode == (int)DisplayModeKind.TaskbarBar)
                PositionTaskbarBar();
            _perfTimer.Start();
            UpdateClockUi();
            RefreshPerfTick(true);
        }

        private void SaveConfig()
        {
            _config.Save();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!_isExiting)
            {
                e.Cancel = true;
                _userHidden = true;
                _perfTimer.Stop();
                Hide();
                HideRightBarWing();
                return;
            }
            CleanupOnExit();
        }

        private void ExitApplication()
        {
            _isExiting = true;
            CleanupOnExit();
            Application.Current.Shutdown();
        }

        private void CleanupOnExit()
        {
            _clockTimer.Stop();
            _perfTimer.Stop();
            _peripheralTimer.Stop();
            _weatherTimer.Stop();
            if (_startupTrimTimer != null) _startupTrimTimer.Stop();

            RemoveWinEventHook();

            SyncSplitBarSegments(false);
            if (_rightBarWing != null)
            {
                try { _rightBarWing.Close(); } catch { }
                _rightBarWing = null;
            }

            if (_hotkeyRegistered)
            {
                try
                {
                    var helper = new WindowInteropHelper(this);
                    if (helper.Handle != IntPtr.Zero)
                    {
                        Win32Native.UnregisterHotKey(helper.Handle, HotkeyToggleVisId);
                        Win32Native.UnregisterHotKey(helper.Handle, HotkeyToggleGhostId);
                    }
                }
                catch { }
                _hotkeyRegistered = false;
            }

            if (_caffeineActive)
            {
                Win32Native.SetThreadExecutionState(Win32Native.EXECUTION_STATE.ES_CONTINUOUS);
                _caffeineActive = false;
            }

            if ((_config.DisplayMode == (int)DisplayModeKind.Widget || _config.DisplayMode == (int)DisplayModeKind.Compact) &&
                PanelSettings.Visibility != Visibility.Visible)
            {
                _config.WindowWidth = Width;
                _config.WindowHeight = Height;
            }
            SaveConfig();
            _gpuService.Dispose();
            _sysService.Dispose();
            _audioService.Dispose();

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_trayMenu != null)
            {
                _trayMenu.Dispose();
                _trayMenu = null;
            }
            if (_generatedTrayIcon != null)
            {
                _generatedTrayIcon.Dispose();
                _generatedTrayIcon = null;
            }
        }

        private static string FormatUptime(TimeSpan ts)
        {
            if (ts.TotalDays >= 1.0)
                return Loc.Format("up_days_fmt", (int)ts.TotalDays, ts.Hours);
            if (ts.TotalHours >= 1.0)
                return Loc.Format("up_hours_fmt", (int)ts.TotalHours, ts.Minutes);
            return Loc.Format("up_mins_fmt", Math.Max(1, (int)ts.TotalMinutes));
        }

        private static string FormatRate(double bytesPerSec, bool inBits)
        {
            if (inBits)
            {
                double bitsPerSec = bytesPerSec * 8.0;
                if (bitsPerSec >= 1000000.0)
                    return string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", bitsPerSec / 1000000.0, Loc.Get("unit_mbps"));
                return string.Format(CultureInfo.InvariantCulture, "{0:0} {1}", bitsPerSec / 1000.0, Loc.Get("unit_kbps"));
            }
            if (bytesPerSec >= 1024.0 * 1024.0)
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", bytesPerSec / (1024.0 * 1024.0), Loc.Get("unit_mbs"));
            return string.Format(CultureInfo.InvariantCulture, "{0:0} {1}", bytesPerSec / 1024.0, Loc.Get("unit_kbs"));
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00} {1}", bytes / (1024.0 * 1024.0 * 1024.0), Loc.Get("unit_gb"));
            if (bytes >= 1024L * 1024L)
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", bytes / (1024.0 * 1024.0), Loc.Get("unit_mb"));
            return string.Format(CultureInfo.InvariantCulture, "{0:0} {1}", bytes / 1024.0, Loc.Get("unit_kb"));
        }

        private static string ShortenCpuName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return Loc.Get("cpu_default");
            return name
                .Replace("(R)", "")
                .Replace("(TM)", "")
                .Replace("8-Core Processor", "")
                .Replace("12-Core Processor", "")
                .Replace("16-Core Processor", "")
                .Replace("6-Core Processor", "")
                .Replace("Processor", "")
                .Trim()
                .ToUpperInvariant();
        }

        private static string ShortenGpuName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return Loc.Get("gpu_header");
            return name.Replace("(TM)", "").Trim().ToUpperInvariant();
        }

        private static string GetPeripheralGlyph(PeripheralKind kind)
        {
            switch (kind)
            {
                case PeripheralKind.Mouse: return "\uD83D\uDDB1";
                case PeripheralKind.Keyboard: return "\u2328";
                case PeripheralKind.Headset: return "\uD83C\uDFA7";
                case PeripheralKind.Controller: return "\uD83C\uDFAE";
                case PeripheralKind.SystemBattery: return "\uD83D\uDD0B";
                default: return "\uD83D\uDCF6";
            }
        }

        private static System.Windows.Media.Brush GetBatteryBrush(int pct, bool charging)
        {
            return GetBatteryBrush(pct, charging, false);
        }

        private static System.Windows.Media.Brush GetBatteryBrush(int pct, bool charging, bool darkOnLight)
        {
            if (charging) return darkOnLight ? BrushDarkCyan : BrushCyan;
            if (pct <= 15) return darkOnLight ? BrushDarkRed : BrushRed;
            if (pct <= 35) return darkOnLight ? BrushDarkAmber : BrushAmber;
            return darkOnLight ? BrushDarkEmerald : BrushEmerald;
        }

        private static System.Windows.Media.Brush GetThresholdBrush(double value, double warn, double crit)
        {
            return GetThresholdBrush(value, warn, crit, false);
        }

        private static System.Windows.Media.Brush GetThresholdBrush(double value, double warn, double crit, bool darkOnLight)
        {
            if (value >= crit) return darkOnLight ? BrushDarkRed : BrushRed;
            if (value >= warn) return darkOnLight ? BrushDarkAmber : BrushAmber;
            return darkOnLight ? BrushDarkEmerald : BrushEmerald;
        }

        private sealed class PeripheralViewItem : INotifyPropertyChanged
        {
            private string _icon = "";
            private string _name = "";
            private string _note = "";
            private int _percentage;
            private string _pctLabel = "";
            private string _barPctLabel = "";
            private System.Windows.Media.Brush _pctBrush = BrushMuted;
            private System.Windows.Media.Brush _barBrush = BrushBarGrey;
            private System.Windows.Media.Brush _barPctBrush = BrushMuted;

            public event PropertyChangedEventHandler PropertyChanged;

            public string Icon { get { return _icon; } }
            public string Name { get { return _name; } }
            public string Note { get { return _note; } }
            public int Percentage { get { return _percentage; } }
            public string PctLabel { get { return _pctLabel; } }
            public string BarPctLabel { get { return _barPctLabel; } }
            public System.Windows.Media.Brush PctBrush { get { return _pctBrush; } }
            public System.Windows.Media.Brush BarBrush { get { return _barBrush; } }
            public System.Windows.Media.Brush BarPctBrush { get { return _barPctBrush; } }

            public void Update(string icon, string name, string note, int pct, string pctLabel, string barPctLabel, System.Windows.Media.Brush pctBrush, System.Windows.Media.Brush barBrush, System.Windows.Media.Brush barPctBrush)
            {
                bool changed = _icon != icon || _name != name || _note != note || _percentage != pct ||
                               _pctLabel != pctLabel || _barPctLabel != barPctLabel || !ReferenceEquals(_pctBrush, pctBrush) ||
                               !ReferenceEquals(_barBrush, barBrush) || !ReferenceEquals(_barPctBrush, barPctBrush);
                if (!changed) return;

                _icon = icon; _name = name; _note = note; _percentage = pct;
                _pctLabel = pctLabel; _barPctLabel = barPctLabel; _pctBrush = pctBrush; _barBrush = barBrush; _barPctBrush = barPctBrush;

                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(null));
            }
        }

        private sealed class DriveViewItem : INotifyPropertyChanged
        {
            private string _label = "";
            private string _freeText = "";
            private double _usedPercent;
            private System.Windows.Media.Brush _barBrush = BrushEmerald;

            public event PropertyChangedEventHandler PropertyChanged;

            public string Label { get { return _label; } }
            public string FreeText { get { return _freeText; } }
            public double UsedPercent { get { return _usedPercent; } }
            public System.Windows.Media.Brush BarBrush { get { return _barBrush; } }

            public void Update(string label, string freeText, double usedPercent, System.Windows.Media.Brush barBrush)
            {
                if (_label == label && _freeText == freeText && Math.Abs(_usedPercent - usedPercent) < 0.1 && ReferenceEquals(_barBrush, barBrush))
                    return;

                _label = label; _freeText = freeText; _usedPercent = usedPercent; _barBrush = barBrush;
                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(null));
            }
        }

        private sealed class TopProcViewItem : INotifyPropertyChanged
        {
            private string _name = "";
            private string _statsText = "";

            public event PropertyChangedEventHandler PropertyChanged;

            public string Name { get { return _name; } }
            public string StatsText { get { return _statsText; } }

            public void Update(string name, string statsText)
            {
                if (_name == name && _statsText == statsText) return;
                _name = name; _statsText = statsText;
                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(null));
            }
        }
    }
}
