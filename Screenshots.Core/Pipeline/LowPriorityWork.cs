namespace Screenshots.Core.Pipeline;

/// <summary>
/// Runs CPU-heavy work on its own thread at below-normal priority, so decoding images in the
/// background does not compete with the window for the processor.
/// </summary>
internal static class LowPriorityWork
{
    /// <summary>
    /// A new thread per call, not a pool thread: a pool thread keeps a changed priority for whoever
    /// uses it next. The cost of a thread is small next to decoding one image.
    /// </summary>
    public static Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(work());
            }
            catch (Exception ex)
            {
                // Not hidden: the exception travels to whoever awaits the task.
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
        };
        thread.Start();
        return completion.Task;
    }
}
