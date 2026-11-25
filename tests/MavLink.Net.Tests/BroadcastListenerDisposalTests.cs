using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Checks that disposing a <see cref="BroadcastListener"/> is deterministic: the receive loop stops
/// before the pipeline it publishes into goes away, pending waits end, and nothing is left faulted.
/// </summary>
/// <remarks>
/// <para>
/// These exist because of a teardown race that cost real time to diagnose. <c>Dispose</c> waited one
/// second for the receive loop, discarded the bool saying whether the wait succeeded, and disposed
/// the Rx subjects regardless. A loop still inside <c>Dispatch</c> then called <c>OnNext</c> on a
/// disposed subject, which throws, which faulted the loop task -- and since nobody held that task,
/// the exception resurfaced on the finalizer thread, attributed to whatever test was running by
/// then. It presented as a flaky <see cref="ObjectDisposedException"/> in unrelated tests.
/// </para>
/// <para>
/// The hard part is that the race only produces the symptom when the join times out *first*. If the
/// loop faults while <c>Wait</c> is still pending, <c>Wait</c> throws and the old
/// <c>catch (AggregateException)</c> absorbed it -- and absorbing marks the exception observed, so
/// nothing reaches the finalizer. So these tests force the join to expire rather than racing it, via
/// the <c>ShutdownTimeout</c> seam and a subscriber that blocks the loop open on purpose.
/// </para>
/// <para>
/// Ports count up from <see cref="BasePort"/>, clear of the bands used by
/// <see cref="BroadcastListenerTests"/> (20991), <see cref="MavCommanderTests"/> (21050) and
/// <see cref="GcsHeartbeatTests"/> (21100). See <see cref="Loopback"/> for why a clash between bands
/// fails silently rather than loudly.
/// </para>
/// </remarks>
public class BroadcastListenerDisposalTests
{
    private const int BasePort = 21150;

    /// <summary>
    /// What <see cref="ObjectDisposedException.ObjectName"/> reads when the listener refuses work.
    /// </summary>
    /// <remarks>
    /// <c>ObjectDisposedException.ThrowIf(condition, instance)</c> names the type in full. Asserted
    /// rather than ignored because the whole point of the guard is <em>which</em> object is named: a
    /// live commander over a dead listener used to surface a bare Socket disposal from somewhere
    /// inside Send, which sent you looking in the wrong place.
    /// </remarks>
    private static readonly string ListenerName = typeof(BroadcastListener).FullName!;

    /// <summary>How long to keep sending before giving up on a message that should arrive.</summary>
    private static readonly TimeSpan ArrivalBudget = Loopback.ArrivalBudget;

    /// <summary>Long enough to be sure the pipeline has finished with a message already sent.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The shutdown budget used where a test needs the join to expire.
    /// </summary>
    /// <remarks>
    /// Short so the timeout path is reached in milliseconds, but not so short that an ordinary
    /// scheduling hiccup trips it in the tests that expect a *successful* join.
    /// </remarks>
    private static readonly TimeSpan ShortShutdown = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// A ceiling on how long a deliberately-blocked subscriber stays blocked.
    /// </summary>
    /// <remarks>
    /// Bounded rather than infinite so that a regression in the code under test fails the run instead
    /// of hanging it. Nothing should ever wait this long: every test that blocks a subscriber
    /// releases it explicitly.
    /// </remarks>
    private static readonly TimeSpan PinBudget = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Holds the receive loop inside <c>Dispatch</c> until released.
    /// </summary>
    /// <remarks>
    /// This is the only reliable way to pin the loop open. <c>PacketRx</c> subscribers run inline on
    /// the receive thread -- that is its documented contract, since the datagram is a view over the
    /// pooled buffer -- so a handler that blocks holds the loop exactly where the race needs it,
    /// with no flooding and no luck involved.
    /// </remarks>
    private sealed class DispatchPin : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new(false);
        private readonly ManualResetEventSlim _release = new(false);
        private readonly IDisposable _subscription;

        internal DispatchPin(BroadcastListener listener)
            => _subscription = listener.PacketRx.Subscribe(_ =>
            {
                _entered.Set();
                _release.Wait(PinBudget);
            });

        /// <summary>Waits until the receive loop is actually inside the handler.</summary>
        /// <returns> True if the loop was pinned within the arrival budget. </returns>
        internal bool WaitUntilPinned() => _entered.Wait(ArrivalBudget);

        /// <summary>Lets the receive loop out again.</summary>
        internal void Release() => _release.Set();

