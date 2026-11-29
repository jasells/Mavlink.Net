using MavLink.Net;

namespace UnitTests;

/// <summary>
/// The controller's vehicle-facing commands (arm, message intervals, mode description), the mission
/// protocol end to end, and the extension points a derived controller overrides -- all against the
/// loopback <see cref="FakeVehicle"/>.
/// </summary>
public sealed class MavControllerVehicleTests
{
    // Each test owns one port in this band. See Loopback for why a clash fails silently.
    private const int BasePort = 21250;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MissionItem Waypoint(int lat, int lon, float alt)
        => new(0, MAV_FRAME.GLOBAL_RELATIVE_ALT_INT, MAV_CMD.WAYPOINT, true, 0, 0, 0, float.NaN, lat, lon, alt);

    private static readonly MissionItem[] ThreeWaypoints =
    [
        Waypoint(473_977_420, 85_455_940, 50),
        Waypoint(473_980_000, 85_460_000, 60),
        Waypoint(473_985_000, 85_465_000, 70),
    ];

    // ---- discovery ---------------------------------------------------------------------------------

    [Fact]
    public async Task Start_RecordsTheAutopilotAndVehicleType()
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 0,
            configure: v =>
            {
                v.Autopilot = MAV_AUTOPILOT.ARDUPILOTMEGA;
                v.VehicleType = MAV_TYPE.QUADROTOR;
            });

        session.Mav.Autopilot.ShouldBe(MAV_AUTOPILOT.ARDUPILOTMEGA);
        session.Mav.VehicleType.ShouldBe(MAV_TYPE.QUADROTOR);
    }

    [Fact]
    public void BeforeStart_AutopilotAndTypeAreNull()
    {
        using var mav = new MavController(BasePort + 1);

        mav.Autopilot.ShouldBeNull();
        mav.VehicleType.ShouldBeNull();
    }

    // ---- commands ----------------------------------------------------------------------------------

    [Fact]
    public async Task ArmAsync_ArmsAndDisarms()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 2);
        var (mav, vehicle) = (session.Mav, session.Vehicle);

        (await mav.ArmAsync(true, cancellationToken: Ct)).Result.ShouldBe(MAV_RESULT.ACCEPTED);
        MavModeFlags.IsArmed(vehicle.BaseMode).ShouldBeTrue();
        vehicle.LastCommand.ShouldNotBeNull().param2.ShouldBe(0f, "not forced");

        // The legacy ArduPilot controller ignored its argument and could never disarm.
        (await mav.ArmAsync(false, cancellationToken: Ct)).Result.ShouldBe(MAV_RESULT.ACCEPTED);
        MavModeFlags.IsArmed(vehicle.BaseMode).ShouldBeFalse();
    }

    [Fact]
    public async Task ArmAsync_Force_SendsTheMagicValue()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 3);

        await session.Mav.ArmAsync(true, force: true, cancellationToken: Ct);

        session.Vehicle.LastCommand.ShouldNotBeNull().param2.ShouldBe(21196f);
    }

    [Fact]
    public async Task ArmAsync_Denied_ReportsIt_AndChangesNothing()
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 4,
            configure: v => v.ResultFor = id => id == (ushort)MAV_CMD.COMPONENT_ARM_DISARM ? MAV_RESULT.DENIED : null);

        (await session.Mav.ArmAsync(true, cancellationToken: Ct)).Result.ShouldBe(MAV_RESULT.DENIED);
        MavModeFlags.IsArmed(session.Vehicle.BaseMode).ShouldBeFalse();
    }

    [Fact]
    public async Task SetMessageIntervalAsync_SendsMicroseconds_DefaultAndStop()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 5);
        var (mav, vehicle) = (session.Mav, session.Vehicle);

        await mav.SetMessageIntervalAsync<mavlink_attitude_t>(TimeSpan.FromMilliseconds(100), cancellationToken: Ct);
        var sent = vehicle.LastCommand.ShouldNotBeNull();
        sent.command.ShouldBe(MAV_CMD.SET_MESSAGE_INTERVAL);
        sent.param1.ShouldBe((float)mavlink_attitude_t.MsgId);
        sent.param2.ShouldBe(100_000f);

        await mav.SetMessageIntervalAsync(mavlink_attitude_t.MsgId, null, cancellationToken: Ct);
        vehicle.LastCommand.ShouldNotBeNull().param2.ShouldBe(0f, "null restores the default rate");

        await mav.SetMessageIntervalAsync(mavlink_attitude_t.MsgId, Timeout.InfiniteTimeSpan, cancellationToken: Ct);
        vehicle.LastCommand.ShouldNotBeNull().param2.ShouldBe(-1f, "infinite stops the message");
    }

    [Fact]
    public async Task SetMessageIntervalAsync_RejectsAZeroInterval_BeforeSending()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 6);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => session.Mav.SetMessageIntervalAsync(mavlink_attitude_t.MsgId, TimeSpan.Zero, cancellationToken: Ct));
        session.Vehicle.CommandsReceived.ShouldBe(0);
    }

    [Fact]
    public async Task Commands_BeforeStart_Throw()
    {
        using var mav = new MavController(BasePort + 7);

        await Should.ThrowAsync<InvalidOperationException>(() => mav.ArmAsync(true));
        await Should.ThrowAsync<InvalidOperationException>(() => mav.ClearMissionAsync());
    }

    [Fact]
    public void DescribeMode_Base_NamesFlagsOrRawCustomMode()
    {
        using var mav = new MavController(BasePort + 8);

        mav.DescribeMode(new mavlink_heartbeat_t { base_mode = MAV_MODE_FLAG.SAFETY_ARMED })
           .ShouldBe("SAFETY_ARMED");
        mav.DescribeMode(new mavlink_heartbeat_t { base_mode = MAV_MODE_FLAG.CUSTOM_MODE_ENABLED, custom_mode = 0x04040000 })
           .ShouldBe("CUSTOM(0x04040000)");
    }

    // ---- mission -----------------------------------------------------------------------------------

    [Fact]
    public async Task UploadMission_StoresItOnTheVehicle()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 10);

        var outcome = await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct);

        outcome.Accepted.ShouldBeTrue(outcome.ToString());
        outcome.AllItemsRequested.ShouldBeTrue();
        var stored = session.Vehicle.Mission;
        stored.Count.ShouldBe(3);
        stored.Select(i => i.seq).ShouldBe(new ushort[] { 0, 1, 2 });
        stored[2].x.ShouldBe(473_985_000);
        stored[2].z.ShouldBe(70f);
    }

    [Fact]
    public async Task UploadMission_AnswersLegacyRequests()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 11, configure: v => v.UseLegacyMissionRequest = true);

        var outcome = await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct);

        outcome.Accepted.ShouldBeTrue(outcome.ToString());
        session.Vehicle.Mission.Count.ShouldBe(3);
    }

    [Fact]
    public async Task UploadMission_ResendsAnItemTheVehicleMissed()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 12, attempts: 3, configure: v => v.DropMissionItems = 1);

        var outcome = await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct);

        outcome.Accepted.ShouldBeTrue(outcome.ToString());
        outcome.Resends.ShouldBeGreaterThanOrEqualTo(1);
        session.Vehicle.Mission.Count.ShouldBe(3);
    }

    [Fact]
    public async Task DownloadMission_ReturnsWhatWasUploaded_AndAcksTheTransfer()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 13);
        (await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct)).Accepted.ShouldBeTrue();

        var downloaded = await session.Mav.DownloadMissionAsync(cancellationToken: Ct);

        downloaded.ShouldNotBeNull().Count.ShouldBe(3);
        for (int i = 0; i < 3; i++)
        {
            // The upload numbers items by position, so compare against the renumbered item.
            (ThreeWaypoints[i] with { Seq = (ushort)i }).DifferencesFrom(downloaded[i]).ShouldBeEmpty($"item {i}");
        }

        await WaitUntil(() => session.Vehicle.MissionAcksReceived == 1);
    }

    [Fact]
    public async Task DownloadMission_Empty_ReturnsEmpty()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 14);

        (await session.Mav.DownloadMissionAsync(cancellationToken: Ct)).ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public async Task ClearMission_EmptiesTheVehicle()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 15);
        (await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct)).Accepted.ShouldBeTrue();

        var result = await session.Mav.ClearMissionAsync(cancellationToken: Ct);

        result.ShouldBe(MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED);
        session.Vehicle.MissionClearsReceived.ShouldBe(1);
        session.Vehicle.Mission.ShouldBeEmpty();
    }

    [Fact]
    public async Task UploadEmptyMission_AlsoClears()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 16);
        (await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct)).Accepted.ShouldBeTrue();

        (await session.Mav.UploadMissionAsync([], cancellationToken: Ct)).Accepted.ShouldBeTrue();

        session.Vehicle.Mission.ShouldBeEmpty();
    }

    [Fact]
    public async Task SetCurrentMissionItem_ConfirmsFromMissionCurrent()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 17);
        (await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct)).Accepted.ShouldBeTrue();

        (await session.Mav.SetCurrentMissionItemAsync(2, cancellationToken: Ct)).ShouldBeTrue();
        session.Vehicle.CurrentSeq.ShouldBe((ushort)2);
    }

    [Fact]
    public async Task SetCurrentMissionItem_OutOfRange_IsNotConfirmed()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 18, attempts: 1, ackTimeout: TimeSpan.FromMilliseconds(100));

        (await session.Mav.SetCurrentMissionItemAsync(5, cancellationToken: Ct)).ShouldBeFalse();
    }

    // ---- mission: failures -------------------------------------------------------------------------

    // Short enough that a test of silence is quick, long enough that loopback is never the bottleneck.
    private static readonly TimeSpan SilentWait = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task UploadMission_MoreItemsThanMavlinkCanCount_ThrowsBeforeSending()
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 28);
        var tooMany = Enumerable.Repeat(ThreeWaypoints[0], ushort.MaxValue + 1).ToArray();

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => session.Mav.UploadMissionAsync(tooMany, cancellationToken: Ct));

        await Task.Delay(Loopback.NegativeWait, Ct);
        session.Vehicle.MissionCountsReceived.ShouldBe(0);
    }

    /// <summary>
    /// Silence is retried by resending the last frame -- here always MISSION_COUNT, since nothing was
    /// ever requested -- and after every attempt the outcome reports no ack rather than throwing.
    /// </summary>
    [Fact]
    public async Task UploadMission_VehicleNeverAnswers_ReturnsNoAckAfterEveryAttempt()
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 29, attempts: 3, ackTimeout: SilentWait, configure: v => v.IgnoreMissionMessages = true);

        var outcome = await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct);

        outcome.Result.ShouldBeNull("no answer is not a refusal");
        outcome.Accepted.ShouldBeFalse();
        outcome.Sends.ShouldBe(3);
        outcome.Resends.ShouldBe(2);
        outcome.RequestedSeqs.ShouldBeEmpty();
        await WaitUntil(() => session.Vehicle.MissionCountsReceived == 3);
    }

    /// <summary>
    /// A request for a seq that was never offered means the two sides disagree about the count. The
    /// upload stops, tells the vehicle why, and reports it.
    /// </summary>
    [Fact]
    public async Task UploadMission_VehicleRequestsAnItemBeyondTheCount_AbortsWithInvalidSequence()
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 30, configure: v => v.FirstMissionRequestSeq = 3);
        var vehicle = session.Vehicle;

        var outcome = await session.Mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct);

        outcome.Result.ShouldBe(MAV_MISSION_RESULT.MAV_MISSION_INVALID_SEQUENCE);
        outcome.RequestedSeqs.ShouldBe([3]);
        outcome.Sends.ShouldBe(1, "only MISSION_COUNT went out; no item was sent for seq 3");
        await WaitUntil(() => vehicle.LastMissionAckResult == MAV_MISSION_RESULT.MAV_MISSION_INVALID_SEQUENCE);
        vehicle.Mission.ShouldBeEmpty();
    }

    [Fact]
    public async Task DownloadMission_NoCount_ReturnsNull()
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 31, attempts: 2, ackTimeout: SilentWait, configure: v => v.IgnoreMissionMessages = true);

        (await session.Mav.DownloadMissionAsync(cancellationToken: Ct)).ShouldBeNull();

        await Task.Delay(Loopback.NegativeWait, Ct);
        session.Vehicle.MissionAcksReceived.ShouldBe(0, "there was no transfer to close");
    }

    /// <summary>A download that stalls part way returns null, not a partial mission, and is not acked as complete.</summary>
    [Fact]
    public async Task DownloadMission_ItemNeverArrives_ReturnsNull()
    {
        // The upload expects replies, so it keeps the default budget; only the stalled download is short.
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 32, attempts: 2);
        var (mav, vehicle) = (session.Mav, session.Vehicle);
        (await mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct)).Accepted.ShouldBeTrue();
        vehicle.IgnoreMissionItemRequests = true;

        (await mav.DownloadMissionAsync(SilentWait, Ct)).ShouldBeNull();

        await Task.Delay(Loopback.NegativeWait, Ct);
        vehicle.MissionAcksReceived.ShouldBe(0);
    }

    [Fact]
    public async Task ClearMission_NoAck_ReturnsNull()
    {
        // The upload expects replies, so it keeps the default budget; only the unanswered clear is short.
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + 33, attempts: 2);
        var (mav, vehicle) = (session.Mav, session.Vehicle);
        (await mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct)).Accepted.ShouldBeTrue();
        vehicle.IgnoreMissionMessages = true;

        (await mav.ClearMissionAsync(SilentWait, Ct)).ShouldBeNull();

        vehicle.MissionClearsReceived.ShouldBe(2, "MISSION_CLEAR_ALL is retried once per attempt");
        vehicle.Mission.Count.ShouldBe(3);
    }

    /// <summary>
    /// Mission traffic on a shared link is matched on who it is for and which transfer it belongs to.
    /// A reply addressed to another ground station, or one from a fence or rally transfer, must not be
    /// taken as an answer -- not as an item request, an ack, or a count -- so each operation goes
    /// unanswered here even though the vehicle replies to every one.
    /// </summary>
    /// <param name="otherGcs"> Address replies to another system; otherwise mark them as a FENCE transfer. </param>
    /// <param name="legacyRequests"> Ask for items with the deprecated MISSION_REQUEST. </param>
    /// <param name="portOffset"> Keeps each case on its own port. </param>
    [Theory]
    [InlineData(true, false, 34)]
    [InlineData(false, false, 35)]
    [InlineData(true, true, 36)]
    [InlineData(false, true, 37)]
    public async Task MissionReplies_ForAnotherGcsOrMissionType_AreIgnored(bool otherGcs, bool legacyRequests, int portOffset)
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + portOffset,
            attempts: 1,
            ackTimeout: SilentWait,
            configure: v =>
            {
                v.UseLegacyMissionRequest = legacyRequests;
                if (otherGcs)
                {
                    v.MissionReplyTargetSystem = 200;
                }
                else
                {
                    v.MissionReplyType = MAV_MISSION_TYPE.FENCE;
                }
            });
        var (mav, vehicle) = (session.Mav, session.Vehicle);
        vehicle.SetMission(ThreeWaypoints.Select(w => w.ToWire(1, 1)));   // so a download has something to offer

        // The item request is not answered. Result alone would not show that: answering the requests
        // and then ignoring the (equally misaddressed) final ack also ends in null. So check that no
        // request was taken and no item was sent -- only MISSION_COUNT.
        var upload = await mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct);
        upload.Result.ShouldBeNull();
        upload.RequestedSeqs.ShouldBeEmpty();
        upload.Sends.ShouldBe(1);

        // ...nor the ack an empty upload gets straight away...
        (await mav.UploadMissionAsync([], cancellationToken: Ct)).Result.ShouldBeNull();
        // ...nor the count that starts a download...
        (await mav.DownloadMissionAsync(cancellationToken: Ct)).ShouldBeNull();
        // ...nor the ack to a clear.
        (await mav.ClearMissionAsync(cancellationToken: Ct)).ShouldBeNull();

        vehicle.MissionCountsReceived.ShouldBe(2, "the vehicle did hear both uploads, and replied to them");
    }

    // ---- parameters --------------------------------------------------------------------------------

    /// <summary>
    /// PARAM_VALUE frames lost from the list reply are fetched again one by one, by index, using the
    /// param_count every reply carries.
    /// </summary>
    [Fact]
    public async Task LoadAllParameters_RequestsMissingIndicesByIndex()
    {
        // Default ack budget: the by-index re-requests are expected to be answered.
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 22,
            configure: v =>
            {
                // Five parameters; ordinal order fixes the indices: PARAM_A=0 ... PARAM_D=3, SENS_BARO_QNH=4.
                v.Parameters["PARAM_A"] = 1f;
                v.Parameters["PARAM_B"] = 2f;
                v.Parameters["PARAM_C"] = 3f;
                v.Parameters["PARAM_D"] = 4f;
                v.OmitFromParamList = new HashSet<int> { 1, 3 };
            });
        var (mav, vehicle) = (session.Mav, session.Vehicle);

        // The list phase cannot complete with two indices missing, so it always runs to this deadline,
        // and only then do the re-requests start. It must be long enough for the three replies that
        // were sent to arrive -- any that miss it are re-requested too, and the count below is off.
        var loaded = await mav.LoadAllParametersAsync(TimeSpan.FromSeconds(1), Ct);

        loaded.Keys.ShouldBe(["PARAM_A", "PARAM_B", "PARAM_C", "PARAM_D", FakeVehicle.QnhParameter], ignoreOrder: true);
        loaded["PARAM_B"].Value.ShouldBe(2f);
        loaded["PARAM_D"].Value.ShouldBe(4f);
        vehicle.ParamReadsReceived.ShouldBe(2, "only the two missing indices are asked for again");
    }

    [Fact]
    public async Task LoadAllParameters_WithNothingMissing_DoesNotReRequest()
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 23,
            configure: v => v.Parameters["PARAM_A"] = 1f);

        var loaded = await session.Mav.LoadAllParametersAsync(cancellationToken: Ct);

        loaded.Count.ShouldBe(2);
        session.Vehicle.ParamReadsReceived.ShouldBe(0);
    }

    /// <summary>
    /// A param_id that cannot go on the wire is refused before anything is sent: empty or blank,
    /// longer than the 16-byte field, or not 7-bit ASCII.
    /// </summary>
    [Theory]
    [InlineData("", typeof(ArgumentNullException), 24)]
    [InlineData("   ", typeof(ArgumentNullException), 25)]
    [InlineData("SENS_BARO_QNH_TOO", typeof(ArgumentOutOfRangeException), 26)]   // 17 characters
    [InlineData("TEMPÉRATURE", typeof(ArgumentException), 27)]
    public async Task GetAndSetParameter_InvalidName_ThrowBeforeSending(string name, Type expected, int portOffset)
    {
        await using var session = await FakeVehicle.StartControllerAsync(BasePort + portOffset);
        var (mav, vehicle) = (session.Mav, session.Vehicle);

        var get = await Record.ExceptionAsync(() => mav.GetParameterAsync(name, cancellationToken: Ct));
        var set = await Record.ExceptionAsync(() => mav.SetParameterAsync(name, 1f, MAV_PARAM_TYPE.REAL32, cancellationToken: Ct));

        get.ShouldNotBeNull().GetType().ShouldBe(expected);
        set.ShouldNotBeNull().GetType().ShouldBe(expected);
        ((ArgumentException)get).ParamName.ShouldBe("name");

        await Task.Delay(Loopback.NegativeWait, Ct);
        vehicle.ParamReadsReceived.ShouldBe(0);
        vehicle.ParamSetsReceived.ShouldBe(0);
    }

    // ---- extension points --------------------------------------------------------------------------

    [Fact]
    public async Task DerivedController_HooksRun()
    {
        await using var session = await FakeVehicle.StartControllerAsync(
            BasePort + 20,
            create: (port, timeout, attempts) => new RecordingController(port) { SendHeartbeat = false, AckTimeout = timeout, Attempts = attempts });
        var mav = (RecordingController)session.Mav;

        // OnStartedAsync ran with the discovery heartbeat, after the controller was started.
        mav.StartedWith.ShouldNotBeNull().autopilot.ShouldBe(MAV_AUTOPILOT.PX4);
        mav.WasStartedInHook.ShouldBeTrue();

        // TransformUploadItem: every uploaded item gets its altitude raised by 1000.
        (await mav.UploadMissionAsync(ThreeWaypoints, cancellationToken: Ct)).Accepted.ShouldBeTrue();
        session.Vehicle.Mission.Select(i => i.z).ShouldBe(new[] { 1050f, 1060f, 1070f });

        // OnMissionDownloaded: the hook drops seq 0, as an ArduPilot controller drops home.
        var downloaded = await mav.DownloadMissionAsync(cancellationToken: Ct);
        downloaded.ShouldNotBeNull().Count.ShouldBe(2);

        // DescribeMode is overridable.
        mav.DescribeMode(default).ShouldBe("TEST-MODE");

        await session.DisposeAsync();
        mav.DisposingCalls.ShouldBe(1, "once, however many disposal paths run");
    }

    /// <summary>A controller that exercises every extension point.</summary>
    private sealed class RecordingController(int port) : MavController(port)
    {
        public mavlink_heartbeat_t? StartedWith { get; private set; }

        public bool WasStartedInHook { get; private set; }

        public int DisposingCalls { get; private set; }

        protected override Task OnStartedAsync(mavlink_heartbeat_t heartbeat, CancellationToken cancellationToken)
        {
            StartedWith = heartbeat;
            WasStartedInHook = IsStarted && Commander is not null;
            return Task.CompletedTask;
        }

        protected override MissionItem TransformUploadItem(MissionItem item, ushort seq) => item with { Z = item.Z + 1000 };

        protected override IReadOnlyList<MissionItem> OnMissionDownloaded(IReadOnlyList<MissionItem> items) => [.. items.Skip(1)];

        public override string DescribeMode(in mavlink_heartbeat_t heartbeat) => "TEST-MODE";

        protected override void OnDisposing() => DisposingCalls++;
    }

    [Fact]
    public async Task OnStartedAsync_Throwing_PropagatesButLeavesTheControllerStarted()
    {
        var vehicleTask = FakeVehicle.StartControllerAsync(
            BasePort + 21,
            create: (port, timeout, attempts) => new ThrowingController(port) { SendHeartbeat = false, AckTimeout = timeout, Attempts = attempts });

        // StartControllerAsync disposes both on a failed start, so the controller's state is checked
        // through the exception path: the hook's exception, not a handshake failure.
        var ex = await Should.ThrowAsync<InvalidOperationException>(() => vehicleTask);
        ex.Message.ShouldBe("setup failed");
        ThrowingController.LastStarted.ShouldBeTrue("the controller was started before the hook ran");
    }

    private sealed class ThrowingController(int port) : MavController(port)
    {
        public static bool LastStarted { get; private set; }

        protected override Task OnStartedAsync(mavlink_heartbeat_t heartbeat, CancellationToken cancellationToken)
        {
            LastStarted = IsStarted;
            throw new InvalidOperationException("setup failed");
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Loopback.ArrivalBudget;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, Ct);
        }

        condition().ShouldBeTrue();
    }
}
