using System.Diagnostics;
using VIDEOit.Core.Cli;
using VIDEOit.Core.Diagnostics;
using VIDEOit.Core.Files;
using VIDEOit.Core.Gallery;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>0.0.5: watched marks, gallery with thousands of files, crash reports, safe mode, PiP settings, delays, A-B, hover preview.</summary>
[Collection("mpv")]
public sealed class Release005Tests(ITestOutputHelper output)
{
    private static readonly bool Available = MpvPlayer.TryLoad(out _, out _);

    // ------------------------------------------------------------------------------------------------ watched

    [Theory]
    [InlineData(0, 100, false)]
    [InlineData(91, 100, false)]
    [InlineData(92, 100, true)]
    [InlineData(100, 100, true)]
    [InlineData(5, 0, false)]
    public void WatchedFromShareOfLength(double position, double duration, bool watched) =>
        Assert.Equal(watched, WatchedStore.IsWatched(position, duration));

    [Fact]
    public void WatchedStoreMarksUnmarksAndPersists()
    {
        var dir = TestFiles.TempFolder();
        var file = Path.Combine(dir, "watched.json");
        var video = Path.Combine(dir, "Clip.mp4");
        var store = new WatchedStore(file);
        Assert.False(store.Contains(video));
        store.Mark(video);
        Assert.True(store.Contains(video));
        // Case does not matter on Windows paths, a second store reads the same file.
        Assert.True(new WatchedStore(file).Contains(video.ToUpperInvariant()) || !OperatingSystem.IsWindows());
        Assert.True(new WatchedStore(file).Contains(video));
        store.Mark(video, false);
        Assert.False(new WatchedStore(file).Contains(video));
        store.Mark(video);
        store.Clear();
        Assert.Empty(new WatchedStore(file).All());
    }

    [Fact]
    public void WatchedStoreSurvivesBrokenFile()
    {
        var dir = TestFiles.TempFolder();
        var file = Path.Combine(dir, "watched.json");
        File.WriteAllText(file, "{ not json");
        var store = new WatchedStore(file);
        Assert.Empty(store.All());
        store.Mark(Path.Combine(dir, "a.mp4"));
        Assert.Single(new WatchedStore(file).All());
    }

    // ------------------------------------------------------------------------------------------------ gallery load

    /// <summary>5000 videos and 40 sub-folders: one level is read, sorted and filtered in well under the limits of a fluid UI.</summary>
    [Fact]
    public void GalleryHandlesThousandsOfFiles()
    {
        var dir = TestFiles.TempFolder();
        for (var i = 0; i < 5000; i++)
        {
            File.WriteAllBytes(Path.Combine(dir, $"Video {i:D5}.mp4"), []);
        }

        for (var f = 0; f < 40; f++)
        {
            var sub = Directory.CreateDirectory(Path.Combine(dir, $"Folder {f:D2}")).FullName;
            for (var i = 0; i < 30; i++)
            {
                File.WriteAllBytes(Path.Combine(sub, $"Clip {i}.mkv"), []);
            }
        }

        // Noise that must not show up.
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");

        var sw = Stopwatch.StartNew();
        var level = GalleryScanner.Scan(dir, subFolders: true, SortModes.Name, false, includeAudio: false);
        var scan = sw.ElapsedMilliseconds;
        Assert.Equal(5000, level.Videos.Count);
        Assert.Equal(40, level.Folders.Count);
        Assert.All(level.Folders, f => Assert.Equal(30, f.VideoCount));
        Assert.All(level.Folders, f => Assert.True(f.Previews.Count is > 0 and <= 4));

        sw.Restart();
        var list = level.Videos.ToList();
        FolderScanner.Sort(list, SortModes.Name, descending: true);
        var sort = sw.ElapsedMilliseconds;
        Assert.Equal("Video 04999.mp4", list[0].Name);
        Assert.Equal("Video 00000.mp4", list[^1].Name);

        sw.Restart();
        var hits = list.Where(v => v.Name.Contains("0042", StringComparison.CurrentCultureIgnoreCase)).ToList();
        var search = sw.ElapsedMilliseconds;
        Assert.Equal(11, hits.Count); // 00042 and 00420 … 00429

        output.WriteLine($"scan {scan} ms, sort {sort} ms, search {search} ms");
        Assert.True(scan < 15000, $"scan took {scan} ms");
        Assert.True(sort < 2000, $"sort took {sort} ms");
        Assert.True(search < 500, $"search took {search} ms");
    }

