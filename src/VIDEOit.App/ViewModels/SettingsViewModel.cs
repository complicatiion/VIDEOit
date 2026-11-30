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

public sealed record LicenseLink(string Name, string License, string File);

public sealed record LocationItem(string Label, string Path);

/// <summary>One folder of the thumbnail cache viewer.</summary>
public sealed class CacheFolderItem(VIDEOit.Core.Gallery.CacheFolder folder)
{
    public string Folder { get; } = folder.Folder;

    public string Name => Path.GetFileName(Folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Folder;

    public string Detail => Loc.F("CacheFolderDetail", folder.Count, Loc.Size(folder.Bytes), folder.LastUsed.ToString("g", System.Globalization.CultureInfo.CurrentCulture));

    public bool Exists => Directory.Exists(Folder);
}

public sealed partial class FormatItem : ObservableObject
{
    public required string Extension { get; init; }

    public string Name => Extension.TrimStart('.').ToUpperInvariant();

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Settings page. Every change is saved at once; settings fixed by a policy are shown locked.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _loading;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        Formats = SupportedFormats.Video.Select(e => new FormatItem { Extension = e }).ToList();
        Refresh();
        Loc.LanguageChanged += () =>
        {
            OnPropertyChanged(nameof(PolicyText));
            OnPropertyChanged(nameof(VersionText));
            OnPropertyChanged(nameof(PolicyShort));
            OnPropertyChanged(nameof(PolicyStateText));
            OnPropertyChanged(nameof(ResumeCountText));
            OnPropertyChanged(nameof(RendererNow));
            OnPropertyChanged(nameof(CopySuffixPreview));
            OnPropertyChanged(nameof(CopySuffixError));
            BuildLocations();
        };
        BuildLocations();
    }

    private static AppSettings S => AppServices.Settings;

    /// <summary>"Auto" (Windows display language) first, then the languages with their flags.</summary>
    public IReadOnlyList<LocChoice<string>> LanguageChoices { get; } =
        [new LocChoice<string>(AutoLanguage, "Auto", localized: false),
         .. Loc.Languages.Select(l => new LocChoice<string>(l.Code, l.Name, localized: false))];

    private const string AutoLanguage = "auto";

    public IReadOnlyList<LocChoice<string>> ThemeChoices { get; } =
    [
        new(ThemeModes.System, "ThemeSystem"),
        new(ThemeModes.Dark, "ThemeDark"),
        new(ThemeModes.Light, "ThemeLight"),
        new(ThemeModes.MicaDark, "ThemeMicaDark"),
        new(ThemeModes.MicaLight, "ThemeMicaLight")
    ];

    public bool ShowTooltips { get => S.ShowTooltips; set { S.ShowTooltips = value; Save(); OnPropertyChanged(); } }

    public IReadOnlyList<LocChoice<string>> WheelChoices { get; } =
    [
        new(WheelModes.Volume, "WheelVolume"),
        new(WheelModes.Seek, "WheelSeek")
    ];

    public IReadOnlyList<LocChoice<string>> EndChoices { get; } =
    [
        new(EndActions.Stop, "EndStop"),
        new(EndActions.Next, "EndNext"),
        new(EndActions.Close, "EndClose")
    ];

    public IReadOnlyList<LocChoice<string>> HardwareChoices { get; } =
    [
        new(HardwareModes.Auto, "HardwareAuto"),
        new(HardwareModes.Off, "HardwareOff")
    ];

    public IReadOnlyList<LocChoice<string>> DecodingChoices { get; } =
    [
        new(HardwareModes.Auto, "DecodingAuto"),
        new(HardwareModes.Off, "DecodingOff")
    ];

    public IReadOnlyList<LocChoice<string>> RendererChoices { get; } =
    [
        new(RendererModes.Auto, "RendererAuto"),
        new(RendererModes.Software, "RendererSoftware")
    ];

    public IReadOnlyList<LocChoice<int>> SoftwareHeightChoices { get; } =
    [
        new(720, "720p", localized: false),
        new(1080, "1080p", localized: false),
        new(1440, "1440p", localized: false),
        new(0, "SoftwareHeightWindow")
    ];

    public IReadOnlyList<LocChoice<string>> PipSizeChoices { get; } =
    [
        new(PipSizes.Small, "PipSmall"),
        new(PipSizes.Medium, "PipMedium"),
        new(PipSizes.Large, "PipLarge")
    ];

    public IReadOnlyList<LocChoice<string>> StillChoices { get; } =
    [
        new("png", "PNG", localized: false),
        new("jpg", "JPG", localized: false)
    ];

