namespace VIDEOit.Core.Files;

/// <summary>
/// Lock across processes for a read-modify-write of a small shared file (resume positions, watched list): several VIDEOit
/// windows are separate processes, a <c>lock</c> statement only covers one of them. A "&lt;file&gt;.lock" file opened without
/// sharing is the lock; it is retried for a short time and skipped (best effort) when it cannot be had.
/// </summary>
public sealed class FileLock : IDisposable
{
    private readonly FileStream? _stream;

    private FileLock(FileStream? stream) => _stream = stream;

    public bool IsHeld => _stream is not null;

    public static FileLock Acquire(string file, int timeoutMs = 3000)
    {
        var lockFile = file + ".lock";
        var until = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockFile))!);
                return new FileLock(new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
            }
            catch (IOException) when (Environment.TickCount64 < until)
            {
                Thread.Sleep(15);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Read-only profile or lock never freed: go on without (the old behavior), never block the app.
                Diagnostics.Log.Debug("File lock skipped: " + lockFile, e);
                return new FileLock(null);
            }
        }
    }

    public void Dispose() => _stream?.Dispose();
}
