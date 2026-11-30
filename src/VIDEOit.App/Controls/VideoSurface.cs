using Avalonia;
using VIDEOit.Core.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using VIDEOit.Engine.Mpv;

namespace VIDEOit.App.Controls;

/// <summary>Which output a <see cref="VideoSurface"/> uses.</summary>
public enum VideoOutputMode
{
    None,
    OpenGl,
    Software
}

/// <summary>
/// Shows the video of a <see cref="MpvPlayer"/>. GPU first (OpenGL through Avalonia – on Windows ANGLE/Direct3D 11): libmpv draws
/// into the control's framebuffer and the window composes it with everything on top (control bar, OSD, menus – no "airspace"
/// problems like with a native child window). Software output on terminal servers, with the setting "Software" and automatically
/// when no OpenGL context can be created. Child controls are not hit-test visible: clicks go to the window.
/// </summary>
public sealed class VideoSurface : Panel
{
    public static readonly StyledProperty<MpvPlayer?> PlayerProperty = AvaloniaProperty.Register<VideoSurface, MpvPlayer?>(nameof(Player));

    private Control? _view;
    private DispatcherTimer? _glWatchdog;

    static VideoSurface()
    {
        BackgroundProperty.OverrideDefaultValue<VideoSurface>(Brushes.Black);
    }

    public MpvPlayer? Player
    {
        get => GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    /// <summary>Software output from the start (setting, remote session).</summary>
    public bool PreferSoftware { get; set; }

    /// <summary>Largest rendered height of the software output (0 = window size).</summary>
    public int SoftwareMaxHeight { get; set; } = 1080;

    public VideoOutputMode Mode { get; private set; }

    /// <summary>Output chosen or changed (fallback from OpenGL to software: the reason when OpenGL failed unexpectedly, else null).</summary>
    public event Action<VideoOutputMode, string?>? ModeChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlayerProperty)
        {
            Rebuild();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_view is null)
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        if (VisualRoot is null || Player is not { } player || _view is not null)
        {
            return;
        }

        if (PreferSoftware)
        {
            UseSoftware(player, null);
            return;
        }

        // Window drawn in software (setting "draw with the GPU" off, no GPU, headless): there is no OpenGL to share – go
        // straight to the software output instead of waiting for the watchdog.
        CheckOpenGlAsync(player).Forget("CheckOpenGlAsync");
        var gl = new GlVideoView(player);
        gl.Failed += reason => Dispatcher.UIThread.Post(() => FallBack(gl, reason));
        gl.Ready += () => Dispatcher.UIThread.Post(() =>
        {
            _glWatchdog?.Stop();
            SetMode(VideoOutputMode.OpenGl, null);
        });
        _view = gl;
        Children.Add(gl);

        // No OpenGL context at all (software rendering of the window, broken driver): Avalonia never calls the init – fall back.
        _glWatchdog = new DispatcherTimer(TimeSpan.FromSeconds(2.5), DispatcherPriority.Background, (_, _) =>
        {
            _glWatchdog?.Stop();
            if (Mode == VideoOutputMode.None && ReferenceEquals(_view, gl) && !gl.ContextCreated)
            {
                FallBack(gl, "no OpenGL context", expected: true);
            }
        });
        _glWatchdog.Start();
    }

    private async Task CheckOpenGlAsync(MpvPlayer player)
    {
        try
        {
            if (ElementComposition.GetElementVisual(this) is not { } visual)
            {
                return;
            }

            var feature = await visual.Compositor.TryGetRenderInterfaceFeature(typeof(IOpenGlTextureSharingRenderInterfaceContextFeature));
            if (feature is null && _view is GlVideoView gl && !gl.ContextCreated)
            {
                FallBack(gl, "no OpenGL in this renderer", expected: true);
            }
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Warn("OpenGL check", e);
        }
    }

    private void FallBack(GlVideoView gl, string reason, bool expected = false)
    {
        if (!ReferenceEquals(_view, gl) || Player is not { } player)
        {
            return;
        }

        VIDEOit.Core.Diagnostics.Log.Warn("OpenGL video output not available, using software: " + reason);
        Children.Remove(gl);
        _view = null;
        UseSoftware(player, expected ? null : reason);
        // A file opened in the meantime lost its video output with the failed context.
        player.Reload();
    }

    private void UseSoftware(MpvPlayer player, string? reason)
    {
        var sw = new SoftwareVideoView(player) { MaxRenderHeight = SoftwareMaxHeight };
        _view = sw;
        Children.Add(sw);
        SetMode(VideoOutputMode.Software, reason);
    }

    private void SetMode(VideoOutputMode mode, string? reason)
    {
        if (Mode == mode)
        {
            return;
        }

        Mode = mode;
        ModeChanged?.Invoke(mode, reason);
    }

    /// <summary>Frees the render context (before the player is disposed). The software view does it at once; OpenGL on detach.</summary>
    public void Release()
    {
        _glWatchdog?.Stop();
        if (_view is SoftwareVideoView sw)
        {
            sw.Release();
        }

        if (_view is not null)
        {
            Children.Remove(_view);
            _view = null;
        }
    }
}

