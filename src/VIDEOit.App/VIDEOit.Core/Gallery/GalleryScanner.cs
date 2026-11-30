using VIDEOit.Core.Files;
using VIDEOit.Core.Media;

namespace VIDEOit.Core.Gallery;

/// <summary>A sub-folder tile: name and up to four videos for its preview.</summary>
public sealed record GalleryFolder(string Path, string Name, IReadOnlyList<MediaFileInfo> Previews, int VideoCount, bool CountCapped);

/// <summary>Content of one gallery level: sub-folders (with videos somewhere below) and the videos of the folder itself.</summary>
public sealed record GalleryLevel(string Path, IReadOnlyList<GalleryFolder> Folders, IReadOnlyList<MediaFileInfo> Videos);

/// <summary>Reads gallery levels. Only metadata (no media file is opened); every folder is read once, deep trees stop early.</summary>
public static class GalleryScanner
{
    /// <summary>Counting stops here – a folder with more videos shows "1000+".</summary>
    public const int CountLimit = 1000;

    private static readonly EnumerationOptions Flat = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        RecurseSubdirectories = false
    };

    private static readonly EnumerationOptions Deep = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        RecurseSubdirectories = true
    };

    /// <summary>
    /// One level of <paramref name="folder"/>. With <paramref name="subFolders"/> the sub-folders that contain videos (at any depth)
    /// become tiles; without, only the videos of the folder itself are listed.
    /// </summary>
    public static GalleryLevel Scan(string folder, bool subFolders, string sortMode, bool descending, bool includeAudio, CancellationToken token = default)
    {
        var videos = FolderScanner.Scan(folder, sortMode, descending, includeAudio, token);
        var folders = new List<GalleryFolder>();
        if (subFolders)
        {
            IEnumerable<DirectoryInfo> dirs;
            try
            {
                dirs = new DirectoryInfo(folder).EnumerateDirectories("*", Flat).ToList();
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                dirs = [];
            }

            foreach (var dir in dirs.OrderBy(d => d.Name, NaturalComparer.Instance))
            {
                // Cancelled: stop quietly (no exception through the thread pool – the caller drops the result).
                if (token.IsCancellationRequested)
                {
                    break;
                }

                if (Describe(dir, includeAudio, token) is { } tile)
                {
                    folders.Add(tile);
                }
            }
        }

        return new GalleryLevel(folder, folders, videos);
    }

    /// <summary>Tile of a sub-folder, or null when there is no video in it (at any depth).</summary>
    public static GalleryFolder? Describe(DirectoryInfo dir, bool includeAudio, CancellationToken token = default)
    {
        var previews = new List<MediaFileInfo>(4);
        var count = 0;
        try
        {
            // The folder's own videos first (nicer previews), then the ones below.
            foreach (var options in new[] { Flat, Deep })
            {
                foreach (var file in dir.EnumerateFiles("*", options))
                {
                    if (token.IsCancellationRequested)
                    {
                        return null;
                    }

                    if (options == Deep && string.Equals(file.DirectoryName, dir.FullName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!SupportedFormats.IsPlayable(file.Name, includeAudio))
                    {
                        continue;
                    }

                    count++;
                    if (previews.Count < 4 && SupportedFormats.IsPlayable(file.Name, false))
                    {
                        previews.Add(new MediaFileInfo(file.FullName, file.Name, file.Length, file.LastWriteTime));
                    }

                    if (count >= CountLimit)
                    {
                        return new GalleryFolder(dir.FullName, dir.Name, previews, count, true);
                    }
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return count == 0 ? null : new GalleryFolder(dir.FullName, dir.Name, previews, count, false);
    }
}
