using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Checks for the subscription semantics of <see cref="BroadcastListener"/>: what a subscriber does
/// and does not see, and which thread it sees it on.
/// </summary>
/// <remarks>
/// <para>
/// These drive a real socket over loopback rather than mocking it, because the behaviour under test
/// is the interaction between the receive loop and the Rx pipeline. A synthetic sender is used, so
/// they need neither PX4 SITL nor the firewall rule that <c>IntegrationTests</c> requires. The
/// sender itself lives in <see cref="Loopback"/>, shared with <see cref="MavCommanderTests"/>.
/// </para>
/// <para>
/// These deliberately stay on synchronous <c>using var</c> rather than <c>await using</c>.
/// <see cref="BroadcastListener"/> implements both, and the integration suite prefers the async
/// path, so keeping this class on the synchronous one is what keeps that path under coverage.
/// Disposal itself is covered in <see cref="BroadcastListenerDisposalTests"/>.
/// </para>
/// <para>
/// Each test binds its own port, counted up from <see cref="BasePort"/>, so a lingering socket from
/// a previous run cannot deliver into the next one and tests cannot collide when run in parallel.
/// This mirrors the convention in <c>SocketComparison</c>. See <see cref="Loopback"/> for why a
/// clash between port bands fails silently rather than loudly.
/// </para>
/// </remarks>
public class BroadcastListenerTests
{
    private const int BasePort = 20991;

    /// <summary>How long to keep sending before giving up on a message that should arrive.</summary>
    private static readonly TimeSpan ArrivalBudget = Loopback.ArrivalBudget;

    /// <summary>Long enough to be sure the pipeline has finished with a message already sent.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>Long enough that a message would have arrived had one been coming.</summary>
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(400);

    private static void Send(int port, float roll)
        => Loopback.Send(port, roll);

    private static void SendFrom(int port, float roll, byte sysId, byte compId)
        => Loopback.SendFrom(port, roll, sysId, compId);

    /// <summary>
    /// Sends until the awaited work completes, because UDP on loopback may still drop and the first
    /// datagram can race the listener finishing its bind.
    /// </summary>
    private static Task SendUntil(int port, float roll, Func<bool> complete)
        => Loopback.SendUntil(port, roll, complete);

    [Fact]
    public async Task Messages_AreNotReplayedToLateSubscribers()
    {
        using var listener = new BroadcastListener(BasePort);

        Send(BasePort, 1.0f);
        await Task.Delay(SettleDelay.Add(TimeSpan.FromMilliseconds(300)), TestContext.Current.CancellationToken);

        // Subscribing only now. A replay buffer would hand over the message above, which is exactly
        // what would let a stale response satisfy a later request.
        var late = await listener.NextAsync<mavlink_attitude_t>(
            ShortWait, cancellationToken: TestContext.Current.CancellationToken);

        late.ShouldBeNull("a subscriber must not receive messages dispatched before it subscribed");
    }

    [Fact]
    public async Task NextAsync_SubscribesBeforeReturning_SoSendAfterIsSafe()
    {
        using var listener = new BroadcastListener(BasePort + 1);

        // The send-and-await-response ordering: start the wait, then send.
        var pending = listener.NextAsync<mavlink_attitude_t>(
            ArrivalBudget, cancellationToken: TestContext.Current.CancellationToken);

        await SendUntil(BasePort + 1, 0.75f, () => pending.IsCompleted);

        var received = await pending;
        received.ShouldNotBeNull();
        received.Value.Payload.roll.ShouldBe(0.75f);
    }

