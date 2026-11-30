using VIDEOit.App.Localization;

namespace VIDEOit.App.ViewModels;

public sealed record ShortcutRow(string Keys, string Text);

public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutRow> Rows);

/// <summary>The keyboard overlay (F1 / ?): the same keys as the key handler of the main window, grouped.</summary>
public static class Shortcuts
{
    public static IReadOnlyList<ShortcutGroup> Build()
    {
        var ctrl = Loc.T("KeyCtrl");
        var shift = Loc.T("KeyShift");
        string K(string keys) => keys.Replace("Ctrl", ctrl).Replace("Shift", shift).Replace("Space", Loc.T("KeySpace"))
            .Replace("Backspace", Loc.T("KeyBackspace")).Replace("Del", Loc.T("KeyDelete"));
        ShortcutRow R(string keys, string text) => new(K(keys), Loc.T(text));

        return
        [
            new(Loc.T("ScGroupPlayback"),
            [
                R("Space / K", "ScPlayPause"),
                R("Enter", "ScPlayPauseOk"),
                R("← / →", "ScSeek"),
                R("Shift+← / →", "ScSeekSmall"),
                R("Ctrl+← / →", "ScSeekLarge"),
                R(", / .", "ScFrame"),
                R("[ / ]", "ScSpeed"),
                R("Shift+Backspace", "ScSpeedReset"),
                R("0 … 9", "ScPercent"),
                R("Home / End", "ScHomeEnd"),
                R("R", "ScLoop"),
                R("Shift+L", "ScAbLoop")
            ]),
            new(Loc.T("ScGroupSound"),
            [
                R("↑ / ↓", "ScVolume"),
                R("M", "ScMute"),
                R("U", "ScAudioTrack"),
                R("V", "ScSubtitle"),
                R("Ctrl+ + / −", "ScAudioDelay"),
                R("Ctrl+Shift+ + / −", "ScSubtitleDelay"),
                R("Ctrl+Backspace", "ScDelayReset"),
                R("Q", "ScEqualizer")
            ]),
            new(Loc.T("ScGroupWindow"),
            [
                R("F / F11", "ScFullScreen"),
                R("Ctrl+P", "ScPip"),
                R("I", "ScInfo"),
                R("E", "ScEdit"),
                R("T", "ScTrim"),
                R("G", "ScGallery"),
                R("B", "ScFilmstrip"),
                R("Ctrl+,", "ScSettings"),
                R("Esc", "ScBack"),
                R("≣ (Menu)", "ScMenu"),
                R("Alt+F2", "ScKioskLeave"),
                R("F1 / ?", "ScHelp")
            ]),
            new(Loc.T("ScGroupFiles"),
            [
                R("Ctrl+O", "ScOpen"),
                R("Ctrl+Shift+O", "ScOpenFolder"),
                R("PageUp / PageDown", "ScPrevNext"),
                R("Ctrl+N", "ScNewWindow"),
                R("Ctrl+Shift+N", "ScDuplicate"),
                R("Ctrl+S", "ScStill"),
                R("Ctrl+Shift+S", "ScSaveAs"),
                R("Ctrl+Alt+S", "ScSaveCopyAs"),
                R("Ctrl+Shift+E", "ScConvert"),
                R("Ctrl+Shift+C", "ScCopyPath"),
                R("Backspace", "ScClose"),
                R("Ctrl+W", "ScCloseWindow"),
                R("Ctrl+A / Shift / Ctrl", "ScSelectGallery"),
                R("Del / F2", "ScGalleryKeys")
            ]),
            new(Loc.T("ScGroupTrim"),
            [
                R("S / C / X", "ScCut"),
                R("I / O", "ScInOut"),
                R("Del", "ScRemovePart"),
                R("Ctrl+Z / Ctrl+Y", "ScUndoRedo"),
                R("Ctrl+S", "ScSaveCopy"),
                R("Ctrl+Shift+S", "ScSaveAs")
            ]),
            new(Loc.T("ScGroupNavigation"),
            [
                R("Alt+← / Alt+→", "ScFolderBackForward"),
                new ShortcutRow(Loc.T("KeyMouseSide"), Loc.T("ScMouseSide"))
            ])
        ];
    }
}
