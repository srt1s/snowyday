using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ChristmasSnow;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "ChristmasSnow_SingleInstance_Mutex_v1", out bool createdNew);
        if (!createdNew)
        {
            string msg = AppConfig.IsTurkish
                ? "Christmas Snow zaten arka planda çalışıyor! Sağ alttaki sistem tepsisinden ayarlara ulaşabilirsiniz."
                : "Christmas Snow is already running! Check the system tray icon in the bottom-right corner.";
            MessageBox.Show(msg, "Christmas Snow", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        bool enableLog = args.Any(a => a.Equals("--log", StringComparison.OrdinalIgnoreCase));

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => { if (enableLog) LogError(e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (enableLog && e.ExceptionObject is Exception ex) LogError(ex);
        };

        using var host = new ChristmasSnowApplicationContext();
        Application.Run(host);
    }

    private static void LogError(Exception ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChristmasSnow");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"), $"[{DateTime.Now:O}] {ex}\n\n");
        }
        catch
        {
        }
    }
}

internal sealed class ChristmasSnowApplicationContext : ApplicationContext
{
    private readonly AppConfig _config;
    private readonly SnowSimulation _simulation;
    private readonly List<MonitorOverlayForm> _overlays = new();
    private readonly NotifyIcon _trayIcon;
    private readonly Icon _appIcon;
    private readonly SynchronizationContext _uiContext;
    private readonly CancellationTokenSource _cts = new();

    private SettingsForm? _settingsForm;
    private ToolStripMenuItem _pauseMenuItem = null!;
    private ToolStripMenuItem _windowStackItem = null!;
    private ToolStripMenuItem _fullscreenHideItem = null!;
    private int _framePending;
    private long _lastTicks;

    private static bool Tr => AppConfig.IsTurkish;

    public ChristmasSnowApplicationContext()
    {
        _config = AppConfig.Load();
        _simulation = new SnowSimulation(_config);
        _appIcon = CreateFestiveTrayIcon();

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = Tr ? "Christmas Snow — Canlı Yılbaşı Kar Yağışı" : "Christmas Snow — Live Desktop Snowfall",
            Visible = true,
            ContextMenuStrip = BuildTrayMenu()
        };
        _trayIcon.DoubleClick += (_, _) => OpenSettings();

