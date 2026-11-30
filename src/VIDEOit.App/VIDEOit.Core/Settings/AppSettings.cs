using System.Text.Json.Serialization;

namespace VIDEOit.Core.Settings;

public static class ThemeModes
{
    public const string Dark = "Dark";
    public const string Light = "Light";
    public const string System = "System";

    /// <summary>Windows 11 Mica material, dark (falls back to Dark without Windows 11 or in remote sessions).</summary>
    public const string MicaDark = "MicaDark";

    /// <summary>Windows 11 Mica material, light (falls back to Light).</summary>
    public const string MicaLight = "MicaLight";
}

/// <summary>What the mouse wheel does over the video.</summary>
public static class WheelModes
{
    public const string Volume = "Volume";
    public const string Seek = "Seek";
}

public static class HardwareModes
{
    public const string Auto = "Auto";
    public const string Off = "Off";
}

/// <summary>How the video gets onto the screen.</summary>
public static class RendererModes
{
    /// <summary>OpenGL (GPU) – software automatically in RDP/ICA sessions and when OpenGL is not available.</summary>
    public const string Auto = "Auto";

    /// <summary>Always software (CPU) – terminal servers without GPU, broken drivers.</summary>
    public const string Software = "Software";
}

public static class SortModes
{
    public const string Name = "Name";
    public const string Date = "Date";
    public const string Size = "Size";
    public const string Type = "Type";
}

public static class TrimModes
{
    public const string Fast = "Fast";
    public const string Exact = "Exact";
}

/// <summary>What happens at the end of a file.</summary>
public static class EndActions
{
    /// <summary>Stay on the last frame (paused).</summary>
    public const string Stop = "Stop";

    /// <summary>Play the next file of the folder.</summary>
    public const string Next = "Next";

    /// <summary>Start the same file again.</summary>
    public const string Repeat = "Repeat";

    /// <summary>Close the window.</summary>
    public const string Close = "Close";
}

