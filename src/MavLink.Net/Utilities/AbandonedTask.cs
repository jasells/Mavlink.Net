namespace MavLink.Net.Utilities;

/// <summary>
/// Makes sure a task nobody is going to await is still looked at.
/// </summary>
/// <remarks>
/// <para>
/// A faulted <see cref="Task"/> that is never awaited has its exception re-raised on the finalizer
/// thread, through <see cref="TaskScheduler.UnobservedTaskException"/>, whenever the collector gets
/// round to it. That is arbitrarily far from the code that caused it and is attributed to whatever is
/// running by then -- in a test run, to an unrelated test. A teardown bug in
/// <see cref="BroadcastListener"/> spent a while looking like a flaky test somewhere else for exactly
/// this reason.
/// </para>
/// <para>
/// Reading <see cref="Task.Exception"/> is all it takes to mark one seen. This exists because three
/// separate places abandon a task on an error path and all three want the same two lines.
/// </para>
/// </remarks>
public static class AbandonedTask
{
    /// <summary>
    /// Observes <paramref name="task"/>'s exception if it has one, now or whenever it gets one.
    /// </summary>
    /// <remarks>
    /// Safe to call on a task that is still running, already completed, or already observed. The
    /// continuation only runs on the faulted path, so the successful case costs one registration and
    /// nothing else.
    /// </remarks>
    /// <param name="task"> The task being abandoned. </param>
    internal static void Observe(Task task)
        => task.ContinueWith(static finished => 
                                    {
                                        // Non-null by construction: OnlyOnFaulted means this runs
                                        // for a faulted task, and a faulted task always carries an
                                        // exception. The null-forgiving operator rather than a check
                                        // that could never be true.
                                        var e = finished.Exception!;
                                        Debug.WriteLine(e.ToString());
                                        UnhandledAsyncException?.Invoke(e);
                                    },
                             CancellationToken.None,
                             TaskContinuationOptions.OnlyOnFaulted
                             | TaskContinuationOptions.ExecuteSynchronously,
                             TaskScheduler.Default);

    /// <summary>
    /// Made available for logging purposes
    /// </summary>
    public static Action<Exception>? UnhandledAsyncException { get; set; } = null;
}