    public void Refresh()
    {
        _loading = true;
        Language = S.Language is null
            ? LanguageChoices[0]
            : LanguageChoices.FirstOrDefault(c => c.Value == S.Language) ?? LanguageChoices[0];
        Theme = ThemeChoices.FirstOrDefault(c => c.Value == S.Theme) ?? ThemeChoices[0];
        Wheel = WheelChoices.FirstOrDefault(c => c.Value == S.MouseWheel) ?? WheelChoices[0];
        EndAction = EndChoices.FirstOrDefault(c => c.Value == S.EndAction) ?? EndChoices[0];
        LoadNewChoices();
        Hardware = HardwareChoices.FirstOrDefault(c => c.Value == S.HardwareAcceleration) ?? HardwareChoices[0];
        Decoding = DecodingChoices.FirstOrDefault(c => c.Value == S.HardwareDecoding) ?? DecodingChoices[0];
        Renderer = RendererChoices.FirstOrDefault(c => c.Value == S.Renderer) ?? RendererChoices[0];
        SoftwareHeight = SoftwareHeightChoices.FirstOrDefault(c => c.Value == S.SoftwareMaxHeight) ?? SoftwareHeightChoices[1];
        StillFormat = StillChoices.FirstOrDefault(c => c.Value == S.StillFormat) ?? StillChoices[0];
        PipSize = PipSizeChoices.FirstOrDefault(c => c.Value == S.PipSize) ?? PipSizeChoices[1];
        TrimMode = TrimModeChoices.FirstOrDefault(c => c.Value == S.TrimExportMode) ?? TrimModeChoices[0];
        CopySuffix = S.CopySuffix;
        AudioLanguages = S.AudioLanguages;
        SubtitleLanguages = S.SubtitleLanguages;
        _loading = false;
        LoadRegistration();
        RefreshPolicyState();
        OnPropertyChanged(string.Empty);
    }

    private void Save()
    {
        if (!_loading)
        {
            AppServices.SaveSettings();
        }
    }

    public bool Locked(string name) => S.IsLocked(name);

    /// <summary>Enabled[SettingName] is false when a policy fixes the setting.</summary>
    public IReadOnlyDictionary<string, bool> Enabled =>
        SettingsStore.Names.ToDictionary(n => n, n => !S.IsLocked(n), StringComparer.OrdinalIgnoreCase);

    public bool HasPolicies => S.Locked.Count > 0;

    public string PolicyShort => Loc.F("PolicyCount", S.Locked.Count);

    public string PolicyText => Loc.F("PolicyActive", string.Join(", ", S.Locked.OrderBy(n => n)));

    // ------------------------------------------------------------------------------------------------ appearance

    [ObservableProperty]
    private LocChoice<string>? _language;

    partial void OnLanguageChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        var stored = value.Value == AutoLanguage ? null : value.Value;
        if (stored == S.Language)
        {
            return;
        }

