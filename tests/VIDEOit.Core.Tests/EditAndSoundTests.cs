using VIDEOit.Core.Audio;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Gallery;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>Sound chain, play order, crop geometry, edit filters, thumbnail cache and gallery – logic first, then the real engine.</summary>
[Collection("mpv")]
public sealed class EditAndSoundTests(ITestOutputHelper output)
{
    // ------------------------------------------------------------------------------------------------ sound

    [Fact]
    public void AudioChainIsEmptyWhenNothingIsActive()
    {
        var fx = new AudioEffects { Volume = 80 };
        Assert.Equal("", fx.BuildChain());
        Assert.Equal(80, fx.OutputVolume);
        Assert.Null(fx.BuildExportFilter() is { } f && fx.Volume == 100 ? f : null);
    }

    [Fact]
    public void AudioChainHasLabelledBandsBoostAndLimiter()
    {
        var fx = new AudioEffects { EqualizerOn = true, Volume = 180 };
        fx.Gains[0] = 6;
        var chain = fx.BuildChain();
        Assert.Contains("@vieq0:lavfi-lowshelf=f=31:g=6", chain);
        Assert.Contains("@vieq5:lavfi-equalizer=f=1000:t=o:w=1:g=0", chain);
        Assert.Contains("@vieq9:lavfi-highshelf=f=16000:g=0", chain);
        Assert.Contains("@viboost:lavfi-volume=volume=1.8", chain);
        Assert.EndsWith("@vilimit:lavfi-alimiter=limit=0.95:attack=5:release=50:level=0", chain);
        Assert.Equal(100, fx.OutputVolume);

        // A slider move keeps the shape (only commands), crossing 100 % or switching night mode changes it.
        var shape = fx.Shape;
        fx.Gains[3] = -4;
        Assert.Equal(shape, fx.Shape);
        fx.Volume = 90;
        Assert.NotEqual(shape, fx.Shape);
    }

    [Fact]
    public void SimpleSlidersMoveTheirGroups()
    {
        var fx = new AudioEffects();
        fx.Gains = EqualizerPresets.Gains(EqualizerPresets.Bass);
        Assert.Equal(EqualizerPresets.Bass, EqualizerPresets.Match(fx.Gains));
        var before = fx.GroupGain(0);
        fx.SetGroupGain(0, before + 2);
        Assert.Equal(before + 2, fx.GroupGain(0), 1);
        Assert.Equal(0, fx.GroupGain(2), 1);
        Assert.Equal(EqualizerPresets.Custom, EqualizerPresets.Match(fx.Gains));
        fx.SetGroupGain(2, 50);
        Assert.All(AudioEffects.Groups[2], i => Assert.Equal(AudioEffects.MaxGain, fx.Gains[i]));
    }

    [Fact]
    public void GainsRoundTripAndBadTextIsIgnored()
    {
        var gains = AudioEffects.ParseGains("1.5, -3,x,99,,0");
        Assert.Equal([1.5, -3, 0, 12, 0, 0, 0, 0, 0, 0], gains);
        Assert.Equal("1.5,-3,0,12,0,0,0,0,0,0", AudioEffects.FormatGains(gains));
        Assert.Equal(10, AudioEffects.ParseGains(null).Length);
    }

    [Fact]
    public void ExportAudioFilterSkipsFlatBands()
    {
        var fx = new AudioEffects { EqualizerOn = true, NightMode = true, Volume = 100 };
        fx.Gains[9] = 3;
        var filter = fx.BuildExportFilter()!;
        Assert.Equal("highshelf=f=16000:g=3,acompressor=threshold=0.125:ratio=4:attack=20:release=250:makeup=2,alimiter=limit=0.95:attack=5:release=50:level=0", filter);
    }

    // ------------------------------------------------------------------------------------------------ play order

    [Fact]
    public void ShufflePlaysEveryFileOnceBeforeRepeating()
    {
        var q = new ShuffleQueue(new Random(7));
        var current = 0;
        var seen = new HashSet<int> { current };
        for (var i = 0; i < 9; i++)
        {
            var next = q.Next(10, current);
            Assert.NotEqual(current, next);
            Assert.True(seen.Add(next), $"{next} came twice in one round");
            current = next;
        }

        Assert.Equal(10, seen.Count);
        Assert.NotEqual(current, q.Next(10, current));
        Assert.Equal(-1, new ShuffleQueue().Next(1, 0));
    }

