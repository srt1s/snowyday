using System.Numerics;
using static ChristmasSnow.Win32Interop;

namespace ChristmasSnow;

public sealed class SnowBank
{
    public const float BinWidth = 3.0f;

    public int Left { get; private set; }
    public int Top { get; set; }
    public int Width { get; private set; }
    public float[] Heights { get; private set; }
    public float[] TempBuffer { get; private set; }

    public SnowBank(int left, int top, int width)
    {
        Left = left;
        Top = top;
        Width = Math.Max(4, width);
        int bins = Math.Max(2, (int)Math.Ceiling(Width / BinWidth) + 1);
        Heights = new float[bins];
        TempBuffer = new float[bins];
    }

    public void Move(int newLeft, int newTop)
    {
        Left = newLeft;
        Top = newTop;
    }

    public void Resize(int newLeft, int newTop, int newWidth, List<FallingClump>? detachedOut)
    {
        newWidth = Math.Max(4, newWidth);
        int newBins = Math.Max(2, (int)Math.Ceiling(newWidth / BinWidth) + 1);

        if (detachedOut is not null && newBins < Heights.Length)
        {
            for (int i = newBins; i < Heights.Length; i++)
            {
                float h = Heights[i];
                if (h > 1.0f)
                {
                    float wx = Left + i * BinWidth;
                    SpawnClumpsFromColumn(wx, Top, h, detachedOut, 0f);
                }
            }
        }

        if (newBins != Heights.Length)
        {
            var next = new float[newBins];
            Array.Copy(Heights, next, Math.Min(Heights.Length, newBins));
            Heights = next;
            TempBuffer = new float[newBins];
        }

        Left = newLeft;
        Top = newTop;
        Width = newWidth;
    }

    public float GetHeightAt(float worldX)
    {
        float local = (worldX - Left) / BinWidth;
        int i0 = Math.Clamp((int)local, 0, Heights.Length - 1);
        int i1 = Math.Clamp(i0 + 1, 0, Heights.Length - 1);
        float frac = Math.Clamp(local - i0, 0f, 1f);
        return Heights[i0] * (1f - frac) + Heights[i1] * frac;
    }

    public void AddSnow(float worldX, float amount, float maxHeight)
    {
        if (maxHeight <= 0.5f || Heights.Length < 2) return;

        float exact = (worldX - Left) / BinWidth;
        int center = (int)MathF.Round(exact);
        const int radius = 5; // +-15px silky Gaussian spread
        const float sigma2 = 2.0f * 2.2f * 2.2f;

        for (int offset = -radius; offset <= radius; offset++)
        {
            int idx = center + offset;
            if (idx < 0 || idx >= Heights.Length) continue;

            float d = idx - exact;
            float w = MathF.Exp(-(d * d) / sigma2) * 0.21f;
            Heights[idx] = MathF.Min(maxHeight, Heights[idx] + amount * w);
        }
    }

