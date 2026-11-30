using System.Globalization;
using System.Text;

namespace VIDEOit.Core.Editing;

public enum ExportMode
{
    /// <summary>Stream copy: no quality loss, seconds instead of minutes; every part starts at the keyframe before the cut.</summary>
    Fast,

    /// <summary>Re-encodes the kept parts: frame exact cuts (H.264 + AAC, hardware encoder when available).</summary>
    Exact
}

/// <summary>What the export needs to know about the source (from the player).</summary>
/// <summary>Filters applied on top of the cuts (edit panel, sound settings); any of them forces re-encoding.</summary>
public sealed record ExportEffects(string? Video, string? Audio)
{
    public bool IsEmpty => string.IsNullOrEmpty(Video) && string.IsNullOrEmpty(Audio);
}

public sealed record ExportSource(string Path, double Duration)
{
    public bool HasVideo { get; init; } = true;

    public bool HasAudio { get; init; } = true;

    public bool HasSubtitles { get; init; }

    /// <summary>Bits per second of the video stream (null = unknown, estimated from size and resolution).</summary>
    public double? VideoBitrate { get; init; }

    public long FileSize { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public double Fps { get; init; }
}

/// <summary>An H.264 encoder of the shipped ffmpeg.exe and the options VIDEOit uses with it.</summary>
public sealed record VideoEncoder(string Name, string Label, bool Hardware)
{
    /// <summary>
    /// Preferred first: the encoders of the graphics card (NVIDIA, AMD, Intel), then x264 (GPL build of ffmpeg.exe – best quality
    /// without a GPU, also on terminal servers), then Media Foundation and MPEG-4 Part 2 as last resorts for other builds.
    /// </summary>
    public static readonly IReadOnlyList<VideoEncoder> Candidates =
    [
        new("h264_nvenc", "NVIDIA NVENC", true),
        new("h264_amf", "AMD AMF", true),
        new("h264_qsv", "Intel Quick Sync", true),
        new("libx264", "x264", false),
        new("h264_mf", "Media Foundation", true),
        new("mpeg4", "MPEG-4 Part 2", false)
    ];

    public IReadOnlyList<string> Arguments(double bitrate)
    {
        var br = ((long)Math.Round(bitrate)).ToString(CultureInfo.InvariantCulture);
        var max = ((long)Math.Round(bitrate * 2)).ToString(CultureInfo.InvariantCulture);
        return Name switch
        {
            "h264_nvenc" => ["-c:v", Name, "-preset", "p5", "-rc", "vbr", "-cq", "21", "-b:v", br, "-maxrate", max, "-pix_fmt", "yuv420p"],
            "h264_amf" => ["-c:v", Name, "-quality", "quality", "-rc", "vbr_peak", "-b:v", br, "-maxrate", max, "-pix_fmt", "nv12"],
            "h264_qsv" => ["-c:v", Name, "-preset", "slower", "-b:v", br, "-maxrate", max, "-pix_fmt", "nv12"],
            "h264_mf" => ["-c:v", Name, "-b:v", br, "-pix_fmt", "nv12"],
            "libx264" => ["-c:v", Name, "-preset", "medium", "-crf", "19", "-pix_fmt", "yuv420p", "-threads", "0"],
            _ => ["-c:v", Name, "-b:v", br, "-pix_fmt", "yuv420p"]
        };
    }
}

/// <summary>One ffmpeg.exe call. <see cref="Duration"/> is the media time it writes (progress).</summary>
public sealed record FfmpegJob(IReadOnlyList<string> Arguments, double Duration);

/// <summary>Everything an export does: helper files to write first, calls in order, temporary files to delete afterwards.</summary>
public sealed record ExportPlan(string Output, IReadOnlyList<FfmpegJob> Jobs)
{
    public IReadOnlyDictionary<string, string> Files { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<string> TempFiles { get; init; } = [];

    public double TotalDuration => Jobs.Sum(j => j.Duration);
}

/// <summary>
/// Turns kept ranges into ffmpeg.exe calls. Fast: one stream-copy call per range (input seeking: the part starts at the keyframe
/// before the cut) and – for several ranges – a concat of the parts. Exact: one call that trims and joins with filters and
/// re-encodes video (H.264) and audio (AAC); only the first video and audio stream are kept.
/// </summary>
public static class ExportPlanner
{
    private static readonly HashSet<string> ExactContainers = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".m4v", ".mov", ".mkv" };

    /// <summary>Common start of every call: quiet, machine-readable progress on stdout, never asks.</summary>
    public static readonly IReadOnlyList<string> Common = ["-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-progress", "pipe:1", "-nostats"];

