using Microsoft.Data.Sqlite;

namespace VIDEOit.Core.Gallery;

/// <summary>A cached thumbnail: JPEG bytes and what was learnt about the file while making it.</summary>
public sealed record CachedThumbnail(byte[] Jpeg, double Duration, int Width, int Height);

/// <summary>Thumbnails of one folder in the cache (cache viewer).</summary>
public sealed record CacheFolder(string Folder, int Count, long Bytes, DateTime LastUsed);

/// <summary>
/// Thumbnail cache of the gallery and the filmstrip: one SQLite file in the local (non-roaming) cache folder.
/// <list type="bullet">
/// <item>Key: full path + size + modification time – a changed file gets a new thumbnail, a moved file simply a new entry.</item>
/// <item>WAL mode and a busy timeout: several VIDEOit windows (processes) read and write at the same time.</item>
/// <item>Size limit: least recently used entries are removed first (<see cref="Trim"/>).</item>
/// </list>
/// Every method catches database errors and behaves like an empty cache – a broken cache never breaks the player.
/// </summary>
public sealed class ThumbnailStore : IDisposable
{
    private static int _initialized;
    private readonly string _connectionString;
    private readonly object _gate = new();
    private SqliteConnection? _connection;
    private bool _broken;

    public ThumbnailStore(string file)
    {
        File = file;
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_e_sqlite3());
        }

        _connectionString = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Private, Pooling = false }.ToString();
    }

    public string File { get; }

    private SqliteConnection? Open()
    {
        if (_broken)
        {
            return null;
        }

        if (_connection is not null)
        {
            return _connection;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            var c = new SqliteConnection(_connectionString);
            c.Open();
            Exec(c, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=3000;");
            Exec(c, """
                CREATE TABLE IF NOT EXISTS thumbs (
                  path TEXT NOT NULL COLLATE NOCASE,
                  size INTEGER NOT NULL,
                  mtime INTEGER NOT NULL,
                  duration REAL NOT NULL,
                  width INTEGER NOT NULL,
                  height INTEGER NOT NULL,
                  image BLOB NOT NULL,
                  used INTEGER NOT NULL,
                  PRIMARY KEY (path, size, mtime));
                CREATE INDEX IF NOT EXISTS thumbs_used ON thumbs(used);
                """);
            _connection = c;
            return c;
        }
        catch (Exception e)
        {
            Diagnostics.Log.Warn($"Thumbnail cache unavailable ({File}): {e.Message}");
            _broken = true;
            return null;
        }
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Ticks(DateTime time) => time.ToUniversalTime().Ticks / TimeSpan.TicksPerSecond;

    private static long Now => DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;

    public CachedThumbnail? Get(string path, long size, DateTime modified)
    {
        lock (_gate)
        {
            try
            {
                if (Open() is not { } c)
                {
                    return null;
                }

                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT image, duration, width, height FROM thumbs WHERE path=$p AND size=$s AND mtime=$m";
                cmd.Parameters.AddWithValue("$p", path);
                cmd.Parameters.AddWithValue("$s", size);
                cmd.Parameters.AddWithValue("$m", Ticks(modified));
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    return null;
                }

                var result = new CachedThumbnail((byte[])r[0], r.GetDouble(1), r.GetInt32(2), r.GetInt32(3));
                r.Close();
                using var touch = c.CreateCommand();
                touch.CommandText = "UPDATE thumbs SET used=$u WHERE path=$p AND size=$s AND mtime=$m";
                touch.Parameters.AddWithValue("$u", Now);
                touch.Parameters.AddWithValue("$p", path);
                touch.Parameters.AddWithValue("$s", size);
                touch.Parameters.AddWithValue("$m", Ticks(modified));
                touch.ExecuteNonQuery();
                return result;
            }
            catch (Exception e)
            {
                Diagnostics.Log.Warn("Thumbnail cache read: " + e.Message);
                return null;
            }
        }
    }

    public void Put(string path, long size, DateTime modified, CachedThumbnail thumb)
    {
        lock (_gate)
        {
            try
            {
                if (Open() is not { } c)
                {
                    return;
                }

                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    DELETE FROM thumbs WHERE path=$p;
                    INSERT INTO thumbs (path, size, mtime, duration, width, height, image, used) VALUES ($p, $s, $m, $d, $w, $h, $i, $u);
                    """;
                cmd.Parameters.AddWithValue("$p", path);
                cmd.Parameters.AddWithValue("$s", size);
                cmd.Parameters.AddWithValue("$m", Ticks(modified));
                cmd.Parameters.AddWithValue("$d", thumb.Duration);
                cmd.Parameters.AddWithValue("$w", thumb.Width);
                cmd.Parameters.AddWithValue("$h", thumb.Height);
                cmd.Parameters.AddWithValue("$i", thumb.Jpeg);
                cmd.Parameters.AddWithValue("$u", Now);
                cmd.ExecuteNonQuery();
            }
            catch (Exception e)
            {
                Diagnostics.Log.Warn("Thumbnail cache write: " + e.Message);
            }
        }
    }

    /// <summary>Bytes of all cached images.</summary>
    public long TotalBytes()
    {
        lock (_gate)
        {
            try
            {
                if (Open() is not { } c)
                {
                    return 0;
                }

                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT COALESCE(SUM(LENGTH(image)), 0) FROM thumbs";
                return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("ThumbnailStore:184", caught);
                return 0;
            }
        }
    }

    public int Count()
    {
        lock (_gate)
        {
            try
            {
                if (Open() is not { } c)
                {
                    return 0;
                }

                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM thumbs";
                return Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception caught)
            {
                VIDEOit.Core.Diagnostics.Log.Debug("ThumbnailStore:206", caught);
                return 0;
            }
        }
    }

    /// <summary>Removes the least recently used thumbnails until the cache is below <paramref name="maxBytes"/> (90 % of it).</summary>
    public void Trim(long maxBytes)
    {
        var total = TotalBytes();
        if (total <= maxBytes)
        {
            return;
        }

        lock (_gate)
        {
            try
            {
                if (Open() is not { } c)
                {
                    return;
                }

                var target = (long)(maxBytes * 0.9);
                var remove = new List<(string, long, long)>();
                using (var cmd = c.CreateCommand())
                {
                    cmd.CommandText = "SELECT path, size, mtime, LENGTH(image) FROM thumbs ORDER BY used ASC";
                    using var r = cmd.ExecuteReader();
                    while (total > target && r.Read())
                    {
                        remove.Add((r.GetString(0), r.GetInt64(1), r.GetInt64(2)));
                        total -= r.GetInt64(3);
                    }
                }

                using var tx = c.BeginTransaction();
                foreach (var (p, s, m) in remove)
                {
                    using var del = c.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM thumbs WHERE path=$p AND size=$s AND mtime=$m";
                    del.Parameters.AddWithValue("$p", p);
                    del.Parameters.AddWithValue("$s", s);
                    del.Parameters.AddWithValue("$m", m);
                    del.ExecuteNonQuery();
                }

                tx.Commit();
                Exec(c, "PRAGMA wal_checkpoint(TRUNCATE);");
            }
            catch (Exception e)
            {
                Diagnostics.Log.Warn("Thumbnail cache trim: " + e.Message);
            }
        }
    }

    /// <summary>Cache viewer: thumbnails per folder (count, bytes, last use), largest first.</summary>
    public IReadOnlyList<CacheFolder> Folders()
    {
        var map = new Dictionary<string, (int Count, long Bytes, long Used)>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            try
            {
                if (Open() is not { } c)
                {
                    return [];
                }

                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT path, LENGTH(image), used FROM thumbs";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var folder = Path.GetDirectoryName(r.GetString(0)) ?? "";
                    map.TryGetValue(folder, out var e);
                    map[folder] = (e.Count + 1, e.Bytes + r.GetInt64(1), Math.Max(e.Used, r.GetInt64(2)));
                }
            }
            catch (Exception e)
            {
                Diagnostics.Log.Warn("Thumbnail cache folders: " + e.Message);
                return [];
            }
        }

        return map.Select(kv => new CacheFolder(kv.Key, kv.Value.Count, kv.Value.Bytes,
                new DateTime(kv.Value.Used * TimeSpan.TicksPerSecond, DateTimeKind.Utc).ToLocalTime()))
            .OrderByDescending(f => f.Bytes).ToList();
    }

    /// <summary>Removes the thumbnails of the videos directly in <paramref name="folder"/>.</summary>
    public int RemoveFolder(string folder)
    {
        lock (_gate)
        {
            try
            {
                if (Open() is not { } c)
                {
                    return 0;
                }

                var paths = new List<string>();
                using (var cmd = c.CreateCommand())
                {
                    cmd.CommandText = "SELECT DISTINCT path FROM thumbs WHERE path LIKE $p ESCAPE '^'";
                    cmd.Parameters.AddWithValue("$p", folder.TrimEnd('\\', '/').Replace("^", "^^").Replace("%", "^%").Replace("_", "^_") + "%");
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var path = r.GetString(0);
                        if (string.Equals(Path.GetDirectoryName(path), folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                        {
                            paths.Add(path);
                        }
                    }
                }

                using var tx = c.BeginTransaction();
                foreach (var path in paths)
                {
                    using var del = c.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM thumbs WHERE path=$p";
                    del.Parameters.AddWithValue("$p", path);
                    del.ExecuteNonQuery();
                }

                tx.Commit();
                Exec(c, "PRAGMA wal_checkpoint(TRUNCATE);");
                return paths.Count;
            }
            catch (Exception e)
            {
                Diagnostics.Log.Warn("Thumbnail cache remove folder: " + e.Message);
                return 0;
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            try
            {
                if (Open() is { } c)
                {
                    Exec(c, "DELETE FROM thumbs; PRAGMA wal_checkpoint(TRUNCATE); VACUUM;");
                }
            }
            catch (Exception e)
            {
                Diagnostics.Log.Warn("Thumbnail cache clear: " + e.Message);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _connection?.Dispose();
            _connection = null;
        }
    }
}