    public void Relax(float dt, float maxHeight, bool isWindowEdge, List<FallingClump>? spillOut, float windX)
    {
        int n = Heights.Length;
        if (n < 3) return;

        // 1. Gentle avalanche / slope limiting for velvety curves
        const float maxDiff = 0.85f;
        float flow = MathF.Min(0.45f, dt * 15f);
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < n - 1; i++)
            {
                float diff = Heights[i] - Heights[i + 1];
                if (diff > maxDiff)
                {
                    float transfer = (diff - maxDiff) * flow;
                    Heights[i] -= transfer;
                    Heights[i + 1] += transfer;
                }
                else if (diff < -maxDiff)
                {
                    float transfer = (-diff - maxDiff) * flow;
                    Heights[i] += transfer;
                    Heights[i + 1] -= transfer;
                }
            }
        }

        // 2. Smooth diffusion so crest silhouette stays silky
        float smoothMix = MathF.Min(0.40f, dt * 6.5f);
        TempBuffer[0] = Heights[0];
        TempBuffer[n - 1] = Heights[n - 1];
        for (int i = 1; i < n - 1; i++)
        {
            float avg = (Heights[i - 1] + Heights[i] * 2f + Heights[i + 1]) * 0.25f;
            TempBuffer[i] = Heights[i] + (avg - Heights[i]) * smoothMix;
        }
        Array.Copy(TempBuffer, Heights, n);

        // 3. Clamp to maxHeight & edge tapering on windows
        for (int i = 0; i < n; i++)
        {
            if (Heights[i] > maxHeight)
            {
                Heights[i] -= (Heights[i] - maxHeight) * MathF.Min(1f, dt * 3f);
            }
            else if (Heights[i] < 0.01f)
            {
                Heights[i] = 0f;
            }
        }

        if (isWindowEdge && n >= 6)
        {
            // Smooth natural corner taper so snowdrifts round off organically at window corners
            Heights[0] *= MathF.Max(0f, 1f - dt * 5f);
            Heights[n - 1] *= MathF.Max(0f, 1f - dt * 5f);
            Heights[1] = MathF.Min(Heights[1], Heights[2] * 0.72f + 1.2f);
            Heights[n - 2] = MathF.Min(Heights[n - 2], Heights[n - 3] * 0.72f + 1.2f);

            // Occasionally shed tiny edge puffs if snow piles up near corners
            if (Heights[2] > 5f && spillOut is not null && Random.Shared.NextSingle() < 0.08f * dt * 60f)
            {
                spillOut.Add(new FallingClump
                {
                    X = Left + 2f,
                    Y = Top - Heights[2] * 0.4f,
                    Vx = -14f + windX * 0.2f + (Random.Shared.NextSingle() - 0.5f) * 18f,
                    Vy = 15f,
                    Radius = 2.0f + Random.Shared.NextSingle() * 1.4f,
                    Alpha = 0.85f,
                    WobblePhase = Random.Shared.NextSingle() * MathF.Tau
                });
            }
            if (Heights[n - 3] > 5f && spillOut is not null && Random.Shared.NextSingle() < 0.08f * dt * 60f)
            {
                spillOut.Add(new FallingClump
                {
                    X = Left + Width - 2f,
                    Y = Top - Heights[n - 3] * 0.4f,
                    Vx = 14f + windX * 0.2f + (Random.Shared.NextSingle() - 0.5f) * 18f,
                    Vy = 15f,
                    Radius = 2.0f + Random.Shared.NextSingle() * 1.4f,
                    Alpha = 0.85f,
                    WobblePhase = Random.Shared.NextSingle() * MathF.Tau
                });
            }
        }
        else if (!isWindowEdge)
        {
            // Very slow gentle settling on desktop floor so it stays balanced
            float melt = dt * 0.08f;
            for (int i = 0; i < n; i++)
            {
                if (Heights[i] > maxHeight * 0.72f)
                    Heights[i] = MathF.Max(0f, Heights[i] - melt);
            }
        }
    }

    public static void SpawnClumpsFromColumn(float x, float topY, float height, List<FallingClump> output, float windX)
    {
        // Spawn 1-3 clumps depending on stacked snow height
        int count = Math.Clamp((int)MathF.Ceiling(height / 9.5f), 1, 3);
        for (int c = 0; c < count; c++)
        {
            float frac = (c + 0.5f) / count;
            float r = Math.Clamp(2.1f + height * 0.13f + Random.Shared.NextSingle() * 1.8f, 2.0f, 6.2f);
            output.Add(new FallingClump
            {
                X = x + (Random.Shared.NextSingle() - 0.5f) * 5.0f,
                Y = topY - height * frac,
                Vx = windX * 0.25f + (Random.Shared.NextSingle() - 0.5f) * 52f,
                Vy = -14f + Random.Shared.NextSingle() * 42f,
                Radius = r,
                Alpha = 0.84f + Random.Shared.NextSingle() * 0.16f,
                WobblePhase = Random.Shared.NextSingle() * MathF.Tau,
                GraceTime = 0.08f,
                IsPowder = c > 0 && Random.Shared.NextSingle() < 0.45f
            });
        }
    }
}

public sealed class WindowSnowState
{
    public IntPtr Handle { get; init; }
    public SnowBank Bank { get; }
    public TrackedWindow LatestWindow { get; set; }

    public WindowSnowState(TrackedWindow w)
    {
        Handle = w.Handle;
        LatestWindow = w;
        Bank = new SnowBank(w.Left, w.Top, w.Width);
    }
}

public sealed class MonitorSnowState
{
    public IntPtr MonitorHandle { get; init; }
    public Rectangle Bounds { get; init; }
    public Rectangle WorkArea { get; init; }
    public int GroundY => WorkArea.Bottom;
    public SnowBank GroundBank { get; }
    public bool IsFullscreenActive { get; set; }
    public float FullscreenFade { get; set; } = 1.0f; // 1 = visible, 0 = hidden

