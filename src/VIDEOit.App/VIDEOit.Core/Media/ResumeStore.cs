using System.Text.Json;
using VIDEOit.Core.Files;

namespace VIDEOit.Core.Media;

/// <summary>
/// "Continue where I stopped": last position per file (positions.json in the user folder, newest first, size-limited).
/// Positions near the start or the end are not kept – the file then simply starts from the beginning. Several VIDEOit windows
/// write the same file: every save re-reads it first and merges, so parallel instances do not overwrite each other's entries.
/// </summary>
public sealed class ResumeStore
{
    public const int MaxEntries = 300;

    /// <summary>Not stored for short clips.</summary>
    public const double MinDuration = 60;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private readonly string _file;
    private readonly object _gate = new();

    public ResumeStore(string file)
    {
        _file = file;
    }

    public sealed record Entry(string Path, double Position, double Duration, DateTime Saved);

    /// <summary>Position to start at, or null (unknown, file changed size class, too close to start or end).</summary>
    public double? Get(string path)
    {
        var e = Read().FirstOrDefault(x => string.Equals(x.Path, Normalize(path), StringComparison.OrdinalIgnoreCase));
        return e is null ? null : e.Position;
    }

    /// <summary>Remembers (or forgets, when the position is not worth resuming) the position of a file.</summary>
    public void Set(string path, double position, double duration)
    {
        lock (_gate)
        using (VIDEOit.Core.Files.FileLock.Acquire(_file))
        {
            var key = Normalize(path);
            var list = Read().Where(x => !string.Equals(x.Path, key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (IsWorthResuming(position, duration))
            {
                list.Insert(0, new Entry(key, Math.Round(position, 2), Math.Round(duration, 2), DateTime.UtcNow));
            }

            if (list.Count > MaxEntries)
            {
                list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            }

            Write(list);
        }
    }

    /// <summary>A file was renamed or moved: its position goes with it.</summary>
    public void Move(string from, string to)
    {
        lock (_gate)
        using (VIDEOit.Core.Files.FileLock.Acquire(_file))
        {
            var key = Normalize(from);
            var list = Read();
            var i = list.FindIndex(x => string.Equals(x.Path, key, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                list[i] = list[i] with { Path = Normalize(to) };
                Write(list);
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        using (VIDEOit.Core.Files.FileLock.Acquire(_file))
        {
            try
            {
                File.Delete(_file);
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("ResumeStore:81", caught);
            }
        }
    }

    public int Count => Read().Count;

    /// <summary>All stored positions by path (gallery: progress bars) – one read for a whole folder.</summary>
    public IReadOnlyDictionary<string, Entry> All()
    {
        var result = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Read())
        {
            result.TryAdd(e.Path, e);
        }

        return result;
    }

    public static bool IsWorthResuming(double position, double duration) =>
        double.IsFinite(position) && double.IsFinite(duration) && duration >= MinDuration && position >= 10 && position <= duration - Math.Max(15, duration * 0.03);

    private static string Normalize(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path);
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("ResumeStore:111", caught);
            return path;
        }
    }

    private List<Entry> Read()
    {
        try
        {
            if (!File.Exists(_file))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_file), Json)?.Where(e => e?.Path is not null).ToList() ?? [];
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("ResumeStore:128", caught);
            return [];
        }
    }

    private void Write(List<Entry> list)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_file)!);
            AtomicFile.Write(_file, JsonSerializer.SerializeToUtf8Bytes(list, Json));
        }
        catch (Exception caught)
        {
            // Read-only profile: resume simply does not work.
            VIDEOit.Core.Diagnostics.Log.Debug("ResumeStore:140", caught);
        }
    }
}
