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

public sealed partial class MainViewModel
{
    // ------------------------------------------------------------------------------------------------ sound

    public void SetVolume(double value, bool osd = true)
    {
        if (Player is null)
        {
            return;
        }

        value = Math.Clamp(value, 0, MaxVolume);
        Volume = value;
        OnPropertyChanged(nameof(VolumeSlider));
        ApplyAudio();
        if (_userMuted && value > 0)
        {
            SetUserMute(false);
        }

        if (AppServices.Settings.RememberVolume)
        {
            AppServices.Settings.Volume = (int)Math.Round(value);
        }

        if (osd)
        {
            ShowOsd(VolumeText, VolumeIcon);
        }
    }

    [RelayCommand]
    private void VolumeUp() => SetVolume(Math.Round(Volume) + 5);

    [RelayCommand]
    private void VolumeDown() => SetVolume(Math.Round(Volume) - 5);

    public bool ShowEqualizerButton => AppServices.Settings.EqualizerButton;

    // Interface elements that can be hidden (settings → interface elements, setup page for terminal servers).
    public bool ShowEditButton => AppServices.Settings.ShowEditButton;

    public bool ShowTrimButton => AppServices.Settings.ShowTrimButton;

    public bool ShowConvertButton => AppServices.Settings.ShowConvertButton;

    public bool ShowStillButton => AppServices.Settings.ShowStillButton;

    public bool ShowNewWindowButton => AppServices.Settings.ShowNewWindowButton;

    public bool ShowPipButton => AppServices.Settings.ShowPipButton;

    public bool ShowSpeedButton => AppServices.Settings.ShowSpeedButton;

    public bool ShowAudioTrackButton => AppServices.Settings.ShowAudioTrackButton && HasAudioTracks;

    public bool ShowSubtitleButton => AppServices.Settings.ShowSubtitleButton;

    /// <summary>Highest volume of slider and keys (settings: 100, 150 or 200 %).</summary>
    public double MaxVolume => AppServices.Settings.MaxVolume;

    private string _appliedAudioShape = "";

    /// <summary>
    /// Volume, equalizer, night mode and limiter into libmpv: the chain is only rebuilt when its structure changes; slider moves
    /// are filter commands (no dropout). A failed command falls back to a rebuild.
    /// </summary>
    public void ApplyAudio()
    {
        if (Player is not { } p || Equalizer is null)
        {
            return;
        }

        var fx = Equalizer.Effects;
        fx.Volume = Volume;
        fx.Limiter = AppServices.Settings.VolumeLimiter;
        p.SetVolume(fx.OutputVolume);
        var shape = fx.Shape;
        var ok = shape == _appliedAudioShape;
        if (ok)
        {
            if (fx.EqualizerOn)
            {
                for (var i = 0; i < Core.Audio.AudioEffects.Frequencies.Length && ok; i++)
                {
                    ok = p.AudioFilterCommand(Core.Audio.AudioEffects.Label(i), "g", fx.GainArgument(i), Core.Audio.AudioEffects.FilterOf(i));
                }
            }

            if (ok && fx.Boost > 1)
            {
                ok = p.AudioFilterCommand(Core.Audio.AudioEffects.BoostLabel, "volume", fx.BoostArgument, "volume");
            }
        }

        if (!ok)
        {
            if (!p.SetAudioFilters(fx.BuildChain()))
            {
                VIDEOit.Core.Diagnostics.Log.Warn("Audio chain rejected: " + fx.BuildChain());
                p.SetAudioFilters("");
            }

            _appliedAudioShape = shape;
        }
    }

    /// <summary>Filters of an export: the edit panel, and the sound settings when "include sound settings" is on. Null = none.</summary>
    public Core.Editing.ExportEffects? CurrentExportEffects()
    {
        var video = Edit.ExportVideoFilters();
        string? audio = null;
        if (Edit.IncludeAudio)
        {
            var fx = Equalizer.Effects;
            var copy = new Core.Audio.AudioEffects
            {
                EqualizerOn = fx.EqualizerOn, Gains = (double[])fx.Gains.Clone(), NightMode = fx.NightMode, Limiter = fx.Limiter, Volume = 100
            };
            audio = copy.BuildExportFilter();
        }

        return video is null && audio is null ? null : new Core.Editing.ExportEffects(video, audio);
    }

    private TrimViewModel? _editExporter;

    /// <summary>Export in progress (trim bar or edit panel).</summary>
    public bool IsExporting => Trim?.IsExporting == true || _editExporter?.IsExporting == true;

    /// <summary>The trim export that runs for the edit panel (progress in the panel).</summary>
    public TrimViewModel? Exporter => Trim ?? _editExporter;

