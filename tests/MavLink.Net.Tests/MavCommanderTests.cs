using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Offline checks for command/ack correlation, driven by a synthetic vehicle over loopback.
/// </summary>
/// <remarks>
/// <para>
/// A real socket rather than a mock, for the same reason the <see cref="BroadcastListener"/> tests
/// use one: the behaviour under test is the ordering between subscribing, sending and receiving, and
/// a mock would only assert the ordering it was written to expect.
/// </para>
/// <para>
/// The fake vehicle can be told to swallow the first N commands. That is not a contrived case: acks
/// go missing against real SITL about one run in three, which is what made the integration ack test
/// flaky before retries existed. Where they were lost was never established -- see the remarks on
/// <see cref="MavCommander"/>.
/// </para>
/// <para>
/// Ports count up from <see cref="BasePort"/>, clear of the bands the <see cref="BroadcastListener"/>
/// test classes use. See <see cref="Loopback"/> for why a clash here would fail silently.
/// </para>
/// </remarks>
public class MavCommanderTests
{
    private const int BasePort = 21050;

    // Per attempt. Loopback is immediate, so this only has to outlast scheduling jitter -- and four
    // of the six tests below deliberately burn two or three whole copies of it waiting for acks that
    // never come, so it is the single biggest lever on this class's run time.
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromMilliseconds(75);

    // How many acks the "drops a few, then answers" scenario withholds. Two rather than one so a
    // resend is proved to repeat rather than merely to happen once, and comfortably under the
    // commander's Attempts so the command still gets through.
    private const int DropCount = 2;

    /// <summary>
    /// One command sent to a fake vehicle, and everything a test needs to judge it.
    /// </summary>
    /// <remarks>
    /// Owns the vehicle, so a test disposes this and not the vehicle directly.
    /// </remarks>
    /// <param name="Vehicle"> The vehicle that received the command. </param>
    /// <param name="Result"> What the commander reported. </param>
    private sealed record Exchange(FakeVehicle Vehicle, CommandOutcome Result) : IAsyncDisposable
    {
        /// <inheritdoc/>
        public ValueTask DisposeAsync() => Vehicle.DisposeAsync();
    }

    /// <summary>
    /// Brings up a fake vehicle and sends it one command.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Shared so that each claim about the outcome can be its own test without repeating the arrange
    /// and act. A failing assertion then names the property that broke, rather than being the first
    /// of five in a test called "returns the vehicle's result".
    /// </para>
    /// <para>
    /// Each caller passes its own port. A second bind on one already in use succeeds silently and
    /// splits the datagram stream rather than failing -- see <see cref="Loopback"/> -- so a reused
    /// port here would surface as an unrelated test going intermittently quiet.
    /// </para>
    /// </remarks>
    /// <param name="port"> The listener port, unique to the calling test. </param>
    /// <param name="dropFirst"> How many commands the vehicle ignores before acking. </param>
    /// <returns> The vehicle and the outcome. The caller owns both. </returns>
    private static async Task<Exchange> SendOneCommandAsync(int port, int dropFirst)
    {
        var vehicle = new FakeVehicle(port, dropFirst);

        try
        {
            await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

            var result = await vehicle.Commander.SendCommandAsync(
                MAVLink.MAV_CMD.REQUEST_MESSAGE,
                new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
                cancellationToken: TestContext.Current.CancellationToken);

            return new Exchange(vehicle, result);
        }
        catch
        {
            // The vehicle is holding a bound socket and the caller has no reference to it yet.
            await vehicle.DisposeAsync();
            throw;
        }
    }

    #region acked on the first attempt
    [Fact]
    public void Constructor_ShouldUseDefaultHeartbeatPeriod_WhenSendHeartbeatIsTrue()
    {

        using var listener = new BroadcastListener(BasePort - 1050);
        var commander = new MavCommander(listener, 1, 1, sendHeartbeat: true);

        commander.Heartbeat.ShouldNotBeNull(); 
    }

    [Fact]
    public void Constructor_ShouldUseDefaultHeartbeatPeriod_WhenSendHeartbeatIsFalse()
    {

        using var listener = new BroadcastListener(BasePort);
        var commander = new MavCommander(listener, 1, 1, sendHeartbeat: false);

        commander.Heartbeat.ShouldBeNull();
    }

    [Fact]
    public async Task SendCommandAsync_ReturnsTheVehiclesResult()
    {
        await using var acked = await SendOneCommandAsync(BasePort, dropFirst: 0);

        acked.Result.Result.ShouldBe(MAVLink.MAV_RESULT.ACCEPTED);
    }

    [Fact]
    public async Task SendCommandAsync_DoesNotResendWhenAckedFirstTime()
    {
        await using var acked = await SendOneCommandAsync(BasePort + 36, dropFirst: 0);

        acked.Vehicle.CommandsReceived.ShouldBe(1, "a command acked first time should not be resent");
    }

    [Fact]
    public async Task SendCommandAsync_OutcomeNamesTheCommandThatWasSent()
    {
        await using var acked = await SendOneCommandAsync(BasePort + 37, dropFirst: 0);

        acked.Result.Command.ShouldBe(MAVLink.MAV_CMD.REQUEST_MESSAGE);
    }

