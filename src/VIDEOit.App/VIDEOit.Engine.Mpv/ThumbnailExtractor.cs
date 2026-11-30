namespace VIDEOit.Engine.Mpv;

/// <summary>One small frame for the timeline (BGRA, opaque).</summary>
public sealed record Thumbnail(double Time, int Width, int Height, byte[] Pixels);

/// <summary>
/// Frames for the trim timeline from a second, silent libmpv instance with the software renderer: keyframe seeks (fast),
/// no sound, no hardware decoding, small size. Runs on a background thread and stops when cancelled; the player of the window
/// is not touched.
/// </summary>
public static class ThumbnailExtractor
{
    public static async Task ExtractAsync(string path, IReadOnlyList<double> times, int width, int height, Action<int, Thumbnail> onThumbnail,
        CancellationToken token)
    {
        if (times.Count == 0 || width <= 0 || height <= 0)
        {
            return;
        }

        // No token for Task.Run: a cancel ends Extract quietly instead of throwing through the thread pool.
        await Task.Run(() => Extract(path, times, width, height, onThumbnail, token)).ConfigureAwait(false);
    }

    private static void Extract(string path, IReadOnlyList<double> times, int width, int height, Action<int, Thumbnail> onThumbnail, CancellationToken token)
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
        using var frame = new AutoResetEvent(false);
        render.FrameReady += () => frame.Set();
        render.SetTargetSize(width, height);
        player.SelectAudio(null);
        player.Open(path, times[0], paused: true);
        if (!Wait(() => player.IsLoaded || player.LastError is not null, 8000, token) || !player.IsLoaded || !player.HasVideo)
        {
            return;
        }

        // Rotation flag (phone videos) as filter – the video output never rotates (see MpvPlayer options).
        if (Core.Editing.VideoAdjustments.RotationFilter(player.FileRotation) is { } turn)
        {
            player.SetVideoFilters("@viadjust:lavfi=[" + turn + "]");
        }

        var stride = width * 4;
        for (var i = 0; i < times.Count; i++)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            var before = render.FramesRendered;
            if (i > 0)
            {
                player.Seek(times[i], MpvPlayer.SeekMode.Keyframe);
            }

            // The frame after the seek: wait for seeking to end and a newer rendered frame.
            Wait(() => render.FramesRendered > before && !player.IsSeeking, 3000, token);
            Thread.Sleep(15);
            var pixels = new byte[stride * height];
            unsafe
            {
                fixed (byte* p = pixels)
                {
                    if (!render.CopyLatest((IntPtr)p, width, height, stride, out _))
                    {
                        continue;
                    }
                }
            }

            onThumbnail(i, new Thumbnail(times[i], width, height, pixels));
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
}
