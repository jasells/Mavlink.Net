using MavLink.Net;
using MavLink.Net.Utilities;

namespace UnitTests;

/// <summary>
/// Offline checks for <see cref="MavController"/>: discovery, the readiness contract, the named
/// message streams, and the disposal order it exists to encapsulate.
/// </summary>
/// <remarks>
/// <para>
/// A synthetic sender over loopback rather than a mock, as in the other classes here -- the behaviour
/// under test includes the real handshake, so a mock would only assert the handshake it was written
/// to expect. No PX4 SITL and no firewall rule needed.
/// </para>
/// <para>
/// Ports count up from <see cref="BasePort"/>, clear of the bands used by
/// <see cref="BroadcastListenerTests"/> (20991), <see cref="MavCommanderTests"/> (21050),
/// <see cref="GcsHeartbeatTests"/> (21100) and <see cref="BroadcastListenerDisposalTests"/> (21150).
/// See <see cref="Loopback"/> for why a clash between bands fails silently rather than loudly.
/// </para>
/// </remarks>
public class MavlinkControllerTests
{
    private const int BasePort = 21200;

    /// <summary>The system id the synthetic vehicle announces itself with.</summary>
    /// <remarks>
    /// Deliberately not 1. Addressing the system that announced itself, rather than assuming the
    /// conventional autopilot id, is the reason <see cref="MavController.StartAsync"/> discovers
    /// at all -- a test using 1 would pass against a controller that simply hardcoded it.
    /// </remarks>
    private const byte VehicleSystem = 7;

    private const byte AutopilotComponent = (byte)MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1;

    /// <summary>How long to keep sending before giving up on a message that should arrive.</summary>
    private static readonly TimeSpan ArrivalBudget = Loopback.ArrivalBudget;

    /// <summary>Long enough to be sure the pipeline has finished with a message already sent.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>A handshake budget short enough to let a negative test finish quickly.</summary>
    private static readonly TimeSpan ShortHandshake = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Short enough to watch several ticks quickly, long enough that loopback delivery is never the
    /// reason one is missing. Mirrors <see cref="MavCommanderTests"/>.
    /// </summary>
    private static readonly TimeSpan FastHeartbeat = TimeSpan.FromMilliseconds(40);

    private static mavlink_heartbeat_t VehicleHeartbeat => new()
    {
        type = MAV_TYPE.FIXED_WING,
        autopilot = MAV_AUTOPILOT.PX4,
        system_status = MAV_STATE.STANDBY,
        mavlink_version = 3,
    };

    /// <summary>
    /// Starts a controller against a synthetic vehicle that heartbeats until the handshake lands.
    /// </summary>
    /// <param name="port"> The controller's port. </param>
    /// <param name="heartbeat"> Whether the controller runs a GCS heartbeat of its own. </param>
    /// <returns> The started controller. </returns>
    private static async Task<MavController> StartedAsync(int port, bool heartbeat = false)
    {
        var mav = new MavController(port)
        {
            SendHeartbeat = heartbeat,
            HeartbeatPeriod = FastHeartbeat,
        };

        var starting = mav.StartAsync(TestContext.Current.CancellationToken);

        // HEARTBEAT only: Loopback.SendUntil carries ATTITUDE, which can never satisfy the handshake,
        // so routing through it here would simply burn the whole arrival budget before this loop ran.
        await BeatUntilStarted(port, starting);

        (await starting).ShouldBeTrue("the synthetic vehicle never completed the handshake");

        return mav;
    }

