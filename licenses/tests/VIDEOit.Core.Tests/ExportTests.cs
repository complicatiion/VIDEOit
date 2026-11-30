using VIDEOit.Core.Editing;
using VIDEOit.Engine.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>
/// Real exports with an ffmpeg executable (VIDEOIT_FFMPEG or ffmpeg on the PATH of the build agent) and checks of the results
/// with libmpv. Without ffmpeg or libmpv these tests pass without doing anything and say so.
/// </summary>
[Collection("mpv")]
public sealed class ExportTests(ITestOutputHelper output)
{
    private static readonly string? Ffmpeg = FindFfmpeg();
    private static readonly bool Mpv = MpvPlayer.TryLoad(out _, out _);

    private static string? FindFfmpeg()
    {
        var env = Environment.GetEnvironmentVariable("VIDEOIT_FFMPEG");
        if (env is not null && File.Exists(env))
        {
            return env;
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (var name in new[] { "ffmpeg", "ffmpeg.exe" })
            {
                var p = Path.Combine(dir, name);
                if (File.Exists(p))
                {
                    return p;
                }
            }
        }

        return null;
    }

    private bool Skip()
    {
        if (Ffmpeg is null || !Mpv)
        {
            output.WriteLine("ffmpeg or libmpv not found – export test skipped.");
            return true;
        }

        FfmpegTool.Override = Ffmpeg;
        return false;
    }

    private static (double Duration, int Height, bool Audio) Probe(string file)
    {
        using var p = new MpvPlayer(new PlayerOptions { AudioOutput = "null", VideoOutput = "null", HardwareDecoding = false, LogLevel = null });
        p.Open(file, paused: true);
        var until = Environment.TickCount64 + 8000;
        while (Environment.TickCount64 < until && !(p.IsLoaded && p.Duration > 0))
        {
            Thread.Sleep(20);
        }

        Thread.Sleep(100);
        return (p.Duration, p.VideoHeight, p.Tracks.Any(t => t.Kind == Media.TrackKind.Audio));
    }

    private static ExportSource Source(string path) => new(path, 4.02) { HasAudio = true, HasVideo = true, FileSize = File.Exists(path) ? new FileInfo(path).Length : 0, Width = 320, Height = 180, Fps = 25 };

    [Fact]
    public async Task FastExportOfOneRange()
    {
        if (Skip())
        {
            return;
        }

        var dir = TestFiles.TempFolder();
        var outFile = Path.Combine(dir, "fast.mp4");
        var plan = ExportPlanner.Build(Source(TestFiles.Clip), [(1.0, 3.0)], ExportMode.Fast, outFile, dir);
        var reports = new List<double>();
        var result = await FfmpegTool.RunAsync(plan, new Progress<double>(reports.Add), CancellationToken.None);
        Assert.True(result.Success, result.Error);
        var (duration, height, audio) = Probe(outFile);
        // Keyframes every second in the seed clip: the part starts at the keyframe at 1 s → about 2 s.
        Assert.InRange(duration, 1.9, 2.3);
        Assert.Equal(180, height);
        Assert.True(audio);
    }

    [Fact]
    public async Task FastExportJoinsSeveralRanges()
    {
        if (Skip())
        {
            return;
        }

        var dir = TestFiles.TempFolder();
        var outFile = Path.Combine(dir, "joined.mkv");
        var doc = new TrimDocument(4.0);
        doc.SplitAt(1);
        doc.SplitAt(2);
        doc.SplitAt(3);
        doc.SetKeep(1, false);
        doc.SetKeep(3, false); // keep 0–1 and 2–3
        var src = new ExportSource(TestFiles.Tracks, 4.0) { HasSubtitles = true };
        var plan = ExportPlanner.Build(src, doc.KeptRanges, ExportMode.Fast, outFile, dir);
        var result = await FfmpegTool.RunAsync(plan, null, CancellationToken.None);
        Assert.True(result.Success, result.Error);
        // Fast = stream copy: each part may start up to one GOP (1 s in the seed) before its cut – never shorter than kept.
        Assert.InRange(Probe(outFile).Duration, 1.9, 2.0 + 2 * 1.05);
        Assert.All(plan.TempFiles, t => Assert.False(File.Exists(t)));
    }

    [Fact]
    public async Task ExactExportHitsTheFrames()
    {
        if (Skip())
        {
            return;
        }

        var encoder = await FfmpegTool.FindEncoderAsync();
        Assert.NotNull(encoder);
        output.WriteLine("encoder: " + encoder!.Name);
        var dir = TestFiles.TempFolder();
        var outFile = Path.Combine(dir, "exact.mp4");
        var plan = ExportPlanner.Build(Source(TestFiles.Clip), [(0.52, 1.24), (2.0, 2.6)], ExportMode.Exact, outFile, dir, encoder);
        var result = await FfmpegTool.RunAsync(plan, null, CancellationToken.None);
        Assert.True(result.Success, result.Error);
        var (duration, height, audio) = Probe(outFile);
        Assert.InRange(duration, 1.25, 1.42); // 0.72 + 0.6 = 1.32 s, frame exact
        Assert.Equal(180, height);
        Assert.True(audio);
    }

    [Fact]
    public async Task ExportCanBeCancelledAndFailuresAreReported()
    {
        if (Skip())
        {
            return;
        }

        var dir = TestFiles.TempFolder();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var plan = ExportPlanner.Build(Source(TestFiles.Clip), [(0, 4)], ExportMode.Exact, Path.Combine(dir, "c.mp4"), dir);
        var cancelled = await FfmpegTool.RunAsync(plan, null, cts.Token);
        Assert.True(cancelled.Cancelled);
        Assert.False(File.Exists(plan.Output));

        var broken = ExportPlanner.Build(Source(Path.Combine(dir, "missing.mp4")), [(0, 1)], ExportMode.Fast, Path.Combine(dir, "x.mp4"), dir);
        var failed = await FfmpegTool.RunAsync(broken, null, CancellationToken.None);
        Assert.False(failed.Success);
        Assert.False(string.IsNullOrWhiteSpace(failed.Error));
    }

    [Fact]
    public async Task ThumbnailsForTheTimeline()
    {
        if (!Mpv)
        {
            output.WriteLine("libmpv not found – skipped.");
            return;
        }

        var times = new[] { 0.0, 1.0, 2.0, 3.0 };
        var thumbs = new Thumbnail?[times.Length];
        await ThumbnailExtractor.ExtractAsync(TestFiles.Clip, times, 64, 36, (i, t) => thumbs[i] = t, CancellationToken.None);
        Assert.All(thumbs, t => Assert.NotNull(t));
        // Real pictures (the colourful test pattern), and they differ over time (the clock in the pattern moves).
        Assert.All(thumbs, t => Assert.True(t!.Pixels.Count(b => b > 100) > t.Pixels.Length / 8));
        Assert.False(thumbs[0]!.Pixels.SequenceEqual(thumbs[3]!.Pixels));

        using var cts = new CancellationTokenSource();
        var count = 0;
        // 0.0.6: a cancel ends the extraction quietly (no exception through the thread pool) after the current frame.
        await ThumbnailExtractor.ExtractAsync(TestFiles.Clip, times, 64, 36, (_, _) =>
        {
            count++;
            cts.Cancel();
        }, cts.Token);
        Assert.Equal(1, count);
    }
}
