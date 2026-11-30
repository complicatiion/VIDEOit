using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace VIDEOit.Engine.Mpv;

/// <summary>
/// GPU video output (libmpv render API "opengl"): libmpv draws straight into the framebuffer of the UI's OpenGL control
/// (Avalonia OpenGlControlBase – on Windows OpenGL ES through ANGLE/Direct3D 11). All calls except the constructor's
/// callbacks must come from the thread that owns the OpenGL context (the control's render callback).
/// </summary>
public sealed unsafe class OpenGlRenderContext : IDisposable
{
    private readonly Func<string, IntPtr> _getProcAddress;
    private readonly MpvPlayer _player;
    private readonly GCHandle _self;
    private IntPtr _render;
    private volatile bool _disposed;

    /// <param name="player">The player whose video is drawn.</param>
    /// <param name="getProcAddress">OpenGL function lookup of the UI's context.</param>
    public OpenGlRenderContext(MpvPlayer player, Func<string, IntPtr> getProcAddress)
    {
        _getProcAddress = getProcAddress;
        _player = player;
        _self = GCHandle.Alloc(this);
        var api = Marshal.StringToCoTaskMemUTF8("opengl");
        try
        {
            var init = new MpvNative.OpenGlInitParams
            {
                GetProcAddress = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&GetProc,
                GetProcAddressCtx = GCHandle.ToIntPtr(_self)
            };
            var advanced = 0;
            var parameters = stackalloc MpvNative.RenderParam[]
            {
                new(MpvNative.RenderParamApiType, api),
                new(MpvNative.RenderParamOpenGlInitParams, (IntPtr)(&init)),
                new(MpvNative.RenderParamAdvancedControl, (IntPtr)(&advanced)),
                new(MpvNative.RenderParamInvalid, IntPtr.Zero)
            };
            IntPtr render;
            var result = MpvNative.RenderContextCreate(&render, player.Handle, parameters);
            if (result < 0)
            {
                _self.Free();
                throw new InvalidOperationException("OpenGL render context: " + MpvNative.Error(result));
            }

            _render = render;
        }
        finally
        {
            Marshal.FreeCoTaskMem(api);
        }

        MpvNative.RenderContextSetUpdateCallback(_render, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&OnUpdate, GCHandle.ToIntPtr(_self));
        player.OnRenderAttached();
    }

    /// <summary>libmpv has a new frame (or needs a redraw). Raised on a libmpv thread: only schedule a render, nothing else.</summary>
    public event Action? UpdateRequested;

    /// <summary>Draws the current frame into the framebuffer <paramref name="fbo"/> (size in pixels).</summary>
    public void Render(int fbo, int width, int height, bool flipY = true)
    {
        if (_disposed || _render == IntPtr.Zero || width <= 0 || height <= 0)
        {
            return;
        }

        MpvNative.RenderContextUpdate(_render);
        var target = new MpvNative.OpenGlFbo { Fbo = fbo, W = width, H = height, InternalFormat = 0 };
        var flip = flipY ? 1 : 0;
        var block = 0;
        var parameters = stackalloc MpvNative.RenderParam[]
        {
            new(MpvNative.RenderParamOpenGlFbo, (IntPtr)(&target)),
            new(MpvNative.RenderParamFlipY, (IntPtr)(&flip)),
            new(MpvNative.RenderParamBlockForTargetTime, (IntPtr)(&block)),
            new(MpvNative.RenderParamInvalid, IntPtr.Zero)
        };
        MpvNative.RenderContextRender(_render, parameters);
    }

    /// <summary>Tells libmpv the frame is on screen (better frame timing).</summary>
    public void ReportSwap()
    {
        if (!_disposed && _render != IntPtr.Zero)
        {
            MpvNative.RenderContextReportSwap(_render);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetProc(IntPtr ctx, IntPtr name)
    {
        try
        {
            return GCHandle.FromIntPtr(ctx).Target is OpenGlRenderContext self ? self._getProcAddress(MpvNative.Utf8(name)) : IntPtr.Zero;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("OpenGlRenderContext:102", caught);
            return IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdate(IntPtr ctx)
    {
        try
        {
            if (GCHandle.FromIntPtr(ctx).Target is OpenGlRenderContext { _disposed: false } self)
            {
                self.UpdateRequested?.Invoke();
            }
        }
        catch (Exception caught)
        {
            // Never let an exception cross into libmpv.
            VIDEOit.Core.Diagnostics.Log.Debug("OpenGlRenderContext:118", caught);
        }
    }

    /// <summary>Must run on the OpenGL thread with the context current (OnOpenGlDeinit).</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _player.OnRenderDetached();
        if (_render != IntPtr.Zero)
        {
            MpvNative.RenderContextSetUpdateCallback(_render, IntPtr.Zero, IntPtr.Zero);
            MpvNative.RenderContextFree(_render);
            _render = IntPtr.Zero;
        }

        _self.Free();
    }
}
