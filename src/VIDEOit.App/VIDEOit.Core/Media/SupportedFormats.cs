namespace VIDEOit.Core.Media;

/// <summary>File types VIDEOit opens, registers in Explorer and lists when navigating a folder.</summary>
public static class SupportedFormats
{
    /// <summary>Video containers (Explorer context menu, file associations, folder navigation).</summary>
    public static readonly IReadOnlyList<string> Video =
    [
        ".mp4", ".m4v", ".mkv", ".mov", ".avi", ".webm", ".wmv", ".asf", ".flv", ".f4v",
        ".mpg", ".mpeg", ".m2v", ".mpe", ".vob", ".ts", ".mts", ".m2ts", ".3gp", ".3g2", ".ogv", ".divx", ".rm", ".rmvb", ".mxf", ".y4m"
    ];

    /// <summary>Audio files are played as well (folder navigation only with <see cref="IncludeAudio"/>).</summary>
    public static readonly IReadOnlyList<string> Audio =
    [
        ".mp3", ".m4a", ".aac", ".flac", ".wav", ".ogg", ".oga", ".opus", ".wma", ".ac3", ".eac3", ".dts", ".mka", ".aiff", ".aif"
    ];

    /// <summary>Subtitle files that can be loaded next to a video (dropped onto the window or picked in the menu).</summary>
    public static readonly IReadOnlyList<string> Subtitles = [".srt", ".ass", ".ssa", ".vtt", ".sub", ".sup", ".idx"];

    /// <summary>The types the setup offers for "Open with" and the context menu (most common first).</summary>
    public static readonly IReadOnlyList<string> Registered =
    [
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".wmv", ".m4v", ".ts", ".mts", ".m2ts", ".flv", ".mpg", ".mpeg", ".3gp"
    ];

    private static readonly HashSet<string> VideoSet = new(Video, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AudioSet = new(Audio, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> SubtitleSet = new(Subtitles, StringComparer.OrdinalIgnoreCase);

    public static bool IsVideo(string path) => VideoSet.Contains(Path.GetExtension(path));

    public static bool IsAudio(string path) => AudioSet.Contains(Path.GetExtension(path));

    public static bool IsSubtitle(string path) => SubtitleSet.Contains(Path.GetExtension(path));

    public static bool IsPlayable(string path, bool includeAudio = true) => IsVideo(path) || (includeAudio && IsAudio(path));

    /// <summary>Filter pattern list for the open dialog ("*.mp4", …).</summary>
    public static IEnumerable<string> Patterns(IEnumerable<string> extensions) => extensions.Select(e => "*" + e);
}