        /// <inheritdoc/>
        /// <remarks>
        /// Releases before disposing the events. Disposing one the loop is still waiting on would
        /// throw on the receive thread, which is the failure mode this whole class is about.
        /// </remarks>
        public void Dispose()
        {
            _release.Set();
            _subscription.Dispose();
            _entered.Dispose();
            _release.Dispose();
        }
    }

    /// <summary>
    /// The regression test for the original bug: a loop still dispatching when the subjects go away
    /// must not fault.
    /// </summary>
    /// <remarks>
    /// Revert the ordering in <c>Dispose</c> and this is the test that goes red. The
    /// <c>DroppedDuringShutdown</c> assertion is what stops it passing vacuously -- without it the
    /// test would also pass if the pin never worked and the loop had already exited cleanly.
    /// </remarks>
    [Fact]
    public async Task Dispose_WhileADatagramIsBeingDispatched_DoesNotFaultTheReceiveLoop()
    {
        const int port = BasePort;
        var listener = new BroadcastListener(port) { ShutdownTimeout = ShortShutdown };
        using var pin = new DispatchPin(listener);

        await Loopback.SendUntil(port, 1.0f, pin.WaitUntilPinned);
        pin.WaitUntilPinned().ShouldBeTrue("the receive loop never entered the pinned handler");

        // The loop is parked inside Dispatch, so the join cannot succeed.
        listener.Dispose();

        listener.ReceiveLoopJoined.ShouldBe(false, "the join should have reported that it gave up");

        pin.Release();
        await listener.ReceiveLoop.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);

        listener.ReceiveLoop.IsFaulted.ShouldBeFalse(
            "the receive loop published into a disposed pipeline and faulted: "
            + listener.ReceiveLoop.Exception?.ToString());

        listener.DroppedDuringShutdown.ShouldBeGreaterThan(
            0, "the defensive path in Dispatch never ran, so this test proved nothing");
    }

    /// <summary>
    /// A join that gives up must say so rather than carry on quietly.
    /// </summary>
    [Fact]
    public async Task Dispose_WhenTheReceiveLoopCannotBeJoined_SaysSoAndSurvives()
    {
        const int port = BasePort + 1;
        var listener = new BroadcastListener(port) { ShutdownTimeout = ShortShutdown };
        using var pin = new DispatchPin(listener);

        await Loopback.SendUntil(port, 1.0f, pin.WaitUntilPinned);
        pin.WaitUntilPinned().ShouldBeTrue("the receive loop never entered the pinned handler");

        Should.NotThrow(listener.Dispose);
        listener.ReceiveLoopJoined.ShouldBe(false);

        pin.Release();
        await listener.ReceiveLoop.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// An undisturbed teardown should join the loop, not merely survive failing to.
    /// </summary>
    [Fact]
    public void Dispose_WithNothingInFlight_JoinsTheReceiveLoop()
    {
        var listener = new BroadcastListener(BasePort + 2);

        listener.Dispose();

        listener.ReceiveLoopJoined.ShouldBe(true);
        listener.ReceiveLoop.IsCompleted.ShouldBeTrue();
        listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
        listener.DroppedDuringShutdown.ShouldBe(0);
    }

    /// <summary>
    /// A wait pending when the listener dies must end there, not at its own deadline.
    /// </summary>
    /// <remarks>
    /// The <c>WaitAsync</c> is what makes the pre-fix behaviour fail rather than stall: without the
    /// completion the wait sits on its own 30-second budget, and the budget here turns that into a
    /// <see cref="TimeoutException"/> inside a few hundred milliseconds. Null rather than a throw is
    /// the documented contract -- nothing arrived, and nothing is going to.
    /// </remarks>
    [Fact]
    public async Task Dispose_EndsAPendingWait()
    {
        using var listener = new BroadcastListener(BasePort + 3);

        var pending = listener.NextAsync<MAVLink.mavlink_attitude_t>(
            TimeSpan.FromSeconds(30),
            cancellationToken: TestContext.Current.CancellationToken);

        await Task.Delay(SettleDelay, TestContext.Current.CancellationToken);

        listener.Dispose();

        var result = await pending.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);

        result.ShouldBeNull();
    }

    /// <summary>
    /// Every published stream must see a terminal notification, not just lose its observers.
    /// </summary>
    /// <param name="stream"> Which of the four streams to subscribe to. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData("Messages", 4)]
    [InlineData("PacketRx", 5)]
    [InlineData("SocketErrors", 6)]
    [InlineData("FrameErrors", 7)]
    public async Task Dispose_CompletesEveryPublishedStream(string stream, int portOffset)
    {
        using var listener = new BroadcastListener(BasePort + portOffset);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        IDisposable subscription = stream switch
        {
            "Messages" => listener.Messages.Subscribe(_ => { }, () => completed.TrySetResult()),
            "PacketRx" => listener.PacketRx.Subscribe(_ => { }, () => completed.TrySetResult()),
            "SocketErrors" => listener.SocketErrors.Subscribe(_ => { }, () => completed.TrySetResult()),
            "FrameErrors" => listener.FrameErrors.Subscribe(_ => { }, () => completed.TrySetResult()),
            _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, "unknown stream"),
        };

        using (subscription)
        {
            listener.Dispose();

            await completed.Task.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Sending on a dead listener must name the listener, not the socket inside it.
    /// </summary>
    /// <remarks>
    /// Peer is established first, so this proves the disposed guard rather than the
    /// <see cref="InvalidOperationException"/> an unused listener raises for having no default target.
    /// </remarks>
    [Fact]
    public async Task Send_AfterDispose_ThrowsObjectDisposedException()
    {
        const int port = BasePort + 8;
        var listener = new BroadcastListener(port);

        await Loopback.SendUntil(port, 1.0f, () => listener.Peer is not null);
        listener.Peer.ShouldNotBeNull("nothing arrived, so Send would fail for the wrong reason");

        listener.Dispose();

        var thrown = Should.Throw<ObjectDisposedException>(
            () => listener.Send(new MAVLink.mavlink_heartbeat_t()));

        thrown.ObjectName.ShouldBe(ListenerName);
    }

    /// <summary>
    /// Handing out a subscription to a dead transport is the silent version of the failure, so every
    /// entry point refuses instead.
    /// </summary>
    /// <param name="entryPoint"> Which subscription entry point to exercise. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData("Messages", 9)]
    [InlineData("PacketRx", 10)]
    [InlineData("SocketErrors", 11)]
    [InlineData("FrameErrors", 12)]
    [InlineData("FilterByType", 13)]
    [InlineData("SubscribeTo", 14)]
    [InlineData("Latest", 15)]
    public void SubscriptionEntryPoints_AfterDispose_Throw(string entryPoint, int portOffset)
    {
        var listener = new BroadcastListener(BasePort + portOffset);
        listener.Dispose();

        Action call = entryPoint switch
        {
            "Messages" => () => _ = listener.Messages,
            "PacketRx" => () => _ = listener.PacketRx,
            "SocketErrors" => () => _ = listener.SocketErrors,
            "FrameErrors" => () => _ = listener.FrameErrors,
            "FilterByType" => () => _ = listener.FilterByType<MAVLink.mavlink_attitude_t>(),
            "SubscribeTo" => () => _ = listener.SubscribeTo<MAVLink.mavlink_attitude_t>(_ => { }),
            "Latest" => () => _ = listener.Latest<MAVLink.mavlink_attitude_t>(),
            _ => throw new ArgumentOutOfRangeException(nameof(entryPoint), entryPoint, "unknown entry point"),
        };

        var thrown = Should.Throw<ObjectDisposedException>(call);
        thrown.ObjectName.ShouldBe(ListenerName);
    }

    /// <summary>
    /// A pending wait started before disposal and awaited after it reports no message rather than an
    /// Rx implementation detail.
    /// </summary>
    [Fact]
    public async Task NextAsync_AfterDispose_ReturnsNull()
    {
        var listener = new BroadcastListener(BasePort + 16);

        var pending = listener.NextAsync<MAVLink.mavlink_attitude_t>(
            TimeSpan.FromSeconds(30),
            cancellationToken: TestContext.Current.CancellationToken);

        await Task.Delay(SettleDelay, TestContext.Current.CancellationToken);
        listener.Dispose();

        (await pending.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>
    /// Dispose may be called more than once, as the contract requires. A <c>using</c> plus an
    /// explicit Dispose is the everyday way that happens, and this repo has one in IntegrationSitl.
    /// </summary>
    [Fact]
    public void Dispose_CanBeCalledMoreThanOnce()
    {
        var listener = new BroadcastListener(BasePort + 17);

        Should.NotThrow(listener.Dispose);
        Should.NotThrow(listener.Dispose);

        listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    /// <summary>
    /// Two threads disposing at once must still tear down exactly once.
    /// </summary>
    /// <remarks>
    /// Without the interlocked claim both callers pass the check and run the sequence twice, and the
    /// second run calls <c>OnCompleted</c> on a subject the first already disposed, which throws.
    /// </remarks>
    [Fact]
    public void Dispose_FromTwoThreadsAtOnce_TearsDownOnce()
    {
        var listener = new BroadcastListener(BasePort + 18);

        Should.NotThrow(() => Parallel.Invoke(listener.Dispose, listener.Dispose));

        listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    /// <summary>
    /// Mixing the two disposal paths must be as safe as repeating either.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_AfterDispose_IsHarmless()
    {
        var listener = new BroadcastListener(BasePort + 19);

        listener.Dispose();
        await Should.NotThrowAsync(async () => await listener.DisposeAsync());

        listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    /// <summary>
    /// The async path must tear down as completely as the synchronous one.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_JoinsTheLoopAndEndsPendingWaits()
    {
        var listener = new BroadcastListener(BasePort + 20);

        var pending = listener.NextAsync<MAVLink.mavlink_attitude_t>(
            TimeSpan.FromSeconds(30),
            cancellationToken: TestContext.Current.CancellationToken);

        await Task.Delay(SettleDelay, TestContext.Current.CancellationToken);

        await listener.DisposeAsync();

        listener.ReceiveLoopJoined.ShouldBe(true);
        listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
        (await pending.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>
    /// Disposing under a live datagram flood must leave nothing faulted and nothing unobserved.
    /// </summary>
    /// <remarks>
    /// The probabilistic companion to the pinned tests: it cannot guarantee it hits the race, so its
    /// value is in the volume of teardowns it puts through the real path rather than in any single
    /// assertion. The deterministic cover is
    /// <see cref="Dispose_WhileADatagramIsBeingDispatched_DoesNotFaultTheReceiveLoop"/>.
    /// </remarks>
    [Fact]
    public async Task Dispose_DuringADatagramFlood_LeavesNothingFaulted()
    {
        const int port = BasePort + 21;
        using var probe = new UnobservedTaskExceptionProbe();

        var listener = new BroadcastListener(port);
        using var stopFlood = new CancellationTokenSource();

        var flood = Task.Run(() =>
        {
            while (!stopFlood.IsCancellationRequested)
            {
                Loopback.Send(port, 1.0f);
            }
        },
        TestContext.Current.CancellationToken);

        using var counter = listener.Messages.Subscribe(_ => { });

        var pending = listener.NextAsync<MAVLink.mavlink_heartbeat_t>(
            TimeSpan.FromSeconds(30),
            cancellationToken: TestContext.Current.CancellationToken);

        await Task.Delay(SettleDelay, TestContext.Current.CancellationToken);

        listener.Dispose();

        (await pending.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken)).ShouldBeNull();
        listener.ReceiveLoop.IsFaulted.ShouldBeFalse(listener.ReceiveLoop.Exception?.ToString());

        await stopFlood.CancelAsync();
        await flood;

        probe.AssertClean();
    }

    /// <summary>
    /// Create and dispose repeatedly on one port, the way the integration suite does.
    /// </summary>
    /// <remarks>
    /// <c>IntegrationSitl</c> binds port 18570 in all eight of its tests, back to back, against live
    /// SITL traffic. This stands in for that shape without needing SITL. The per-iteration assertion
    /// is the deterministic part; a thread-count leak check would be flaky under a parallel runner
    /// and is deliberately not attempted.
    /// </remarks>
    [Fact]
    public async Task CreateAndDisposeOnOnePort_InALoop_StaysClean()
    {
        const int port = BasePort + 22;
        const int iterations = 25;

        using var probe = new UnobservedTaskExceptionProbe();
        using var stopFlood = new CancellationTokenSource();

        var flood = Task.Run(() =>
        {
            while (!stopFlood.IsCancellationRequested)
            {
                Loopback.Send(port, 1.0f);
            }
        },
        TestContext.Current.CancellationToken);

        for (int i = 0; i < iterations; i++)
        {
            var listener = new BroadcastListener(port);

            using (var sub = listener.Messages.Subscribe(_ => { }))
            {
                // Armed and deliberately abandoned, which is what MavCommander does on a failed
                // attempt and what the integration tests leave behind between cases.
                _ = listener.NextAsync<MAVLink.mavlink_heartbeat_t>(
                    TimeSpan.FromSeconds(30),
                    cancellationToken: TestContext.Current.CancellationToken);

                await listener.DisposeAsync();
            }

            listener.ReceiveLoop.IsCompleted.ShouldBeTrue($"iteration {i} left the receive loop running");
            listener.ReceiveLoop.IsFaulted.ShouldBeFalse(
                $"iteration {i} faulted: {listener.ReceiveLoop.Exception}");
        }

        await stopFlood.CancelAsync();
        await flood;

        probe.AssertClean();
    }
}
