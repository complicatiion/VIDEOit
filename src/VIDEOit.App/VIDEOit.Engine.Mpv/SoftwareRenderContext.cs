using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace VIDEOit.Engine.Mpv;

/// <summary>
/// Video output without GPU (libmpv render API "sw"): libmpv scales and converts every frame into a BGRX buffer on its own render
/// thread; the UI copies the newest finished buffer into a bitmap. Used on terminal servers (RDP/ICA without GPU), with the
/// setting "Software" and as fallback when OpenGL is not available. Two buffers: libmpv writes the back buffer while the UI reads
/// the front one – they are swapped under a lock, so the UI never sees a half-written frame.
/// </summary>
public sealed unsafe class SoftwareRenderContext : IDisposable
{
    private readonly MpvPlayer _player;
    private readonly object _swap = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private readonly GCHandle _self;
    private IntPtr _render;
    private volatile bool _disposed;
    private volatile int _targetWidth, _targetHeight;
    private Buffer? _front, _back;
    private long _frameNumber;

    private sealed class Buffer : IDisposable
    {
        public Buffer(int width, int height)
        {
            Width = width;
            Height = height;
            // 64-byte aligned rows and start address: libmpv's fast paths (and SIMD copies) need it.
            Stride = (width * 4 + 63) & ~63;
            Bytes = (nuint)Stride * (nuint)height;
            Pointer = (IntPtr)NativeMemory.AlignedAlloc(Bytes, 64);
        }

        public int Width { get; }

        public int Height { get; }

        public int Stride { get; }

        public nuint Bytes { get; }

        public IntPtr Pointer { get; private set; }

        public long Frame { get; set; }

        public void Dispose()
        {
            if (Pointer != IntPtr.Zero)
            {
                NativeMemory.AlignedFree((void*)Pointer);
                Pointer = IntPtr.Zero;
            }
        }
    }

