using System.Diagnostics;
using VIDEOit.Core.Gallery;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using Xunit;
using Xunit.Abstractions;

namespace VIDEOit.Core.Tests;

/// <summary>0.0.8: large folders, folders that vanish, several windows writing at the same time.</summary>
public sealed class RobustnessTests(ITestOutputHelper output)
{
    [Fact]
    public void GalleryWithThousandsOfFiles()
    {
        var dir = TestFiles.TempFolder();
        for (var i = 0; i < 3000; i++)
        {
            File.WriteAllBytes(Path.Combine(dir, $"video{i:0000}.mp4"), []);
        }

        for (var i = 0; i < 40; i++)
        {
            var sub = Directory.CreateDirectory(Path.Combine(dir, $"folder{i:00}"));
            for (var j = 0; j < 50; j++)
            {
                File.WriteAllBytes(Path.Combine(sub.FullName, $"clip{j}.mkv"), []);
            }
        }

        var sw = Stopwatch.StartNew();
        var level = GalleryScanner.Scan(dir, false, "Name", false, false);
        output.WriteLine($"3000 files + 40 folders in {sw.ElapsedMilliseconds} ms");
        Assert.Equal(3000, level.Videos.Count);
        Assert.Empty(level.Folders);
        Assert.True(sw.ElapsedMilliseconds < 10000);

        sw.Restart();
        var deep = GalleryScanner.Scan(dir, true, "Date", true, false);
        output.WriteLine($"with sub folder tiles: {deep.Videos.Count} videos, {deep.Folders.Count} folders in {sw.ElapsedMilliseconds} ms");
        Assert.Equal(3000, deep.Videos.Count);
        Assert.Equal(40, deep.Folders.Count);
        Assert.All(deep.Folders, f => Assert.Equal(50, f.VideoCount));
    }

    [Fact]
    public void ScanCanBeCancelledAndSurvivesVanishingFolders()
    {
        var dir = TestFiles.TempFolder();
        for (var i = 0; i < 20; i++)
        {
            var sub = Directory.CreateDirectory(Path.Combine(dir, $"f{i}"));
            File.WriteAllBytes(Path.Combine(sub.FullName, "a.mp4"), []);
        }

        // Cancelled: stops quietly without folder tiles (the caller drops the result).
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = Record.Exception(() => GalleryScanner.Scan(dir, true, "Name", false, false, cts.Token));
        Assert.True(cancelled is null or OperationCanceledException);

        // A folder that is gone (network drive offline, deleted meanwhile) is no crash.
        var gone = Path.Combine(dir, "gone");
        var ex = Record.Exception(() => GalleryScanner.Scan(gone, true, "Name", false, false));
        output.WriteLine(ex is null ? "missing folder: empty result" : "missing folder: " + ex.GetType().Name);
        Assert.True(ex is null or DirectoryNotFoundException or IOException);

        // Folders removed while scanning in parallel.
        var scan = Task.Run(() => GalleryScanner.Scan(dir, true, "Name", false, false));
        for (var i = 0; i < 20; i += 2)
        {
            try
            {
                Directory.Delete(Path.Combine(dir, $"f{i}"), true);
            }
            catch (IOException)
            {
            }
        }

        var during = Record.Exception(() => scan.GetAwaiter().GetResult());
        Assert.True(during is null or DirectoryNotFoundException or IOException, during?.ToString());
    }

    /// <summary>Two windows change different settings at the same time: both changes survive (no lost update).</summary>
    [Fact]
    public void TwoWindowsSaveSettings()
    {
        var paths = Storage.AppPaths.ForRoot(TestFiles.TempFolder());
        var storeA = new SettingsStore(paths);
        var storeB = new SettingsStore(paths);
        var a = storeA.Load();
        var b = storeB.Load();
        var baseA = a.Clone();
        var baseB = b.Clone();
        a.Volume = 33;
        b.GalleryTileSize = 300;
        storeA.Save(a, baseA);
        storeB.Save(b, baseB);
        var loaded = new SettingsStore(paths).Load();
        Assert.Equal(33, loaded.Volume);
        Assert.Equal(300, loaded.GalleryTileSize);
    }

    /// <summary>Resume positions written from several windows in parallel: the file stays valid, every position is kept.</summary>
    [Fact]
    public async Task ResumeStoreParallelWriters()
    {
        var file = Path.Combine(TestFiles.TempFolder(), "resume.json");
        var stores = Enumerable.Range(0, 3).Select(_ => new ResumeStore(file)).ToList();
        await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Task.Run(() => stores[i % 3].Set($@"C:\v\{i}.mp4", 120, 600))));
        var check = new ResumeStore(file);
        var kept = Enumerable.Range(0, 60).Count(i => check.Get($@"C:\v\{i}.mp4") is not null);
        output.WriteLine($"{kept}/60 positions kept");
        Assert.True(kept >= 1);
        Assert.Equal(60, kept);
    }
}