    public MonitorSnowState(IntPtr hMon, Rectangle bounds, Rectangle workArea)
    {
        MonitorHandle = hMon;
        Bounds = bounds;
        WorkArea = workArea;
        GroundBank = new SnowBank(bounds.Left, workArea.Bottom, bounds.Width);
    }
}

public struct Snowflake
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
    public float Radius;
    public float Alpha;
    public int Layer; // 0 = far, 1 = mid, 2 = near
    public float Phase;
    public float SwayAmp;
    public float SwayFreq;
    public float Rotation;
    public float RotSpeed;
    public bool IsCrystal;
}

public struct FallingClump
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
    public float Radius;
    public float Alpha;
    public float WobblePhase;
    public float GraceTime;
    public bool IsPowder;
}

public sealed class SnowSimulation
{
    private readonly AppConfig _config;
    private readonly WindowTracker _tracker = new();
    private readonly Dictionary<IntPtr, WindowSnowState> _windowStates = new();
    private readonly List<MonitorSnowState> _monitors = new();
    private readonly List<Snowflake> _flakes = new(600);
    private readonly List<FallingClump> _clumps = new(1024);

    private float _elapsed;
    private float _smoothDt = 1f / 60f;
    private float _windCurrent;
    private float _windTarget;
    private float _windTimer;

    private POINT _lastCursor;
    private bool _hasLastCursor;
    private Vector2 _cursorVel;

    public IReadOnlyList<MonitorSnowState> Monitors => _monitors;
    public IReadOnlyDictionary<IntPtr, WindowSnowState> WindowStates => _windowStates;
    public IReadOnlyList<Snowflake> Flakes => _flakes;
    public IReadOnlyList<FallingClump> Clumps => _clumps;
    public float Elapsed => _elapsed;

    public SnowSimulation(AppConfig config)
    {
        _config = config;
        RebuildMonitors();
    }

    public void RebuildMonitors()
    {
        _monitors.Clear();
        foreach (var screen in Screen.AllScreens)
        {
            var rect = new RECT
            {
                Left = screen.Bounds.Left,
                Top = screen.Bounds.Top,
                Right = screen.Bounds.Right,
                Bottom = screen.Bounds.Bottom
            };
            IntPtr hMon = MonitorFromRect(ref rect, MONITOR_DEFAULTTONEAREST);
            _monitors.Add(new MonitorSnowState(hMon, screen.Bounds, screen.WorkingArea));
        }
        SyncFlakeCount(spawnInsideScreen: true);
    }

    public void ClearAllSnow()
    {
        foreach (var ws in _windowStates.Values)
            Array.Clear(ws.Bank.Heights);
        foreach (var ms in _monitors)
            Array.Clear(ms.GroundBank.Heights);
        _clumps.Clear();
    }

    public void Update(float rawDt)
    {
        rawDt = Math.Clamp(rawDt, 0.002f, 0.035f);
        _smoothDt += (rawDt - _smoothDt) * 0.28f;
        float dt = _smoothDt;
        _elapsed += dt;

        // 1. Update cursor breeze velocity
        UpdateCursorBreeze(dt);

        // 2. Capture live desktop windows
        var snapshot = _tracker.Capture();

        // Update monitor fullscreen state & fade
        foreach (var mon in _monitors)
        {
            mon.IsFullscreenActive = _config.HideInFullscreen && snapshot.FullscreenMonitors.Contains(mon.MonitorHandle);
            float targetFade = mon.IsFullscreenActive ? 0f : 1f;
            mon.FullscreenFade += (targetFade - mon.FullscreenFade) * MathF.Min(1f, dt * 8f);
        }

        if (_config.IsPaused)
            return;

        // 3. Smooth continuous organic wind
        _windTimer -= dt;
        if (_windTimer <= 0f)
        {
            _windTimer = 4.0f + Random.Shared.NextSingle() * 5.0f;
            float baseGust = (Random.Shared.NextSingle() - 0.45f) * 52f;
            _windTarget = baseGust * _config.WindStrength;
        }
        float organicWave = (MathF.Sin(_elapsed * 0.24f) * 14f + MathF.Sin(_elapsed * 0.57f + 1.3f) * 7f) * _config.WindStrength;
        _windCurrent += ((_windTarget + organicWave) - _windCurrent) * MathF.Min(1f, dt * 0.9f);

        // 4. Sync window states & release snow when windows close/minimize/shake
        SyncWindows(snapshot);

        // 5. Ensure desired snowflake count
        SyncFlakeCount(spawnInsideScreen: false);

        // 6. Update falling snowflakes
        UpdateFlakes(dt, snapshot);

        // 7. Update released snow clumps (from closed/shaken windows)
        UpdateClumps(dt, snapshot);

        // 8. Relax window & ground heightfields
        foreach (var ws in _windowStates.Values)
        {
            float maxCap = MathF.Min(_config.MaxWindowSnow, MathF.Max(0f, ws.LatestWindow.MaxAllowedSnow));
            ws.Bank.Relax(dt, maxCap, isWindowEdge: true, _clumps, _windCurrent);
        }

        foreach (var mon in _monitors)
        {
            mon.GroundBank.Relax(dt, _config.MaxGroundSnow, isWindowEdge: false, null, _windCurrent);
        }
    }