    /// <summary>Saves the edits (plus the cuts of an open trim bar) – re-encoded, frame exact.</summary>
    public async Task SaveEditsAsync(SaveTarget target, bool suggestOriginalName = false)
    {
        if (CurrentPath is null || Duration <= 0)
        {
            return;
        }

        var exporter = Trim;
        if (exporter is null)
        {
            _editExporter = exporter = new TrimViewModel(this, CurrentPath, Duration);
            exporter.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(TrimViewModel.IsExporting) or nameof(TrimViewModel.Progress))
                {
                    OnPropertyChanged(nameof(IsExporting));
                }
            };
            OnPropertyChanged(nameof(Exporter));
        }

        try
        {
            var saved = await exporter.ExportAsync(target, suggestOriginalName: suggestOriginalName);
            if (saved is not null && target == SaveTarget.Overwrite)
            {
                Edit.Clear();
            }
        }
        finally
        {
            if (_editExporter is not null && ReferenceEquals(exporter, _editExporter))
            {
                _editExporter = null;
                exporter.Dispose();
                OnPropertyChanged(nameof(Exporter));
                OnPropertyChanged(nameof(IsExporting));
            }
        }
    }

    [RelayCommand]
    private void ToggleMute()
    {
        SetUserMute(!_userMuted);
        ShowOsd(_userMuted ? Loc.T("OsdMuted") : VolumeText, VolumeIcon);
    }

    private void SetUserMute(bool mute)
    {
        _userMuted = mute;
        IsMuted = mute;
        ApplyMute();
    }

    /// <summary>Window activated / deactivated – "sound only in the active window".</summary>
    public void OnWindowActiveChanged(bool active)
    {
        _windowActive = active;
        ApplyMute();
    }

    private void ApplyMute()
    {
        var background = AppServices.Settings.AudioOnlyActiveWindow && !_windowActive;
        IsBackgroundMuted = background && !_userMuted;
        Player?.SetMute(_userMuted || background);
    }

    [RelayCommand]
    private void SetSpeed(double speed)
    {
        Player?.SetSpeed(speed);
        ShowOsd(Loc.F("OsdSpeed", TimeFormat.Speed(speed)), "IconSpeed");
    }

    [RelayCommand]
    private void SpeedUp()
    {
        var next = Speeds.FirstOrDefault(v => v > Speed + 0.001, Speeds[^1]);
        SetSpeed(next);
    }

    [RelayCommand]
    private void SpeedDown()
    {
        var previous = Speeds.LastOrDefault(v => v < Speed - 0.001, Speeds[0]);
        SetSpeed(previous);
    }

    [RelayCommand]
    private void ResetSpeed() => SetSpeed(1);

    [RelayCommand]
    private void ToggleLoop()
    {
        if (Player is null)
        {
            return;
        }

        Player.SetLoop(!IsLooping);
        ShowOsd(!IsLooping ? Loc.T("OsdLoopOn") : Loc.T("OsdLoopOff"), "IconRepeatOnce");
        if (AppServices.Settings.RememberPlayMode)
        {
            AppServices.Settings.Repeat = !IsLooping;
            AppServices.SaveSettings();
        }
    }

    // ------------------------------------------------------------------------------------------------ delays, A-B repeat

    /// <summary>Audio delay in milliseconds (Ctrl+Plus / Ctrl+Minus, 50 ms steps).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AudioDelayText))]
    private int _audioDelay;

    /// <summary>Subtitle delay in milliseconds (Ctrl+Shift+Plus / Ctrl+Shift+Minus).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtitleDelayText))]
    private int _subtitleDelay;

    public string AudioDelayText => DelayText(AudioDelay);

    public string SubtitleDelayText => DelayText(SubtitleDelay);

    private static string DelayText(int ms) => (ms > 0 ? "+" : ms < 0 ? "−" : "") + Math.Abs(ms).ToString(CultureInfo.CurrentCulture) + " ms";

    public const int DelayStep = 50;

    /// <summary>The GPU refused the current file (libmpv log); the info panel says so.</summary>
    private volatile bool _hardwareFallback;

    [RelayCommand]
    private void AudioDelayUp() => ChangeAudioDelay(DelayStep);

    [RelayCommand]
    private void AudioDelayDown() => ChangeAudioDelay(-DelayStep);

    [RelayCommand]
    private void SubtitleDelayUp() => ChangeSubtitleDelay(DelayStep);

    [RelayCommand]
    private void SubtitleDelayDown() => ChangeSubtitleDelay(-DelayStep);

    [RelayCommand]
    private void ResetDelays()
    {
        AudioDelay = 0;
        SubtitleDelay = 0;
        Player?.SetAudioDelay(0);
        Player?.SetSubtitleDelay(0);
        ShowOsd(Loc.T("OsdDelayReset"), "IconTimerOutline");
    }

    private void ChangeAudioDelay(int delta)
    {
        if (Player is null || !HasFile)
        {
            return;
        }

        AudioDelay = Math.Clamp(AudioDelay + delta, -10000, 10000);
        Player.SetAudioDelay(AudioDelay / 1000.0);
        ShowOsd(Loc.F("OsdAudioDelay", AudioDelayText), "IconHeadphones");
    }

    private void ChangeSubtitleDelay(int delta)
    {
        if (Player is null || !HasFile)
        {
            return;
        }

        SubtitleDelay = Math.Clamp(SubtitleDelay + delta, -30000, 30000);
        Player.SetSubtitleDelay(SubtitleDelay / 1000.0);
        ShowOsd(Loc.F("OsdSubtitleDelay", SubtitleDelayText), "IconSubtitlesOutline");
    }

    /// <summary>A point of the A-B repeat (seconds), null = not set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAb), nameof(AbText))]
    private double? _abA;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAb), nameof(AbText))]
    private double? _abB;

    public bool HasAb => AbA is not null;

    /// <summary>"A 0:12 – B 0:48" for the pill under the video.</summary>
    public string AbText => AbA is not { } a ? "" : AbB is { } b
        ? $"A {TimeFormat.Format(a, Duration >= 3600)} – B {TimeFormat.Format(b, Duration >= 3600)}"
        : $"A {TimeFormat.Format(a, Duration >= 3600)} – B …";

    /// <summary>Shift+L: first press sets A, second B (loop runs), third clears.</summary>
    [RelayCommand]
    private void CycleAbLoop()
    {
        if (Player is null || !CanSeek)
        {
            return;
        }

        var now = Player.Position;
        if (AbA is null)
        {
            AbA = now;
            Player.SetAbLoop(now, null);
            ShowOsd(Loc.F("OsdAbA", TimeFormat.Format(now, Duration >= 3600)), "IconRepeat");
        }
        else if (AbB is null)
        {
            var (a, b) = now >= AbA.Value ? (AbA.Value, now) : (now, AbA.Value);
            if (b - a < 0.2)
            {
                return;
            }

            AbA = a;
            AbB = b;
            Player.SetAbLoop(a, b);
            Player.Seek(a);
            ShowOsd(Loc.T("OsdAbOn"), "IconRepeat");
        }
        else
        {
            ClearAbLoop();
            ShowOsd(Loc.T("OsdAbOff"), "IconRepeatOff");
        }
    }

    [RelayCommand]
    private void ClearAbLoop()
    {
        AbA = null;
        AbB = null;
        Player?.SetAbLoop(null, null);
    }

    private void ResetSyncAndAb()
    {
        if (AudioDelay != 0 || SubtitleDelay != 0)
        {
            AudioDelay = 0;
            SubtitleDelay = 0;
            Player?.SetAudioDelay(0);
            Player?.SetSubtitleDelay(0);
        }

        if (AbA is not null)
        {
            ClearAbLoop();
        }
    }

    [RelayCommand]
    private void SelectAudio(TrackItem? item)
    {
        if (Player is null || item is null)
        {
            return;
        }

        Player.SelectAudio(item.Track?.Id);
        ShowOsd(Loc.F("OsdAudio", item.Label), "IconHeadphones");
    }

    [RelayCommand]
    private void SelectSubtitle(TrackItem? item)
    {
        if (Player is null || item is null)
        {
            return;
        }

        Player.SelectSubtitle(item.Track?.Id);
        ShowOsd(Loc.F("OsdSubtitle", item.Label), "IconSubtitlesOutline");
    }

    /// <summary>V: next subtitle (… → off → first …).</summary>
    [RelayCommand]
    private void CycleSubtitle()
    {
        if (SubtitleTracks.Count <= 1)
        {
            ShowOsd(Loc.T("OsdNoSubtitles"), "IconSubtitlesOutline");
            return;
        }

        var current = SubtitleTracks.ToList().FindIndex(t => t.IsSelected);
        SelectSubtitle(SubtitleTracks[(current + 1) % SubtitleTracks.Count]);
    }

    /// <summary>A: next audio track.</summary>
    [RelayCommand]
    private void CycleAudio()
    {
        var real = AudioTracks.Where(t => t.Track is not null).ToList();
        if (real.Count <= 1)
        {
            return;
        }

        var current = real.FindIndex(t => t.IsSelected);
        SelectAudio(real[(current + 1) % real.Count]);
    }

    [RelayCommand]
    private void GoToChapter(ChapterItem? chapter)
    {
        if (chapter is not null)
        {
            Player?.SetChapter(chapter.Index);
            ShowOsd(chapter.Label, "IconFormatListBulleted");
        }
    }
}
