using System.Globalization;

namespace VIDEOit.Core.Media;

/// <summary>Time codes for the control bar, the seek tooltip and the command line.</summary>
public static class TimeFormat
{
    /// <summary>"m:ss" below an hour, "h:mm:ss" from an hour on (or when <paramref name="forceHours"/>, so both labels align).</summary>
    public static string Format(double seconds, bool forceHours = false)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var total = (long)Math.Floor(seconds);
        var h = total / 3600;
        var m = total / 60 % 60;
        var s = total % 60;
        return h > 0 || forceHours
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{s:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{m}:{s:00}");
    }

    /// <summary>With milliseconds ("h:mm:ss.fff") for exact positions (frame stepping, info).</summary>
    public static string FormatPrecise(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var ms = (long)Math.Round(seconds * 1000);
        var h = ms / 3_600_000;
        var m = ms / 60_000 % 60;
        var s = ms / 1000 % 60;
        var f = ms % 1000;
        return string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{s:00}.{f:000}");
    }

    /// <summary>Like <see cref="Format"/> with milliseconds: "0:01.240", "12:05.500", "1:02:03.000" (timeline, cut positions).</summary>
    public static string FormatShortPrecise(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var ms = (long)Math.Round(seconds * 1000);
        return Format(ms / 1000.0) + "." + (ms % 1000).ToString("000", CultureInfo.InvariantCulture);
    }

    /// <summary>Parses "90", "1:30", "1:02:03", "1:02:03.5" or "75.25" (seconds). Returns false for anything else.</summary>
    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Trim().Split(':');
        if (parts.Length > 3)
        {
            return false;
        }

        double total = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v < 0)
            {
                return false;
            }

            if (!last && v != Math.Floor(v))
            {
                return false;
            }

            if (i > 0 && v >= 60)
            {
                return false;
            }

            total = total * 60 + v;
        }

        seconds = total;
        return true;
    }

    /// <summary>"1.25×" for the speed button.</summary>
    public static string Speed(double speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    /// <summary>File size in KB/MB/GB.</summary>
    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }

        return (u == 0 ? v.ToString("0", CultureInfo.CurrentCulture) : v.ToString("0.0", CultureInfo.CurrentCulture)) + " " + units[u];
    }

    /// <summary>Bit rate in kbit/s or Mbit/s.</summary>
    public static string Bitrate(double bitsPerSecond) => bitsPerSecond >= 1_000_000
        ? (bitsPerSecond / 1_000_000).ToString("0.0", CultureInfo.CurrentCulture) + " Mbit/s"
        : (bitsPerSecond / 1000).ToString("0", CultureInfo.CurrentCulture) + " kbit/s";
}