    public SoftwareRenderContext(MpvPlayer player)
    {
        _player = player;
        _self = GCHandle.Alloc(this);
        var api = Marshal.StringToCoTaskMemUTF8("sw");
        try
        {
            var parameters = stackalloc MpvNative.RenderParam[]
            {
                new(MpvNative.RenderParamApiType, api),
                new(MpvNative.RenderParamInvalid, IntPtr.Zero)
            };
            IntPtr render;
            var result = MpvNative.RenderContextCreate(&render, player.Handle, parameters);
            if (result < 0)
            {
                _self.Free();
                throw new InvalidOperationException("Software render context: " + MpvNative.Error(result));
            }

            _render = render;
        }
        finally
        {
            Marshal.FreeCoTaskMem(api);
        }

        MpvNative.RenderContextSetUpdateCallback(_render, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&OnUpdate, GCHandle.ToIntPtr(_self));
        _thread = new Thread(RenderLoop) { IsBackground = true, Name = "mpv software render", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        player.OnRenderAttached();
    }

    /// <summary>A new frame is ready in <see cref="CopyLatest"/> (raised on the render thread).</summary>
    public event Action? FrameReady;

    /// <summary>Frames rendered so far (diagnostics, tests).</summary>
    public long FramesRendered => Interlocked.Read(ref _frameNumber);

    /// <summary>Size the frames are rendered at (the video keeps its aspect ratio inside, with black bars). 0 = nothing.</summary>
    public void SetTargetSize(int width, int height)
    {
        width = Math.Clamp(width, 0, 8192);
        height = Math.Clamp(height, 0, 8192);
        if (width == _targetWidth && height == _targetHeight)
        {
            return;
        }

        _targetWidth = width;
        _targetHeight = height;
        _signal.Set();
    }

    /// <summary>Asks for a new frame even without a change in the video (paused video, resized window).</summary>
    public void Invalidate() => _signal.Set();

    /// <summary>
    /// Copies the newest frame into <paramref name="destination"/> (BGRA, opaque). Returns false when there is no frame yet or the
    /// sizes differ (the caller then recreates its bitmap with <see cref="LatestSize"/>).
    /// </summary>
    public bool CopyLatest(IntPtr destination, int width, int height, int stride, out long frame)
    {
        lock (_swap)
        {
            frame = 0;
            if (_front is not { } f || f.Width != width || f.Height != height || f.Pointer == IntPtr.Zero)
            {
                return false;
            }

            frame = f.Frame;
            var row = width * 4;
            if (stride == f.Stride)
            {
                System.Buffer.MemoryCopy((void*)f.Pointer, (void*)destination, (long)stride * height, (long)f.Stride * height);
            }
            else
            {
                for (var y = 0; y < height; y++)
                {
                    System.Buffer.MemoryCopy((byte*)f.Pointer + (long)y * f.Stride, (byte*)destination + (long)y * stride, stride, row);
                }
            }

            return true;
        }
    }

    /// <summary>Size of the newest finished frame (0×0 before the first).</summary>
    public (int Width, int Height) LatestSize
    {
        get
        {
            lock (_swap)
            {
                return _front is null ? (0, 0) : (_front.Width, _front.Height);
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdate(IntPtr ctx)
    {
        // Called by libmpv on one of its threads: no libmpv calls allowed here, only wake the render thread.
        if (GCHandle.FromIntPtr(ctx).Target is SoftwareRenderContext self && !self._disposed)
        {
            self._signal.Set();
        }
    }

    private void RenderLoop()
    {
        var lastWidth = 0;
        var lastHeight = 0;
        var format = Marshal.StringToCoTaskMemUTF8("bgr0");
        // Allocated once: stackalloc inside the loop would grow the stack with every frame.
        var size = stackalloc int[2];
        nuint stride = 0;
        var parameters = stackalloc MpvNative.RenderParam[5];
        try
        {
            while (!_disposed)
            {
                _signal.WaitOne(250);
                if (_disposed)
                {
                    break;
                }

                var flags = MpvNative.RenderContextUpdate(_render);
                var w = _targetWidth;
                var h = _targetHeight;
                var sizeChanged = w != lastWidth || h != lastHeight;
                if (w <= 0 || h <= 0 || ((flags & MpvNative.RenderUpdateFrame) == 0 && !sizeChanged))
                {
                    continue;
                }

                if (_back is null || _back.Width != w || _back.Height != h)
                {
                    _back?.Dispose();
                    _back = new Buffer(w, h);
                }

                size[0] = w;
                size[1] = h;
                stride = (nuint)_back.Stride;
                parameters[0] = new(MpvNative.RenderParamSwSize, (IntPtr)size);
                parameters[1] = new(MpvNative.RenderParamSwFormat, format);
                parameters[2] = new(MpvNative.RenderParamSwStride, (IntPtr)(&stride));
                parameters[3] = new(MpvNative.RenderParamSwPointer, _back.Pointer);
                parameters[4] = new(MpvNative.RenderParamInvalid, IntPtr.Zero);
                if (MpvNative.RenderContextRender(_render, parameters) < 0)
                {
                    continue;
                }

                lastWidth = w;
                lastHeight = h;
                lock (_swap)
                {
                    _back.Frame = Interlocked.Increment(ref _frameNumber);
                    (_front, _back) = (_back, _front);
                }

                FrameReady?.Invoke();
            }
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Error("Software render loop", e);
        }
        finally
        {
            Marshal.FreeCoTaskMem(format);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _signal.Set();
        _thread.Join(2000);
        _player.OnRenderDetached();
        if (_render != IntPtr.Zero)
        {
            MpvNative.RenderContextSetUpdateCallback(_render, IntPtr.Zero, IntPtr.Zero);
            MpvNative.RenderContextFree(_render);
            _render = IntPtr.Zero;
        }

        lock (_swap)
        {
            _front?.Dispose();
            _back?.Dispose();
            _front = _back = null;
        }

        _self.Free();
        _signal.Dispose();
    }
}
