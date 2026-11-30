using System.Globalization;
using System.Text.Json;

namespace VIDEOit.Core.Media;

public enum TrackKind
{
    Video,
    Audio,
    Subtitle
}

/// <summary>One stream of the playing file (from libmpv's "track-list").</summary>
public sealed record MediaTrack(TrackKind Kind, int Id)
{
    public string? Title { get; init; }

    public string? Language { get; init; }

    public string? Codec { get; init; }

    public bool IsSelected { get; init; }

    public bool IsDefault { get; init; }

    public bool IsForced { get; init; }

    public bool IsExternal { get; init; }

    /// <summary>Cover art of audio files – not a real video.</summary>
    public bool IsImage { get; init; }

    public int Channels { get; init; }

    public int SampleRate { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public double Fps { get; init; }

    /// <summary>Menu text: "#2 · Deutsch · AAC 5.1 · Kommentar".</summary>
    public string Describe(Func<string, string?>? languageName = null)
    {
        var parts = new List<string> { "#" + Id.ToString(CultureInfo.InvariantCulture) };
        string? shownLanguage = null;
        if (!string.IsNullOrWhiteSpace(Language))
        {
            shownLanguage = languageName?.Invoke(Language!) ?? Language!;
            parts.Add(shownLanguage);
        }

        // Many files name the track just like its language ("Deutsch") – do not show it twice.
        if (!string.IsNullOrWhiteSpace(Title) && !string.Equals(Title, Language, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Title, shownLanguage, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(Title!);
        }

        var codec = Codec?.ToUpperInvariant();
        if (Kind == TrackKind.Audio && Channels > 0)
        {
            codec = (codec is null ? "" : codec + " ") + ChannelLayout(Channels);
        }

        if (!string.IsNullOrEmpty(codec))
        {
            parts.Add(codec!);
        }

        if (IsForced)
        {
            parts.Add("forced");
        }

        if (IsExternal)
        {
            parts.Add("ext");
        }

        return string.Join(" · ", parts);
    }

    private static string ChannelLayout(int channels) => channels switch
    {
        1 => "Mono",
        2 => "Stereo",
        6 => "5.1",
        8 => "7.1",
        _ => channels.ToString(CultureInfo.InvariantCulture) + "ch"
    };
}

public static class TrackList
{
    /// <summary>Parses the JSON of libmpv's "track-list" property. Broken input yields an empty list, never an exception.</summary>
    public static List<MediaTrack> Parse(string? json)
    {
        var list = new List<MediaTrack>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return list;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            foreach (var t in doc.RootElement.EnumerateArray())
            {
                if (t.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                TrackKind? kind = Str(t, "type") switch
                {
                    "video" => TrackKind.Video,
                    "audio" => TrackKind.Audio,
                    "sub" => TrackKind.Subtitle,
                    _ => null
                };
                if (kind is null || Int(t, "id") is not { } id)
                {
                    continue;
                }

                list.Add(new MediaTrack(kind.Value, id)
                {
                    Title = Str(t, "title"),
                    Language = Str(t, "lang"),
                    Codec = Str(t, "codec"),
                    IsSelected = Bool(t, "selected"),
                    IsDefault = Bool(t, "default"),
                    IsForced = Bool(t, "forced"),
                    IsExternal = Bool(t, "external"),
                    IsImage = Bool(t, "image") || Bool(t, "albumart"),
                    Channels = Int(t, "demux-channel-count") ?? Int(t, "audio-channels") ?? 0,
                    SampleRate = Int(t, "demux-samplerate") ?? 0,
                    Width = Int(t, "demux-w") ?? 0,
                    Height = Int(t, "demux-h") ?? 0,
                    Fps = Dbl(t, "demux-fps") ?? 0
                });
            }
        }
        catch (JsonException)
        {
        }

        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static double? Dbl(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