    private void UpdateCursorBreeze(float dt)
    {
        if (!_config.MouseBreeze || !GetCursorPos(out var pt))
        {
            _cursorVel = Vector2.Zero;
            _hasLastCursor = false;
            return;
        }

        if (_hasLastCursor)
        {
            var rawVel = new Vector2((pt.X - _lastCursor.X) / dt, (pt.Y - _lastCursor.Y) / dt);
            // Clamp extreme jumps (e.g. tablet or multi-monitor wrap)
            if (rawVel.LengthSquared() > 2600f * 2600f)
                rawVel = Vector2.Normalize(rawVel) * 2600f;
            _cursorVel = Vector2.Lerp(_cursorVel, rawVel, MathF.Min(1f, dt * 12f));
        }

        _lastCursor = pt;
        _hasLastCursor = true;
    }

    private void SyncWindows(WindowSnapshot snapshot)
    {
        var seen = new HashSet<IntPtr>(snapshot.Windows.Count);

        foreach (var w in snapshot.Windows)
        {
            seen.Add(w.Handle);
            if (_windowStates.TryGetValue(w.Handle, out var state))
            {
                int oldLeft = state.Bank.Left;
                int oldTop = state.Bank.Top;
                int dx = w.Left - oldLeft;
                int dy = w.Top - oldTop;

                // Directional shedding: whichever direction the window moves,
                // the trailing side vacating its old position drops calibrated snow
                if (Math.Abs(dx) >= 2 || dy >= 2)
                {
                    ShedDirectionalOnMove(state.Bank, oldLeft, oldTop, dx, dy);
                }

                if (w.Width != state.Bank.Width)
                {
                    state.Bank.Resize(w.Left, w.Top, w.Width, _clumps);
                }
                else
                {
                    state.Bank.Move(w.Left, w.Top);
                }

                state.LatestWindow = w;
            }
            else
            {
                _windowStates[w.Handle] = new WindowSnowState(w);
            }
        }

        // Any window that vanished (closed, minimized, maximized, cloaked) dumps its stacked snow!
        List<IntPtr>? removed = null;
        foreach (var kv in _windowStates)
        {
            if (!seen.Contains(kv.Key))
            {
                removed ??= new List<IntPtr>();
                removed.Add(kv.Key);
            }
        }

        if (removed is not null)
        {
            foreach (var hwnd in removed)
            {
                var state = _windowStates[hwnd];
                ReleaseAllBankSnow(state.Bank);
                _windowStates.Remove(hwnd);
            }
        }
    }

