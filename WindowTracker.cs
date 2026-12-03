using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static ChristmasSnow.Win32Interop;

namespace ChristmasSnow;

public sealed class TrackedWindow
{
    public IntPtr Handle { get; init; }
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public int MaxAllowedSnow { get; set; }

    // Cached border inset between GetWindowRect and DWMWA_EXTENDED_FRAME_BOUNDS
    public int InsetLeft { get; init; }
    public int InsetTop { get; init; }
    public int InsetRight { get; init; }
    public int InsetBottom { get; init; }
    public int MonitorTop { get; init; }

    public List<(int StartX, int EndX)> VisibleTopSegments { get; } = new();
}

public sealed class WindowSnapshot
{
    public List<TrackedWindow> Windows { get; } = new();
    public HashSet<IntPtr> FullscreenMonitors { get; } = new();
}

public sealed class WindowTracker
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "DV2ControlHost",
        "ForegroundStaging",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Xaml_WindowedPopupClass",
        "#32768",
        "tooltips_class32",
        "SysShadow",
        "TaskListThumbnailWnd",
        "MultitaskingViewFrame",
        "EdgeUiInputTopWndClass",
        "EdgeUiInputWndClass"
    };

    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly StringBuilder _classBuffer = new(128);
    private WindowSnapshot _lastSnapshot = new();
    private readonly List<RECT> _cachedOccludersAbove = new(32);
    private long _lastFullScanTicks;
    private static readonly long FullScanIntervalTicks = Stopwatch.Frequency / 10; // 10 Hz full EnumWindows

    public WindowSnapshot Capture()
    {
        long now = Stopwatch.GetTimestamp();
        if (now - _lastFullScanTicks < FullScanIntervalTicks && _lastSnapshot.Windows.Count > 0)
        {
            return FastRefresh(_lastSnapshot);
        }

        _lastFullScanTicks = now;
        _lastSnapshot = FullScan();
        return _lastSnapshot;
    }

    private WindowSnapshot FastRefresh(WindowSnapshot prev)
    {
        // Fast path: check only tracked windows with lightweight User32 calls (zero DWM IPC)
        for (int i = prev.Windows.Count - 1; i >= 0; i--)
        {
            var w = prev.Windows[i];
            if (!IsWindow(w.Handle) || !IsWindowVisible(w.Handle) || IsIconic(w.Handle) || IsZoomed(w.Handle))
            {
                prev.Windows.RemoveAt(i);
                continue;
            }

            if (GetWindowRect(w.Handle, out var raw))
            {
                int l = raw.Left + w.InsetLeft;
                int t = raw.Top + w.InsetTop;
                int r = raw.Right - w.InsetRight;
                int b = raw.Bottom - w.InsetBottom;
                if (t <= w.MonitorTop + 4 || r - l < 100 || b - t < 50)
                {
                    prev.Windows.RemoveAt(i);
                    continue;
                }

                if (l != w.Left || t != w.Top || r != w.Right || b != w.Bottom)
                {
                    w.Left = l;
                    w.Top = t;
                    w.Right = r;
                    w.Bottom = b;
                    w.MaxAllowedSnow = Math.Max(0, t - w.MonitorTop);
                    // Recompute visible segments conservatively against itself if resized
                    if (w.VisibleTopSegments.Count == 1 && w.VisibleTopSegments[0].StartX <= l + 2 && w.VisibleTopSegments[0].EndX >= r - 2)
                    {
                        w.VisibleTopSegments[0] = (l, r);
                    }
                    else
                    {
                        // Clamp existing visible intervals to new bounds
                        for (int s = w.VisibleTopSegments.Count - 1; s >= 0; s--)
                        {
                            var seg = w.VisibleTopSegments[s];
                            int ns = Math.Max(seg.StartX, l);
                            int ne = Math.Min(seg.EndX, r);
                            if (ne - ns < 4) w.VisibleTopSegments.RemoveAt(s);
                            else w.VisibleTopSegments[s] = (ns, ne);
                        }
                    }
                }
            }
        }
        return prev;
    }

    private WindowSnapshot FullScan()
    {
        var snapshot = new WindowSnapshot();
        _cachedOccludersAbove.Clear();

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == _ownPid)
                return true;

            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            bool isToolWindow = (exStyle & WS_EX_TOOLWINDOW) != 0;
            bool isAppWindow = (exStyle & WS_EX_APPWINDOW) != 0;
            if (isToolWindow && !isAppWindow)
                return true;

            if ((exStyle & WS_EX_LAYERED) != 0)
            {
                if ((exStyle & WS_EX_TRANSPARENT) != 0)
                    return true;

                if (GetLayeredWindowAttributes(hwnd, out uint _, out byte alpha, out uint flags) &&
                    (flags & LWA_ALPHA) != 0 && alpha < 20)
                {
                    return true;
                }
            }

            // Fast rect check BEFORE DWM IPC
            if (!GetWindowRect(hwnd, out var rawRect))
                return true;

            if (rawRect.Width < 100 || rawRect.Height < 50 || rawRect.Right <= -30000 || rawRect.Bottom <= -30000)
                return true;

            _classBuffer.Clear();
            if (GetClassName(hwnd, _classBuffer, _classBuffer.Capacity) > 0)
            {
                string cls = _classBuffer.ToString();
                if (IgnoredClasses.Contains(cls))
                    return true;
            }

            // Skip cloaked UWP/virtual-desktop windows
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            RECT rect;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) != 0)
                rect = rawRect;

            if (rect.Width < 100 || rect.Height < 50)
                return true;

            IntPtr hMon = MonitorFromRect(ref rect, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(hMon, ref mi))
                return true;

            // Check true fullscreen (covers entire physical monitor)
            bool isFullscreen =
                rect.Left <= mi.rcMonitor.Left + 2 &&
                rect.Top <= mi.rcMonitor.Top + 2 &&
                rect.Right >= mi.rcMonitor.Right - 2 &&
                rect.Bottom >= mi.rcMonitor.Bottom - 2;

            if (isFullscreen)
            {
                snapshot.FullscreenMonitors.Add(hMon);
                _cachedOccludersAbove.Add(rect);
                return true;
            }

            // Check maximized or flush-at-top windows (no room above top edge)
            bool isMaximized = IsZoomed(hwnd) ||
                (rect.Left <= mi.rcWork.Left + 6 &&
                 rect.Top <= mi.rcWork.Top + 6 &&
                 rect.Right >= mi.rcWork.Right - 6 &&
                 rect.Bottom >= mi.rcWork.Bottom - 6);

            if (isMaximized || rect.Top <= mi.rcMonitor.Top + 4)
            {
                _cachedOccludersAbove.Add(rect);
                return true;
            }

            // Compute unoccluded top-edge + snow-crest segments against higher-Z windows
            var visibleSegments = ComputeVisibleSegments(rect.Left, rect.Right, rect.Top, _cachedOccludersAbove);
            int availableAbove = Math.Max(0, rect.Top - mi.rcMonitor.Top);
            var tracked = new TrackedWindow
            {
                Handle = hwnd,
                Left = rect.Left,
                Top = rect.Top,
                Right = rect.Right,
                Bottom = rect.Bottom,
                MaxAllowedSnow = availableAbove,
                InsetLeft = rect.Left - rawRect.Left,
                InsetTop = rect.Top - rawRect.Top,
                InsetRight = rawRect.Right - rect.Right,
                InsetBottom = rawRect.Bottom - rect.Bottom,
                MonitorTop = mi.rcMonitor.Top
            };
            tracked.VisibleTopSegments.AddRange(visibleSegments);

            snapshot.Windows.Add(tracked);
            _cachedOccludersAbove.Add(rect);
            return true;
        }, IntPtr.Zero);

        return snapshot;
    }

    private static List<(int StartX, int EndX)> ComputeVisibleSegments(
        int left, int right, int topY, List<RECT> occluders)
    {
        var intervals = new List<(int Start, int End)> { (left, right) };

        foreach (var occ in occluders)
        {
            // Occluder covers the top border or snow crest above topY
            if (occ.Top > topY + 3 || occ.Bottom < topY - 36)
                continue;
            if (occ.Right <= left || occ.Left >= right)
                continue;

            for (int i = intervals.Count - 1; i >= 0; i--)
            {
                var (s, e) = intervals[i];
                if (occ.Right <= s || occ.Left >= e)
                    continue;

                intervals.RemoveAt(i);
                if (occ.Left > s)
                    intervals.Insert(i, (s, occ.Left));
                if (occ.Right < e)
                    intervals.Insert(occ.Left > s ? i + 1 : i, (occ.Right, e));
            }

            if (intervals.Count == 0)
                break;
        }

        return intervals;
    }
}
