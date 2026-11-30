using VIDEOit.Core.Editing;
using VIDEOit.Core.Files;
using VIDEOit.Engine.Mpv;

namespace VIDEOit.App.Services;

/// <summary>
/// Explorer "Save still frame": a PNG of each video at 10 % of its length (at most 60 s in), next to the video as
/// "name_still.png" – no window. Exit code 0 = all written.
/// </summary>
public static class StillFrames
{
    public static int Run(IReadOnlyList<string> files)
    {
        var ok = true;
        foreach (var file in files.Where(File.Exists))
        {
            try
            {
                ok &= SaveAsync(file).GetAwaiter().GetResult() is not null;
            }
            catch (Exception e)
            {
                Core.Diagnostics.Log.Warn("Still frame " + file, e);
                ok = false;
            }
        }

        return ok ? 0 : 1;
    }

    public static async Task<string?> SaveAsync(string file, CancellationToken token = default)
    {
        var (duration, _, _, hasVideo, _) = await FfmpegTool.ProbeAsync(file, token);
        if (!hasVideo)
        {
            return null;
        }

        var at = duration > 0 ? Math.Min(duration * 0.1, 60) : 0;
        var output = CopyNaming.Unique(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + "_still", ".png");
        var result = await FfmpegTool.RunAsync(ConvertPlanner.Still(file, at, output), null, token);
        return result.Success ? output : null;
    }
}