    [Fact]
    public async Task SendCommandAsync_ReportsOneAttemptWhenAckedFirstTime()
    {
        await using var acked = await SendOneCommandAsync(BasePort + 38, dropFirst: 0);

        // Separate from CommandsReceived above: that is the fake vehicle's bookkeeping, this is what
        // the commander tells a caller, and the outcome is the only one of the two a caller can see.
        acked.Result.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task SendCommandAsync_ReportsNoLostAcksWhenAckedFirstTime()
    {
        await using var acked = await SendOneCommandAsync(BasePort + 39, dropFirst: 0);

        acked.Result.LostAcks.ShouldBe(0);
    }

    [Fact]
    public async Task SendCommandAsync_ReportsAcknowledgedWhenAckedFirstTime()
    {
        await using var acked = await SendOneCommandAsync(BasePort + 40, dropFirst: 0);

        acked.Result.Acknowledged.ShouldBeTrue();
    }
    #endregion

    #region acks dropped, then answered
    [Fact]
    public async Task SendCommandAsync_ResendsUntilAcknowledged()
    {
        // The vehicle ignores the first two commands outright, as PX4 does when it drops an ack.
        await using var resent = await SendOneCommandAsync(BasePort + 1, dropFirst: DropCount);

        resent.Result.Result.ShouldBe(MAVLink.MAV_RESULT.ACCEPTED, "the third attempt was acked");
    }

    [Fact]
    public async Task SendCommandAsync_ReportsAsManyAttemptsAsTheVehicleSaw()
    {
        await using var resent = await SendOneCommandAsync(BasePort + 41, dropFirst: DropCount);

        resent.Vehicle.CommandsReceived.ShouldBe(resent.Result.Attempts,
                                                 "the reported attempt count is the caller's only "
                                                 + "view of how many commands actually went out");
    }

    [Fact]
    public async Task SendCommandAsync_ReportsAcknowledgedAfterResending()
    {
        await using var resent = await SendOneCommandAsync(BasePort + 42, dropFirst: DropCount);

        resent.Result.Acknowledged.ShouldBeTrue();
    }

    [Fact]
    public async Task SendCommandAsync_CountsTheDroppedAcksAsLost()
    {
        await using var resent = await SendOneCommandAsync(BasePort + 43, dropFirst: DropCount);

        // What the retries cost, which is the whole point of reporting an outcome rather than a bare
        // result: against SITL this is the difference between a 3s case and a 12s one.
        resent.Result.LostAcks.ShouldBe(DropCount,
                                        "the first two attempts should be unanswered in this test");
    }

    [Fact]
    public async Task SendCommandAsync_ElapsedSpansEveryAttempt()
    {
        await using var resent = await SendOneCommandAsync(BasePort + 44, dropFirst: DropCount);

        // A lower bound, not a window: the two dropped attempts each had to wait out a whole budget,
        // so Elapsed cannot be one attempt's worth. Asserting a ceiling would just be timing-flaky.
        resent.Result.Elapsed.ShouldBeGreaterThan(AttemptTimeout,
                                                  "Elapsed should span every attempt, not just the acked one");
    }

    [Fact]
    public async Task SendCommandAsync_IncrementsTheConfirmationByte()
    {
        await using var resent = await SendOneCommandAsync(BasePort + 2, dropFirst: DropCount);

        // 0 on the first transmission, then incremented: this is how a receiver tells a resend from
        // a genuinely repeated command.
        resent.Vehicle.Confirmations.ShouldBe([(byte)0, (byte)1, (byte)2]);
    }
    #endregion

    #region never acknowledged
    [Fact]
    public async Task SendCommandAsync_ReturnsNullWhenNeverAcknowledged()
    {
        await using var silent = await SendOneCommandAsync(BasePort + 3, dropFirst: int.MaxValue);

        // Null rather than FAILED: "we never heard back" and "the vehicle refused" are different
        // problems, and a caller will want to do different things about them.
        silent.Result.Result.ShouldBeNull();
    }

    [Fact]
    public async Task SendCommandAsync_SendsEveryAttemptWhenNeverAcknowledged()
    {
        await using var silent = await SendOneCommandAsync(BasePort + 45, dropFirst: int.MaxValue);

        silent.Vehicle.CommandsReceived.ShouldBe(silent.Vehicle.Commander.Attempts,
                                                 "every attempt should be sent");
    }

    [Fact]
    public async Task SendCommandAsync_ReportsNotAcknowledgedWhenNeverAcknowledged()
    {
        await using var silent = await SendOneCommandAsync(BasePort + 46, dropFirst: int.MaxValue);

        silent.Result.Acknowledged.ShouldBeFalse();
    }

    [Fact]
    public async Task SendCommandAsync_ReportsEveryAttemptWhenNeverAcknowledged()
    {
        await using var silent = await SendOneCommandAsync(BasePort + 47, dropFirst: int.MaxValue);

        silent.Result.Attempts.ShouldBe(silent.Vehicle.Commander.Attempts);
    }

    [Fact]
    public async Task SendCommandAsync_CountsEveryAttemptAsLostWhenNeverAcknowledged()
    {
        await using var silent = await SendOneCommandAsync(BasePort + 48, dropFirst: int.MaxValue);

        // Every attempt is a lost ack when none was answered, rather than Attempts - 1.
        silent.Result.LostAcks.ShouldBe(silent.Vehicle.Commander.Attempts);
    }
    #endregion

    [Fact]
    public async Task SendCommandAsync_IgnoresAnAckForADifferentCommand()
    {
        await using var vehicle = new FakeVehicle(BasePort + 4, dropFirst: 0)
        {
            AckAs = MAVLink.MAV_CMD.COMPONENT_ARM_DISARM,
        };

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var result = await vehicle.Commander.SendCommandAsync(
            MAVLink.MAV_CMD.REQUEST_MESSAGE,
            new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
            cancellationToken: TestContext.Current.CancellationToken);

        result.Result.ShouldBeNull("an ack naming a different command must not satisfy this wait");
    }

    [Fact]
    public async Task SendCommandAsync_WaitsPastAnInProgressAck()
    {
        // Answers the first attempt with IN_PROGRESS and then the real outcome, the way a vehicle
        // reports a long-running command.
        await using var vehicle = new FakeVehicle(BasePort + 5, dropFirst: 0) { InProgressFirst = true };

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var result = await vehicle.Commander.SendCommandAsync(
            MAVLink.MAV_CMD.REQUEST_MESSAGE,
            new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
            cancellationToken: TestContext.Current.CancellationToken);

        result.Result.ShouldBe(MAVLink.MAV_RESULT.ACCEPTED,
                        "IN_PROGRESS is a progress update, not an outcome, so it must not end the wait");
    }

    /// <summary>
    /// A budget too small to observe an ack must be refused, and refused before anything is sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>new TimeSpan(5)</c> is the <c>TimeSpan(long ticks)</c> constructor: 500 nanoseconds, not
    /// five seconds. <c>CancelAfter</c> truncates that to zero and cancels the ack wait at once.
    /// </para>
    /// <para>
    /// The second assertion is the one that matters. Before the guard existed this did not merely
    /// return null -- it transmitted every attempt first, and the vehicle executed every one. Against
    /// SITL that showed up as four mode-change lines on the
    /// console while <c>SendCommandAsync</c> reported that no acknowledgement had arrived. Null is
    /// documented to mean "we never heard back"; this made it mean "the aircraft did as it was told
    /// and I am telling you otherwise", which is the worse of the two to hand a caller.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task SendCommandAsync_RejectsATimeoutTooSmallToObserveAnAck()
    {
        await using var vehicle = new FakeVehicle(BasePort + 6, dropFirst: 0);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => vehicle.Commander.SendCommandAsync(
                      MAVLink.MAV_CMD.REQUEST_MESSAGE,
                      new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
                      new TimeSpan(5),
                      TestContext.Current.CancellationToken));

        // Settle first. Proving an absence is the one thing that cannot be done with a signal, and
        // asserting the instant the throw lands would pass whether or not a datagram is in flight --
        // which it did, when this was written without the delay.
        await Task.Delay(Loopback.NegativeWait, TestContext.Current.CancellationToken);

        vehicle.CommandsReceived.ShouldBe(
            0, "a command whose ack cannot possibly be observed must not reach the vehicle");
    }