    /// <summary>Extension of the result: fast keeps the container; exact writes H.264, so containers that cannot hold it become MP4.</summary>
    public static string OutputExtension(string sourcePath, ExportMode mode)
    {
        var ext = System.IO.Path.GetExtension(sourcePath).ToLowerInvariant();
        if (mode == ExportMode.Exact && !ExactContainers.Contains(ext))
        {
            return ".mp4";
        }

        return string.IsNullOrEmpty(ext) ? ".mp4" : ext;
    }

    /// <summary>Target video bit rate for re-encoding: the source's, else estimated from size or resolution (1.5 – 60 Mbit/s).</summary>
    public static double TargetBitrate(ExportSource source)
    {
        double? estimate = source.VideoBitrate is > 0 ? source.VideoBitrate : null;
        if (estimate is null && source.FileSize > 0 && source.Duration > 0)
        {
            estimate = source.FileSize * 8.0 / source.Duration * 0.9;
        }

        if (estimate is null && source.Width > 0 && source.Height > 0)
        {
            estimate = source.Width * source.Height * Math.Max(source.Fps, 25) * 0.1;
        }

        return Math.Clamp(estimate ?? 8_000_000, 1_500_000, 60_000_000);
    }

    public static ExportPlan Build(ExportSource source, IReadOnlyList<(double Start, double End)> ranges, ExportMode mode, string output,
        string tempFolder, VideoEncoder? encoder = null, ExportEffects? effects = null)
    {
        effects = effects is { IsEmpty: false } ? effects : null;
        if (ranges.Count == 0)
        {
            throw new ArgumentException("Nothing to export.", nameof(ranges));
        }

        if (!source.HasVideo && !source.HasAudio)
        {
            throw new ArgumentException("The source has neither video nor audio.", nameof(source));
        }

        // Picture or sound changes cannot be stream-copied: they always re-encode.
        return mode == ExportMode.Fast && effects is null
            ? BuildFast(source, ranges, output, tempFolder)
            : BuildExact(source, ranges, output, encoder, effects);
    }

    private static string T(double seconds) => Math.Max(0, seconds).ToString("0.######", CultureInfo.InvariantCulture);

    private static List<string> ContainerOptions(string output)
    {
        var ext = System.IO.Path.GetExtension(output).ToLowerInvariant();
        return ext is ".mp4" or ".m4v" or ".mov" ? ["-movflags", "+faststart"] : [];
    }

    private static List<string> StreamMaps(ExportSource source, string output)
    {
        // Embedded subtitles are not taken over: a copied cue that crosses a cut keeps its full length and stretches the
        // container duration (black tail). External subtitle files next to the video stay untouched.
        return ["-map", "0:v?", "-map", "0:a?"];
    }

    private static ExportPlan BuildFast(ExportSource source, IReadOnlyList<(double Start, double End)> ranges, string output, string tempFolder)
    {
        var ext = System.IO.Path.GetExtension(output);
        if (ranges.Count == 1)
        {
            return new ExportPlan(output, [FastPart(source, ranges[0], output)]);
        }

        var jobs = new List<FfmpegJob>();
        var temps = new List<string>();
        var list = new StringBuilder();
        var id = Guid.NewGuid().ToString("N")[..8];
        for (var i = 0; i < ranges.Count; i++)
        {
            var part = System.IO.Path.Combine(tempFolder, $".~videoit-{id}-part{i:000}{ext}");
            temps.Add(part);
            jobs.Add(FastPart(source, ranges[i], part));
            list.Append("file '").Append(part.Replace("\\", "/").Replace("'", "'\\''")).Append("'\n");
        }

        var listFile = System.IO.Path.Combine(tempFolder, $".~videoit-{id}-parts.txt");
        temps.Add(listFile);
        var concat = new List<string>(Common) { "-f", "concat", "-safe", "0", "-i", listFile, "-map", "0", "-c", "copy" };
        concat.AddRange(ContainerOptions(output));
        concat.Add(output);
        // The concat call only copies – it is quick; count it like a small part for the progress.
        jobs.Add(new FfmpegJob(concat, Math.Min(5, ranges.Sum(r => r.End - r.Start) * 0.05)));
        return new ExportPlan(output, jobs) { Files = new Dictionary<string, string> { [listFile] = list.ToString() }, TempFiles = temps };
    }

