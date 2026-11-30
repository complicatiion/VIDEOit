using System.Diagnostics;
using VIDEOit.Core.Cli;
using VIDEOit.Core.Diagnostics;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Gallery;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>0.0.6: log filter, command line, kiosk/PiP settings, looks and temperature, converter, cache viewer, stores.</summary>
[Collection("mpv")]
public sealed class Release006Tests(ITestOutputHelper output)
{
    private static readonly bool Mpv = MpvPlayer.TryLoad(out _, out _);
    private static readonly string? Ffmpeg = FindFfmpeg();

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

    private bool NoFfmpeg()
    {
        if (Ffmpeg is null)
        {
            output.WriteLine("ffmpeg not found – skipped.");
            return true;
        }

        FfmpegTool.Override = Ffmpeg;
        return false;
    }

    // ------------------------------------------------------------------------------------------------ libmpv log filter

    [Theory]
    [InlineData("ffmpeg", "NULL: missing picture in access unit with size 5", MpvLogKind.Benign)]
    [InlineData("ffmpeg/video", "h264: Failed setup for format d3d11: hwaccel initialisation returned error.", MpvLogKind.HardwareFallback)]
    [InlineData("ffmpeg/video", "h264: no frame!", MpvLogKind.HardwareFallback)]
    [InlineData("ffmpeg", "CUDA: Cannot load nvcuda.dll", MpvLogKind.HardwareFallback)]
    [InlineData("ffmpeg", "CUDA: Could not dynamically load CUDA", MpvLogKind.HardwareFallback)]
    [InlineData("vo", "Failed to create the render context", MpvLogKind.Normal)]
    [InlineData("ffmpeg/demuxer", "mov: stream 0, timescale not set", MpvLogKind.Normal)]
    public void LogFilterSortsKnownNoise(string prefix, string text, MpvLogKind kind) => Assert.Equal(kind, MpvLogFilter.Classify(prefix, text));

    [Fact]
    public void HardwareDecoderListLeavesOutCudaWithoutNvidia()
    {
        var copy = MpvPlayer.HwdecList(true);
        var direct = MpvPlayer.HwdecList(false);
        if (OperatingSystem.IsWindows())
        {
            Assert.StartsWith("d3d11va-copy", copy);
            Assert.StartsWith("d3d11va", direct);
            Assert.Equal(File.Exists(Path.Combine(Environment.SystemDirectory, "nvcuda.dll")), copy.Contains("nvdec"));
        }
        else
        {
            Assert.Equal("auto-copy-safe", copy);
            Assert.Equal("auto-safe", direct);
        }
    }

    // ------------------------------------------------------------------------------------------------ command line

    [Fact]
    public void NewFlagsAreParsed()
    {
        var a = CommandLine.Parse(["--kiosk", "--fullscreen-taskbar", "--autostart", @"C:\v"]);
        Assert.True(a.Kiosk);
        Assert.True(a.FullScreenTaskbar);
        Assert.True(a.Autostart);
        Assert.Empty(a.Errors);

        var c = CommandLine.Parse(["--convert", "--preset", "WEB", "a.mp4", "b.mkv"]);
        Assert.True(c.Convert);
        Assert.Equal("web", c.Preset);
        Assert.Equal(["a.mp4", "b.mkv"], c.Files);

        Assert.True(CommandLine.Parse(["--still", "x.mp4"]).Still);

        // The preset value is not a path: forwarding keeps it as it is.
        var forwarded = CommandLine.Absolutize(["--convert", "--preset", "web", "clip.mp4"], Path.GetTempPath());
        Assert.Equal("web", forwarded[2]);
        Assert.True(Path.IsPathRooted(forwarded[3]));
    }

    // ------------------------------------------------------------------------------------------------ settings