    private void ShedDirectionalOnMove(SnowBank bank, int oldLeft, int oldTop, int dx, int dy)
    {
        if (_clumps.Count > 1100) return;

        int n = bank.Heights.Length;
        if (n < 4) return;

        // 1. Horizontal movement: shed from the side leaving its old position
        if (Math.Abs(dx) >= 2)
        {
            int absDx = Math.Abs(dx);
            int trailingBins = Math.Clamp((int)MathF.Ceiling(absDx / SnowBank.BinWidth) + 3, 3, Math.Max(4, n / 4));
            float speedFactor = Math.Clamp(absDx / 22f, 0.12f, 0.55f);

            if (dx > 0)
            {
                // Window moved RIGHT -> LEFT side vacated its old position
                for (int i = 0; i < trailingBins; i++)
                {
                    float h = bank.Heights[i];
                    if (h < 1.2f) continue;

                    float edgeWeight = 1f - (i / (float)trailingBins) * 0.7f;
                    float drop = h * speedFactor * edgeWeight * 0.28f;
                    bank.Heights[i] = MathF.Max(0f, h - drop);

                    if (Random.Shared.NextSingle() < 0.35f + speedFactor * 0.4f)
                    {
                        _clumps.Add(new FallingClump
                        {
                            X = oldLeft + i * SnowBank.BinWidth + (Random.Shared.NextSingle() - 0.5f) * 3f,
                            Y = oldTop - h * (0.35f + Random.Shared.NextSingle() * 0.45f),
                            Vx = -8f - Math.Clamp(absDx * 0.5f, 0f, 32f) + (Random.Shared.NextSingle() - 0.5f) * 14f,
                            Vy = 8f + Random.Shared.NextSingle() * 24f,
                            Radius = Math.Clamp(1.8f + h * 0.12f, 1.8f, 4.6f),
                            Alpha = 0.88f,
                            WobblePhase = Random.Shared.NextSingle() * MathF.Tau,
                            GraceTime = 0.18f,
                            IsPowder = Random.Shared.NextSingle() < 0.45f
                        });
                    }
                }
            }
            else
            {
                // Window moved LEFT -> RIGHT side vacated its old position
                int startIdx = n - trailingBins;
                for (int i = startIdx; i < n; i++)
                {
                    float h = bank.Heights[i];
                    if (h < 1.2f) continue;

                    int distFromRight = (n - 1) - i;
                    float edgeWeight = 1f - (distFromRight / (float)trailingBins) * 0.7f;
                    float drop = h * speedFactor * edgeWeight * 0.28f;
                    bank.Heights[i] = MathF.Max(0f, h - drop);

                    if (Random.Shared.NextSingle() < 0.35f + speedFactor * 0.4f)
                    {
                        _clumps.Add(new FallingClump
                        {
                            X = oldLeft + i * SnowBank.BinWidth + (Random.Shared.NextSingle() - 0.5f) * 3f,
                            Y = oldTop - h * (0.35f + Random.Shared.NextSingle() * 0.45f),
                            Vx = 8f + Math.Clamp(absDx * 0.5f, 0f, 32f) + (Random.Shared.NextSingle() - 0.5f) * 14f,
                            Vy = 8f + Random.Shared.NextSingle() * 24f,
                            Radius = Math.Clamp(1.8f + h * 0.12f, 1.8f, 4.6f),
                            Alpha = 0.88f,
                            WobblePhase = Random.Shared.NextSingle() * MathF.Tau,
                            GraceTime = 0.18f,
                            IsPowder = Random.Shared.NextSingle() < 0.45f
                        });
                    }
                }
            }
        }

        // 2. Downward movement: top surface dropped away from oldTop, shed light dusting
        if (dy >= 3)
        {
            float downFactor = Math.Clamp(dy / 36f, 0.06f, 0.26f);
            for (int i = 1; i < n - 1; i += 4)
            {
                float h = bank.Heights[i];
                if (h > 2.2f && Random.Shared.NextSingle() < 0.35f)
                {
                    float drop = h * downFactor * 0.35f;
                    bank.Heights[i] = MathF.Max(0f, h - drop);
                    _clumps.Add(new FallingClump
                    {
                        X = oldLeft + i * SnowBank.BinWidth + (Random.Shared.NextSingle() - 0.5f) * 4f,
                        Y = oldTop - h * 0.55f,
                        Vx = (Random.Shared.NextSingle() - 0.5f) * 26f,
                        Vy = 4f + Random.Shared.NextSingle() * 18f,
                        Radius = Math.Clamp(1.7f + h * 0.10f, 1.7f, 4.0f),
                        Alpha = 0.82f,
                        WobblePhase = Random.Shared.NextSingle() * MathF.Tau,
                        GraceTime = 0.16f,
                        IsPowder = true
                    });
                }
            }
        }

        // 3. Fast shake: extra loose snow across the top
        if (Math.Abs(dx) > 30 || dy > 22)
        {
            for (int i = 2; i < n - 2; i += 6)
            {
                float h = bank.Heights[i];
                if (h > 3.0f && Random.Shared.NextSingle() < 0.45f)
                {
                    float drop = h * 0.16f;
                    bank.Heights[i] -= drop;
                    _clumps.Add(new FallingClump
                    {
                        X = oldLeft + i * SnowBank.BinWidth,
                        Y = oldTop - h * 0.6f,
                        Vx = Math.Clamp(-dx * 0.7f, -70f, 70f) + (Random.Shared.NextSingle() - 0.5f) * 35f,
                        Vy = 12f + Random.Shared.NextSingle() * 30f,
                        Radius = 2.2f + Random.Shared.NextSingle() * 2.0f,
                        Alpha = 0.88f,
                        WobblePhase = Random.Shared.NextSingle() * MathF.Tau,
                        GraceTime = 0.18f
                    });
                }
            }
        }
    }