    [Fact]
    public void GalleryScanStopsWhenCancelled()
    {
        var dir = TestFiles.TempFolder();
        for (var i = 0; i < 200; i++)
        {
            File.WriteAllBytes(Path.Combine(dir, $"v{i}.mp4"), []);
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        // Quiet stop: no exception through the thread pool, the caller drops the (empty) result.
        var level = GalleryScanner.Scan(dir, true, SortModes.Name, false, false, cts.Token);
        Assert.Empty(level.Videos);
        Assert.Empty(level.Folders);
    }

    // ------------------------------------------------------------------------------------------------ settings

    [Fact]
    public void GalleryAndPipSettingsAreSanitized()
    {
        var paths = Storage.AppPaths.ForRoot(TestFiles.TempFolder());
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile,
            """{"GalleryTileSize": 9999, "GallerySort": "bogus", "GalleryFilter": "nope", "PipSize": "large", "PipWidth": 20, "PipHeight": 10, "PipX": 5, "TooltipDelay": 99999, "Theme": "MicaDark"}""");
        var s = new SettingsStore(paths).Load();
        Assert.Equal(420, s.GalleryTileSize);
        Assert.Equal(SortModes.Name, s.GallerySort);
        Assert.Equal("All", s.GalleryFilter);
        Assert.Equal(PipSizes.Large, s.PipSize);
        Assert.Equal(-1, s.PipWidth);
        Assert.Equal(-1, s.PipX);
        Assert.Equal(5000, s.TooltipDelay);
        Assert.Equal(ThemeModes.MicaDark, s.Theme);
        Assert.True(s.PipRemember);
        Assert.False(s.PipOnMinimize);
        Assert.False(s.PipFadeOnHover);
        Assert.True(s.ShowTooltips);
        Assert.True(s.SeekThumbnails);
    }

    [Theory]
    [InlineData(PipSizes.Small, 320)]
    [InlineData(PipSizes.Medium, 400)]
    [InlineData(PipSizes.Large, 560)]
    [InlineData("other", 400)]
    public void PipStartWidths(string size, int width) => Assert.Equal(width, PipSizes.Width(size));

    // ------------------------------------------------------------------------------------------------ command line

    [Fact]
    public void SafeFlagIsParsed()
    {
        var cl = CommandLine.Parse(["--safe", "--new-window", @"C:\v.mp4"]);
        Assert.True(cl.Safe);
        Assert.True(cl.NewWindow);
        Assert.Empty(cl.Errors);
        Assert.False(CommandLine.Parse([@"C:\v.mp4"]).Safe);
    }

    // ------------------------------------------------------------------------------------------------ crash report

    [Fact]
    public void RingBufferKeepsTheLastLines()
    {
        var report = new CrashReport(TestFiles.TempFolder(), 123456);
        for (var i = 0; i < CrashReport.Capacity + 50; i++)
        {
            report.Add("line " + i);
        }

        var lines = report.Lines;
        Assert.Equal(CrashReport.Capacity, lines.Count);
        Assert.EndsWith("line 50", lines[0]);
        Assert.EndsWith("line " + (CrashReport.Capacity + 49), lines[^1]);
    }

    [Fact]
    public void ManagedCrashWritesReportWithMpvLines()
    {
        var dir = TestFiles.TempFolder();
        var report = new CrashReport(dir);
        report.Add("[error] ffmpeg: broken packet");
        var file = report.Write("0.0.5", new InvalidOperationException("boom"));
        Assert.NotNull(file);
        var text = File.ReadAllText(file!);
        Assert.Contains("Version: 0.0.5", text);
        Assert.Contains("InvalidOperationException: boom", text);
        Assert.Contains("broken packet", text);
    }

    /// <summary>A process that died without closing (native crash) leaves marker and mirror: the next start makes a report of them.</summary>
    [Fact]
    public void AbandonedSessionBecomesReport()
    {
        var dir = TestFiles.TempFolder();
        // A pid that cannot be a running VIDEOit process.
        var dead = new CrashReport(dir, 999_999_9);
        dead.Begin("0.0.5");
        dead.Add("[fatal] vo: mp_image_crop assertion");
        dead.Flush();
        Assert.True(File.Exists(dead.MarkerFile));
        Assert.True(File.Exists(dead.MirrorFile));

        // The own marker is never collected.
        var own = new CrashReport(dir);
        own.Begin("0.0.5");

        var reports = CrashReport.CollectAbandoned(dir, Environment.ProcessId);
        Assert.Single(reports);
        var text = File.ReadAllText(reports[0]);
        Assert.Contains("mp_image_crop", text);
        Assert.Contains("ended without closing", text);
        Assert.False(File.Exists(dead.MarkerFile));
        Assert.False(File.Exists(dead.MirrorFile));
        Assert.True(File.Exists(own.MarkerFile));

        own.End();
        Assert.False(File.Exists(own.MarkerFile));
        Assert.Empty(CrashReport.CollectAbandoned(dir, Environment.ProcessId));
    }

