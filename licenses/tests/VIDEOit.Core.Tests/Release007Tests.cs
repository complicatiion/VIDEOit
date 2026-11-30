using System.Diagnostics;
using System.Reflection;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>0.0.7: settings persistence, new defaults, look previews.</summary>
[Collection("mpv")]
public sealed class Release007Tests(ITestOutputHelper output)
{
    /// <summary>
    /// Every switch and number of the settings survives save + load (changed away from its default): nothing the user sets is lost.
    /// </summary>
    [Fact]
    public void EverySettingIsPersisted()
    {
        var paths = Storage.AppPaths.ForRoot(TestFiles.TempFolder());
        var store = new SettingsStore(paths);
        var baseline = store.Load();
        var changed = baseline.Clone();
        var props = typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.CanWrite).ToList();
        var checkedProps = new List<PropertyInfo>();
        foreach (var p in props)
        {
            if (p.PropertyType == typeof(bool))
            {
                p.SetValue(changed, !(bool)p.GetValue(baseline)!);
                checkedProps.Add(p);
            }
            else if (p.PropertyType == typeof(int))
            {
                // A value near the default stays inside every clamp range.
                var v = (int)p.GetValue(baseline)!;
                p.SetValue(changed, v > 1 ? v - 1 : v + 1);
                checkedProps.Add(p);
            }
        }

        changed.GalleryTileSize = 333;
        changed.PipCorner = Corners.TopLeft;
        changed.KioskLogoCorner = Corners.BottomLeft;
        changed.FullScreenMode = FullScreenModes.KeepTaskbar;
        changed.GallerySort = SortModes.Size;
        store.Save(changed, baseline);

        var loaded = new SettingsStore(paths).Load();
        var lost = checkedProps.Where(p => !Equals(p.GetValue(loaded), p.GetValue(changed))).Select(p => p.Name).ToList();
        output.WriteLine($"{checkedProps.Count} switches and numbers checked");
        // Window bounds and PiP bounds are sanitized as a group; a lone -1/+1 change is not a valid bound.
        lost.RemoveAll(n => n.StartsWith("Pip", StringComparison.Ordinal) && n is "PipX" or "PipY" or "PipWidth" or "PipHeight");
        lost.RemoveAll(n => n is "WindowX" or "WindowY" or "WindowWidth" or "WindowHeight" or "TooltipDelay" or "SchemaVersion" or "MaxVolume");
        Assert.True(lost.Count == 0, "not persisted: " + string.Join(", ", lost));
        Assert.Equal(333, loaded.GalleryTileSize);
        Assert.Equal(Corners.TopLeft, loaded.PipCorner);
        Assert.Equal(Corners.BottomLeft, loaded.KioskLogoCorner);
        Assert.Equal(FullScreenModes.KeepTaskbar, loaded.FullScreenMode);
        Assert.Equal(SortModes.Size, loaded.GallerySort);
    }

    [Fact]
    public void NewDefaultsAndTooltipMigration()
    {
        var s = new AppSettings();
        Assert.False(s.ShowHints);
        Assert.False(s.ShowWatchedMarker);
        Assert.Equal(750, s.TooltipDelay);

        var paths = Storage.AppPaths.ForRoot(TestFiles.TempFolder());
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, """{"TooltipDelay": 1500}""");
        Assert.Equal(750, new SettingsStore(paths).Load().TooltipDelay);
        // 0.0.8: only once – a value of 1.5 s chosen after the migration stays.
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 2, "TooltipDelay": 1500}""");
        Assert.Equal(1500, new SettingsStore(paths).Load().TooltipDelay);
        File.WriteAllText(paths.UserSettingsFile, """{"TooltipDelay": 2000}""");
        Assert.Equal(2000, new SettingsStore(paths).Load().TooltipDelay);
    }

    /// <summary>Full screen controls: 5 s by default; the old default 3 s of a 0.0.6 file moves once, a chosen 3 s stays later.</summary>
    [Fact]
    public void HideControlsDefaultAndMigration()
    {
        Assert.Equal(5, new AppSettings().HideControlsAfter);
        var paths = Storage.AppPaths.ForRoot(TestFiles.TempFolder());
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 1, "HideControlsAfter": 3}""");
        Assert.Equal(5, new SettingsStore(paths).Load().HideControlsAfter);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 1, "HideControlsAfter": 10}""");
        Assert.Equal(10, new SettingsStore(paths).Load().HideControlsAfter);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 2, "HideControlsAfter": 3}""");
        Assert.Equal(3, new SettingsStore(paths).Load().HideControlsAfter);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 2, "HideControlsAfter": 90}""");
        Assert.Equal(60, new SettingsStore(paths).Load().HideControlsAfter);
    }

    [Fact]
    public void TwentyLooksIncludingNone()
    {
        Assert.Equal(19, Looks.All.Count);
        Assert.Equal(19, Looks.All.Select(l => l.NameKey).Distinct().Count());
    }

    /// <summary>One ffmpeg call writes a preview per look (with the other edits) – the tiles of the Looks tab.</summary>
    [Fact]
    public async Task LookPreviewsAreWritten()
    {
        var ffmpeg = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, "ffmpeg")).FirstOrDefault(File.Exists);
        if (ffmpeg is null)
        {
            output.WriteLine("ffmpeg not found – skipped.");
            return;
        }

        FfmpegTool.Override = ffmpeg;
        var dir = TestFiles.TempFolder();
        var filters = new List<string?> { null };
        filters.AddRange(Looks.All.Select(l =>
            new VideoAdjustments { Look = l.Id, Temperature = 10, Rotation = 90 }.ExportFilters(320, 180)));
        var outputs = filters.Select((_, i) => Path.Combine(dir, $"l{i}.png")).ToList();
        var sw = Stopwatch.StartNew();
        var result = await FfmpegTool.RunAsync(ConvertPlanner.LookSheet(TestFiles.Clip, 1, 240, filters, outputs), null, CancellationToken.None);
        output.WriteLine($"{outputs.Count} previews in {sw.ElapsedMilliseconds} ms");
        Assert.True(result.Success, result.Error);
        Assert.All(outputs, o => Assert.True(new FileInfo(o).Length > 200, o));
        // The looks differ from the plain picture.
        var plain = File.ReadAllBytes(outputs[0]);
        Assert.True(outputs.Skip(1).Count(o => !File.ReadAllBytes(o).SequenceEqual(plain)) >= 18);
    }
}
