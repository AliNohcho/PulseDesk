using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;

namespace PulseDesk.Services
{
    internal struct TaskbarSafeZones
    {
        public bool IsValid;
        public IntPtr TrayHwnd;
        public int TrayLeft;
        public int TrayTop;
        public int TrayRight;
        public int TrayBottom;

        // Safe horizontal bounds in physical screen pixels for Left wing / Left dock
        public int LeftStartPx;
        public int LeftEndPx;

        // Safe horizontal bounds in physical screen pixels for Right wing / Right dock
        public int RightStartPx;
        public int RightEndPx;

        public bool DiffersFrom(TaskbarSafeZones other)
        {
            if (IsValid != other.IsValid || TrayHwnd != other.TrayHwnd) return true;
            return Math.Abs(TrayLeft - other.TrayLeft) >= 2 ||
                   Math.Abs(TrayTop - other.TrayTop) >= 2 ||
                   Math.Abs(TrayRight - other.TrayRight) >= 2 ||
                   Math.Abs(TrayBottom - other.TrayBottom) >= 2 ||
                   Math.Abs(LeftStartPx - other.LeftStartPx) >= 2 ||
                   Math.Abs(LeftEndPx - other.LeftEndPx) >= 2 ||
                   Math.Abs(RightStartPx - other.RightStartPx) >= 2 ||
                   Math.Abs(RightEndPx - other.RightEndPx) >= 2;
        }
    }

    // Queries exact Windows 11 taskbar button & system-tray/clock/notification rects via cached UIA off the UI thread.
    internal static class TaskbarLayoutProbe
    {
        private static readonly PropertyCondition ButtonCondition =
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);

        private static readonly CacheRequest ButtonCache = CreateCacheRequest();

        private static CacheRequest CreateCacheRequest()
        {
            var cr = new CacheRequest();
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.Add(AutomationElement.ClassNameProperty);
            cr.Add(AutomationElement.AutomationIdProperty);
            return cr;
        }

