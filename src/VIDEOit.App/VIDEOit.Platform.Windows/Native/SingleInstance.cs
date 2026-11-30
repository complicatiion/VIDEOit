using System.IO.Pipes;
using VIDEOit.Core.Diagnostics;
using System.Text;

namespace VIDEOit.Platform.Windows.Native;

/// <summary>
/// VIDEOit runs one process per window (several videos side by side). The first window of a user session owns the instance
/// mutex and listens on a named pipe: starts with "reuse window" (setting or --reuse) pass their files to it and exit.
/// Mutex and pipe live in the session-local namespace and contain session id and user SID – on a terminal server every user
/// has their own. Every VIDEOit process holds the "VIDEOit_Running" mutex (local and global) so the setup detects running
/// copies (Inno Setup AppMutex) in any session.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string SetupMutexName = "VIDEOit_Running";

    private readonly Mutex? _instanceMutex;
    private readonly List<Mutex> _setupMutexes = [];
    private readonly string _pipeName;
    private CancellationTokenSource? _listen;

    public bool IsFirst { get; }

    private SingleInstance(string key)
    {
        _pipeName = "VIDEOit-" + key;
        foreach (var name in new[] { SetupMutexName, @"Global\" + SetupMutexName })
        {
            try
            {
                _setupMutexes.Add(new Mutex(false, name));
            }
            catch (Exception caught)
            {
                // Global objects may be denied (policy); the local one is enough for the current session.
                VIDEOit.Core.Diagnostics.Log.Debug("SingleInstance:34", caught);
            }
        }

        _instanceMutex = new Mutex(initiallyOwned: true, @"Local\VIDEOit-" + key, out var created);
        IsFirst = created;
        if (!created)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
    }

    public static SingleInstance Create(string? channel = null)
    {
        var key = $"{SessionInfo.SessionId}-{SessionInfo.UserKey}".Replace('\\', '_');
        // A channel (e.g. "convert") has its own first instance: Explorer multi-selections collect in one job window.
        return new SingleInstance(channel is null ? key : key + "-" + channel);
    }

    /// <summary>Sends the arguments to the first instance. Returns false if it could not be reached.</summary>
    public bool Forward(IReadOnlyList<string> args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            // The first instance may still be starting (pipe not yet open) – Connect waits for it.
            client.Connect(10000);
            var payload = Encoding.UTF8.GetBytes(string.Join('\n', args.Count == 0 ? ["--activate"] : args));
            client.Write(payload);
            client.Flush();
            return true;
        }
        catch (Exception caught)
        {
            VIDEOit.Core.Diagnostics.Log.Debug("SingleInstance:70", caught);
            return false;
        }
    }

    /// <summary>Receives the arguments of later starts (callback on a background thread).</summary>
    public void Listen(Action<string[]> received)
    {
        _listen = new CancellationTokenSource();
        var token = _listen.Token;
        // Several listeners: an Explorer multi-selection starts one process per file at the same time.
        for (var n = 0; n < 4; n++)
        {
            StartListener(received, token);
        }
    }

    private void StartListener(Action<string[]> received, CancellationToken token)
    {
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var memory = new MemoryStream();
                    await server.CopyToAsync(memory, token).ConfigureAwait(false);
                    var text = Encoding.UTF8.GetString(memory.ToArray());
                    received(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception caught)
                {
                    VIDEOit.Core.Diagnostics.Log.Debug("SingleInstance:108", caught);
                    await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }, token).Forget("single instance listener");
    }

    public void Dispose()
    {
        _listen?.Cancel();
        foreach (var m in _setupMutexes)
        {
            m.Dispose();
        }

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            _instanceMutex.Dispose();
        }
    }
}
