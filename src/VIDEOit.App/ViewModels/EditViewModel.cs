using System.Globalization;
using VIDEOit.Core.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.Core.Editing;
using VIDEOit.Engine.Mpv;

namespace VIDEOit.App.ViewModels;

/// <summary>A tile of the Looks tab: name and a small preview of the current frame with the look.</summary>
public sealed partial class LookItem(string? id, string nameKey) : ObservableObject
{
    public string? Id { get; } = id;

    public string Name => Localization.Loc.T(nameKey);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumb))]
    private Avalonia.Media.Imaging.Bitmap? _thumb;

    public bool HasThumb => Thumb is not null;
}

public enum EditTab
{
    Picture,
    Crop,
    Rotate,
    Looks
}

/// <summary>
/// Edit panel: picture sliders, crop and rotation of the playing video. Everything is a live preview in libmpv (the same ffmpeg
/// filters the export uses); the file only changes when it is saved – through the trim export, frame exact, together with cuts.
/// </summary>
public sealed partial class EditViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly DispatcherTimer _apply;
    private CancellationTokenSource? _detect;

    public EditViewModel(MainViewModel main)
    {
        _main = main;
        _apply = new DispatcherTimer(TimeSpan.FromMilliseconds(70), DispatcherPriority.Background, (_, _) =>
        {
            _apply!.Stop();
            ApplyPreview();
        });
        Aspects =
        [
            new LocChoice<double>(0, "EditAspectFree"),
            new LocChoice<double>(-1, "EditAspectOriginal"),
            new LocChoice<double>(16.0 / 9, "16:9", localized: false),
            new LocChoice<double>(9.0 / 16, "9:16", localized: false),
            new LocChoice<double>(4.0 / 3, "4:3", localized: false),
            new LocChoice<double>(1, "1:1", localized: false)
        ];
        _aspect = Aspects[0];
    }

    public VideoAdjustments Adjust { get; } = new();

    // ------------------------------------------------------------------------------------------------ sliders

    public double Brightness { get => Adjust.Brightness; set => SetValue(v => Adjust.Brightness = v, Adjust.Brightness, value); }

    public double Contrast { get => Adjust.Contrast; set => SetValue(v => Adjust.Contrast = v, Adjust.Contrast, value); }

    public double Saturation { get => Adjust.Saturation; set => SetValue(v => Adjust.Saturation = v, Adjust.Saturation, value); }

    public double Exposure { get => Adjust.Exposure; set => SetValue(v => Adjust.Exposure = v, Adjust.Exposure, value); }

    public double Hue { get => Adjust.Hue; set => SetValue(v => Adjust.Hue = v, Adjust.Hue, value); }

    public double Sharpness { get => Adjust.Sharpness; set => SetValue(v => Adjust.Sharpness = v, Adjust.Sharpness, value); }

    private void SetValue(Action<double> set, double old, double value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        value = Math.Round(value);
        if (Math.Abs(old - value) < 0.01)
        {
            return;
        }

        set(value);
        OnPropertyChanged(name);
        Changed();
    }

    public static string Format(double v) => (v > 0 ? "+" : "") + v.ToString("0", CultureInfo.CurrentCulture);

    // ------------------------------------------------------------------------------------------------ tabs

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPictureTab), nameof(IsCropTab), nameof(IsRotateTab), nameof(IsLooksTab), nameof(ShowCropOverlay))]
    private EditTab _tab;

    public bool IsPictureTab { get => Tab == EditTab.Picture; set { if (value) { Tab = EditTab.Picture; } } }

    public bool IsCropTab { get => Tab == EditTab.Crop; set { if (value) { Tab = EditTab.Crop; } } }

    public bool IsRotateTab { get => Tab == EditTab.Rotate; set { if (value) { Tab = EditTab.Rotate; } } }

    public bool IsLooksTab { get => Tab == EditTab.Looks; set { if (value) { Tab = EditTab.Looks; } } }

    // ------------------------------------------------------------------------------------------------ looks

    /// <summary>"None" plus the built-in looks (tiles of the Looks tab).</summary>
    public IReadOnlyList<LookItem> LookItems { get; } =
        [new LookItem(null, "LookNone"), .. Looks.All.Select(l => new LookItem(l.Id, l.NameKey))];

    public LookItem? SelectedLook
    {
        get => LookItems.FirstOrDefault(l => l.Id == Adjust.Look) ?? LookItems[0];
        set
        {
            var id = value?.Id;
            if (id == Adjust.Look)
            {
                return;
            }

            Adjust.Look = id;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasLook));
            Changed();
        }
    }

    public bool HasLook => Adjust.Look is not null;

    public double LookStrength { get => Adjust.LookStrength; set => SetValue(v => Adjust.LookStrength = v, Adjust.LookStrength, Math.Clamp(value, 0, 100)); }

    public double Temperature { get => Adjust.Temperature; set => SetValue(v => Adjust.Temperature = v, Adjust.Temperature, value); }

    partial void OnTabChanged(EditTab value)
    {
        if (value == EditTab.Looks)
        {
            RefreshLookThumbsAsync().Forget("RefreshLookThumbsAsync");
        }

        if (value == EditTab.Crop)
        {
            LoadCropFrame();
        }

        // While the frame is edited the whole picture is shown; afterwards the crop.
        ApplyPreview();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCropOverlay))]
    private bool _isOpen;

    partial void OnIsOpenChanged(bool value)
    {
        ApplyPreview();
        if (value && IsLooksTab)
        {
            RefreshLookThumbsAsync().Forget("RefreshLookThumbsAsync");
        }
    }

    public bool ShowCropOverlay => IsOpen && Tab == EditTab.Crop && _main.HasVideoTrack;

    // ------------------------------------------------------------------------------------------------ crop

    public IReadOnlyList<LocChoice<double>> Aspects { get; }

    [ObservableProperty]
    private LocChoice<double>? _aspect;

    partial void OnAspectChanged(LocChoice<double>? value)
    {
        OnPropertyChanged(nameof(LockedAspect));
        if (LockedAspect > 0)
        {
            CropFrame = CropGeometry.WithAspect(CropFrame, LockedAspect, PictureAspect, 1);
        }
    }

    /// <summary>Aspect the frame is locked to (on screen), 0 = free.</summary>
    public double LockedAspect => Aspect?.Value switch
    {
        null or 0 => 0,
        < 0 => PictureAspect,
        var v => v.Value
    };

    /// <summary>Frame of the overlay (normalized, picture as shown).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CropSizeText))]
    private NormRect _cropFrame = NormRect.Full;

    partial void OnCropFrameChanged(NormRect value)
    {
        Adjust.Crop = CropGeometry.ToSource(value, TotalRotation, Adjust.FlipHorizontal, Adjust.FlipVertical).Clamp(0.01);
        if (Adjust.Crop.Width > 0.999 && Adjust.Crop.Height > 0.999)
        {
            Adjust.Crop = NormRect.Full;
        }

        Changed(preview: false);
    }

    public string CropSizeText
    {
        get
        {
            if (_main.Player?.StorageSize is not { } size)
            {
                return "";
            }

            var px = CropGeometry.ToPixels(Adjust.Crop, size.Width, size.Height);
            var turned = TotalRotation is 90 or 270;
            return Loc.F("EditCropSize", turned ? px.Height : px.Width, turned ? px.Width : px.Height);
        }
    }

    /// <summary>Width/height of the picture as shown (rotation of the file and of the edit applied).</summary>
    public double PictureAspect
    {
        get
        {
            var aspect = SourceDisplayAspect();
            return TotalRotation is 90 or 270 ? 1 / aspect : aspect;
        }
    }

    private double SourceDisplayAspect() =>
        _main.Player?.DisplaySize is { } d && d.Height > 0 ? (double)d.Width / d.Height : 16.0 / 9;

    private int FileRotation => _main.Player?.FileRotation ?? 0;

    private int TotalRotation => CropGeometry.Normalize(FileRotation + Adjust.Rotation);

    private void LoadCropFrame()
    {
#pragma warning disable MVVMTK0034 // set without the change handler: the source crop stays as it is
        SetProperty(ref _cropFrame, CropGeometry.ToDisplay(Adjust.Crop, TotalRotation, Adjust.FlipHorizontal, Adjust.FlipVertical), nameof(CropFrame));
#pragma warning restore MVVMTK0034
        OnPropertyChanged(nameof(PictureAspect));
        OnPropertyChanged(nameof(CropSizeText));
    }

    [RelayCommand]
    private void ResetCrop()
    {
        Aspect = Aspects[0];
        CropFrame = NormRect.Full;
    }

    [ObservableProperty]
    private bool _isDetecting;

    [RelayCommand]
    private async Task DetectBars()
    {
        if (_main.CurrentPath is not { } path || _main.Player?.StorageSize is not { } size)
        {
            return;
        }

        _detect?.Cancel();
        _detect = new CancellationTokenSource();
        IsDetecting = true;
        try
        {
            // ffmpeg turns the frames by the rotation flag – the result is in that orientation.
            var at = Math.Max(0, _main.Position - 1);
            var found = await FfmpegFrames.DetectBlackBarsAsync(path, at, _detect.Token);
            var rot = CropGeometry.Normalize(FileRotation);
            var (w, h) = rot is 90 or 270 ? (size.Height, size.Width) : (size.Width, size.Height);
            if (found is not { } px || (px.Width >= w - 2 && px.Height >= h - 2))
            {
                _main.ShowToast(Loc.T("EditBarsNone"));
                return;
            }

            // Back into storage orientation, then into the picture as shown.
            var storage = CropGeometry.ToSource(CropGeometry.FromPixels(px, w, h), rot, false, false);
            Aspect = Aspects[0];
            CropFrame = CropGeometry.ToDisplay(storage, TotalRotation, Adjust.FlipHorizontal, Adjust.FlipVertical);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsDetecting = false;
        }
    }

    // ------------------------------------------------------------------------------------------------ rotate

    public string RotationText => Loc.F("EditRotation", CropGeometry.Normalize(Adjust.Rotation));

    [RelayCommand]
    private void RotateLeft() => Rotate(-90);

    [RelayCommand]
    private void RotateRight() => Rotate(90);

    private void Rotate(int delta)
    {
        Adjust.Rotation = CropGeometry.Normalize(Adjust.Rotation + delta);
        OnPropertyChanged(nameof(RotationText));
        OnPropertyChanged(nameof(PictureAspect));
        Changed();
    }

    public bool FlipHorizontal
    {
        get => Adjust.FlipHorizontal;
        set
        {
            Adjust.FlipHorizontal = value;
            OnPropertyChanged();
            Changed();
        }
    }

    public bool FlipVertical
    {
        get => Adjust.FlipVertical;
        set
        {
            Adjust.FlipVertical = value;
            OnPropertyChanged();
            Changed();
        }
    }

    // ------------------------------------------------------------------------------------------------ state

    public bool HasChanges => !Adjust.IsNeutral;

    public bool IncludeAudio
    {
        get => _includeAudio;
        set
        {
            if (SetProperty(ref _includeAudio, value))
            {
                _main.Trim?.RefreshEffects();
                SaveCopyCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private bool _includeAudio;

    [RelayCommand]
    private void ResetPicture()
    {
        Adjust.Brightness = Adjust.Contrast = Adjust.Saturation = Adjust.Exposure = Adjust.Hue = Adjust.Sharpness = Adjust.Temperature = 0;
        foreach (var n in new[] { nameof(Brightness), nameof(Contrast), nameof(Saturation), nameof(Exposure), nameof(Hue), nameof(Sharpness), nameof(Temperature) })
        {
            OnPropertyChanged(n);
        }

        Changed();
    }

    [RelayCommand]
    private void ResetAll()
    {
        Adjust.Reset();
        Aspect = Aspects[0];
        RefreshAll();
        Changed();
    }

    /// <summary>A new file was opened, or the edits were saved into the file.</summary>
    // ------------------------------------------------------------------------------------------------ look previews

    private CancellationTokenSource? _thumbs;
    private string? _thumbsFor;

    [ObservableProperty]
    private bool _isLoadingThumbs;

    /// <summary>Looks tab: refresh the previews from the current position.</summary>
    [RelayCommand]
    private Task RefreshLooks() => RefreshLookThumbsAsync(force: true);

    /// <summary>
    /// One frame of the current position through every look (with the other edits of the panel, at full strength), one ffmpeg call
    /// for all tiles. Kept per file until the refresh button or another file.
    /// </summary>
    public async Task RefreshLookThumbsAsync(bool force = false)
    {
        // A file that is still loading: wait a moment for its size (new file while the tab is open).
        for (var i = 0; i < 50 && _main.CurrentPath is not null && _main.Player?.StorageSize is null; i++)
        {
            await Task.Delay(100);
        }

        if (_main.CurrentPath is not { } path || !FfmpegTool.IsAvailable || _main.Player?.StorageSize is not { } size)
        {
            return;
        }

        if (!force && _thumbsFor == path && LookItems.All(l => l.HasThumb))
        {
            return;
        }

        _thumbs?.Cancel();
        var cts = _thumbs = new CancellationTokenSource();
        IsLoadingThumbs = true;
        var folder = Path.Combine(Path.GetTempPath(), "VIDEOit-looks-" + Environment.ProcessId);
        try
        {
            Directory.CreateDirectory(folder);
            var filters = LookItems.Select(item =>
            {
                var a = Adjust.Clone();
                a.Look = item.Id;
                a.LookStrength = 100;
                return a.ExportFilters(size.Width, size.Height, FileRotation);
            }).ToList();
            var outputs = LookItems.Select((_, i) => Path.Combine(folder, $"look{i}.png")).ToList();
            // At the very end (video played through) there is no frame left to decode: stay one second before the end,
            // and fall back to the start if that still gives nothing.
            var at = _main.Duration > 0 ? Math.Clamp(_main.Position, 0, Math.Max(0, _main.Duration - 1)) : Math.Max(0, _main.Position);
            var result = await FfmpegTool.RunAsync(ConvertPlanner.LookSheet(path, at, 240, filters, outputs), null, cts.Token);
            if ((!result.Success || !File.Exists(outputs[0])) && at > 0 && !cts.IsCancellationRequested)
            {
                result = await FfmpegTool.RunAsync(ConvertPlanner.LookSheet(path, 0, 240, filters, outputs), null, cts.Token);
            }

            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (!result.Success)
            {
                VIDEOit.Core.Diagnostics.Log.Info("Look previews failed: " + result.Error?.Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim());
                return;
            }

            for (var i = 0; i < LookItems.Count; i++)
            {
                var old = LookItems[i].Thumb;
                LookItems[i].Thumb = File.Exists(outputs[i]) ? new Avalonia.Media.Imaging.Bitmap(outputs[i]) : null;
                old?.Dispose();
                TryDelete(outputs[i]);
            }

            _thumbsFor = path;
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Info("Look previews: " + e.Message);
        }
        finally
        {
            if (ReferenceEquals(_thumbs, cts))
            {
                IsLoadingThumbs = false;
            }
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception caught)
        {
            // temp file – best effort
            VIDEOit.Core.Diagnostics.Log.Debug("EditViewModel:478", caught);
        }
    }

    public void Clear()
    {
        _thumbsFor = null;
        if (IsLooksTab && IsOpen)
        {
            Dispatcher.UIThread.Post(() => RefreshLookThumbsAsync().Forget("RefreshLookThumbsAsync"), DispatcherPriority.Background);
        }

        Adjust.Reset();
        _includeAudio = false;
        RefreshAll();
        ApplyPreview();
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(IncludeAudio));
    }

    private void RefreshAll()
    {
        foreach (var n in new[] { nameof(Brightness), nameof(Contrast), nameof(Saturation), nameof(Exposure), nameof(Hue), nameof(Sharpness),
                     nameof(Temperature), nameof(SelectedLook), nameof(HasLook), nameof(LookStrength), nameof(FlipHorizontal), nameof(FlipVertical), nameof(RotationText), nameof(PictureAspect) })
        {
            OnPropertyChanged(n);
        }

        LoadCropFrame();
    }

    private void Changed(bool preview = true)
    {
        OnPropertyChanged(nameof(HasChanges));
        _main.Trim?.RefreshEffects();
        SaveCopyCommand.NotifyCanExecuteChanged();
        if (preview)
        {
            _apply.Stop();
            _apply.Start();
        }
    }

    private string _appliedChain = "";

    /// <summary>Filters, crop and rotation (also the rotation flag of the file) into libmpv.</summary>
    public void ApplyPreview()
    {
        if (_main.Player is not { } p)
        {
            return;
        }

        // While the crop frame is edited the whole picture is shown; otherwise the crop.
        var size = p.StorageSize ?? (0, 0);
        var withCrop = !(IsOpen && Tab == EditTab.Crop);
        var chain = Adjust.PreviewFilters(size.Width, size.Height, withCrop, FileRotation);
        if (chain != _appliedChain)
        {
            _appliedChain = chain;
            if (!p.SetVideoFilters(chain))
            {
                VIDEOit.Core.Diagnostics.Log.Warn("Preview filters rejected: " + chain);
                p.SetVideoFilters("");
            }
        }
        OnPropertyChanged(nameof(PictureAspect));
    }

    /// <summary>ffmpeg filters of the export (null = picture unchanged).</summary>
    public string? ExportVideoFilters()
    {
        if (Adjust.IsNeutral || _main.Player?.StorageSize is not { } size)
        {
            return null;
        }

        return Adjust.ExportFilters(size.Width, size.Height, FileRotation);
    }

    // ------------------------------------------------------------------------------------------------ save

    private bool CanSave() => (HasChanges || IncludeAudio) && _main.HasFile && !_main.IsExporting;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveCopy() => _main.SaveEditsAsync(SaveTarget.Copy);

    [RelayCommand]
    private Task SaveOverwrite() => _main.SaveEditsAsync(SaveTarget.Overwrite);

    [RelayCommand]
    private Task SaveAs() => _main.SaveEditsAsync(SaveTarget.SaveAs);
}
