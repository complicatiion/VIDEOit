using System.Globalization;
using System.Reflection;
using VIDEOit.Core.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.Core.Files;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Platform.Windows.Shell;

namespace VIDEOit.App.ViewModels;

public sealed partial class SettingsViewModel
{
    // ------------------------------------------------------------------------------------------------ playback

    public bool AutoPlay { get => S.AutoPlay; set { S.AutoPlay = value; Save(); OnPropertyChanged(); } }

    public bool ResumePlayback { get => S.ResumePlayback; set { S.ResumePlayback = value; Save(); OnPropertyChanged(); } }

    public string ResumeCountText => Loc.F("ResumeCount", AppServices.Resume.Count);

    [RelayCommand]
    private void ClearResume()
    {
        AppServices.Resume.Clear();
        OnPropertyChanged(nameof(ResumeCountText));
        _main.ShowToast(Loc.T("ToastResumeCleared"));
    }

    [ObservableProperty]
    private LocChoice<string>? _endAction;

    partial void OnEndActionChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.EndAction = value.Value;
        Save();
    }

    public bool IncludeAudioFiles { get => S.IncludeAudioFiles; set { S.IncludeAudioFiles = value; Save(); OnPropertyChanged(); } }

    public bool RememberVolume { get => S.RememberVolume; set { S.RememberVolume = value; Save(); OnPropertyChanged(); } }

    public int SeekStep { get => S.SeekStep; set { S.SeekStep = Math.Clamp(value, 1, 600); Save(); OnPropertyChanged(); } }

    public int SeekStepLarge { get => S.SeekStepLarge; set { S.SeekStepLarge = Math.Clamp(value, 2, 3600); Save(); OnPropertyChanged(); } }

    [ObservableProperty]
    private LocChoice<string>? _wheel;

    partial void OnWheelChanged(LocChoice<string>? value)
    {
        if (!_loading && value is not null)
        {
            S.MouseWheel = value.Value;
            Save();
        }
    }

    public bool ClickPauses { get => S.ClickPauses; set { S.ClickPauses = value; Save(); OnPropertyChanged(); } }

    public bool DoubleClickFullScreen { get => S.DoubleClickFullScreen; set { S.DoubleClickFullScreen = value; Save(); OnPropertyChanged(); } }

    /// <summary>Seconds until the controls hide in full screen, 0 = never.</summary>
    public int HideControlsAfter { get => S.HideControlsAfter; set { S.HideControlsAfter = Math.Clamp(value, 0, 60); Save(); OnPropertyChanged(); } }

    public bool ShowOsd { get => S.ShowOsd; set { S.ShowOsd = value; Save(); OnPropertyChanged(); } }

    public bool SeekPreview { get => S.SeekPreview; set { S.SeekPreview = value; Save(); OnPropertyChanged(); } }

    public bool SeekThumbnails { get => S.SeekThumbnails; set { S.SeekThumbnails = value; Save(); OnPropertyChanged(); } }

    // ------------------------------------------------------------------------------------------------ picture in picture

    [ObservableProperty]
    private LocChoice<string>? _pipSize;

    partial void OnPipSizeChanged(LocChoice<string>? value)
    {
        if (!_loading && value is not null)
        {
            S.PipSize = value.Value;
            // A new start size should be seen: the remembered size is dropped.
            S.PipWidth = S.PipHeight = S.PipX = S.PipY = -1;
            Save();
        }
    }

    public bool PipRemember { get => S.PipRemember; set { S.PipRemember = value; Save(); OnPropertyChanged(); } }

    public bool PipOnMinimize { get => S.PipOnMinimize; set { S.PipOnMinimize = value; Save(); OnPropertyChanged(); } }

    public bool PipFadeOnHover { get => S.PipFadeOnHover; set { S.PipFadeOnHover = value; Save(); OnPropertyChanged(); } }

    public double PipHoverOpacity { get => S.PipHoverOpacity; set { S.PipHoverOpacity = (int)Math.Clamp(Math.Round(value), 30, 90); Save(); OnPropertyChanged(); OnPropertyChanged(nameof(PipHoverOpacityText)); } }

    public string PipHoverOpacityText => S.PipHoverOpacity + " %";

    public bool PipReturnAtEnd { get => S.PipReturnAtEnd; set { S.PipReturnAtEnd = value; Save(); OnPropertyChanged(); } }

    public bool PipMute { get => S.PipMute; set { S.PipMute = value; Save(); OnPropertyChanged(); } }

    public IReadOnlyList<LocChoice<string>> CornerChoices { get; } =
    [
        new(Corners.TopLeft, "CornerTopLeft"),
        new(Corners.TopRight, "CornerTopRight"),
        new(Corners.BottomLeft, "CornerBottomLeft"),
        new(Corners.BottomRight, "CornerBottomRight")
    ];

    public IReadOnlyList<LocChoice<string>> PipControlChoices { get; } =
    [
        new(PipControlModes.Hover, "PipCtlHover"),
        new(PipControlModes.Always, "PipCtlAlways"),
        new(PipControlModes.Never, "PipCtlNever")
    ];

    public LocChoice<string>? PipCorner
    {
        get => CornerChoices.FirstOrDefault(c => c.Value == S.PipCorner);
        set
        {
            if (value is not null)
            {
                S.PipCorner = value.Value;
                // A new corner should be seen: the remembered position is dropped.
                S.PipX = S.PipY = -1;
                Save();
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Corner picker (monitor picture) of picture in picture.</summary>
    public string PipCornerValue
    {
        get => S.PipCorner;
        set
        {
            if (value == S.PipCorner)
            {
                return;
            }

            S.PipCorner = value;
            S.PipX = S.PipY = -1;
            Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(PipCorner));
        }
    }

    /// <summary>Corner picker of the kiosk logo.</summary>
    public string KioskLogoCornerValue
    {
        get => S.KioskLogoCorner;
        set
        {
            if (value == S.KioskLogoCorner)
            {
                return;
            }

            S.KioskLogoCorner = value;
            Save();
            OnPropertyChanged();
        }
    }

    public bool ShowWatchedMarker
    {
        get => S.ShowWatchedMarker;
        set
        {
            S.ShowWatchedMarker = value;
            Save();
            OnPropertyChanged();
            _main.Gallery.RefreshCommand.Execute(null);
        }
    }

    public LocChoice<string>? PipControls
    {
        get => PipControlChoices.FirstOrDefault(c => c.Value == S.PipControls);
        set
        {
            if (value is not null)
            {
                S.PipControls = value.Value;
                Save();
                OnPropertyChanged();
            }
        }
    }

    // ------------------------------------------------------------------------------------------------ kiosk

    public bool KioskMode { get => S.KioskMode; set { S.KioskMode = value; Save(); OnPropertyChanged(); } }

    public string KioskSourceText => S.KioskSource.Length > 0 ? S.KioskSource : Loc.T("SetKioskSourceEmpty");

    public bool HasKioskSource => S.KioskSource.Length > 0;

    public bool KioskLoop { get => S.KioskLoop; set { S.KioskLoop = value; Save(); OnPropertyChanged(); } }

    public bool KioskShuffle { get => S.KioskShuffle; set { S.KioskShuffle = value; Save(); OnPropertyChanged(); } }

    public bool KioskMute { get => S.KioskMute; set { S.KioskMute = value; Save(); OnPropertyChanged(); } }

    public bool KioskHideCursor { get => S.KioskHideCursor; set { S.KioskHideCursor = value; Save(); OnPropertyChanged(); } }

    public bool KioskLockKeys { get => S.KioskLockKeys; set { S.KioskLockKeys = value; Save(); OnPropertyChanged(); } }

    public string KioskLogoText => S.KioskLogo.Length > 0 ? Path.GetFileName(S.KioskLogo) : Loc.T("SetKioskLogoNone");

    public bool HasKioskLogo => S.KioskLogo.Length > 0;

    public LocChoice<string>? KioskLogoCorner
    {
        get => CornerChoices.FirstOrDefault(c => c.Value == S.KioskLogoCorner);
        set
        {
            if (value is not null)
            {
                S.KioskLogoCorner = value.Value;
                Save();
                OnPropertyChanged();
            }
        }
    }

    public double KioskLogoSize { get => S.KioskLogoSize; set { S.KioskLogoSize = (int)Math.Clamp(Math.Round(value), 3, 40); Save(); OnPropertyChanged(); OnPropertyChanged(nameof(KioskLogoSizeText)); } }

    public string KioskLogoSizeText => S.KioskLogoSize + " %";

    public double KioskLogoOpacity { get => S.KioskLogoOpacity; set { S.KioskLogoOpacity = (int)Math.Clamp(Math.Round(value), 10, 100); Save(); OnPropertyChanged(); OnPropertyChanged(nameof(KioskLogoOpacityText)); } }

    public string KioskLogoOpacityText => S.KioskLogoOpacity + " %";

    [RelayCommand]
    private async Task ChooseKioskFile()
    {
        var file = await Dialogs.OpenFileAsync(_main.Host.Window, Loc.T("SetKioskSource"), [Dialogs.VideoTypes()], S.KioskSource);
        SetKioskSource(file);
    }

    [RelayCommand]
    private async Task ChooseKioskFolder()
    {
        var folder = await Dialogs.OpenFolderAsync(_main.Host.Window, Loc.T("SetKioskSource"), S.KioskSource);
        SetKioskSource(folder);
    }

    private void SetKioskSource(string? path)
    {
        if (path is null)
        {
            return;
        }

        S.KioskSource = path;
        Save();
        OnPropertyChanged(nameof(KioskSourceText));
        OnPropertyChanged(nameof(HasKioskSource));
    }

    [RelayCommand]
    private async Task ChooseKioskLogo()
    {
        var file = await Dialogs.OpenFileAsync(_main.Host.Window, Loc.T("SetKioskLogo"),
            [new Avalonia.Platform.Storage.FilePickerFileType(Loc.T("FileTypeImages")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }], S.KioskLogo);
        if (file is null)
        {
            return;
        }

        S.KioskLogo = file;
        Save();
        OnPropertyChanged(nameof(KioskLogoText));
        OnPropertyChanged(nameof(HasKioskLogo));
    }

    [RelayCommand]
    private void ClearKioskLogo()
    {
        S.KioskLogo = "";
        Save();
        OnPropertyChanged(nameof(KioskLogoText));
        OnPropertyChanged(nameof(HasKioskLogo));
    }

    /// <summary>"Start kiosk now": the window switches over (Alt+F2 leaves).</summary>
    [RelayCommand]
    private async Task StartKiosk()
    {
        if (!HasKioskSource)
        {
            _main.ShowToast(Loc.T("SetKioskSourceEmpty"), true);
            return;
        }

        _main.Host.EnterKiosk();
        await _main.StartKioskPlaybackAsync();
    }

    // ------------------------------------------------------------------------------------------------ subtitles & audio

    public bool AutoLoadSubtitles { get => S.AutoLoadSubtitles; set { S.AutoLoadSubtitles = value; Save(); OnPropertyChanged(); } }

    [ObservableProperty]
    private string _audioLanguages = "";

    partial void OnAudioLanguagesChanged(string value)
    {
        if (!_loading)
        {
            S.AudioLanguages = SettingsStore.CleanLanguages(value);
            Save();
        }
    }

    [ObservableProperty]
    private string _subtitleLanguages = "";

    partial void OnSubtitleLanguagesChanged(string value)
    {
        if (!_loading)
        {
            S.SubtitleLanguages = SettingsStore.CleanLanguages(value);
            Save();
        }
    }

    public int SubtitleScale { get => S.SubtitleScale; set { S.SubtitleScale = Math.Clamp(value, 50, 300); Save(); OnPropertyChanged(); } }

    [ObservableProperty]
    private LocChoice<string>? _stillFormat;

    partial void OnStillFormatChanged(LocChoice<string>? value)
    {
        if (!_loading && value is not null)
        {
            S.StillFormat = value.Value;
            Save();
        }
    }

    // ------------------------------------------------------------------------------------------------ trimming and saving

    public IReadOnlyList<LocChoice<string>> TrimModeChoices { get; } =
    [
        new(TrimModes.Fast, "TrimModeFast"),
        new(TrimModes.Exact, "TrimModeExact")
    ];

    [ObservableProperty]
    private LocChoice<string>? _trimMode;

    partial void OnTrimModeChanged(LocChoice<string>? value)
    {
        if (!_loading && value is not null)
        {
            S.TrimExportMode = value.Value;
            Save();
        }
    }

    public bool TrimPreviewSkip { get => S.TrimPreviewSkip; set { S.TrimPreviewSkip = value; Save(); OnPropertyChanged(); } }

    public bool TrimThumbnails { get => S.TrimThumbnails; set { S.TrimThumbnails = value; Save(); OnPropertyChanged(); } }

    public bool ConfirmOverwrite { get => S.ConfirmOverwrite; set { S.ConfirmOverwrite = value; Save(); OnPropertyChanged(); } }

    public bool KeepFileDate { get => S.KeepFileDate; set { S.KeepFileDate = value; Save(); OnPropertyChanged(); } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopySuffixPreview), nameof(CopySuffixError), nameof(HasCopySuffixError))]
    private string _copySuffix = "_copy";

    partial void OnCopySuffixChanged(string value)
    {
        // Only valid suffixes are stored – an empty one would overwrite the original.
        if (!_loading && CopyNaming.Validate(value) == SuffixProblem.None)
        {
            S.CopySuffix = value;
            Save();
        }
    }

    /// <summary>Live example with the name of the open video (or a neutral name).</summary>
    public string CopySuffixPreview => CopyNaming.Validate(CopySuffix) == SuffixProblem.None
        ? CopyNaming.Preview(CopySuffix, DateTime.Now, _main.CurrentPath is { } p ? System.IO.Path.GetFileName(p) : "clip.mp4")
        : "";

    public string? CopySuffixError => CopyNaming.Validate(CopySuffix) switch
    {
        SuffixProblem.None => null,
        SuffixProblem.Empty => Loc.T("SuffixEmpty"),
        SuffixProblem.InvalidCharacters => Loc.T("SuffixInvalid"),
        SuffixProblem.TooLong => Loc.T("SuffixTooLong"),
        SuffixProblem.TrailingDotOrSpace => Loc.T("SuffixTrailing"),
        _ => Loc.T("SuffixPlaceholder")
    };

    public bool HasCopySuffixError => CopySuffixError is not null;

    [RelayCommand]
    private void InsertPlaceholder(string? placeholder)
    {
        if (placeholder is not null)
        {
            CopySuffix += placeholder;
        }
    }
}
