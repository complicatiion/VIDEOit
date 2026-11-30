using VIDEOit.Core.Files;
using VIDEOit.Core.Settings;
using VIDEOit.Core.Storage;
using Xunit;

namespace VIDEOit.Core.Tests;

public class NamingAndSettingsTests
{
    private static readonly DateTime Now = new(2026, 11, 9, 14, 30, 5);

    [Theory]
    [InlineData("_copy", SuffixProblem.None)]
    [InlineData("_edit_{date}", SuffixProblem.None)]
    [InlineData("-{DATE}_{time}", SuffixProblem.None)]
    [InlineData("", SuffixProblem.Empty)]
    [InlineData("   ", SuffixProblem.Empty)]
    [InlineData("a:b", SuffixProblem.InvalidCharacters)]
    [InlineData("_x.", SuffixProblem.TrailingDotOrSpace)]
    [InlineData("_{user}", SuffixProblem.UnknownPlaceholder)]
    public void ValidatesSuffix(string suffix, SuffixProblem expected) => Assert.Equal(expected, CopyNaming.Validate(suffix));

    [Fact]
    public void ExpandsPlaceholders()
    {
        Assert.Equal("clip_edit_2026-11-09_14-30-05.mp4", CopyNaming.Preview("_edit_{date}_{time}", Now));
    }

    [Fact]
    public void CopyPathSkipsExistingFiles()
    {
        var existing = new HashSet<string> { Path.Combine("dir", "clip_copy.mp4"), Path.Combine("dir", "clip_copy (2).mp4") };
        var path = CopyNaming.CopyPath(Path.Combine("dir", "clip.mp4"), "_copy", Now, exists: existing.Contains);
        Assert.Equal(Path.Combine("dir", "clip_copy (3).mp4"), path);
    }

    [Fact]
    public void CopyPathRejectsEmptySuffix() =>
        Assert.Throws<ArgumentException>(() => CopyNaming.CopyPath("clip.mp4", "", Now));

    [Fact]
    public void NaturalSortLikeExplorer()
    {
        var names = new List<string> { "img10.jpg", "img2.jpg", "IMG1.jpg", "img02.jpg", "a.jpg" };
        names.Sort(NaturalComparer.Instance);
        Assert.Equal(new[] { "a.jpg", "IMG1.jpg", "img2.jpg", "img02.jpg", "img10.jpg" }, names);
    }

    private sealed class FakePolicies(Dictionary<string, object> values) : IPolicySource
    {
        public IReadOnlyDictionary<string, object> Read() => values;
    }

    [Fact]
    public void LayersAndPolicies()
    {
        var root = TestFiles.TempFolder();
        var paths = AppPaths.ForRoot(root);
        Directory.CreateDirectory(paths.MachineData);
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.MachineDefaultsFile, """{ "Theme": "System", "UseWindowsAccent": true, "Volume": 60 }""");
        File.WriteAllText(paths.UserSettingsFile, """{ "Theme": "Light", "CacheMB": 100 }""");
        var policies = new FakePolicies(new Dictionary<string, object> { ["CacheMB"] = 50, ["ConfirmOverwrite"] = 0, ["Unknown"] = "x" });

        var store = new SettingsStore(paths, policies);
        var s = store.Load();
        Assert.Equal(ThemeModes.Light, s.Theme);         // user beats machine default
        Assert.True(s.UseWindowsAccent);                 // machine default
        Assert.Equal(60, s.Volume);                      // machine default
        Assert.Equal(50, s.CacheMB);                     // policy beats user
        Assert.False(s.ConfirmOverwrite);                // policy DWORD 0
        Assert.True(s.IsLocked("CacheMB"));
        Assert.False(s.IsLocked("Theme"));

        // Saving keeps the user's own value for a locked setting.
        s.Theme = ThemeModes.Dark;
        store.Save(s);
        var text = File.ReadAllText(paths.UserSettingsFile);
        Assert.Contains("\"CacheMB\": 100", text);
        Assert.Contains("\"Theme\": \"Dark\"", text);
    }

    [Fact]
    public void BrokenFilesFallBackToDefaults()
    {
        var root = TestFiles.TempFolder();
        var paths = AppPaths.ForRoot(root);
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, "{ not json");
        var s = new SettingsStore(paths).Load();
        Assert.Equal(ThemeModes.System, s.Theme);
        Assert.Equal("_copy", s.CopySuffix);
    }

    [Fact]
    public void InvalidValuesAreSanitized()
    {
        var root = TestFiles.TempFolder();
        var paths = AppPaths.ForRoot(root);
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, """{ "CopySuffix": "", "Volume": 500, "Theme": "purple", "Renderer": "gpu", "EndAction": "next", "AudioLanguages": "DE; en, xx1, english" }""");
        var s = new SettingsStore(paths).Load();
        Assert.Equal("_copy", s.CopySuffix);
        Assert.Equal(150, s.Volume); // clamped to the maximum volume (default 150 %)
        Assert.Equal(ThemeModes.System, s.Theme);
        Assert.Equal(RendererModes.Auto, s.Renderer);
        Assert.Equal(EndActions.Next, s.EndAction);
        Assert.Equal("de,en", s.AudioLanguages);
    }
}
