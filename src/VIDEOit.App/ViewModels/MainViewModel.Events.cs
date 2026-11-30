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
    // ------------------------------------------------------------------------------------------------ player events

    private void OnPlayerChanged(PlayerChange change)
    {
        // libmpv event thread: collect, update the UI once per dispatcher round.
        lock (_changeGate)
        {
            _pendingChanges |= change;
            if (_updatePosted)
            {
                return;
            }

            _updatePosted = true;
        }

        Dispatcher.UIThread.Post(ApplyChanges, DispatcherPriority.Background);
    }

    private void ApplyChanges()
    {
        PlayerChange changes;
        lock (_changeGate)
        {
            changes = _pendingChanges;
            _pendingChanges = PlayerChange.None;
            _updatePosted = false;
        }

        if (Player is not { } p || _disposed)
        {
            return;
        }

        if (changes.HasFlag(PlayerChange.Position) || changes.HasFlag(PlayerChange.Seeking))
        {
            if (!Host.IsSeekBarDragging())
            {
                Position = p.Position;
            }

            Trim?.OnPosition(p.Position, !p.IsPaused);

            if (AppServices.Settings.ShowRemaining)
            {
                OnPropertyChanged(nameof(DurationText));
            }
        }

        if (changes.HasFlag(PlayerChange.Duration))
        {
            Duration = p.Duration;
        }

        if (changes.HasFlag(PlayerChange.Pause) || changes.HasFlag(PlayerChange.Idle))
        {
            IsPaused = p.IsPaused || p.IsIdle;
            OnPropertyChanged(nameof(IsPlaying));
        }

        if (changes.HasFlag(PlayerChange.Volume))
        {
            // libmpv plays at most 100 %; above that the boost filter amplifies – a louder setting stays as it is.
            if (!(Volume > 100 && p.Volume >= 99.5))
            {
                Volume = p.Volume;
            }
            OnPropertyChanged(nameof(VolumeSlider));
        }

        if (changes.HasFlag(PlayerChange.Speed))
        {
            Speed = p.Speed;
            foreach (var s in SpeedItems)
            {
                s.IsSelected = Math.Abs(s.Speed - p.Speed) < 0.001;
            }
        }

        if (changes.HasFlag(PlayerChange.Loop))
        {
            IsLooping = p.IsLooping;
        }

        if (changes.HasFlag(PlayerChange.Buffering))
        {
            IsBuffering = p.IsBuffering;
        }

        if (changes.HasFlag(PlayerChange.VideoSize) || changes.HasFlag(PlayerChange.Loaded))
        {
            VideoWidth = p.VideoWidth;
            VideoHeight = p.VideoHeight;
            // Rotation flag of the file (phone videos) and edits: the filter chain follows the new file.
            Edit.ApplyPreview();
        }

        if (changes.HasFlag(PlayerChange.Tracks) || changes.HasFlag(PlayerChange.Loaded))
        {
            BuildTrackMenus();
        }

        if (changes.HasFlag(PlayerChange.Chapters) || changes.HasFlag(PlayerChange.Loaded))
        {
            BuildChapters();
        }

        if (changes.HasFlag(PlayerChange.Loaded))
        {
            IsLoading = false;
            ErrorText = null;
            Duration = p.Duration;
            if (_pendingResumeNotice is { } resumed)
            {
                _pendingResumeNotice = null;
                ShowToast(Loc.F("ToastResumed", TimeFormat.Format(resumed, p.Duration >= 3600)));
            }

            if (ShowInfo)
            {
                BuildInfo();
            }
        }

        if (changes.HasFlag(PlayerChange.EndReached))
        {
            if (p.EndReached && !_endHandled && !p.IsLooping)
            {
                _endHandled = true;
                EndOfFile?.Invoke();
                HandleEndAsync().Forget("HandleEndAsync");
            }
            else if (!p.EndReached)
            {
                _endHandled = false;
            }
        }
    }

    private async Task HandleEndAsync()
    {
        StoreResume();
        if (PlayOrder != Core.Media.PlayOrders.Off && Files.Count > 1)
        {
            var next = NextIndex();
            if (next >= 0)
            {
                await PlayIndexAsync(next);
                return;
            }
        }

        switch (AppServices.Settings.EndAction)
        {
            case EndActions.Next when CurrentIndex >= 0 && CurrentIndex < Files.Count - 1:
                await PlayIndexAsync(CurrentIndex + 1);
                break;
            case EndActions.Close:
                Host.CloseWindow();
                break;
        }
    }

    private void OnFailed(string reason)
    {
        IsLoading = false;
        ErrorText = Loc.F("ErrPlay", FileName, reason);
        VIDEOit.Core.Diagnostics.Log.Warn($"Playback failed: {CurrentPath}: {reason}");
    }

    private void BuildTrackMenus()
    {
        if (Player is null)
        {
            return;
        }

        var tracks = Player.Tracks;
        AudioTracks.Clear();
        SubtitleTracks.Clear();

        var audio = tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        foreach (var t in audio)
        {
            AudioTracks.Add(new TrackItem(t, t.Describe(LanguageName)) { IsSelected = t.IsSelected, Command = SelectAudioCommand });
        }

        if (audio.Count > 0)
        {
            AudioTracks.Add(new TrackItem(null, Loc.T("TrackOff")) { IsSelected = audio.All(t => !t.IsSelected), Command = SelectAudioCommand });
        }

        SubtitleTracks.Add(new TrackItem(null, Loc.T("TrackOff")) { IsSelected = tracks.All(t => t.Kind != TrackKind.Subtitle || !t.IsSelected), Command = SelectSubtitleCommand });
        foreach (var t in tracks.Where(t => t.Kind == TrackKind.Subtitle))
        {
            SubtitleTracks.Add(new TrackItem(t, t.Describe(LanguageName)) { IsSelected = t.IsSelected, Command = SelectSubtitleCommand });
        }

        IsAudioOnly = Player.IsLoaded && !tracks.Any(t => t.Kind == TrackKind.Video && !t.IsImage);
        OnPropertyChanged(nameof(HasAudioTracks));
        OnPropertyChanged(nameof(ShowAudioTrackButton));
    }

    private void BuildChapters()
    {
        if (Player is null)
        {
            return;
        }

        var list = Player.Chapters;
        if (Chapters.Count != list.Count || Chapters.Select(c => c.Time).Where((t, i) => Math.Abs(t - list[i].Time) > 0.001).Any())
        {
            Chapters.Clear();
            for (var i = 0; i < list.Count; i++)
            {
                var title = string.IsNullOrWhiteSpace(list[i].Title) ? Loc.F("ChapterN", i + 1) : list[i].Title;
                Chapters.Add(new ChapterItem(i, TimeFormat.Format(list[i].Time, Duration >= 3600) + "  " + title, list[i].Time) { Command = GoToChapterCommand });
            }

            ChapterMarks = list.Select(c => c.Time).ToList();
            OnPropertyChanged(nameof(HasChapters));
        }
    }

    /// <summary>"deu" → "Deutsch" (in the UI language), unknown codes stay as they are.</summary>
    private static string? LanguageName(string code)
    {
        try
        {
            var culture = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
                .FirstOrDefault(c => string.Equals(c.ThreeLetterISOLanguageName, code, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(c.TwoLetterISOLanguageName, code, StringComparison.OrdinalIgnoreCase));
            if (culture is null || culture.Name.Length == 0)
            {
                return null;
            }

            var native = culture.NativeName;
            return native.Length > 0 ? char.ToUpper(native[0], culture) + native[1..] : null;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("MainViewModel:2131", caught);
            return null;
        }
    }

    // ------------------------------------------------------------------------------------------------ info panel

    public void BuildInfo()
    {
        InfoRows.Clear();
        if (Player is not { } p || CurrentPath is null)
        {
            return;
        }

        void Header(string key) => InfoRows.Add(new InfoRow(Loc.T(key), "", IsHeader: true));
        void Row(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                InfoRows.Add(new InfoRow(Loc.T(key), value));
            }
        }

        var info = new FileInfo(CurrentPath);
        Header("InfoFile");
        Row("InfoName", info.Name);
        Row("InfoFolder", info.DirectoryName);
        if (info.Exists)
        {
            Row("InfoSize", Loc.Size(info.Length));
            Row("InfoModified", info.LastWriteTime.ToString("g", Loc.Culture));
        }

        Row("InfoContainer", p.GetString("file-format"));
        if (p.Duration > 0)
        {
            Row("InfoDuration", TimeFormat.FormatPrecise(p.Duration));
            if (info.Exists)
            {
                Row("InfoBitrate", TimeFormat.Bitrate(info.Length * 8 / p.Duration));
            }
        }

        var video = p.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video && t.IsSelected && !t.IsImage);
        if (video is not null)
        {
            Header("InfoVideo");
            Row("InfoCodec", p.GetString("video-codec") ?? video.Codec);
            var w = p.GetLong("video-params/w") ?? video.Width;
            var h = p.GetLong("video-params/h") ?? video.Height;
            if (w > 0 && h > 0)
            {
                Row("InfoResolution", $"{w} × {h}");
            }

            if (p.VideoWidth > 0 && p.VideoHeight > 0 && (p.VideoWidth != w || p.VideoHeight != h))
            {
                Row("InfoDisplaySize", $"{p.VideoWidth} × {p.VideoHeight}");
            }

            if (p.GetDouble("container-fps") is { } fps and > 0)
            {
                Row("InfoFps", fps.ToString("0.###", Loc.Culture));
            }

            Row("InfoPixelFormat", p.GetString("video-params/pixelformat"));
            Row("InfoColor", string.Join(" · ", new[] { p.GetString("video-params/colormatrix"), p.GetString("video-params/primaries"), p.GetString("video-params/gamma") }
                .Where(x => !string.IsNullOrWhiteSpace(x) && x != "auto")));
            if (p.GetDouble("video-bitrate") is { } vb and > 0)
            {
                Row("InfoVideoBitrate", TimeFormat.Bitrate(vb));
            }

            var hw = p.GetString("hwdec-current");
            Row("InfoDecoder", string.IsNullOrEmpty(hw) || hw == "no"
                ? Loc.T(_hardwareFallback ? "InfoDecoderFallback" : "InfoDecoderSoftware")
                : Loc.F("InfoDecoderHardware", hw));
        }

        var audio = p.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && t.IsSelected);
        if (audio is not null)
        {
            Header("InfoAudio");
            Row("InfoCodec", p.GetString("audio-codec") ?? audio.Codec);
            var channels = p.GetLong("audio-params/channel-count") ?? audio.Channels;
            Row("InfoChannels", channels > 0 ? channels.ToString(CultureInfo.InvariantCulture) : null);
            var rate = p.GetLong("audio-params/samplerate") ?? audio.SampleRate;
            Row("InfoSampleRate", rate > 0 ? (rate / 1000.0).ToString("0.#", Loc.Culture) + " kHz" : null);
            if (p.GetDouble("audio-bitrate") is { } ab and > 0)
            {
                Row("InfoAudioBitrate", TimeFormat.Bitrate(ab));
            }

            if (audio.Language is { Length: > 0 } lang)
            {
                Row("InfoLanguage", LanguageName(lang) ?? lang);
            }
        }

        Header("InfoTracks");
        Row("InfoTrackCount", Loc.F("InfoTrackCountValue",
            p.Tracks.Count(t => t.Kind == TrackKind.Video && !t.IsImage), p.Tracks.Count(t => t.Kind == TrackKind.Audio), p.Tracks.Count(t => t.Kind == TrackKind.Subtitle)));
        if (p.Chapters.Count > 0)
        {
            Row("InfoChapters", p.Chapters.Count.ToString(CultureInfo.InvariantCulture));
        }

        if (AppServices.Settings.AdvancedTools)
        {
            Header("InfoTechnical");
            Row("InfoRenderer", Host?.RendererName);
            Row("InfoDropped", Loc.F("InfoDroppedValue", p.GetLong("frame-drop-count") ?? 0, p.GetLong("decoder-frame-drop-count") ?? 0));
            if (p.GetDouble("estimated-vf-fps") is { } efps and > 0)
            {
                Row("InfoActualFps", efps.ToString("0.00", Loc.Culture));
            }

            if (p.GetDouble("demuxer-cache-duration") is { } cache and > 0)
            {
                Row("InfoCache", cache.ToString("0.0", Loc.Culture) + " s");
            }

            Row("InfoLibmpv", $"{LibraryVersion} · {Path.GetFileName(MpvPlayer.LibraryPath)}");
            Row("InfoFfmpeg", FfmpegTool.Locate() is { } ffmpeg ? Path.GetFileName(ffmpeg) : Loc.T("InfoFfmpegMissing"));
            Row("InfoSession", AppServices.IsRemoteSession ? Loc.T("SessionRemote") : Loc.T("SessionLocal"));
        }
    }

    // ------------------------------------------------------------------------------------------------ messages

    public void ShowToast(string text, bool error = false)
    {
        if (error)
        {
            VIDEOit.Core.Diagnostics.Log.Warn(text); // error toasts also go to the log (support)
        }

        if (IsKiosk)
        {
            // Nothing pops up over the kiosk screen (errors are in the log).
            return;
        }

        Toast = text;
        ToastIsError = error;
        _toastTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(3.5), DispatcherPriority.Background, (_, _) =>
        {
            Toast = null;
            _toastTimer?.Stop();
        });
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(error ? 6 : 3.5);
        _toastTimer.Start();
    }

    public void ShowOsd(string? text, string? icon)
    {
        if (!AppServices.Settings.ShowOsd || IsKiosk)
        {
            return;
        }

        Osd = text;
        OsdIcon = icon;
        OnPropertyChanged(nameof(HasOsd));
        _osdTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1.2), DispatcherPriority.Background, (_, _) =>
        {
            Osd = null;
            OsdIcon = null;
            OnPropertyChanged(nameof(HasOsd));
            _osdTimer?.Stop();
        });
        _osdTimer.Stop();
        _osdTimer.Start();
    }

    public bool HasOsd => Osd is not null || OsdIcon is not null;

    private string? _appliedDecoding;
    private int _appliedSubtitleScale = -1;

    private void OnSettingsChanged()
    {
        ApplyMute();
        Equalizer.Reload();
        OnPropertyChanged(nameof(MaxVolume));
        OnPropertyChanged(nameof(ShowEqualizerButton));
        foreach (var name in (string[])[nameof(ShowEditButton), nameof(ShowTrimButton), nameof(ShowConvertButton), nameof(ShowStillButton),
                     nameof(ShowNewWindowButton), nameof(ShowPipButton), nameof(ShowSpeedButton), nameof(ShowAudioTrackButton), nameof(ShowSubtitleButton)])
        {
            OnPropertyChanged(name);
        }

        RefreshPlaylistPill();
        if (Volume > MaxVolume)
        {
            SetVolume(MaxVolume, osd: false);
        }
        else
        {
            ApplyAudio();
        }

        OnPropertyChanged(nameof(DurationText));
        if (Player is not { } p)
        {
            return;
        }

        // Only what really changed: setting hwdec again would re-create the decoder (a visible hiccup).
        var s = AppServices.Settings;
        if (s.SubtitleScale != _appliedSubtitleScale)
        {
            _appliedSubtitleScale = s.SubtitleScale;
            p.SetSubtitleScale(s.SubtitleScale);
        }

        if (_appliedDecoding is null)
        {
            _appliedDecoding = s.HardwareDecoding;
        }
        else if (s.HardwareDecoding != _appliedDecoding)
        {
            _appliedDecoding = s.HardwareDecoding;
            p.SetHardwareDecoding(s.HardwareDecoding != HardwareModes.Off && !SafeMode.IsOn, AppServices.UseSoftwareVideo);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        StoreResumeNow();
        Trim?.Dispose();
        _disposed = true;
        _resumeTimer?.Stop();
        _infoTimer?.Stop();
        AppServices.SettingsChanged -= OnSettingsChanged;
    }

    /// <summary>On close: synchronously (the process ends right after).</summary>
    private void StoreResumeNow()
    {
        if (Player is { IsLoaded: true } p && CurrentPath is not null && AppServices.Settings.ResumePlayback)
        {
            AppServices.Resume.Set(CurrentPath, p.EndReached ? p.Duration : p.Position, p.Duration);
        }
    }
}
