using System.Globalization;

namespace VIDEOit.Core.Editing;

/// <summary>Targets of the converter.</summary>
public enum ConvertFormat
{
    /// <summary>MP4, H.264 + AAC – plays everywhere.</summary>
    Mp4H264,

    /// <summary>MP4, HEVC (H.265) + AAC – about half the size at the same quality.</summary>
    Mp4Hevc,

    /// <summary>MP4 for websites: H.264, at most 1080p, fast start.</summary>
    Web,

    /// <summary>MP4 that fits an e-mail (size limit in MB), at most 720p.</summary>
    Email,

    AudioAac,
    AudioMp3,
    AudioOpus,
    AudioFlac,

    /// <summary>Animated GIF of a section (palette per clip).</summary>
    Gif,

    /// <summary>Animated WebP of a section.</summary>
    WebP
}

public enum ConvertQuality
{
    High,
    Medium,
    Small
}

/// <summary>What the converter should do with one file.</summary>
public sealed record ConvertOptions(ConvertFormat Format)
{
    public ConvertQuality Quality { get; init; } = ConvertQuality.Medium;

    /// <summary>Largest picture height (0 = keep). Smaller videos are never enlarged.</summary>
    public int MaxHeight { get; init; }

    /// <summary>Section start in seconds (GIF/WebP; null = from the start).</summary>
    public double? Start { get; init; }

    /// <summary>Section length in seconds (GIF/WebP; null = to the end, at most <see cref="ConvertPlanner.MaxClipSeconds"/>).</summary>
    public double? Length { get; init; }

    /// <summary>E-mail target size in MB.</summary>
    public int EmailMb { get; init; } = 20;

    public int ClipFps { get; init; } = 12;

    public int ClipWidth { get; init; } = 480;

    /// <summary>Edit filters of the player (crop, colour, look, rotation) – ffmpeg syntax, applied before scaling.</summary>
    public string? VideoFilters { get; init; }
}

/// <summary>A video encoder for the converter (H.264 or HEVC) with its quality options.</summary>
public sealed record ConvertEncoder(string Name, string Label, bool Hardware, bool IsHevc)
{
    public static readonly IReadOnlyList<ConvertEncoder> H264 =
    [
        new("h264_nvenc", "NVIDIA NVENC", true, false),
        new("h264_amf", "AMD AMF", true, false),
        new("h264_qsv", "Intel Quick Sync", true, false),
        new("libx264", "x264", false, false),
        new("h264_mf", "Media Foundation", true, false)
    ];

    public static readonly IReadOnlyList<ConvertEncoder> Hevc =
    [
        new("hevc_nvenc", "NVIDIA NVENC", true, true),
        new("hevc_amf", "AMD AMF", true, true),
        new("hevc_qsv", "Intel Quick Sync", true, true),
        new("libx265", "x265", false, true),
        new("hevc_mf", "Media Foundation", true, true)
    ];

    /// <summary>Constant quality (CRF/CQ) per level; with a bitrate (e-mail) a capped variable bitrate instead.</summary>
    public IReadOnlyList<string> Arguments(ConvertQuality quality, double? bitrate, int height)
    {
        var q = IsHevc
            ? quality switch { ConvertQuality.High => 21, ConvertQuality.Small => 30, _ => 26 }
            : quality switch { ConvertQuality.High => 19, ConvertQuality.Small => 28, _ => 23 };
        var qs = q.ToString(CultureInfo.InvariantCulture);
        // Bitrate for the encoders without constant quality (Media Foundation) – by picture height and level.
        var guess = bitrate ?? ConvertPlanner.GuessBitrate(height, quality, IsHevc);
        var br = ((long)Math.Round(guess)).ToString(CultureInfo.InvariantCulture);
        var max = ((long)Math.Round(guess * 1.5)).ToString(CultureInfo.InvariantCulture);
        var buf = ((long)Math.Round(guess * 2)).ToString(CultureInfo.InvariantCulture);
        if (bitrate is not null)
        {
            return Name switch
            {
                "libx264" or "libx265" => ["-c:v", Name, "-preset", "medium", "-b:v", br, "-maxrate", max, "-bufsize", buf, "-pix_fmt", "yuv420p"],
                "h264_nvenc" or "hevc_nvenc" => ["-c:v", Name, "-preset", "p5", "-rc", "vbr", "-b:v", br, "-maxrate", max, "-bufsize", buf, "-pix_fmt", "yuv420p"],
                _ => ["-c:v", Name, "-b:v", br, "-maxrate", max, "-bufsize", buf, "-pix_fmt", "nv12"]
            };
        }

        return Name switch
        {
            "libx264" => ["-c:v", Name, "-preset", "medium", "-crf", qs, "-pix_fmt", "yuv420p", "-threads", "0"],
            "libx265" => ["-c:v", Name, "-preset", "medium", "-crf", qs, "-pix_fmt", "yuv420p", "-tag:v", "hvc1", "-x265-params", "log-level=error"],
            "h264_nvenc" => ["-c:v", Name, "-preset", "p5", "-rc", "vbr", "-cq", qs, "-b:v", "0", "-pix_fmt", "yuv420p"],
            "hevc_nvenc" => ["-c:v", Name, "-preset", "p5", "-rc", "vbr", "-cq", qs, "-b:v", "0", "-pix_fmt", "yuv420p", "-tag:v", "hvc1"],
            "h264_qsv" or "hevc_qsv" => ["-c:v", Name, "-preset", "slower", "-global_quality", qs, "-pix_fmt", "nv12"],
            "h264_amf" or "hevc_amf" => ["-c:v", Name, "-quality", "quality", "-rc", "cqp", "-qp_i", qs, "-qp_p", qs, "-pix_fmt", "nv12"],
            _ => ["-c:v", Name, "-b:v", br, "-pix_fmt", "nv12"]
        };
    }
}

