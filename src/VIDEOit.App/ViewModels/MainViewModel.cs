using System.Collections.ObjectModel;
using VIDEOit.Core.Diagnostics;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.Core.Cli;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Files;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;
using VIDEOit.Platform.Windows.Shell;

namespace VIDEOit.App.ViewModels;

public enum AppMode
{
    Player,
    Settings,
    Gallery
}

/// <summary>
/// One player window. The libmpv player lives as long as the window; this view model turns its state into bindable properties
/// (coalesced: at most one UI update per frame no matter how many properties libmpv reports) and offers the commands of the
/// control bar, the menus and the keyboard.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public static readonly double[] Speeds = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 3, 4];

    private readonly object _changeGate = new();
    private PlayerChange _pendingChanges;
    private bool _updatePosted;
    private DispatcherTimer? _toastTimer;
    private DispatcherTimer? _osdTimer;
    private DispatcherTimer? _infoTimer;
    private DispatcherTimer? _resumeTimer;
    private bool _userMuted;
    private bool _windowActive = true;
    private bool _endHandled;
    private bool _disposed;
    private double? _pendingResumeNotice;
    private string? _folder;

    public MainViewModel()
    {
        var s = AppServices.Settings;
        LibraryAvailable = MpvPlayer.TryLoad(out var version, out var error);
        LibraryVersion = version;
        if (LibraryAvailable)
        {
            try
            {
                Player = new MpvPlayer(new PlayerOptions
                {
                    HardwareDecoding = s.HardwareDecoding != HardwareModes.Off && !SafeMode.IsOn,
                    SoftwareOutput = AppServices.UseSoftwareVideo,
                    Volume = s.Volume,
                    Mute = Program.Start.Mute,
                    CacheMB = s.CacheMB,
                    AutoLoadSubtitles = s.AutoLoadSubtitles,
                    AudioLanguages = s.AudioLanguages,
                    SubtitleLanguages = s.SubtitleLanguages,
                    SubtitleScale = s.SubtitleScale,
                    // "info" feeds the crash report ring buffer; the day log only gets warnings (or more with the advanced tools).
                    LogLevel = "info",
                    AudioOutput = Environment.GetEnvironmentVariable("VIDEOIT_AUDIO_OUTPUT")
                });
                _userMuted = Program.Start.Mute;
                Volume = s.Volume;
                Player.Changed += OnPlayerChanged;
                Player.Failed += reason => Dispatcher.UIThread.Post(() => OnFailed(reason));
                Player.LogMessage += (level, prefix, text) =>
                {
                    AppServices.Crash?.Add($"[{level}] {prefix}: {text}");
                    switch (VIDEOit.Core.Diagnostics.MpvLogFilter.Classify(prefix, text))
                    {
                        case VIDEOit.Core.Diagnostics.MpvLogKind.Benign:
                            return;
                        case VIDEOit.Core.Diagnostics.MpvLogKind.HardwareFallback:
                            // One line per file instead of twenty: the GPU refused this file, the CPU decodes it.
                            if (!_hardwareFallback)
                            {
                                _hardwareFallback = true;
                                VIDEOit.Core.Diagnostics.Log.Info("Hardware decoding not possible for this file, the CPU decodes it: " +
                                                                  (CurrentPath is { } f ? System.IO.Path.GetFileName(f) : "?"));
                            }

                            return;
                    }

                    if (level is "fatal" or "error" || level == "warn" && VIDEOit.Core.Diagnostics.Log.IsVerbose)
                    {
                        VIDEOit.Core.Diagnostics.Log.Warn($"libmpv [{level}] {prefix}: {text}");
                    }
                };
                if (s.RememberPlayMode ? s.Repeat : s.DefaultRepeat)
                {
                    Player.SetLoop(true);
                }
            }
            catch (Exception e)
            {
                LibraryAvailable = false;
                error = e.Message;
                VIDEOit.Core.Diagnostics.Log.Error("libmpv start", e);
            }
        }

        if (!LibraryAvailable)
        {
            LibraryError = error;
            VIDEOit.Core.Diagnostics.Log.Error("libmpv not available: " + error);
        }

        SpeedItems = Speeds.Select(v => new SpeedItem(v) { IsSelected = v == 1, Command = SetSpeedCommand }).ToList();
        _playOrder = Core.Media.PlayOrders.Normalize(s.RememberPlayMode ? s.PlayOrder : s.DefaultPlayOrder);
        Gallery = new GalleryViewModel(this);
        Edit = new EditViewModel(this);
        Equalizer = new EqualizerViewModel(this);
        ShowFilmstrip = s.ShowFilmstrip;
        SettingsPage = new SettingsViewModel(this);
        ApplyAudio();
        ShowInfo = s.ShowInfoPanel;
        Loc.LanguageChanged += () =>
        {
            OnPropertyChanged(nameof(PositionText));
            OnPropertyChanged(nameof(DurationText));
            BuildTrackMenus();
            BuildInfo();
        };
        _appliedDecoding = s.HardwareDecoding;
        _appliedSubtitleScale = s.SubtitleScale;
        AppServices.SettingsChanged += OnSettingsChanged;

        // "Continue where I stopped" survives a crash or a killed session: the position is stored every 30 s while playing.
        _resumeTimer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => StoreResume());
        _resumeTimer.Start();
    }

    public IViewHost Host { get; set; } = null!;

    public MpvPlayer? Player { get; }

    public bool LibraryAvailable { get; }

    public string LibraryVersion { get; }

    public string? LibraryError { get; }

    public SettingsViewModel SettingsPage { get; }

    public GalleryViewModel Gallery { get; }

    public EditViewModel Edit { get; }

    public EqualizerViewModel Equalizer { get; }

    // ------------------------------------------------------------------------------------------------ mode

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettings), nameof(IsGallery), nameof(IsPlayerMode), nameof(ShowInfoPanel), nameof(ShowEditPanel), nameof(ShowPlaylistPill), nameof(ShowTrimBar), nameof(ShowBack), nameof(ShowPlayerChrome), nameof(IsEmpty), nameof(PageTitle), nameof(HasPageTitle), nameof(ShowFilmstripBar))]
    private AppMode _mode = AppMode.Player;

    partial void OnModeChanged(AppMode value) => Edit.IsOpen = ShowEditPanel;

    public bool IsSettings => Mode == AppMode.Settings;

    public bool IsGallery => Mode == AppMode.Gallery;

    public bool IsPlayerMode => Mode == AppMode.Player;

    // ------------------------------------------------------------------------------------------------ trim mode

    /// <summary>The cut list and export of the current file while the trim bar is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrimMode), nameof(ShowTrimBar))]
    private TrimViewModel? _trim;

    public bool IsTrimMode => Trim is not null;

    public bool ShowTrimBar => Trim is not null && IsPlayerMode;

    public bool CanTrim => HasFile && Duration > 0 && ErrorText is null && LibraryAvailable;

    public bool HasVideoTrack => Player?.HasVideo == true;

    /// <summary>T: opens the trim bar for the current file – or closes it.</summary>
    [RelayCommand]
    private async Task ToggleTrim()
    {
        if (Trim is not null)
        {
            await CloseTrimAsync();
            return;
        }

        if (!CanTrim || CurrentPath is null)
        {
            return;
        }

        Trim = new TrimViewModel(this, CurrentPath, Duration);
        ShowOsd(Loc.T("OsdTrimOn"), "IconContentCut");
    }

    /// <summary>Leaves the trim mode; asks before throwing away cuts.</summary>
    public async Task<bool> CloseTrimAsync(bool ask = true, bool force = false)
    {
        if (Trim is not { } trim)
        {
            return true;
        }

        if (trim.IsExporting && !force)
        {
            return false;
        }

        if (ask && !trim.Document.IsUnchanged && Host is not null)
        {
            var (ok, _) = await Dialogs.ConfirmAsync(Host.Window, Loc.T("DlgTrimDiscardTitle"), Loc.T("DlgTrimDiscardText"), Loc.T("BtnDiscard"),
                "IconDeleteOutline", danger: true);
            if (!ok)
            {
                return false;
            }
        }

        Trim = null;
        trim.Dispose();
        return true;
    }

    /// <summary>What the export needs to know about the playing file.</summary>
    public ExportSource? ExportSource()
    {
        if (Player is not { } p || CurrentPath is null || p.Duration <= 0)
        {
            return null;
        }

        var info = new FileInfo(CurrentPath);
        var video = p.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video && !t.IsImage);
        return new ExportSource(CurrentPath, p.Duration)
        {
            HasVideo = video is not null,
            HasAudio = p.Tracks.Any(t => t.Kind == TrackKind.Audio),
            HasSubtitles = p.Tracks.Any(t => t.Kind == TrackKind.Subtitle && !t.IsExternal),
            VideoBitrate = p.GetDouble("video-bitrate"),
            FileSize = info.Exists ? info.Length : 0,
            Width = p.VideoWidth > 0 ? p.VideoWidth : video?.Width ?? 0,
            Height = p.VideoHeight > 0 ? p.VideoHeight : video?.Height ?? 0,
            Fps = p.GetDouble("container-fps") ?? video?.Fps ?? 0
        };
    }

    /// <summary>Closes the file in libmpv (Windows cannot replace a file that is open) and waits until it is released.</summary>
    public async Task ReleaseFileAsync()
    {
        if (Player is null)
        {
            return;
        }

        Player.Stop();
        for (var i = 0; i < 100 && (Player.IsLoaded || !Player.IsIdle); i++)
        {
            await Task.Delay(30);
        }

        await Task.Delay(50);
    }

    /// <summary>After overwriting: the trimmed file plays from the start, the trim bar is closed.</summary>
    public async Task ReopenAfterTrimAsync(string path)
    {
        await CloseTrimAsync(ask: false, force: true);
        Edit.Clear();
        AppServices.Resume.Set(path, 0, 0);
        Play(path, 0, paused: true);
    }

    public bool ShowBack => Mode != AppMode.Player;

    public bool ShowPlayerChrome => Mode == AppMode.Player && LibraryAvailable && !IsPip && !IsKiosk;

    public string? PageTitle => Mode switch
    {
        AppMode.Settings => Loc.T("PageSettings"),
        AppMode.Gallery => Gallery.HasFolder ? Gallery.FolderName : Loc.T("PageGallery"),
        _ => null
    };

    public void RefreshPageTitle()
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(HasPageTitle));
    }

    public bool HasPageTitle => PageTitle is not null;

    // ------------------------------------------------------------------------------------------------ file

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileName), nameof(WindowTitle), nameof(HasFile), nameof(IsEmpty), nameof(CanTrim))]
    private string? _currentPath;

    public string FileName => CurrentPath is null ? "" : Path.GetFileName(CurrentPath);

    public string WindowTitle => CurrentPath is null ? "VIDEOit" : FileName + " – VIDEOit";

    public bool HasFile => CurrentPath is not null;

    public bool IsEmpty => CurrentPath is null && Mode == AppMode.Player && LibraryAvailable;

    /// <summary>libmpv missing: the window explains it instead of showing an empty player.</summary>
    public bool ShowLibraryError => !LibraryAvailable;

    public ObservableCollection<MediaFileInfo> Files { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrevious), nameof(HasNext), nameof(PlaylistText))]
    private int _currentIndex = -1;

    public bool HasPrevious => CurrentIndex > 0 || (PlayOrder != Core.Media.PlayOrders.Off && Files.Count > 1);

    public bool HasNext => (CurrentIndex >= 0 && CurrentIndex < Files.Count - 1) || (PlayOrder != Core.Media.PlayOrders.Off && Files.Count > 1);

    /// <summary>Folder of the playlist (or of the current file) – the gallery opens it.</summary>
    public string? CurrentFolder => _folder ?? (CurrentPath is null ? null : Path.GetDirectoryName(CurrentPath));

    public bool HasPlaylist => Files.Count > 1;

    public bool ShowPlaylistPill => HasPlaylist && IsPlayerMode && AppServices.Settings.ShowFolderPosition;

    public string PlaylistText => CurrentIndex >= 0 && Files.Count > 0 ? $"{CurrentIndex + 1} / {Files.Count}" : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTrim))]
    private string? _errorText;

    [ObservableProperty]
    private bool _isLoading;

    // ------------------------------------------------------------------------------------------------ playback state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText), nameof(DurationText))]
    private double _position;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText), nameof(DurationText), nameof(CanSeek), nameof(CanTrim))]
    private double _duration;

    public bool CanSeek => Duration > 0;

    public string PositionText => TimeFormat.Format(Position, Duration >= 3600);

    public string DurationText => AppServices.Settings.ShowRemaining && Duration > 0
        ? "−" + TimeFormat.Format(Math.Max(0, Duration - Position), Duration >= 3600)
        : TimeFormat.Format(Duration, Duration >= 3600);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaying), nameof(PlayPauseTip))]
    private bool _isPaused = true;

    public bool IsPlaying => !IsPaused && HasFile;

    public string PlayPauseTip => IsPaused ? Loc.T("TipPlay") : Loc.T("TipPause");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeText), nameof(VolumeIcon), nameof(IsBoosted))]
    private double _volume = 80;

    /// <summary>Slider value (0 – maximum volume).</summary>
    public double VolumeSlider
    {
        get => Volume;
        set
        {
            if (Math.Abs(value - Volume) < 0.01)
            {
                return;
            }

            SetVolume(value, osd: false);
        }
    }

    public string VolumeText => ((int)Math.Round(Volume)).ToString(CultureInfo.InvariantCulture) + " %";

    /// <summary>Above 100 %: the slider shows the boosted part in the accent colour.</summary>
    public bool IsBoosted => Volume > 100.5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeIcon), nameof(MuteTip))]
    private bool _isMuted;

    /// <summary>Muted because another window is active ("sound only in the active window").</summary>
    [ObservableProperty]
    private bool _isBackgroundMuted;

    public string MuteTip => IsMuted ? Loc.T("TipUnmute") : Loc.T("TipMute");

    public string VolumeIcon => IsMuted || Volume <= 0 ? "IconVolumeOff" : Volume < 34 ? "IconVolumeLow" : Volume < 67 ? "IconVolumeMedium" : "IconVolumeHigh";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeedText), nameof(IsSpeedChanged))]
    private double _speed = 1;

    public string SpeedText => TimeFormat.Speed(Speed);

    public bool IsSpeedChanged => Math.Abs(Speed - 1) > 0.001;

    public IReadOnlyList<SpeedItem> SpeedItems { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepeatActive), nameof(RepeatIcon), nameof(RepeatTip))]
    private bool _isLooping;

    [ObservableProperty]
    private bool _isBuffering;

    [ObservableProperty]
    private int _videoWidth;

    [ObservableProperty]
    private int _videoHeight;

    /// <summary>Audio file or audio-only stream: the window shows the logo instead of a black area.</summary>
    [ObservableProperty]
    private bool _isAudioOnly;

    public ObservableCollection<TrackItem> AudioTracks { get; } = [];

    public ObservableCollection<TrackItem> SubtitleTracks { get; } = [];

    public ObservableCollection<ChapterItem> Chapters { get; } = [];

    [ObservableProperty]
    private IReadOnlyList<double> _chapterMarks = [];

    public bool HasAudioTracks => AudioTracks.Count > 1;

    public bool HasChapters => Chapters.Count > 0;

    // ------------------------------------------------------------------------------------------------ overlays

    [ObservableProperty]
    private string? _toast;

    [ObservableProperty]
    private bool _toastIsError;

    /// <summary>Short message over the video (volume, seek, speed).</summary>
    [ObservableProperty]
    private string? _osd;

    [ObservableProperty]
    private string? _osdIcon;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInfoPanel))]
    private bool _showInfo;

    public bool ShowInfoPanel => ShowInfo && !ShowEdit && IsPlayerMode && LibraryAvailable && !IsPip && !IsKiosk;

    // ------------------------------------------------------------------------------------------------ edit panel, filmstrip

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEditPanel), nameof(ShowInfoPanel))]
    private bool _showEdit;

    public bool ShowEditPanel => ShowEdit && IsPlayerMode && LibraryAvailable && !IsPip && !IsKiosk;

    public void RefreshPlaylistPill() => OnPropertyChanged(nameof(ShowPlaylistPill));

    /// <summary>Converter for the current video – with its edits (switchable) and the position as start of a GIF/WebP clip.</summary>
    [RelayCommand]
    private void Convert()
    {
        if (CurrentPath is not { } path)
        {
            return;
        }

        Views.ConvertWindow.Open(Host.Window, [path], Edit.ExportVideoFilters(), Position);
    }

    /// <summary>The current file played to its end (not raised while it repeats).</summary>
    public event Action? EndOfFile;

    /// <summary>Kiosk mode is on (set by the window): no panels, no toasts about controls.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInfoPanel), nameof(ShowEditPanel), nameof(ShowPlayerChrome))]
    private bool _isKiosk;

    /// <summary>
    /// Kiosk playback: a folder becomes an endless playlist (in order or shuffled), a single file repeats. <paramref name="source"/>
    /// overrides the kiosk source of the settings (command line).
    /// </summary>
    public async Task StartKioskPlaybackAsync(string? source = null)
    {
        var s = AppServices.Settings;
        source = string.IsNullOrWhiteSpace(source) ? s.KioskSource : source;
        Mode = AppMode.Player;
        ShowInfo = ShowEdit = false;
        if (string.IsNullOrWhiteSpace(source))
        {
            return;
        }

        if (Directory.Exists(source))
        {
            var files = await Task.Run(() => FolderScanner.Scan(source, SortModes.Name, false, s.IncludeAudioFiles).Select(f => f.Path).ToList());
            if (files.Count == 0)
            {
                ShowToast(Loc.F("ErrKioskEmpty", source), true);
                return;
            }

            SetPlaylist(files);
            PlayOrder = s.KioskShuffle ? Core.Media.PlayOrders.Shuffle : s.KioskLoop ? Core.Media.PlayOrders.Linear : Core.Media.PlayOrders.Off;
            _shuffle.Reset(Files.Count);
            await PlayIndexAsync(s.KioskShuffle ? Random.Shared.Next(files.Count) : 0);
            Player?.SetLoop(s.KioskLoop && files.Count == 1);
        }
        else if (File.Exists(source))
        {
            await OpenPathAsync(source);
            Player?.SetLoop(s.KioskLoop);
        }
        else
        {
            ShowToast(Loc.F("ErrNotFoundFile", source), true);
            return;
        }

        if (s.KioskMute)
        {
            SetUserMute(true);
        }
    }

    /// <summary>Picture in picture is on (set by the window): side panels hide, the mini controls take over.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInfoPanel), nameof(ShowEditPanel), nameof(ShowPlayerChrome))]
    private bool _isPip;

    partial void OnShowEditChanged(bool value) => Edit.IsOpen = ShowEditPanel;

    [RelayCommand]
    private void ToggleEdit()
    {
        if (!HasFile && !ShowEdit)
        {
            return;
        }

        ShowEdit = !ShowEdit;
        if (ShowEdit)
        {
            ShowInfo = false;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilmstripBar))]
    private bool _showFilmstrip;

    public bool ShowFilmstripBar => ShowFilmstrip && IsPlayerMode && Files.Count > 0;

    partial void OnShowFilmstripChanged(bool value)
    {
        if (AppServices.Settings.ShowFilmstrip != value)
        {
            AppServices.Settings.ShowFilmstrip = value;
            AppServices.SaveSettings();
        }
    }

    [RelayCommand]
    private void ToggleFilmstrip() => ShowFilmstrip = !ShowFilmstrip;

    // ------------------------------------------------------------------------------------------------ gallery

    [RelayCommand]
    private async Task ToggleGallery()
    {
        if (Mode == AppMode.Gallery)
        {
            Back();
            return;
        }

        Mode = AppMode.Gallery;
        await Gallery.ShowAsync();
        RefreshPageTitle();
    }

    public void OpenInNewWindow(string path) => StartWindow(path);

    /// <summary>Info panel open (gallery "Details", Explorer "Show details").</summary>
    public void ShowDetails()
    {
        ShowEdit = false;
        ShowInfo = true;
    }

    public void OpenEditPanel()
    {
        ShowEdit = true;
        ShowInfo = false;
    }

    /// <summary>Opens the trim bar as soon as the file is loaded (gallery "Trim").</summary>
    public async Task OpenTrimWhenReadyAsync()
    {
        for (var i = 0; i < 100 && (IsLoading || Duration <= 0) && ErrorText is null; i++)
        {
            await Task.Delay(50);
        }

        if (Trim is null && HasFile && Duration > 0)
        {
            await ToggleTrimCommand.ExecuteAsync(null);
        }
    }

    public async Task PlayFromGalleryAsync(string path)
    {
        Mode = AppMode.Player;
        if (!string.Equals(CurrentPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            await OpenPathAsync(path);
        }

        Host.FocusVideo();
    }

    /// <summary>Gallery "Play" with several selected videos: they become the playlist in gallery order.</summary>
    public async Task PlayListFromGalleryAsync(IReadOnlyList<string> files)
    {
        Mode = AppMode.Player;
        SetPlaylist([.. files]);
        await PlayIndexAsync(0);
        Host.FocusVideo();
    }

    /// <summary>Remaining time instead of the length (click on the time).</summary>
    public void ToggleRemaining()
    {
        AppServices.Settings.ShowRemaining = !AppServices.Settings.ShowRemaining;
        OnPropertyChanged(nameof(DurationText));
    }

    partial void OnShowInfoChanged(bool value)
    {
        AppServices.Settings.ShowInfoPanel = value;
        if (value)
        {
            BuildInfo();
            _infoTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) =>
            {
                if (ShowInfo && HasFile)
                {
                    BuildInfo();
                }
            });
            _infoTimer.Start();
        }
        else
        {
            _infoTimer?.Stop();
        }
    }

    public ObservableCollection<InfoRow> InfoRows { get; } = [];

    // ------------------------------------------------------------------------------------------------ pages

    [RelayCommand]
    private void ToggleInfo() => ShowInfo = !ShowInfo;

    [RelayCommand]
    private void ToggleFullScreen() => Host.ToggleFullScreen();

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsPage.Refresh();
        SettingsPage.RefreshGallery();
        SettingsPage.RefreshCache();
        Mode = AppMode.Settings;
    }

    [RelayCommand]
    private void Back()
    {
        Mode = AppMode.Player;
        Host.FocusVideo();
    }

    /// <summary>Esc: leave settings/gallery, then full screen, then the edit panel, the trim bar, the info panel.</summary>
    // ------------------------------------------------------------------------------------------------ keyboard overlay

    [ObservableProperty]
    private bool _showShortcuts;

    [ObservableProperty]
    private IReadOnlyList<ShortcutGroup> _shortcutGroups = [];

    [RelayCommand]
    private void ToggleShortcuts()
    {
        if (!ShowShortcuts)
        {
            // Built when shown: follows the language setting.
            ShortcutGroups = Shortcuts.Build();
        }

        ShowShortcuts = !ShowShortcuts;
    }

    [RelayCommand]
    private void TogglePip() => Host.TogglePip();

    public void Escape()
    {
        if (ShowShortcuts)
        {
            ShowShortcuts = false;
        }
        else if (Host.IsPip)
        {
            Host.TogglePip();
        }
        else if (Mode == AppMode.Gallery && Gallery.HasSelection)
        {
            Gallery.ClearSelection();
        }
        else if (Mode != AppMode.Player)
        {
            Back();
        }
        else if (Host.IsFullScreen)
        {
            Host.ToggleFullScreen();
        }
        else if (ShowEdit)
        {
            ShowEdit = false;
        }
        else if (Trim is { IsExporting: false })
        {
            CloseTrimAsync().Forget("CloseTrimAsync");
        }
        else if (ShowInfo)
        {
            ShowInfo = false;
        }
    }

}
