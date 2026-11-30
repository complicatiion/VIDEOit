using System.Text.Json;
using VIDEOit.Core.Files;

namespace VIDEOit.Core.Media;

/// <summary>
/// Videos watched to the end (watched.json in the user folder, newest first, size-limited). Shared by all windows: every change
/// re-reads the file and merges, like <see cref="ResumeStore"/>.
/// </summary>
public sealed class WatchedStore
{
    public const int MaxEntries = 5000;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private readonly string _file;
    private readonly object _gate = new();

    public WatchedStore(string file) => _file = file;

    /// <summary>A file counts as watched from this share of its length on (end credits are skipped).</summary>
    public static bool IsWatched(double position, double duration) =>
        double.IsFinite(position) && double.IsFinite(duration) && duration > 0 && position >= duration * 0.92;

    public void Mark(string path, bool watched = true)
    {
        lock (_gate)
        using (VIDEOit.Core.Files.FileLock.Acquire(_file))
        {
            var key = Normalize(path);
            var list = Read().Where(p => !string.Equals(p, key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (watched)
            {
                list.Insert(0, key);
            }

            if (list.Count > MaxEntries)
            {
                list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            }

            Write(list);
        }
    }

    /// <summary>A file was renamed or moved: the mark goes with it.</summary>
    public void Move(string from, string to)
    {
        if (Contains(from))
        {
            Mark(from, false);
            Mark(to);
        }
    }

    public bool Contains(string path) => All().Contains(Normalize(path));

    public HashSet<string> All() => new(Read(), StringComparer.OrdinalIgnoreCase);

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
                VIDEOit.Core.Diagnostics.Log.Debug("WatchedStore:66", caught);
            }
        }
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("WatchedStore:79", caught);
            return path;
        }
    }

    private List<string> Read()
    {
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_file), Json) ?? [] : [];
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("WatchedStore:91", caught);
            return [];
        }
    }

    private void Write(List<string> list)
    {
        try
        {
            AtomicFile.Write(_file, System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(list, Json)));
        }
        catch (Exception e)
        {
            Diagnostics.Log.Warn("watched.json: " + e.Message);
        }
    }
}
