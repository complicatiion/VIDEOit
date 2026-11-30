using System.Globalization;
using System.Text;

namespace VIDEOit.Core.Editing;

/// <summary>A rectangle in normalized coordinates (0 – 1) of a picture.</summary>
public readonly record struct NormRect(double X, double Y, double Width, double Height)
{
    public static readonly NormRect Full = new(0, 0, 1, 1);

    public double Right => X + Width;

    public double Bottom => Y + Height;

    public bool IsFull => X <= 0.0005 && Y <= 0.0005 && Width >= 0.999 && Height >= 0.999;

    /// <summary>Kept inside the picture with a minimum size.</summary>
    public NormRect Clamp(double min = 0.02)
    {
        var w = Math.Clamp(Width, min, 1);
        var h = Math.Clamp(Height, min, 1);
        return new NormRect(Math.Clamp(X, 0, 1 - w), Math.Clamp(Y, 0, 1 - h), w, h);
    }
}

/// <summary>A crop in source (storage) pixels, even numbers (H.264 4:2:0 needs them).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    /// <summary>"WxH+X+Y" – the form of libmpv's video-crop.</summary>
    public string ToMpv() => string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height}+{X}+{Y}");

    /// <summary>ffmpeg crop filter.</summary>
    public string ToFfmpeg() => string.Create(CultureInfo.InvariantCulture, $"crop={Width}:{Height}:{X}:{Y}");
}

/// <summary>
/// Geometry between what the user sees (picture after flip and rotation) and the source frame. The crop is stored in source
/// coordinates: the export crops first, then flips and rotates – exactly like the preview.
/// </summary>
public static class CropGeometry
{
    /// <summary>Source → display: flip, then rotate clockwise by <paramref name="rotation"/>.</summary>
    public static NormRect ToDisplay(NormRect r, int rotation, bool flipH, bool flipV)
    {
        if (flipH)
        {
            r = r with { X = 1 - r.Right };
        }

        if (flipV)
        {
            r = r with { Y = 1 - r.Bottom };
        }

        return Normalize(rotation) switch
        {
            90 => new NormRect(1 - r.Bottom, r.X, r.Height, r.Width),
            180 => new NormRect(1 - r.Right, 1 - r.Bottom, r.Width, r.Height),
            270 => new NormRect(r.Y, 1 - r.Right, r.Height, r.Width),
            _ => r
        };
    }

    /// <summary>Display → source (inverse of <see cref="ToDisplay"/>).</summary>
    public static NormRect ToSource(NormRect r, int rotation, bool flipH, bool flipV)
    {
        r = Normalize(rotation) switch
        {
            90 => new NormRect(r.Y, 1 - r.Right, r.Height, r.Width),
            180 => new NormRect(1 - r.Right, 1 - r.Bottom, r.Width, r.Height),
            270 => new NormRect(1 - r.Bottom, r.X, r.Height, r.Width),
            _ => r
        };
        if (flipV)
        {
            r = r with { Y = 1 - r.Bottom };
        }

        if (flipH)
        {
            r = r with { X = 1 - r.Right };
        }

        return r;
    }

    /// <summary>Normalized source rectangle → even source pixels inside the frame.</summary>
    public static PixelRect ToPixels(NormRect r, int width, int height)
    {
        static int Even(double v) => (int)Math.Floor(v / 2) * 2;
        var x = Math.Clamp(Even(r.X * width), 0, Math.Max(0, width - 2));
        var y = Math.Clamp(Even(r.Y * height), 0, Math.Max(0, height - 2));
        var w = Math.Clamp(Even(r.Width * width), 2, width - x);
        var h = Math.Clamp(Even(r.Height * height), 2, height - y);
        return new PixelRect(x, y, w - w % 2, h - h % 2);
    }

    public static NormRect FromPixels(PixelRect p, int width, int height) =>
        width <= 0 || height <= 0 ? NormRect.Full : new NormRect((double)p.X / width, (double)p.Y / height, (double)p.Width / width, (double)p.Height / height);

    /// <summary>
    /// The largest rectangle of aspect <paramref name="aspect"/> (width/height on screen) around the centre of <paramref name="r"/>,
    /// inside the display picture of size <paramref name="displayWidth"/> × <paramref name="displayHeight"/>.
    /// </summary>
    public static NormRect WithAspect(NormRect r, double aspect, double displayWidth, double displayHeight)
    {
        if (aspect <= 0 || displayWidth <= 0 || displayHeight <= 0)
        {
            return r;
        }

        // Work in display pixels so the aspect is the one the user sees.
        var cx = (r.X + r.Width / 2) * displayWidth;
        var cy = (r.Y + r.Height / 2) * displayHeight;
        var w = r.Width * displayWidth;
        var h = w / aspect;
        if (h > r.Height * displayHeight)
        {
            h = r.Height * displayHeight;
            w = h * aspect;
        }

        if (w < 16 || h < 16)
        {
            // Too small to keep the centre: start from the whole picture.
            w = displayWidth;
            h = w / aspect;
            if (h > displayHeight)
            {
                h = displayHeight;
                w = h * aspect;
            }
        }

        var x = Math.Clamp(cx - w / 2, 0, displayWidth - w);
        var y = Math.Clamp(cy - h / 2, 0, displayHeight - h);
        return new NormRect(x / displayWidth, y / displayHeight, w / displayWidth, h / displayHeight);
    }

