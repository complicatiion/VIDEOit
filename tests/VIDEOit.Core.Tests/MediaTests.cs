using VIDEOit.Core.Cli;
using VIDEOit.Core.Files;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Core.Storage;
using Xunit;

namespace VIDEOit.Core.Tests;

public class MediaTests
{
    [Theory]
    [InlineData(0, false, "0:00")]
    [InlineData(59.9, false, "0:59")]
    [InlineData(61, false, "1:01")]
    [InlineData(3599, false, "59:59")]
    [InlineData(3600, false, "1:00:00")]
    [InlineData(5025.7, false, "1:23:45")]
    [InlineData(65, true, "0:01:05")]
    [InlineData(double.NaN, false, "0:00")]
    [InlineData(-4, false, "0:00")]
    public void FormatsTime(double seconds, bool hours, string expected) => Assert.Equal(expected, TimeFormat.Format(seconds, hours));

    [Fact]
    public void FormatsPreciseTime()
    {
        Assert.Equal("0:01:02.345", TimeFormat.FormatPrecise(62.345));
        Assert.Equal("0:00.500", TimeFormat.FormatShortPrecise(0.5));
        Assert.Equal("1:02.345", TimeFormat.FormatShortPrecise(62.345));
        Assert.Equal("1:00:00.000", TimeFormat.FormatShortPrecise(3600));
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("1:30", 90)]
    [InlineData("1:02:03", 3723)]
    [InlineData("1:02:03.5", 3723.5)]
    [InlineData("75.25", 75.25)]
    [InlineData(" 0:05 ", 5)]
    public void ParsesTime(string text, double expected)
    {
        Assert.True(TimeFormat.TryParse(text, out var s));
        Assert.Equal(expected, s, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1:2:3:4")]
    [InlineData("1:75")]
    [InlineData("-5")]
    [InlineData("1.5:00")]
    public void RejectsInvalidTime(string text) => Assert.False(TimeFormat.TryParse(text, out _));

    [Fact]
    public void ParsesTrackList()
    {
        const string json = """
            [{"id":1,"type":"video","codec":"h264","selected":true,"demux-w":1920,"demux-h":1080,"demux-fps":23.976},
             {"id":1,"type":"audio","lang":"deu","title":"Deutsch","codec":"aac","demux-channel-count":6,"selected":true,"default":true},
             {"id":2,"type":"audio","lang":"eng","codec":"ac3","audio-channels":2},
             {"id":1,"type":"sub","lang":"deu","codec":"subrip","forced":true,"external":true},
             {"id":"x","type":"audio"},{"type":"video"},{"id":3,"type":"other"}]
            """;
        var tracks = TrackList.Parse(json);
        Assert.Equal(4, tracks.Count);
        var v = tracks[0];
        Assert.Equal((TrackKind.Video, 1920, 1080), (v.Kind, v.Width, v.Height));
        Assert.Equal(23.976, v.Fps, 3);
        var a = tracks[1];
        Assert.True(a.IsSelected && a.IsDefault);
        Assert.Equal("#1 · Deutsch · AAC 5.1", a.Describe(l => l == "deu" ? "Deutsch" : null));
        Assert.Equal("#2 · eng · AC3 Stereo", tracks[2].Describe());
        Assert.Equal("#1 · deu · SUBRIP · forced · ext", tracks[3].Describe());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("{\"a\":1}")]
    [InlineData("[1,2,\"x\"]")]
    public void BrokenTrackListIsEmpty(string? json) => Assert.Empty(TrackList.Parse(json));

    [Fact]
    public void KnowsFormats()
    {
        Assert.True(SupportedFormats.IsVideo("a.MKV"));
        Assert.True(SupportedFormats.IsVideo(@"C:\x\film.m2ts"));
        Assert.False(SupportedFormats.IsVideo("song.mp3"));
        Assert.True(SupportedFormats.IsPlayable("song.mp3"));
        Assert.False(SupportedFormats.IsPlayable("song.mp3", includeAudio: false));
        Assert.True(SupportedFormats.IsSubtitle("x.srt"));
        Assert.False(SupportedFormats.IsPlayable("readme.txt"));
        Assert.All(SupportedFormats.Registered, e => Assert.True(SupportedFormats.IsVideo("x" + e)));
    }

    [Fact]
    public void ScansFolderNaturally()
    {
        var dir = TestFiles.TempFolder();
        foreach (var name in new[] { "clip10.mp4", "clip2.mkv", "clip1.mov", "notes.txt", "song.mp3", "sub.srt" })
        {
            File.WriteAllText(Path.Combine(dir, name), name);
        }

        var videos = FolderScanner.Scan(dir, SortModes.Name, false).Select(f => f.Name).ToList();
        Assert.Equal(["clip1.mov", "clip2.mkv", "clip10.mp4"], videos);
        var withAudio = FolderScanner.Scan(dir, SortModes.Name, true, includeAudio: true).Select(f => f.Name).ToList();
        Assert.Equal(["song.mp3", "clip10.mp4", "clip2.mkv", "clip1.mov"], withAudio);
        Assert.Empty(FolderScanner.Scan(Path.Combine(dir, "missing"), SortModes.Name, false));
    }

    [Fact]
    public void ResumeKeepsOnlyUsefulPositions()
    {
        var store = new ResumeStore(Path.Combine(TestFiles.TempFolder(), "user", "positions.json"));
        store.Set("/v/a.mp4", 300, 3600);
        store.Set("/v/b.mp4", 5, 3600);       // too close to the start
        store.Set("/v/c.mp4", 3595, 3600);    // practically finished
        store.Set("/v/d.mp4", 20, 30);        // short clip
        Assert.Equal(300, store.Get("/v/a.mp4"));
        Assert.Equal(300, store.Get("/V/A.MP4")); // Windows paths are case-insensitive
        Assert.Null(store.Get("/v/b.mp4"));
        Assert.Null(store.Get("/v/c.mp4"));
        Assert.Null(store.Get("/v/d.mp4"));

        // Watched to the end: the old entry is removed.
        store.Set("/v/a.mp4", 3599, 3600);
        Assert.Null(store.Get("/v/a.mp4"));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void ResumeIsLimitedAndSharedBetweenInstances()
    {
        var file = Path.Combine(TestFiles.TempFolder(), "positions.json");
        var one = new ResumeStore(file);
        var two = new ResumeStore(file); // a second window (process) on the same file
        for (var i = 0; i < ResumeStore.MaxEntries + 20; i++)
        {
            (i % 2 == 0 ? one : two).Set($"/v/{i}.mp4", 100, 1000);
        }

        Assert.Equal(ResumeStore.MaxEntries, one.Count);
        Assert.Equal(100, two.Get($"/v/{ResumeStore.MaxEntries + 19}.mp4"));
        Assert.Null(one.Get("/v/0.mp4")); // oldest dropped

        File.WriteAllText(file, "{ broken");
        Assert.Null(one.Get("/v/1.mp4"));
        one.Set("/v/x.mp4", 50, 500);
        Assert.Equal(50, two.Get("/v/x.mp4"));
    }

    [Fact]
    public void ParsesCommandLine()
    {
        var c = CommandLine.Parse(["--start", "1:30", "--mute", "a.mp4", "b.mkv"]);
        Assert.Equal(CliAction.Open, c.Action);
        Assert.Equal(["a.mp4", "b.mkv"], c.Files);
        Assert.Equal(90, c.Start);
        Assert.True(c.Mute);
        Assert.False(c.NewWindow);

        var n = CommandLine.Parse(["--new-window", "--reuse", "--fullscreen", "--paused", "x.mp4"]);
        Assert.True(n.NewWindow);
        Assert.False(n.Reuse); // --new-window wins
        Assert.True(n.FullScreen && n.Paused);

        var empty = CommandLine.Parse([]);
        Assert.Equal(CliAction.Activate, empty.Action);

        var bad = CommandLine.Parse(["--start", "soon", "--bogus", "f.mp4"]);
        Assert.Contains("--bogus", bad.Errors);
        Assert.Contains("--start", bad.Errors);
        Assert.Null(bad.Start);
        Assert.Equal(["soon", "f.mp4"], bad.Files);
    }

    [Fact]
    public void AbsolutizesPathsButNotOptionValues()
    {
        var cwd = Path.GetTempPath();
        var args = CommandLine.Absolutize(["--start", "10", "clip.mp4", "--mute"], cwd);
        Assert.Equal("--start", args[0]);
        Assert.Equal("10", args[1]);
        Assert.Equal(Path.GetFullPath("clip.mp4", cwd), args[2]);
        Assert.Equal("--mute", args[3]);
    }

    [Fact]
    public void ParallelWindowsDoNotUndoEachOthersSettings()
    {
        var paths = AppPaths.ForRoot(TestFiles.TempFolder());
        var store = new SettingsStore(paths);

        // Two windows (processes) start with the same settings.
        var a = store.Load();
        var baseA = a.Clone();
        var b = store.Load();
        var baseB = b.Clone();

        // Window A changes the theme on the settings page and saves.
        a.Theme = ThemeModes.Light;
        store.Save(a, baseA);

        // Window B only stores its size when it closes – the theme of A must survive.
        b.WindowWidth = 900;
        store.Save(b, baseB);

        var result = store.Load();
        Assert.Equal(ThemeModes.Light, result.Theme);
        Assert.Equal(900, result.WindowWidth);
    }
}

public class ShellMenuTests
{
    private static string? RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }

    [Fact]
    public void SetupWritesTheSameContextMenuAsTheApp()
    {
        // The setup (videoit.iss) and VIDEOit (settings page) write the same registry entries – they must not drift apart.
        var iss = RepoFile(Path.Combine("build", "installer", "videoit.iss"));
        Assert.NotNull(iss);
        var text = File.ReadAllText(iss!);
        var (key, entries) = VIDEOit.Platform.Windows.Shell.ShellMenu.Layout().Single();
        Assert.Contains($"MenuKey = '{key}'", text);
        foreach (var name in entries)
        {
            var args = VIDEOit.Platform.Windows.Shell.ShellMenu.ArgumentsOf(name);
            Assert.Contains($"'{name}'", text);
            Assert.Contains($"'{args}'", text);
        }

        Assert.Contains("AppMutex=VIDEOit_Running,Global\\VIDEOit_Running", text);
        Assert.Equal(VIDEOit.Platform.Windows.Native.SingleInstance.SetupMutexName, "VIDEOit_Running");
    }

    [Fact]
    public void LicenseIsGpl3Everywhere()
    {
        // Root copy and licenses/ copy identical, GPL-3.0 text, package metadata and the docs of the engine in place.
        var root = File.ReadAllText(RepoFile("LICENSE.md")!);
        Assert.Equal(root, File.ReadAllText(RepoFile(Path.Combine("licenses", "LICENSE.md"))!));
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", root);
        Assert.Contains("Version 3, 29 June 2007", root);
        Assert.Contains("<PackageLicenseExpression>GPL-3.0-or-later</PackageLicenseExpression>", File.ReadAllText(RepoFile("Directory.Build.props")!));
        foreach (var doc in new[] { "SOURCE-CODE.md", Path.Combine("third-party", "MPV.md"), Path.Combine("third-party", "FFMPEG.md"),
                     Path.Combine("third-party", "ENGINE-COMPONENTS.md") })
        {
            Assert.NotNull(RepoFile(Path.Combine("licenses", doc)));
        }

        Assert.Null(RepoFile(Path.Combine("licenses", "third-party", "LIBMPV-COMPONENTS.md")));
        Assert.DoesNotContain("MIT License", File.ReadAllText(RepoFile(Path.Combine("licenses", "README.md"))!));
    }

    [Fact]
    public void SetupAndExeShowOnlyTheBrandAsPublisher()
    {
        // Windows shows these values as publisher/company (Apps & Features, file properties): always the brand.
        const string brand = "sksdesign | complicatiion";
        var text = File.ReadAllText(RepoFile(Path.Combine("build", "installer", "videoit.iss"))!);
        foreach (var key in new[] { "AppPublisher", "AppContact", "VersionInfoCompany" })
        {
            Assert.Contains($"{key}={brand}\r\n", text);
        }

        var props = File.ReadAllText(RepoFile("Directory.Build.props")!);
        Assert.Contains($"<Company>{brand}</Company>", props);
        Assert.Contains($"<Authors>{brand}</Authors>", props);
        Assert.Contains($"<Copyright>Copyright © 2026 {brand}</Copyright>", props);
    }

    [Fact]
    public void SetupDefaultsMatchTheApp()
    {
        // System-wide by default, design "as Windows", automatic language, hints off (0.0.7 – like the app default).
        var text = File.ReadAllText(RepoFile(Path.Combine("build", "installer", "videoit.iss"))!);
        Assert.Contains("PrivilegesRequired=admin", text);
        Assert.Matches(@"Name: ""themesystem"";[^\r\n]*Flags: exclusive\r\n", text);
        Assert.Matches(@"Name: ""langauto"";[^\r\n]*Flags: exclusive\r\n", text);
        Assert.Matches(@"Name: ""hints"";[^\r\n]*GroupLook}""; Flags: unchecked\r\n", text);
        Assert.Contains("ms-settings:defaultapps?registeredAppMachine=VIDEOit", text);
        Assert.Equal(Settings.ThemeModes.System, new Settings.AppSettings().Theme);
        Assert.Null(new Settings.AppSettings().Language);
    }

    [Fact]
    public void SetupKnowsEveryVideoType()
    {
        var iss = RepoFile(Path.Combine("build", "installer", "videoit.iss"));
        Assert.NotNull(iss);
        var text = File.ReadAllText(iss!);
        foreach (var ext in SupportedFormats.Video)
        {
            Assert.Matches($@"Exts := '[^']*{System.Text.RegularExpressions.Regex.Escape(ext)}(,|')", text);
        }

        // "Recommended" in the setup = the types VIDEOit registers by default.
        foreach (var ext in SupportedFormats.Registered)
        {
            Assert.Matches($@"Recommended := True; F\[\d+\]\.Exts := '[^']*{System.Text.RegularExpressions.Regex.Escape(ext)}(,|')", text);
        }
    }
}
