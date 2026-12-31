using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PulseDesk.Services;

namespace PulseDesk
{
    internal sealed class TaskbarWingWindow : Window
    {
        public readonly Border ShadowRing;
        public readonly Border RootShell;
        public readonly Border RootContentHost;
        public readonly StackPanel WingHostPanel;

        public TaskbarWingWindow()
        {
            Title = "PulseDeskWing";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.Width;
            MinWidth = 40;
            MinHeight = 34;
            Topmost = true;

            WingHostPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Background = System.Windows.Media.Brushes.Transparent
            };

            RootContentHost = new Border
            {
                Padding = new Thickness(6, 1, 6, 1),
                Child = WingHostPanel
            };

            RootShell = new Border
            {
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(48, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Child = RootContentHost
            };

            ShadowRing = new Border
            {
                Child = RootShell
            };

            Content = ShadowRing;
        }

        public void ApplyWin32Flags(bool clickThrough)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                int ex = Win32Native.GetWindowLong(hwnd, Win32Native.GWL_EXSTYLE);
                ex |= Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_NOACTIVATE;
                if (clickThrough)
                    ex |= Win32Native.WS_EX_TRANSPARENT;
                else
                    ex &= ~Win32Native.WS_EX_TRANSPARENT;

                Win32Native.SetWindowLong(hwnd, Win32Native.GWL_EXSTYLE, ex);
            }
            catch { }
        }
    }
}
