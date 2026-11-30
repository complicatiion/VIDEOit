namespace VIDEOit.Engine.Mpv;

/// <summary>
/// Frames for the seek bar hover: a second, silent libmpv instance (software renderer, no hardware decoding) that stays open for the
/// current file and seeks to keyframes. Requests are coalesced – only the newest time is decoded – so moving the mouse fast never
/// queues up work. The window's player is not touched.
/// </summary>
public sealed class HoverPreview : IDisposable
{
    private readonly string _path;
    private readonly int _width;
    private readonly int _height;
    private readonly AutoResetEvent _wake = new(false);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _thread;
    private double _requested = double.NaN;

    public HoverPreview(string path, int width, int height)
    {
        _path = path;
        _width = Math.Max(16, width & ~1);
        _height = Math.Max(16, height & ~1);
        _thread = new Thread(Run) { IsBackground = true, Name = "VIDEOit hover preview", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public string Path => _path;

    /// <summary>A frame is ready (raised on the worker thread).</summary>
    public event Action<Thumbnail>? FrameReady;

    /// <summary>Asks for the frame at <paramref name="seconds"/>; an older request that is not done yet is dropped.</summary>
    public void Request(double seconds)
    {
        Interlocked.Exchange(ref _requested, seconds);
        _wake.Set();
    }

    private void Run()
    {
        var token = _cts.Token;
        try
        {
            using var player = new MpvPlayer(new PlayerOptions
            {
                AudioOutput = "null",
                HardwareDecoding = false,
                SoftwareOutput = true,
                AutoLoadSubtitles = false,
                Mute = true,
                CacheMB = 16,
                LogLevel = null
            });
            using var render = new SoftwareRenderContext(player);
            render.SetTargetSize(_width, _height);
            player.SelectAudio(null);
            player.SelectSubtitle(null);
            player.Open(_path, 0, paused: true);
            if (!Wait(() => player.IsLoaded || player.LastError is not null, 8000, token) || !player.IsLoaded || !player.HasVideo)
            {
                return;
            }

            if (Core.Editing.VideoAdjustments.RotationFilter(player.FileRotation) is { } turn)
            {
                player.SetVideoFilters("@viadjust:lavfi=[" + turn + "]");
            }

            var stride = _width * 4;
            var last = double.NaN;
            while (!token.IsCancellationRequested)
            {
                _wake.WaitOne(500);
                var time = Interlocked.Exchange(ref _requested, double.NaN);
                if (double.IsNaN(time) || Math.Abs(time - last) < 0.25)
                {
                    continue;
                }

                last = time;
                var before = render.FramesRendered;
                player.Seek(time, MpvPlayer.SeekMode.Keyframe);
                Wait(() => render.FramesRendered > before && !player.IsSeeking, 1500, token);
                if (!double.IsNaN(Volatile.Read(ref _requested)))
                {
                    // A newer request arrived while decoding: skip this frame.
                    continue;
                }

                var pixels = new byte[stride * _height];
                unsafe
                {
                    fixed (byte* p = pixels)
                    {
                        if (!render.CopyLatest((IntPtr)p, _width, _height, stride, out _))
                        {
                            continue;
                        }
                    }
                }

                FrameReady?.Invoke(new Thumbnail(time, _width, _height, pixels));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Core.Diagnostics.Log.Warn("Hover preview: " + e.Message);
        }
    }

    private static bool Wait(Func<bool> condition, int ms, CancellationToken token)
    {
        var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until)
        {
            if (token.IsCancellationRequested)
            {
                return false;
            }

            if (condition())
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return condition();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _wake.Set();
        if (!_thread.Join(1500))
        {
            Core.Diagnostics.Log.Info("Hover preview: worker still busy, left in the background");
        }

        _cts.Dispose();
    }
}
