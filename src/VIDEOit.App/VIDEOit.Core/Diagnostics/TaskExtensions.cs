namespace VIDEOit.Core.Diagnostics;

/// <summary>Background work that nobody awaits: cancellation is silent, any other error goes to the log instead of getting lost.</summary>
public static class TaskExtensions
{
    public static void Forget(this Task task, string context)
    {
        if (task.IsCompletedSuccessfully)
        {
            return;
        }

        task.ContinueWith(static (t, state) =>
        {
            var e = t.Exception?.GetBaseException();
            if (e is null or OperationCanceledException)
            {
                return;
            }

            Log.Warn("Background task failed: " + state, e);
        }, context, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
