using System.Collections.ObjectModel;
using VIDEOit.Core.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Files;
using VIDEOit.Engine.Mpv;

namespace VIDEOit.App.ViewModels;

public enum JobState
{
    Waiting,
    Running,
    Done,
    Failed,
    Cancelled
}

/// <summary>One file of the converter list.</summary>
public sealed partial class ConvertJobItem(string path) : ObservableObject
{
    public string Path { get; } = path;

    public string Name => System.IO.Path.GetFileName(Path);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsDone), nameof(IsFailed), nameof(IsWaiting))]
    private JobState _state;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _status = Loc.T("ConvWaiting");

    public string? Output { get; set; }

    public bool IsRunning => State == JobState.Running;

    public bool IsDone => State == JobState.Done;

    public bool IsFailed => State is JobState.Failed or JobState.Cancelled;

    public bool IsWaiting => State == JobState.Waiting;
}

/// <summary>
/// Converter (job window): MP4 H.264/HEVC with graphics card encoders, web, e-mail, audio only, GIF/WebP clips – for one file from
/// the player (optionally with its edits), the gallery selection or an Explorer multi-selection. Files run one after the other with
/// ffmpeg.exe at below-normal priority; results land next to the source (or in a chosen folder) and never overwrite anything.
/// </summary>
public sealed partial class ConvertViewModel : ObservableObject
{
    private CancellationTokenSource? _run;

    public ConvertViewModel(IEnumerable<string> files, string? editFilters = null, double? clipStart = null)
    {
        foreach (var f in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Items.Add(new ConvertJobItem(f));
        }

        _editFilters = editFilters;
        _applyEdits = editFilters is not null;
        _format = Formats[0];
        _quality = Qualities[1];
        _maxHeight = Heights[0];
        _clipStart = Math.Round(clipStart ?? 0, 1);
        Items.CollectionChanged += (_, _) => Refresh();
        ProbeEncoderAsync().Forget("ProbeEncoderAsync");
    }

    private readonly string? _editFilters;

    /// <summary>Command line preset name → format (null = default).</summary>
    public static ConvertFormat? PresetFormat(string? preset) => preset switch
    {
        "h264" or "mp4" => ConvertFormat.Mp4H264,
        "hevc" or "h265" => ConvertFormat.Mp4Hevc,
        "web" => ConvertFormat.Web,
        "mail" or "email" => ConvertFormat.Email,
        "aac" or "m4a" => ConvertFormat.AudioAac,
        "mp3" => ConvertFormat.AudioMp3,
        "opus" => ConvertFormat.AudioOpus,
        "flac" => ConvertFormat.AudioFlac,
        "gif" => ConvertFormat.Gif,
        "webp" => ConvertFormat.WebP,
        _ => null
    };

    public ObservableCollection<ConvertJobItem> Items { get; } = [];

    /// <summary>Raised to close the window.</summary>
    public event Action? CloseRequested;

    public Func<Task<IReadOnlyList<string>>>? PickFiles { get; set; }

    public Func<Task<string?>>? PickFolder { get; set; }

    // ------------------------------------------------------------------------------------------------ options

    public IReadOnlyList<LocChoice<ConvertFormat>> Formats { get; } =
    [
        new(ConvertFormat.Mp4H264, "ConvMp4H264"),
        new(ConvertFormat.Mp4Hevc, "ConvMp4Hevc"),
        new(ConvertFormat.Web, "ConvWeb"),
        new(ConvertFormat.Email, "ConvEmail"),
        new(ConvertFormat.AudioAac, "ConvAac"),
        new(ConvertFormat.AudioMp3, "ConvMp3"),
        new(ConvertFormat.AudioOpus, "ConvOpus"),
        new(ConvertFormat.AudioFlac, "ConvFlac"),
        new(ConvertFormat.Gif, "ConvGif"),
        new(ConvertFormat.WebP, "ConvWebP")
    ];

    public IReadOnlyList<LocChoice<ConvertQuality>> Qualities { get; } =
    [
        new(ConvertQuality.High, "ConvQualityHigh"),
        new(ConvertQuality.Medium, "ConvQualityMedium"),
        new(ConvertQuality.Small, "ConvQualitySmall")
    ];

