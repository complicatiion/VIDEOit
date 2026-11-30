using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Gallery;

namespace VIDEOit.Engine.Mpv;

/// <summary>
/// Single frames through ffmpeg.exe in a separate, low-priority process: gallery and filmstrip thumbnails (JPEG) and black-bar
/// detection. A broken file can hang or crash ffmpeg – never the player; every call has a timeout.
/// </summary>
public static partial class FfmpegFrames
{
    [GeneratedRegex(@"Duration:\s*(\d+):(\d\d):(\d\d(?:\.\d+)?)")]
    private static partial Regex DurationPattern();

    [GeneratedRegex(@"Stream #\d+:\d+.*?Video:.*?(\d{2,5})x(\d{2,5})")]
    private static partial Regex SizePattern();

    /// <summary>Thumbnail of <paramref name="path"/>, <paramref name="width"/> pixels wide: a frame at 10 % (max. 30 s), else the first frame.</summary>
    public static async Task<CachedThumbnail?> ThumbnailAsync(string path, int width, CancellationToken token, TimeSpan? timeout = null)
    {
        var exe = FfmpegTool.Locate();
        if (exe is null || !File.Exists(path))
        {
            return null;
        }

        var limit = timeout ?? TimeSpan.FromSeconds(20);
        double duration = 0;
        int w = 0, h = 0;
        foreach (var at in new double?[] { 8, null, 0 })
        {
            var seek = at ?? Math.Clamp(duration * 0.1, 0, 30);
            if (at is null && duration <= 0)
            {
                continue;
            }

            var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "info", "-threads", "1" };
            if (seek > 0)
            {
                args.AddRange(["-ss", seek.ToString("0.###", CultureInfo.InvariantCulture)]);
            }

            args.AddRange(["-i", path, "-map", "0:v:0", "-frames:v", "1", "-an", "-sn",
                "-vf", $"scale={width}:-2:flags=bilinear", "-c:v", "mjpeg", "-q:v", "5", "-f", "image2pipe", "pipe:1"]);
            var (jpeg, log) = await RunAsync(exe, args, limit, token).ConfigureAwait(false);
            if (DurationPattern().Match(log) is { Success: true } m)
            {
                duration = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60 +
                           double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            }

            if (SizePattern().Match(log) is { Success: true } s)
            {
                w = int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture);
                h = int.Parse(s.Groups[2].Value, CultureInfo.InvariantCulture);
            }

            if (jpeg.Length > 0)
            {
                return new CachedThumbnail(jpeg, duration, w, h);
            }

            if (at == 8 && duration > 0 && duration < 8)
            {
                // Short clip: the next try uses 10 % of its length.
                continue;
            }
        }

        return null;
    }

    /// <summary>Black bars: ffmpeg cropdetect over a few seconds around <paramref name="at"/>; the crop in source pixels or null.</summary>
    public static async Task<PixelRect?> DetectBlackBarsAsync(string path, double at, CancellationToken token)
    {
        var exe = FfmpegTool.Locate();
        if (exe is null)
        {
            return null;
        }

        var args = new List<string>
        {
            "-hide_banner", "-nostdin", "-loglevel", "info", "-ss", Math.Max(0, at).ToString("0.###", CultureInfo.InvariantCulture), "-i", path,
            "-map", "0:v:0", "-t", "4", "-an", "-sn", "-vf", "cropdetect=limit=24:round=2:reset=0", "-f", "null", "-"
        };
        var (_, log) = await RunAsync(exe, args, TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        return VideoAdjustments.ParseCropDetect(log);
    }

    private static async Task<(byte[] Output, string Log)> RunAsync(string exe, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken token)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath()
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        var log = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { } line && log.Length < 64_000)
            {
                lock (log)
                {
                    log.AppendLine(line);
                }
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("FfmpegFrames:129", caught);
            return ([], "");
        }

        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("FfmpegFrames:138", caught);
        }

        process.BeginErrorReadLine();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(timeout);
        var buffer = new MemoryStream();
        try
        {
            await process.StandardOutput.BaseStream.CopyToAsync(buffer, cts.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("FfmpegFrames:157", caught);
            }

            return ([], "");
        }

        lock (log)
        {
            return (process.ExitCode == 0 ? buffer.ToArray() : [], log.ToString());
        }
    }
}