    [Fact]
    public void ShuffleRemembersThePreviousFile()
    {
        var q = new ShuffleQueue(new Random(3));
        var a = q.Next(5, 2);
        var b = q.Next(5, a);
        Assert.Equal(a, q.Previous(b));
        Assert.Equal(2, q.Previous(a));
    }

    [Fact]
    public void LinearWrapsAround()
    {
        Assert.Equal(1, ShuffleQueue.NextLinear(3, 0));
        Assert.Equal(0, ShuffleQueue.NextLinear(3, 2));
        Assert.Equal(0, ShuffleQueue.NextLinear(3, -1));
        Assert.Equal(-1, ShuffleQueue.NextLinear(0, 0));
        Assert.Equal(PlayOrders.Off, PlayOrders.Normalize("nonsense"));
    }

    [Fact]
    public void OldRepeatEndActionBecomesTheRepeatButton()
    {
        var s = new AppSettings { EndAction = "Repeat", MaxVolume = 170, Volume = 190, ThumbnailCacheMB = 1, PlayOrder = "shuffle" };
        SettingsStore.Sanitize(s);
        Assert.Equal(EndActions.Stop, s.EndAction);
        Assert.True(s.Repeat);
        Assert.True(s.DefaultRepeat);
        Assert.Equal(150, s.MaxVolume);
        Assert.Equal(150, s.Volume);
        Assert.Equal(32, s.ThumbnailCacheMB);
        Assert.Equal("Shuffle", s.PlayOrder);
    }

    // ------------------------------------------------------------------------------------------------ crop geometry

