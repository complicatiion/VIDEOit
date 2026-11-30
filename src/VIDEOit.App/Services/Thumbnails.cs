using Avalonia.Media.Imaging;
using VIDEOit.Core.Diagnostics;
using Avalonia.Threading;
using VIDEOit.Core.Gallery;
using VIDEOit.Engine.Mpv;

namespace VIDEOit.App.Services;

/// <summary>
/// Thumbnails for gallery and filmstrip: memory (small LRU of decoded bitmaps) → SQLite cache → ffmpeg.exe.
/// <list type="bullet">
/// <item>Newest requests first (what scrolled into view last), at most two ffmpeg processes at a time.</item>
/// <item>A tile that is no longer visible cancels its request; nothing is decoded for it.</item>
/// <item>Files without a picture (broken, audio) are remembered for the session and not tried again.</item>
/// </list>
/// </summary>
public static class Thumbnails
{
    public const int Width = 320;
    private const int MemoryLimit = 400;
    private static readonly object Gate = new();
    private static readonly LinkedList<Job> Queue = new();
    private static readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Image)>> MemoryIndex = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<(string Key, Bitmap Image)> Memory = new();
    private static readonly HashSet<string> Failed = new(StringComparer.OrdinalIgnoreCase);
    private static ThumbnailStore? _store;
    private static int _running;
    private static int _sinceTrim;

    private sealed class Job(string path, long size, DateTime modified, Action<Bitmap?> done, CancellationToken token)
    {
        public string Path { get; } = path;
        public long Size { get; } = size;
        public DateTime Modified { get; } = modified;
        public Action<Bitmap?> Done { get; } = done;
        public CancellationToken Token { get; } = token;
    }

    public static ThumbnailStore Store
    {
        get
        {
            lock (Gate)
            {
                return _store ??= new ThumbnailStore(Path.Combine(AppServices.Paths.Cache, "thumbnails.db"));
            }
        }
    }

    private static string Key(string path, long size, DateTime modified) => $"{path}|{size}|{modified.Ticks}";

    /// <summary>Bitmap from memory without any work, or null.</summary>
    public static Bitmap? Peek(string path, long size, DateTime modified)
    {
        lock (Gate)
        {
            if (MemoryIndex.TryGetValue(Key(path, size, modified), out var node))
            {
                Memory.Remove(node);
                Memory.AddFirst(node);
                return node.Value.Image;
            }

            return null;
        }
    }

    /// <summary>Requests a thumbnail; <paramref name="done"/> runs on the UI thread (null = no picture). Cancel with the token.</summary>
    public static void Request(string path, long size, DateTime modified, Action<Bitmap?> done, CancellationToken token)
    {
        if (Peek(path, size, modified) is { } ready)
        {
            done(ready);
            return;
        }

        lock (Gate)
        {
            if (Failed.Contains(path))
            {
                done(null);
                return;
            }

            Queue.AddFirst(new Job(path, size, modified, done, token));
        }

        Pump();
    }

    private static void Pump()
    {
        while (true)
        {
            Job? next;
            lock (Gate)
            {
                if (_running >= 2)
                {
                    return;
                }

                next = null;
                while (Queue.First is { } first)
                {
                    Queue.RemoveFirst();
                    if (!first.Value.Token.IsCancellationRequested)
                    {
                        next = first.Value;
                        break;
                    }
                }

                if (next is null)
                {
                    return;
                }

                _running++;
            }

            Task.Run(() => RunAsync(next)).Forget("thumbnail job");
        }
    }

    private static async Task RunAsync(Job r)
    {
        Bitmap? image = null;
        try
        {
            var cached = Store.Get(r.Path, r.Size, r.Modified);
            if (cached is null && !r.Token.IsCancellationRequested)
            {
                cached = await FfmpegFrames.ThumbnailAsync(r.Path, Width, r.Token).ConfigureAwait(false);
                if (cached is not null)
                {
                    Store.Put(r.Path, r.Size, r.Modified, cached);
                    if (Interlocked.Increment(ref _sinceTrim) % 200 == 0)
                    {
                        Store.Trim(AppServices.Settings.ThumbnailCacheMB * 1024L * 1024L);
                    }
                }
                else if (!r.Token.IsCancellationRequested)
                {
                    lock (Gate)
                    {
                        Failed.Add(r.Path);
                    }
                }
            }

            if (cached is not null)
            {
                using var stream = new MemoryStream(cached.Jpeg);
                image = new Bitmap(stream);
                Remember(Key(r.Path, r.Size, r.Modified), image);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            VIDEOit.Core.Diagnostics.Log.Warn($"Thumbnail {r.Path}: {e.Message}");
        }
        finally
        {
            lock (Gate)
            {
                _running--;
            }

            Pump();
        }

        if (!r.Token.IsCancellationRequested)
        {
            Dispatcher.UIThread.Post(() => r.Done(image));
        }
    }

    private static void Remember(string key, Bitmap image)
    {
        lock (Gate)
        {
            if (MemoryIndex.ContainsKey(key))
            {
                return;
            }

            MemoryIndex[key] = Memory.AddFirst((key, image));
            // Old bitmaps are only dropped from the index – a tile still showing one keeps it alive (no dispose under its feet).
            while (Memory.Count > MemoryLimit && Memory.Last is { } last)
            {
                Memory.RemoveLast();
                MemoryIndex.Remove(last.Value.Key);
            }
        }
    }

    /// <summary>Drops the in-memory bitmaps (after parts of the cache were removed).</summary>
    public static void ForgetMemory()
    {
        lock (Gate)
        {
            Memory.Clear();
            MemoryIndex.Clear();
        }
    }

    /// <summary>Empties memory and the SQLite cache.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Memory.Clear();
            MemoryIndex.Clear();
            Failed.Clear();
        }

        Store.Clear();
    }
}
