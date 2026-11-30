using System.Globalization;
using VIDEOit.Core.Diagnostics;
using System.Runtime.InteropServices;
using VIDEOit.Core.Media;

namespace VIDEOit.Engine.Mpv;

/// <summary>Start options of a player (from the settings; some can be changed later through the properties).</summary>
public sealed class PlayerOptions
{
    /// <summary>Hardware decoding (GPU). Off = CPU only.</summary>
    public bool HardwareDecoding { get; init; } = true;

    /// <summary>The frames go to the software renderer: hardware decoding then uses the copy-back variants.</summary>
    public bool SoftwareOutput { get; init; }

    public int Volume { get; init; } = 80;

    public bool Mute { get; init; }

    /// <summary>Demuxer read-ahead in MB.</summary>
    public int CacheMB { get; init; } = 64;

    public bool AutoLoadSubtitles { get; init; } = true;

    /// <summary>"de,en" – preferred languages (ISO 639 codes).</summary>
    public string AudioLanguages { get; init; } = "";

    public string SubtitleLanguages { get; init; } = "";

    public int SubtitleScale { get; init; } = 100;

    /// <summary>
    /// Video output driver; null = libmpv render API (the window draws the frames – files wait until a render context is attached).
    /// "null" decodes without showing anything (tests).
    /// </summary>
    public string? VideoOutput { get; init; }

    /// <summary>Audio output driver; null = libmpv default (WASAPI on Windows). "null" for tests and headless runs.</summary>
    public string? AudioOutput { get; init; }

    /// <summary>libmpv messages from this level on go to <see cref="MpvPlayer.LogMessage"/> ("warn", "info", "v"; null = none).</summary>
    public string? LogLevel { get; init; } = "error";
}

[Flags]
public enum PlayerChange
{
    None = 0,
    Position = 1,
    Duration = 2,
    Pause = 4,
    Volume = 8,
    Mute = 16,
    Tracks = 32,
    VideoSize = 64,
    Speed = 128,
    Loaded = 256,
    EndReached = 512,
    Idle = 1024,
    Buffering = 2048,
    Loop = 4096,
    Seeking = 8192,
    Error = 16384,
    Chapters = 32768
}

public sealed record Chapter(string Title, double Time);

/// <summary>
/// One libmpv instance (one per window). Thread-safe: commands may come from any thread; <see cref="Changed"/> is raised on the
/// event thread of this player – the UI marshals to its own thread. libmpv runs with an empty configuration: no user scripts,
/// no youtube-dl, no OSC, no input bindings – VIDEOit owns all input and never reaches out to a network service by itself.
/// </summary>
public sealed class MpvPlayer : IDisposable
{
    private const ulong IdTimePos = 1, IdDuration = 2, IdPause = 3, IdVolume = 4, IdMute = 5, IdTracks = 6, IdDw = 7, IdDh = 8, IdSpeed = 9,
        IdIdle = 10, IdCache = 11, IdLoop = 12, IdSeeking = 13, IdEof = 14, IdChapters = 15, IdChapter = 16;

    private readonly object _gate = new();
    private readonly Thread _eventThread;
    private IntPtr _ctx;
    private volatile bool _disposed;
    private double _lastPositionRaise = double.NaN;
    private readonly bool _needsRender;
    private bool _renderAttached;
    private (string Path, double? Start, bool Paused)? _pendingOpen;
    private volatile bool _seekPending;