/// <summary>OpenGL output: libmpv renders into the framebuffer Avalonia gives this control.</summary>
internal sealed class GlVideoView : OpenGlControlBase
{
    private readonly MpvPlayer _player;
    private OpenGlRenderContext? _context;
    private bool _requested;

    public GlVideoView(MpvPlayer player)
    {
        _player = player;
        IsHitTestVisible = false;
    }

    public bool ContextCreated { get; private set; }

    public event Action? Ready;

    public event Action<string>? Failed;

    protected override void OnOpenGlInit(GlInterface gl)
    {
        ContextCreated = true;
        try
        {
            _context = new OpenGlRenderContext(_player, gl.GetProcAddress);
            _context.UpdateRequested += () =>
            {
                // libmpv thread: only schedule. One pending request is enough.
                if (!_requested)
                {
                    _requested = true;
                    Dispatcher.UIThread.Post(() =>
                    {
                        _requested = false;
                        RequestNextFrameRendering();
                    }, DispatcherPriority.Render);
                }
            };
            Ready?.Invoke();
        }
        catch (Exception e)
        {
            _context = null;
            Failed?.Invoke(e.Message);
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _context?.Dispose();
        _context = null;
    }

    protected override void OnOpenGlLost()
    {
        _context = null;
        Failed?.Invoke("OpenGL context lost");
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_context is null)
        {
            return;
        }

        var scale = VisualRoot?.RenderScaling ?? 1;
        var w = Math.Max(1, (int)Math.Round(Bounds.Width * scale));
        var h = Math.Max(1, (int)Math.Round(Bounds.Height * scale));
        // Avalonia composes the framebuffer like a GL surface (origin bottom left): libmpv draws flipped.
        _context.Render(fb, w, h, flipY: true);
        _context.ReportSwap();
    }
}

/// <summary>Software output: frames from libmpv's CPU renderer, copied into a bitmap and scaled to the control.</summary>
internal sealed class SoftwareVideoView : Control
{
    private readonly MpvPlayer _player;
    private SoftwareRenderContext? _context;
    private WriteableBitmap? _bitmap;
    private int _pending;
    private long _shown;

    public SoftwareVideoView(MpvPlayer player)
    {
        _player = player;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public int MaxRenderHeight { get; set; }

    /// <summary>Frames shown so far (diagnostics, smoke test).</summary>
    public long FramesShown => _shown;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_context is null && !_player.IsDisposed)
        {
            _context = new SoftwareRenderContext(_player);
            _context.FrameReady += OnFrameReady;
            UpdateTargetSize();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Release();
    }

    public void Release()
    {
        if (_context is { } c)
        {
            _context = null;
            c.FrameReady -= OnFrameReady;
            c.Dispose();
        }

        _bitmap?.Dispose();
        _bitmap = null;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateTargetSize();
    }

    private void UpdateTargetSize()
    {
        if (_context is null)
        {
            return;
        }

        var scale = VisualRoot?.RenderScaling ?? 1;
        var w = Bounds.Width * scale;
        var h = Bounds.Height * scale;
        if (MaxRenderHeight > 0 && h > MaxRenderHeight)
        {
            // Smaller frames: less CPU for scaling and – in RDP/ICA sessions – less to transfer. The bitmap is stretched.
            w = w * MaxRenderHeight / h;
            h = MaxRenderHeight;
        }

        _context.SetTargetSize((int)Math.Round(w), (int)Math.Round(h));
    }

    private void OnFrameReady()
    {
        // Render thread: coalesce – while the UI has not taken the last frame, newer ones simply replace it.
        if (Interlocked.Exchange(ref _pending, 1) == 0)
        {
            Dispatcher.UIThread.Post(TakeFrame, DispatcherPriority.Render);
        }
    }

    private void TakeFrame()
    {
        Interlocked.Exchange(ref _pending, 0);
        if (_context is not { } c)
        {
            return;
        }

        var (w, h) = c.LatestSize;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        if (_bitmap is null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        using (var fb = _bitmap.Lock())
        {
            if (!c.CopyLatest(fb.Address, w, h, fb.RowBytes, out _))
            {
                return;
            }
        }

        _shown++;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_bitmap is { } b)
        {
            // Same aspect as the control (the black bars are part of the frame) – plain stretch, smooth when scaled.
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
            {
                context.DrawImage(b, new Rect(0, 0, b.PixelSize.Width, b.PixelSize.Height), new Rect(Bounds.Size));
            }
        }
    }
}