/// <summary>
/// Converter: ffmpeg.exe calls for MP4 (H.264/HEVC, graphics card encoders first), web, e-mail (size target), audio only
/// (AAC, MP3, Opus, FLAC) and animated GIF/WebP clips. Only the first video and audio stream are converted; metadata stays.
/// </summary>
public static class ConvertPlanner
{
    /// <summary>GIF/WebP clips are limited – they grow fast.</summary>
    public const double MaxClipSeconds = 60;

    public static bool IsAudio(ConvertFormat f) => f is ConvertFormat.AudioAac or ConvertFormat.AudioMp3 or ConvertFormat.AudioOpus or ConvertFormat.AudioFlac;

    public static bool IsClip(ConvertFormat f) => f is ConvertFormat.Gif or ConvertFormat.WebP;

    public static bool NeedsVideoEncoder(ConvertFormat f) => !IsAudio(f) && !IsClip(f);

    public static bool UsesHevc(ConvertFormat f) => f == ConvertFormat.Mp4Hevc;

    public static string Extension(ConvertFormat f) => f switch
    {
        ConvertFormat.AudioAac => ".m4a",
        ConvertFormat.AudioMp3 => ".mp3",
        ConvertFormat.AudioOpus => ".opus",
        ConvertFormat.AudioFlac => ".flac",
        ConvertFormat.Gif => ".gif",
        ConvertFormat.WebP => ".webp",
        _ => ".mp4"
    };

    /// <summary>Short suffix of the result name ("clip_web.mp4").</summary>
    public static string Suffix(ConvertFormat f) => f switch
    {
        ConvertFormat.Mp4H264 => "_h264",
        ConvertFormat.Mp4Hevc => "_hevc",
        ConvertFormat.Web => "_web",
        ConvertFormat.Email => "_mail",
        ConvertFormat.Gif or ConvertFormat.WebP => "_clip",
        _ => ""
    };

    /// <summary>Bitrate (bit/s) for encoders without a quality mode, by height.</summary>
    public static double GuessBitrate(int height, ConvertQuality quality, bool hevc)
    {
        var baseRate = height switch
        {
            >= 2000 => 20_000_000,
            >= 1400 => 12_000_000,
            >= 1000 => 6_000_000,
            >= 700 => 3_500_000,
            > 0 => 1_800_000,
            _ => 5_000_000
        };
        var factor = quality switch { ConvertQuality.High => 1.5, ConvertQuality.Small => 0.55, _ => 1.0 };
        return baseRate * factor * (hevc ? 0.6 : 1);
    }

    /// <summary>
    /// Video bitrate for the e-mail target: size × 0.94 (container) minus 96 kbit/s audio, spread over the length; at least
    /// 120 kbit/s. Null when the length is unknown.
    /// </summary>
    public static double? EmailBitrate(double duration, int megabytes)
    {
        if (duration <= 0 || megabytes <= 0)
        {
            return null;
        }

        var total = megabytes * 8.0 * 1024 * 1024 * 0.94 / duration;
        return Math.Max(120_000, total - 96_000);
    }

    /// <summary>Picture height for the e-mail: smaller when the bitrate is low.</summary>
    public static int EmailHeight(double bitrate) => bitrate switch
    {
        < 400_000 => 360,
        < 900_000 => 480,
        _ => 720
    };

