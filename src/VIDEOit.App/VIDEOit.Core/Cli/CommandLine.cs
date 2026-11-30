using VIDEOit.Core.Media;

namespace VIDEOit.Core.Cli;

public enum CliAction
{
    /// <summary>No file: show an empty player window (or bring the reused one to the front).</summary>
    Activate,
    Open
}

/// <summary>
/// Parsed command line (Explorer, "Open with", context menu, scripts):
/// <code>
/// VIDEOit.exe "file" ["more files"]       open (further files become the playlist of this window)
/// VIDEOit.exe --new-window "file"         always a new window, even with "reuse window" switched on
/// VIDEOit.exe --reuse "file"              hand the file to the running window
/// VIDEOit.exe --start 1:23 "file"         start position (seconds, m:ss or h:mm:ss)
/// VIDEOit.exe --paused / --mute / --fullscreen
/// VIDEOit.exe --trim "file"               open with the trim bar
/// VIDEOit.exe --info "file"               open with the info panel (Explorer "Details")
/// </code>
/// </summary>
public sealed record CommandLine(CliAction Action, IReadOnlyList<string> Files)
{
    public bool NewWindow { get; init; }

    public bool Reuse { get; init; }

    /// <summary>Start position in seconds.</summary>
    public double? Start { get; init; }

    public bool Paused { get; init; }

    public bool Mute { get; init; }

    public bool FullScreen { get; init; }

    /// <summary>Open with the trim bar (Explorer "Trim …").</summary>
    public bool Trim { get; init; }

    /// <summary>Open with the info panel (Explorer "Details").</summary>
    public bool Info { get; init; }

    /// <summary>Full screen in the work area, the taskbar stays usable (--fullscreen-taskbar).</summary>
    public bool FullScreenTaskbar { get; init; }

    /// <summary>Kiosk mode (--kiosk): full screen, topmost, kiosk source from the settings (or the given file/folder).</summary>
    public bool Kiosk { get; init; }

    /// <summary>Converter job window for the files (--convert, Explorer "Convert …").</summary>
    public bool Convert { get; init; }

    /// <summary>Converter preset (--preset web|mail|hevc|h264|mp3|aac|opus|flac|gif|webp).</summary>
    public string? Preset { get; init; }

    /// <summary>Save a still frame of each file next to it, no window (--still, Explorer "Save still frame").</summary>
    public bool Still { get; init; }

    /// <summary>Started by Windows at sign-in (--autostart).</summary>
    public bool Autostart { get; init; }

    /// <summary>Safe mode: software output, no hardware decoding, no animations (--safe).</summary>
    public bool Safe { get; init; }

    /// <summary>Unknown or invalid arguments (shown to the user, logged).</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var files = new List<string>();
        var errors = new List<string>();
        bool newWindow = false, reuse = false, paused = false, mute = false, fullScreen = false, trim = false, info = false, safe = false, fullTaskbar = false, kiosk = false, autostart = false, convert = false, still = false;
        string? preset = null;
        double? start = null;

        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(a))
                {
                    files.Add(a);
                }

                continue;
            }

            switch (a.ToLowerInvariant())
            {
                case "--new-window":
                    newWindow = true;
                    break;
                case "--reuse":
                    reuse = true;
                    break;
                case "--start":
                    if (i + 1 < args.Count && TimeFormat.TryParse(args[i + 1], out var s))
                    {
                        start = s;
                        i++;
                    }
                    else
                    {
                        errors.Add(a);
                    }

                    break;
                case "--paused":
                    paused = true;
                    break;
                case "--mute":
                    mute = true;
                    break;
                case "--fullscreen":
                    fullScreen = true;
                    break;
                case "--trim":
                    trim = true;
                    break;
                case "--info":
                    info = true;
                    break;
                case "--activate":
                    break;
                case "--safe":
                    safe = true;
                    break;
                case "--fullscreen-taskbar":
                    fullTaskbar = true;
                    break;
                case "--kiosk":
                    kiosk = true;
                    break;
                case "--autostart":
                    autostart = true;
                    break;
                case "--convert":
                    convert = true;
                    break;
                case "--still":
                    still = true;
                    break;
                case "--preset" when i + 1 < args.Count:
                    preset = args[++i].ToLowerInvariant();
                    break;
                default:
                    errors.Add(a);
                    break;
            }
        }

        if (newWindow)
        {
            reuse = false;
        }

        return new CommandLine(files.Count == 0 ? CliAction.Activate : CliAction.Open, files)
        {
            NewWindow = newWindow,
            Reuse = reuse,
            Start = start,
            Paused = paused,
            Mute = mute,
            FullScreen = fullScreen,
            Trim = trim,
            Info = info,
            Safe = safe,
            FullScreenTaskbar = fullTaskbar,
            Kiosk = kiosk,
            Autostart = autostart,
            Convert = convert,
            Preset = preset,
            Still = still,
            Errors = errors
        };
    }

    /// <summary>Arguments for forwarding to the running instance (paths made absolute against the caller's folder).</summary>
    public static IReadOnlyList<string> Absolutize(IReadOnlyList<string> args, string currentDirectory)
    {
        var result = new List<string>(args.Count);
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                result.Add(a);
                if ((string.Equals(a, "--start", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--preset", StringComparison.OrdinalIgnoreCase)) &&
                    i + 1 < args.Count)
                {
                    result.Add(args[++i]);
                }

                continue;
            }

            try
            {
                result.Add(Path.GetFullPath(a, currentDirectory));
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("CommandLine:203", caught);
                result.Add(a);
            }
        }

        return result;
    }
}