    public static int Normalize(int rotation) => ((rotation % 360) + 360) % 360 / 90 * 90;
}

/// <summary>
/// Picture settings of the edit panel. The same filters run in the preview (libmpv) and in the export (ffmpeg), so the saved
/// file looks like the preview. Values are -100 … 100 (hue: degrees, sharpness: 0 … 100).
/// </summary>
public sealed class VideoAdjustments
{
    public double Brightness { get; set; }

    public double Contrast { get; set; }

    public double Saturation { get; set; }

    /// <summary>Exposure: gamma curve (brightens or darkens mid-tones, keeps black and white).</summary>
    public double Exposure { get; set; }

    /// <summary>Hue shift in degrees (-180 … 180).</summary>
    public double Hue { get; set; }

    public double Sharpness { get; set; }

    /// <summary>Colour temperature -100 (cooler, bluish) … 100 (warmer, orange).</summary>
    public double Temperature { get; set; }

    /// <summary>Look (<see cref="Looks"/>), null = none.</summary>
    public string? Look { get; set; }

    /// <summary>Strength of the look 0 … 100.</summary>
    public double LookStrength { get; set; } = 100;

    public int Rotation { get; set; }

    public bool FlipHorizontal { get; set; }

    public bool FlipVertical { get; set; }

    /// <summary>Crop in normalized source coordinates (Full = none).</summary>
    public NormRect Crop { get; set; } = NormRect.Full;

    public bool HasColor => Math.Abs(Brightness) >= 0.5 || Math.Abs(Contrast) >= 0.5 || Math.Abs(Saturation) >= 0.5 || Math.Abs(Exposure) >= 0.5;

    public bool HasHue => Math.Abs(Hue) >= 0.5;

    public bool HasTemperature => Math.Abs(Temperature) >= 0.5;

    public bool HasLook => Looks.Find(Look) is not null && LookStrength >= 0.5;

    public bool HasSharpness => Sharpness >= 0.5;

    public bool HasCrop => !Crop.IsFull;

    public bool HasGeometry => HasCrop || CropGeometry.Normalize(Rotation) != 0 || FlipHorizontal || FlipVertical;

    public bool IsNeutral => !HasColor && !HasHue && !HasTemperature && !HasLook && !HasSharpness && !HasGeometry;

    public void Reset()
    {
        Brightness = Contrast = Saturation = Exposure = Hue = Sharpness = Temperature = 0;
        Look = null;
        LookStrength = 100;
        Rotation = 0;
        FlipHorizontal = FlipVertical = false;
        Crop = NormRect.Full;
    }

    public VideoAdjustments Clone() => (VideoAdjustments)MemberwiseClone();

    private static string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>eq / hue / unsharp – shared by preview and export.</summary>
    public string? ColorFilters()
    {
        var parts = new List<string>();
        if (HasColor)
        {
            var brightness = Brightness / 100 * 0.3;
            var contrast = 1 + Contrast / 100 * (Contrast > 0 ? 1 : 0.8);
            var saturation = 1 + Saturation / 100;
            var gamma = Math.Pow(2, Exposure / 50);
            parts.Add($"eq=brightness={N(brightness)}:contrast={N(contrast)}:saturation={N(saturation)}:gamma={N(gamma)}");
        }

        if (HasHue)
        {
            parts.Add($"hue=h={N(Hue)}");
        }

        if (HasTemperature)
        {
            // Warmer = lower colour temperature of the light (orange), cooler = higher (blue); 6500 K is neutral.
            var kelvin = Temperature > 0 ? 6500 - Temperature * 30 : 6500 - Temperature * 60;
            parts.Add($"colortemperature=temperature={N(Math.Round(kelvin))}:pl=0.5");
        }

        if (HasLook && Looks.Find(Look) is { } look)
        {
            parts.Add(look.Filter(LookStrength / 100));
        }

        if (HasSharpness)
        {
            // Contrast adaptive sharpening (clearly visible also on 1080p/4K, few halos); the upper third adds an unsharp mask.
            var t = Sharpness / 100;
            parts.Add($"cas=strength={N(Math.Min(1, t * 1.6))}");
            if (t > 0.6)
            {
                parts.Add($"unsharp=5:5:{N((t - 0.6) / 0.4 * 1.2)}:5:5:0");
            }
        }

        return parts.Count == 0 ? null : string.Join(",", parts);
    }