    /// <summary>
    /// The boundary: one millisecond survives <c>CancelAfter</c>'s truncation, so it is allowed.
    /// </summary>
    /// <remarks>
    /// Asserts only that the call is permitted, with a vehicle that never answers. Expecting a
    /// delivered ack inside 1ms would be a bet on loopback scheduling; null is the honest outcome
    /// and keeps this test deterministic.
    /// </remarks>
    [Fact]
    public async Task SendCommandAsync_AcceptsTheSmallestUsableTimeout()
    {
        await using var vehicle = new FakeVehicle(BasePort + 7, dropFirst: int.MaxValue);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var result = await vehicle.Commander.SendCommandAsync(
            MAVLink.MAV_CMD.REQUEST_MESSAGE,
            new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
            TimeSpan.FromMilliseconds(1),
            TestContext.Current.CancellationToken);

        result.Result.ShouldBeNull("the vehicle never answers, so a timeout is the expected outcome");
        vehicle.CommandsReceived.ShouldBe(vehicle.Commander.Attempts,
                                          "a usable timeout must still transmit every attempt");
    }

    /// <summary>
    /// The other entry point carries the same guard, and the same promise about not transmitting.
    /// </summary>
    [Fact]
    public async Task RequestMessageAsync_RejectsATimeoutTooSmallToObserveAReply()
    {
        await using var vehicle = new FakeVehicle(BasePort + 8, dropFirst: 0);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => vehicle.Commander.RequestMessageAsync(
                      (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME,
                      new TimeSpan(5),
                      TestContext.Current.CancellationToken));

        await Task.Delay(Loopback.NegativeWait, TestContext.Current.CancellationToken);

        vehicle.CommandsReceived.ShouldBe(0);
    }