    private void ReleaseAllBankSnow(SnowBank bank)
    {
        if (_clumps.Count > 1100) return;

        // Stride dynamically on very wide windows so cascade is lush yet silky-fast at 60 FPS
        int activeBins = 0;
        for (int i = 0; i < bank.Heights.Length; i++)
            if (bank.Heights[i] > 0.65f) activeBins++;

        int step = activeBins > 220 ? 3 : (activeBins > 110 ? 2 : 1);

        for (int i = 0; i < bank.Heights.Length; i += step)
        {
            float h = bank.Heights[i];
            if (h <= 0.65f) continue;

            float wx = bank.Left + i * SnowBank.BinWidth;
            SnowBank.SpawnClumpsFromColumn(wx, bank.Top, h, _clumps, _windCurrent);

            if (_clumps.Count > 1250)
                break;
        }
    }

    private void SyncFlakeCount(bool spawnInsideScreen)
    {
        if (_monitors.Count == 0) return;

        long totalPixels = 0;
        foreach (var m in _monitors)
            totalPixels += (long)m.Bounds.Width * m.Bounds.Height;

        float areaScale = MathF.Max(0.75f, totalPixels / (1920f * 1080f));
        int targetCount = Math.Clamp((int)MathF.Round(_config.FlakeCount * areaScale), 30, 1200);

        while (_flakes.Count < targetCount)
            _flakes.Add(CreateFlake(spawnInsideScreen));

        if (_flakes.Count > targetCount)
            _flakes.RemoveRange(targetCount, _flakes.Count - targetCount);
    }

    private Snowflake CreateFlake(bool randomY)
    {
        var mon = _monitors[Random.Shared.Next(_monitors.Count)];
        float roll = Random.Shared.NextSingle();
        int layer = roll < 0.45f ? 0 : (roll < 0.83f ? 1 : 2);

        float radius = layer switch
        {
            0 => 1.2f + Random.Shared.NextSingle() * 1.1f,
            1 => 2.2f + Random.Shared.NextSingle() * 1.6f,
            _ => 3.7f + Random.Shared.NextSingle() * 2.4f
        };

        float vy = layer switch
        {
            0 => 32f + Random.Shared.NextSingle() * 22f,
            1 => 56f + Random.Shared.NextSingle() * 32f,
            _ => 86f + Random.Shared.NextSingle() * 44f
        };

        float alpha = layer switch
        {
            0 => 0.36f + Random.Shared.NextSingle() * 0.24f,
            1 => 0.60f + Random.Shared.NextSingle() * 0.26f,
            _ => 0.78f + Random.Shared.NextSingle() * 0.22f
        };

        bool isCrystal = _config.CrystalFlakes && layer == 2 && Random.Shared.NextSingle() < 0.45f;

        float x = mon.Bounds.Left + Random.Shared.NextSingle() * mon.Bounds.Width;
        float y = randomY
            ? mon.Bounds.Top + Random.Shared.NextSingle() * mon.Bounds.Height
            : mon.Bounds.Top - 8f - Random.Shared.NextSingle() * 40f;

        return new Snowflake
        {
            X = x,
            Y = y,
            Vx = 0f,
            Vy = vy,
            Radius = isCrystal ? MathF.Max(4.8f, radius * 1.25f) : radius,
            Alpha = alpha,
            Layer = layer,
            Phase = Random.Shared.NextSingle() * MathF.Tau,
            SwayAmp = (8f + layer * 7f) + Random.Shared.NextSingle() * 12f,
            SwayFreq = 0.8f + Random.Shared.NextSingle() * 1.3f,
            Rotation = Random.Shared.NextSingle() * MathF.Tau,
            RotSpeed = (Random.Shared.NextSingle() - 0.5f) * 1.4f,
            IsCrystal = isCrystal
        };
    }