    private string? FlipFilters()
    {
        var parts = new List<string>();
        if (FlipHorizontal)
        {
            parts.Add("hflip");
        }

        if (FlipVertical)
        {
            parts.Add("vflip");
        }

        return parts.Count == 0 ? null : string.Join(",", parts);
    }

    /// <summary>
    /// libmpv "vf" value for the preview: crop → colour → flip → rotation (file flag + edit) on the decoded (storage) frames –
    /// the order of the export (libmpv's own rotation is off, see MpvPlayer). <paramref name="withCrop"/> false shows the whole picture
    /// (while the crop frame is edited).
    /// </summary>
    public string PreviewFilters(int width = 0, int height = 0, bool withCrop = true, int fileRotation = 0)
    {
        var crop = withCrop && HasCrop && width > 0 && height > 0 ? CropGeometry.ToPixels(Crop, width, height).ToFfmpeg() : null;
        var parts = new[] { crop, ColorFilters(), FlipFilters(), RotationFilter(fileRotation + Rotation) }.Where(p => p is not null).ToList();
        return parts.Count == 0 ? "" : "@viadjust:lavfi=[" + string.Join(",", parts) + "]";
    }

    /// <summary>Clockwise rotation as ffmpeg filter (null for 0°).</summary>
    public static string? RotationFilter(int degrees) => CropGeometry.Normalize(degrees) switch
    {
        90 => "transpose=1",
        180 => "hflip,vflip",
        270 => "transpose=2",
        _ => null
    };

    /// <summary>
    /// ffmpeg filter chain of the export: crop → colour → flip → rotate (null = nothing to do). <paramref name="width"/> ×
    /// <paramref name="height"/> is the storage size; ffmpeg turns the frames by the rotation flag of the file
    /// (<paramref name="fileRotation"/>) before the filters, so crop and flips are converted into that orientation.
    /// </summary>
    public string? ExportFilters(int width, int height, int fileRotation = 0)
    {
        var turn = CropGeometry.Normalize(fileRotation);
        var crop = CropGeometry.ToDisplay(Crop, turn, false, false);
        var swap = turn is 90 or 270;
        var (fw, fh) = swap ? (height, width) : (width, height);
        var (flipH, flipV) = swap ? (FlipVertical, FlipHorizontal) : (FlipHorizontal, FlipVertical);
        var sb = new StringBuilder();
        void Add(string? f)
        {
            if (f is null)
            {
                return;
            }

            if (sb.Length > 0)
            {
                sb.Append(',');
            }

            sb.Append(f);
        }

        if (HasCrop && fw > 0 && fh > 0)
        {
            Add(CropGeometry.ToPixels(crop, fw, fh).ToFfmpeg());
        }

        Add(ColorFilters());
        Add(flipH ? "hflip" : null);
        Add(flipV ? "vflip" : null);
        Add(RotationFilter(Rotation));
        return sb.Length == 0 ? null : sb.ToString();
    }

    /// <summary>Parses "crop=w:h:x:y" (the last one of ffmpeg's cropdetect output).</summary>
    public static PixelRect? ParseCropDetect(string output)
    {
        PixelRect? last = null;
        var index = 0;
        while ((index = output.IndexOf("crop=", index, StringComparison.Ordinal)) >= 0)
        {
            index += 5;
            var end = index;
            while (end < output.Length && (char.IsDigit(output[end]) || output[end] == ':' || output[end] == '-'))
            {
                end++;
            }

            var p = output[index..end].Split(':');
            if (p.Length == 4 && int.TryParse(p[0], out var w) && int.TryParse(p[1], out var h) && int.TryParse(p[2], out var x) &&
                int.TryParse(p[3], out var y) && w > 0 && h > 0 && x >= 0 && y >= 0)
            {
                last = new PixelRect(x, y, w, h);
            }
        }

        return last;
    }
}

/// <summary>A built-in look: a filter chain whose strength scales from neutral (0) to the full look (1).</summary>
public sealed record Look(string Id, string NameKey, Func<double, string> Filter);

/// <summary>
/// Built-in looks (as in PICTUREit): plain ffmpeg filters (eq, curves, colorbalance, colorchannelmixer, colortemperature), so the
/// preview in libmpv and the export are the same, without LUT files. Each look interpolates from neutral to full.
/// </summary>
public static class Looks
{
    private static string N(double v) => Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Identity → sepia matrix, mixed by <paramref name="t"/>.</summary>
    private static string Sepia(double t)
    {
        double M(double id, double sep) => id + (sep - id) * t;
        return $"colorchannelmixer=rr={N(M(1, .393))}:rg={N(M(0, .769))}:rb={N(M(0, .189))}:gr={N(M(0, .349))}:gg={N(M(1, .686))}:gb={N(M(0, .168))}:br={N(M(0, .272))}:bg={N(M(0, .534))}:bb={N(M(1, .131))}";
    }

