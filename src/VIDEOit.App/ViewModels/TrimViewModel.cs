using System.Collections.ObjectModel;
using VIDEOit.Core.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.Core.Editing;
using VIDEOit.Core.Files;
using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;
using VIDEOit.Engine.Mpv;

namespace VIDEOit.App.ViewModels;

/// <summary>One picture of the timeline strip.</summary>
public sealed record TimelineThumb(double Time, Bitmap Image);

/// <summary>Where an export goes.</summary>
public enum SaveTarget
{
    /// <summary>Next to the original with the copy suffix (default, the original stays untouched).</summary>
    Copy,

    /// <summary>Replaces the original after a confirmation.</summary>
    Overwrite,

    /// <summary>A name and folder picked in the save dialog.</summary>
    SaveAs
}

/// <summary>
/// Trim mode of a window: the cut list (<see cref="TrimDocument"/>), the timeline thumbnails, preview (jumps over removed parts)
/// and the export through ffmpeg.exe – as a copy, over the original or under a new name.
/// </summary>
public sealed partial class TrimViewModel : ObservableObject, IDisposable
{
    public const int ThumbWidth = 160;
    public const int ThumbHeight = 90;

    private readonly MainViewModel _main;
    private readonly string _path;
    private CancellationTokenSource? _thumbs;
    private CancellationTokenSource? _export;
    private bool _disposed;