    /// <summary>
    /// Sends HEARTBEATs until the awaited start completes.
    /// </summary>
    /// <param name="port"> The controller's port. </param>
    /// <param name="starting"> The in-flight start. </param>
    /// <param name="sysId"> The system id to announce as. </param>
    /// <returns> A task that completes when the start does, or the budget expires. </returns>
    private static async Task BeatUntilStarted(int port, Task<bool> starting, byte sysId = VehicleSystem)
    {
        var deadline = DateTime.UtcNow + ArrivalBudget;

        while (!starting.IsCompleted && DateTime.UtcNow < deadline)
        {
            Loopback.SendMessage(port, VehicleHeartbeat, sysId, AutopilotComponent);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task StartAsync_DiscoversTheTargetSystemFromTheFirstHeartbeat()
    {
        const int port = BasePort;
        await using var mav = new MavController(port) { SendHeartbeat = false };

        var starting = mav.StartAsync(TestContext.Current.CancellationToken);
        await BeatUntilStarted(port, starting);

        (await starting).ShouldBeTrue();

        mav.IsStarted.ShouldBeTrue();
        mav.TargetSystem.ShouldBe(VehicleSystem);
        mav.Commander.ShouldNotBeNull();
        mav.Commander!.TargetSystem.ShouldBe(VehicleSystem);
    }

    /// <summary>
    /// No vehicle is an ordinary outcome, reported rather than thrown.
    /// </summary>
    /// <remarks>
    /// The useful diagnostic for this -- is the simulator up, is the firewall rule in place -- belongs
    /// at the call site, which is the whole reason this returns a bool. See the remarks on StartAsync.
    /// </remarks>
    [Fact]
    public async Task StartAsync_WithNoHeartbeat_ReturnsFalse()
    {
        await using var mav = new MavController(BasePort + 1)
        {
            SendHeartbeat = false,
            HandshakeTimeout = ShortHandshake,
        };

        (await mav.StartAsync(TestContext.Current.CancellationToken)).ShouldBeFalse();

        mav.IsStarted.ShouldBeFalse();
        mav.Commander.ShouldBeNull();
        mav.TargetSystem.ShouldBeNull();
    }

    /// <summary>
    /// A failed start must leave the controller reusable rather than wedged.
    /// </summary>
    /// <remarks>
    /// "The simulator was not up yet" is the expected reason for false. Forcing a caller to rebuild
    /// the controller -- and so rebind the port -- in order to try again would be hostile.
    /// </remarks>
    [Fact]
    public async Task StartAsync_AfterAFailedStart_CanBeRetried()
    {
        const int port = BasePort + 2;
        await using var mav = new MavController(port)
        {
            SendHeartbeat = false,
            HandshakeTimeout = ShortHandshake,
        };

        (await mav.StartAsync(TestContext.Current.CancellationToken)).ShouldBeFalse();

        var retry = mav.StartAsync(TestContext.Current.CancellationToken);
        await BeatUntilStarted(port, retry);

        (await retry).ShouldBeTrue("a failed start left the controller unusable");
        mav.TargetSystem.ShouldBe(VehicleSystem);
    }

    [Fact]
    public async Task StartAsync_AfterSucceeding_Throws()
    {
        await using var mav = await StartedAsync(BasePort + 3);

        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => mav.StartAsync(TestContext.Current.CancellationToken));

        thrown.Message.ShouldContain(nameof(MavController.StartAsync));
    }

    /// <summary>
    /// Before a vehicle is found, readiness is reported as null rather than as an exception.
    /// </summary>
    [Fact]
    public void Commander_BeforeStart_IsNull()
    {
        using var mav = new MavController(BasePort + 4) { SendHeartbeat = false };

        mav.Commander.ShouldBeNull();
        mav.TargetSystem.ShouldBeNull();
        mav.IsStarted.ShouldBeFalse();

        // The listener exists from construction -- that is the half with no handshake dependency.
        mav.Listener.ShouldNotBeNull();
    }

    /// <summary>
    /// The streams throw rather than quietly matching every system, which is the trap the nullable
    /// system id on FilterByType makes easy to fall into.
    /// </summary>
    /// <param name="stream"> Which named stream to read. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData("Heartbeat", 5)]
    [InlineData("SystemStatus", 6)]
    [InlineData("Attitude", 7)]
    [InlineData("StatusText", 8)]
    [InlineData("Parameter", 9)]
    public void NamedStreams_BeforeStart_Throw(string stream, int portOffset)
    {
        using var mav = new MavController(BasePort + portOffset) { SendHeartbeat = false };

        var thrown = Should.Throw<InvalidOperationException>(() => Read(mav, stream));

        thrown.Message.ShouldContain(nameof(MavController.StartAsync));
    }

    /// <summary>
    /// Once disposed the listener's own guard surfaces, so the caller is told what actually went wrong.
    /// </summary>
    [Fact]
    public async Task NamedStreams_AfterDispose_ThrowObjectDisposed()
    {
        var mav = await StartedAsync(BasePort + 10);
        await mav.DisposeAsync();

        var thrown = Should.Throw<ObjectDisposedException>(() => Read(mav, "Heartbeat"));

        thrown.ObjectName.ShouldBe(typeof(BroadcastListener).FullName);
    }

    [Fact]
    public async Task Commander_AfterStart_CarriesTheConfiguredCustomizations()
    {
        const int port = BasePort + 11;
        var ackTimeout = TimeSpan.FromMilliseconds(250);

        await using var mav = new MavController(port)
        {
            SendHeartbeat = false,
            AckTimeout = ackTimeout,
            Attempts = 5,
        };

        var starting = mav.StartAsync(TestContext.Current.CancellationToken);
        await BeatUntilStarted(port, starting);
        (await starting).ShouldBeTrue();

        var cmdr = mav.Commander.ShouldNotBeNull();
        cmdr.TargetSystem.ShouldBe(VehicleSystem);
        cmdr.TargetComponent.ShouldBe(AutopilotComponent);
        cmdr.DefaultTimeout.ShouldBe(ackTimeout);
        cmdr.Attempts.ShouldBe(5);
    }

    [Fact]
    public async Task Commander_WithoutAHeartbeat_RunsNone()
    {
        await using var mav = await StartedAsync(BasePort + 12, heartbeat: false);

        mav.Commander!.Heartbeat.ShouldBeNull();
    }

    /// <param name="stream"> Which named stream to subscribe to. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData("Heartbeat", 13)]
    [InlineData("SystemStatus", 14)]
    [InlineData("Attitude", 15)]
    [InlineData("StatusText", 16)]
    [InlineData("Parameter", 17)]
    public async Task NamedStreams_DeliverMatchingMessages(string stream, int portOffset)
    {
        int port = BasePort + portOffset;
        await using var mav = await StartedAsync(port);

        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = Subscribe(mav, stream, () => arrived.TrySetResult());

        await SendUntil(port, stream, () => arrived.Task.IsCompleted, VehicleSystem, AutopilotComponent);

        arrived.Task.IsCompleted.ShouldBeTrue($"{stream}Rx never delivered a matching message");
    }

    /// <summary>
    /// A controller addresses one vehicle, so another system's traffic must not reach these.
    /// </summary>
    [Fact]
    public async Task NamedStreams_FilterByTargetSystem()
    {
        const int port = BasePort + 18;
        await using var mav = await StartedAsync(port);

        int seen = 0;
        using var subscription = mav.AttitudeRx.Subscribe(_ => Interlocked.Increment(ref seen));

        // A different system on the same port. The listener decodes it; this stream must not.
        for (int i = 0; i < 5; i++)
        {
            Loopback.SendMessage(
                port,
                new mavlink_attitude_t { roll = 0.5f },
                sysId: (byte)(VehicleSystem + 1),
                compId: AutopilotComponent);
        }

        await Task.Delay(Loopback.NegativeWait, TestContext.Current.CancellationToken);

        Volatile.Read(ref seen).ShouldBe(0, "a message from another system reached a vehicle-scoped stream");
    }

    /// <summary>
    /// None of these replay, which for HEARTBEAT is a correctness requirement and not a preference.
    /// </summary>
    /// <remarks>
    /// A cached heartbeat can satisfy a wait for a mode the vehicle entered before the command that
    /// was meant to cause it -- the verification then proves nothing. The others are live for cheaper
    /// reasons: continuous telemetry gains little from a cache, and a one-slot replay cannot represent
    /// a parameter set or a log at all.
    /// </remarks>
    /// <param name="stream"> Which named stream to test. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData("Heartbeat", 19)]
    [InlineData("SystemStatus", 20)]
    [InlineData("Attitude", 21)]
    [InlineData("StatusText", 22)]
    [InlineData("Parameter", 23)]
    public async Task NamedStreams_DoNotReplayToLateSubscribers(string stream, int portOffset)
    {
        int port = BasePort + portOffset;
        await using var mav = await StartedAsync(port);

        Send(port, stream, VehicleSystem, AutopilotComponent);
        await Task.Delay(SettleDelay, TestContext.Current.CancellationToken);

        // Subscribing only now. A replay buffer would hand over the message above.
        int seen = 0;
        using var subscription = Subscribe(mav, stream, () => Interlocked.Increment(ref seen));

        await Task.Delay(Loopback.NegativeWait, TestContext.Current.CancellationToken);

        Volatile.Read(ref seen).ShouldBe(0, $"{stream}Rx replayed a message sent before subscribing");
    }

    /// <summary>
    /// STATUSTEXT is the one stream not filtered by component, because peripherals emit it too.
    /// </summary>
    [Fact]
    public async Task StatusTextRx_AcceptsAnyComponent()
    {
        const int port = BasePort + 24;
        await using var mav = await StartedAsync(port);

        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = mav.StatusTextRx.Subscribe(_ => arrived.TrySetResult());

        const byte camera = (byte)MAV_COMPONENT.MAV_COMP_ID_CAMERA;
        var deadline = DateTime.UtcNow + ArrivalBudget;

        while (!arrived.Task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Loopback.SendMessage(port, new mavlink_statustext_t(), VehicleSystem, camera);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        arrived.Task.IsCompleted.ShouldBeTrue("StatusTextRx dropped a message from a peripheral component");
    }

    [Fact]
    public void Dispose_BeforeStart_IsClean()
    {
        var mav = new MavController(BasePort + 25) { SendHeartbeat = false };

        Should.NotThrow(mav.Dispose);

        mav.Listener.IsDisposed.ShouldBeTrue();
        mav.Listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    /// <summary>
    /// How long the pinned subscriber holds the listener's receive loop open.
    /// </summary>
    /// <remarks>
    /// The test samples the heartbeat count halfway through, so each half must be long enough for a
    /// 40ms heartbeat to tick several times even on a loaded agent. Bounded rather than released by the
    /// test so a regression cannot hang the run.
    /// </remarks>
    private static readonly TimeSpan PinDuration = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The reason this type exists: the commander stops before the listener it sends on closes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reverse the two calls in <c>MavlinkController.Dispose</c> and this goes red. Getting it to do
    /// so reliably takes work, and the reason is worth recording: with the two disposals adjacent the
    /// window between them is microseconds, and <see cref="Timer"/> on Windows cannot tick faster than
    /// about 15ms, so a heartbeat simply never lands in the gap. A test that merely asserts
    /// <see cref="GcsHeartbeat.Failures"/> is zero passes against both orders and proves nothing.
    /// </para>
    /// <para>
    /// So the window is widened deterministically instead. A <c>PacketRx</c> subscriber runs inline on
    /// the receive thread -- that is its documented contract -- so a handler that blocks holds the
    /// loop open, and the listener's teardown cannot get past joining it. Disposing the listener then
    /// takes <see cref="PinDuration"/> rather than microseconds, which is many heartbeat periods. In the
    /// correct order the heartbeat is already stopped before any of that starts, so no tick can reach
    /// the closing socket; reversed, every tick in the window does.
    /// </para>
    /// <para>
    /// The count is sampled halfway through the pinned window, while Dispose is still running, and
    /// compared with the count once it returns. An earlier version took the count just before calling
    /// Dispose, which failed on CI: a tick landing between that read and the heartbeat stopping is
    /// legitimate -- the listener is still fully open then -- but it looked like a send after Dispose.
    /// Sampling inside the window ignores everything before Dispose starts and still catches the
    /// reversed order, which keeps ticking through the second half.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task Dispose_StopsTheHeartbeatBeforeClosingTheListener()
    {
        const int port = BasePort + 26;
        var mav = await StartedAsync(port, heartbeat: true);

        var heartbeat = mav.Commander!.Heartbeat.ShouldNotBeNull();

        // Wait for it to actually be sending, so a frozen count means "stopped" and not "never ran".
        var deadline = DateTime.UtcNow + ArrivalBudget;
        while (heartbeat.Sent == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        heartbeat.Sent.ShouldBeGreaterThan(0, "the GCS heartbeat never got going");
        heartbeat.Failures.ShouldBe(0, "a send failed before teardown even started");

        // Pin the receive loop so the listener cannot finish disposing quickly. Only the first packet
        // pins; the time it started anchors the mid-window sample below.
        using var pinned = new ManualResetEventSlim(false);
        long pinStarted = 0;
        using var pin = mav.Listener.PacketRx.Subscribe(_ =>
        {
            if (Interlocked.CompareExchange(ref pinStarted, Environment.TickCount64, 0) == 0)
            {
                pinned.Set();
                Thread.Sleep(PinDuration);
            }
        });

        var pinDeadline = DateTime.UtcNow + ArrivalBudget;
        while (!pinned.IsSet && DateTime.UtcNow < pinDeadline)
        {
            Loopback.SendMessage(port, VehicleHeartbeat, VehicleSystem, AutopilotComponent);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        pinned.IsSet.ShouldBeTrue("the receive loop never entered the pinned handler");

        // Dispose on another thread, so the count can be read while it is still running.
        var disposing = Task.Run(mav.Dispose, TestContext.Current.CancellationToken);

        var midWindow = TimeSpan.FromMilliseconds(Interlocked.Read(ref pinStarted) + (long)(PinDuration / 2).TotalMilliseconds
                                                  - Environment.TickCount64);
        if (midWindow > TimeSpan.Zero)
        {
            await Task.Delay(midWindow, TestContext.Current.CancellationToken);
        }

        disposing.IsCompleted.ShouldBeFalse("the pin should still be holding the listener's disposal open");
        int sentMidDispose = heartbeat.Sent;

        await disposing.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);

        heartbeat.Sent.ShouldBe(sentMidDispose,
                                "a heartbeat was sent while the listener was closing, so the commander was stopped second");
        heartbeat.Failures.ShouldBe(
            0, "a heartbeat reached the listener while it was closing, so the commander was stopped second");
        mav.Listener.IsDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task Dispose_CanBeCalledMoreThanOnce()
    {
        var mav = await StartedAsync(BasePort + 27);

        Should.NotThrow(mav.Dispose);
        Should.NotThrow(mav.Dispose);

        mav.Listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    [Fact]
    public async Task DisposeAsync_AfterDispose_IsHarmless()
    {
        var mav = await StartedAsync(BasePort + 28);

        mav.Dispose();
        await Should.NotThrowAsync(async () => await mav.DisposeAsync());

        mav.Listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    [Fact]
    public async Task DisposeAsync_JoinsTheListener()
    {
        var mav = await StartedAsync(BasePort + 29);

        await mav.DisposeAsync();

        mav.Listener.ReceiveLoopJoined.ShouldBe(true);
        mav.Listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    [Fact]
    public async Task StartAsync_AfterDispose_Throws()
    {
        var mav = new MavController(BasePort + 30) { SendHeartbeat = false };
        await mav.DisposeAsync();

        var thrown = await Should.ThrowAsync<ObjectDisposedException>(
            () => mav.StartAsync(TestContext.Current.CancellationToken));

        thrown.ObjectName.ShouldBe(typeof(MavController).FullName);
    }

    #region parameters

    /// <summary>A per-attempt budget short enough to let a timeout test finish quickly.</summary>
    private static readonly TimeSpan ShortAttempt = TimeSpan.FromMilliseconds(75);

    /// <summary>
    /// A PARAM_VALUE with an empty <c>param_id</c> is refused by the cache, not fatal to the pipeline.
    /// </summary>
    /// <remarks>
    /// The regression this pins: the cache's feed is an observer on the listener's parser thread, and
    /// it used to index on the name unconditionally. A null key threw inside OnNext, which Rx does not
    /// route to OnError -- it unwinds into the scheduler and ends the test host.
    /// </remarks>
    [Fact]
    public async Task ParameterWithEmptyId_IsNotCachedAndDoesNotBreakThePipeline()
    {
        const int port = BasePort + 31;
        await using var mav = await StartedAsync(port);

        // Seen on ParameterRx proves the cache feed, subscribed earlier on the same thread, saw it too.
        var nameless = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (mav.ParameterRx.Subscribe(_ => nameless.TrySetResult()))
        {
            await SendUntil(port, "Parameter", () => nameless.Task.IsCompleted, VehicleSystem, AutopilotComponent);
        }

        nameless.Task.IsCompleted.ShouldBeTrue("the nameless PARAM_VALUE never arrived");

        // And the pipeline is still delivering afterwards.
        var after = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (mav.AttitudeRx.Subscribe(_ => after.TrySetResult()))
        {
            await SendUntil(port, "Attitude", () => after.Task.IsCompleted, VehicleSystem, AutopilotComponent);
        }

        after.Task.IsCompleted.ShouldBeTrue("nothing was delivered after a nameless PARAM_VALUE");
        mav.CachedParameters.ShouldBeEmpty();
        mav.Listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    /// <summary>
    /// A lookup misses for two different reasons, and both answer the same way: a name the cache
    /// could never hold, and a well-formed name it simply has not seen.
    /// </summary>
    /// <remarks>
    /// The <see cref="System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute"/> on the out parameter
    /// is a promise to callers, so the miss is asserted on both halves: the answer and the value.
    /// </remarks>
    /// <param name="name"> The <c>param_id</c> to look up. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData(null, 44)]
    [InlineData("", 45)]
    [InlineData("   ", 46)]
    [InlineData("SENS_BARO_QNH_TOO", 47)]   // 17 characters, one over Param.MaxIdLength.
    [InlineData("NEVER_CACHED", 48)]        // Well-formed, never read.
    public void TryGetParameter_WithoutAHit_IsAMiss(string? name, int portOffset)
    {
        using var mav = new MavController(BasePort + portOffset) { SendHeartbeat = false };

        mav.TryGetParameter(name!, out var value).ShouldBeFalse();
        value.ShouldBeNull();
    }

    [Fact]
    public void GetParameterAsync_BeforeStart_Throws()
    {
        using var mav = new MavController(BasePort + 32) { SendHeartbeat = false };

        var thrown = Should.Throw<InvalidOperationException>(
            () => mav.GetParameterAsync("SENS_BARO_QNH", cancellationToken: TestContext.Current.CancellationToken));

        thrown.Message.ShouldContain(nameof(MavController.StartAsync));
    }

    /// <summary>
    /// No reply is reported in the outcome after every attempt, not thrown.
    /// </summary>
    [Fact]
    public async Task GetParameterAsync_WithNoReply_TimesOut()
    {
        await using var mav = await StartedAsync(BasePort + 33);

        var outcome = await mav.GetParameterAsync(
            "SENS_BARO_QNH", timeout: ShortAttempt, cancellationToken: TestContext.Current.CancellationToken);

        outcome.IsTimeout.ShouldBeTrue();
        outcome.Attempts.ShouldBe(mav.Attempts);
        mav.CachedParameters.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetParameterAsync_WhenAnswered_CachesTheReply()
    {
        const int port = BasePort + 34;
        const string name = "SENS_BARO_QNH";
        await using var mav = await StartedAsync(port);

        var reading = mav.GetParameterAsync(
            name, forceRefresh: true, timeout: ArrivalBudget, cancellationToken: TestContext.Current.CancellationToken);

        await AnswerUntil(port, reading, NamedParameter(name, 1013.25f, index: 0, count: 1));

        var outcome = await reading;
        outcome.Received.ShouldBeTrue();
        outcome.Value.ShouldBe(1013.25f);

        mav.TryGetParameter(name, out var cached).ShouldBeTrue();
        cached!.Value.ShouldBe(1013.25f);
        cached.SystemId.ShouldBe(VehicleSystem);
        cached.ComponentId.ShouldBe(AutopilotComponent);

        // Second read is served without the link.
        var again = await mav.GetParameterAsync(name, cancellationToken: TestContext.Current.CancellationToken);
        again.IsCacheHit.ShouldBeTrue();
        again.Value.ShouldBe(1013.25f);
    }

    /// <summary>
    /// The echo is the value to believe, because the vehicle may clamp what it was sent.
    /// </summary>
    [Fact]
    public async Task SetParameterAsync_ReturnsAndCachesTheEcho()
    {
        const int port = BasePort + 35;
        const string name = "MPC_XY_VEL_MAX";
        await using var mav = await StartedAsync(port);

        var setting = mav.SetParameterAsync(
            name, 30f, MAV_PARAM_TYPE.REAL32, timeout: ArrivalBudget,
            cancellationToken: TestContext.Current.CancellationToken);

        // Clamped, as PX4 would.
        await AnswerUntil(port, setting, NamedParameter(name, 20f, index: 0, count: 1));

        var outcome = await setting;
        outcome.Received.ShouldBeTrue();
        outcome.Value.ShouldBe(20f);
        mav.CachedParameters[name].Value.ShouldBe(20f);
    }

    [Fact]
    public async Task LoadAllParametersAsync_ReturnsTheCache()
    {
        const int port = BasePort + 36;
        await using var mav = await StartedAsync(port);

        string[] names = ["PARAM_A", "PARAM_B", "PARAM_C"];

        var loading = mav.LoadAllParametersAsync(
            timeout: ArrivalBudget, cancellationToken: TestContext.Current.CancellationToken);

        await AnswerUntil(
            port,
            loading,
            names.Select((n, i) => NamedParameter(n, i, (ushort)i, (ushort)names.Length)).ToArray());

        var loaded = await loading;
        loaded.ShouldBeSameAs(mav.CachedParameters);
        loaded.Keys.ShouldBe(names, ignoreOrder: true);
        loaded.Values.ShouldAllBe(p => p.SystemId == VehicleSystem);
    }

    /// <param name="name"> The <c>param_id</c>. </param>
    /// <param name="value"> The value. </param>
    /// <param name="index"> The <c>param_index</c>. </param>
    /// <param name="count"> The <c>param_count</c>. </param>
    /// <returns> A PARAM_VALUE as the vehicle would report it. </returns>
    private static mavlink_param_value_t NamedParameter(string name, float value, ushort index, ushort count)
    {
        var p = new mavlink_param_value_t
        {
            param_value = value,
            param_type = MAV_PARAM_TYPE.REAL32,
            param_index = index,
            param_count = count,
            param_id = name,
        };

        return p;
    }

    /// <summary>
    /// Plays the vehicle: resends the replies until the request completes, because the synthetic
    /// sender cannot see the request and UDP on loopback may drop.
    /// </summary>
    /// <param name="port"> The controller's port. </param>
    /// <param name="request"> The in-flight request. </param>
    /// <param name="replies"> The PARAM_VALUEs to answer with. </param>
    /// <returns> A task that completes when the request does, or the budget expires. </returns>
    private static async Task AnswerUntil(int port, Task request, params mavlink_param_value_t[] replies)
    {
        var deadline = DateTime.UtcNow + ArrivalBudget;

        while (!request.IsCompleted && DateTime.UtcNow < deadline)
        {
            foreach (var reply in replies)
            {
                Loopback.SendMessage(port, reply, VehicleSystem, AutopilotComponent);
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
    #endregion

    #region errors

    [Fact]
    public async Task Errors_ReportsAParameterWithAnEmptyId()
    {
        const int port = BasePort + 37;
        await using var mav = await StartedAsync(port);

        var reported = new TaskCompletionSource<MavMessageException>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var errors = mav.Errors.OfType<MavMessageException>().Subscribe(e => reported.TrySetResult(e));

        await SendUntil(port, "Parameter", () => reported.Task.IsCompleted, VehicleSystem, AutopilotComponent);

        reported.Task.IsCompleted.ShouldBeTrue("a nameless PARAM_VALUE was dropped without being reported");

        var error = await reported.Task;
        error.Origin.ShouldBe(nameof(MavController.ParameterRx));
        error.SystemId.ShouldBe(VehicleSystem);
        error.ComponentId.ShouldBe(AutopilotComponent);
    }

    /// <summary>
    /// A throwing handler is reported and loses its own subscription, and nobody else's.
    /// </summary>
    /// <remarks>
    /// Unguarded, the first throw would unwind into the listener's scheduler and stop delivery on
    /// every stream -- so continued delivery to a healthy subscriber on the same stream, after the
    /// throw, is the proof, not just the report. The faulty one is detached by Rx itself, which is
    /// pinned here too so a change in that contract is noticed rather than assumed.
    /// </remarks>
    [Fact]
    public async Task Errors_ReportsAThrowingHandler_AndOthersKeepReceiving()
    {
        const int port = BasePort + 38;
        await using var mav = await StartedAsync(port);

        var reported = new TaskCompletionSource<MavSubscriberException>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var errors = mav.Errors.OfType<MavSubscriberException>().Subscribe(e => reported.TrySetResult(e));

        int faultyCalls = 0;
        using var faulty = mav.AttitudeRx.Subscribe(_ =>
        {
            Interlocked.Increment(ref faultyCalls);
            throw new InvalidOperationException("handler bug");
        });

        // Counted only once the throw has been reported, so these are all deliveries after it.
        int healthyAfter = 0;
        using var healthy = mav.AttitudeRx.Subscribe(_ =>
        {
            if (reported.Task.IsCompleted)
            {
                Interlocked.Increment(ref healthyAfter);
            }
        });

        await SendUntil(
            port, "Attitude", () => Volatile.Read(ref healthyAfter) >= 2, VehicleSystem, AutopilotComponent);

        reported.Task.IsCompleted.ShouldBeTrue("the handler's throw was not reported");
        Volatile.Read(ref healthyAfter).ShouldBeGreaterThanOrEqualTo(2, "delivery stopped after a handler threw");
        Volatile.Read(ref faultyCalls).ShouldBe(1, "Rx no longer detaches an observer that throws");

        var error = await reported.Task;
        error.Origin.ShouldBe(nameof(MavController.AttitudeRx));
        error.InnerException.ShouldBeOfType<InvalidOperationException>().Message.ShouldBe("handler bug");
        mav.Listener.ReceiveLoop.IsFaulted.ShouldBeFalse();
    }

    /// <summary>
    /// A throwing <see cref="MavController.Errors"/> handler cannot be reported to itself, but it
    /// must not take the pipeline down either.
    /// </summary>
    [Fact]
    public async Task Errors_AThrowingErrorsHandler_DoesNotStopDelivery()
    {
        const int port = BasePort + 39;
        await using var mav = await StartedAsync(port);

        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var errors = mav.Errors.Subscribe(_ =>
        {
            called.TrySetResult();
            throw new InvalidOperationException("error handler bug");
        });

        await SendUntil(port, "Parameter", () => called.Task.IsCompleted, VehicleSystem, AutopilotComponent);
        called.Task.IsCompleted.ShouldBeTrue("the Errors handler was never called");

        var after = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (mav.AttitudeRx.Subscribe(_ => after.TrySetResult()))
        {
            await SendUntil(port, "Attitude", () => after.Task.IsCompleted, VehicleSystem, AutopilotComponent);
        }

        after.Task.IsCompleted.ShouldBeTrue("a throwing Errors handler stopped delivery");
    }

    /// <summary>
    /// Frame errors come through as <see cref="MavFrameException"/>, and before any vehicle is
    /// found -- none of the error stream depends on one.
    /// </summary>
    [Fact]
    public async Task Errors_BeforeStart_ReportsFrameErrors()
    {
        const int port = BasePort + 40;
        await using var mav = new MavController(port) { SendHeartbeat = false };

        var reported = new TaskCompletionSource<MavFrameException>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var errors = mav.Errors.OfType<MavFrameException>().Subscribe(e => reported.TrySetResult(e));

        var deadline = DateTime.UtcNow + ArrivalBudget;
        while (!reported.Task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Loopback.SendRaw(port, [0x00, 0x01, 0x02, 0x03]);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        reported.Task.IsCompleted.ShouldBeTrue("a rejected frame was not reported");
        var error = await reported.Task;
        error.Status.ShouldNotBe(MavlinkFrameStatus.Ok);
        error.Origin.ShouldBe(nameof(BroadcastListener.FrameErrors));
    }

    /// <summary>
    /// A throw from a subscriber the controller does not guard -- one on the raw listener -- still
    /// reaches <see cref="MavController.Errors"/>, through the listener's backstop.
    /// </summary>
    [Fact]
    public async Task Errors_ReportsAThrowingRawListenerSubscriber()
    {
        const int port = BasePort + 43;
        await using var mav = await StartedAsync(port);

        var reported = new TaskCompletionSource<MavSubscriberException>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var errors = mav.Errors.OfType<MavSubscriberException>().Subscribe(e => reported.TrySetResult(e));

        using var raw = mav.Listener.FilterByType<mavlink_attitude_t>(VehicleSystem, AutopilotComponent)
            .Subscribe(_ => throw new InvalidOperationException("raw subscriber bug"));

        await SendUntil(port, "Attitude", () => reported.Task.IsCompleted, VehicleSystem, AutopilotComponent);

        reported.Task.IsCompleted.ShouldBeTrue("a throwing raw listener subscriber was not reported");

        var error = await reported.Task;
        error.Origin.ShouldBe(nameof(MavController.Listener));
        error.InnerException.ShouldBeOfType<InvalidOperationException>().Message.ShouldBe("raw subscriber bug");
    }

    [Fact]
    public async Task Errors_CompletesOnDispose()
    {
        var mav = await StartedAsync(BasePort + 41);

        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var errors = mav.Errors.Subscribe(_ => { }, () => completed.TrySetResult());

        await mav.DisposeAsync();

        await completed.Task.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Errors_AfterDispose_ThrowsObjectDisposed()
    {
        var mav = new MavController(BasePort + 42) { SendHeartbeat = false };
        await mav.DisposeAsync();

        var thrown = Should.Throw<ObjectDisposedException>(() => mav.Errors);

        thrown.ObjectName.ShouldBe(typeof(BroadcastListener).FullName);
    }
    #endregion

    #region stream dispatch helpers

    /// <summary>
    /// Reads a named stream property, so a theory can exercise all five by name.
    /// </summary>
    /// <remarks>
    /// Reading is what throws -- the guard is on property access, not on subscribe -- so this is
    /// enough for the negative tests on its own.
    /// </remarks>
    /// <param name="mav"> The controller. </param>
    /// <param name="stream"> The stream name. </param>
    private static void Read(MavController mav, string stream)
    {
        switch (stream)
        {
            case "Heartbeat": _ = mav.HeartbeatRx; break;
            case "SystemStatus": _ = mav.SystemStatusRx; break;
            case "Attitude": _ = mav.AttitudeRx; break;
            case "StatusText": _ = mav.StatusTextRx; break;
            case "Parameter": _ = mav.ParameterRx; break;
            default: throw new ArgumentOutOfRangeException(nameof(stream), stream, "unknown stream");
        }
    }

    /// <param name="mav"> The controller. </param>
    /// <param name="stream"> The stream name. </param>
    /// <param name="onNext"> Invoked per message. </param>
    /// <returns> Disposing this ends the subscription. </returns>
    private static IDisposable Subscribe(MavController mav, string stream, Action onNext)
        => stream switch
        {
            "Heartbeat" => mav.HeartbeatRx.Subscribe(_ => onNext()),
            "SystemStatus" => mav.SystemStatusRx.Subscribe(_ => onNext()),
            "Attitude" => mav.AttitudeRx.Subscribe(_ => onNext()),
            "StatusText" => mav.StatusTextRx.Subscribe(_ => onNext()),
            "Parameter" => mav.ParameterRx.Subscribe(_ => onNext()),
            _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, "unknown stream"),
        };

    ///<summary>
    /// Sends Heartbeat, SystemStatus, Attitude, StatusText, Parameter messages.
    /// Note: Parameter messages will invoke errors on a consuming <see cref="MavController"/>
    /// due to empty <see cref="mavlink_param_value_t.param_id"/>
    ///</summary>
    /// <param name="port"> The controller's port. </param>
    /// <param name="stream"> Which message type to send. </param>
    /// <param name="sysId"> Sending system id. </param>
    /// <param name="compId"> Sending component id. </param>
    private static void Send(int port, string stream, byte sysId, byte compId)
    {
        switch (stream)
        {
            case "Heartbeat":
                Loopback.SendMessage(port, VehicleHeartbeat, sysId, compId);
                break;
            case "SystemStatus":
                Loopback.SendMessage(port, new mavlink_sys_status_t { load = 250 }, sysId, compId);
                break;
            case "Attitude":
                Loopback.SendMessage(port, new mavlink_attitude_t { roll = 0.25f }, sysId, compId);
                break;
            case "StatusText":
                Loopback.SendMessage(port, new mavlink_statustext_t(), sysId, compId);
                break;
            case "Parameter":
                Loopback.SendMessage(port, new mavlink_param_value_t { param_count = 1 }, sysId, compId);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(stream), stream, "unknown stream");
        }
    }

    /// <summary>
    /// Resends until the work completes, because UDP on loopback may drop.
    /// Sends paramters that should invoke errors on the Error stream.
    /// </summary>
    /// <param name="port"> The controller's port. </param>
    /// <param name="stream"> Which message type to send. </param>
    /// <param name="complete"> Polled; sending stops as soon as it returns true. </param>
    /// <param name="sysId"> Sending system id. </param>
    /// <param name="compId"> Sending component id. </param>
    /// <returns> A task that completes when the predicate does, or the budget expires. </returns>
    private static async Task SendUntil(int port, string stream, Func<bool> complete, byte sysId, byte compId)
    {
        var deadline = DateTime.UtcNow + ArrivalBudget;

        while (!complete() && DateTime.UtcNow < deadline)
        {
            Send(port, stream, sysId, compId);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
    #endregion
}
