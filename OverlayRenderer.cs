using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using Vortice;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;
using AlphaMode = Vortice.DCommon.AlphaMode;
using D2D1 = Vortice.Direct2D1.D2D1;
using D2DBitmapInterpolationMode = Vortice.Direct2D1.BitmapInterpolationMode;
using D3D11 = Vortice.Direct3D11.D3D11;
using DComp = Vortice.DirectComposition.DComp;
using PixelFormat = Vortice.DCommon.PixelFormat;

namespace ChristmasSnow;

internal sealed class MonitorOverlayForm : NativeWindow, IDisposable
{
    private readonly MonitorSnowState _monitorState;
    private readonly SnowSimulation _simulation;
    private readonly AppConfig _config;
    private bool _disposed;

    private ID3D11Device? _d3dDevice;
    private IDXGIFactory2? _dxgiFactory;
    private IDXGISwapChain1? _swapChain;
    private IDCompositionDevice? _dcompDevice;
    private IDCompositionTarget? _dcompTarget;
    private IDCompositionVisual? _dcompVisual;
    private ID2D1Factory1? _d2dFactory;
    private ID2D1Device? _d2dDevice;
    private ID2D1DeviceContext? _d2dContext;
    private ID2D1Bitmap1? _targetBitmap;

    // Cached brushes & sprites
    private ID2D1SolidColorBrush? _solidBrush;
    private ID2D1LinearGradientBrush? _snowBodyBrush;
    private ID2D1LinearGradientBrush? _snowCrestBrush;
    private ID2D1RadialGradientBrush? _frostBrush;
    private ID2D1RadialGradientBrush[]? _lightGlowBrushes;
    private ID2D1PathGeometry? _lightsWirePath;
    private float _cachedLightsWidth;
    private LightTheme _cachedLightTheme = (LightTheme)(-1);
    private ID2D1Bitmap? _softFlakeBmp;
    private ID2D1Bitmap? _clumpBmp;
    private ID2D1Bitmap? _crystalBmp;

    private bool _dxReady;
    private static readonly RawRectF SpriteSrcRect = new(0, 0, 64, 64);
    private const int DXGI_ERROR_WAS_STILL_DRAWING = unchecked((int)0x887A000A);

    public bool DxReady => _dxReady;
    public bool IsDisposed => _disposed;

    public MonitorOverlayForm(MonitorSnowState monitorState, SnowSimulation simulation, AppConfig config)
    {
        _monitorState = monitorState;
        _simulation = simulation;
        _config = config;
    }

    public void Show()
    {
        if (Handle == IntPtr.Zero)
        {
            var b = _monitorState.Bounds;
            var cp = new CreateParams
            {
                Caption = string.Empty,
                X = b.X,
                Y = b.Y,
                Width = b.Width,
                Height = b.Height,
                Style = Win32Interop.WS_POPUP,
                ExStyle = Win32Interop.WS_EX_NOREDIRECTIONBITMAP
                        | Win32Interop.WS_EX_LAYERED
                        | Win32Interop.WS_EX_TRANSPARENT
                        | Win32Interop.WS_EX_TOPMOST
                        | Win32Interop.WS_EX_TOOLWINDOW
                        | Win32Interop.WS_EX_NOACTIVATE
            };
            CreateHandle(cp);
            Win32Interop.SetWindowPos(Handle, Win32Interop.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height,
                Win32Interop.SWP_NOACTIVATE);
            InitializeDirectX();
        }
        Win32Interop.ShowWindow(Handle, Win32Interop.SW_SHOWNOACTIVATE);
    }