    public static TheoryData<int, bool, bool> Transforms()
    {
        var data = new TheoryData<int, bool, bool>();
        foreach (var rot in new[] { 0, 90, 180, 270 })
        {
            foreach (var h in new[] { false, true })
            {
                foreach (var v in new[] { false, true })
                {
                    data.Add(rot, h, v);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Transforms))]
    public void CropGeometryRoundTrips(int rotation, bool flipH, bool flipV)
    {
        var r = new NormRect(0.1, 0.2, 0.3, 0.4);
        var shown = CropGeometry.ToDisplay(r, rotation, flipH, flipV);
        var back = CropGeometry.ToSource(shown, rotation, flipH, flipV);
        Assert.Equal(r.X, back.X, 6);
        Assert.Equal(r.Y, back.Y, 6);
        Assert.Equal(r.Width, back.Width, 6);
        Assert.Equal(r.Height, back.Height, 6);
    }

    [Fact]
    public void RotationMovesTheTopLeftCornerClockwise()
    {
        // Top-left of the source ends up top-right after 90° clockwise.
        var shown = CropGeometry.ToDisplay(new NormRect(0, 0, 0.25, 0.5), 90, false, false);
        Assert.Equal(new NormRect(0.5, 0, 0.5, 0.25), shown);
        Assert.Equal(new NormRect(0.75, 0, 0.25, 0.5), CropGeometry.ToDisplay(new NormRect(0, 0, 0.25, 0.5), 0, true, false));
    }

    [Fact]
    public void PixelsAreEvenAndInside()
    {
        var px = CropGeometry.ToPixels(new NormRect(0.0013, 0.501, 0.999, 0.6), 1921, 1081);
        Assert.True(px.X % 2 == 0 && px.Y % 2 == 0 && px.Width % 2 == 0 && px.Height % 2 == 0);
        Assert.True(px.X + px.Width <= 1921 && px.Y + px.Height <= 1081);
        Assert.Equal("1918x540+2+540", px.ToMpv());
    }

    [Fact]
    public void AspectLockKeepsTheCentre()
    {
        var r = CropGeometry.WithAspect(NormRect.Full, 1, 16, 9);
        Assert.Equal(9.0 / 16, r.Width, 6);
        Assert.Equal(1, r.Height, 6);
        Assert.Equal(0.5, r.X + r.Width / 2, 6);
    }

    // ------------------------------------------------------------------------------------------------ edit filters

    [Fact]
    public void NeutralAdjustmentsChangeNothing()
    {
        var a = new VideoAdjustments();
        Assert.True(a.IsNeutral);
        Assert.Equal("", a.PreviewFilters());
        Assert.Null(a.ExportFilters(1920, 1080));
        Assert.Equal("", a.PreviewFilters(1920, 1080));
    }

    [Fact]
    public void ExportFiltersCropFirstAndRotateLast()
    {
        var a = new VideoAdjustments { Brightness = 20, Sharpness = 50, Rotation = 90, FlipHorizontal = true, Crop = new NormRect(0.25, 0, 0.5, 1) };
        var f = a.ExportFilters(1920, 1080)!;
        Assert.StartsWith("crop=960:1080:480:0,eq=", f);
        Assert.Contains("cas=strength=0.8", f);
        Assert.DoesNotContain("unsharp", f);
        Assert.EndsWith("hflip,transpose=1", f);
        // Preview: the same chain on the source frames, crop only when asked for; the rotation of file + edit at the end.
        Assert.Equal("@viadjust:lavfi=[crop=960:1080:480:0,eq=brightness=0.06:contrast=1:saturation=1:gamma=1,cas=strength=0.8,hflip,transpose=1]",
            a.PreviewFilters(1920, 1080));
        Assert.Equal("@viadjust:lavfi=[eq=brightness=0.06:contrast=1:saturation=1:gamma=1,cas=strength=0.8,hflip,transpose=1]",
            a.PreviewFilters(1920, 1080, false));
        Assert.EndsWith("hflip,hflip,vflip]", a.PreviewFilters(1920, 1080, false, 90));
    }

    [Fact]
    public void FileRotationTurnsCropAndFlipsForFfmpeg()
    {
        // Phone video: stored 1920x1080 with a 90° flag – ffmpeg sees 1080x1920 frames.
        var a = new VideoAdjustments { FlipHorizontal = true, Crop = new NormRect(0, 0, 0.5, 1) };
        var f = a.ExportFilters(1920, 1080, 90)!;
        Assert.Equal("crop=1080:960:0:0,vflip", f);
    }

    [Fact]
    public void CropDetectOutputIsParsed()
    {
        const string log = "[Parsed_cropdetect_0 @ 0x1] x1:0 x2:1919 y1:138 y2:941 w:1920 h:800 x:0 y:140 pts:1 t:0.04 crop=1920:800:0:140\n" +
                           "[Parsed_cropdetect_0 @ 0x1] x1:0 x2:1919 y1:138 y2:941 w:1920 h:804 x:0 y:138 pts:2 t:0.08 crop=1920:804:0:138\n";
        Assert.Equal(new PixelRect(0, 138, 1920, 804), VideoAdjustments.ParseCropDetect(log));
        Assert.Null(VideoAdjustments.ParseCropDetect("nothing"));
    }

    [Fact]
    public void EffectsForceReencodingAndAreChained()
    {
        var source = new ExportSource("in.mp4", 10) { Width = 320, Height = 180, Fps = 25 };
        var plan = ExportPlanner.Build(source, [(0, 10)], ExportMode.Fast, "out.mp4", ".", VideoEncoder.Candidates[^1],
            new ExportEffects("crop=160:180:0:0", "volume=1.5"));
        var job = Assert.Single(plan.Jobs);
        var graph = job.Arguments[job.Arguments.ToList().IndexOf("-filter_complex") + 1];
        Assert.EndsWith(";[v]crop=160:180:0:0[vfx];[a]volume=1.5[afx]", graph);
        Assert.Contains("[vfx]", job.Arguments);
        Assert.Contains("[afx]", job.Arguments);
        // Without effects the fast mode still copies.
        var copy = ExportPlanner.Build(source, [(0, 10)], ExportMode.Fast, "out.mp4", ".", null, new ExportEffects(null, ""));
        Assert.Contains("copy", copy.Jobs[0].Arguments);
    }

    // ------------------------------------------------------------------------------------------------ cache and gallery

    [Fact]
    public void ThumbnailStoreKeepsTrimsAndClears()
    {
        var file = Path.Combine(TestFiles.TempFolder(), "cache", "thumbs.db");
        using var store = new ThumbnailStore(file);
        var t = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Local);
        for (var i = 0; i < 20; i++)
        {
            store.Put($"C:\\v\\{i}.mp4", 100 + i, t, new CachedThumbnail(new byte[10_000], i, 320, 180));
        }

        Assert.Equal(20, store.Count());
        Assert.Equal(5, store.Get("c:\\V\\5.mp4", 105, t)!.Duration);
        Assert.Null(store.Get("C:\\v\\5.mp4", 105, t.AddSeconds(5)));
        store.Put("C:\\v\\5.mp4", 999, t, new CachedThumbnail([1, 2, 3], 9, 1, 1));
        Assert.Null(store.Get("C:\\v\\5.mp4", 105, t));
        Assert.Equal(3, store.Get("C:\\v\\5.mp4", 999, t)!.Jpeg.Length);
        store.Trim(100_000);
        Assert.InRange(store.TotalBytes(), 1, 100_000);
        store.Clear();
        Assert.Equal(0, store.Count());
    }