/// <summary>
/// All user settings. The property names are also the value names of the policy keys
/// (HKLM/HKCU\Software\Policies\VIDEOit) and of defaults.json – see docs/nfo/INSTALL.md.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Version of the settings file layout; older files are converted on load (<see cref="SettingsStore"/>).</summary>
    public const int CurrentSchema = 3;

    public int SchemaVersion { get; set; } = CurrentSchema;

    // ---------------------------------------------------------------- General
    /// <summary>"en" or "de"; null = detect from Windows on first start.</summary>
    public string? Language { get; set; }

    /// <summary>System (default – follows Windows), Dark or Light.</summary>
    public string Theme { get; set; } = ThemeModes.System;

    /// <summary>Use the Windows accent color instead of the VIDEOit blue.</summary>
    public bool UseWindowsAccent { get; set; } = true;

    /// <summary>Windows transparency effects (Mica material) for this app – off by default, also with a Mica design.</summary>
    public bool TransparencyEffects { get; set; }

    // ---------------------------------------------------------------- Windows / instances
    /// <summary>Opening a file from Explorer reuses the running window instead of starting a new one (default since 0.0.9).</summary>
    public bool ReuseWindow { get; set; } = true;

    /// <summary>Only the active (focused) window plays sound; the other windows are muted while in the background.</summary>
    public bool AudioOnlyActiveWindow { get; set; }

    /// <summary>New windows are placed offset to the last one instead of maximized on top of each other.</summary>
    public bool CascadeWindows { get; set; } = true;

    // ---------------------------------------------------------------- Playback
    public bool AutoPlay { get; set; } = true;

    /// <summary>Continue where the file was stopped last time (positions.json in the user folder).</summary>
    public bool ResumePlayback { get; set; } = true;

    /// <summary>Stop, Next or Close (Repeat of older versions becomes the repeat button).</summary>
    public string EndAction { get; set; } = EndActions.Stop;

    /// <summary>Previous/next also lists audio files of the folder.</summary>
    public bool IncludeAudioFiles { get; set; }

    /// <summary>Start volume in percent (0 – <see cref="MaxVolume"/>).</summary>
    public int Volume { get; set; } = 80;

    /// <summary>Highest volume of the slider and the keys: 100, 150 or 200 % (above 100 % the audio chain amplifies).</summary>
    public int MaxVolume { get; set; } = 150;

    /// <summary>Limiter above 100 % and with raised equalizer bands – no clipping.</summary>
    public bool VolumeLimiter { get; set; } = true;

    // ---------------------------------------------------------------- Equalizer
    /// <summary>Equalizer button in the control bar.</summary>
    public bool EqualizerButton { get; set; } = true;

    // ---------------------------------------------------------------- Interface elements (0.0.9; all shown by default)
    /// <summary>Top bar: edit button.</summary>
    public bool ShowEditButton { get; set; } = true;

    /// <summary>Top bar: trim button.</summary>
    public bool ShowTrimButton { get; set; } = true;

    /// <summary>Top bar: convert button.</summary>
    public bool ShowConvertButton { get; set; } = true;

    /// <summary>Top bar: save still frame button.</summary>
    public bool ShowStillButton { get; set; } = true;

    /// <summary>Top bar: new window button.</summary>
    public bool ShowNewWindowButton { get; set; } = true;

    /// <summary>Top bar: picture in picture button.</summary>
    public bool ShowPipButton { get; set; } = true;

    /// <summary>Control bar: speed menu.</summary>
    public bool ShowSpeedButton { get; set; } = true;

    /// <summary>Control bar: audio track menu.</summary>
    public bool ShowAudioTrackButton { get; set; } = true;

    /// <summary>Control bar: subtitle menu.</summary>
    public bool ShowSubtitleButton { get; set; } = true;

    /// <summary>Equalizer switched on (last state, all windows).</summary>
    public bool EqualizerOn { get; set; }

    /// <summary>Gains of the 10 bands in dB, comma-separated (31 Hz … 16 kHz).</summary>
    public string EqualizerGains { get; set; } = "0,0,0,0,0,0,0,0,0,0";

    /// <summary>10 bands instead of bass / mids / treble.</summary>
    public bool EqualizerAdvanced { get; set; }

    /// <summary>Night mode: compressor – quiet dialogue louder, loud scenes softer.</summary>
    public bool NightMode { get; set; }

    // ---------------------------------------------------------------- Playback modes
    /// <summary>Repeat the current file (last state).</summary>
    public bool Repeat { get; set; }

    /// <summary>Off, Linear or Shuffle (last state).</summary>
    public string PlayOrder { get; set; } = "Off";

    /// <summary>Start value of repeat when the last state is not remembered.</summary>
    public bool DefaultRepeat { get; set; }

    /// <summary>Start value of the play order when the last state is not remembered.</summary>
    public string DefaultPlayOrder { get; set; } = "Off";

    /// <summary>Repeat and play order of the last window are used by the next one.</summary>
    public bool RememberPlayMode { get; set; } = true;

    // ---------------------------------------------------------------- Keyboard
    /// <summary>Tooltips when the mouse rests on a control.</summary>
    public bool ShowTooltips { get; set; } = true;

    /// <summary>Delay before a tooltip appears (ms).</summary>
    public int TooltipDelay { get; set; } = 750;

    /// <summary>Player keyboard shortcuts (Esc and the usual Windows shortcuts always work).</summary>
    public bool KeyboardShortcuts { get; set; } = true;

    // ---------------------------------------------------------------- Gallery and filmstrip
    /// <summary>Fixed gallery folder; empty = the folder of the current video.</summary>
    public string GalleryFolder { get; set; } = "";

    /// <summary>Sub-folders are shown as tiles (with previews) and can be opened.</summary>
    public bool GallerySubfolders { get; set; } = true;

    /// <summary>Gallery order: Name, Date, Size, Type.</summary>
    public string GallerySort { get; set; } = "Name";

    public bool GallerySortDescending { get; set; }

    /// <summary>Gallery filter: All, Unwatched, Started, Watched.</summary>
    public string GalleryFilter { get; set; } = "All";

    /// <summary>Width of a gallery tile in pixels (Ctrl+wheel / pinch).</summary>
    public int GalleryTileSize { get; set; } = 210;

    /// <summary>Largest size of the thumbnail cache in MB.</summary>
    public int ThumbnailCacheMB { get; set; } = 512;

    /// <summary>Filmstrip (thumbnails of the folder) above the seek bar.</summary>
    public bool ShowFilmstrip { get; set; }

    /// <summary>The last volume of any window becomes the start volume of the next one.</summary>
    public bool RememberVolume { get; set; } = true;

    /// <summary>Step of the arrow keys in seconds.</summary>
    public int SeekStep { get; set; } = 5;

    /// <summary>Step with Ctrl + arrow keys in seconds.</summary>
    public int SeekStepLarge { get; set; } = 30;

    /// <summary>Volume (default) or Seek.</summary>
    public string MouseWheel { get; set; } = WheelModes.Volume;

    public bool DoubleClickFullScreen { get; set; } = true;

    /// <summary>Single click on the video pauses / plays.</summary>
    public bool ClickPauses { get; set; } = true;

    /// <summary>Load subtitle files next to the video automatically (same name).</summary>
    public bool AutoLoadSubtitles { get; set; } = true;

    /// <summary>Preferred audio languages (ISO codes, comma-separated, e.g. "de,en"); empty = file default.</summary>
    public string AudioLanguages { get; set; } = "";

    /// <summary>Preferred subtitle languages; empty = file default.</summary>
    public string SubtitleLanguages { get; set; } = "";

    /// <summary>Subtitle size in percent.</summary>
    public int SubtitleScale { get; set; } = 100;

    public string SortMode { get; set; } = SortModes.Name;

    public bool SortDescending { get; set; }

    /// <summary>Control bar fades out in full screen after this many seconds without mouse movement or click; 0 = never.</summary>
    public int HideControlsAfter { get; set; } = 5;

    /// <summary>Short on-screen messages (volume, seek, speed) over the video.</summary>
    public bool ShowOsd { get; set; } = true;

    /// <summary>The remaining time instead of the length on the right of the seek bar.</summary>
    public bool ShowRemaining { get; set; }

    /// <summary>Seek bar preview: time tooltip under the mouse.</summary>
    public bool SeekPreview { get; set; } = true;

    /// <summary>Seek bar preview: also a small frame of the video (second, silent decoder).</summary>
    public bool SeekThumbnails { get; set; } = true;

    // ---------------------------------------------------------------- Picture in picture
    /// <summary>Start size of the picture-in-picture window: Small, Medium, Large.</summary>
    public string PipSize { get; set; } = PipSizes.Medium;

    /// <summary>Position and size of the last picture-in-picture window are used again.</summary>
    public bool PipRemember { get; set; } = true;

    /// <summary>Minimizing a playing window switches to picture in picture instead.</summary>
    public bool PipOnMinimize { get; set; }

    /// <summary>The picture-in-picture window becomes see-through while the mouse is over it.</summary>
    public bool PipFadeOnHover { get; set; }

    /// <summary>Gallery: eye on watched videos (top right of the tile). Off by default; the filter works anyway.</summary>
    public bool ShowWatchedMarker { get; set; }

    /// <summary>Opacity under the mouse with <see cref="PipFadeOnHover"/> (30 – 90 %).</summary>
    public int PipHoverOpacity { get; set; } = 55;

    /// <summary>Corner of the start position: TopLeft, TopRight, BottomLeft, BottomRight.</summary>
    public string PipCorner { get; set; } = Corners.BottomRight;

    /// <summary>Mini controls: Hover, Always, Never.</summary>
    public string PipControls { get; set; } = PipControlModes.Hover;

    /// <summary>At the end of the video picture in picture returns to the normal window.</summary>
    public bool PipReturnAtEnd { get; set; }

    /// <summary>Sound off while in picture in picture.</summary>
    public bool PipMute { get; set; }

    // ---------------------------------------------------------------- Windows integration
    /// <summary>Start VIDEOit with Windows (per user, Run key).</summary>
    public bool Autostart { get; set; }

    /// <summary>Media keys, Bluetooth remotes and the Windows media overlay (SystemMediaTransportControls).</summary>
    public bool MediaControls { get; set; } = true;

    /// <summary>Full screen: Cover (over the taskbar) or KeepTaskbar (work area, taskbar stays usable).</summary>
    public string FullScreenMode { get; set; } = FullScreenModes.Cover;

    /// <summary>"3 / 12" pill in the title bar (position in the folder).</summary>
    public bool ShowFolderPosition { get; set; } = true;

    // ---------------------------------------------------------------- Kiosk
    /// <summary>Start in kiosk mode: full screen, topmost, no controls, endless playback of <see cref="KioskSource"/>.</summary>
    public bool KioskMode { get; set; }

    /// <summary>Video file or folder for the kiosk.</summary>
    public string KioskSource { get; set; } = "";

    public bool KioskLoop { get; set; } = true;

    public bool KioskShuffle { get; set; }

    public bool KioskMute { get; set; }

    /// <summary>Logo (PNG/JPG) over the video, empty = none.</summary>
    public string KioskLogo { get; set; } = "";

    public string KioskLogoCorner { get; set; } = Corners.TopRight;

    /// <summary>Logo width in percent of the screen width (3 – 40).</summary>
    public int KioskLogoSize { get; set; } = 12;

    /// <summary>Logo opacity (10 – 100 %).</summary>
    public int KioskLogoOpacity { get; set; } = 85;

    public bool KioskHideCursor { get; set; } = true;

    /// <summary>Only Alt+F4 (close) and Alt+F2 (leave the kiosk) work.</summary>
    public bool KioskLockKeys { get; set; } = true;

    /// <summary>Last picture-in-picture bounds in screen pixels (-1 = none yet).</summary>
    public int PipX { get; set; } = -1;

    public int PipY { get; set; } = -1;

    public int PipWidth { get; set; } = -1;

    public int PipHeight { get; set; } = -1;

    // ---------------------------------------------------------------- Trimming
    /// <summary>Default export of the trim mode: Fast (stream copy, keyframes) or Exact (re-encode, frame exact).</summary>
    public string TrimExportMode { get; set; } = TrimModes.Fast;

    /// <summary>While trimming, playback jumps over removed parts.</summary>
    public bool TrimPreviewSkip { get; set; } = true;

    /// <summary>Thumbnails on the trim timeline (a second, silent decoder; off on weak terminal servers).</summary>
    public bool TrimThumbnails { get; set; } = true;

    // ---------------------------------------------------------------- Saving
    /// <summary>Ask before "Save" overwrites the original.</summary>
    public bool ConfirmOverwrite { get; set; } = true;

    /// <summary>Keep the modification date of overwritten files.</summary>
    public bool KeepFileDate { get; set; }

    /// <summary>Suffix of "Save as copy"; placeholders {date} and {time}.</summary>
    public string CopySuffix { get; set; } = "_copy";

    /// <summary>Still frames: PNG (default) or JPG.</summary>
    public string StillFormat { get; set; } = "png";

    /// <summary>"VIDEOit ▸" in the classic Explorer context menu – written with the file types.</summary>
    public bool ExplorerContextMenu { get; set; } = true;

    // ---------------------------------------------------------------- Performance
    /// <summary>Auto or Off: hardware video decoding (GPU). Off decodes on the CPU.</summary>
    public string HardwareDecoding { get; set; } = HardwareModes.Auto;

    /// <summary>Auto (OpenGL, software in remote sessions) or Software.</summary>
    public string Renderer { get; set; } = RendererModes.Auto;

    /// <summary>Auto or Off: GPU drawing of the window itself (Avalonia; takes effect after a restart).</summary>
    public string HardwareAcceleration { get; set; } = HardwareModes.Auto;

    /// <summary>In RDP/ICA sessions: software video output, no animations, smaller decode cache.</summary>
    public bool ReduceEffectsInRemoteSession { get; set; } = true;

    /// <summary>Software output: largest rendered height in pixels (lower = less CPU and bandwidth in remote sessions; 0 = window size).</summary>
    public int SoftwareMaxHeight { get; set; } = 1080;

    /// <summary>Read-ahead cache of the demuxer in MB (network shares, large files).</summary>
    public int CacheMB { get; set; } = 64;

    /// <summary>Smooth transitions (menus, panels, page changes). Reduced automatically in remote sessions.</summary>
    public bool Animations { get; set; } = true;

    /// <summary>Show the round (i) hint icons.</summary>
    public bool ShowHints { get; set; }

    /// <summary>Hint cards the user closed with X (comma-separated ids); "Show again" clears the list.</summary>
    public string DismissedHints { get; set; } = "";

    /// <summary>Technical details (decoder, dropped frames, renderer) in the info panel.</summary>
    public bool AdvancedTools { get; set; }

    // ---------------------------------------------------------------- Error analysis
    /// <summary>Writes a log file (off by default – switched on for error analysis).</summary>
    public bool LogEnabled { get; set; }

    /// <summary>Verbose log: also info and debug lines (pause sources, libmpv warnings).</summary>
    public bool LogVerbose { get; set; }

    /// <summary>Crash reports (local file after a crash; on by default, independent of the log).</summary>
    public bool CrashReports { get; set; } = true;

    // ---------------------------------------------------------------- Updates
    /// <summary>Update check allowed (opt-in: only after the user confirmed the connection to GitHub). Off by default.</summary>
    public bool UpdateCheck { get; set; }

    /// <summary>When the user agreed to the connection to GitHub (ISO time); empty = no consent.</summary>
    public string UpdateConsent { get; set; } = "";

    // ---------------------------------------------------------------- Window
    /// <summary>Restored window size in DIP; 0 = derived from the screen (70 % of the work area).</summary>
    public double WindowWidth { get; set; }

    public double WindowHeight { get; set; }

    /// <summary>The first window starts maximized (further windows open beside it in normal size).</summary>
    public bool WindowMaximized { get; set; } = true;

    /// <summary>Info panel open.</summary>
    public bool ShowInfoPanel { get; set; }

    /// <summary>Last folder of open/save dialogs.</summary>
    public string? LastFolder { get; set; }

    /// <summary>Names of settings fixed by a policy (filled when loading, never saved).</summary>
    [JsonIgnore]
    public IReadOnlySet<string> Locked { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public bool IsLocked(string name) => Locked.Contains(name);

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.Locked = new HashSet<string>(Locked, StringComparer.OrdinalIgnoreCase);
        return copy;
    }
}

/// <summary>Start sizes of the picture-in-picture window (width in logical pixels).</summary>
public static class PipSizes
{
    public const string Small = "Small";
    public const string Medium = "Medium";
    public const string Large = "Large";

    public static readonly string[] All = [Small, Medium, Large];

    public static int Width(string size) => size switch
    {
        Small => 320,
        Large => 560,
        _ => 400
    };
}

public static class Corners
{
    public const string TopLeft = "TopLeft";
    public const string TopRight = "TopRight";
    public const string BottomLeft = "BottomLeft";
    public const string BottomRight = "BottomRight";

    public static readonly string[] All = [TopLeft, TopRight, BottomLeft, BottomRight];
}

public static class PipControlModes
{
    public const string Hover = "Hover";
    public const string Always = "Always";
    public const string Never = "Never";

    public static readonly string[] All = [Hover, Always, Never];
}

public static class FullScreenModes
{
    public const string Cover = "Cover";
    public const string KeepTaskbar = "KeepTaskbar";

    public static readonly string[] All = [Cover, KeepTaskbar];
}