    public static readonly IReadOnlyList<Look> All =
    [
        new("warm", "LookWarm", t => $"colortemperature=temperature={N(6500 - 1700 * t)}:pl=0.5,eq=saturation={N(1 + .08 * t)}"),
        new("cool", "LookCool", t => $"colortemperature=temperature={N(6500 + 3000 * t)}:pl=0.5,eq=saturation={N(1 - .05 * t)}"),
        new("vivid", "LookVivid", t => $"eq=saturation={N(1 + .45 * t)}:contrast={N(1 + .12 * t)}"),
        new("matte", "LookMatte", t => $"curves=all='0/{N(.09 * t)} 0.5/0.5 1/{N(1 - .07 * t)}',eq=saturation={N(1 - .18 * t)}"),
        new("cinema", "LookCinema", t => $"colorbalance=rs={N(-.06 * t)}:bs={N(.10 * t)}:rh={N(.10 * t)}:bh={N(-.08 * t)},eq=contrast={N(1 + .08 * t)}:saturation={N(1 + .05 * t)}"),
        new("vintage", "LookVintage", t => $"curves=r='0/{N(.06 * t)} 1/1':g='0/0 1/{N(1 - .04 * t)}':b='0/{N(.12 * t)} 1/{N(1 - .15 * t)}',eq=saturation={N(1 - .25 * t)}"),
        new("bw", "LookBw", t => $"hue=s={N(1 - t)},eq=contrast={N(1 + .08 * t)}"),
        new("noir", "LookNoir", t => $"hue=s={N(1 - t)},eq=contrast={N(1 + .35 * t)}:brightness={N(-.03 * t)}"),
        new("sepia", "LookSepia", Sepia),
        // Inspired by popular photo filter styles, own names and own mixes.
        new("summer", "LookSummer", t => $"colortemperature=temperature={N(6500 - 900 * t)}:pl=0.5,curves=all='0/{N(.05 * t)} 1/1',eq=brightness={N(.03 * t)}:contrast={N(1 - .05 * t)}:saturation={N(1 + .15 * t)}"),
        new("gold", "LookGold", t => $"colorbalance=rh={N(.12 * t)}:gh={N(.06 * t)}:bh={N(-.10 * t)}:rm={N(.04 * t)},eq=saturation={N(1 + .10 * t)}"),
        new("pastel", "LookPastel", t => $"curves=all='0/{N(.10 * t)} 1/{N(1 - .04 * t)}',eq=contrast={N(1 - .18 * t)}:saturation={N(1 - .30 * t)}:brightness={N(.04 * t)}"),
        new("autumn", "LookAutumn", t => $"colorbalance=rm={N(.10 * t)}:gm={N(.02 * t)}:bm={N(-.12 * t)},colortemperature=temperature={N(6500 - 1200 * t)}:pl=0.5,eq=saturation={N(1 + .08 * t)}"),
        new("dusk", "LookDusk", t => $"colorbalance=bs={N(.12 * t)}:rs={N(-.04 * t)}:rh={N(.10 * t)}:bh={N(-.06 * t)},eq=contrast={N(1 + .05 * t)}:brightness={N(-.02 * t)}"),
        new("lomo", "LookLomo", t => $"eq=saturation={N(1 + .35 * t)}:contrast={N(1 + .20 * t)},vignette=angle={N(.6 * t)}"),
        new("film", "LookFilm", t => $"curves=r='0/{N(.03 * t)} 0.5/{N(.5 + .02 * t)} 1/{N(1 - .03 * t)}':b='0/{N(.05 * t)} 1/{N(1 - .06 * t)}',eq=contrast={N(1 + .06 * t)},noise=alls={N(Math.Round(6 * t))}:allf=t"),
        new("polar", "LookPolar", t => $"colortemperature=temperature={N(6500 + 2200 * t)}:pl=0.5,eq=saturation={N(1 - .45 * t)}:brightness={N(.03 * t)}"),
        new("retro70", "LookRetro70", t => $"colorbalance=gs={N(.06 * t)}:gm={N(.05 * t)}:rh={N(.06 * t)}:bh={N(-.10 * t)},curves=all='0/{N(.07 * t)} 1/1',eq=saturation={N(1 - .20 * t)}"),
        new("rose", "LookRose", t => $"colorbalance=rm={N(.08 * t)}:bm={N(.04 * t)}:gm={N(-.05 * t)},eq=brightness={N(.02 * t)}")
    ];

    public static Look? Find(string? id) => id is null ? null : All.FirstOrDefault(l => l.Id == id);
}