    [Fact]
    public void BrokenCacheFileBehavesLikeAnEmptyCache()
    {
        var file = Path.Combine(TestFiles.TempFolder(), "broken.db");
        File.WriteAllText(file, "this is not a database");
        using var store = new ThumbnailStore(file);
        store.Put("a", 1, DateTime.Now, new CachedThumbnail([1], 0, 1, 1));
        Assert.Null(store.Get("a", 1, DateTime.Now));
        Assert.Equal(0, store.Count());
    }

    [Fact]
    public void GalleryListsFoldersWithPreviewsAndVideos()
    {
        var root = TestFiles.TempFolder();
        Directory.CreateDirectory(Path.Combine(root, "Holiday", "Day 2"));
        Directory.CreateDirectory(Path.Combine(root, "Empty"));
        Directory.CreateDirectory(Path.Combine(root, "Docs"));
        foreach (var f in new[] { "b.mp4", "a.mkv", "Holiday/x.mp4", "Holiday/Day 2/y.mp4", "Holiday/Day 2/z.webm", "Docs/readme.txt" })
        {
            File.WriteAllBytes(Path.Combine(root, f), [0]);
        }

        var level = GalleryScanner.Scan(root, true, SortModes.Name, false, false);
        Assert.Equal(["a.mkv", "b.mp4"], level.Videos.Select(v => v.Name));
        var folder = Assert.Single(level.Folders);
        Assert.Equal("Holiday", folder.Name);
        Assert.Equal(3, folder.VideoCount);
        Assert.Equal("x.mp4", folder.Previews[0].Name);
        Assert.Equal(3, folder.Previews.Count);
        Assert.Empty(GalleryScanner.Scan(root, false, SortModes.Name, false, false).Folders);
    }

    // ------------------------------------------------------------------------------------------------ engine

    private static readonly bool Mpv = MpvPlayer.TryLoad(out _, out _);

    private static bool WaitFor(Func<bool> condition, int ms = 8000)
    {
        var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until && !condition())
        {
            Thread.Sleep(20);
        }