    /// <summary>
    /// DO_SET_MODE carries the PX4 mode in its params, not in a custom_mode word: commander reads
    /// param1 as base_mode and param2/param3 as the custom main/sub mode.
    /// </summary>
    [Fact]
    public async Task SendSetCustomModeAsync_EncodesTheModeInTheParams()
    {
        await using var vehicle = new FakeVehicle(BasePort + 9, dropFirst: 0);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var result = await vehicle.Commander.SendSetCustomModeAsync(
            Px4CustomMode.Manual,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Result.ShouldBe(MAVLink.MAV_RESULT.ACCEPTED);

        var sent = vehicle.LastCommand.ShouldNotBeNull();
        sent.command.ShouldBe((ushort)MAVLink.MAV_CMD.DO_SET_MODE);
        sent.param1.ShouldBe((float)MAVLink.MAV_MODE_FLAG.CUSTOM_MODE_ENABLED);
        sent.param2.ShouldBe((float)Px4CustomMode.Manual);
        sent.param3.ShouldBe(0f);
    }

    /// <summary>
    /// HEARTBEAT.custom_mode is the firmware's px4_custom_mode union: main_mode in byte 2, sub_mode
    /// in byte 3.
    /// </summary>
    [Fact]
    public void Px4CustomMode_DecodesTheHeartbeatUnion()
    {
        uint customMode = (4u << 24) | ((uint)Px4CustomMode.Auto << 16);

        Px4CustomMode.MainMode(customMode).ShouldBe(Px4CustomMode.Auto);
        Px4CustomMode.SubMode(customMode).ShouldBe((byte)4);
        Px4CustomMode.IsCustomModeEnabled((byte)MAVLink.MAV_MODE_FLAG.CUSTOM_MODE_ENABLED).ShouldBeTrue();
        Px4CustomMode.IsCustomModeEnabled(0).ShouldBeFalse();
    }

    /// <summary>
    /// Names follow the firmware's PX4_CUSTOM_MAIN_MODE / PX4_CUSTOM_SUB_MODE_AUTO enums, and
    /// values outside them are shown rather than guessed.
    /// </summary>
    [Theory]
    [InlineData(Px4CustomMode.Manual, 0, "MANUAL")]
    [InlineData(3, 0, "POSCTL")]
    [InlineData(Px4CustomMode.Auto, 4, "AUTO.MISSION")]
    [InlineData(Px4CustomMode.Auto, 7, "AUTO.RTGS")]
    [InlineData(Px4CustomMode.Auto, 9, "AUTO.UNKNOWN(9)")]
    [InlineData(Px4CustomMode.Manual, 2, "MANUAL.UNKNOWN(2)")]
    [InlineData(11, 0, "UNKNOWN(11)")]
    [InlineData(0, 0, "UNKNOWN(0)")]
    public void Px4CustomMode_NamesModesAsTheFirmwareDoes(byte main, byte sub, string expected)
    {
        uint customMode = ((uint)sub << 24) | ((uint)main << 16);

        Px4CustomMode.Name(customMode).ShouldBe(expected);
    }

    [Fact]
    public void Px4CustomMode_NamesBaseModeFlags()
    {
        // What SITL reports in MANUAL.
        Px4CustomMode.BaseModeFlags(0x51).ShouldBe("CUSTOM_MODE_ENABLED|STABILIZE_ENABLED|MANUAL_INPUT_ENABLED");
        Px4CustomMode.BaseModeFlags(0x01).ShouldBe("CUSTOM_MODE_ENABLED");
        Px4CustomMode.BaseModeFlags(0).ShouldBe("NONE");
    }

    /// <summary>
    /// A commander presents itself as a GCS without being asked. Without the heartbeat PX4 declares
    /// the data link lost and a failsafe overrides whatever mode the commander set.
    /// </summary>
    [Fact]
    public async Task Constructor_StartsAGcsHeartbeat()
    {
        await using var vehicle = new FakeVehicle(BasePort + 10, dropFirst: 0);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var heartbeat = vehicle.Commander.Heartbeat.ShouldNotBeNull();
        var deadline = DateTime.UtcNow + Loopback.ArrivalBudget;

        // Ticks before the peer is known are skipped, so wait for one that had somewhere to go.
        while (heartbeat.Sent == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        heartbeat.Sent.ShouldBeGreaterThan(0, "the commander never sent a GCS heartbeat");
        heartbeat.Failures.ShouldBe(0);
    }

    [Fact]
    public void Constructor_CanOptOutOfTheHeartbeat()
    {
        using var listener = new BroadcastListener(BasePort + 11);
        using var commander = new MavCommander(listener, sendHeartbeat: false);

        commander.Heartbeat.ShouldBeNull();
    }

    /// <summary>
    /// Disposing stops the heartbeat, and stops it synchronously: nothing may go out on the listener
    /// once Dispose has returned, or a caller disposing the listener next could race a tick.
    /// </summary>
    [Fact]
    public async Task Dispose_StopsTheHeartbeat()
    {
        await using var vehicle = new FakeVehicle(BasePort + 12, dropFirst: 0, FastHeartbeat);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);
        var heartbeat = vehicle.Commander.Heartbeat.ShouldNotBeNull();
        await WaitForHeartbeatsAsync(heartbeat, count: 2);

        vehicle.Commander.Dispose();
        int sentAtDispose = heartbeat.Sent;

        await Task.Delay(FastHeartbeat * 5, TestContext.Current.CancellationToken);

        heartbeat.Sent.ShouldBe(sentAtDispose, "no heartbeat may be sent after Dispose returns");
    }

    /// <summary>
    /// The listener is not owned, so disposing the commander must leave it able to send and receive.
    /// Proved by a second commander completing a full command round trip on it.
    /// </summary>
    [Fact]
    public async Task Dispose_LeavesTheListenerUsable()
    {
        await using var vehicle = new FakeVehicle(BasePort + 13, dropFirst: 0, FastHeartbeat);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);
        await WaitForHeartbeatsAsync(vehicle.Commander.Heartbeat.ShouldNotBeNull(), count: 1);

        vehicle.Commander.Dispose();

        using var second = new MavCommander(vehicle.Listener,
                                            targetSystem: 1,
                                            targetComponent: (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1,
                                            sendHeartbeat: false)
        {
            DefaultTimeout = AttemptTimeout,
        };

        var result = await second.SendCommandAsync(
            MAVLink.MAV_CMD.REQUEST_MESSAGE,
            new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
            cancellationToken: TestContext.Current.CancellationToken);

        result.Result.ShouldBe(MAVLink.MAV_RESULT.ACCEPTED, "disposing the commander must not close the listener");
    }

    /// <summary>
    /// Dispose may be called more than once, as the IDisposable contract requires. A <c>using</c>
    /// plus an explicit Dispose is the everyday way that happens.
    /// </summary>
    [Fact]
    public async Task Dispose_CanBeCalledMoreThanOnce()
    {
        await using var vehicle = new FakeVehicle(BasePort + 14, dropFirst: 0, FastHeartbeat);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);
        var heartbeat = vehicle.Commander.Heartbeat.ShouldNotBeNull();
        await WaitForHeartbeatsAsync(heartbeat, count: 1);

        Should.NotThrow(vehicle.Commander.Dispose);
        int sentAtDispose = heartbeat.Sent;
        Should.NotThrow(vehicle.Commander.Dispose);

        await Task.Delay(FastHeartbeat * 3, TestContext.Current.CancellationToken);

        heartbeat.Sent.ShouldBe(sentAtDispose, "a second Dispose must not restart anything");
    }

    [Fact]
    public void Dispose_WithoutAHeartbeat_IsHarmless()
    {
        using var listener = new BroadcastListener(BasePort + 15);
        var commander = new MavCommander(listener, sendHeartbeat: false);

        Should.NotThrow(commander.Dispose);
        Should.NotThrow(commander.Dispose);
    }

    /// <summary>
    /// The wrong disposal order -- listener first -- must not take the process down. The heartbeat
    /// ticks on a timer thread, where an unhandled exception is fatal, so a tick that meets a
    /// disposed socket has to be absorbed.
    /// </summary>
    [Fact]
    public async Task Dispose_AfterTheListenerIsDisposed_DoesNotThrow()
    {
        await using var vehicle = new FakeVehicle(BasePort + 16, dropFirst: 0, FastHeartbeat);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);
        var heartbeat = vehicle.Commander.Heartbeat.ShouldNotBeNull();
        await WaitForHeartbeatsAsync(heartbeat, count: 1);