    [Fact]
    public void OnlyTenReportsAreKept()
    {
        var dir = TestFiles.TempFolder();
        for (var i = 0; i < 14; i++)
        {
            File.WriteAllText(Path.Combine(dir, $"crash-20260101-0000{i:D2}-1.log"), "old");
        }

        CrashReport.WriteReport(dir, "0.0.5", "x", []);
        Assert.Equal(10, Directory.GetFiles(dir, "crash-*.log").Length);
    }

    // ------------------------------------------------------------------------------------------------ engine: delays, A-B, hover preview

    private static bool WaitFor(Func<bool> condition, int ms = 8000)
    {
        var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return condition();
    }

    [Fact]
    public void DelaysAndAbLoopReachLibmpv()
    {
        if (!Available)
        {
            output.WriteLine("libmpv not found – skipped.");
            return;
        }

        using var player = new MpvPlayer(new PlayerOptions
            { AudioOutput = "null", VideoOutput = "null", HardwareDecoding = false, SoftwareOutput = true, LogLevel = null });
        player.Open(TestFiles.Clip, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded));

        player.SetAudioDelay(0.15);
        player.SetSubtitleDelay(-0.35);
        Assert.True(WaitFor(() => Math.Abs((player.GetDouble("audio-delay") ?? 0) - 0.15) < 0.001));
        Assert.True(WaitFor(() => Math.Abs((player.GetDouble("sub-delay") ?? 0) + 0.35) < 0.001));
        player.SetAudioDelay(99);
        Assert.True(WaitFor(() => Math.Abs((player.GetDouble("audio-delay") ?? 0) - 10) < 0.001));

        // A-B: playback jumps back to A when it reaches B.
        player.SetAbLoop(1.0, 1.6);
        Assert.Equal(1.0, player.AbLoopA);
        player.Seek(1.0);
        player.Play();
        var sawLoop = WaitFor(() => player.Position is > 1.0 and < 1.3 && Environment.TickCount64 > 0, 3000);
        var lowest = double.MaxValue;
        var highest = 0.0;
        for (var i = 0; i < 30; i++)
        {
            Thread.Sleep(50);
            lowest = Math.Min(lowest, player.Position);
            highest = Math.Max(highest, player.Position);
        }

        output.WriteLine($"A-B positions {lowest:0.000} … {highest:0.000}");
        Assert.InRange(lowest, 0.95, 1.2);
        Assert.InRange(highest, 1.3, 1.75);

        Assert.True(sawLoop);
        Assert.InRange(player.Position, 0.9, 1.7);
        player.SetAbLoop(null, null);
        Assert.Null(player.AbLoopA);
        Assert.Null(player.AbLoopB);
    }

    [Fact]
    public void HoverPreviewDeliversNewestFrame()
    {
        if (!Available)
        {
            output.WriteLine("libmpv not found – skipped.");
            return;
        }

        using var preview = new HoverPreview(TestFiles.Clip, 160, 90);
        var frames = new List<Thumbnail>();
        using var got = new ManualResetEventSlim();
        preview.FrameReady += t =>
        {
            lock (frames)
            {
                frames.Add(t);
            }

            got.Set();
        };

        // Many requests in a row: only the newest is decoded (coalesced).
        for (var t = 0.2; t < 3.0; t += 0.1)
        {
            preview.Request(t);
        }

        Assert.True(got.Wait(10000), "no frame");
        Thread.Sleep(500);
        lock (frames)
        {
            Assert.InRange(frames.Count, 1, 3);
            var last = frames[^1];
            Assert.Equal(160, last.Width);
            Assert.Equal(90, last.Height);
            Assert.Equal(160 * 90 * 4, last.Pixels.Length);
            Assert.True(last.Time > 2.5, $"last frame at {last.Time}");
            Assert.Contains(last.Pixels, b => b > 16);
        }
    }
}
