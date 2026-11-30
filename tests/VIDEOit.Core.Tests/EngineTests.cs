using System.Runtime.InteropServices;
using VIDEOit.Core.Media;
using VIDEOit.Engine.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>
/// Real playback with libmpv (no window, no sound device): the software renderer produces frames, seeking, tracks, chapters,
/// still frames. On machines without libmpv next to the tests (libmpv-2.dll / libmpv.so.2) these tests pass without doing
/// anything and say so in the output.
/// </summary>
[Collection("mpv")]
public sealed class EngineTests(ITestOutputHelper output)
{
    private static readonly bool Available = MpvPlayer.TryLoad(out _, out _);

    /// <summary>Player without a window: decodes everything, shows nothing (vo=null). With <paramref name="rendered"/> the frames go to a render context.</summary>
    private MpvPlayer NewPlayer(bool rendered = false)
    {
        var p = new MpvPlayer(new PlayerOptions
        {
            AudioOutput = "null", VideoOutput = rendered ? null : "null", HardwareDecoding = false, SoftwareOutput = true, LogLevel = "warn"
        });
        p.LogMessage += (level, prefix, text) =>
        {
            try
            {
                output.WriteLine($"[{level}] {prefix}: {text}");
            }
            catch (InvalidOperationException)
            {
                // Test already finished.
            }
        };
        return p;
    }

    private bool Skip()
    {
        if (!Available)
        {
            output.WriteLine("libmpv not found – engine test skipped.");
        }

        return !Available;
    }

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
    public void ReportsVersion()
    {
        if (Skip())
        {
            return;
        }

        Assert.True(MpvPlayer.TryLoad(out var version, out var error));
        Assert.Null(error);
        Assert.Matches(@"^\d+\.\d+$", version);
        output.WriteLine($"libmpv client API {version} from {MpvPlayer.LibraryPath}");
    }

