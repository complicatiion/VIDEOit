using VIDEOit.Core.Media;
using VIDEOit.Core.Settings;

namespace VIDEOit.Core.Files;

public sealed record MediaFileInfo(string Path, string Name, long Size, DateTime Modified)
{
    public string Extension => System.IO.Path.GetExtension(Path);
}

/// <summary>Lists the videos (and optionally audio files) of a folder in the chosen order – previous/next file in the player.</summary>
public static class FolderScanner
{
    public static List<MediaFileInfo> Scan(string folder, string sortMode, bool descending, bool includeAudio = false, CancellationToken token = default)
    {
        var list = new List<MediaFileInfo>();
        IEnumerable<FileInfo> files;
        try
        {
            files = new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                RecurseSubdirectories = false
            });
        }
        catch (Exception) when (token.IsCancellationRequested is false)
        {
            return list;
        }

        try
        {
            foreach (var file in files)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                if (SupportedFormats.IsPlayable(file.Name, includeAudio))
                {
                    list.Add(new MediaFileInfo(file.FullName, file.Name, file.Length, file.LastWriteTime));
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        Sort(list, sortMode, descending);
        return list;
    }

    public static void Sort(List<MediaFileInfo> list, string sortMode, bool descending)
    {
        Comparison<MediaFileInfo> byName = (a, b) => NaturalComparer.Instance.Compare(a.Name, b.Name);
        Comparison<MediaFileInfo> comparison = sortMode switch
        {
            SortModes.Date => (a, b) => a.Modified != b.Modified ? a.Modified.CompareTo(b.Modified) : byName(a, b),
            SortModes.Size => (a, b) => a.Size != b.Size ? a.Size.CompareTo(b.Size) : byName(a, b),
            SortModes.Type => (a, b) =>
            {
                var c = string.Compare(a.Extension, b.Extension, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : byName(a, b);
            },
            _ => byName
        };
        list.Sort(descending ? (a, b) => comparison(b, a) : comparison);
    }
}
