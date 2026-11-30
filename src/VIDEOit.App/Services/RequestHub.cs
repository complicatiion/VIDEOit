using System.Collections.Concurrent;
using VIDEOit.Core.Cli;

namespace VIDEOit.App.Services;

/// <summary>
/// Files handed over by later starts ("reuse window"). The pipe listens from the very first moment (before Avalonia);
/// requests wait here until the window attaches.
/// </summary>
public static class RequestHub
{
    private static readonly ConcurrentQueue<CommandLine> Pending = new();
    private static readonly object Gate = new();
    private static Action<CommandLine>? _handler;

    /// <summary>Called on any thread (pipe listener).</summary>
    public static void Enqueue(CommandLine request)
    {
        lock (Gate)
        {
            Pending.Enqueue(request);
            DeliverLocked();
        }
    }

    /// <summary>The UI is ready: delivers what arrived so far and everything later (handler is called on the caller's thread).</summary>
    public static void Attach(Action<CommandLine> handler)
    {
        lock (Gate)
        {
            _handler = handler;
            DeliverLocked();
        }
    }

    private static void DeliverLocked()
    {
        if (_handler is null)
        {
            return;
        }

        while (Pending.TryDequeue(out var request))
        {
            _handler(request);
        }
    }
}
