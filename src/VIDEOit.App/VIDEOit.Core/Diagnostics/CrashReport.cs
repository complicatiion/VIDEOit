using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace VIDEOit.Core.Diagnostics;

/// <summary>
/// Crash reports: the last libmpv log lines are kept in a ring buffer and mirrored to a small per-process file every few seconds,
/// and a marker file says "this process is running". A managed crash writes a report right away; a native crash (libmpv abort)
/// leaves the marker behind – the next start turns marker and mirror into a report. Only local files, no telemetry.
/// </summary>
public sealed class CrashReport
{
    public const int Capacity = 200;

    /// <summary>Switch "crash reports" (on by default): off = no marker, no mirror, no report – the ring stays in memory only.</summary>
    public static bool Enabled { get; set; } = true;

    private readonly string _folder;
    private readonly int _pid;
    private readonly Lock _gate = new();
    private readonly Queue<string> _lines = new(Capacity);
    private long _changes;
    private long _flushed;

    public CrashReport(string folder, int? pid = null)
    {
        _folder = folder;
        _pid = pid ?? Environment.ProcessId;
    }

    public string MarkerFile => Path.Combine(_folder, $"running-{_pid}.marker");

    public string MirrorFile => Path.Combine(_folder, $"mpv-{_pid}.log");

    /// <summary>Last lines (oldest first).</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }
    }

    public void Add(string line)
    {
        var stamped = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + line;
        lock (_gate)
        {
            if (_lines.Count >= Capacity)
            {
                _lines.Dequeue();
            }

            _lines.Enqueue(stamped);
            _changes++;
        }
    }

    /// <summary>Start of the session: marker with version and start time.</summary>
    public void Begin(string version)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(MarkerFile, $"{version}\n{DateTime.Now:O}\n");
        }
        catch (Exception)
        {
            // best effort
        }
    }

    /// <summary>Clean end: marker and mirror are removed.</summary>
    public void End()
    {
        TryDelete(MarkerFile);
        TryDelete(MirrorFile);
    }

    /// <summary>Writes the ring to the mirror file when something changed since the last call.</summary>
    public void Flush()
    {
        if (!Enabled)
        {
            return;
        }

        string[] lines;
        lock (_gate)
        {
            if (_changes == _flushed)
            {
                return;
            }

            _flushed = _changes;
            lines = [.. _lines];
        }

        try
        {
            File.WriteAllLines(MirrorFile, lines);
        }
        catch (Exception)
        {
            // best effort
        }
    }

    /// <summary>Managed crash: report with the exception and the libmpv lines; returns its path.</summary>
    public string? Write(string version, Exception? exception, string? context = null) =>
        WriteReport(_folder, version, exception is null ? context ?? "" : Log.Describe(exception), Lines);

    /// <summary>
    /// Markers of processes that are gone: each becomes a report (with its mirrored libmpv lines). Returns the new reports;
    /// markers of running VIDEOit windows are left alone.
    /// </summary>
    public static IReadOnlyList<string> CollectAbandoned(string folder, int ownPid)
    {
        var reports = new List<string>();
        try
        {
            if (!Directory.Exists(folder))
            {
                return reports;
            }

            foreach (var marker in Directory.EnumerateFiles(folder, "running-*.marker"))
            {
                var name = Path.GetFileNameWithoutExtension(marker);
                if (!int.TryParse(name["running-".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid == ownPid ||
                    IsVideoitRunning(pid))
                {
                    continue;
                }

                var info = SafeRead(marker);
                var version = info.Split('\n')[0];
                var mirror = Path.Combine(folder, $"mpv-{pid}.log");
                var lines = File.Exists(mirror) ? File.ReadAllLines(mirror) : [];
                var text = $"The process {pid} ended without closing (native crash, killed or power loss).\nStarted: {info.Split('\n').ElementAtOrDefault(1)}";
                if (WriteReport(folder, version, text, lines) is { } report)
                {
                    reports.Add(report);
                }

                TryDelete(marker);
                TryDelete(mirror);
            }
        }
        catch (Exception e)
        {
            Log.Warn("Crash report collect", e);
        }

        return reports;
    }

    public static string? WriteReport(string folder, string version, string details, IReadOnlyList<string> mpvLines)
    {
        if (!Enabled)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
            var sb = new StringBuilder();
            sb.AppendLine("VIDEOit crash report");
            sb.AppendLine($"Version: {version}");
            sb.AppendLine($"Time:    {DateTime.Now:O}");
            sb.AppendLine($"OS:      {Environment.OSVersion} ({(Environment.Is64BitProcess ? "x64" : "x86")}), .NET {Environment.Version}");
            sb.AppendLine();
            sb.AppendLine(details.TrimEnd());
            sb.AppendLine();
            sb.AppendLine($"--- last libmpv messages ({mpvLines.Count}) ---");
            foreach (var line in mpvLines)
            {
                sb.AppendLine(line);
            }

            File.WriteAllText(file, sb.ToString());
            Prune(folder);
            return file;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>At most 10 reports are kept.</summary>
    private static void Prune(string folder)
    {
        foreach (var old in Directory.EnumerateFiles(folder, "crash-*.log").OrderByDescending(f => f, StringComparer.Ordinal).Skip(10))
        {
            TryDelete(old);
        }
    }

    private static bool IsVideoitRunning(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited && p.ProcessName.StartsWith("VIDEOit", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string SafeRead(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception)
        {
            return "?";
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception)
        {
            // best effort
        }
    }
}
