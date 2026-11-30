using System.Globalization;

namespace VIDEOit.Core.Files;

public enum SuffixProblem
{
    None,
    Empty,
    InvalidCharacters,
    TooLong,
    TrailingDotOrSpace,
    UnknownPlaceholder
}

/// <summary>File names for "Save as copy" (suffix with {date}/{time}) and for copy/move targets ("name (2).jpg").</summary>
public static class CopyNaming
{
    public const int MaxSuffixLength = 64;

    private static readonly char[] Invalid = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>Checks a suffix as typed in the settings (before the placeholders are expanded).</summary>
    public static SuffixProblem Validate(string? suffix)
    {
        if (string.IsNullOrWhiteSpace(suffix))
        {
            // An empty suffix would make "Save as copy" overwrite the original.
            return SuffixProblem.Empty;
        }

        if (suffix.Length > MaxSuffixLength)
        {
            return SuffixProblem.TooLong;
        }

        var withoutPlaceholders = suffix.Replace("{date}", "", StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", "", StringComparison.OrdinalIgnoreCase);
        if (withoutPlaceholders.Contains('{') || withoutPlaceholders.Contains('}'))
        {
            return SuffixProblem.UnknownPlaceholder;
        }

        if (withoutPlaceholders.IndexOfAny(Invalid) >= 0 || withoutPlaceholders.Any(char.IsControl))
        {
            return SuffixProblem.InvalidCharacters;
        }

        if (suffix.EndsWith('.') || suffix.EndsWith(' '))
        {
            return SuffixProblem.TrailingDotOrSpace;
        }

        return SuffixProblem.None;
    }

    /// <summary>{date} → 2026-11-09, {time} → 14-30-05 (no colons: they are not allowed in file names).</summary>
    public static string Expand(string suffix, DateTime now) =>
        suffix.Replace("{date}", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HH-mm-ss", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

    /// <summary>Example file name for the settings preview.</summary>
    public static string Preview(string suffix, DateTime now, string sample = "clip.mp4") =>
        Path.GetFileNameWithoutExtension(sample) + Expand(suffix, now) + Path.GetExtension(sample);

    /// <summary>Path of the copy next to <paramref name="source"/>; never an existing file ("clip_copy (2).mp4").</summary>
    public static string CopyPath(string source, string suffix, DateTime now, string? newExtension = null, Func<string, bool>? exists = null)
    {
        if (Validate(suffix) != SuffixProblem.None)
        {
            throw new ArgumentException("Invalid copy suffix.", nameof(suffix));
        }

        exists ??= File.Exists;
        var folder = Path.GetDirectoryName(source) ?? "";
        var name = Path.GetFileNameWithoutExtension(source) + Expand(suffix, now);
        var extension = newExtension ?? Path.GetExtension(source);
        return Unique(folder, name, extension, exists);
    }

    /// <summary>Free name in <paramref name="folder"/>: "name.ext", else "name (2).ext", "name (3).ext" …</summary>
    public static string Unique(string folder, string name, string extension, Func<string, bool>? exists = null)
    {
        exists ??= p => File.Exists(p) || Directory.Exists(p);
        var candidate = Path.Combine(folder, name + extension);
        for (var i = 2; exists(candidate); i++)
        {
            candidate = Path.Combine(folder, $"{name} ({i}){extension}");
        }

        return candidate;
    }

    /// <summary>Free target path when copying or moving <paramref name="source"/> into <paramref name="folder"/>.</summary>
    public static string TargetIn(string folder, string source, Func<string, bool>? exists = null) =>
        Unique(folder, Path.GetFileNameWithoutExtension(source), Path.GetExtension(source), exists);

    /// <summary>Removes characters that are not allowed in Windows file names (export names).</summary>
    public static string SafeFileName(string name, string fallback = "untitled")
    {
        var cleaned = new string(name.Select(c => c < 32 || Invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned.Length > 80 ? cleaned[..80].TrimEnd() : cleaned;
    }
}
