namespace VIDEOit.Core.Diagnostics;

public enum MpvLogKind
{
    /// <summary>Goes to the day log (errors, warnings with the advanced tools).</summary>
    Normal,

    /// <summary>Harmless noise of FFmpeg (e.g. empty access units): crash ring buffer only.</summary>
    Benign,

    /// <summary>The hardware decoder refused the file – libmpv falls back to the CPU; one summary line per file.</summary>
    HardwareFallback
}

/// <summary>Sorts libmpv messages so the day log keeps what helps and drops known, harmless noise.</summary>
public static class MpvLogFilter
{
    public static MpvLogKind Classify(string prefix, string text)
    {
        if (text.Contains("missing picture in access unit", StringComparison.OrdinalIgnoreCase))
        {
            return MpvLogKind.Benign;
        }

        if (text.Contains("hwaccel initialisation returned error", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Cannot load nvcuda.dll", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Could not dynamically load CUDA", StringComparison.OrdinalIgnoreCase) ||
            prefix.StartsWith("ffmpeg/video", StringComparison.Ordinal) && text.Trim().EndsWith("no frame!", StringComparison.Ordinal))
        {
            return MpvLogKind.HardwareFallback;
        }

        return MpvLogKind.Normal;
    }
}