    public MpvPlayer(PlayerOptions? options = null)
    {
        options ??= new PlayerOptions();
        _needsRender = string.IsNullOrWhiteSpace(options.VideoOutput);
        _ctx = MpvNative.Create();
        if (_ctx == IntPtr.Zero)
        {
            throw new InvalidOperationException("mpv_create failed");
        }

        // Before mpv_initialize: these are options, not properties.
        var hw = !options.HardwareDecoding ? "no" : HwdecList(options.SoftwareOutput);
        var cache = Math.Clamp(options.CacheMB, 8, 2048);
        var settings = new List<(string, string)>
        {
            ("config", "no"),
            ("load-scripts", "no"),
            ("ytdl", "no"),
            // Local files only: the shipped GPL build of libmpv/FFmpeg has network protocols – VIDEOit never uses them.
            // FFmpeg may open nothing but files from inside a container or playlist (no http/rtmp/… from an .m3u8, .ffconcat …).
            ("demuxer-lavf-o", "protocol_whitelist=[file,crypto,data]"),
            ("stream-lavf-o", "protocol_whitelist=[file,crypto,data]"),
            ("load-unsafe-playlists", "no"),
            // Rotation is never done by the video output: libmpv's software renderer aborts the process on rotated frames
            // (assertion in mp_image_crop) – phone videos on terminal servers. VIDEOit turns the picture with a filter instead
            // (FileRotation + edits, see VideoAdjustments.PreviewFilters).
            ("video-rotate", "no"),
            ("osc", "no"),
            ("input-default-bindings", "no"),
            ("input-vo-keyboard", "no"),
            ("input-cursor", "no"),
            ("terminal", "no"),
            ("msg-level", "all=warn"),
            ("vo", string.IsNullOrWhiteSpace(options.VideoOutput) ? "libmpv" : options.VideoOutput),
            ("hwdec", hw),
            ("keep-open", "yes"),
            ("idle", "yes"),
            ("osd-level", "0"),
            ("audio-client-name", "VIDEOit"),
            // mpv itself never amplifies: more than 100 % is a gain filter in the audio chain, followed by a limiter (AudioEffects).
            ("volume-max", "100"),
            ("volume", Math.Clamp(options.Volume, 0, 100).ToString(CultureInfo.InvariantCulture)),
            ("mute", options.Mute ? "yes" : "no"),
            ("demuxer-max-bytes", cache + "MiB"),
            ("demuxer-max-back-bytes", Math.Max(4, cache / 4) + "MiB"),
            ("sub-auto", options.AutoLoadSubtitles ? "fuzzy" : "no"),
            ("sub-scale", (Math.Clamp(options.SubtitleScale, 50, 300) / 100.0).ToString(CultureInfo.InvariantCulture)),
            ("screenshot-format", "png"),
            ("screenshot-png-compression", "6"),
            ("hr-seek", "default"),
            ("save-position-on-quit", "no"),
            ("resume-playback", "no")
        };
        if (!string.IsNullOrWhiteSpace(options.AudioOutput))
        {
            settings.Add(("ao", options.AudioOutput));
        }

        if (!string.IsNullOrWhiteSpace(options.AudioLanguages))
        {
            settings.Add(("alang", options.AudioLanguages));
        }

        if (!string.IsNullOrWhiteSpace(options.SubtitleLanguages))
        {
            settings.Add(("slang", options.SubtitleLanguages));
        }

        foreach (var (name, value) in settings)
        {
            // Unknown options (older/newer libmpv) are skipped, never fatal.
            MpvNative.SetOptionString(_ctx, name, value);
        }

        var init = MpvNative.Initialize(_ctx);
        if (init < 0)
        {
            MpvNative.TerminateDestroy(_ctx);
            _ctx = IntPtr.Zero;
            throw new InvalidOperationException("mpv_initialize failed: " + MpvNative.Error(init));
        }

        if (options.LogLevel is { } level)
        {
            MpvNative.RequestLogMessages(_ctx, level);
        }

        Observe(IdTimePos, "time-pos", MpvNative.FormatDouble);
        Observe(IdDuration, "duration", MpvNative.FormatDouble);
        Observe(IdPause, "pause", MpvNative.FormatFlag);
        Observe(IdVolume, "volume", MpvNative.FormatDouble);
        Observe(IdMute, "mute", MpvNative.FormatFlag);
        Observe(IdTracks, "track-list", MpvNative.FormatNone);
        Observe(IdDw, "dwidth", MpvNative.FormatInt64);
        Observe(IdDh, "dheight", MpvNative.FormatInt64);
        Observe(IdSpeed, "speed", MpvNative.FormatDouble);
        Observe(IdIdle, "idle-active", MpvNative.FormatFlag);
        Observe(IdCache, "paused-for-cache", MpvNative.FormatFlag);
        Observe(IdLoop, "loop-file", MpvNative.FormatString);
        Observe(IdSeeking, "seeking", MpvNative.FormatFlag);
        Observe(IdEof, "eof-reached", MpvNative.FormatFlag);
        Observe(IdChapters, "chapter-list", MpvNative.FormatNone);
        Observe(IdChapter, "chapter", MpvNative.FormatInt64);

        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "mpv events" };
        _eventThread.Start();
    }

    /// <summary>True when libmpv can be loaded (version text), otherwise the reason.</summary>
    public static bool TryLoad(out string version, out string? error)
    {
        try
        {
            var v = MpvNative.ClientApiVersion();
            version = $"{v >> 16}.{v & 0xFFFF}";
            error = null;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            version = "";
            var dll = System.IO.Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "libmpv-2.dll" : "libmpv.so.2");
            error = e switch
            {
                EntryPointNotFoundException => $"{dll}: not a libmpv 2.x library ({e.Message})",
                BadImageFormatException => $"{dll}: wrong architecture – a 64-bit build is needed",
                _ when File.Exists(dll) => $"{dll} exists, but a library it needs (FFmpeg, libplacebo, libass …) is missing or blocked – copy all DLLs of the build. ({e.Message})",
                _ => $"{dll} not found. Fetch the engine with build\\deps\\fetch-deps.ps1 (or build/deps/fetch-deps.cmd) – it lands in build/native/win-x64."
            };
            return false;
        }
    }

    /// <summary>Where libmpv was loaded from (info panel).</summary>
    public static string? LibraryPath => MpvNative.LoadedFrom;

    internal IntPtr Handle => _ctx;

    public bool IsDisposed => _disposed;

    /// <summary>Raised on the event thread with what changed.</summary>
    public event Action<PlayerChange>? Changed;

    /// <summary>The file could not be played (reason text from libmpv).</summary>
    public event Action<string>? Failed;

    /// <summary>libmpv log line (level, prefix, text) – only with <see cref="PlayerOptions.LogLevel"/>.</summary>
    public event Action<string, string, string>? LogMessage;

    // ------------------------------------------------------------------------------------------ state (event thread writes)
    public string? Path { get; private set; }

    public double Position { get; private set; }

    public double Duration { get; private set; }

    public bool IsPaused { get; private set; }

    public double Volume { get; private set; }

    public bool IsMuted { get; private set; }

    public double Speed { get; private set; } = 1;

    public bool IsIdle { get; private set; } = true;

    public bool IsLoaded { get; private set; }

    public bool IsBuffering { get; private set; }

    public bool IsSeeking { get; private set; }

    public bool IsLooping { get; private set; }

    public bool EndReached { get; private set; }

    public int VideoWidth { get; private set; }

    public int VideoHeight { get; private set; }

    public int CurrentChapter { get; private set; } = -1;

    public IReadOnlyList<MediaTrack> Tracks { get; private set; } = [];

    public IReadOnlyList<Chapter> Chapters { get; private set; } = [];

    public string? LastError { get; private set; }

    public bool HasVideo => Tracks.Any(t => t.Kind == TrackKind.Video && t.IsSelected && !t.IsImage);

    // ------------------------------------------------------------------------------------------ commands
    /// <summary>Opens a local file (or UNC path). <paramref name="start"/> in seconds; <paramref name="paused"/> shows the first frame only.</summary>
    public void Open(string path, double? start = null, bool paused = false)
    {
        if (_disposed)
        {
            return;
        }

        if (!IsLocalPath(path))
        {
            // URLs and mpv protocol prefixes (http://, lavf://, av://, memory:// …) are never opened.
            LastError = "Only local files and network shares (UNC) can be played.";
            Raise(PlayerChange.Error);
            Failed?.Invoke(LastError);
            return;
        }

        path = System.IO.Path.GetFullPath(path);
        LastError = null;
        Path = path;
        IsLoaded = false;
        EndReached = false;
        _seekPending = false;
        lock (_gate)
        {
            if (_needsRender && !_renderAttached)
            {
                // libmpv would disable the video of this file without a render context: open once the window's surface exists.
                _pendingOpen = (path, start, paused);
                return;
            }

            _pendingOpen = null;
        }

        // "start" and "pause" apply to the next loadfile (mpv 0.33 … 0.40 all accept this form).
        MpvNative.SetPropertyString(_ctx, "start", start is > 0 ? start.Value.ToString("0.###", CultureInfo.InvariantCulture) : "none");
        RequestPause(paused, "open " + System.IO.Path.GetFileName(path));
        MpvNative.RunCommand(_ctx, "loadfile", path, "replace");
    }

    /// <summary>A drive path, UNC path or relative file path – never a URL or an mpv protocol prefix.</summary>
    public static bool IsLocalPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && !path.Contains("://", StringComparison.Ordinal) && path != "-"
        && !path.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    public void Stop()
    {
        lock (_gate)
        {
            _pendingOpen = null;
        }

        Command("stop");
    }

    /// <summary>A render context now draws this player's video: a file opened before that starts now.</summary>
    internal void OnRenderAttached()
    {
        (string Path, double? Start, bool Paused)? pending;
        lock (_gate)
        {
            _renderAttached = true;
            pending = _pendingOpen;
            _pendingOpen = null;
        }

        if (pending is { } p)
        {
            Open(p.Path, p.Start, p.Paused);
        }
    }

    /// <summary>
    /// The render context was freed. When another one is attached later (renderer switch, OpenGL fallback), call
    /// <see cref="Reload"/>: libmpv dropped the video output of the running file.
    /// </summary>
    internal void OnRenderDetached()
    {
        lock (_gate)
        {
            _renderAttached = false;
        }
    }

    /// <summary>Opens the current file again at the current position (after a renderer change).</summary>
    public void Reload()
    {
        if (Path is { } path && IsLoaded)
        {
            // The requested state, not the reported one: right after opening the report may still be the previous file's.
            VIDEOit.Core.Diagnostics.Log.Debug("Reload after a video output change: " + System.IO.Path.GetFileName(path));
            Open(path, Position, EffectivePaused);
        }
    }

    /// <summary>A file is waiting for the render context (tests, diagnostics).</summary>
    public bool IsWaitingForRender
    {
        get
        {
            lock (_gate)
            {
                return _pendingOpen is not null;
            }
        }
    }

    /// <summary>
    /// The pause state this player last asked for and when. libmpv reports the real state a moment later; until then
    /// <see cref="IsPaused"/> may still show the previous file's state.
    /// </summary>
    private bool _requestedPause;
    private long _requestedAt;

    /// <summary>
    /// Pause state for decisions right after a command (toggle, reload): the requested one for one second, then the reported
    /// one (libmpv also pauses by itself at the end with keep-open).
    /// </summary>
    public bool EffectivePaused => Environment.TickCount64 - Interlocked.Read(ref _requestedAt) < 1000 ? _requestedPause : IsPaused;

    private void RequestPause(bool paused, string source)
    {
        _requestedPause = paused;
        Interlocked.Exchange(ref _requestedAt, Environment.TickCount64);
        if (VIDEOit.Core.Diagnostics.Log.IsVerbose)
        {
            VIDEOit.Core.Diagnostics.Log.Debug($"Pause request: {(paused ? "pause" : "play")} ({source})");
        }

        SetFlag("pause", paused);
    }

    public void Play()
    {
        if (EndReached && !IsLooping)
        {
            // At the end (keep-open): play starts over.
            Seek(0, SeekMode.Exact);
        }

        RequestPause(false, "play");
    }

    public void Pause() => RequestPause(true, "pause");

    public void TogglePause()
    {
        if (EffectivePaused)
        {
            Play();
        }
        else
        {
            Pause();
        }
    }

    public enum SeekMode
    {
        /// <summary>Fast, to the nearest keyframe (dragging the seek bar).</summary>
        Keyframe,

        /// <summary>Frame exact (release, keyboard).</summary>
        Exact
    }

    public void Seek(double seconds, SeekMode mode = SeekMode.Exact)
    {
        if (!double.IsFinite(seconds))
        {
            return;
        }

        seconds = Math.Max(0, Duration > 0 ? Math.Min(seconds, Duration) : seconds);
        _seekPending = true;
        Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), mode == SeekMode.Exact ? "absolute+exact" : "absolute+keyframes");
    }

    public void SeekRelative(double seconds, bool exact = true)
    {
        _seekPending = true;
        Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), exact ? "relative+exact" : "relative+keyframes");
    }

    /// <summary>A seek was sent and playback has not restarted yet.</summary>
    public bool IsSeekPending => _seekPending;

    /// <summary>Next frame. libmpv ignores a frame step while a seek is still running – it is sent once the seek is done.</summary>
    public void FrameStep() => AfterSeek("frame-step");

    public void FrameBackStep() => AfterSeek("frame-back-step");

    private void AfterSeek(string command)
    {
        if (!_seekPending)
        {
            Command(command);
            return;
        }

        Task.Run(async () =>
        {
            for (var i = 0; i < 100 && _seekPending && !_disposed; i++)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }

            Command(command);
        }).Forget("seek after pending");
    }

    /// <summary>Output volume 0 – 100 %; louder is done by the audio chain (<see cref="SetAudioFilters"/>).</summary>
    public void SetVolume(double percent) => SetDouble("volume", Math.Clamp(percent, 0, 100));

    /// <summary>Replaces the user audio filter chain ("" = none). False when libmpv rejects it.</summary>
    public bool SetAudioFilters(string chain) => !_disposed && MpvNative.SetPropertyString(_ctx, "af", chain) >= 0;

    /// <summary>
    /// Sends a runtime command to a labelled audio filter (e.g. gain of an equalizer band) without rebuilding the chain.
    /// <paramref name="target"/> is the ffmpeg filter name inside the label ("all" fails when a helper filter of the graph does not
    /// know the command).
    /// </summary>
    public bool AudioFilterCommand(string label, string command, string argument, string target) =>
        !_disposed && MpvNative.RunCommand(_ctx, "af-command", label, command, argument, target) >= 0;

    /// <summary>Replaces the user video filter chain ("" = none).</summary>
    public bool SetVideoFilters(string chain) => !_disposed && MpvNative.SetPropertyString(_ctx, "vf", chain) >= 0;

    /// <summary>Rotation flag of the file (clockwise degrees; phone videos), applied by VIDEOit's filter chain.</summary>
    public int FileRotation => (int)(GetLong("video-dec-params/rotate") ?? GetLong("current-tracks/video/demux-rotation") ?? 0);

    /// <summary>Display size of the decoded picture (square pixels, rotation of the file applied) or null.</summary>
    public (int Width, int Height)? DisplaySize =>
        GetLong("video-params/dw") is { } w and > 0 && GetLong("video-params/dh") is { } h and > 0 ? ((int)w, (int)h) : null;

    /// <summary>Storage size of the decoded picture (the pixels a crop filter works on) or null.</summary>
    public (int Width, int Height)? StorageSize =>
        GetLong("video-params/w") is { } w and > 0 && GetLong("video-params/h") is { } h and > 0 ? ((int)w, (int)h) : null;

    public void SetMute(bool mute) => SetFlag("mute", mute);

    public void SetSpeed(double speed) => SetDouble("speed", Math.Clamp(speed, 0.1, 8));

    public void SetLoop(bool loop) => SetString("loop-file", loop ? "inf" : "no");

    /// <summary>Audio delay in seconds (positive = audio later).</summary>
    public void SetAudioDelay(double seconds) => SetDouble("audio-delay", Math.Clamp(seconds, -10, 10));

    /// <summary>Subtitle delay in seconds (positive = subtitles later).</summary>
    public void SetSubtitleDelay(double seconds) => SetDouble("sub-delay", Math.Clamp(seconds, -30, 30));

    private double _abA = double.NaN;
    private double _abB = double.NaN;
    private long _abJump;

    /// <summary>
    /// A-B repeat: both points set = playback jumps frame exact back to A at B; null clears a point. Done here instead of libmpv's
    /// ab-loop, whose jump lands on the keyframe before A.
    /// </summary>
    public void SetAbLoop(double? a, double? b)
    {
        _abA = a ?? double.NaN;
        _abB = b ?? double.NaN;
    }

    public double? AbLoopA => double.IsNaN(_abA) ? null : _abA;

    public double? AbLoopB => double.IsNaN(_abB) ? null : _abB;

    /// <summary>Audio track id, or null for no sound.</summary>
    public void SelectAudio(int? id) => SetString("aid", id?.ToString(CultureInfo.InvariantCulture) ?? "no");

    /// <summary>Subtitle track id, or null to hide subtitles.</summary>
    public void SelectSubtitle(int? id) => SetString("sid", id?.ToString(CultureInfo.InvariantCulture) ?? "no");

    public void AddSubtitle(string path) => Command("sub-add", path, "select");

    public void SetSubtitleScale(int percent) => SetDouble("sub-scale", Math.Clamp(percent, 50, 300) / 100.0);

    public void SetChapter(int index) => SetString("chapter", index.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Saves the current frame (video only, without subtitles) as PNG or JPG. Right after opening or seeking libmpv may not have
    /// a decoded frame yet – it is asked again a few times. Returns false when it still refused. Call off the UI thread.
    /// </summary>
    public bool Screenshot(string path)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (_disposed)
            {
                return false;
            }

            if (MpvNative.RunCommand(_ctx, "screenshot-to-file", path, "video") >= 0)
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    /// <summary>Changes hardware decoding while playing (takes effect at once).</summary>
    public void SetHardwareDecoding(bool on, bool softwareOutput) => SetString("hwdec", !on ? "no" : HwdecList(softwareOutput));

    private static readonly Lazy<bool> HasCuda = new(() =>
        OperatingSystem.IsWindows() && File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "nvcuda.dll")));

    /// <summary>
    /// Hardware decoders to try. On Windows without an NVIDIA driver CUDA is left out (libmpv would try it after d3d11va/dxva2
    /// failed and log "Cannot load nvcuda.dll"); elsewhere libmpv's safe automatic list.
    /// </summary>
    public static string HwdecList(bool copy)
    {
        if (!OperatingSystem.IsWindows())
        {
            return copy ? "auto-copy-safe" : "auto-safe";
        }

        var cuda = HasCuda.Value;
        return copy
            ? "d3d11va-copy,dxva2-copy" + (cuda ? ",nvdec-copy" : "")
            : "d3d11va,dxva2,d3d11va-copy,dxva2-copy" + (cuda ? ",nvdec,nvdec-copy" : "");
    }

    /// <summary>Reads any property as text (info panel); null when not available.</summary>
    public string? GetString(string name)
    {
        if (_disposed)
        {
            return null;
        }

        var p = MpvNative.GetPropertyString(_ctx, name);
        if (p == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return MpvNative.Utf8(p);
        }
        finally
        {
            MpvNative.Free(p);
        }
    }

    public unsafe double? GetDouble(string name)
    {
        if (_disposed)
        {
            return null;
        }

        double v;
        return MpvNative.GetProperty(_ctx, name, MpvNative.FormatDouble, &v) >= 0 ? v : null;
    }

    public unsafe long? GetLong(string name)
    {
        if (_disposed)
        {
            return null;
        }

        long v;
        return MpvNative.GetProperty(_ctx, name, MpvNative.FormatInt64, &v) >= 0 ? v : null;
    }

    private void Command(params string[] args)
    {
        if (!_disposed)
        {
            MpvNative.RunCommand(_ctx, args);
        }
    }

    private unsafe void SetFlag(string name, bool value)
    {
        if (_disposed)
        {
            return;
        }

        var v = value ? 1 : 0;
        MpvNative.SetProperty(_ctx, name, MpvNative.FormatFlag, &v);
    }

    private unsafe void SetDouble(string name, double value)
    {
        if (!_disposed)
        {
            MpvNative.SetProperty(_ctx, name, MpvNative.FormatDouble, &value);
        }
    }

    private void SetString(string name, string value)
    {
        if (!_disposed)
        {
            MpvNative.SetPropertyString(_ctx, name, value);
        }
    }

    private void Observe(ulong id, string name, int format) => MpvNative.ObserveProperty(_ctx, id, name, format);

    // ------------------------------------------------------------------------------------------ events
    private unsafe void EventLoop()
    {
        while (!_disposed)
        {
            var e = MpvNative.WaitEvent(_ctx, 0.5);
            if (_disposed)
            {
                break;
            }

            if (e == null || e->EventId == MpvNative.EventNone)
            {
                continue;
            }

            try
            {
                HandleEvent(e);
            }
            catch (Exception ex)
            {
                // A faulty subscriber must not stop the event loop (the player would freeze).
                VIDEOit.Core.Diagnostics.Log.Error("mpv event handler", ex);
            }

            if (e->EventId == MpvNative.EventShutdown)
            {
                break;
            }
        }
    }

    private unsafe void HandleEvent(MpvNative.Event* e)
    {
        switch (e->EventId)
        {
            case MpvNative.EventPropertyChange:
                OnProperty(e->ReplyUserdata, (MpvNative.EventProperty*)e->Data);
                break;
            case MpvNative.EventFileLoaded:
                // Tracks and chapters first: whoever sees IsLoaded can rely on them.
                ReadTracks();
                ReadChapters();
                LastError = null;
                // "start" must not apply to the next file opened by another path (playlist, reload).
                MpvNative.SetPropertyString(_ctx, "start", "none");
                IsLoaded = true;
                Raise(PlayerChange.Loaded | PlayerChange.Tracks | PlayerChange.Chapters);
                break;
            case MpvNative.EventPlaybackRestart:
                _seekPending = false;
                break;
            case MpvNative.EventEndFile:
            {
                var end = (MpvNative.EndFileData*)e->Data;
                if (end->Reason == MpvNative.EndFileError)
                {
                    IsLoaded = false;
                    LastError = MpvNative.Error(end->Error);
                    Raise(PlayerChange.Error);
                    Failed?.Invoke(LastError);
                }

                break;
            }
            case MpvNative.EventLogMessage:
            {
                var log = (MpvNative.EventLog*)e->Data;
                LogMessage?.Invoke(MpvNative.Utf8(log->Level), MpvNative.Utf8(log->Prefix), MpvNative.Utf8(log->Text).TrimEnd());
                break;
            }
        }
    }

    private unsafe void OnProperty(ulong id, MpvNative.EventProperty* p)
    {
        var has = p->Format != MpvNative.FormatNone && p->Data != IntPtr.Zero;
        double D() => has && p->Format == MpvNative.FormatDouble ? *(double*)p->Data : 0;
        bool F() => has && p->Format == MpvNative.FormatFlag && *(int*)p->Data != 0;
        long L() => has && p->Format == MpvNative.FormatInt64 ? *(long*)p->Data : 0;

        switch (id)
        {
            case IdTimePos:
            {
                Position = has ? D() : 0;
                if (!double.IsNaN(_abB) && !double.IsNaN(_abA) && Position >= _abB && !IsSeeking && Environment.TickCount64 - _abJump > 150)
                {
                    _abJump = Environment.TickCount64;
                    Seek(_abA);
                }
                // Every change while paused or seeking (frame steps, scrubbing), otherwise at most ~20 times a second while playing.
                if (IsPaused || IsSeeking || double.IsNaN(_lastPositionRaise) || Math.Abs(Position - _lastPositionRaise) >= 0.05 || !has)
                {
                    _lastPositionRaise = Position;
                    Raise(PlayerChange.Position);
                }

                break;
            }
            case IdDuration:
                Duration = has ? D() : 0;
                Raise(PlayerChange.Duration);
                break;
            case IdPause:
                IsPaused = F();
                if (VIDEOit.Core.Diagnostics.Log.IsVerbose)
                {
                    VIDEOit.Core.Diagnostics.Log.Debug($"libmpv reports pause = {IsPaused}{(IsPaused != _requestedPause ? " (not requested by VIDEOit – end of file or libmpv)" : "")}");
                }

                // A frame step un-pauses for one frame: its small position change may have been thinned out – report it now.
                Raise(PlayerChange.Pause | PlayerChange.Position);
                break;
            case IdVolume:
                Volume = D();
                Raise(PlayerChange.Volume);
                break;
            case IdMute:
                IsMuted = F();
                Raise(PlayerChange.Mute);
                break;
            case IdTracks:
                ReadTracks();
                Raise(PlayerChange.Tracks);
                break;
            case IdDw:
                VideoWidth = (int)L();
                Raise(PlayerChange.VideoSize);
                break;
            case IdDh:
                VideoHeight = (int)L();
                Raise(PlayerChange.VideoSize);
                break;
            case IdSpeed:
                Speed = has ? D() : 1;
                Raise(PlayerChange.Speed);
                break;
            case IdIdle:
                IsIdle = F();
                if (IsIdle)
                {
                    IsLoaded = false;
                }

                Raise(PlayerChange.Idle);
                break;
            case IdCache:
                IsBuffering = F();
                Raise(PlayerChange.Buffering);
                break;
            case IdLoop:
            {
                var text = has && p->Format == MpvNative.FormatString ? MpvNative.Utf8(*(IntPtr*)p->Data) : "no";
                IsLooping = text is not ("no" or "" or "0");
                Raise(PlayerChange.Loop);
                break;
            }
            case IdSeeking:
                IsSeeking = F();
                Raise(PlayerChange.Seeking);
                break;
            case IdEof:
                EndReached = F();
                Raise(PlayerChange.EndReached);
                break;
            case IdChapters:
                ReadChapters();
                Raise(PlayerChange.Chapters);
                break;
            case IdChapter:
                CurrentChapter = has ? (int)L() : -1;
                Raise(PlayerChange.Chapters);
                break;
        }
    }

    private void ReadTracks() => Tracks = TrackList.Parse(GetString("track-list"));

    private void ReadChapters()
    {
        var list = new List<Chapter>();
        try
        {
            if (GetString("chapter-list") is { Length: > 2 } json)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                foreach (var c in doc.RootElement.EnumerateArray())
                {
                    var time = c.TryGetProperty("time", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.Number ? t.GetDouble() : 0;
                    var title = c.TryGetProperty("title", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String ? n.GetString() : null;
                    list.Add(new Chapter(title ?? "", time));
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        Chapters = list;
    }

    private void Raise(PlayerChange change) => Changed?.Invoke(change);

    // ------------------------------------------------------------------------------------------ lifetime
    /// <summary>
    /// Stops playback and frees libmpv. Free the render context first (<see cref="SoftwareRenderContext"/> /
    /// <see cref="OpenGlRenderContext"/>) – libmpv requires that order.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed || _ctx == IntPtr.Zero)
            {
                return;
            }

            _disposed = true;
            MpvNative.Wakeup(_ctx);
            if (Thread.CurrentThread != _eventThread)
            {
                _eventThread.Join(2000);
            }

            MpvNative.TerminateDestroy(_ctx);
            _ctx = IntPtr.Zero;
        }
    }
}