    [Fact]
    public void KioskPipAndWindowSettingsAreSanitized()
    {
        var paths = Storage.AppPaths.ForRoot(TestFiles.TempFolder());
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile,
            """
            {"PipCorner": "middle", "PipControls": "always", "PipHoverOpacity": 5, "FullScreenMode": "keeptaskbar",
             "KioskLogoCorner": "nowhere", "KioskLogoSize": 99, "KioskLogoOpacity": 0, "KioskSource": null,
             "SeekStep": 15, "SeekStepLarge": 9999}
            """);
        var s = new SettingsStore(paths).Load();
        Assert.Equal(Corners.BottomRight, s.PipCorner);
        Assert.Equal(PipControlModes.Always, s.PipControls);
        Assert.Equal(30, s.PipHoverOpacity);
        Assert.Equal(FullScreenModes.KeepTaskbar, s.FullScreenMode);
        Assert.Equal(Corners.TopRight, s.KioskLogoCorner);
        Assert.Equal(40, s.KioskLogoSize);
        Assert.Equal(10, s.KioskLogoOpacity);
        Assert.Equal("", s.KioskSource);
        Assert.Equal(15, s.SeekStep);
        Assert.Equal(3600, s.SeekStepLarge);
        Assert.False(s.KioskMode);
        Assert.False(s.Autostart);
        Assert.True(s.MediaControls);
        Assert.True(s.ShowFolderPosition);
        Assert.True(s.KioskLoop);
        Assert.True(s.KioskLockKeys);
    }

    // ------------------------------------------------------------------------------------------------ stores

    [Fact]
    public void RenamedFilesKeepPositionAndWatchedMark()
    {
        var dir = TestFiles.TempFolder();
        var resume = new ResumeStore(Path.Combine(dir, "positions.json"));
        var watched = new WatchedStore(Path.Combine(dir, "watched.json"));
        var from = Path.Combine(dir, "a.mp4");
        var to = Path.Combine(dir, "b.mp4");
        resume.Set(from, 120, 600);
        watched.Mark(from);
        resume.Move(from, to);
        watched.Move(from, to);
        Assert.Null(resume.Get(from));
        Assert.Equal(120, resume.Get(to));
        Assert.False(watched.Contains(from));
        Assert.True(watched.Contains(to));
    }

    [Fact]
    public void CacheViewerGroupsByFolderAndRemovesOne()
    {
        var dir = TestFiles.TempFolder();
        using var store = new ThumbnailStore(Path.Combine(dir, "thumbs.db"));
        var a = Path.Combine(dir, "A");
        var b = Path.Combine(dir, "B");
        var now = DateTime.Now;
        store.Put(Path.Combine(a, "1.mp4"), 10, now, new CachedThumbnail(new byte[1000], 10, 16, 9));
        store.Put(Path.Combine(a, "2.mp4"), 10, now, new CachedThumbnail(new byte[1000], 10, 16, 9));
        store.Put(Path.Combine(b, "3.mp4"), 10, now, new CachedThumbnail(new byte[500], 10, 16, 9));
        // A sub-folder of A is its own folder and stays when A is removed.
        store.Put(Path.Combine(a, "sub", "4.mp4"), 10, now, new CachedThumbnail(new byte[100], 10, 16, 9));

        var folders = store.Folders();
        Assert.Equal(3, folders.Count);
        Assert.Equal(a, folders[0].Folder);
        Assert.Equal(2, folders[0].Count);
        Assert.Equal(2000, folders[0].Bytes);

        Assert.Equal(2, store.RemoveFolder(a));
        Assert.Equal(2, store.Count());
        Assert.DoesNotContain(store.Folders(), f => f.Folder == a);
    }

    // ------------------------------------------------------------------------------------------------ looks and temperature

    [Fact]
    public void LooksAreNeutralAtZeroAndPartOfTheFilters()
    {
        var a = new VideoAdjustments();
        Assert.True(a.IsNeutral);
        a.Look = "sepia";
        a.LookStrength = 0;
        Assert.True(a.IsNeutral);
        a.LookStrength = 60;
        Assert.False(a.IsNeutral);
        Assert.Contains("colorchannelmixer", a.ColorFilters());
        a.Look = "unknown";
        Assert.True(a.IsNeutral);
        a.Look = null;
        a.Temperature = 50;
        Assert.Contains("colortemperature=temperature=5000", a.ColorFilters());
        a.Temperature = -50;
        Assert.Contains("colortemperature=temperature=9500", a.ColorFilters());
        a.Reset();
        Assert.True(a.IsNeutral);
        Assert.Equal(100, a.LookStrength);
        Assert.Equal(19, Looks.All.Count);
        Assert.Equal(Looks.All.Count, Looks.All.Select(l => l.Id).Distinct().Count());
    }

    /// <summary>Every look (and the temperature) is a valid ffmpeg filter at several strengths.</summary>
    [Fact]
    public void LooksRunInFfmpeg()
    {
        if (NoFfmpeg())
        {
            return;
        }

        var filters = Looks.All.SelectMany(l => new[] { l.Filter(0.3), l.Filter(1) })
            .Append(new VideoAdjustments { Temperature = 80, Look = "cinema", Sharpness = 20 }.ColorFilters()!)
            .Append(new VideoAdjustments { Temperature = -80 }.ColorFilters()!);
        foreach (var vf in filters)
        {
            var psi = new ProcessStartInfo(Ffmpeg!)
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                ArgumentList = { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=s=160x90:d=0.2", "-vf", vf, "-f", "null", "-" }
            };
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, vf + " → " + err);
        }
    }

    /// <summary>The preview in libmpv takes the looks too (same filter strings in the "vf" lavfi graph).</summary>
    [Fact]
    public void LibmpvTakesTheLooks()
    {
        if (!Mpv)
        {
            output.WriteLine("libmpv not found – skipped.");
            return;
        }

        using var p = new MpvPlayer(new PlayerOptions { AudioOutput = "null", VideoOutput = "null", HardwareDecoding = false, LogLevel = null });
        p.Open(TestFiles.Clip);
        var until = Environment.TickCount64 + 8000;
        while (Environment.TickCount64 < until && !(p.IsLoaded && p.StorageSize is not null))
        {
            Thread.Sleep(20);
        }

        foreach (var look in Looks.All)
        {
            var a = new VideoAdjustments { Look = look.Id, LookStrength = 70, Temperature = 30 };
            var vf = a.PreviewFilters(320, 180);
            Assert.True(p.SetVideoFilters(vf), vf);
        }

        Assert.True(p.SetVideoFilters(""));
    }

    // ------------------------------------------------------------------------------------------------ converter

    [Fact]
    public void EmailBitrateFitsTheSize()
    {
        // 10 minutes into 20 MB: total ≈ 263 kbit/s, minus 96 kbit/s audio.
        var br = ConvertPlanner.EmailBitrate(600, 20)!.Value;
        Assert.InRange(br, 150_000, 200_000);
        Assert.Equal(360, ConvertPlanner.EmailHeight(br));
        Assert.Equal(720, ConvertPlanner.EmailHeight(2_000_000));
        Assert.Equal(120_000, ConvertPlanner.EmailBitrate(36_000, 5));
        Assert.Null(ConvertPlanner.EmailBitrate(0, 20));
    }

    [Fact]
    public void ProbeParsesFfmpegSummary()
    {
        const string text = """
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'clip.mp4':
              Duration: 00:01:23.45, start: 0.000000, bitrate: 512 kb/s
              Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(progressive), 1920x1080 [SAR 1:1 DAR 16:9], 400 kb/s, 25 fps
              Stream #0:1[0x2](und): Audio: aac (LC) (mp4a / 0x6134706D), 48000 Hz, stereo, fltp, 128 kb/s
            """;
        var (d, w, h, v, a) = ExportPlanner.ParseProbe(text);
        Assert.Equal(83.45, d, 2);
        Assert.Equal((1920, 1080), (w, h));
        Assert.True(v);
        Assert.True(a);
        var audioOnly = ExportPlanner.ParseProbe("  Duration: 00:00:10.00\n  Stream #0:0: Audio: mp3, 44100 Hz\n  Stream #0:1: Video: mjpeg, yuvj420p, 500x500 (attached pic)");
        Assert.False(audioOnly.HasVideo);
        Assert.True(audioOnly.HasAudio);
    }

    [Fact]
    public void PlansHaveTheRightShape()
    {
        var src = new ExportSource(@"C:\v\clip.mp4", 120) { Width = 3840, Height = 2160 };
        var web = ConvertPlanner.Build(src, new ConvertOptions(ConvertFormat.Web), @"C:\v\clip_web.mp4", ConvertEncoder.H264[3]);
        var args = string.Join(" ", web.Jobs[0].Arguments);
        Assert.Contains("min(1080,ih)", args);
        Assert.Contains("+faststart", args);
        Assert.Contains("libx264", args);

        var hevc = ConvertPlanner.Build(src, new ConvertOptions(ConvertFormat.Mp4Hevc) { Quality = ConvertQuality.High }, @"C:\v\o.mp4", ConvertEncoder.Hevc[0]);
        Assert.Contains("-cq 21", string.Join(" ", hevc.Jobs[0].Arguments));
        Assert.Contains("hvc1", string.Join(" ", hevc.Jobs[0].Arguments));

        var mail = ConvertPlanner.Build(src, new ConvertOptions(ConvertFormat.Email) { EmailMb = 10 }, @"C:\v\o.mp4", ConvertEncoder.H264[0]);
        var m = string.Join(" ", mail.Jobs[0].Arguments);
        Assert.Contains("-maxrate", m);
        Assert.Contains("-b:a 96k", m);

        var gif = ConvertPlanner.Build(src, new ConvertOptions(ConvertFormat.Gif) { Start = 10, Length = 500 }, @"C:\v\o.gif", null);
        Assert.Equal(ConvertPlanner.MaxClipSeconds, gif.TotalDuration);
        Assert.Contains("palettegen", string.Join(" ", gif.Jobs[0].Arguments));

        var mp3 = ConvertPlanner.Build(src, new ConvertOptions(ConvertFormat.AudioMp3), @"C:\v\o.mp3", null);
        Assert.Contains("-vn", mp3.Jobs[0].Arguments);
        Assert.Equal(".opus", ConvertPlanner.Extension(ConvertFormat.AudioOpus));
        Assert.Equal("_web", ConvertPlanner.Suffix(ConvertFormat.Web));
    }

    /// <summary>Every format really converts the test clip with the ffmpeg of this machine (software encoders).</summary>
    [Fact]
    public async Task EveryFormatConverts()
    {
        if (NoFfmpeg())
        {
            return;
        }

        var dir = TestFiles.TempFolder();
        var (duration, width, height, hasVideo, hasAudio) = await FfmpegTool.ProbeAsync(TestFiles.Clip);
        Assert.True(duration > 1);
        Assert.Equal((320, 180), (width, height));
        Assert.True(hasVideo);
        var source = new ExportSource(TestFiles.Clip, duration) { Width = width, Height = height, HasAudio = hasAudio };
        var h264 = await FfmpegTool.FindConvertEncoderAsync(false, allowHardware: false);
        var hevc = await FfmpegTool.FindConvertEncoderAsync(true, allowHardware: false);
        Assert.Equal("libx264", h264?.Name);
        output.WriteLine($"HEVC encoder: {hevc?.Name ?? "none"}");
        foreach (var format in Enum.GetValues<ConvertFormat>())
        {
            if (ConvertPlanner.IsAudio(format) && !hasAudio || format == ConvertFormat.Mp4Hevc && hevc is null)
            {
                continue;
            }

            var target = Path.Combine(dir, format + ConvertPlanner.Extension(format));
            var options = new ConvertOptions(format)
            {
                Quality = ConvertQuality.Small,
                MaxHeight = 120,
                EmailMb = 1,
                Start = 0.5,
                Length = 1,
                VideoFilters = new VideoAdjustments { Look = "warm", Temperature = 20 }.ExportFilters(width, height)
            };
            var plan = ConvertPlanner.Build(source, options, target, format == ConvertFormat.Mp4Hevc ? hevc : h264);
            var result = await FfmpegTool.RunAsync(plan, null, CancellationToken.None);
            Assert.True(result.Success, $"{format}: {result.Error}");
            Assert.True(new FileInfo(target).Length > 100, format.ToString());
            if (!ConvertPlanner.IsAudio(format) && !ConvertPlanner.IsClip(format))
            {
                var probe = await FfmpegTool.ProbeAsync(target);
                Assert.True(probe.Height <= 120, $"{format}: height {probe.Height}");
            }
        }
    }

    [Fact]
    public async Task StillFrameIsWritten()
    {
        if (NoFfmpeg())
        {
            return;
        }

        var target = Path.Combine(TestFiles.TempFolder(), "still.png");
        var result = await FfmpegTool.RunAsync(ConvertPlanner.Still(TestFiles.Clip, 1, target), null, CancellationToken.None);
        Assert.True(result.Success, result.Error);
        var png = File.ReadAllBytes(target);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
    }
}