    private void UpdateFlakes(float dt, WindowSnapshot snapshot)
    {
        float speedMul = _config.SnowSpeed;
        float windFactor = _windCurrent;
        bool cursorActive = _config.MouseBreeze && _hasLastCursor && _cursorVel.LengthSquared() > 2500f;

        for (int i = 0; i < _flakes.Count; i++)
        {
            var f = _flakes[i];
            float layerMul = f.Layer == 0 ? 0.55f : (f.Layer == 1 ? 0.85f : 1.15f);

            float sway = MathF.Sin(_elapsed * f.SwayFreq + f.Phase) * f.SwayAmp;
            float targetVx = windFactor * layerMul + sway;

            if (cursorActive)
            {
                float dx = f.X - _lastCursor.X;
                float dy = f.Y - _lastCursor.Y;
                float distSq = dx * dx + dy * dy;
                if (distSq < 130f * 130f && distSq > 1f)
                {
                    float dist = MathF.Sqrt(distSq);
                    float falloff = (1f - dist / 130f) * layerMul;
                    f.Vx += (_cursorVel.X * 0.14f + (dx / dist) * 45f) * falloff * dt * 8f;
                    f.Vy += (_cursorVel.Y * 0.06f - 25f) * falloff * dt * 4f;
                }
            }

            f.Vx += (targetVx - f.Vx) * MathF.Min(1f, dt * 3.5f);
            f.X += f.Vx * dt * speedMul;
            f.Y += f.Vy * dt * speedMul;
            f.Rotation += f.RotSpeed * dt;

            // Clamp vertical speed back toward natural fall speed
            float naturalVy = (f.Layer == 0 ? 42f : f.Layer == 1 ? 72f : 106f);
            f.Vy += (naturalVy - f.Vy) * MathF.Min(1f, dt * 2.5f);

            // Wrap horizontally across virtual monitors
            var mon = FindMonitorForX(f.X, f.Y);
            if (mon is null)
            {
                f = CreateFlake(randomY: false);
                _flakes[i] = f;
                continue;
            }

            if (f.X < mon.Bounds.Left - 12f) f.X = mon.Bounds.Right + 10f;
            else if (f.X > mon.Bounds.Right + 12f) f.X = mon.Bounds.Left - 10f;

            // Check window top-edge collision (mid & near flakes stick nicely, far flakes mostly pass softly)
            bool landed = false;
            if (_config.StackOnWindows && !mon.IsFullscreenActive && f.Layer >= 1 && f.Vy > 0)
            {
                foreach (var w in snapshot.Windows)
                {
                    if (f.X < w.Left || f.X > w.Right) continue;
                    if (f.Y < w.Top - _config.MaxWindowSnow - 4f || f.Y > w.Top + 6f) continue;

                    if (!IsXInSegments(f.X, w.VisibleTopSegments)) continue;

                    if (_windowStates.TryGetValue(w.Handle, out var ws))
                    {
                        float surfY = w.Top - ws.Bank.GetHeightAt(f.X);
                        if (f.Y >= surfY - 1.5f)
                        {
                            float maxCap = MathF.Min(_config.MaxWindowSnow, w.MaxAllowedSnow);
                            if (maxCap > 1f)
                            {
                                float mass = f.Radius * 0.42f * _config.AccumulateRate;
                                ws.Bank.AddSnow(f.X, mass, maxCap);
                            }
                            f = CreateFlake(randomY: false);
                            landed = true;
                            break;
                        }
                    }
                }
            }

            if (!landed)
            {
                // Desktop / taskbar handling
                if (_config.StackOnDesktop)
                {
                    float groundH = mon.GroundBank.GetHeightAt(f.X);
                    float groundSurfaceY = mon.GroundY - groundH;
                    if (f.Y >= groundSurfaceY - 1f && f.Y <= mon.Bounds.Bottom + 4f)
                    {
                        float mass = f.Radius * (f.Layer == 0 ? 0.22f : 0.44f) * _config.AccumulateRate;
                        mon.GroundBank.AddSnow(f.X, mass, _config.MaxGroundSnow);
                        f = CreateFlake(randomY: false);
                    }
                    else if (f.Y > mon.Bounds.Bottom + 10f)
                    {
                        f = CreateFlake(randomY: false);
                    }
                }
                else
                {
                    // Keep taskbar clean: respawn as flake reaches taskbar edge
                    if (f.Y >= mon.GroundY - 2f)
                    {
                        f = CreateFlake(randomY: false);
                    }
                }
            }

            _flakes[i] = f;
        }
    }