    private static FfmpegJob FastPart(ExportSource source, (double Start, double End) range, string output)
    {
        var args = new List<string>(Common);
        if (range.Start > 0.0005)
        {
            // A hair after the cut: a keyframe exactly at the cut is used instead of the one before it (container index rounding).
            args.AddRange(["-ss", T(range.Start + 0.01)]);
        }

        if (range.End < source.Duration - 0.0005)
        {
            args.AddRange(["-to", T(range.End)]);
        }

        args.AddRange(["-i", source.Path]);
        args.AddRange(StreamMaps(source, output));
        args.AddRange(["-c", "copy", "-avoid_negative_ts", "make_zero", "-map_metadata", "0", "-map_chapters", "-1"]);
        args.AddRange(ContainerOptions(output));
        args.Add(output);
        return new FfmpegJob(args, range.End - range.Start);
    }

    private static ExportPlan BuildExact(ExportSource source, IReadOnlyList<(double Start, double End)> ranges, string output, VideoEncoder? encoder,
        ExportEffects? effects = null)
    {
        encoder ??= VideoEncoder.Candidates[^1];
        var graph = new StringBuilder();
        var n = ranges.Count;
        for (var i = 0; i < n; i++)
        {
            var (s, e) = ranges[i];
            if (source.HasVideo)
            {
                graph.Append($"[0:v:0]trim=start={T(s)}:end={T(e)},setpts=PTS-STARTPTS[v{i}];");
            }

            if (source.HasAudio)
            {
                graph.Append($"[0:a:0]atrim=start={T(s)}:end={T(e)},asetpts=PTS-STARTPTS[a{i}];");
            }
        }

        for (var i = 0; i < n; i++)
        {
            if (source.HasVideo)
            {
                graph.Append($"[v{i}]");
            }

            if (source.HasAudio)
            {
                graph.Append($"[a{i}]");
            }
        }

        var v = source.HasVideo ? 1 : 0;
        var a = source.HasAudio ? 1 : 0;
        graph.Append($"concat=n={n}:v={v}:a={a}");
        if (source.HasVideo)
        {
            graph.Append("[v]");
        }

        if (source.HasAudio)
        {
            graph.Append("[a]");
        }

        var videoOut = "[v]";
        var audioOut = "[a]";
        if (source.HasVideo && !string.IsNullOrEmpty(effects?.Video))
        {
            graph.Append(";[v]").Append(effects.Video).Append("[vfx]");
            videoOut = "[vfx]";
        }

        if (source.HasAudio && !string.IsNullOrEmpty(effects?.Audio))
        {
            graph.Append(";[a]").Append(effects.Audio).Append("[afx]");
            audioOut = "[afx]";
        }

        var args = new List<string>(Common) { "-i", source.Path, "-filter_complex", graph.ToString() };
        if (source.HasVideo)
        {
            args.AddRange(["-map", videoOut]);
            args.AddRange(encoder.Arguments(TargetBitrate(source)));
        }

        if (source.HasAudio)
        {
            args.AddRange(["-map", audioOut, "-c:a", "aac", "-b:a", "192k"]);
        }

        args.AddRange(["-map_metadata", "0", "-map_chapters", "-1"]);
        args.AddRange(ContainerOptions(output));
        args.Add(output);
        return new ExportPlan(output, [new FfmpegJob(args, ranges.Sum(r => r.End - r.Start))]);
    }

    /// <summary>Reads "out_time_us=…" / "out_time_ms=…" (both microseconds in ffmpeg) from a -progress line; seconds or null.</summary>
    /// <summary>Length, size of the first video stream and stream kinds from ffmpeg's "-i" summary (stderr).</summary>
    public static (double Duration, int Width, int Height, bool HasVideo, bool HasAudio) ParseProbe(string text)
    {
        double duration = 0;
        var d = System.Text.RegularExpressions.Regex.Match(text, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
        if (d.Success)
        {
            duration = int.Parse(d.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 + int.Parse(d.Groups[2].Value, CultureInfo.InvariantCulture) * 60 +
                       double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture);
        }

        int w = 0, h = 0;
        var video = System.Text.RegularExpressions.Regex.Match(text, @"Stream #[^\n]*Video:[^\n]*?\b(\d{2,5})x(\d{2,5})\b");
        if (video.Success)
        {
            w = int.Parse(video.Groups[1].Value, CultureInfo.InvariantCulture);
            h = int.Parse(video.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        var hasVideo = System.Text.RegularExpressions.Regex.IsMatch(text, @"Stream #[^\n]*Video:(?![^\n]*\(attached pic\))");
        var hasAudio = text.Contains("Audio:", StringComparison.Ordinal);
        return (duration, w, h, hasVideo, hasAudio);
    }

    public static double? ParseProgress(string? line)
    {
        if (line is null)
        {
            return null;
        }

        foreach (var key in new[] { "out_time_us=", "out_time_ms=" })
        {
            if (line.StartsWith(key, StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(key.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
            {
                return us / 1_000_000.0;
            }
        }

        return null;
    }
}
