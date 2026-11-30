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
    // ------------------------------------------------------------------------------------------------ windows integration

    public IReadOnlyList<LocChoice<string>> FullScreenChoices { get; } =
    [
        new(FullScreenModes.Cover, "FsCover"),
        new(FullScreenModes.KeepTaskbar, "FsTaskbar")
    ];

    public LocChoice<string>? FullScreenMode
    {
        get => FullScreenChoices.FirstOrDefault(c => c.Value == S.FullScreenMode);
        set
        {
            if (value is not null)
            {
                S.FullScreenMode = value.Value;
                Save();
                OnPropertyChanged();
            }
        }
    }

    public bool ShowFolderPosition
    {
        get => S.ShowFolderPosition;
        set
        {
            S.ShowFolderPosition = value;
            Save();
            OnPropertyChanged();
            _main.RefreshPlaylistPill();
        }
    }

    public bool MediaControls { get => S.MediaControls; set { S.MediaControls = value; Save(); OnPropertyChanged(); RestartHint = true; } }

    /// <summary>Start with Windows: the Run key of the user is the truth (also set or removed outside VIDEOit).</summary>
    public bool Autostart
    {
        get => OperatingSystem.IsWindows() ? Platform.Windows.Shell.Autostart.IsOn() : S.Autostart;
        set
        {
            S.Autostart = value;
            Save();
            if (OperatingSystem.IsWindows())
            {
                var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "VIDEOit.exe");
                if (!Platform.Windows.Shell.Autostart.Set(value, exe))
                {
                    _main.ShowToast(Loc.T("ErrAutostart"), true);
                }
            }

            OnPropertyChanged();
        }
    }

    // ------------------------------------------------------------------------------------------------ performance

    public bool IsRemote => AppServices.IsRemoteSession;

    [ObservableProperty]
    private LocChoice<string>? _hardware;

    [ObservableProperty]
    private bool _restartHint;

    partial void OnHardwareChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.HardwareAcceleration = value.Value;
        Save();
        RestartHint = true;
    }

    [ObservableProperty]
    private LocChoice<string>? _decoding;

    partial void OnDecodingChanged(LocChoice<string>? value)
    {
        if (!_loading && value is not null)
        {
            S.HardwareDecoding = value.Value;
            Save();
        }
    }

    [ObservableProperty]
    private LocChoice<string>? _renderer;

    partial void OnRendererChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.Renderer = value.Value;
        Save();
        RestartHint = true;
    }

    /// <summary>What this window uses right now.</summary>
    public string RendererNow => Loc.F("RendererNow", _main.Host?.RendererName ?? "–");

    [ObservableProperty]
    private LocChoice<int>? _softwareHeight;

    partial void OnSoftwareHeightChanged(LocChoice<int>? value)
    {
        if (!_loading && value is not null)
        {
            S.SoftwareMaxHeight = value.Value;
            Save();
            RestartHint = true;
        }
    }

    public int CacheMB { get => S.CacheMB; set { S.CacheMB = Math.Clamp(value, 8, 2048); Save(); OnPropertyChanged(); } }

    public bool ReduceEffectsInRemoteSession { get => S.ReduceEffectsInRemoteSession; set { S.ReduceEffectsInRemoteSession = value; Save(); OnPropertyChanged(); RestartHint = true; } }

    public bool AdvancedTools { get => S.AdvancedTools; set { S.AdvancedTools = value; Save(); OnPropertyChanged(); } }

    // ---------------------------------------------------------------- Error analysis
    public bool LogEnabled
    {
        get => S.LogEnabled;
        set
        {
            S.LogEnabled = value;
            Save();
            AppServices.ApplyDiagnostics();
            if (value)
            {
                VIDEOit.Core.Diagnostics.Log.Info($"Log switched on (VIDEOit {AppServices.Version}, {Environment.OSVersion}, remote session {AppServices.IsRemoteSession})");
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(LogVerboseEnabled));
        }
    }

    /// <summary>Verbose only makes sense with the log switched on.</summary>
    public bool LogVerboseEnabled => S.LogEnabled && !S.IsLocked(nameof(AppSettings.LogVerbose));

    public bool LogVerbose { get => S.LogVerbose; set { S.LogVerbose = value; Save(); AppServices.ApplyDiagnostics(); OnPropertyChanged(); } }

    public bool CrashReports { get => S.CrashReports; set { S.CrashReports = value; Save(); AppServices.ApplyDiagnostics(); OnPropertyChanged(); } }

    [ObservableProperty]
    private string _logDeleteText = "";

    /// <summary>Deletes the logs and crash reports (files of running windows stay).</summary>
    [RelayCommand]
    private void DeleteLogs()
    {
        var count = VIDEOit.Core.Diagnostics.Log.DeleteAll(AppServices.Paths.Logs);
        LogDeleteText = Loc.F("LogDeleted", count);
    }


    // ------------------------------------------------------------------------------------------------ file types

    public IReadOnlyList<FormatItem> Formats { get; }

    public bool ExplorerContextMenu { get => S.ExplorerContextMenu; set { S.ExplorerContextMenu = value; Save(); OnPropertyChanged(); } }

    /// <summary>The setup registered the menu for all users: switching it off here only affects the user's own entries.</summary>
    public bool ContextMenuByMachine => OperatingSystem.IsWindows() && ShellMenu.State().Machine;

    private void LoadRegistration()
    {
        var registered = OperatingSystem.IsWindows() ? FileAssociations.Registered() : [];
        foreach (var item in Formats)
        {
            item.IsSelected = registered.Contains(item.Extension);
        }
    }

    [RelayCommand]
    private void SelectFormats(string? which)
    {
        foreach (var item in Formats)
        {
            item.IsSelected = which switch
            {
                "all" => true,
                "recommended" => SupportedFormats.Registered.Contains(item.Extension),
                // The uncommon ones: everything the recommended set leaves out (adds to what is ticked).
                "more" => item.IsSelected || !SupportedFormats.Registered.Contains(item.Extension),
                _ => false
            };
        }
    }

    private List<string> SelectedExtensions() => Formats.Where(f => f.IsSelected).Select(f => f.Extension).ToList();

    [RelayCommand]
    private void ApplyFormats()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "VIDEOit.exe");
        var selected = SelectedExtensions();
        var ok = FileAssociations.ApplyForUser(exe, selected, SupportedFormats.Video, Loc.T("AppDescription"));
        ok &= ShellMenu.ApplyForUser(exe, ExplorerContextMenu, selected, SupportedFormats.Video, MenuTexts());
        _main.ShowToast(ok ? Loc.T("ToastFormatsApplied") : Loc.T("ErrFormats"), !ok);
    }

    internal static ShellMenuTexts MenuTexts() => new(
        "VIDEOit", Loc.T("CtxOpen"), Loc.T("CtxOpenNewWindow"), Loc.T("CtxOpenReuse"), Loc.T("CtxOpenMuted"), Loc.T("CtxOpenFullScreen"), Loc.T("CtxTrim"), Loc.T("CtxInfo"),
        Loc.T("CtxConvert"), Loc.T("CtxCompress"), Loc.T("CtxStill"));

    [RelayCommand]
    private void OpenDefaultApps() => ShellActions.OpenDefaultAppsSettings();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PolicyForeign), nameof(PolicyStateText))]
    private bool _policyOurs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PolicyForeign), nameof(PolicyStateText))]
    private bool _policyActive;

    public bool PolicyForeign => PolicyActive && !PolicyOurs;

    public string PolicyStateText => PolicyOurs ? Loc.T("PolicyStateOurs") : PolicyActive ? Loc.T("PolicyStateForeign") : Loc.T("PolicyStateNone");

    private void RefreshPolicyState()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (active, ours, _) = FileAssociations.PolicyState();
        PolicyActive = active;
        PolicyOurs = ours;
    }

    [RelayCommand]
    private async Task SetDefaultPolicy()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "VIDEOit.exe");
        var extensions = SelectedExtensions();
        if (extensions.Count == 0)
        {
            _main.ShowToast(Loc.T("ErrNoFormats"), true);
            return;
        }

        ApplyFormats();
        var ok = await FileAssociations.RunElevatedAsync(exe, $"--set-default-policy {string.Join(',', extensions)}");
        RefreshPolicyState();
        _main.ShowToast(ok ? Loc.T("ToastPolicySet") : Loc.T("ErrPolicy"), !ok);
    }

    [RelayCommand]
    private async Task RemoveDefaultPolicy()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "VIDEOit.exe");
        var ok = await FileAssociations.RunElevatedAsync(exe, "--clear-default-policy");
        RefreshPolicyState();
        _main.ShowToast(ok ? Loc.T("ToastPolicyRemoved") : Loc.T("ErrPolicy"), !ok);
    }

    // ------------------------------------------------------------------------------------------------ locations

    public IReadOnlyList<LocationItem> Locations { get; private set; } = [];

    private void BuildLocations()
    {
        var p = AppServices.Paths;
        Locations =
        [
            new(Loc.T("LocSettings"), p.UserData),
            new(Loc.T("LocLogs"), p.Logs),
            new(Loc.T("LocProgram"), AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))
        ];
        OnPropertyChanged(nameof(Locations));
    }

    [RelayCommand]
    private void OpenLocation(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("SettingsViewModel:1197", caught);
        }

        ShellActions.OpenFolder(path);
    }

    [RelayCommand]
    private async Task CopyLocation(string? path)
    {
        if (path is null || _main.Host.Window.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(path);
        _main.ShowToast(Loc.T("ToastPathCopied"));
    }

    // ------------------------------------------------------------------------------------------------ about

    public string Version => typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.1";

    public string VersionText => Loc.F("AboutVersion", Version);

    /// <summary>VIDEOit on top, then the MIT components, then the other licenses by the width of their label – the widest at the bottom.</summary>
    public IReadOnlyList<LicenseLink> Licenses { get; } = SortLicenses(
    [
        new("VIDEOit", "GPL-3.0", "LICENSE.md"),
        new(".NET", "MIT", "third-party/DOTNET.md"),
        new("Avalonia UI", "MIT", "third-party/AVALONIA.md"),
        new("SkiaSharp · Skia · HarfBuzz", "MIT · BSD-3-Clause", "third-party/SKIASHARP.md"),
        new("CommunityToolkit.Mvvm", "MIT", "third-party/COMMUNITYTOOLKIT-MVVM.md"),
        new("SQLite · Microsoft.Data.Sqlite", "Public domain · MIT · Apache-2.0", "third-party/SQLITE.md"),
        new("Material Design Icons", "Apache-2.0", "third-party/MATERIAL-DESIGN-ICONS.md"),
        new("Inter", "SIL OFL 1.1", "third-party/INTER-FONT.md"),
        new("libmpv (mpv)", "GPL-3.0", "third-party/MPV.md"),
        new("FFmpeg", "GPL-3.0", "third-party/FFMPEG.md"),
        new("Engine libraries", "GPL · LGPL · BSD · MIT", "third-party/ENGINE-COMPONENTS.md")
    ]);

    private static IReadOnlyList<LicenseLink> SortLicenses(IEnumerable<LicenseLink> links)
    {
        var all = links.ToList();
        var top = all.Where(l => l.Name == "VIDEOit");
        var mit = all.Where(l => l.Name != "VIDEOit" && l.License == "MIT")
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase);
        var other = all.Where(l => l.Name != "VIDEOit" && l.License != "MIT")
            .OrderBy(l => LabelWidth(l.License))
            .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase);
        return [.. top, .. mit, .. other];
    }

    /// <summary>Rendered width of a pill label (falls back to the character count without a text layout).</summary>
    private static double LabelWidth(string text)
    {
        try
        {
            var typeface = new Avalonia.Media.Typeface(Avalonia.Media.FontFamily.Default);
            var formatted = new Avalonia.Media.FormattedText(text, System.Globalization.CultureInfo.InvariantCulture,
                Avalonia.Media.FlowDirection.LeftToRight, typeface, 12, null);
            return formatted.Width;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("SettingsViewModel:1261", caught);
            return text.Length * 7;
        }
    }

    [RelayCommand]
    private void OpenLicense(LicenseLink? link)
    {
        if (link is null)
        {
            return;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "licenses", link.File.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(path))
        {
            ShellActions.OpenUri(path);
        }
    }

    // ---------------------------------------------------------------- Updates (opt-in)

    /// <summary>
    /// Switch "check for updates": switching on asks first (connection to GitHub) – only "yes" turns it on and stores the
    /// consent. Switching off withdraws the consent; the next time it asks again.
    /// </summary>
    public bool UpdateCheck
    {
        // A policy that switches it on is the administrator's decision (consent for the users of that machine).
        get => S.UpdateCheck && (S.UpdateConsent.Length > 0 || S.IsLocked(nameof(AppSettings.UpdateCheck)));
        set
        {
            if (value == UpdateCheck)
            {
                return;
            }

            if (!value)
            {
                S.UpdateCheck = false;
                S.UpdateConsent = "";
                UpdateText = "";
                Save();
                OnPropertyChanged();
                return;
            }

            AskUpdateConsentAsync().Forget("update consent");
            // The switch stays off until the answer.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(UpdateCheck)));
        }
    }

    private async Task AskUpdateConsentAsync()
    {
        var yes = await Dialogs.YesNoAsync(_main.Host.Window, Loc.T("DlgUpdateConsentTitle"), Loc.F("DlgUpdateConsentText", VIDEOit.Core.Updates.UpdateCheck.ReleasesPage));
        if (yes)
        {
            S.UpdateCheck = true;
            S.UpdateConsent = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            Save();
        }

        OnPropertyChanged(nameof(UpdateCheck));
        CheckUpdatesCommand.NotifyCanExecuteChanged();
    }

    [ObservableProperty]
    private string _updateText = "";

    [ObservableProperty]
    private string? _updateUrl;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckUpdatesCommand))]
    private bool _isCheckingUpdates;

    private bool CanCheckUpdates() => UpdateCheck && !IsCheckingUpdates;

    /// <summary>Asks GitHub for the latest release – only with the consent given.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckUpdates))]
    private async Task CheckUpdates()
    {
        IsCheckingUpdates = true;
        UpdateUrl = null;
        UpdateText = Loc.T("UpdateChecking");
        try
        {
            var r = await VIDEOit.Core.Updates.UpdateCheck.CheckAsync(AppServices.Version);
            switch (r.State)
            {
                case VIDEOit.Core.Updates.UpdateState.Available:
                    UpdateText = Loc.F("UpdateAvailable", r.Version);
                    UpdateUrl = r.Url;
                    break;
                case VIDEOit.Core.Updates.UpdateState.UpToDate:
                    UpdateText = Loc.F("UpdateCurrent", AppServices.Version);
                    break;
                default:
                    UpdateText = Loc.T("UpdateFailed");
                    VIDEOit.Core.Diagnostics.Log.Info("Update check: " + r.Error);
                    break;
            }
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public bool UpdateCheckEnabled => !S.IsLocked(nameof(AppSettings.UpdateCheck));

    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (url is not null)
        {
            ShellActions.OpenUri(url);
        }
    }
}
