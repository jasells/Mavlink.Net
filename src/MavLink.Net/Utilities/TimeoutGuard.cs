namespace MavLink.Net.Utilities;

/// <summary>
/// Rejects wait budgets too small to observe a reply.
/// </summary>
/// <remarks>
/// <para>
/// Every wait in this assembly is bounded by <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/>,
/// which truncates its argument to whole milliseconds. A budget under 1ms therefore becomes zero and
/// cancels the wait immediately -- but only the *wait*. The command has already gone out by then, the
/// vehicle acts on it, and the caller is told nothing came back.
/// </para>
/// <para>
/// That is a worse failure than a timeout, because it is indistinguishable from one at the call site
/// while the aircraft has in fact changed state. It cost a debugging session: an integration test
/// passed <c>new TimeSpan(5)</c> meaning five seconds, got five hundred nanoseconds, and reported no
/// acknowledgement while the SITL console logged the command being executed four times over.
/// </para>
/// <para>
/// No caller can want a sub-millisecond budget -- it cannot succeed -- so it is always a mistake, and
/// the <see cref="TimeSpan"/> constructor taking ticks is the usual way to make it. Refusing the
/// value outright is what turns a silent misdiagnosis into one the compiler's nearest equivalent, a
/// thrown exception, reports at the point of the error.
/// </para>
/// </remarks>
internal static class TimeoutGuard
{
    /// <summary>
    /// The smallest budget that survives <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/>'s
    /// truncation to milliseconds.
    /// </summary>
    internal static readonly TimeSpan Minimum = TimeSpan.FromMilliseconds(1);

    /// <summary>
    /// Throws unless <paramref name="timeout"/> can actually observe a reply.
    /// </summary>
    /// <param name="timeout"> The budget to check. </param>
    /// <param name="paramName">
    /// The name to report. This is the caller's own parameter rather than a local, so the exception
    /// points at the argument that was wrong and not at whatever it was assigned to on the way in.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is below <see cref="Minimum"/> and is not
    /// <see cref="Timeout.InfiniteTimeSpan"/>.
    /// </exception>
    internal static void Validate(TimeSpan timeout, string paramName)
    {
        // Infinite is the framework's own convention for "no deadline" and CancelAfter accepts it, so
        // it passes even though it is negative. Every other negative value is a mistake.
        if (timeout == Timeout.InfiniteTimeSpan || timeout >= Minimum)
        {
            return;
        }

        throw new ArgumentOutOfRangeException(
            paramName,
            timeout,
            $"A timeout of {timeout} cannot observe a reply. CancellationTokenSource.CancelAfter "
            + "truncates to whole milliseconds, so anything under 1ms cancels the wait before the "
            + "reply can arrive -- while the message still goes out and the vehicle still acts on "
            + "it. Note that new TimeSpan(5) is 5 ticks, not 5 seconds: use TimeSpan.FromSeconds(5). "
            + "Pass Timeout.InfiniteTimeSpan to wait without a deadline.");
    }
}