        vehicle.Listener.Dispose();

        // Several ticks against the disposed listener. Were one to throw, the test host would crash
        // rather than this test fail.
        await Task.Delay(FastHeartbeat * 5, TestContext.Current.CancellationToken);
        int sentAfterListenerGone = heartbeat.Sent;

        Should.NotThrow(vehicle.Commander.Dispose);
        heartbeat.Sent.ShouldBe(sentAfterListenerGone);
    }

    /// <summary>
    /// Every command method refuses to run on a disposed commander, and refuses before transmitting.
    /// </summary>
    /// <remarks>
    /// Without the guard these all still worked after Dispose, just without the heartbeat -- so
    /// against a real vehicle they would succeed until its data-link timeout expired and then
    /// silently fail into a failsafe. A clear exception is the better contract.
    /// </remarks>
    /// <param name="method"> The command method under test. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData(nameof(MavCommander.SendCommandAsync), 17)]
    [InlineData(nameof(MavCommander.SendSetCustomModeAsync), 18)]
    [InlineData(nameof(MavCommander.RequestMessageAsync), 20)]
    public async Task CommandMethods_ThrowAfterDispose_WithoutTransmitting(string method, int portOffset)
    {
        await using var vehicle = new FakeVehicle(BasePort + portOffset, dropFirst: 0, FastHeartbeat);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var commander = vehicle.Commander;
        var ct = TestContext.Current.CancellationToken;
        commander.Dispose();

        Func<Task> call = method switch
        {
            nameof(MavCommander.SendCommandAsync) => () => commander.SendCommandAsync(
                MAVLink.MAV_CMD.REQUEST_MESSAGE,
                new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
                cancellationToken: ct),
            nameof(MavCommander.SendSetCustomModeAsync) => () => commander.SendSetCustomModeAsync(
                Px4CustomMode.Manual, cancellationToken: ct),
            nameof(MavCommander.RequestMessageAsync) => () => commander.RequestMessageAsync(
                (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME, cancellationToken: ct),
            _ => throw new ArgumentOutOfRangeException(nameof(method), method, "no call wired up for this method"),
        };

        await Should.ThrowAsync<ObjectDisposedException>(call);

        // Settle before proving an absence, as in the timeout-guard tests.
        await Task.Delay(Loopback.NegativeWait, ct);

        vehicle.CommandsReceived.ShouldBe(0, "a disposed commander must not reach the vehicle");
    }

    // Short enough to watch several ticks quickly, long enough that loopback delivery is never the
    // bottleneck.
    private static readonly TimeSpan FastHeartbeat = TimeSpan.FromMilliseconds(20);

    private static async Task WaitForHeartbeatsAsync(GcsHeartbeat heartbeat, int count)
    {
        var deadline = DateTime.UtcNow + Loopback.ArrivalBudget;

        // Ticks before the peer is known are skipped, so wait for ones that had somewhere to go.
        while (heartbeat.Sent < count && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        heartbeat.Sent.ShouldBeGreaterThanOrEqualTo(count, "the commander's heartbeat never got going");
    }

    /// <summary>
    /// Waits for every subscription on the listener's message stream to go away.
    /// </summary>
    /// <remarks>
    /// Polls rather than sleeping a fixed interval so the common case costs almost nothing, and
    /// bounded so a regression fails rather than hangs. The thing being proved is an absence, and
    /// the subscriptions in question are torn down by a cancellation that crosses the parser thread,
    /// so it is not instantaneous.
    /// </remarks>
    /// <param name="listener"> The listener to watch. </param>
    /// <returns> True if nothing is subscribed by the time the budget runs out. </returns>
    private static async Task<bool> WaitForNoMessageObserversAsync(BroadcastListener listener)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(1);

        while (DateTime.UtcNow < deadline && listener.HasMessageObservers)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        return !listener.HasMessageObservers;
    }

    /// <summary>
    /// A request whose command cannot be sent must not leave its response wait on the stream.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The response wait is armed before the command goes out, which is the whole point of the type.
    /// If the send then throws, nothing ever awaits that wait -- and simply returning does not clean
    /// it up. <c>using var deadline</c> runs <see cref="CancellationTokenSource.Dispose"/>, which
    /// tears down the pending <c>CancelAfter</c> timer <em>without</em> cancelling the token, so the
    /// token can never fire and the <c>ToTask</c> registration never runs. The subscription then
    /// sits on the message stream for the life of the listener, still being handed every message.
    /// </para>
    /// <para>
    /// A listener that has received nothing has a null <c>Peer</c>, so <c>Send</c> throws from inside
    /// <c>SendCommandAsync</c>. That is the real path, reached without any fault injection.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task RequestMessageAsync_WhenTheCommandCannotBeSent_LeavesNoSubscription()
    {
        using var listener = new BroadcastListener(BasePort + 21);
        using var commander = new MavCommander(listener, sendHeartbeat: false)
        {
            DefaultTimeout = AttemptTimeout,
        };

        await Should.ThrowAsync<InvalidOperationException>(
            () => commander.RequestMessageAsync(
                (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME,
                AttemptTimeout,
                TestContext.Current.CancellationToken));

        (await WaitForNoMessageObserversAsync(listener)).ShouldBeTrue(
            "the abandoned response wait is still subscribed to the message stream");
    }

    /// <summary>
    /// The same shape one level down: a failed send must not leave the ack wait behind either.
    /// </summary>
    /// <remarks>
    /// Milder than the request case, because <c>NextAsync</c> owns its own deadline and tears its
    /// subscription down when that expires -- so this one unwinds on its own eventually. It is here
    /// because "eventually" is not the contract, and because the abandoned task can fault.
    /// </remarks>
    [Fact]
    public async Task SendCommandAsync_WhenTheCommandCannotBeSent_LeavesNoSubscription()
    {
        using var listener = new BroadcastListener(BasePort + 22);
        using var commander = new MavCommander(listener, sendHeartbeat: false)
        {
            DefaultTimeout = AttemptTimeout,
        };

        await Should.ThrowAsync<InvalidOperationException>(
            () => commander.SendCommandAsync(
                MAVLink.MAV_CMD.REQUEST_MESSAGE,
                new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
                AttemptTimeout,
                TestContext.Current.CancellationToken));

        (await WaitForNoMessageObserversAsync(listener)).ShouldBeTrue(
            "the abandoned ack wait is still subscribed to the message stream");
    }

    /// <summary>
    /// A live commander over a dead listener must say the listener is the disposed one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>MavCommander.ThrowIfDisposed</c> only knows its own flag, so before the listener grew a
    /// guard this surfaced as a bare <see cref="ObjectDisposedException"/> naming <c>Socket</c>,
    /// raised from somewhere inside <c>Send</c> -- which points at the wrong object and the wrong
    /// layer. Asserting <see cref="ObjectDisposedException.ObjectName"/> is the point of the test;
    /// the exception type alone was already right.
    /// </para>
    /// <para>
    /// The probe covers the other half: the ack wait armed before the send is abandoned on this
    /// path, and a disposed listener completes the message stream underneath it, so that task can
    /// fault. Unobserved, it would resurface on the finalizer thread and be blamed on another test.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task CommandMethods_OverADisposedListener_NameTheListener()
    {
        using var probe = new UnobservedTaskExceptionProbe();

        await using var vehicle = new FakeVehicle(BasePort + 23, dropFirst: 0, FastHeartbeat);
        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        // The commander stays alive on purpose. Disposing the listener out from under it is the
        // order the documentation warns against, and the order a careless `using` produces.
        vehicle.Listener.Dispose();

        var thrown = await Should.ThrowAsync<ObjectDisposedException>(
            () => vehicle.Commander.SendCommandAsync(
                MAVLink.MAV_CMD.REQUEST_MESSAGE,
                new MAVLink.mavlink_command_long_t { param1 = (uint)MAVLink.MAVLINK_MSG_ID.SYSTEM_TIME },
                AttemptTimeout,
                TestContext.Current.CancellationToken));

        thrown.ObjectName.ShouldBe(typeof(BroadcastListener).FullName);

        probe.AssertClean();
    }

    /// <summary>
    /// A command whose payload rides in <c>param1</c> (DO_SET_SERVO: the servo instance).
    /// </summary>
    private const MAVLink.MAV_CMD Param1PayloadCommand = MAVLink.MAV_CMD.DO_SET_SERVO;

    /// <summary>
    /// A COMMAND_INT payload must survive every retry unchanged.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The regression test for a real defect. COMMAND_INT has no <c>confirmation</c> field, and an
    /// earlier version borrowed <c>param1</c> as a stand-in retry counter -- but <c>param1</c> is the
    /// payload. A request for item 7 went out as 0, then 1, then 2, then 3, and the
    /// acknowledgement for the first was returned as though the right thing had happened. Every
    /// caller was commanding a different target from the one it asked for, and nothing failed.
    /// </para>
    /// <para>
    /// The vehicle never acks here, so all <see cref="MavCommander.Attempts"/> go out and every one
    /// can be inspected. Asserting only the first would have passed against the bug.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task SendCommandInt_PreservesParam1AcrossEveryRetry()
    {
        const float commanded = 7f;
        const int attempts = 4;

        await using var vehicle = new FakeVehicle(BasePort + 31, dropFirst: int.MaxValue, FastHeartbeat);
        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var commander = new MavCommander(vehicle.Listener, targetSystem: 1, targetComponent: 1, null)
        {
            DefaultTimeout = AttemptTimeout,
            Attempts = attempts,
        };

        using (commander)
        {
            var result = await commander.SendCommandAsync(
                Param1PayloadCommand,
                new MAVLink.mavlink_command_int_t { param1 = commanded },
                AttemptTimeout,
                TestContext.Current.CancellationToken);

            result.Result.ShouldBeNull("the vehicle never acked, so this should have exhausted its attempts");
        }

        var sent = vehicle.IntCommands;

        sent.Count.ShouldBe(attempts, "every attempt should have reached the wire");

        foreach (var command in sent)
        {
            command.param1.ShouldBe(commanded, "a retry overwrote the caller's payload");
        }
    }

    /// <summary>
    /// Nothing else in the payload may be rewritten either.
    /// </summary>
    /// <remarks>
    /// Pins the whole struct rather than only the field that regressed, so the next attempt to find
    /// somewhere to hide a retry counter fails here instead of in the field.
    /// </remarks>
    [Fact]
    public async Task SendCommandInt_PreservesEveryPayloadField()
    {
        await using var vehicle = new FakeVehicle(BasePort + 32, dropFirst: int.MaxValue, FastHeartbeat);
        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var commander = new MavCommander(vehicle.Listener, targetSystem: 1, targetComponent: 1, null)
        {
            DefaultTimeout = AttemptTimeout,
            Attempts = 3,
        };

        var original = new MAVLink.mavlink_command_int_t
        {
            param1 = 1.5f,
            param2 = 2.5f,
            param3 = 3.5f,
            param4 = 4.5f,
            x = 123456,
            y = -654321,
            z = 42.25f,
            frame = (byte)MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT,
            current = 1,
            autocontinue = 1,
        };

        using (commander)
        {
            await commander.SendCommandAsync(
                Param1PayloadCommand, original, AttemptTimeout, TestContext.Current.CancellationToken);
        }

        foreach (var command in vehicle.IntCommands)
        {
            command.param1.ShouldBe(original.param1);
            command.param2.ShouldBe(original.param2);
            command.param3.ShouldBe(original.param3);
            command.param4.ShouldBe(original.param4);
            command.x.ShouldBe(original.x);
            command.y.ShouldBe(original.y);
            command.z.ShouldBe(original.z);
            command.frame.ShouldBe(original.frame);
            command.current.ShouldBe(original.current);
            command.autocontinue.ShouldBe(original.autocontinue);
        }
    }

    /// <summary>
    /// An acknowledged COMMAND_INT stops after one transmission.
    /// </summary>
    /// <remarks>
    /// The other half of the retry contract. Without it, a fix that simply stopped mutating the
    /// payload could equally have stopped retrying, and nothing would have noticed.
    /// </remarks>
    [Fact]
    public async Task SendCommandInt_WhenAcked_SendsOnce()
    {
        await using var vehicle = new FakeVehicle(BasePort + 33, dropFirst: 0, FastHeartbeat);
        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var commander = new MavCommander(vehicle.Listener, targetSystem: 1, targetComponent: 1, null)
        {
            DefaultTimeout = AttemptTimeout,
            Attempts = 4,
        };

        using (commander)
        {
            var result = await commander.SendCommandAsync(
                Param1PayloadCommand,
                new MAVLink.mavlink_command_int_t { param1 = 2f },
                AttemptTimeout,
                TestContext.Current.CancellationToken);

            result.Result.ShouldBe(MAVLink.MAV_RESULT.ACCEPTED);
        }

        // Settle before proving an absence, as the other negative assertions here do.
        await Task.Delay(Loopback.NegativeWait, TestContext.Current.CancellationToken);

        vehicle.IntCommands.Count.ShouldBe(1, "an acknowledged command was retried anyway");
    }

    /// <summary>
    /// The addressing defaults match the COMMAND_LONG overload.
    /// </summary>
    [Fact]
    public async Task SendCommandInt_FillsTargetFromTheCommander()
    {
        const byte vehicleSystem = 1;
        const byte vehicleComponent = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1;

        await using var vehicle = new FakeVehicle(BasePort + 34, dropFirst: 0, FastHeartbeat);
        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var commander = new MavCommander(vehicle.Listener, vehicleSystem, vehicleComponent, null)
        {
            DefaultTimeout = AttemptTimeout,
            Attempts = 1,
        };

        using (commander)
        {
            // Left at zero, which is what asks the commander to fill them in.
            await commander.SendCommandAsync(
                Param1PayloadCommand,
                new MAVLink.mavlink_command_int_t { param1 = 3f },
                AttemptTimeout,
                TestContext.Current.CancellationToken);
        }

        var sent = vehicle.IntCommands.ShouldHaveSingleItem();
        sent.target_system.ShouldBe(vehicleSystem);
        sent.target_component.ShouldBe(vehicleComponent);
        sent.command.ShouldBe((ushort)Param1PayloadCommand);
    }

    /// <summary>
    /// An explicitly addressed COMMAND_INT is not overwritten by the commander's defaults.
    /// </summary>
    [Fact]
    public async Task SendCommandInt_KeepsAnExplicitTarget()
    {
        const byte otherSystem = 9;
        const byte otherComponent = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_CAMERA;

        await using var vehicle = new FakeVehicle(BasePort + 35, dropFirst: int.MaxValue, FastHeartbeat);
        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var commander = new MavCommander(vehicle.Listener, targetSystem: 1, targetComponent: 1, null)
        {
            DefaultTimeout = AttemptTimeout,
            Attempts = 1,
        };

        using (commander)
        {
            await commander.SendCommandAsync(
                Param1PayloadCommand,
                new MAVLink.mavlink_command_int_t
                {
                    param1 = 4f,
                    target_system = otherSystem,
                    target_component = otherComponent,
                },
                AttemptTimeout,
                TestContext.Current.CancellationToken);
        }

        var sent = vehicle.IntCommands.ShouldHaveSingleItem();
        sent.target_system.ShouldBe(otherSystem);
        sent.target_component.ShouldBe(otherComponent);
    }

    /// <summary>
    /// A listener, a commander, and a synthetic vehicle answering it over loopback.
    /// </summary>
    private sealed class FakeVehicle : IAsyncDisposable
    {
        private const byte VehicleSystem = 1;
        private const byte VehicleComponent = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1;

        private readonly UdpClient _socket;
        private readonly CancellationTokenSource _canceller = new();
        private readonly Task _loop;
        private readonly int _dropFirst;
        private readonly List<byte> _confirmations = [];

        /// <summary>Every COMMAND_INT received, in order, dropped or not. Guarded by _confirmations.</summary>
        private readonly List<MAVLink.mavlink_command_int_t> _intCommands = [];
        private readonly MAVLink.MavlinkParse _parse = new();
        private int _commandsReceived;
        private MAVLink.mavlink_command_long_t? _lastCommand;

        /// <param name="listenerPort"> The listener's port. </param>
        /// <param name="dropFirst"> How many commands to ignore before acking. </param>
        /// <param name="heartbeatPeriod">
        /// Commander heartbeat interval. Null keeps the production default, which is too slow to watch
        /// several ticks of in a unit test.
        /// </param>
        public FakeVehicle(int listenerPort, int dropFirst, TimeSpan? heartbeatPeriod = null)
        {
            _dropFirst = dropFirst;

            Listener = new BroadcastListener(listenerPort);
            Commander = new MavCommander(Listener, VehicleSystem, VehicleComponent,
                                         heartbeatPeriod ?? GcsHeartbeat.DefaultPeriod)
            {
                DefaultTimeout = AttemptTimeout,
            };

            // Ephemeral port: the vehicle's identity on the wire is its source endpoint, and that is
            // what the listener records as its Peer.
            _socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

            _loop = Task.Run(() => RunAsync(new IPEndPoint(IPAddress.Loopback, listenerPort), _canceller.Token));
        }

        public BroadcastListener Listener { get; }

        public MavCommander Commander { get; }

        /// <summary>The command id to name in the ack. Defaults to whatever was asked for.</summary>
        public MAVLink.MAV_CMD? AckAs { get; init; }

        /// <summary>Answer the first command with IN_PROGRESS before the real result.</summary>
        public bool InProgressFirst { get; init; }

        public int CommandsReceived => Volatile.Read(ref _commandsReceived);

        /// <summary>The most recent COMMAND_LONG received, dropped or not.</summary>
        public MAVLink.mavlink_command_long_t? LastCommand
        {
            get
            {
                lock (_confirmations)
                {
                    return _lastCommand;
                }
            }
        }

        /// <summary>
        /// Completes once the listener has heard the vehicle and so knows where to send.
        /// </summary>
        /// <param name="token"> Abandons the wait. </param>
        /// <returns> A task that completes when the handshake is done. </returns>
        public async Task ReadyAsync(CancellationToken token)
        {
            // Polls Peer rather than awaiting a heartbeat through NextAsync. The vehicle stops
            // heartbeating the moment Peer is set, so a subscription armed after that first datagram
            // would wait for a message that is never sent again.
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);

            while (Listener.Peer is null && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10, token);
            }

            Listener.Peer.ShouldNotBeNull("the fake vehicle never reached the listener over loopback");
        }

        public IReadOnlyList<byte> Confirmations
        {
            get
            {
                lock (_confirmations)
                {
                    return [.. _confirmations];
                }
            }
        }

        /// <summary>Every COMMAND_INT received, in the order it arrived, dropped or not.</summary>
        public IReadOnlyList<MAVLink.mavlink_command_int_t> IntCommands
        {
            get
            {
                lock (_confirmations)
                {
                    return [.. _intCommands];
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _canceller.CancelAsync();
            _socket.Dispose();

            try
            {
                await _loop.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (Exception)
            {
                // Teardown only: the loop is cancelled and the socket is gone either way.
            }

            _canceller.Dispose();

            // Commander first: it does not own the listener, and its heartbeat sends on it.
            Commander.Dispose();

            // The async path, since this method already is one. It hands the thread back while the
            // listener joins its receive loop instead of blocking on it.
            await Listener.DisposeAsync();
        }

        private async Task RunAsync(IPEndPoint listenerEndpoint, CancellationToken token)
        {
            // Speak first, so the listener learns where to send. This is the same handshake the SITL
            // tests rely on, and it is why no address has to be configured anywhere.
            //
            // Repeated until it lands: loopback UDP drops, and the first datagram can race the
            // listener's bind. Mirrors the SendUntil idiom in Loopback.
            while (!token.IsCancellationRequested && Listener.Peer is null)
            {
                await _socket.SendAsync(Heartbeat(), listenerEndpoint, token);
                await Task.Delay(20, token);
            }

            while (!token.IsCancellationRequested)
            {
                UdpReceiveResult received;

                try
                {
                    received = await _socket.ReceiveAsync(token);
                }
                catch (Exception)
                {
                    return;
                }

                if (MavlinkFrameReader.TryRead(received.Buffer, IPAddress.Loopback, DateTime.UtcNow,
                                               out var frame, out _) != MavlinkFrameStatus.Ok)
                {
                    continue;
                }

                // COMMAND_INT is accepted alongside COMMAND_LONG so a test can inspect what actually
                // reached the wire on each attempt. They are recorded separately rather than being
                // normalised into one shape: the point of the COMMAND_INT tests is that its payload
                // survives a retry byte for byte, which a lossy common view would hide.
                ushort commandId;

                if (frame.MsgId == (uint)MAVLink.MAVLINK_MSG_ID.COMMAND_LONG)
                {
                    var longCommand = frame.Payload<MAVLink.mavlink_command_long_t>();
                    commandId = longCommand.command;

                    lock (_confirmations)
                    {
                        _confirmations.Add(longCommand.confirmation);
                        _lastCommand = longCommand;
                    }
                }
                else if (frame.MsgId == (uint)MAVLink.MAVLINK_MSG_ID.COMMAND_INT)
                {
                    var intCommand = frame.Payload<MAVLink.mavlink_command_int_t>();
                    commandId = intCommand.command;

                    lock (_confirmations)
                    {
                        _intCommands.Add(intCommand);
                    }
                }
                else
                {
                    continue;
                }

                int seen = Interlocked.Increment(ref _commandsReceived);

                if (seen <= _dropFirst)
                {
                    continue;
                }

                var result = InProgressFirst && seen == 1
                    ? MAVLink.MAV_RESULT.IN_PROGRESS
                    : MAVLink.MAV_RESULT.ACCEPTED;

                await _socket.SendAsync(Ack(commandId, result), received.RemoteEndPoint, token);

                if (result == MAVLink.MAV_RESULT.IN_PROGRESS)
                {
                    // The real outcome follows the progress update, on the same attempt.
                    await _socket.SendAsync(Ack(commandId, MAVLink.MAV_RESULT.ACCEPTED),
                                            received.RemoteEndPoint, token);
                }
            }
        }
        private byte[] Heartbeat()
            => _parse.GenerateMAVLinkPacket20(
                MAVLink.MAVLINK_MSG_ID.HEARTBEAT,
                new MAVLink.mavlink_heartbeat_t { type = (byte)MAVLink.MAV_TYPE.QUADROTOR },
                false, VehicleSystem, VehicleComponent);

        private byte[] Ack(ushort command, MAVLink.MAV_RESULT result)
            => _parse.GenerateMAVLinkPacket20(
                MAVLink.MAVLINK_MSG_ID.COMMAND_ACK,
                new MAVLink.mavlink_command_ack_t
                {
                    command = AckAs is null ? command : (ushort)AckAs,
                    result = (byte)result,
                    target_system = 255,
                    target_component = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
                },
                false, VehicleSystem, VehicleComponent);
    }
}