    private void UpdateClumps(float dt, WindowSnapshot snapshot)
    {
        for (int i = _clumps.Count - 1; i >= 0; i--)
        {
            var c = _clumps[i];

            if (c.GraceTime > 0f)
                c.GraceTime -= dt;

            float gravity = c.IsPowder ? 185f : 310f;
            c.Vy += gravity * dt;

            // Terminal velocity & air drag for smooth 60 FPS cascade
            float maxVy = c.IsPowder ? 165f : 275f;
            if (c.Vy > maxVy) c.Vy = maxVy;

            float targetVx = _windCurrent * (c.IsPowder ? 0.85f : 0.40f) + MathF.Sin(_elapsed * 3.2f + c.WobblePhase) * 20f;
            c.Vx += (targetVx - c.Vx) * MathF.Min(1f, dt * 2.2f);

            c.X += c.Vx * dt;
            c.Y += c.Vy * dt;

            var mon = FindMonitorForX(c.X, c.Y);
            if (mon is null)
            {
                _clumps.RemoveAt(i);
                continue;
            }

            bool hit = false;

            // Clumps falling from a closed upper window can catch on a lower window!
            if (_config.StackOnWindows && c.GraceTime <= 0f && c.Vy > 20f && !mon.IsFullscreenActive)
            {
                foreach (var w in snapshot.Windows)
                {
                    if (c.X < w.Left || c.X > w.Right) continue;
                    if (c.Y < w.Top - _config.MaxWindowSnow - 6f || c.Y > w.Top + 7f) continue;
                    if (!IsXInSegments(c.X, w.VisibleTopSegments)) continue;

                    if (_windowStates.TryGetValue(w.Handle, out var ws))
                    {
                        float surfY = w.Top - ws.Bank.GetHeightAt(c.X);
                        if (c.Y >= surfY - 1f)
                        {
                            float maxCap = MathF.Min(_config.MaxWindowSnow, w.MaxAllowedSnow);
                            if (maxCap > 1f)
                            {
                                ws.Bank.AddSnow(c.X, c.Radius * 0.55f, maxCap);
                            }
                            hit = true;
                            break;
                        }
                    }
                }
            }

            if (!hit)
            {
                if (_config.StackOnDesktop)
                {
                    float groundH = mon.GroundBank.GetHeightAt(c.X);
                    if (c.Y >= mon.GroundY - groundH - 1f)
                    {
                        mon.GroundBank.AddSnow(c.X, c.Radius * 0.65f, _config.MaxGroundSnow);
                        hit = true;
                    }
                    else if (c.Y > mon.Bounds.Bottom + 20f)
                    {
                        hit = true;
                    }
                }
                else if (c.Y >= mon.GroundY - 2f)
                {
                    // Softly vanish before entering taskbar
                    hit = true;
                }
            }

            if (hit)
            {
                // Small splash puff when a big clump hits desktop
                if (!c.IsPowder && c.Radius > 3.8f && _clumps.Count < 2200 && Random.Shared.NextSingle() < 0.45f)
                {
                    _clumps[i] = new FallingClump
                    {
                        X = c.X + (Random.Shared.NextSingle() - 0.5f) * 6f,
                        Y = c.Y - 3f,
                        Vx = (Random.Shared.NextSingle() - 0.5f) * 60f,
                        Vy = -35f - Random.Shared.NextSingle() * 35f,
                        Radius = 1.6f + Random.Shared.NextSingle() * 1.1f,
                        Alpha = 0.75f,
                        WobblePhase = Random.Shared.NextSingle() * MathF.Tau,
                        IsPowder = true
                    };
                }
                else
                {
                    _clumps.RemoveAt(i);
                }
            }
            else
            {
                _clumps[i] = c;
            }
        }
    }

    private MonitorSnowState? FindMonitorForX(float x, float y)
    {
        foreach (var m in _monitors)
        {
            if (x >= m.Bounds.Left && x < m.Bounds.Right &&
                y >= m.Bounds.Top - 60 && y <= m.Bounds.Bottom + 30)
                return m;
        }

        MonitorSnowState? best = null;
        foreach (var m in _monitors)
        {
            if (x >= m.Bounds.Left - 24 && x <= m.Bounds.Right + 24)
            {
                if (y >= m.Bounds.Top - 60 && y <= m.Bounds.Bottom + 30)
                    return m;
                best ??= m;
            }
        }
        return best ?? (_monitors.Count > 0 ? _monitors[0] : null);
    }

    private static bool IsXInSegments(float x, List<(int StartX, int EndX)> segments)
    {
        for (int i = 0; i < segments.Count; i++)
        {
            if (x >= segments[i].StartX && x <= segments[i].EndX)
                return true;
        }
        return false;
    }
}
