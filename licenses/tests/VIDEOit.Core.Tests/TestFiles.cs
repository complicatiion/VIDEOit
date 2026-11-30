namespace VIDEOit.Core.Tests;

internal static class TestFiles
{
    public static string TempFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "videoit-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>4 s, 320×180, 25 fps, one AAC track.</summary>
    public static string Clip => Path.Combine(AppContext.BaseDirectory, "Seeds", "clip.mp4");

    /// <summary>4 s, 320×240, two audio tracks (deu "Deutsch", eng "Commentary"), one SRT subtitle (deu), two chapters.</summary>
    public static string Tracks => Path.Combine(AppContext.BaseDirectory, "Seeds", "tracks.mkv");
}
