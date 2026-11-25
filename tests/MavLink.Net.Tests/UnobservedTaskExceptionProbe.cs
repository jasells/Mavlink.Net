namespace UnitTests;

/// <summary>
/// Catches exceptions from faulted tasks that nobody awaited, for the window it is alive.
/// </summary>
/// <remarks>
/// <para>
/// The symptom this exists for: a faulted <see cref="Task"/> whose exception is never read gets
/// re-raised through <see cref="TaskScheduler.UnobservedTaskException"/> on the finalizer thread,
/// whenever the collector reaches it. That is arbitrarily far from the code that caused it, and in a
/// test run it lands on whichever test happens to be executing by then. A teardown bug in
/// <c>BroadcastListener</c> presented for a while as a flaky failure in unrelated tests for exactly
/// this reason.
/// </para>
/// <para>
/// <b>Read the caveat before trusting a green run.</b> This event is process-wide, and there is no
/// <c>xunit.runner.json</c> in this repo, so xunit runs test classes in parallel and an unobserved
/// exception raised by a concurrently running class arrives here too. <see cref="AssertClean"/>
/// therefore filters to the shapes this bug produces rather than asserting the queue is empty.
/// </para>
/// <para>
/// Corroboration, not proof. The deterministic evidence is elsewhere: a receive loop that did not
/// fault, a wait that ended, a subject with no observers left. Those assertions are what a disposal
/// test should turn on; this is here to catch the residue they cannot see.
/// </para>
/// </remarks>
internal sealed class UnobservedTaskExceptionProbe : IDisposable
{
    private readonly ConcurrentQueue<Exception> _seen = new();

    internal UnobservedTaskExceptionProbe()
        => TaskScheduler.UnobservedTaskException += OnUnobserved;

    /// <inheritdoc/>
    public void Dispose()
        => TaskScheduler.UnobservedTaskException -= OnUnobserved;

    private void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        foreach (var inner in e.Exception.InnerExceptions)
        {
            _seen.Enqueue(inner);
        }

        // Marked observed so the probe itself cannot change the outcome of the run. Without this,
        // the default escalation policy would still apply to what we just recorded.
        e.SetObserved();
    }

    /// <summary>
    /// Forces finalization and asserts nothing matching a teardown fault was re-raised.
    /// </summary>
    /// <remarks>
    /// Two collections with a finalizer wait between them: the first queues the unreachable tasks for
    /// finalization, the finalizer run is what actually raises the event, and the second sweeps what
    /// the finalizers released. One collection alone routinely sees nothing.
    /// </remarks>
    internal void AssertClean()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var relevant = _seen.Where(IsTeardownFault).ToList();

        relevant.ShouldBeEmpty(
            "a task faulted during teardown and nobody observed it: "
            + string.Join(" | ", relevant.Select(e => $"{e.GetType().Name}: {e.Message}")));
    }

    /// <summary>
    /// Whether an exception looks like the teardown race rather than someone else's noise.
    /// </summary>
    /// <remarks>
    /// Deliberately narrow, because of the cross-class contamination described on the type. An
    /// <see cref="ObjectDisposedException"/> naming one of the Rx pieces this listener owns, or the
    /// empty-sequence <see cref="InvalidOperationException"/> that Rx raises when a stream ends
    /// without producing, are the two shapes this bug emits. Anything else is somebody else's.
    /// </remarks>
    /// <param name="e"> The exception to classify. </param>
    /// <returns> True when it matches a teardown fault. </returns>
    private static bool IsTeardownFault(Exception e)
        => e switch
        {
            ObjectDisposedException disposed =>
                disposed.ObjectName.Contains("Subject", StringComparison.Ordinal)
                || disposed.ObjectName.Contains("EventLoopScheduler", StringComparison.Ordinal)
                || disposed.ObjectName.Contains(nameof(MavLink.Net.BroadcastListener), StringComparison.Ordinal),

            InvalidOperationException invalid =>
                invalid.Message.Contains("no elements", StringComparison.OrdinalIgnoreCase),

            _ => false,
        };
}
