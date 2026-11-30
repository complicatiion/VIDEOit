namespace VIDEOit.Core.Files;

/// <summary>
/// Writes a file without ever leaving a half-written original: the data goes to a temporary file in the same folder,
/// which then replaces the target in one step. A crash or a full disk keeps the old file.
/// </summary>
public static class AtomicFile
{
    public static void Write(string target, ReadOnlySpan<byte> data, bool keepModificationDate = false)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(target)) ?? ".";
        var temp = Path.Combine(folder, $".~videoit-{Guid.NewGuid():N}.tmp");
        DateTime? previousWrite = null;
        if (keepModificationDate && File.Exists(target))
        {
            previousWrite = File.GetLastWriteTimeUtc(target);
        }

        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(target))
            {
                // Keeps the identity of the original (ACLs, creation time, attributes where possible).
                File.Replace(temp, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, target);
            }

            if (previousWrite is { } time)
            {
                File.SetLastWriteTimeUtc(target, time);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Puts a finished file (written next to the target, e.g. by an export) in place of <paramref name="target"/> in one step.
    /// The original keeps its identity where Windows allows it (ACLs, creation time); with <paramref name="keepModificationDate"/>
    /// its modification date too. If the replace fails the prepared file is left untouched (the caller decides what to do).
    /// </summary>
    public static void ReplaceWith(string target, string prepared, bool keepModificationDate = false)
    {
        DateTime? previousWrite = keepModificationDate && File.Exists(target) ? File.GetLastWriteTimeUtc(target) : null;
        if (File.Exists(target))
        {
            File.Replace(prepared, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(prepared, target);
        }

        if (previousWrite is { } time)
        {
            File.SetLastWriteTimeUtc(target, time);
        }
    }

    /// <summary>Name for a temporary file next to <paramref name="target"/> (same volume → the final move is atomic).</summary>
    public static string TempNextTo(string target, string extension) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target)) ?? ".", $".~videoit-{Guid.NewGuid():N}{extension}");
}