    [Fact]
    public async Task NextAsync_ReturnsNull_WhenNothingArrives()
    {
        using var listener = new BroadcastListener(BasePort + 2);

        // A timeout is an ordinary outcome here, not an exception.
        var result = await listener.NextAsync<mavlink_attitude_t>(
            ShortWait, cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBeNull();
    }

    [Fact]
    public async Task NextAsync_WithPredicate_SkipsNonMatchingMessages()
    {
        using var listener = new BroadcastListener(BasePort + 3);

        // Only the second roll satisfies the predicate, so the first must not complete the wait.
        var pending = listener.NextAsync<mavlink_attitude_t>(
            ArrivalBudget,
            where: m => m.Payload.roll > 1.0f,
            cancellationToken: TestContext.Current.CancellationToken);

        for (int i = 0; i < 40 && !pending.IsCompleted; i++)
        {
            Send(BasePort + 3, 0.25f);
            Send(BasePort + 3, 2.5f);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        var received = await pending;
        received.ShouldNotBeNull();
        received.Value.Payload.roll.ShouldBe(2.5f);
    }

    [Fact]
    public async Task NextAsync_WithPredicate_ReturnsNull_WhenNothingMatches()
    {
        using var listener = new BroadcastListener(BasePort + 4);

        var pending = listener.NextAsync<mavlink_attitude_t>(
            TimeSpan.FromMilliseconds(500),
            where: m => m.Payload.roll > 99f,
            cancellationToken: TestContext.Current.CancellationToken);

        // Right-typed traffic arrives throughout, but none of it matches, so the wait must still
        // expire rather than be satisfied by a near miss.
        await SendUntil(BasePort + 4, 0.25f, () => pending.IsCompleted);

        (await pending).ShouldBeNull();
    }

    [Fact]
    public async Task NextAsync_Throws_WhenTheCallerCancels()
    {
        using var listener = new BroadcastListener(BasePort + 5);
        using var canceller = new CancellationTokenSource();

        // A long timeout, so only the caller's token can end this. Cancelling must stay
        // distinguishable from timing out, which returns null rather than throwing. This is the
        // regression guard for the exception filter in NextAsync.
        var pending = listener.NextAsync<mavlink_attitude_t>(
            TimeSpan.FromSeconds(30), cancellationToken: canceller.Token);

        await canceller.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => pending);
    }

    /// <summary>
    /// An impossible budget is refused outright, rather than reported as an ordinary timeout.
    /// </summary>
    /// <remarks>
    /// The third outcome, alongside the two the tests above establish: a timeout returns null and a
    /// caller cancel throws <see cref="OperationCanceledException"/>. A budget under a millisecond is
    /// neither -- <c>CancelAfter</c> truncates it to zero, so the wait is over before it begins and
    /// no traffic could ever satisfy it. Reporting that as a timeout would be indistinguishable from
    /// a vehicle that genuinely said nothing. <c>new TimeSpan(5)</c> is 5 ticks, not 5 seconds, and
    /// is how the mistake actually gets made.
    /// </remarks>
    [Fact]
    public async Task NextAsync_RejectsATimeoutTooSmallToObserveAReply()
    {
        using var listener = new BroadcastListener(BasePort + 17);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => listener.NextAsync<mavlink_attitude_t>(
                      new TimeSpan(5), cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Infinite is the framework's own "no deadline" and stays usable, despite being negative.
    /// </summary>
    [Fact]
    public async Task NextAsync_AcceptsInfinite_AndLeavesTheCallerInControl()
    {
        using var listener = new BroadcastListener(BasePort + 18);
        using var canceller = new CancellationTokenSource();

        // No deadline of its own, so only the caller's token can end this.
        var pending = listener.NextAsync<mavlink_attitude_t>(
            Timeout.InfiniteTimeSpan, cancellationToken: canceller.Token);

        await canceller.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task FilterByType_IgnoresOtherSystems_ByDefault()
    {
        using var listener = new BroadcastListener(BasePort + 7);

        // A second vehicle on the same stream. The default sender filter is system 1, so this
        // traffic must not satisfy a wait meant for the local vehicle.
        var pending = listener.NextAsync<mavlink_attitude_t>(
            TimeSpan.FromMilliseconds(600), cancellationToken: TestContext.Current.CancellationToken);

        for (int i = 0; i < 40 && !pending.IsCompleted; i++)
        {
            SendFrom(BasePort + 7, 0.25f, sysId: 2, compId: 1);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        (await pending).ShouldBeNull();
    }

    [Fact]
    public async Task FilterByType_IgnoresOtherComponents_ByDefault()
    {
        using var listener = new BroadcastListener(BasePort + 8);

        // Component 100 is a camera by MAVLink convention, not the autopilot.
        var pending = listener.NextAsync<mavlink_attitude_t>(
            TimeSpan.FromMilliseconds(600), cancellationToken: TestContext.Current.CancellationToken);

        for (int i = 0; i < 40 && !pending.IsCompleted; i++)
        {
            SendFrom(BasePort + 8, 0.25f, sysId: 1, compId: 100);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        (await pending).ShouldBeNull();
    }

    [Fact]
    public async Task FilterByType_AcceptsAnySender_WhenIdsAreNull()
    {
        using var listener = new BroadcastListener(BasePort + 9);

        // Null opts out of the sender check, which is how a peripheral's messages are reached.
        var pending = listener.NextAsync<mavlink_attitude_t>(
            ArrivalBudget,
            systemId: null,
            componentId: null,
            cancellationToken: TestContext.Current.CancellationToken);

        for (int i = 0; i < 40 && !pending.IsCompleted; i++)
        {
            SendFrom(BasePort + 9, 1.5f, sysId: 7, compId: 154);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        var received = await pending;
        received.ShouldNotBeNull();
        received.Value.Payload.roll.ShouldBe(1.5f);
    }

    [Fact]
    public async Task Latest_ServesTheCurrentValueToALateSubscriber()
    {
        using var listener = new BroadcastListener(BasePort + 10);
        var cache = listener.Latest<mavlink_attitude_t>();

        // Prime the cache, then stop sending entirely.
        MavlinkMessage<mavlink_attitude_t>? primed = null;
        using (cache.Subscribe(v => primed ??= v))
        {
            await SendUntil(BasePort + 10, 1.25f, () => primed is not null);
        }

        primed.ShouldNotBeNull();

        // A brand-new subscriber gets the value with no further traffic. This is the difference
        // from Messages, which replays nothing.
        MavlinkMessage<mavlink_attitude_t>? late = null;
        using var subscription = cache.Subscribe(v => late ??= v);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        late.ShouldNotBeNull();
        late.Value.Payload.roll.ShouldBe(1.25f);

        // Newly reachable: the cached frame carries its own arrival time, so a caller can see the
        // real age rather than only trusting the StateFreshness bound.
        late.Value.ReceivedUtc.ShouldBeGreaterThan(DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public async Task Latest_ExpiresOnceNothingArrivesForStateFreshness()
    {
        using var listener = new BroadcastListener(
            BasePort + 11, stateFreshness: TimeSpan.FromMilliseconds(400));

        var cache = listener.Latest<mavlink_attitude_t>();

        MavlinkMessage<mavlink_attitude_t>? primed = null;
        using (cache.Subscribe(v => primed ??= v))
        {
            await SendUntil(BasePort + 11, 1.25f, () => primed is not null);
        }

        primed.ShouldNotBeNull();

        // Link goes quiet for longer than the window. A dead link must not keep looking healthy.
        await Task.Delay(TimeSpan.FromMilliseconds(700), TestContext.Current.CancellationToken);

        MavlinkMessage<mavlink_attitude_t>? stale = null;
        using var subscription = cache.Subscribe(v => stale ??= v);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        stale.ShouldBeNull("a value older than StateFreshness must not be served");
    }

    [Fact]
    public async Task Latest_StartsCachingWhenFirstRequested_NotAtConstruction()
    {
        using var listener = new BroadcastListener(BasePort + 12);

        // Traffic arrives before anyone asks for the cache.
        mavlink_attitude_t? observed = null;
        using (listener.Messages.Subscribe(_ => observed ??= default))
        {
            await SendUntil(BasePort + 12, 1.25f, () => observed is not null);
        }

        observed.ShouldNotBeNull();

        // The cache is created now, so it has not seen any of it.
        MavlinkMessage<mavlink_attitude_t>? cached = null;
        using var subscription = listener.Latest<mavlink_attitude_t>()
                                         .Subscribe(v => cached ??= v);
        await Task.Delay(150, TestContext.Current.CancellationToken);

        cached.ShouldBeNull("the cache only fills from messages arriving after it is first requested");
    }

    [Fact]
    public void Latest_ReusesOneCachePerSender()
    {
        using var listener = new BroadcastListener(BasePort + 13);

        // Same key must not create a second subject, or each call would subscribe to the stream
        // again and leak for the lifetime of the listener.
        listener.Latest<mavlink_attitude_t>()
            .ShouldBeSameAs(listener.Latest<mavlink_attitude_t>());

        listener.Latest<mavlink_attitude_t>(systemId: 2)
            .ShouldNotBeSameAs(listener.Latest<mavlink_attitude_t>());
    }

    [Fact]
    public async Task FilterByType_KeepsTheFrameHeader()
    {
        using var listener = new BroadcastListener(BasePort + 14);

        MavlinkMessage<mavlink_attitude_t>? frame = null;
        using var subscription = listener.FilterByType<mavlink_attitude_t>()
                                         .Subscribe(m => frame ??= m);

        await SendUntil(BasePort + 14, 0.75f, () => frame is not null);

        frame.ShouldNotBeNull();
        var header = frame.Value;

        // The metadata a projection to a bare payload would have thrown away.
        header.Sequence.ShouldBe((byte)7, "sequence is how a subscriber detects dropped frames");
        header.SystemId.ShouldBe((byte)1);
        header.ComponentId.ShouldBe((byte)1);
        header.ReceivedUtc.ShouldBeGreaterThan(DateTime.UtcNow.AddMinutes(-1));

        // MAVLink 2 truncates trailing zeros, so the wire length is <= the full struct. Comparing
        // the two is what distinguishes "field was zero" from "field was never sent".
        MavlinkRegistry.TryGet(header.MsgId, out var info).ShouldBeTrue();
        header.WirePayloadLength.ShouldBeLessThanOrEqualTo((byte)info.PayloadLength);

        // The payload, with the type stated once -- at the filter, not again here.
        header.Payload.roll.ShouldBe(0.75f);

        // The underlying frame stays reachable for anything the wrapper does not forward.
        header.Frame.MsgId.ShouldBe(header.MsgId);
    }

    [Fact]
    public async Task FilterByType_KeepsTheFrameHeader_AndHonoursTheSenderFilter()
    {
        using var listener = new BroadcastListener(BasePort + 15);

        MavlinkMessage<mavlink_attitude_t>? frame = null;
        using var subscription = listener.FilterByType<mavlink_attitude_t>()
                                         .Subscribe(m => frame ??= m);

        for (int i = 0; i < 20; i++)
        {
            SendFrom(BasePort + 15, 0.25f, sysId: 2, compId: 1);
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        frame.ShouldBeNull("the default sender filter applies here exactly as it does to FilterByType");
    }

    [Fact]
    public async Task FilterByType_MatchesNothing_ForANonDialectStruct()
    {
        using var listener = new BroadcastListener(BasePort + 16);

        // NotAMavlinkMessage has no message id, so MsgIdOf<T> falls back to its sentinel. Message
        // ids are 24-bit on the wire, so the sentinel can never collide with a real one and this
        // must stay empty no matter what arrives.
        int matched = 0;
        using var subscription = listener.FilterByType<NotAMavlinkMessage>(
            systemId: null, componentId: null).Subscribe(_ => Interlocked.Increment(ref matched));

        await SendUntil(BasePort + 16, 0.5f, () => false);

        Volatile.Read(ref matched).ShouldBe(0);
    }

    /// <summary>A plain unmanaged struct that is not part of the dialect.</summary>
    private struct NotAMavlinkMessage
    {
#pragma warning disable CS0649 // never assigned: the type exists only to be looked up and not found
        public int Unused;
#pragma warning restore CS0649
    }

    /// <summary>
    /// A subscription made before the type's dialect is registered starts matching once it is: an
    /// extension may register its dialect after the application has wired up its streams. The sender
    /// filter still applies on that path.
    /// </summary>
    [Fact]
    public async Task FilterByType_TypeRegisteredAfterSubscribing_StartsMatching()
    {
        const int port = BasePort + 30;
        using var listener = new BroadcastListener(port);

        // Registration is global, so the type and id are used by this test alone.
        MessageMetadata<LateFilteredMessage>.TryGetId(out _).ShouldBeFalse("the type must be unknown when subscribing");

        var received = new ConcurrentQueue<MavlinkMessage<LateFilteredMessage>>();
        using var subscription = listener.FilterByType<LateFilteredMessage>().Subscribe(received.Enqueue);

        MavlinkRegistry.RegisterMessage(LateFilteredMessage.Info);

        var deadline = DateTime.UtcNow + Loopback.ArrivalBudget;
        while (received.IsEmpty && DateTime.UtcNow < deadline)
        {
            Loopback.SendMessage(port, new LateFilteredMessage { value = 99 }, sysId: 2, compId: 1);
            Loopback.SendMessage(port, new LateFilteredMessage { value = 7 }, sysId: 1, compId: 1);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        received.ShouldNotBeEmpty("frames of a type registered after subscribing should match");
        received.ShouldAllBe(m => m.SystemId == 1 && m.Payload.value == 7, "system 2 is filtered out");
    }

    /// <summary>Known to the registry only once <see cref="FilterByType_TypeRegisteredAfterSubscribing_StartsMatching"/> registers it.</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]
    private struct LateFilteredMessage
    {
        public uint value;

        public static readonly MavlinkMessageInfo Info =
            new(42950, "TEST_LATE_FILTERED", 21, 4, typeof(LateFilteredMessage)) { MinPayloadLength = 4 };
    }

    [Fact]
    public async Task Messages_AreDeliveredOffTheCallersThread()
    {
        using var listener = new BroadcastListener(BasePort + 6);

        int callerThread = Environment.CurrentManagedThreadId;
        int? callbackThread = null;
        using var subscription = listener.Messages.Subscribe(
            _ => callbackThread ??= Environment.CurrentManagedThreadId);

        await SendUntil(BasePort + 6, 0.5f, () => callbackThread is not null);

        // Delivery is scheduled onto the parser thread. Were it inline on the receive loop instead,
        // a slow subscriber would stall ReceiveFromAsync and drop datagrams.
        callbackThread.ShouldNotBeNull();
        callbackThread.ShouldNotBe(callerThread);
    }
    /// <summary>
    /// Receives datagrams on its own port, so a test can prove where a send actually landed.
    /// </summary>
    /// <remarks>
    /// A bare <see cref="UdpClient"/> rather than another <see cref="BroadcastListener"/>: the
    /// question is only "did bytes arrive here", and a second listener would bring its own receive
    /// loop and Rx pipeline to the answer.
    /// </remarks>
    private sealed class DatagramSink : IDisposable
    {
        private readonly UdpClient _socket;

        internal DatagramSink(int port)
            => _socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));

        /// <summary>Waits for one datagram, or gives up.</summary>
        /// <param name="budget"> How long to wait. </param>
        /// <returns> True if something arrived. </returns>
        internal async Task<bool> ReceivedAsync(TimeSpan budget)
        {
            try
            {
                await _socket.ReceiveAsync().WaitAsync(budget, TestContext.Current.CancellationToken);
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public void Dispose() => _socket.Dispose();
    }

    /// <summary>
    /// With nowhere to send, Send says so -- and names all three ways to give it somewhere.
    /// </summary>
    [Fact]
    public void Send_WithNoTargetNoDefaultAndNoPeer_Throws()
    {
        using var listener = new BroadcastListener(BasePort + 19);

        var thrown = Should.Throw<InvalidOperationException>(
            () => listener.Send(new mavlink_heartbeat_t()));

        // The message is the whole value of this exception: all three remedies, because which one
        // applies depends on how the caller is using the listener.
        thrown.Message.ShouldContain(nameof(BroadcastListener.DefaultTarget));
        thrown.Message.ShouldContain(nameof(BroadcastListener.Peer));
        thrown.Message.ShouldContain("target");
    }

    /// <summary>
    /// A configured target can be addressed before the listener has heard anything at all.
    /// </summary>
    /// <remarks>
    /// This is the case <see cref="BroadcastListener.Peer"/> cannot cover: a vehicle that does not
    /// announce itself first has to be commanded before it has said anything.
    /// </remarks>
    [Fact]
    public async Task Send_UsesDefaultTarget_BeforeAnythingIsReceived()
    {
        const int sinkPort = BasePort + 20;
        using var sink = new DatagramSink(sinkPort);

        using var listener = new BroadcastListener(BasePort + 21)
        {
            DefaultTarget = new IPEndPoint(IPAddress.Loopback, sinkPort),
        };

        listener.Peer.ShouldBeNull("nothing has been received, so this test would prove nothing");

        listener.Send(new mavlink_heartbeat_t());

        (await sink.ReceivedAsync(ArrivalBudget)).ShouldBeTrue(
            "the send did not reach the configured DefaultTarget");
    }

    /// <summary>
    /// A configured target outranks whoever was last heard from.
    /// </summary>
    /// <remarks>
    /// The point of the ordering. On a port several systems broadcast to, resolving to
    /// <see cref="BroadcastListener.Peer"/> would let a neighbour talking at the wrong moment
    /// silently redirect the next command; a configured target is never reassigned by traffic.
    /// </remarks>
    [Fact]
    public async Task Send_PrefersDefaultTarget_OverPeer()
    {
        const int sinkPort = BasePort + 22;
        const int listenPort = BasePort + 23;

        using var sink = new DatagramSink(sinkPort);

        using var listener = new BroadcastListener(listenPort)
        {
            DefaultTarget = new IPEndPoint(IPAddress.Loopback, sinkPort),
        };

        // Establish Peer from a different endpoint, so the two candidates are genuinely distinct.
        await SendUntil(listenPort, 1.0f, () => listener.Peer is not null);
        listener.Peer.ShouldNotBeNull();
        listener.Peer!.Port.ShouldNotBe(sinkPort);

        listener.Send(new mavlink_heartbeat_t());

        (await sink.ReceivedAsync(ArrivalBudget)).ShouldBeTrue(
            "the send went to Peer rather than to the configured DefaultTarget");
    }

    /// <summary>
    /// A per-call target still outranks the configured default.
    /// </summary>
    [Fact]
    public async Task Send_PrefersAnExplicitTarget_OverDefaultTarget()
    {
        const int explicitPort = BasePort + 25;
        const int defaultPort = BasePort + 26;

        using var addressed = new DatagramSink(explicitPort);
        using var configured = new DatagramSink(defaultPort);

        using var listener = new BroadcastListener(BasePort + 27)
        {
            DefaultTarget = new IPEndPoint(IPAddress.Loopback, defaultPort),
        };

        listener.Send(new mavlink_heartbeat_t(),
                      new IPEndPoint(IPAddress.Loopback, explicitPort));

        (await addressed.ReceivedAsync(ArrivalBudget)).ShouldBeTrue(
            "the per-call target was ignored");

        // Proving the absence matters as much as the arrival: a send that reached both would mean
        // the resolution had turned into a broadcast rather than a choice.
        (await configured.ReceivedAsync(Loopback.NegativeWait)).ShouldBeFalse(
            "the send also reached DefaultTarget, so the per-call target did not replace it");
    }

    /// <summary>
    /// One subscriber's throw must not stop delivery to the others.
    /// </summary>
    /// <remarks>
    /// Every subscriber runs on the one parser thread, and Rx does not route an observer's own throw
    /// to <c>OnError</c>: it unwinds into the scheduler. Unprotected, that kills the thread, and every
    /// other subscription on this listener goes silent with no error anywhere. Only deliveries to the
    /// healthy subscriber <em>after</em> the throw count, since those are the ones a dead thread
    /// would never make.
    /// </remarks>
    [Fact]
    public async Task AThrowingSubscriber_DoesNotStopDeliveryToOthers()
    {
        const int port = BasePort + 28;
        using var listener = new BroadcastListener(port);

        var reported = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var errors = listener.SubscriberErrors.Subscribe(e => reported.TrySetResult(e));

        int threw = 0;
        using var faulty = listener.FilterByType<mavlink_attitude_t>().Subscribe(_ =>
        {
            Volatile.Write(ref threw, 1);
            throw new InvalidOperationException("subscriber bug");
        });

        int deliveredAfter = 0;
        using var healthy = listener.FilterByType<mavlink_attitude_t>().Subscribe(_ =>
        {
            if (Volatile.Read(ref threw) == 1)
            {
                Interlocked.Increment(ref deliveredAfter);
            }
        });

        await SendUntil(port, 1.0f, () => Volatile.Read(ref deliveredAfter) >= 2);

        Volatile.Read(ref threw).ShouldBe(1, "the faulty subscriber was never called");
        Volatile.Read(ref deliveredAfter).ShouldBeGreaterThanOrEqualTo(
            2, "delivery to a healthy subscriber stopped after another subscriber threw");

        var error = await reported.Task.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);
        error.ShouldBeOfType<InvalidOperationException>().Message.ShouldBe("subscriber bug");
    }

    /// <summary>
    /// A <see cref="BroadcastListener.SubscriberErrors"/> handler that throws is itself caught --
    /// once, without looping on its own report, and without stopping delivery.
    /// </summary>
    /// <remarks>
    /// The report of a fault is delivered through the same guarded scheduler that caught it, so a
    /// throwing error handler produces a second report. That terminates only because Rx detaches the
    /// handler after its first throw; this pins that, so a change there shows up as a failure here
    /// rather than as a spinning parser thread.
    /// </remarks>
    [Fact]
    public async Task AThrowingSubscriberErrorsHandler_IsContainedOnce()
    {
        const int port = BasePort + 29;
        using var listener = new BroadcastListener(port);

        int errorHandlerCalls = 0;
        using var errors = listener.SubscriberErrors.Subscribe(_ =>
        {
            Interlocked.Increment(ref errorHandlerCalls);
            throw new InvalidOperationException("error handler bug");
        });

        int threw = 0;
        using var faulty = listener.FilterByType<mavlink_attitude_t>().Subscribe(_ =>
        {
            Volatile.Write(ref threw, 1);
            throw new InvalidOperationException("subscriber bug");
        });

        int deliveredAfter = 0;
        using var healthy = listener.FilterByType<mavlink_attitude_t>().Subscribe(_ =>
        {
            if (Volatile.Read(ref threw) == 1)
            {
                Interlocked.Increment(ref deliveredAfter);
            }
        });

        await SendUntil(port, 1.0f, () => Volatile.Read(ref deliveredAfter) >= 2);
        await Task.Delay(Loopback.NegativeWait, TestContext.Current.CancellationToken);

        Volatile.Read(ref deliveredAfter).ShouldBeGreaterThanOrEqualTo(
            2, "a throwing SubscriberErrors handler stopped delivery");
        Volatile.Read(ref errorHandlerCalls).ShouldBe(
            1, "the throwing error handler was called again, so its own report looped back to it");
    }
}
