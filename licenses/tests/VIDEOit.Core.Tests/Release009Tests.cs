using VIDEOit.Core.Settings;
using Xunit;

namespace VIDEOit.Core.Tests;

/// <summary>0.0.9: running window by default, transparency effects off, interface elements that can be hidden.</summary>
public sealed class Release009Tests
{
    [Fact]
    public void Defaults()
    {
        var s = new AppSettings();
        Assert.True(s.ReuseWindow);
        Assert.False(s.TransparencyEffects);
        Assert.True(s.ShowEditButton && s.ShowTrimButton && s.ShowConvertButton && s.ShowStillButton && s.ShowNewWindowButton &&
                    s.ShowPipButton && s.ShowSpeedButton && s.ShowAudioTrackButton && s.ShowSubtitleButton && s.EqualizerButton &&
                    s.ShowFolderPosition);
        Assert.Equal(3, AppSettings.CurrentSchema);
    }

    /// <summary>The old default "new window" of a 0.0.8 file moves once; "new window" chosen later stays.</summary>
    [Fact]
    public void ReuseWindowMigration()
    {
        var paths = Storage.AppPaths.ForRoot(TestFiles.TempFolder());
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 2, "ReuseWindow": false}""");
        Assert.True(new SettingsStore(paths).Load().ReuseWindow);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 3, "ReuseWindow": false}""");
        Assert.False(new SettingsStore(paths).Load().ReuseWindow);
    }

    [Fact]
    public void SetupTasksAndInterfacePage()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "build", "installer", "videoit.iss")))
        {
            dir = dir.Parent;
        }

        var text = File.ReadAllText(Path.Combine(dir!.FullName, "build", "installer", "videoit.iss"));
        // Running window: on by default (new task name), transparency: off.
        Assert.Matches(@"Name: ""samewindow"";[^\r\n]*GroupWindows}""\r\n", text);
        Assert.DoesNotContain("Name: \"reusewindow\"", text);
        Assert.Matches(@"Name: ""transparency"";[^\r\n]*Flags: unchecked", text);
        Assert.Contains("\"TransparencyEffects\": ", text);
        // Interface elements page: eleven boxes, all keys of the settings, silent /HIDEUI.
        Assert.Contains("CreateInputOptionPage(wpSelectTasks, CustomMessage('UiCaption')", text);
        Assert.Contains("{param:HIDEUI|}", text);
        foreach (var key in new[] { "ShowEditButton", "ShowTrimButton", "ShowConvertButton", "ShowStillButton", "ShowNewWindowButton", "ShowPipButton",
                     "ShowFolderPosition", "EqualizerButton", "ShowSpeedButton", "ShowAudioTrackButton", "ShowSubtitleButton" })
        {
            Assert.Contains($"Result := '{key}'", text);
            Assert.NotNull(typeof(AppSettings).GetProperty(key));
        }
    }
}
