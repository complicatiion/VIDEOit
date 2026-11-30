using System.Text;

namespace VIDEOit.Core.Diagnostics;

/// <summary>
/// Small local log for error analysis: one file per day (<c>VIDEOit-yyyy-MM-dd.log</c>). Off by default (settings →
/// error analysis); normal = warnings and errors, verbose = also info and debug lines. Kept for 14 days and at most 10 MB
/// in all. No image content, no telemetry – only time, version, message and stack trace. Never throws.
/// </summary>
public static class Log
{
    public const int KeepDays = 14;
    public const long MaxTotalSize = 10 * 1024 * 1024;
    private static readonly Lock Gate = new();
    private static string? _folder;
    private static string _version = "?";

    /// <summary>Writes anything at all (switch "write log"). Until the settings are loaded nothing is written.</summary>
    public static bool Enabled { get; set; }

    /// <summary>Also info and debug lines (pause sources, mpv messages, timings).</summary>
    public static bool Verbose { get; set; }

    /// <summary>A debug line would be written – callers can skip building expensive texts.</summary>
    public static bool IsVerbose => Enabled && Verbose;
    public static string? Folder => _folder;

    /// <summary>Path of today's log file (may not exist yet).</summary>
    public static string? CurrentFile => _folder is null ? null : Path.Combine(_folder, $"VIDEOit-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Initialize(string folder, string version)
    {
        _folder = folder;
        _version = version;
        try
        {
            Directory.CreateDirectory(folder);
            Cleanup(folder);
        }
        catch (Exception)
        {
            // logging is best effort
        }
    }

    /// <summary>Old logs and reports go: older than <see cref="KeepDays"/>, then the oldest until all fit into <see cref="MaxTotalSize"/>.</summary>
    public static void Cleanup(string folder)
    {
        try
        {
            var files = Directory.EnumerateFiles(folder)
                .Where(f => IsLogFile(f))
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            var limit = DateTime.UtcNow.AddDays(-KeepDays);
            long total = 0;
            foreach (var file in files)
            {
                total += file.Length;
                if (file.LastWriteTimeUtc < limit || total > MaxTotalSize)
                {
                    TryDelete(file.FullName);
                }
            }
        }
        catch (Exception)
        {
            // best effort
        }
    }

    /// <summary>Deletes all logs and crash reports (button "delete logs"); the files of running sessions stay. Returns the count.</summary>
    public static int DeleteAll(string folder)
    {
        var count = 0;
        try
        {
            lock (Gate)
            {
                foreach (var file in Directory.EnumerateFiles(folder).Where(f => IsLogFile(f)))
                {
                    if (TryDelete(file))
                    {
                        count++;
                    }
                }
            }
        }
        catch (Exception)
        {
            // best effort
        }

        return count;
    }

    /// <summary>Daily logs and crash reports – not the session markers and mpv mirrors of running windows.</summary>
    private static bool IsLogFile(string path)
    {
        var name = Path.GetFileName(path);
        return (name.StartsWith("VIDEOit-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            || name.StartsWith("crash-", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Normal information (verbose level).</summary>
    public static void Info(string message)
    {
        if (IsVerbose)
        {
            Write("INFO", message, null);
        }
    }

    /// <summary>Details for error analysis (verbose level), e.g. who paused the video.</summary>
    public static void Debug(string message)
    {
        if (IsVerbose)
        {
            Write("DEBUG", message, null);
        }
    }

    /// <summary>An exception that was handled and is harmless, but should be visible in a verbose log.</summary>
    public static void Debug(string message, Exception exception)
    {
        if (IsVerbose)
        {
            Write("DEBUG", message + ": " + exception.GetType().Name + ": " + exception.Message, null);
        }
    }

    public static void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    /// <summary>Text of an error for the error dialog and the log (type, message, inner exceptions, stack).</summary>
    public static string Describe(Exception exception)
    {
        var sb = new StringBuilder();
        var e = exception;
        var depth = 0;
        while (e is not null && depth++ < 8)
        {
            sb.Append(e.GetType().FullName).Append(": ").AppendLine(e.Message);
            if (e.StackTrace is { } stack)
            {
                sb.AppendLine(stack);
            }

            e = e.InnerException;
            if (e is not null)
            {
                sb.AppendLine("--- inner ---");
            }
        }

        return sb.ToString();
    }

    private static void Write(string level, string message, Exception? exception)
    {
        if (!Enabled || CurrentFile is not { } file)
        {
            return;
        }

        try
        {
            var text = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ')
                .Append(level).Append(" [").Append(_version).Append(", ")
                .Append(Environment.OSVersion.VersionString).Append(", T").Append(Environment.CurrentManagedThreadId).Append("] ")
                .AppendLine(message);
            if (exception is not null)
            {
                text.Append(Describe(exception));
            }

            lock (Gate)
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxTotalSize / 2)
                {
                    return;
                }

                File.AppendAllText(file, text.ToString(), Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // logging must never break the app
        }
    }
}