        CreateOverlays();
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _lastTicks = Stopwatch.GetTimestamp();
        var renderThread = new Thread(RenderLoopThread)
        {
            IsBackground = true,
            Name = "ChristmasSnow_VSyncTimer",
            Priority = ThreadPriority.AboveNormal
        };
        renderThread.Start();
    }

    private void CreateOverlays()
    {
        foreach (var ov in _overlays)
        {
            ov.Close();
            ov.Dispose();
        }
        _overlays.Clear();

        foreach (var mon in _simulation.Monitors)
        {
            var ov = new MonitorOverlayForm(mon, _simulation, _config);
            ov.Show();
            _overlays.Add(ov);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _uiContext.Post(_ =>
        {
            _simulation.RebuildMonitors();
            CreateOverlays();
        }, null);
    }

    private void RenderLoopThread()
    {
        // Sync directly with DWM's VSync composition beat (60Hz / 120Hz / 144Hz native)
        // with high-res waitable timer fallback when DwmFlush is unavailable or sleeping
        IntPtr hTimer = Win32Interop.CreateWaitableTimerEx(
            IntPtr.Zero, null,
            Win32Interop.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            Win32Interop.TIMER_ALL_ACCESS);

        long minFrameTicks = Stopwatch.Frequency / 165;
        long fallbackTicks = Stopwatch.Frequency / 60;
        long lastWake = Stopwatch.GetTimestamp();

        try
        {
            while (!_cts.IsCancellationRequested)
            {
                int hr = Win32Interop.DwmFlush();
                long now = Stopwatch.GetTimestamp();

                if (hr != 0 || (now - lastWake) < minFrameTicks)
                {
                    long waitTicks = fallbackTicks - (now - lastWake);
                    if (waitTicks > 0)
                    {
                        if (hTimer != IntPtr.Zero)
                        {
                            long dueTime100Ns = -(waitTicks * 10_000_000L / Stopwatch.Frequency);
                            if (dueTime100Ns < -1000)
                            {
                                Win32Interop.SetWaitableTimer(hTimer, ref dueTime100Ns, 0, IntPtr.Zero, IntPtr.Zero, false);
                                Win32Interop.WaitForSingleObject(hTimer, 30);
                            }
                        }
                        else
                        {
                            Thread.Sleep(Math.Clamp((int)(waitTicks * 1000 / Stopwatch.Frequency), 1, 16));
                        }
                    }
                    now = Stopwatch.GetTimestamp();
                }

                lastWake = now;
                if (_cts.IsCancellationRequested) break;

                if (Interlocked.CompareExchange(ref _framePending, 1, 0) == 0)
                {
                    _uiContext.Post(_ =>
                    {
                        try
                        {
                            StepAndRender();
                        }
                        finally
                        {
                            Volatile.Write(ref _framePending, 0);
                        }
                    }, null);
                }
            }
        }
        finally
        {
            if (hTimer != IntPtr.Zero)
                Win32Interop.CloseHandle(hTimer);
        }
    }

    private void StepAndRender()
    {
        long now = Stopwatch.GetTimestamp();
        float dt = (float)(now - _lastTicks) / Stopwatch.Frequency;
        _lastTicks = now;

        _simulation.Update(dt);

        foreach (var ov in _overlays)
        {
            if (!ov.IsDisposed)
                ov.RenderFrame();
        }
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();

        var settingsItem = new ToolStripMenuItem(Tr ? "⚙  Ayarlar..." : "⚙  Settings...")
        {
            Font = new Font("Segoe UI Semibold", 9.5f)
        };
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);

        _pauseMenuItem = new ToolStripMenuItem(GetPauseLabel());
        _pauseMenuItem.Click += (_, _) =>
        {
            _config.IsPaused = !_config.IsPaused;
            _config.Save();
            _pauseMenuItem.Text = GetPauseLabel();
        };
        menu.Items.Add(_pauseMenuItem);

        var clearItem = new ToolStripMenuItem(Tr ? "🧹  Biriken Karları Temizle" : "🧹  Clear Accumulated Snow");
        clearItem.Click += (_, _) => _simulation.ClearAllSnow();
        menu.Items.Add(clearItem);

        menu.Items.Add(new ToolStripSeparator());

        var densityMenu = new ToolStripMenuItem(Tr ? "❄  Kar Yoğunluğu" : "❄  Snow Density");
        densityMenu.DropDownItems.Add(Tr ? "Hafif" : "Light", null, (_, _) => SetDensity(120, 0.85f, 0.7f));
        densityMenu.DropDownItems.Add(Tr ? "Orta (Varsayılan)" : "Medium (Default)", null, (_, _) => SetDensity(220, 1.0f, 1.0f));
        densityMenu.DropDownItems.Add(Tr ? "Yoğun" : "Heavy", null, (_, _) => SetDensity(360, 1.2f, 1.3f));
        densityMenu.DropDownItems.Add(Tr ? "Tipi / Fırtına" : "Blizzard", null, (_, _) => SetDensity(480, 1.45f, 1.9f));
        menu.Items.Add(densityMenu);

        var lightsMenu = new ToolStripMenuItem(Tr ? "✨  Yılbaşı Işıkları" : "✨  Christmas Lights");
        lightsMenu.DropDownItems.Add(Tr ? "Klasik Yılbaşı" : "Classic Festive", null, (_, _) => SetLights(LightTheme.ClassicFestive));
        lightsMenu.DropDownItems.Add(Tr ? "Sıcak Altın" : "Warm Gold", null, (_, _) => SetLights(LightTheme.WarmGold));
        lightsMenu.DropDownItems.Add(Tr ? "Buz Mavisi" : "Frosty Ice", null, (_, _) => SetLights(LightTheme.FrostyIce));
        lightsMenu.DropDownItems.Add(Tr ? "Kapalı" : "Off", null, (_, _) => SetLights(LightTheme.Off));
        menu.Items.Add(lightsMenu);

        _windowStackItem = new ToolStripMenuItem(Tr ? "🪟  Pencere Üstü Kar" : "🪟  Window Top Snow")
        {
            Checked = _config.StackOnWindows,
            CheckOnClick = true
        };
        _windowStackItem.CheckedChanged += (_, _) =>
        {
            _config.StackOnWindows = _windowStackItem.Checked;
            _config.Save();
            _settingsForm?.LoadValues();
        };
        menu.Items.Add(_windowStackItem);

        _fullscreenHideItem = new ToolStripMenuItem(Tr ? "🎮  Tam Ekranda Gizle" : "🎮  Hide in Fullscreen")
        {
            Checked = _config.HideInFullscreen,
            CheckOnClick = true
        };
        _fullscreenHideItem.CheckedChanged += (_, _) =>
        {
            _config.HideInFullscreen = _fullscreenHideItem.Checked;
            _config.Save();
            _settingsForm?.LoadValues();
        };
        menu.Items.Add(_fullscreenHideItem);

        menu.Items.Add(new ToolStripSeparator());

        var cleanExitItem = new ToolStripMenuItem(Tr ? "🗑  İzleri Temizle ve Çık" : "🗑  Clean Traces & Exit");
        cleanExitItem.Click += (_, _) =>
        {
            AppConfig.CleanAllTraces();
            ExitThread();
        };
        menu.Items.Add(cleanExitItem);

        var exitItem = new ToolStripMenuItem(Tr ? "✖  Çıkış" : "✖  Exit");
        exitItem.Click += (_, _) => ExitThread();
        menu.Items.Add(exitItem);

        return menu;
    }

    private string GetPauseLabel() => _config.IsPaused
        ? (Tr ? "▶  Kar Yağışını Başlat" : "▶  Resume Snow")
        : (Tr ? "⏸  Duraklat" : "⏸  Pause");

    private void SetDensity(int flakes, float speed, float wind)
    {
        _config.FlakeCount = flakes;
        _config.SnowSpeed = speed;
        _config.WindStrength = wind;
        _config.Save();
        _settingsForm?.LoadValues();
    }

    private void SetLights(LightTheme theme)
    {
        _config.LightsTheme = theme;
        _config.Save();
        _settingsForm?.LoadValues();
    }

    private void OpenSettings()
    {
        if (_settingsForm is null || _settingsForm.IsDisposed)
        {
            _settingsForm = new SettingsForm(_config, () => _simulation.ClearAllSnow(), SyncTrayChecks);
            _settingsForm.Icon = _appIcon;
        }
        _settingsForm.LoadValues();
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void SyncTrayChecks()
    {
        _windowStackItem.Checked = _config.StackOnWindows;
        _fullscreenHideItem.Checked = _config.HideInFullscreen;
    }

    private static Icon CreateFestiveTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(Color.FromArgb(20, 32, 56));
        g.FillEllipse(bgBrush, 1, 1, 30, 30);

        using var treeBrush = new SolidBrush(Color.FromArgb(42, 168, 98));
        g.FillPolygon(treeBrush, new[] { new PointF(16, 6), new PointF(8, 17), new PointF(24, 17) });
        g.FillPolygon(treeBrush, new[] { new PointF(16, 12), new PointF(6, 24), new PointF(26, 24) });

        using var trunkBrush = new SolidBrush(Color.FromArgb(130, 82, 46));
        g.FillRectangle(trunkBrush, 14, 24, 4, 4);

        using var starBrush = new SolidBrush(Color.FromArgb(255, 215, 70));
        g.FillEllipse(starBrush, 13.5f, 3.5f, 5f, 5f);

        using var redBrush = new SolidBrush(Color.FromArgb(245, 65, 80));
        g.FillEllipse(redBrush, 12, 14, 3, 3);
        g.FillEllipse(starBrush, 17, 19, 3, 3);
        using var whiteBrush = new SolidBrush(Color.White);
        g.FillEllipse(whiteBrush, 5, 8, 2.5f, 2.5f);
        g.FillEllipse(whiteBrush, 24, 10, 2.5f, 2.5f);

        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _cts.Cancel();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _appIcon.Dispose();
        _settingsForm?.Dispose();
        foreach (var ov in _overlays)
        {
            ov.Close();
            ov.Dispose();
        }
        _overlays.Clear();
        _cts.Dispose();
        base.ExitThreadCore();
    }
}