    public void Close() => Dispose();

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32Interop.WM_NCHITTEST)
        {
            m.Result = (IntPtr)Win32Interop.HTTRANSPARENT;
            return;
        }
        if (m.Msg == Win32Interop.WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)Win32Interop.MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    private void InitializeDirectX()
    {
        DisposeDirectX();

        int w = Math.Max(1, _monitorState.Bounds.Width);
        int h = Math.Max(1, _monitorState.Bounds.Height);

        var flags = DeviceCreationFlags.BgraSupport;
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, flags, null, out _d3dDevice).Failure || _d3dDevice is null)
        {
            D3D11.D3D11CreateDevice(null, DriverType.Warp, flags, null, out _d3dDevice).CheckError();
        }

        using var dxgiDevice = _d3dDevice!.QueryInterface<IDXGIDevice>();
        using var dxgiAdapter = dxgiDevice.GetAdapter();
        _dxgiFactory = dxgiAdapter.GetParent<IDXGIFactory2>();

        var scDesc = new SwapChainDescription1
        {
            Width = (uint)w,
            Height = (uint)h,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied
        };

        _swapChain = _dxgiFactory.CreateSwapChainForComposition(_d3dDevice, scDesc);

        _dcompDevice = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgiDevice);
        _dcompDevice.CreateTargetForHwnd(Handle, true, out _dcompTarget).CheckError();
        _dcompVisual = _dcompDevice.CreateVisual();
        _dcompVisual.SetContent(_swapChain);
        _dcompTarget!.SetRoot(_dcompVisual);
        _dcompDevice.Commit();

        _d2dFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        _d2dDevice = _d2dFactory.CreateDevice(dxgiDevice);
        _d2dContext = _d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        _d2dContext.SetDpi(96f, 96f);
        _d2dContext.AntialiasMode = AntialiasMode.PerPrimitive;
        _d2dContext.UnitMode = UnitMode.Pixels;

        using var backBuffer = _swapChain.GetBuffer<IDXGISurface>(0);
        var bmpProps = new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied),
            96f, 96f,
            BitmapOptions.Target | BitmapOptions.CannotDraw);
        _targetBitmap = _d2dContext.CreateBitmapFromDxgiSurface(backBuffer, bmpProps);
        _d2dContext.Target = _targetBitmap;

        _solidBrush = _d2dContext.CreateSolidColorBrush(Colors.White);

        // Cool-shaded winter snow volume gradient
        var bodyStops = new GradientStop[]
        {
            new(0.00f, new Color4(0.95f, 0.98f, 1.00f, 0.98f)),
            new(0.55f, new Color4(0.87f, 0.93f, 0.99f, 0.96f)),
            new(1.00f, new Color4(0.74f, 0.84f, 0.95f, 0.93f))
        };
        using (var gsc = _d2dContext.CreateGradientStopCollection(bodyStops))
        {
            _snowBodyBrush = _d2dContext.CreateLinearGradientBrush(
                new LinearGradientBrushProperties(Vector2.Zero, new Vector2(0, 32)), gsc);
        }

        // Bright sunlit snow crest highlight fading smoothly into the volume
        var crestStops = new GradientStop[]
        {
            new(0.00f, new Color4(1.00f, 1.00f, 1.00f, 0.98f)),
            new(0.50f, new Color4(0.98f, 0.99f, 1.00f, 0.72f)),
            new(1.00f, new Color4(0.92f, 0.96f, 1.00f, 0.00f))
        };
        using (var gsc = _d2dContext.CreateGradientStopCollection(crestStops))
        {
            _snowCrestBrush = _d2dContext.CreateLinearGradientBrush(
                new LinearGradientBrushProperties(Vector2.Zero, new Vector2(0, 20)), gsc);
        }

        var frostStops = new GradientStop[]
        {
            new(0.0f, new Color4(0.75f, 0.90f, 1.0f, 0.08f)),
            new(0.5f, new Color4(0.70f, 0.87f, 1.0f, 0.025f)),
            new(1.0f, new Color4(0.70f, 0.87f, 1.0f, 0.0f))
        };
        using (var gsc = _d2dContext.CreateGradientStopCollection(frostStops))
        {
            _frostBrush = _d2dContext.CreateRadialGradientBrush(
                new RadialGradientBrushProperties(Vector2.Zero, Vector2.Zero, 200, 200), gsc);
        }

        CreateCachedSprites();
        _dxReady = true;
    }

    private unsafe void CreateCachedSprites()
    {
        if (_d2dContext is null) return;

        var bmpProps = new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied),
            96f, 96f, BitmapOptions.None);

        // 1. Soft bokeh snowflake sprite (64x64)
        byte[] buf = new byte[64 * 64 * 4];
        for (int py = 0; py < 64; py++)
        {
            for (int px = 0; px < 64; px++)
            {
                float dx = (px + 0.5f - 32f) / 30f;
                float dy = (py + 0.5f - 32f) / 30f;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                float a = d >= 1f ? 0f : MathF.Pow(1f - d, 1.85f);
                byte pa = (byte)Math.Clamp(a * 255f, 0f, 255f);
                byte b = pa;
                byte g = (byte)(pa * 0.98f);
                byte r = (byte)(pa * 0.95f);
                int idx = (py * 64 + px) * 4;
                buf[idx] = b;
                buf[idx + 1] = g;
                buf[idx + 2] = r;
                buf[idx + 3] = pa;
            }
        }
        fixed (byte* p = buf)
        {
            _softFlakeBmp = _d2dContext.CreateBitmap(new SizeI(64, 64), (IntPtr)p, 64 * 4, bmpProps);
        }

        // 2. Dense fluffy snow clump sprite (64x64)
        for (int py = 0; py < 64; py++)
        {
            for (int px = 0; px < 64; px++)
            {
                float dx = (px + 0.5f - 32f) / 30f;
                float dy = (py + 0.5f - 32f) / 30f;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                float t = Math.Clamp((1f - d) / 0.45f, 0f, 1f);
                float a = d >= 1f ? 0f : t * t * (3f - 2f * t);
                byte pa = (byte)Math.Clamp(a * 255f, 0f, 255f);
                int idx = (py * 64 + px) * 4;
                buf[idx] = pa;
                buf[idx + 1] = (byte)(pa * 0.99f);
                buf[idx + 2] = (byte)(pa * 0.96f);
                buf[idx + 3] = pa;
            }
        }
        fixed (byte* p = buf)
        {
            _clumpBmp = _d2dContext.CreateBitmap(new SizeI(64, 64), (IntPtr)p, 64 * 4, bmpProps);
        }

        // 3. 6-pointed crystalline star snowflake sprite (64x64) via GDI+ AA -> D2D Bitmap
        using var gdiBmp = new Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(gdiBmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.Clear(System.Drawing.Color.Transparent);

            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddEllipse(4, 4, 56, 56);
            using var pgb = new System.Drawing.Drawing2D.PathGradientBrush(path)
            {
                CenterColor = System.Drawing.Color.FromArgb(150, 255, 255, 255),
                SurroundColors = new[] { System.Drawing.Color.FromArgb(0, 220, 240, 255) }
            };
            g.FillEllipse(pgb, 4, 4, 56, 56);

            using var penMain = new Pen(System.Drawing.Color.FromArgb(245, 245, 252, 255), 2.2f)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round
            };
            using var penBranch = new Pen(System.Drawing.Color.FromArgb(230, 235, 248, 255), 1.5f)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round
            };

            for (int k = 0; k < 6; k++)
            {
                float ang = k * MathF.PI / 3f;
                float cos = MathF.Cos(ang);
                float sin = MathF.Sin(ang);
                g.DrawLine(penMain, 32f, 32f, 32f + cos * 25f, 32f + sin * 25f);

                for (int b = 1; b <= 2; b++)
                {
                    float dist = b == 1 ? 11f : 18f;
                    float len = b == 1 ? 7.5f : 5.2f;
                    float ox = 32f + cos * dist;
                    float oy = 32f + sin * dist;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float bang = ang + s * 0.65f;
                        g.DrawLine(penBranch, ox, oy, ox + MathF.Cos(bang) * len, oy + MathF.Sin(bang) * len);
                    }
                }
            }
        }
        var bd = gdiBmp.LockBits(new Rectangle(0, 0, 64, 64),
            System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            _crystalBmp = _d2dContext.CreateBitmap(new SizeI(64, 64), bd.Scan0, (uint)bd.Stride, bmpProps);
        }
        finally
        {
            gdiBmp.UnlockBits(bd);
        }
    }

    public void RenderFrame()
    {
        if (!_dxReady || _d2dContext is null || _swapChain is null)
            return;

        var bounds = _monitorState.Bounds;
        float w = bounds.Width;
        float h = bounds.Height;
        float fade = _monitorState.FullscreenFade;

        _d2dContext.BeginDraw();
        _d2dContext.Transform = Matrix3x2.Identity;
        _d2dContext.Clear(new Color4(0, 0, 0, 0));

        if (fade > 0.01f)
        {
            if (_config.FrostVignette)
                DrawFrostVignette(w, h, fade);

            if (_config.StackOnWindows)
                DrawWindowSnowBanks(bounds, fade);

            if (_config.StackOnDesktop)
                DrawGroundSnowBank(bounds, fade);

            DrawSnowflakes(bounds, fade);
            DrawClumps(bounds, fade);

            if (_config.LightsTheme != LightTheme.Off)
                DrawChristmasLights(w, fade);
        }

        var hr = _d2dContext.EndDraw();
        if (hr.Failure)
        {
            InitializeDirectX();
            return;
        }

        // Non-blocking Present so DWM never stalls active applications
        var presentHr = _swapChain.Present(0, PresentFlags.DoNotWait);
        if (presentHr.Failure && presentHr.Code != DXGI_ERROR_WAS_STILL_DRAWING)
        {
            InitializeDirectX();
        }
    }

    private void DrawFrostVignette(float w, float h, float fade)
    {
        if (_d2dContext is null || _frostBrush is null) return;

        float cornerR = MathF.Min(w, h) * 0.28f;
        _frostBrush.RadiusX = cornerR;
        _frostBrush.RadiusY = cornerR;
        _frostBrush.Opacity = fade;

        ReadOnlySpan<Vector2> corners = stackalloc Vector2[]
        {
            new(0, 0), new(w, 0), new(0, h), new(w, h)
        };
        foreach (var c in corners)
        {
            _frostBrush.Center = c;
            _d2dContext.FillEllipse(new Ellipse(c, cornerR, cornerR), _frostBrush);
        }
    }

    private void DrawWindowSnowBanks(Rectangle monBounds, float fade)
    {
        if (_d2dContext is null || _d2dFactory is null) return;

        foreach (var ws in _simulation.WindowStates.Values)
        {
            var win = ws.LatestWindow;
            if (win.Right < monBounds.Left || win.Left > monBounds.Right ||
                win.Top < monBounds.Top - 20 || win.Top > monBounds.Bottom + 40)
            {
                continue;
            }

            if (win.VisibleTopSegments.Count == 0)
                continue;

            foreach (var seg in win.VisibleTopSegments)
            {
                int segL = Math.Max(seg.StartX, monBounds.Left);
                int segR = Math.Min(seg.EndX, monBounds.Right);
                if (segR - segL < 6) continue;

                DrawSnowBankSegment(ws.Bank, segL, segR, monBounds, fade, isWindow: true);
            }
        }
    }

    private void DrawGroundSnowBank(Rectangle monBounds, float fade)
    {
        DrawSnowBankSegment(
            _monitorState.GroundBank,
            monBounds.Left,
            monBounds.Right,
            monBounds,
            fade,
            isWindow: false);
    }

    private static float ComputeBottomLip(float localX, float h, float endTaper, bool isWindow)
    {
        if (!isWindow) return 0.5f;
        float lobe = 0.7f + 0.65f * MathF.Sin(localX * 0.052f) + 0.35f * MathF.Cos(localX * 0.117f);
        float raw = 0.8f + MathF.Min(3.8f, h * 0.14f) + lobe * MathF.Min(1f, h / 6f);
        return MathF.Max(0.2f, raw * endTaper);
    }

    private void DrawSnowBankSegment(
        SnowBank bank,
        int segLeftWorld,
        int segRightWorld,
        Rectangle monBounds,
        float fade,
        bool isWindow)
    {
        if (_d2dContext is null || _d2dFactory is null || _solidBrush is null ||
            _snowBodyBrush is null || _snowCrestBrush is null) return;

        int iStart = Math.Clamp((int)MathF.Floor((segLeftWorld - bank.Left) / SnowBank.BinWidth), 0, bank.Heights.Length - 1);
        int iEnd = Math.Clamp((int)MathF.Ceiling((segRightWorld - bank.Left) / SnowBank.BinWidth), 0, bank.Heights.Length - 1);
        if (iEnd - iStart < 2) return;

        float maxH = 0f;
        for (int i = iStart; i <= iEnd; i++)
        {
            if (bank.Heights[i] > maxH) maxH = bank.Heights[i];
        }
        if (maxH < 0.35f) return;

        float baseY = bank.Top - monBounds.Top;
        int spanBins = iEnd - iStart;

        // 1. Build organic pillowy body path (top crest + undulating soft bottom lip)
        using var bodyPath = _d2dFactory.CreatePathGeometry();
        using (var sink = bodyPath.Open())
        {
            float firstWorldX = Math.Clamp(bank.Left + iStart * SnowBank.BinWidth, segLeftWorld, segRightWorld);
            float firstX = firstWorldX - monBounds.Left;
            float firstH = bank.Heights[iStart];

            sink.BeginFigure(new Vector2(firstX, baseY + 0.3f), FigureBegin.Filled);
            sink.AddLine(new Vector2(firstX, baseY - firstH));

            float prevX = firstX;
            float prevY = baseY - firstH;

            for (int i = iStart + 1; i <= iEnd; i++)
            {
                float curWorldX = Math.Clamp(bank.Left + i * SnowBank.BinWidth, segLeftWorld, segRightWorld);
                float curX = curWorldX - monBounds.Left;
                float curY = baseY - bank.Heights[i];
                float midX = (prevX + curX) * 0.5f;
                float midY = (prevY + curY) * 0.5f;

                sink.AddQuadraticBezier(new QuadraticBezierSegment
                {
                    Point1 = new Vector2(prevX, prevY),
                    Point2 = new Vector2(midX, midY)
                });
                prevX = curX;
                prevY = curY;
            }

            float lastWorldX = Math.Clamp(bank.Left + iEnd * SnowBank.BinWidth, segLeftWorld, segRightWorld);
            float lastX = lastWorldX - monBounds.Left;
            sink.AddLine(new Vector2(lastX, baseY - bank.Heights[iEnd]));

            // Trace undulating bottom draping edge right-to-left
            float prevLipX = lastX;
            float prevLipY = baseY + 0.3f;
            for (int i = iEnd - 1; i >= iStart; i--)
            {
                float curWorldX = Math.Clamp(bank.Left + i * SnowBank.BinWidth, segLeftWorld, segRightWorld);
                float curX = curWorldX - monBounds.Left;
                int distFromEdge = Math.Min(i - iStart, iEnd - i);
                float taper = MathF.Min(1f, distFromEdge / 3.0f);
                float curY = baseY + ComputeBottomLip(curWorldX - bank.Left, bank.Heights[i], taper, isWindow);
                float midX = (prevLipX + curX) * 0.5f;
                float midY = (prevLipY + curY) * 0.5f;

                sink.AddQuadraticBezier(new QuadraticBezierSegment
                {
                    Point1 = new Vector2(prevLipX, prevLipY),
                    Point2 = new Vector2(midX, midY)
                });
                prevLipX = curX;
                prevLipY = curY;
            }

            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }

        // 2. Build sunlit upper snow cap path for 3D pillowy depth
        using var crestPath = _d2dFactory.CreatePathGeometry();
        using (var sink = crestPath.Open())
        {
            float firstX = Math.Clamp(bank.Left + iStart * SnowBank.BinWidth, segLeftWorld, segRightWorld) - monBounds.Left;
            float firstH = bank.Heights[iStart];

            sink.BeginFigure(new Vector2(firstX, baseY - firstH * 0.25f), FigureBegin.Filled);
            sink.AddLine(new Vector2(firstX, baseY - firstH));

            float prevX = firstX;
            float prevY = baseY - firstH;
            for (int i = iStart + 1; i <= iEnd; i++)
            {
                float curX = Math.Clamp(bank.Left + i * SnowBank.BinWidth, segLeftWorld, segRightWorld) - monBounds.Left;
                float curY = baseY - bank.Heights[i];
                sink.AddQuadraticBezier(new QuadraticBezierSegment
                {
                    Point1 = new Vector2(prevX, prevY),
                    Point2 = new Vector2((prevX + curX) * 0.5f, (prevY + curY) * 0.5f)
                });
                prevX = curX;
                prevY = curY;
            }

            float lastX = Math.Clamp(bank.Left + iEnd * SnowBank.BinWidth, segLeftWorld, segRightWorld) - monBounds.Left;
            sink.AddLine(new Vector2(lastX, baseY - bank.Heights[iEnd]));
            sink.AddLine(new Vector2(lastX, baseY - bank.Heights[iEnd] * 0.25f));

            // Return along soft inner belly
            float bPrevX = lastX;
            float bPrevY = baseY - bank.Heights[iEnd] * 0.25f;
            for (int i = iEnd - 1; i >= iStart; i--)
            {
                float curX = Math.Clamp(bank.Left + i * SnowBank.BinWidth, segLeftWorld, segRightWorld) - monBounds.Left;
                float curY = baseY - bank.Heights[i] * 0.28f;
                sink.AddQuadraticBezier(new QuadraticBezierSegment
                {
                    Point1 = new Vector2(bPrevX, bPrevY),
                    Point2 = new Vector2((bPrevX + curX) * 0.5f, (bPrevY + curY) * 0.5f)
                });
                bPrevX = curX;
                bPrevY = curY;
            }

            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }

        // Layer 1: Soft ambient contact drop shadow on window bezel
        if (isWindow)
        {
            _solidBrush.Color = new Color4(0.04f, 0.09f, 0.20f, 0.20f * fade);
            _d2dContext.Transform = Matrix3x2.CreateTranslation(0, 2.0f);
            _d2dContext.FillGeometry(bodyPath, _solidBrush);
            _d2dContext.Transform = Matrix3x2.Identity;
        }

        // Layer 2: Cool-shaded snow volume
        _snowBodyBrush.StartPoint = new Vector2(0, baseY - maxH);
        _snowBodyBrush.EndPoint = new Vector2(0, baseY + 5f);
        _snowBodyBrush.Opacity = fade;
        _d2dContext.FillGeometry(bodyPath, _snowBodyBrush);

        // Layer 3: Sunlit bright white upper snow pillow
        _snowCrestBrush.StartPoint = new Vector2(0, baseY - maxH);
        _snowCrestBrush.EndPoint = new Vector2(0, baseY + 1f);
        _snowCrestBrush.Opacity = fade;
        _d2dContext.FillGeometry(crestPath, _snowCrestBrush);

        // Soft anti-aliased powdery outer feather
        _solidBrush.Color = new Color4(0.96f, 0.99f, 1f, 0.16f * fade);
        _d2dContext.DrawGeometry(bodyPath, _solidBrush, 1.4f);

        // Layer 4: Delicate shimmering snow glints along sunlit crests
        if (maxH > 5.0f && spanBins > 4)
        {
            float t = _simulation.Elapsed;
            for (int i = iStart + 2; i < iEnd - 2; i += 7)
            {
                float h = bank.Heights[i];
                if (h < 5.0f) continue;

                float sparkle = MathF.Sin(t * 2.8f + i * 2.37f);
                if (sparkle < 0.86f) continue;

                float glintAlpha = ((sparkle - 0.86f) / 0.14f) * 0.75f * fade;
                float gx = bank.Left + i * SnowBank.BinWidth - monBounds.Left;
                float gy = baseY - h * 0.72f;
                _solidBrush.Color = new Color4(1f, 1f, 1f, glintAlpha);
                _d2dContext.FillEllipse(new Ellipse(new Vector2(gx, gy), 1.3f, 1.3f), _solidBrush);
            }
        }
    }

    private void DrawSnowflakes(Rectangle monBounds, float fade)
    {
        if (_d2dContext is null || _softFlakeBmp is null || _crystalBmp is null) return;

        float groundLocalY = _monitorState.GroundY - monBounds.Top;
        bool cleanTaskbar = !_config.StackOnDesktop;

        var flakes = _simulation.Flakes;
        for (int i = 0; i < flakes.Count; i++)
        {
            var f = flakes[i];
            float lx = f.X - monBounds.Left;
            float ly = f.Y - monBounds.Top;

            if (lx < -20f || lx > monBounds.Width + 20f || ly < -20f || ly > monBounds.Height + 20f)
                continue;

            if (cleanTaskbar && ly > groundLocalY)
                continue;

            float r = f.Radius * 1.8f;
            float topFade = ly < 32f ? Math.Clamp((ly + 8f) / 40f, 0f, 1f) : 1f;
            float edgeFade = cleanTaskbar && ly > groundLocalY - 28f
                ? Math.Clamp((groundLocalY - ly) / 28f, 0f, 1f)
                : 1f;
            float alpha = f.Alpha * fade * topFade * edgeFade;
            if (alpha <= 0.01f) continue;

            RawRectF? dest = new RawRectF(lx - r, ly - r, lx + r, ly + r);
            RawRectF? src = SpriteSrcRect;

            if (f.IsCrystal)
            {
                _d2dContext.Transform = Matrix3x2.CreateRotation(f.Rotation, new Vector2(lx, ly));
                _d2dContext.DrawBitmap(_crystalBmp, dest, alpha, D2DBitmapInterpolationMode.Linear, src);
                _d2dContext.Transform = Matrix3x2.Identity;
            }
            else
            {
                _d2dContext.DrawBitmap(_softFlakeBmp, dest, alpha, D2DBitmapInterpolationMode.Linear, src);
            }
        }
    }

    private void DrawClumps(Rectangle monBounds, float fade)
    {
        if (_d2dContext is null || _clumpBmp is null || _softFlakeBmp is null) return;

        float groundLocalY = _monitorState.GroundY - monBounds.Top;
        bool cleanTaskbar = !_config.StackOnDesktop;

        var clumps = _simulation.Clumps;
        for (int i = 0; i < clumps.Count; i++)
        {
            var c = clumps[i];
            float lx = c.X - monBounds.Left;
            float ly = c.Y - monBounds.Top;

            if (lx < -20f || lx > monBounds.Width + 20f || ly < -20f || ly > monBounds.Height + 20f)
                continue;

            if (cleanTaskbar && ly > groundLocalY)
                continue;

            float edgeFade = cleanTaskbar && ly > groundLocalY - 22f
                ? Math.Clamp((groundLocalY - ly) / 22f, 0f, 1f)
                : 1f;
            float alpha = c.Alpha * fade * edgeFade;
            if (alpha <= 0.01f) continue;

            float r = c.Radius * 1.55f;
            RawRectF? dest = new RawRectF(lx - r, ly - r, lx + r, ly + r);
            RawRectF? src = SpriteSrcRect;
            var bmp = c.IsPowder ? _softFlakeBmp : _clumpBmp;
            _d2dContext.DrawBitmap(bmp, dest, alpha, D2DBitmapInterpolationMode.Linear, src);
        }
    }

    private Color4[] GetLightPalette(LightTheme theme) => theme switch
    {
        LightTheme.WarmGold => new[]
        {
            new Color4(1.00f, 0.78f, 0.30f, 1f),
            new Color4(1.00f, 0.62f, 0.16f, 1f),
            new Color4(1.00f, 0.90f, 0.62f, 1f)
        },
        LightTheme.FrostyIce => new[]
        {
            new Color4(0.42f, 0.88f, 1.00f, 1f),
            new Color4(0.32f, 0.60f, 1.00f, 1f),
            new Color4(0.92f, 0.97f, 1.00f, 1f),
            new Color4(0.72f, 0.65f, 1.00f, 1f)
        },
        _ => new[]
        {
            new Color4(1.00f, 0.22f, 0.28f, 1f), // Ruby Red
            new Color4(1.00f, 0.76f, 0.18f, 1f), // Warm Gold
            new Color4(0.18f, 0.90f, 0.45f, 1f), // Emerald Green
            new Color4(0.28f, 0.76f, 1.00f, 1f), // Ice Blue
            new Color4(1.00f, 0.90f, 0.68f, 1f)  // Warm White
        }
    };

    private void EnsureLightGlowBrushes(Color4[] palette)
    {
        if (_d2dContext is null) return;
        if (_cachedLightTheme == _config.LightsTheme && _lightGlowBrushes is not null) return;

        if (_lightGlowBrushes is not null)
        {
            foreach (var b in _lightGlowBrushes) b.Dispose();
        }

        _lightGlowBrushes = new ID2D1RadialGradientBrush[palette.Length];
        for (int i = 0; i < palette.Length; i++)
        {
            var col = palette[i];
            var stops = new GradientStop[]
            {
                new(0.00f, new Color4(col.R, col.G, col.B, 0.62f)),
                new(0.35f, new Color4(col.R, col.G, col.B, 0.26f)),
                new(0.70f, new Color4(col.R, col.G, col.B, 0.07f)),
                new(1.00f, new Color4(col.R, col.G, col.B, 0.00f))
            };
            using var gsc = _d2dContext.CreateGradientStopCollection(stops);
            _lightGlowBrushes[i] = _d2dContext.CreateRadialGradientBrush(
                new RadialGradientBrushProperties(Vector2.Zero, Vector2.Zero, 24f, 24f), gsc);
        }
        _cachedLightTheme = _config.LightsTheme;
    }

    private void DrawChristmasLights(float width, float fade)
    {
        if (_d2dContext is null || _d2dFactory is null || _solidBrush is null) return;

        float t = _simulation.Elapsed;
        float brightness = _config.LightsBrightness * fade;

        // Catenary swags across top of monitor (cached wire PathGeometry)
        int swagCount = Math.Max(3, (int)MathF.Round(width / 320f));
        float swagW = width / swagCount;
        float sag = 17f;

        if (_lightsWirePath is null || MathF.Abs(_cachedLightsWidth - width) > 1f)
        {
            _lightsWirePath?.Dispose();
            _lightsWirePath = _d2dFactory.CreatePathGeometry();
            using (var sink = _lightsWirePath.Open())
            {
                sink.BeginFigure(new Vector2(0, 1.5f), FigureBegin.Hollow);
                for (int s = 0; s < swagCount; s++)
                {
                    float x0 = s * swagW;
                    float xMid = x0 + swagW * 0.5f;
                    float x1 = x0 + swagW;
                    sink.AddQuadraticBezier(new QuadraticBezierSegment
                    {
                        Point1 = new Vector2(xMid, sag * 1.85f),
                        Point2 = new Vector2(x1, 1.5f)
                    });
                }
                sink.EndFigure(FigureEnd.Open);
                sink.Close();
            }
            _cachedLightsWidth = width;
        }

        // Subtle evergreen garland wire
        _solidBrush.Color = new Color4(0.08f, 0.24f, 0.13f, 0.72f * fade);
        _d2dContext.DrawGeometry(_lightsWirePath, _solidBrush, 2.2f);

        var palette = GetLightPalette(_config.LightsTheme);
        EnsureLightGlowBrushes(palette);

        int bulbsPerSwag = 7;
        int idx = 0;
        for (int s = 0; s < swagCount; s++)
        {
            float x0 = s * swagW;
            for (int b = 0; b < bulbsPerSwag; b++)
            {
                float u = (b + 0.5f) / bulbsPerSwag;
                float bx = x0 + u * swagW;
                float oneMinusU = 1f - u;
                float by = oneMinusU * oneMinusU * 1.5f + 2f * oneMinusU * u * (sag * 1.85f) + u * u * 1.5f;

                int pIdx = idx % palette.Length;
                var col = palette[pIdx];
                float twinkle = 0.68f + 0.20f * MathF.Sin(t * 1.45f + idx * 0.95f) + 0.12f * MathF.Sin(t * 2.65f + idx * 2.15f);
                float glow = Math.Clamp(twinkle * brightness, 0.05f, 1.25f);

                // Socket cap
                _solidBrush.Color = new Color4(0.12f, 0.14f, 0.16f, 0.85f * fade);
                _d2dContext.FillRectangle(new RawRectF(bx - 1.6f, by - 0.5f, bx + 1.6f, by + 3.0f), _solidBrush);

                // Silky radial Gaussian bloom halo
                if (_lightGlowBrushes is not null)
                {
                    float haloR = 22f + 6f * twinkle;
                    var glowBrush = _lightGlowBrushes[pIdx];
                    var center = new Vector2(bx, by + 6.5f);
                    glowBrush.Center = center;
                    glowBrush.RadiusX = haloR;
                    glowBrush.RadiusY = haloR;
                    glowBrush.Opacity = glow;
                    _d2dContext.FillEllipse(new Ellipse(center, haloR, haloR), glowBrush);
                }

                // Bulb glass body
                _solidBrush.Color = new Color4(col.R, col.G, col.B, 0.95f * fade);
                _d2dContext.FillEllipse(new Ellipse(new Vector2(bx, by + 6.2f), 3.1f, 4.4f), _solidBrush);

                // White-hot filament core
                _solidBrush.Color = new Color4(1f, 1f, 0.96f, 0.90f * glow);
                _d2dContext.FillEllipse(new Ellipse(new Vector2(bx, by + 5.6f), 1.3f, 1.9f), _solidBrush);

                idx++;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeDirectX();
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }

    private void DisposeDirectX()
    {
        _dxReady = false;
        if (_lightGlowBrushes is not null)
        {
            foreach (var b in _lightGlowBrushes) b.Dispose();
            _lightGlowBrushes = null;
        }
        _lightsWirePath?.Dispose(); _lightsWirePath = null;
        _cachedLightsWidth = 0f;
        _cachedLightTheme = (LightTheme)(-1);
        _crystalBmp?.Dispose(); _crystalBmp = null;
        _clumpBmp?.Dispose(); _clumpBmp = null;
        _softFlakeBmp?.Dispose(); _softFlakeBmp = null;
        _frostBrush?.Dispose(); _frostBrush = null;
        _snowCrestBrush?.Dispose(); _snowCrestBrush = null;
        _snowBodyBrush?.Dispose(); _snowBodyBrush = null;
        _solidBrush?.Dispose(); _solidBrush = null;
        _targetBitmap?.Dispose(); _targetBitmap = null;
        _d2dContext?.Dispose(); _d2dContext = null;
        _d2dDevice?.Dispose(); _d2dDevice = null;
        _d2dFactory?.Dispose(); _d2dFactory = null;
        _dcompVisual?.Dispose(); _dcompVisual = null;
        _dcompTarget?.Dispose(); _dcompTarget = null;
        _dcompDevice?.Dispose(); _dcompDevice = null;
        _swapChain?.Dispose(); _swapChain = null;
        _dxgiFactory?.Dispose(); _dxgiFactory = null;
        _d3dDevice?.Dispose(); _d3dDevice = null;
    }
}