    [Fact]
    public void OpensAndReportsProperties()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer();
        var loaded = 0;
        player.Changed += c =>
        {
            if (c.HasFlag(PlayerChange.Loaded))
            {
                Interlocked.Increment(ref loaded);
            }
        };
        player.Open(TestFiles.Clip, paused: true);
        Assert.True(WaitFor(() => loaded > 0 && player.Duration > 0 && player.VideoWidth > 0));
        Assert.InRange(player.Duration, 3.8, 4.2);
        Assert.Equal(320, player.VideoWidth);
        Assert.Equal(180, player.VideoHeight);
        Assert.True(player.IsPaused);
        Assert.True(player.HasVideo);
        Assert.Contains(player.Tracks, t => t.Kind == TrackKind.Audio && t.Codec == "aac");
        Assert.Equal("mpeg4", player.GetString("video-format") ?? player.Tracks.First(t => t.Kind == TrackKind.Video).Codec);
        Assert.InRange(player.GetDouble("container-fps") ?? 0, 24.9, 25.1);
    }

    [Fact]
    public void SeeksPlaysAndReachesTheEnd()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer();
        player.Open(TestFiles.Clip, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded && player.Duration > 0));

        player.Seek(2.0);
        Assert.True(WaitFor(() => Math.Abs(player.Position - 2.0) < 0.05 && !player.IsSeeking));

        player.SeekRelative(-1);
        Assert.True(WaitFor(() => Math.Abs(player.Position - 1.0) < 0.05));

        player.SetSpeed(4);
        player.Play();
        Assert.True(WaitFor(() => player.EndReached, 10000), "end not reached");
        Assert.True(WaitFor(() => player.IsPaused)); // keep-open: stays on the last frame

        // Play at the end starts over.
        player.Play();
        Assert.True(WaitFor(() => !player.EndReached && player.Position < 3));
    }

    [Fact]
    public void StartsAtPositionAndFrameSteps()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer();
        player.Open(TestFiles.Clip, start: 1.5, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded && Math.Abs(player.Position - 1.5) < 0.05));
        // Let the start seek settle (time-pos first reports the requested time, then the shown frame).
        var settled = player.Position;
        Assert.True(WaitFor(() =>
        {
            Thread.Sleep(150);
            var now = player.Position;
            var stable = !player.IsSeeking && Math.Abs(now - settled) < 0.001;
            settled = now;
            return stable;
        }));
        var before = player.Position;
        player.FrameStep();
        // One frame (40 ms at 25 fps) after the shown one; "start" reports the requested time before the first frame (+0 … 40 ms).
        Assert.True(WaitFor(() => player.Position is var p && p > before + 0.03 && p < before + 0.085), $"{before} → {player.Position}");

        // The start position applies only to that file.
        player.Open(TestFiles.Clip, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded && player.Position < 0.05));
    }

    [Fact]
    public void SwitchesTracksAndReadsChapters()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer();
        player.Open(TestFiles.Tracks, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded && player.Tracks.Count(t => t.Kind == TrackKind.Audio) == 2 && player.Chapters.Count == 2));

        var audio = player.Tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        Assert.Equal("deu", audio[0].Language);
        Assert.Equal("Commentary", audio[1].Title);
        Assert.Contains(player.Tracks, t => t.Kind == TrackKind.Subtitle && t.Language == "deu");
        Assert.Equal(["Intro", "Main"], player.Chapters.Select(c => c.Title));
        Assert.Equal(2.0, player.Chapters[1].Time, 2);

        player.SelectAudio(2);
        Assert.True(WaitFor(() => player.Tracks.Single(t => t.Kind == TrackKind.Audio && t.IsSelected).Id == 2));
        player.SelectAudio(null);
        Assert.True(WaitFor(() => player.Tracks.All(t => t.Kind != TrackKind.Audio || !t.IsSelected)));

        player.SelectSubtitle(null);
        Assert.True(WaitFor(() => player.Tracks.All(t => t.Kind != TrackKind.Subtitle || !t.IsSelected)));
        player.SelectSubtitle(1);
        Assert.True(WaitFor(() => player.Tracks.Any(t => t.Kind == TrackKind.Subtitle && t.IsSelected)));

        player.SetChapter(1);
        Assert.True(WaitFor(() => Math.Abs(player.Position - 2.0) < 0.1 && player.CurrentChapter == 1));
    }

    [Fact]
    public void VolumeMuteLoop()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer();
        player.Open(TestFiles.Clip, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded));
        player.SetVolume(35);
        player.SetMute(true);
        player.SetLoop(true);
        Assert.True(WaitFor(() => Math.Abs(player.Volume - 35) < 0.01 && player.IsMuted && player.IsLooping));
        // libmpv never amplifies (louder = boost filter of the audio chain).
        player.SetVolume(999);
        Assert.True(WaitFor(() => Math.Abs(player.Volume - 100) < 0.01));
        player.SetLoop(false);
        Assert.True(WaitFor(() => !player.IsLooping));
    }

    [Theory]
    [InlineData(@"C:\Videos\clip.mp4", true)]
    [InlineData(@"\\server\share\clip.mkv", true)]
    [InlineData("/home/user/clip.webm", true)]
    [InlineData("clip.mp4", true)]
    [InlineData("http://example.com/clip.mp4", false)]
    [InlineData("https://example.com/clip.m3u8", false)]
    [InlineData("lavf://http://example.com/a", false)]
    [InlineData("av://dshow:video=cam", false)]
    [InlineData("memory://abc", false)]
    [InlineData("file:///C:/clip.mp4", false)]
    [InlineData("-", false)]
    [InlineData("", false)]
    public void OnlyLocalPathsAreLocal(string path, bool local) => Assert.Equal(local, MpvPlayer.IsLocalPath(path));

    [Fact]
    public void RefusesUrlsWithoutTouchingTheNetwork()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer();
        string? failure = null;
        player.Failed += e => failure = e;
        player.Open("http://127.0.0.1:9/clip.mp4");
        Assert.NotNull(failure);
        Assert.False(player.IsLoaded);
        Assert.Null(player.Path);
    }

    [Fact]
    public void LocalPlaylistCannotReachAServer()
    {
        if (Skip())
        {
            return;
        }

        // A local HLS playlist and a local m3u pointing to a server: the engine must not even connect.
        using var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        var port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        var folder = TestFiles.TempFolder();
        var hls = Path.Combine(folder, "remote.m3u8");
        File.WriteAllText(hls, $"#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:10\n#EXTINF:10.0,\nhttp://127.0.0.1:{port}/seg0.ts\n#EXT-X-ENDLIST\n");
        var m3u = Path.Combine(folder, "remote.m3u");
        File.WriteAllText(m3u, $"http://127.0.0.1:{port}/clip.mp4\n");

        foreach (var file in new[] { hls, m3u })
        {
            using var player = NewPlayer();
            player.Open(file);
            Thread.Sleep(2500);
            Assert.False(server.Pending(), $"{Path.GetFileName(file)} made the engine connect to a server");
            Assert.False(player.IsLoaded && player.HasVideo);
        }

        server.Stop();
    }

    [Fact]
    public void ReportsBrokenFiles()
    {
        if (Skip())
        {
            return;
        }

        var broken = Path.Combine(TestFiles.TempFolder(), "broken.mp4");
        File.WriteAllBytes(broken, [.. Enumerable.Range(0, 4096).Select(i => (byte)(i * 7))]);
        using var player = NewPlayer();
        string? failure = null;
        player.Failed += e => failure = e;
        player.Open(broken);
        Assert.True(WaitFor(() => failure is not null));
        Assert.False(player.IsLoaded);
        Assert.NotNull(player.LastError);
    }

    [Fact]
    public unsafe void SoftwareRendererDeliversFrames()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer(rendered: true);
        using var render = new SoftwareRenderContext(player);
        var frames = 0;
        render.FrameReady += () => Interlocked.Increment(ref frames);
        render.SetTargetSize(160, 120); // 4:3 target for a 16:9 video: black bars top and bottom
        player.Open(TestFiles.Clip, start: 1, paused: true);
        Assert.True(WaitFor(() => frames > 0 && render.LatestSize == (160, 120)));

        // Top rows: letterbox (black); middle: the colorful test pattern (the very first frames can still be black).
        var stride = 160 * 4;
        var pixels = new byte[stride * 120];
        static int Brightness(byte[] px, int x, int y) => px[(y * 160 + x) * 4] + px[(y * 160 + x) * 4 + 1] + px[(y * 160 + x) * 4 + 2];
        int Bright()
        {
            fixed (byte* p = pixels)
            {
                return render.CopyLatest((IntPtr)p, 160, 120, stride, out var frame) && frame > 0
                    ? Enumerable.Range(0, 160).Count(x => Brightness(pixels, x, 60) > 150)
                    : 0;
            }
        }

        Assert.True(WaitFor(() => Bright() > 40), $"only {Bright()} bright pixels");
        Assert.True(Brightness(pixels, 80, 2) < 30);
        fixed (byte* p = pixels)
        {
            Assert.False(render.CopyLatest((IntPtr)p, 100, 100, 400, out _)); // wrong size
        }

        // Resizing renders a new frame at the new size even while paused.
        render.SetTargetSize(320, 180);
        Assert.True(WaitFor(() => render.LatestSize == (320, 180)));

        // Playing produces a stream of frames.
        var before = render.FramesRendered;
        player.Play();
        Assert.True(WaitFor(() => render.FramesRendered > before + 10));
    }

    [Fact]
    public void SavesStillFrame()
    {
        if (Skip())
        {
            return;
        }

        using var player = NewPlayer(rendered: true);
        using var render = new SoftwareRenderContext(player);
        render.SetTargetSize(64, 36);
        player.Open(TestFiles.Clip, start: 2, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded && render.FramesRendered > 0));
        var png = Path.Combine(TestFiles.TempFolder(), "still.png");
        Assert.True(player.Screenshot(png));
        Assert.True(File.Exists(png));
        var head = File.ReadAllBytes(png).Take(8).ToArray();
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, head);
    }

    [Fact]
    public void SeveralPlayersRunSideBySide()
    {
        if (Skip())
        {
            return;
        }

        // Each window has its own player – three at once must neither block nor share state.
        var players = Enumerable.Range(0, 3).Select(_ => NewPlayer()).ToList();
        try
        {
            for (var i = 0; i < players.Count; i++)
            {
                players[i].Open(i == 1 ? TestFiles.Tracks : TestFiles.Clip, start: i, paused: true);
            }

            Assert.True(WaitFor(() => players.All(p => p.IsLoaded)));
            players[0].SetVolume(10);
            players[2].SetMute(true);
            Assert.True(WaitFor(() => Math.Abs(players[0].Volume - 10) < 0.01 && players[2].IsMuted));
            Assert.False(players[1].IsMuted);
            Assert.Equal(240, players[1].VideoHeight);
        }
        finally
        {
            foreach (var p in players)
            {
                p.Dispose();
            }
        }
    }

    [Fact]
    public void OpenWaitsForTheRenderContext()
    {
        if (Skip())
        {
            return;
        }

        // The window opens the file before its video surface exists (start from Explorer): playback starts with the surface.
        using var player = NewPlayer(rendered: true);
        player.Open(TestFiles.Clip, start: 1, paused: true);
        Thread.Sleep(300);
        Assert.True(player.IsWaitingForRender);
        Assert.False(player.IsLoaded);
        using var render = new SoftwareRenderContext(player);
        render.SetTargetSize(64, 36);
        Assert.True(WaitFor(() => player.IsLoaded && player.VideoWidth == 320 && render.FramesRendered > 0));
        Assert.False(player.IsWaitingForRender);
        Assert.InRange(player.Position, 0.95, 1.05);
    }

    [Fact]
    public void RendererCanBeReplacedWhilePlaying()
    {
        if (Skip())
        {
            return;
        }

        // OpenGL fails or the user switches to software: the new surface takes over at the same position.
        using var player = NewPlayer(rendered: true);
        var first = new SoftwareRenderContext(player);
        first.SetTargetSize(64, 36);
        player.Open(TestFiles.Clip, start: 2, paused: true);
        Assert.True(WaitFor(() => player.IsLoaded && first.FramesRendered > 0));
        first.Dispose();
        using var second = new SoftwareRenderContext(player);
        second.SetTargetSize(80, 45);
        player.Reload();
        Assert.True(WaitFor(() => second.LatestSize == (80, 45) && player.IsLoaded && Math.Abs(player.Position - 2) < 0.1));
    }

    [Fact]
    public void DisposeIsSafeTwice()
    {
        if (Skip())
        {
            return;
        }

        var player = NewPlayer(rendered: true);
        var render = new SoftwareRenderContext(player);
        player.Open(TestFiles.Clip);
        render.Dispose();
        player.Dispose();
        player.Dispose();
        render.Dispose();
        Assert.True(player.IsDisposed);
        player.Seek(1); // ignored, no crash
    }
}