    public static ExportPlan Build(ExportSource source, ConvertOptions options, string output, ConvertEncoder? encoder)
    {
        var f = options.Format;
        var args = new List<string>(ExportPlanner.Common);
        var duration = source.Duration;
        if (IsClip(f))
        {
            var start = Math.Clamp(options.Start ?? 0, 0, Math.Max(0, duration - 0.1));
            var length = Math.Min(options.Length ?? Math.Max(0.1, duration - start), MaxClipSeconds);
            if (duration > 0)
            {
                length = Math.Min(length, duration - start);
            }

            args.AddRange(["-ss", Seconds(start), "-t", Seconds(length), "-i", source.Path]);
            var chain = Chain(options.VideoFilters, $"fps={options.ClipFps}", $"scale={options.ClipWidth}:-2:flags=lanczos");
            if (f == ConvertFormat.Gif)
            {
                // One palette for the clip: far better colours than the default one.
                args.AddRange(["-filter_complex", $"[0:v]{chain},split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4"]);
                args.AddRange(["-loop", "0", "-an", output]);
            }
            else
            {
                var q = options.Quality switch { ConvertQuality.High => "85", ConvertQuality.Small => "55", _ => "70" };
                args.AddRange(["-vf", chain, "-c:v", "libwebp_anim", "-lossless", "0", "-q:v", q, "-loop", "0", "-an", output]);
            }

            return new ExportPlan(output, [new FfmpegJob(args, length)]);
        }

        args.AddRange(["-i", source.Path, "-map_metadata", "0"]);
        if (IsAudio(f))
        {
            args.AddRange(["-map", "0:a:0", "-vn"]);
            args.AddRange(f switch
            {
                ConvertFormat.AudioAac => ["-c:a", "aac", "-b:a", Pick(options.Quality, "256k", "192k", "128k")],
                ConvertFormat.AudioMp3 => ["-c:a", "libmp3lame", "-q:a", Pick(options.Quality, "0", "2", "5")],
                ConvertFormat.AudioOpus => ["-c:a", "libopus", "-b:a", Pick(options.Quality, "192k", "128k", "96k")],
                _ => ["-c:a", "flac", "-compression_level", "8"]
            });
            args.Add(output);
            return new ExportPlan(output, [new FfmpegJob(args, duration)]);
        }

        // Video: first video and audio stream, filters → scale → encoder.
        args.AddRange(["-map", "0:v:0", "-map", "0:a:0?"]);
        var maxHeight = f switch
        {
            ConvertFormat.Web => options.MaxHeight is > 0 and < 1080 ? options.MaxHeight : 1080,
            _ => options.MaxHeight
        };
        double? bitrate = null;
        if (f == ConvertFormat.Email && EmailBitrate(duration, options.EmailMb) is { } mail)
        {
            bitrate = mail;
            var h = EmailHeight(mail);
            maxHeight = maxHeight > 0 ? Math.Min(maxHeight, h) : h;
        }

        var scale = maxHeight > 0 && (source.Height <= 0 || source.Height > maxHeight)
            ? $"scale=-2:'min({maxHeight},ih)':flags=lanczos"
            : null;
        if (Chain(options.VideoFilters, scale) is { Length: > 0 } vf)
        {
            args.AddRange(["-vf", vf]);
        }

        var enc = encoder ?? (UsesHevc(f) ? ConvertEncoder.Hevc[3] : ConvertEncoder.H264[3]);
        var outHeight = maxHeight > 0 && source.Height > 0 ? Math.Min(maxHeight, source.Height) : source.Height;
        args.AddRange(enc.Arguments(f == ConvertFormat.Web ? ConvertQuality.Medium : options.Quality, bitrate, outHeight));
        args.AddRange(["-c:a", "aac", "-b:a", f == ConvertFormat.Email ? "96k" : Pick(options.Quality, "192k", "160k", "128k")]);
        args.AddRange(["-movflags", "+faststart", output]);
        return new ExportPlan(output, [new FfmpegJob(args, duration)]);
    }

    /// <summary>A still frame as PNG at <paramref name="at"/> seconds (Explorer "Save still frame").</summary>
    public static ExportPlan Still(string source, double at, string output)
    {
        var args = new List<string>(ExportPlanner.Common) { "-ss", Seconds(Math.Max(0, at)), "-i", source, "-frames:v", "1", "-update", "1", output };
        return new ExportPlan(output, [new FfmpegJob(args, 0.1)]);
    }

    /// <summary>
    /// Look previews: one frame at <paramref name="at"/>, scaled to <paramref name="width"/>, split into one PNG per filter chain
    /// (null = picture as it is). One ffmpeg call for all tiles.
    /// </summary>
    public static ExportPlan LookSheet(string source, double at, int width, IReadOnlyList<string?> filters, IReadOnlyList<string> outputs)
    {
        var args = new List<string>(ExportPlanner.Common) { "-ss", Seconds(Math.Max(0, at)), "-i", source };
        var n = filters.Count;
        var graph = new System.Text.StringBuilder($"[0:v]scale={width}:-2,setsar=1,split={n}");
        for (var i = 0; i < n; i++)
        {
            graph.Append($"[s{i}]");
        }

        for (var i = 0; i < n; i++)
        {
            graph.Append($";[s{i}]{(string.IsNullOrWhiteSpace(filters[i]) ? "null" : filters[i])},scale={width}:-2,setsar=1[o{i}]");
        }

        args.AddRange(["-filter_complex", graph.ToString()]);
        for (var i = 0; i < n; i++)
        {
            args.AddRange(["-map", $"[o{i}]", "-frames:v", "1", "-update", "1", outputs[i]]);
        }

        return new ExportPlan(outputs[0], [new FfmpegJob(args, 0.1)]);
    }

    private static string Pick(ConvertQuality q, string high, string medium, string small) => q switch
    {
        ConvertQuality.High => high,
        ConvertQuality.Small => small,
        _ => medium
    };

    private static string? Chain(params string?[] parts)
    {
        var list = parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return list.Count == 0 ? null : string.Join(",", list);
    }

    private static string Seconds(double s) => s.ToString("0.###", CultureInfo.InvariantCulture);
}