        return condition();
    }

    [Fact]
    public void LibmpvTakesTheAudioChainAndItsCommands()
    {
        if (!Mpv)
        {
            output.WriteLine("libmpv not found – skipped.");
            return;
        }

        using var p = new MpvPlayer(new PlayerOptions { AudioOutput = "null", VideoOutput = "null", HardwareDecoding = false, LogLevel = "warn" });
        p.LogMessage += (l, pre, t) => output.WriteLine($"[{l}] {pre}: {t}");
        p.Open(TestFiles.Clip);
        Assert.True(WaitFor(() => p.IsLoaded && p.Position > 0.1));
        var fx = new AudioEffects { EqualizerOn = true, NightMode = true, Volume = 160 };
        fx.Gains = EqualizerPresets.Gains(EqualizerPresets.Cinema);
        Assert.True(p.SetAudioFilters(fx.BuildChain()), fx.BuildChain());
        Thread.Sleep(300);
        Assert.Contains("vieq0", p.GetString("af") ?? "");
        Assert.True(p.AudioFilterCommand(AudioEffects.Label(3), "g", "-6", AudioEffects.FilterOf(3)), "equalizer gain command");
        Assert.True(p.AudioFilterCommand(AudioEffects.BoostLabel, "volume", "1.9", "volume"), "boost command");
        var before = p.Position;
        Assert.True(WaitFor(() => p.Position > before + 0.3, 3000), "keeps playing with the chain");
        Assert.True(p.SetAudioFilters(""));
    }

    [Fact]
    public void LibmpvTakesThePreviewFiltersCropAndRotation()
    {
        if (!Mpv)
        {
            output.WriteLine("libmpv not found – skipped.");
            return;
        }

        using var p = new MpvPlayer(new PlayerOptions { AudioOutput = "null", VideoOutput = "null", HardwareDecoding = false, LogLevel = "warn" });
        p.LogMessage += (l, pre, t) => output.WriteLine($"[{l}] {pre}: {t}");
        p.Open(TestFiles.Clip);
        Assert.True(WaitFor(() => p.IsLoaded && p.StorageSize is not null));
        Assert.Equal((320, 180), p.StorageSize);
        var a = new VideoAdjustments { Brightness = 30, Hue = 40, Sharpness = 30, FlipVertical = true, Rotation = 90, Crop = new NormRect(0, 0, 0.5, 0.5) };
        Assert.True(p.SetVideoFilters(a.PreviewFilters(320, 180)), a.PreviewFilters(320, 180));
        var before = p.Position;
        Assert.True(WaitFor(() => p.Position > before + 0.3, 3000), "keeps playing with the filters");
        WaitFor(() => p.GetLong("video-out-params/w") is 160 or 90, 3000);
        output.WriteLine($"out {p.GetLong("video-out-params/w")}x{p.GetLong("video-out-params/h")} rotate {p.GetLong("video-out-params/rotate")}");
        Assert.True(p.GetLong("video-out-params/w") * p.GetLong("video-out-params/h") == 160 * 90, "cropped frames");
        Assert.True(p.SetVideoFilters(""));
    }

    [Fact]
    public async Task FfmpegMakesThumbnailsAndFindsBlackBars()
    {
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null)
        {
            output.WriteLine("ffmpeg not found – skipped.");
            return;
        }

        FfmpegTool.Override = ffmpeg;
        var thumb = await FfmpegFrames.ThumbnailAsync(TestFiles.Clip, 160, CancellationToken.None);
        Assert.NotNull(thumb);
        Assert.True(thumb!.Jpeg.Length > 500 && thumb.Jpeg[0] == 0xFF && thumb.Jpeg[1] == 0xD8, "JPEG");
        Assert.InRange(thumb.Duration, 3.9, 4.2);
        Assert.Equal((320, 180), (thumb.Width, thumb.Height));
        Assert.Null(await FfmpegFrames.ThumbnailAsync(Path.Combine(TestFiles.TempFolder(), "missing.mp4"), 160, CancellationToken.None));

        // Letterboxed test clip: 320x240 with black bars of 30 px.
        var dir = TestFiles.TempFolder();
        var boxed = Path.Combine(dir, "boxed.mp4");
        using (var proc = System.Diagnostics.Process.Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=320x180:d=3:r=25",
                   "-vf", "pad=320:240:0:30:black", "-c:v", "libx264", "-pix_fmt", "yuv420p", boxed]))
        {
            await proc!.WaitForExitAsync();
        }

        var bars = await FfmpegFrames.DetectBlackBarsAsync(boxed, 0, CancellationToken.None);
        Assert.NotNull(bars);
        Assert.InRange(bars!.Value.Y, 28, 32);
        Assert.InRange(bars.Value.Height, 176, 184);
    }

    [Fact]
    public async Task EditedExportRendersTheFilters()
    {
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null || !Mpv)
        {
            output.WriteLine("ffmpeg or libmpv not found – skipped.");
            return;
        }

        FfmpegTool.Override = ffmpeg;
        var encoder = await FfmpegTool.FindEncoderAsync();
        var dir = TestFiles.TempFolder();
        var outFile = Path.Combine(dir, "edited.mp4");
        var a = new VideoAdjustments { Contrast = 20, Rotation = 90, Crop = new NormRect(0, 0, 0.5, 1) };
        var fx = new AudioEffects { EqualizerOn = true, Volume = 100 };
        fx.Gains[0] = 6;
        var source = new ExportSource(TestFiles.Clip, 4.02) { Width = 320, Height = 180, Fps = 25 };
        var plan = ExportPlanner.Build(source, [(0, 2)], ExportMode.Fast, outFile, dir, encoder, new ExportEffects(a.ExportFilters(320, 180), fx.BuildExportFilter()));
        var result = await FfmpegTool.RunAsync(plan, null, CancellationToken.None);
        Assert.True(result.Success, result.Error);

        using var p = new MpvPlayer(new PlayerOptions { AudioOutput = "null", VideoOutput = "null", HardwareDecoding = false, LogLevel = null });
        p.Open(outFile, paused: true);
        Assert.True(WaitFor(() => p.IsLoaded && p.StorageSize is not null));
        // Crop to 160x180, then turned: 180x160.
        Assert.Equal((180, 160), p.StorageSize);
        Assert.InRange(p.Duration, 1.9, 2.15);
    }

    [Fact]
    public async Task RotatedPhoneVideoInTheSoftwareRendererDoesNotCrash()
    {
        // Regression: libmpv's software renderer aborted the process on rotated frames (rotation flag of phone videos).
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null || !Mpv)
        {
            output.WriteLine("ffmpeg or libmpv not found – skipped.");
            return;
        }

        var rotated = Path.Combine(TestFiles.TempFolder(), "phone.mp4");
        using (var proc = System.Diagnostics.Process.Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-display_rotation", "90", "-i", TestFiles.Clip, "-c", "copy", rotated]))
        {
            await proc!.WaitForExitAsync();
        }

        using var p = new MpvPlayer(new PlayerOptions { AudioOutput = "null", HardwareDecoding = false, SoftwareOutput = true, LogLevel = "warn" });
        using var render = new SoftwareRenderContext(p);
        var frames = 0;
        render.FrameReady += () => Interlocked.Increment(ref frames);
        render.SetTargetSize(640, 360);
        p.Open(rotated);
        Assert.True(WaitFor(() => p.IsLoaded && frames > 3));
        Assert.Equal(270, p.FileRotation);
        var turn = VideoAdjustments.RotationFilter(p.FileRotation);
        Assert.Equal("transpose=2", turn);
        Assert.True(p.SetVideoFilters("@viadjust:lavfi=[" + turn + "]"));
        var before = frames;
        Assert.True(WaitFor(() => frames > before + 10 && p.GetLong("video-out-params/w") == 180, 5000), "portrait frames");
    }

    [Fact]
    public async Task SharpnessIsVisibleOnFullHd()
    {
        // Regression: the 5x5 unsharp mask of 0.0.4 changed a 1080p picture hardly at all.
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null)
        {
            output.WriteLine("ffmpeg not found – skipped.");
            return;
        }

        var dir = TestFiles.TempFolder();
        async Task<long> EdgeBytes(string filter)
        {
            var file = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".pgm");
            using var proc = System.Diagnostics.Process.Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i",
                "testsrc2=s=1920x1080:d=1,gblur=sigma=1.5", "-frames:v", "1", "-vf", filter + ",format=gray,edgedetect=mode=wires:low=0.05:high=0.15",
                "-f", "image2", "-c:v", "pgm", file])!;
            await proc.WaitForExitAsync();
            return File.ReadAllBytes(file).Count(b => b > 128);
        }

        var plain = await EdgeBytes("null");
        var a = new VideoAdjustments { Sharpness = 50 };
        var sharp = await EdgeBytes(a.ColorFilters()!);
        output.WriteLine($"edge pixels: plain {plain}, sharpened {sharp}");
        Assert.True(sharp > plain * 1.15, $"sharpening too weak: {plain} -> {sharp}");
    }

    private static string? FindFfmpeg()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var f = Path.Combine(dir, "ffmpeg");
            if (File.Exists(f))
            {
                return f;
            }
        }

        return null;
    }
}