        S.Language = stored;
        Save();
        var effective = stored ?? Loc.Detect();
        if (effective != Loc.Language)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Loc.Apply(effective));
        }
    }

    [ObservableProperty]
    private LocChoice<string>? _theme;

    partial void OnThemeChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.Theme = value.Value;
        Save();
        ThemeService.Apply();
    }

    /// <summary>Windows transparency effects (Mica) – off by default, also with a Mica design.</summary>
    public bool TransparencyEffects
    {
        get => S.TransparencyEffects;
        set
        {
            S.TransparencyEffects = value;
            Save();
            ThemeService.Apply();
            OnPropertyChanged();
        }
    }

    // ---- interface elements (all shown by default)
    public bool ShowEditButton { get => S.ShowEditButton; set { S.ShowEditButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowTrimButton { get => S.ShowTrimButton; set { S.ShowTrimButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowConvertButton { get => S.ShowConvertButton; set { S.ShowConvertButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowStillButton { get => S.ShowStillButton; set { S.ShowStillButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowNewWindowButton { get => S.ShowNewWindowButton; set { S.ShowNewWindowButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowPipButton { get => S.ShowPipButton; set { S.ShowPipButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowSpeedButton { get => S.ShowSpeedButton; set { S.ShowSpeedButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowAudioTrackButton { get => S.ShowAudioTrackButton; set { S.ShowAudioTrackButton = value; Save(); OnPropertyChanged(); } }

    public bool ShowSubtitleButton { get => S.ShowSubtitleButton; set { S.ShowSubtitleButton = value; Save(); OnPropertyChanged(); } }

    public bool UseWindowsAccent
    {
        get => S.UseWindowsAccent;
        set
        {
            S.UseWindowsAccent = value;
            Save();
            ThemeService.Apply();
            OnPropertyChanged();
        }
    }

    public bool LanguageEnabled => !Locked(nameof(AppSettings.Language));
    public bool ThemeEnabled => !Locked(nameof(AppSettings.Theme));
    public bool AccentEnabled => !Locked(nameof(AppSettings.UseWindowsAccent));

    public bool Animations { get => S.Animations; set { S.Animations = value; Save(); OnPropertyChanged(); ThemeService.ApplyMotion(); } }

    public bool ShowHints { get => S.ShowHints; set { S.ShowHints = value; Save(); OnPropertyChanged(); } }

    /// <summary>Hint cards closed with X exist.</summary>
    public bool HasDismissedHints => !string.IsNullOrWhiteSpace(S.DismissedHints);

    [RelayCommand]
    private void ShowHintsAgain()
    {
        S.DismissedHints = "";
        Save();
        OnPropertyChanged(nameof(HasDismissedHints));
    }

    // ------------------------------------------------------------------------------------------------ windows

    public bool ReuseWindow { get => S.ReuseWindow; set { S.ReuseWindow = value; Save(); OnPropertyChanged(); } }

    public bool AudioOnlyActiveWindow { get => S.AudioOnlyActiveWindow; set { S.AudioOnlyActiveWindow = value; Save(); OnPropertyChanged(); } }

    public bool CascadeWindows { get => S.CascadeWindows; set { S.CascadeWindows = value; Save(); OnPropertyChanged(); } }

    // ------------------------------------------------------------------------------------------------ operation (help card)

    public IReadOnlyList<ShortcutGroup> ShortcutGroups => Shortcuts.Build();

    [RelayCommand]
    private void OpenShortcuts()
    {
        _main.BackCommand.Execute(null);
        _main.ToggleShortcutsCommand.Execute(null);
    }

    // ------------------------------------------------------------------------------------------------ cache viewer

    public System.Collections.ObjectModel.ObservableCollection<CacheFolderItem> CacheFolders { get; } = [];

    [ObservableProperty]
    private bool _cacheViewerOpen;

    partial void OnCacheViewerOpenChanged(bool value)
    {
        if (value)
        {
            LoadCacheFoldersAsync().Forget("LoadCacheFoldersAsync");
        }
    }

    private async Task LoadCacheFoldersAsync()
    {
        var store = Thumbnails.Store;
        var folders = await Task.Run(store.Folders);
        CacheFolders.Clear();
        foreach (var f in folders)
        {
            CacheFolders.Add(new CacheFolderItem(f));
        }

        OnPropertyChanged(nameof(HasCacheFolders));
    }

    public bool HasCacheFolders => CacheFolders.Count > 0;

    [RelayCommand]
    private async Task RemoveCacheFolder(CacheFolderItem? item)
    {
        if (item is null)
        {
            return;
        }

        var store = Thumbnails.Store;
        await Task.Run(() => store.RemoveFolder(item.Folder));
        Thumbnails.ForgetMemory();
        CacheFolders.Remove(item);
        OnPropertyChanged(nameof(HasCacheFolders));
        RefreshCache();
    }

    [RelayCommand]
    private void OpenCacheFolder(CacheFolderItem? item)
    {
        if (item is not null && Directory.Exists(item.Folder) && OperatingSystem.IsWindows())
        {
            ShellActions.OpenFolder(item.Folder);
        }
    }

    // ------------------------------------------------------------------------------------------------ 0.0.4: modes, sound, gallery, keys

    public IReadOnlyList<LocChoice<string>> OrderChoices { get; } =
    [
        new(Core.Media.PlayOrders.Off, "OrderOff"),
        new(Core.Media.PlayOrders.Linear, "OrderLinear"),
        new(Core.Media.PlayOrders.Shuffle, "OrderShuffle")
    ];

    public IReadOnlyList<LocChoice<int>> MaxVolumeChoices { get; } =
    [
        new(100, "100 %", localized: false),
        new(150, "150 %", localized: false),
        new(200, "200 %", localized: false)
    ];

    public IReadOnlyList<LocChoice<int>> CacheChoices { get; } =
    [
        new(128, "128 MB", localized: false),
        new(512, "512 MB", localized: false),
        new(1024, "1 GB", localized: false),
        new(4096, "4 GB", localized: false)
    ];

    [ObservableProperty]
    private LocChoice<string>? _defaultOrder;

    partial void OnDefaultOrderChanged(LocChoice<string>? value)
    {
        if (!_loading && value is not null)
        {
            S.DefaultPlayOrder = value.Value;
            Save();
        }
    }

    [ObservableProperty]
    private LocChoice<int>? _maxVolume;

    partial void OnMaxVolumeChanged(LocChoice<int>? value)
    {
        if (!_loading && value is not null)
        {
            S.MaxVolume = value.Value;
            Save();
        }
    }

    [ObservableProperty]
    private LocChoice<int>? _cacheLimit;

    partial void OnCacheLimitChanged(LocChoice<int>? value)
    {
        if (!_loading && value is not null)
        {
            S.ThumbnailCacheMB = value.Value;
            Save();
            TrimCacheAsync(value.Value * 1024L * 1024L).Forget("cache trim");
        }
    }

    private async Task TrimCacheAsync(long bytes)
    {
        try
        {
            await Task.Run(() => Thumbnails.Store.Trim(bytes));
        }
        finally
        {
            RefreshCache();
        }
    }

    private void LoadNewChoices()
    {
        DefaultOrder = OrderChoices.FirstOrDefault(c => c.Value == S.DefaultPlayOrder) ?? OrderChoices[0];
        MaxVolume = MaxVolumeChoices.FirstOrDefault(c => c.Value == S.MaxVolume) ?? MaxVolumeChoices[1];
        CacheLimit = CacheChoices.LastOrDefault(c => c.Value <= S.ThumbnailCacheMB) ?? CacheChoices[1];
    }

    public bool DefaultRepeat { get => S.DefaultRepeat; set { S.DefaultRepeat = value; Save(); OnPropertyChanged(); } }

    public bool RememberPlayMode { get => S.RememberPlayMode; set { S.RememberPlayMode = value; Save(); OnPropertyChanged(); } }

    public bool KeyboardShortcuts { get => S.KeyboardShortcuts; set { S.KeyboardShortcuts = value; Save(); OnPropertyChanged(); } }

    public bool VolumeLimiter { get => S.VolumeLimiter; set { S.VolumeLimiter = value; Save(); OnPropertyChanged(); } }

    public bool EqualizerButton { get => S.EqualizerButton; set { S.EqualizerButton = value; Save(); OnPropertyChanged(); } }

    public bool GallerySubfolders { get => S.GallerySubfolders; set { S.GallerySubfolders = value; Save(); OnPropertyChanged(); } }

    public string GalleryFolderText => S.GalleryFolder.Length > 0 ? S.GalleryFolder : Loc.T("SetGalleryFolderEmpty");

    public bool HasGalleryFolder => S.GalleryFolder.Length > 0;

    public void RefreshGallery()
    {
        OnPropertyChanged(nameof(GalleryFolderText));
        OnPropertyChanged(nameof(HasGalleryFolder));
    }

    [RelayCommand]
    private async Task ChooseGalleryFolder()
    {
        var picked = await Dialogs.OpenFolderAsync(_main.Host.Window, Loc.T("GalDlgChoose"), S.GalleryFolder.Length > 0 ? S.GalleryFolder : _main.CurrentFolder);
        if (picked is not null)
        {
            S.GalleryFolder = picked;
            Save();
            RefreshGallery();
        }
    }

    [RelayCommand]
    private void ClearGalleryFolder()
    {
        S.GalleryFolder = "";
        Save();
        RefreshGallery();
    }

    [ObservableProperty]
    private string _cacheText = "";

    public void RefreshCache() => RefreshCacheAsync().Forget("cache size");

    private async Task RefreshCacheAsync()
    {
        var store = Thumbnails.Store;
        var (count, bytes) = await Task.Run(() => (store.Count(), store.TotalBytes()));
        CacheText = Loc.F("CacheText", count, Loc.Size(bytes));
    }

    [RelayCommand]
    private async Task ClearCache()
    {
        await Task.Run(Thumbnails.Clear);
        RefreshCache();
        _main.ShowToast(Loc.T("ToastCacheCleared"));
    }

    /// <summary>Quick settings: the classic context menu takes effect at once (for the registered video types).</summary>
    public bool QuickContextMenu
    {
        get => S.ExplorerContextMenu;
        set
        {
            S.ExplorerContextMenu = value;
            Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ExplorerContextMenu));
            if (OperatingSystem.IsWindows())
            {
                var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "VIDEOit.exe");
                var registered = FileAssociations.Registered();
                var types = registered.Count > 0 ? registered.ToList() : SupportedFormats.Registered.ToList();
                var ok = ShellMenu.ApplyForUser(exe, value, types, SupportedFormats.Video, MenuTexts());
                _main.ShowToast(ok ? Loc.T("ToastFormatsApplied") : Loc.T("ErrFormats"), !ok);
            }
        }
    }

}