        public static TaskbarSafeZones Probe(IntPtr trayHwnd, string trayClass)
        {
            var z = new TaskbarSafeZones { TrayHwnd = trayHwnd };
            if (trayHwnd == IntPtr.Zero || !Win32Native.IsWindowVisible(trayHwnd))
                return z;

            Win32Native.RECT trayRc;
            if (!Win32Native.GetWindowRect(trayHwnd, out trayRc) ||
                trayRc.right <= trayRc.left || trayRc.bottom <= trayRc.top)
                return z;

            z.IsValid = true;
            z.TrayLeft = trayRc.left;
            z.TrayTop = trayRc.top;
            z.TrayRight = trayRc.right;
            z.TrayBottom = trayRc.bottom;

            bool isSecondary = string.Equals(trayClass, "Shell_SecondaryTrayWnd", StringComparison.Ordinal);
            int trayMinLeft = isSecondary ? (trayRc.right - 108) : (trayRc.right - 220);

            // Fast Win32 check for primary notification area (covers chevron, privacy icons, wifi, audio, clock, bell)
            if (!isSecondary)
            {
                IntPtr notifyHwnd = Win32Native.FindWindowEx(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
                Win32Native.RECT notifyRc;
                if (notifyHwnd != IntPtr.Zero && Win32Native.GetWindowRect(notifyHwnd, out notifyRc) &&
                    notifyRc.right > notifyRc.left && notifyRc.left > trayRc.left)
                {
                    trayMinLeft = notifyRc.left;
                }
            }

            int exactTrayMin = int.MaxValue;
            var appIntervals = new List<KeyValuePair<int, int>>(16);

            try
            {
                var root = AutomationElement.FromHandle(trayHwnd);
                if (root != null)
                {
                    AutomationElementCollection buttons;
                    using (ButtonCache.Activate())
                    {
                        buttons = root.FindAll(TreeScope.Descendants, ButtonCondition);
                    }

                    if (buttons != null)
                    {
                        for (int i = 0; i < buttons.Count; i++)
                        {
                            AutomationElement btn = buttons[i];
                            Rect rc;
                            string cls;
                            string aid;
                            try
                            {
                                rc = btn.Cached.BoundingRectangle;
                                cls = btn.Cached.ClassName ?? "";
                                aid = btn.Cached.AutomationId ?? "";
                            }
                            catch
                            {
                                continue;
                            }

                            if (rc.IsEmpty || rc.Width <= 0 || rc.Height <= 0)
                                continue;

                            int bLeft = (int)Math.Floor(rc.Left);
                            int bRight = (int)Math.Ceiling(rc.Right);
                            if (bRight <= trayRc.left || bLeft >= trayRc.right)
                                continue;

                            bool isSystemTrayItem =
                                cls.StartsWith("SystemTray.", StringComparison.Ordinal) ||
                                string.Equals(aid, "SystemTrayIcon", StringComparison.Ordinal);

                            if (isSystemTrayItem)
                            {
                                // Only count buttons on the right side of the taskbar (guards against unexpected left-side items)
                                if (bLeft > (trayRc.left + (trayRc.right - trayRc.left) / 2))
                                {
                                    if (bLeft < exactTrayMin)
                                        exactTrayMin = bLeft;
                                }
                            }
                            else
                            {
                                appIntervals.Add(new KeyValuePair<int, int>(bLeft, bRight));
                            }
                        }
                    }
                }
            }
            catch
            {
                // Fall back gracefully to Win32 bounds if Explorer is restarting or busy
            }

            if (exactTrayMin < int.MaxValue)
                trayMinLeft = isSecondary ? exactTrayMin : Math.Min(trayMinLeft, exactTrayMin);

            // Keep safe margins so PulseDesk never visually touches system icons, clock, date, or notification bell
            const int edgePad = 3;
            const int iconGap = 5;

            int leftEdge = trayRc.left + edgePad;
            int rightEdge = Math.Max(leftEdge + 40, trayMinLeft - iconGap);

            if (appIntervals.Count == 0)
            {
                z.LeftStartPx = leftEdge;
                z.LeftEndPx = rightEdge;
                z.RightStartPx = leftEdge;
                z.RightEndPx = rightEdge;
                return z;
            }

            appIntervals.Sort(delegate (KeyValuePair<int, int> a, KeyValuePair<int, int> b)
            {
                return a.Key.CompareTo(b.Key);
            });

            // Merge overlapping/adjacent button spans (with small tolerance) into contiguous occupied islands
            var merged = new List<KeyValuePair<int, int>>(4);
            int curL = appIntervals[0].Key;
            int curR = appIntervals[0].Value;
            for (int i = 1; i < appIntervals.Count; i++)
            {
                if (appIntervals[i].Key <= curR + 12)
                {
                    if (appIntervals[i].Value > curR)
                        curR = appIntervals[i].Value;
                }
                else
                {
                    merged.Add(new KeyValuePair<int, int>(curL, curR));
                    curL = appIntervals[i].Key;
                    curR = appIntervals[i].Value;
                }
            }
            merged.Add(new KeyValuePair<int, int>(curL, curR));

            // Left safe span: from left edge up to the first taskbar icon block (handles Widgets button at far left if present)
            int firstLeft = leftEdge;
            int firstRight = rightEdge;
            if (merged[0].Key <= leftEdge + 24 && merged[0].Value < rightEdge - 60)
            {
                // Left-pinned button (e.g. Widgets or left-aligned taskbar): start immediately after that block
                firstLeft = merged[0].Value + iconGap;
                firstRight = merged.Count > 1 ? Math.Min(rightEdge, merged[1].Key - iconGap) : rightEdge;
            }
            else
            {
                firstRight = Math.Min(rightEdge, merged[0].Key - iconGap);
            }

            // Right safe span: strictly between the last taskbar app icon block and the clock/notification tray
            var lastBlock = merged[merged.Count - 1];
            int rStart = Math.Max(leftEdge, lastBlock.Value + iconGap);
            int rEnd = rightEdge;

            // If a left-aligned taskbar leaves almost no space on the left, point Left span to the main free space gracefully
            if (firstRight - firstLeft < 36 && rEnd - rStart >= 80)
            {
                z.LeftStartPx = firstLeft;
                z.LeftEndPx = Math.Max(firstLeft, firstRight);
            }
            else
            {
                z.LeftStartPx = firstLeft;
                z.LeftEndPx = Math.Max(firstLeft + 36, firstRight);
            }

            z.RightStartPx = Math.Min(rStart, rEnd);
            z.RightEndPx = rEnd;
            return z;
        }
    }
}