    public IReadOnlyList<LocChoice<int>> Heights { get; } =
    [
        new(0, "ConvHeightKeep"),
        new(2160, "2160p (4K)", localized: false),
        new(1440, "1440p", localized: false),
        new(1080, "1080p", localized: false),
        new(720, "720p", localized: false),
        new(480, "480p", localized: false)
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuality), nameof(ShowHeight), nameof(ShowEmail), nameof(ShowClip), nameof(ShowEncoder), nameof(FormatHint))]
    private LocChoice<ConvertFormat> _format;

    partial void OnFormatChanged(LocChoice<ConvertFormat> value) => ProbeEncoderAsync().Forget("ProbeEncoderAsync");

    [ObservableProperty]
    private LocChoice<ConvertQuality> _quality;

    [ObservableProperty]
    private LocChoice<int> _maxHeight;

    [ObservableProperty]
    private int _emailMb = 20;

    [ObservableProperty]
    private double _clipStart;

    [ObservableProperty]
    private double _clipLength = 6;

    [ObservableProperty]
    private bool _applyEdits;

    public bool CanApplyEdits => _editFilters is not null;

    [ObservableProperty]
    private bool _useHardware = true;

    partial void OnUseHardwareChanged(bool value) => ProbeEncoderAsync().Forget("ProbeEncoderAsync");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputText), nameof(HasOutputFolder))]
    private string? _outputFolder;

    public string OutputText => OutputFolder ?? Loc.T("ConvOutputNext");

    public bool HasOutputFolder => OutputFolder is not null;

    public bool ShowQuality => Format.Value is not (ConvertFormat.AudioFlac or ConvertFormat.Email or ConvertFormat.Web);

    public bool ShowHeight => ConvertPlanner.NeedsVideoEncoder(Format.Value) && Format.Value != ConvertFormat.Email;

    public bool ShowEmail => Format.Value == ConvertFormat.Email;

    public bool ShowClip => ConvertPlanner.IsClip(Format.Value);

    public bool ShowEncoder => ConvertPlanner.NeedsVideoEncoder(Format.Value);

    public string FormatHint => Loc.T(Format.Value switch
    {
        ConvertFormat.Mp4H264 => "ConvHintH264",
        ConvertFormat.Mp4Hevc => "ConvHintHevc",
        ConvertFormat.Web => "ConvHintWeb",
        ConvertFormat.Email => "ConvHintEmail",
        ConvertFormat.Gif or ConvertFormat.WebP => "ConvHintClip",
        ConvertFormat.AudioFlac => "ConvHintFlac",
        _ => "ConvHintAudio"
    });

    [ObservableProperty]
    private string _encoderText = "";

    private ConvertEncoder? _encoder;

    private async Task ProbeEncoderAsync()
    {
        if (!ConvertPlanner.NeedsVideoEncoder(Format.Value))
        {
            return;
        }

        EncoderText = Loc.T("ConvEncoderProbing");
        var hevc = ConvertPlanner.UsesHevc(Format.Value);
        var hardware = UseHardware && !SafeMode.IsOn;
        var encoder = await FfmpegTool.FindConvertEncoderAsync(hevc, hardware);
        if (hevc != ConvertPlanner.UsesHevc(Format.Value))
        {
            return;
        }

        _encoder = encoder;
        EncoderText = encoder is null ? Loc.T("ConvEncoderNone") : Loc.F(encoder.Hardware ? "ConvEncoderGpu" : "ConvEncoderCpu", encoder.Label);
    }

    // ------------------------------------------------------------------------------------------------ list

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(CanEdit))]
    private bool _isRunning;

    public bool CanStart => !IsRunning && Items.Any(i => i.State != JobState.Done) && FfmpegTool.IsAvailable;

    public bool CanEdit => !IsRunning;

    public bool FfmpegMissing => !FfmpegTool.IsAvailable;

    public string SummaryText => Loc.F("ConvSummary", Items.Count, Items.Count(i => i.IsDone));

    private void Refresh()
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(SummaryText));
    }

    [RelayCommand]
    private async Task AddFiles()
    {
        if (PickFiles is null || IsRunning)
        {
            return;
        }

        foreach (var f in await PickFiles())
        {
            if (!Items.Any(i => string.Equals(i.Path, f, StringComparison.OrdinalIgnoreCase)))
            {
                Items.Add(new ConvertJobItem(f));
            }
        }
    }

    /// <summary>Files from a later Explorer selection (forwarded by the pipe).</summary>
    public void AddPaths(IEnumerable<string> paths)
    {
        foreach (var f in paths.Where(File.Exists))
        {
            if (!Items.Any(i => string.Equals(i.Path, f, StringComparison.OrdinalIgnoreCase)))
            {
                Items.Add(new ConvertJobItem(f));
            }
        }
    }

    [RelayCommand]
    private void Remove(ConvertJobItem? item)
    {
        if (item is not null && !item.IsRunning)
        {
            Items.Remove(item);
        }
    }

    [RelayCommand]
    private async Task ChooseOutput()
    {
        if (PickFolder is not null && await PickFolder() is { } folder)
        {
            OutputFolder = folder;
        }
    }

    [RelayCommand]
    private void ClearOutput() => OutputFolder = null;

    [RelayCommand]
    private void ShowResult(ConvertJobItem? item)
    {
        if (item?.Output is { } output && File.Exists(output) && OperatingSystem.IsWindows())
        {
            Platform.Windows.Shell.ShellActions.ShowInExplorer(output);
        }
    }

    // ------------------------------------------------------------------------------------------------ run

    [RelayCommand]
    private async Task Start()
    {
        if (!CanStart)
        {
            return;
        }

        IsRunning = true;
        _run = new CancellationTokenSource();
        var token = _run.Token;
        try
        {
            foreach (var item in Items.Where(i => i.State != JobState.Done).ToList())
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                await RunOneAsync(item, token);
            }
        }
        finally
        {
            IsRunning = false;
            _run.Dispose();
            _run = null;
            Refresh();
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (_run is { } run)
        {
            run.Cancel();
        }
        else
        {
            CloseRequested?.Invoke();
        }
    }

    private async Task RunOneAsync(ConvertJobItem item, CancellationToken token)
    {
        item.State = JobState.Running;
        item.Progress = 0;
        item.Status = Loc.T("ConvReading");
        try
        {
            var (duration, width, height, hasVideo, hasAudio) = await FfmpegTool.ProbeAsync(item.Path, token);
            var f = Format.Value;
            if (ConvertPlanner.IsAudio(f) && !hasAudio || !ConvertPlanner.IsAudio(f) && !hasVideo)
            {
                Fail(item, Loc.T(hasVideo ? "ConvErrNoAudio" : "ConvErrNoVideo"));
                return;
            }

            var folder = OutputFolder ?? System.IO.Path.GetDirectoryName(item.Path)!;
            var name = System.IO.Path.GetFileNameWithoutExtension(item.Path) + ConvertPlanner.Suffix(f);
            var output = CopyNaming.Unique(folder, name, ConvertPlanner.Extension(f));
            var options = new ConvertOptions(f)
            {
                Quality = Quality.Value,
                MaxHeight = MaxHeight.Value,
                EmailMb = Math.Clamp(EmailMb, 2, 500),
                Start = ClipStart,
                Length = Math.Clamp(ClipLength, 0.5, ConvertPlanner.MaxClipSeconds),
                VideoFilters = ApplyEdits ? _editFilters : null
            };
            var source = new ExportSource(item.Path, duration) { Width = width, Height = height, HasVideo = hasVideo, HasAudio = hasAudio };
            var plan = ConvertPlanner.Build(source, options, output, ConvertPlanner.NeedsVideoEncoder(f) ? _encoder : null);
            item.Status = Loc.T("ConvRunning");
            var progress = new Progress<double>(p =>
            {
                item.Progress = p * 100;
                item.Status = Loc.F("ConvPercent", (int)Math.Round(p * 100));
            });
            var result = await FfmpegTool.RunAsync(plan, progress, token);
            if (result.Success)
            {
                item.Output = output;
                item.State = JobState.Done;
                item.Progress = 100;
                item.Status = Loc.F("ConvDone", System.IO.Path.GetFileName(output), Loc.Size(new FileInfo(output).Length));
            }
            else if (result.Cancelled)
            {
                item.State = JobState.Cancelled;
                item.Status = Loc.T("ConvCancelled");
            }
            else
            {
                Fail(item, result.Error ?? "?");
            }
        }
        catch (OperationCanceledException)
        {
            item.State = JobState.Cancelled;
            item.Status = Loc.T("ConvCancelled");
        }
        catch (Exception e)
        {
            Fail(item, e.Message);
        }
        finally
        {
            Dispatcher.UIThread.Post(Refresh);
        }
    }

    private static void Fail(ConvertJobItem item, string error)
    {
        item.State = JobState.Failed;
        item.Status = Loc.F("ConvFailed", error.Split('\n')[0].Trim());
        VIDEOit.Core.Diagnostics.Log.Warn($"Convert {item.Path}: {error}");
    }
}