    public TrimViewModel(MainViewModel main, string path, double duration)
    {
        _main = main;
        _path = path;
        Document = new TrimDocument(duration);
        Document.Changed += OnDocumentChanged;
        Mode = AppServices.Settings.TrimExportMode == TrimModes.Exact ? ModeChoices[1] : ModeChoices[0];
        PreviewSkip = AppServices.Settings.TrimPreviewSkip;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    public TrimDocument Document { get; }

    public string Path => _path;

    public double Duration => Document.Duration;

    /// <summary>Raised after every change of the cut list (the timeline redraws).</summary>
    public event Action? DocumentChanged;

    // ------------------------------------------------------------------------------------------------ state for the bar

    public string KeptText => Loc.F("TrimKept", TimeFormat.Format(Document.KeptDuration, Duration >= 3600), TimeFormat.Format(Duration, Duration >= 3600),
        Document.KeptRanges.Count);

    public bool CanUndo => Document.CanUndo;

    public bool CanRedo => Document.CanRedo;

    /// <summary>Cuts or edits (picture, sound) to save.</summary>
    public bool CanExport => Document.HasKeptPart && (!Document.IsUnchanged || HasEffects) && !IsExporting && FfmpegAvailable;

    /// <summary>The edit panel (or the sound settings) change the file – saving re-encodes.</summary>
    public bool HasEffects => _main.CurrentExportEffects() is not null;

    /// <summary>Edits changed: the save buttons follow.</summary>
    public void RefreshEffects()
    {
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanOverwrite));
        OnPropertyChanged(nameof(OutputExtension));
        SaveDefaultCommand.NotifyCanExecuteChanged();
    }

    public bool FfmpegAvailable => FfmpegTool.IsAvailable;

    public bool ShowFfmpegMissing => !FfmpegAvailable;

    /// <summary>Overwriting is only possible when the result keeps the container (exact export of AVI/WMV/WebM writes MP4).</summary>
    public bool CanOverwrite => CanExport && string.Equals(OutputExtension, System.IO.Path.GetExtension(_path), StringComparison.OrdinalIgnoreCase);

    public string OutputExtension => ExportPlanner.OutputExtension(_path, EffectiveMode);

    /// <summary>Edits need re-encoding: frame exact, whatever the dropdown says.</summary>
    private ExportMode EffectiveMode => HasEffects ? ExportMode.Exact : SelectedMode;

    public IReadOnlyList<LocChoice<ExportMode>> ModeChoices { get; } =
    [
        new(ExportMode.Fast, "TrimModeFast"),
        new(ExportMode.Exact, "TrimModeExact")
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeHint), nameof(CanOverwrite), nameof(OutputExtension))]
    private LocChoice<ExportMode>? _mode;

    partial void OnModeChanged(LocChoice<ExportMode>? value)
    {
        if (value is not null)
        {
            AppServices.Settings.TrimExportMode = value.Value == ExportMode.Exact ? TrimModes.Exact : TrimModes.Fast;
        }
    }

    public ExportMode SelectedMode => Mode?.Value ?? ExportMode.Fast;

    public string ModeHint => SelectedMode == ExportMode.Fast ? Loc.T("TrimModeFastHint") : Loc.T("TrimModeExactHint");

    [ObservableProperty]
    private bool _previewSkip = true;

    partial void OnPreviewSkipChanged(bool value) => AppServices.Settings.TrimPreviewSkip = value;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport), nameof(CanOverwrite))]
    private bool _isExporting;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _progressText = "";

    public ObservableCollection<TimelineThumb> Thumbnails { get; } = [];

    // ------------------------------------------------------------------------------------------------ editing

    private double Playhead => _main.Position;

    /// <summary>Scissors at a time (playhead or the mouse position of the timeline menu).</summary>
    public void SplitAt(double time)
    {
        if (!Document.SplitAt(time))
        {
            _main.ShowOsd(Loc.T("OsdTrimNoCut"), "IconContentCut");
            return;
        }

        _main.ShowOsd(Loc.F("OsdTrimCut", TimeFormat.FormatShortPrecise(time)), "IconContentCut");
    }

    [RelayCommand]
    private void Split() => SplitAt(Playhead);

    [RelayCommand]
    private void SetIn()
    {
        Document.SetIn(Playhead);
        _main.ShowOsd(Loc.F("OsdTrimIn", TimeFormat.FormatShortPrecise(Playhead)), "IconArrowRight");
    }

    [RelayCommand]
    private void SetOut()
    {
        Document.SetOut(Playhead);
        _main.ShowOsd(Loc.F("OsdTrimOut", TimeFormat.FormatShortPrecise(Playhead)), "IconArrowLeft");
    }

    public void SetInAt(double time) => Document.SetIn(time);

    public void SetOutAt(double time) => Document.SetOut(time);

    /// <summary>Removes the segment under the playhead – or restores it when it is removed.</summary>
    [RelayCommand]
    private void ToggleSegment()
    {
        var segment = Document.SegmentAt(Playhead);
        Document.ToggleSegment(segment.Index);
        _main.ShowOsd(segment.Keep ? Loc.T("OsdTrimRemoved") : Loc.T("OsdTrimRestored"), "IconContentCut");
    }

    public void ToggleSegmentAt(double time) => Document.ToggleSegment(Document.SegmentAt(time).Index);

    [RelayCommand]
    private void Undo() => Document.Undo();

    [RelayCommand]
    private void Redo() => Document.Redo();

    [RelayCommand]
    private void Reset() => Document.Reset();

    private void OnDocumentChanged()
    {
        OnPropertyChanged(nameof(KeptText));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanOverwrite));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        DocumentChanged?.Invoke();
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(KeptText));
        OnPropertyChanged(nameof(ModeHint));
    }

    /// <summary>Preview: called with every position change while playing – jumps over removed parts.</summary>
    public void OnPosition(double position, bool playing)
    {
        if (!PreviewSkip || !playing || IsExporting || !Document.HasKeptPart || Document.IsUnchanged)
        {
            return;
        }

        var segment = Document.SegmentAt(position);
        if (segment.Keep)
        {
            return;
        }

        if (Document.NextKeptTime(position) is { } next)
        {
            _main.SeekTo(next, true);
        }
        else
        {
            _main.Player?.Pause();
        }
    }

    // ------------------------------------------------------------------------------------------------ thumbnails

    /// <summary>(Re)creates the strip for the given number of pictures (called by the timeline when its width changes).</summary>
    public void RequestThumbnails(int count)
    {
        if (!AppServices.Settings.TrimThumbnails || count <= 0 || _disposed || !_main.HasVideoTrack)
        {
            return;
        }

        count = Math.Clamp(count, 2, 60);
        if (Thumbnails.Count == count || (_thumbs is not null && !_thumbs.IsCancellationRequested && _pendingCount == count))
        {
            return;
        }

        _thumbs?.Cancel();
        _thumbs = new CancellationTokenSource();
        _pendingCount = count;
        var token = _thumbs.Token;
        var times = Enumerable.Range(0, count).Select(i => Duration * (i + 0.5) / count).ToList();
        var results = new TimelineThumb?[count];
        Task.Run(async () =>
        {
            try
            {
                await ThumbnailExtractor.ExtractAsync(_path, times, ThumbWidth, ThumbHeight, (i, t) =>
                {
                    var bitmap = ToBitmap(t);
                    results[i] = new TimelineThumb(t.Time, bitmap);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        Thumbnails.Clear();
                        foreach (var r in results)
                        {
                            if (r is not null)
                            {
                                Thumbnails.Add(r);
                            }
                        }

                        DocumentChanged?.Invoke();
                    });
                }, token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                VIDEOit.Core.Diagnostics.Log.Warn("Timeline thumbnails", e);
            }
        }, token).Forget("timeline thumbnails");
    }

    private int _pendingCount;

    internal static Bitmap ToBitmap(Thumbnail t)
    {
        var bitmap = new WriteableBitmap(new PixelSize(t.Width, t.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bitmap.Lock())
        {
            for (var y = 0; y < t.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(t.Pixels, y * t.Width * 4, fb.Address + y * fb.RowBytes, t.Width * 4);
            }
        }

        return bitmap;
    }

    // ------------------------------------------------------------------------------------------------ export

    [RelayCommand]
    private Task SaveCopy() => ExportAsync(SaveTarget.Copy);

    [RelayCommand]
    private Task SaveOverwrite() => ExportAsync(SaveTarget.Overwrite);

    [RelayCommand]
    private Task SaveAs() => ExportAsync(SaveTarget.SaveAs);

    [RelayCommand]
    private void CancelExport() => _export?.Cancel();

    /// <summary>Default save action of the split button and Ctrl+S.</summary>
    [RelayCommand]
    private Task SaveDefault() => ExportAsync(SaveTarget.Copy);

    public async Task<string?> ExportAsync(SaveTarget target, string? explicitPath = null, bool suggestOriginalName = false)
    {
        if (!CanExport)
        {
            if (!FfmpegAvailable)
            {
                _main.ShowToast(Loc.T("ErrFfmpegMissing"), true);
            }
            else if (Document.IsUnchanged)
            {
                _main.ShowToast(Loc.T("ErrTrimNothing"), true);
            }

            return null;
        }

        var s = AppServices.Settings;
        var effects = _main.CurrentExportEffects();
        var mode = effects is null ? SelectedMode : ExportMode.Exact;
        var ext = OutputExtension;
        string final;
        switch (target)
        {
            case SaveTarget.Overwrite:
                if (!CanOverwrite)
                {
                    _main.ShowToast(Loc.F("ErrTrimOverwriteContainer", ext.TrimStart('.').ToUpperInvariant()), true);
                    return null;
                }

                if (s.ConfirmOverwrite && _main.Host is not null)
                {
                    var (ok, dontAsk) = await Dialogs.ConfirmAsync(_main.Host.Window, Loc.T("DlgOverwriteTitle"),
                        Loc.F("DlgOverwriteText", System.IO.Path.GetFileName(_path)), Loc.T("BtnOverwrite"), "IconContentSaveOutline", danger: true, dontAsk: true);
                    if (!ok)
                    {
                        return null;
                    }

                    if (dontAsk)
                    {
                        s.ConfirmOverwrite = false;
                        AppServices.SaveSettings();
                    }
                }

                final = _path;
                break;
            case SaveTarget.SaveAs:
                final = explicitPath ?? await Dialogs.SaveFileAsync(_main.Host.Window, Loc.T("DlgTrimSaveAs"),
                    (suggestOriginalName ? System.IO.Path.GetFileNameWithoutExtension(_path) : System.IO.Path.GetFileNameWithoutExtension(CopyNaming.CopyPath(_path, s.CopySuffix, DateTime.Now, ext))) + ext,
                    [new Avalonia.Platform.Storage.FilePickerFileType(ext.TrimStart('.').ToUpperInvariant()) { Patterns = ["*" + ext] }],
                    _path, ext.TrimStart('.')) ?? "";
                if (final.Length == 0)
                {
                    return null;
                }

                if (string.Equals(System.IO.Path.GetFullPath(final), System.IO.Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase))
                {
                    target = SaveTarget.Overwrite;
                }

                break;
            default:
                final = CopyNaming.CopyPath(_path, s.CopySuffix, DateTime.Now, ext);
                break;
        }

        // Written next to the target first (same volume): the final move is atomic, a failed export never leaves half a file.
        var temp = AtomicFile.TempNextTo(final, ext);
        var source = _main.ExportSource();
        if (source is null)
        {
            return null;
        }

        IsExporting = true;
        Progress = 0;
        ProgressText = Loc.T("TrimExporting");
        _export = new CancellationTokenSource();
        try
        {
            VideoEncoder? encoder = null;
            if (mode == ExportMode.Exact && source.HasVideo)
            {
                ProgressText = Loc.T("TrimEncoderSearch");
                encoder = await FfmpegTool.FindEncoderAsync(_export.Token);
                if (encoder is null)
                {
                    _main.ShowToast(Loc.T("ErrNoEncoder"), true);
                    return null;
                }
            }

            ProgressText = encoder is null ? Loc.T("TrimExporting") : Loc.F("TrimExportingWith", encoder.Label);
            var plan = ExportPlanner.Build(source, Document.KeptRanges, mode, temp, System.IO.Path.GetDirectoryName(temp) ?? System.IO.Path.GetTempPath(), encoder,
                effects);
            var progress = new Progress<double>(p => Progress = p * 100);
            var result = await FfmpegTool.RunAsync(plan, progress, _export.Token);
            if (result.Cancelled)
            {
                _main.ShowToast(Loc.T("ToastTrimCancelled"));
                return null;
            }

            if (!result.Success)
            {
                _main.ShowToast(Loc.F("ErrTrimExport", result.Error), true);
                return null;
            }

            if (target == SaveTarget.Overwrite)
            {
                return await ReplaceOriginalAsync(temp, s.KeepFileDate);
            }

            AtomicFile.ReplaceWith(final, temp);
            _main.ShowToast(Loc.F("ToastTrimSaved", System.IO.Path.GetFileName(final)));
            return final;
        }
        catch (OperationCanceledException)
        {
            _main.ShowToast(Loc.T("ToastTrimCancelled"));
            return null;
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Error("Trim export", e);
            _main.ShowToast(Loc.F("ErrTrimExport", e.Message), true);
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("TrimViewModel:480", caught);
            }

            IsExporting = false;
            _export?.Dispose();
            _export = null;
        }
    }

    /// <summary>
    /// The player has the original open: stop it, replace the file, open the trimmed video. When the original is still in use
    /// (another VIDEOit window, a share), the result is kept as a copy instead – nothing is lost.
    /// </summary>
    private async Task<string?> ReplaceOriginalAsync(string temp, bool keepDate)
    {
        await _main.ReleaseFileAsync();
        try
        {
            AtomicFile.ReplaceWith(_path, temp, keepDate);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var copy = CopyNaming.CopyPath(_path, AppServices.Settings.CopySuffix, DateTime.Now, System.IO.Path.GetExtension(_path));
            File.Move(temp, copy);
            VIDEOit.Core.Diagnostics.Log.Warn("Overwrite failed, kept as copy: " + copy, e);
            _main.ShowToast(Loc.F("ErrTrimInUse", System.IO.Path.GetFileName(copy)), true);
            await _main.ReopenAfterTrimAsync(_path);
            return copy;
        }

        await _main.ReopenAfterTrimAsync(_path);
        _main.ShowToast(Loc.F("ToastTrimOverwritten", System.IO.Path.GetFileName(_path)));
        return _path;
    }

    public string PercentText => Progress.ToString("0", CultureInfo.CurrentCulture) + " %";

    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(PercentText));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _thumbs?.Cancel();
        _export?.Cancel();
        Document.Changed -= OnDocumentChanged;
        Loc.LanguageChanged -= OnLanguageChanged;
        foreach (var t in Thumbnails)
        {
            t.Image.Dispose();
        }

        Thumbnails.Clear();
    }
}
