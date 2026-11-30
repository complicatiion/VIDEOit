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
    // ------------------------------------------------------------------------------------------------ transport

    /// <summary>Time of the last open (Environment.TickCount64).</summary>
    public long OpenedAt { get; private set; }

    /// <summary>Play / pause; <paramref name="source"/> (click, key, media, button) goes to the verbose log – who paused the video.</summary>
    [RelayCommand]
    private void TogglePlay(string? source)
    {
        if (Player is null || !HasFile)
        {
            return;
        }

        VIDEOit.Core.Diagnostics.Log.Debug($"Play/pause by {source ?? "button"}");

        if (ErrorText is not null && CurrentPath is not null)
        {
            Play(CurrentPath, null, false);
            return;
        }

        Player.TogglePause();
        ShowOsd(null, Player.IsPaused ? "IconPlay" : "IconPause");
    }

    [RelayCommand]
    private void Stop()
    {
        if (Player is null || !HasFile)
        {
            return;
        }

        Player.Pause();
        Player.Seek(0);
    }

    /// <summary>Seek bar: final = released (frame exact), otherwise dragging (keyframes).</summary>
    public void SeekTo(double seconds, bool final)
    {
        if (Player is null || !CanSeek)
        {
            return;
        }

        Position = Math.Clamp(seconds, 0, Duration);
        Player.Seek(seconds, final ? MpvPlayer.SeekMode.Exact : MpvPlayer.SeekMode.Keyframe);
    }

    /// <summary>Relative seek (keys, buttons) with OSD.</summary>
    public void SeekBy(double seconds)
    {
        if (Player is null || !CanSeek)
        {
            return;
        }

        var target = Math.Clamp(Position + seconds, 0, Duration);
        Position = target;
        Player.Seek(target);
        ShowOsd((seconds > 0 ? "+" : "−") + Math.Abs(seconds).ToString("0.#", CultureInfo.CurrentCulture) + " s   " + TimeFormat.Format(target, Duration >= 3600),
            seconds > 0 ? "IconFastForward" : "IconRewind");
    }

    [RelayCommand]
    private void SeekForward() => SeekBy(AppServices.Settings.SeekStep);

    [RelayCommand]
    private void SeekBackward() => SeekBy(-AppServices.Settings.SeekStep);

    [RelayCommand]
    private void FrameStep()
    {
        if (Player is null || !HasFile)
        {
            return;
        }

        Player.FrameStep();
        ShowOsd(Loc.T("OsdFrameForward"), "IconStepForward");
    }

    [RelayCommand]
    private void FrameBackStep()
    {
        if (Player is null || !HasFile)
        {
            return;
        }

        Player.FrameBackStep();
        ShowOsd(Loc.T("OsdFrameBack"), "IconStepBackward");
    }

    /// <summary>Jumps to a fraction of the length (keys 0 – 9).</summary>
    public void SeekToPercent(int tenth)
    {
        if (CanSeek)
        {
            SeekTo(Duration * tenth / 10.0, true);
            ShowOsd(TimeFormat.Format(Duration * tenth / 10.0, Duration >= 3600), "IconSkipNext");
        }
    }

    [RelayCommand]
    private void RestartFile()
    {
        if (HasFile)
        {
            SeekTo(0, true);
            Player?.Play();
        }
    }

    [RelayCommand]
    private async Task Previous()
    {
        // Like most players: more than 3 s into the file, "previous" first goes back to its start.
        if (Position > 3 && HasFile)
        {
            SeekTo(0, true);
            return;
        }

        if (PlayOrder == Core.Media.PlayOrders.Shuffle && _shuffle.Previous(CurrentIndex) is var back and >= 0)
        {
            await PlayIndexAsync(back);
        }
        else if (CurrentIndex > 0)
        {
            await PlayIndexAsync(CurrentIndex - 1);
        }
        else if (PlayOrder == Core.Media.PlayOrders.Linear && Files.Count > 1)
        {
            await PlayIndexAsync(Files.Count - 1);
        }
    }

    [RelayCommand]
    private async Task Next()
    {
        var next = NextIndex();
        if (next >= 0)
        {
            await PlayIndexAsync(next);
        }
    }

    /// <summary>The file after the current one: shuffle, linear (wraps around) or simply the next of the folder.</summary>
    private int NextIndex() => PlayOrder switch
    {
        Core.Media.PlayOrders.Shuffle => _shuffle.Next(Files.Count, CurrentIndex),
        Core.Media.PlayOrders.Linear when Files.Count > 1 => Core.Media.ShuffleQueue.NextLinear(Files.Count, CurrentIndex),
        _ => CurrentIndex >= 0 && CurrentIndex < Files.Count - 1 ? CurrentIndex + 1 : -1
    };

    private readonly Core.Media.ShuffleQueue _shuffle = new();

    // ------------------------------------------------------------------------------------------------ play order

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLinear), nameof(IsShuffle), nameof(HasNext), nameof(HasPrevious), nameof(RepeatActive), nameof(RepeatIcon), nameof(RepeatTip))]
    private string _playOrder = Core.Media.PlayOrders.Off;

    // ------------------------------------------------------------------------------------------------ repeat (one button)

    /// <summary>Repeat button lit: all (folder endless) or this video.</summary>
    public bool RepeatActive => IsLooping || IsLinear;

    /// <summary>Repeat all: arrows; repeat this video: arrows with "1".</summary>
    public string RepeatIcon => IsLooping ? "IconRepeatOnce" : "IconRepeat";

    public string RepeatTip => Loc.T(IsLooping ? "TipRepeatOne" : IsLinear ? "TipRepeatAll" : "TipRepeatOff");

    /// <summary>
    /// The repeat button of audio players: off → repeat all (the folder, endless) → repeat this video → off. Shuffle stays its own
    /// button (it is endless anyway); switching on "all" ends shuffle.
    /// </summary>
    [RelayCommand]
    private void CycleRepeat()
    {
        if (Player is null)
        {
            return;
        }

        if (IsLooping)
        {
            SetLoopQuiet(false);
            if (IsLinear)
            {
                PlayOrder = Core.Media.PlayOrders.Off;
                RememberOrder();
            }

            ShowOsd(Loc.T("OsdRepeatOff"), "IconRepeatOff");
        }
        else if (IsLinear)
        {
            SetLoopQuiet(true);
            ShowOsd(Loc.T("OsdLoopOn"), "IconRepeatOnce");
        }
        else
        {
            PlayOrder = Core.Media.PlayOrders.Linear;
            _shuffle.Reset(Files.Count);
            RememberOrder();
            ShowOsd(Loc.T("OsdRepeatAll"), "IconRepeat");
        }
    }

    private void SetLoopQuiet(bool loop)
    {
        Player?.SetLoop(loop);
        IsLooping = loop;
        if (AppServices.Settings.RememberPlayMode)
        {
            AppServices.Settings.Repeat = loop;
            AppServices.SaveSettings();
        }
    }

    private void RememberOrder()
    {
        if (AppServices.Settings.RememberPlayMode)
        {
            AppServices.Settings.PlayOrder = PlayOrder;
            AppServices.SaveSettings();
        }
    }

    public bool IsLinear => PlayOrder == Core.Media.PlayOrders.Linear;

    public bool IsShuffle => PlayOrder == Core.Media.PlayOrders.Shuffle;

    [RelayCommand]
    private void ToggleLinear() => SetPlayOrder(IsLinear ? Core.Media.PlayOrders.Off : Core.Media.PlayOrders.Linear);

    [RelayCommand]
    private void ToggleShuffle() => SetPlayOrder(IsShuffle ? Core.Media.PlayOrders.Off : Core.Media.PlayOrders.Shuffle);

    private void SetPlayOrder(string order)
    {
        PlayOrder = order;
        _shuffle.Reset(Files.Count);
        ShowOsd(order switch
        {
            Core.Media.PlayOrders.Linear => Loc.T("OsdLinearOn"),
            Core.Media.PlayOrders.Shuffle => Loc.T("OsdShuffleOn"),
            _ => Loc.T("OsdOrderOff")
        }, order == Core.Media.PlayOrders.Shuffle ? "IconShuffleVariant" : "IconRepeat");
        if (AppServices.Settings.RememberPlayMode)
        {
            AppServices.Settings.PlayOrder = order;
            AppServices.SaveSettings();
        }
    }

    /// <summary>Backspace: stops and closes the file – back to the start screen.</summary>
    [RelayCommand]
    private async Task CloseFile()
    {
        if (Player is null || !HasFile)
        {
            return;
        }

        StoreResume();
        if (Trim is not null && !await CloseTrimAsync())
        {
            return;
        }

        Player.Stop();
        Edit.Clear();
        ShowEdit = false;
        CurrentPath = null;
        ErrorText = null;
        IsLoading = false;
        Position = 0;
        Duration = 0;
        AudioTracks.Clear();
        SubtitleTracks.Clear();
        Chapters.Clear();
        ChapterMarks = [];
    }

    public async Task GoToAsync(int index) => await PlayIndexAsync(index);
}
