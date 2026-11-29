using System.Reactive.Threading.Tasks;
using MavLink.Net;
using MavLink.Net.ArduPilot;
using Apm = MavLink.Net.Dialects.Ardupilotmega;

namespace UnitTests;

/// <summary>
/// <see cref="ArduPilotController"/> against the loopback <see cref="FakeVehicle"/>, plus the mode
/// tables and mission helpers.
/// </summary>
public sealed class ArduPilotControllerTests
{
    // Each test owns one port in this band. See Loopback for why a clash fails silently.
    private const int BasePort = 21350;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<FakeVehicleSession> StartAsync(int port, MAV_TYPE type = MAV_TYPE.QUADROTOR, Action<FakeVehicle>? configure = null)
        => FakeVehicle.StartControllerAsync(
            port,
            create: (p, timeout, attempts) => new ArduPilotController(p) { SendHeartbeat = false, AckTimeout = timeout, Attempts = attempts },
            configure: v =>
            {
                v.Autopilot = MAV_AUTOPILOT.ARDUPILOTMEGA;
                v.VehicleType = type;
                configure?.Invoke(v);
            });

    [Fact]
    public void Constructing_RegistersAllSixDialects()
    {
        using var mav = new ArduPilotController(BasePort + 0);

        foreach (var dialect in ArduPilotController.Dialects)
        {
            MavlinkRegistry.Dialects.ShouldContain(dialect);
        }

        MavlinkRegistry.TryGet(Apm.mavlink_ahrs_t.MsgId, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task SetModeAsync_SendsDoSetModeWithTheModeNumber()
    {
        await using var session = await StartAsync(BasePort + 1);
        var mav = (ArduPilotController)session.Mav;

        var outcome = await mav.SetModeAsync(Apm.COPTER_MODE.GUIDED, cancellationToken: Ct);

        outcome.Result.ShouldBe(MAV_RESULT.ACCEPTED);
        var sent = session.Vehicle.LastCommand.ShouldNotBeNull();
        sent.command.ShouldBe(MAV_CMD.DO_SET_MODE);
        sent.param1.ShouldBe((float)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED);
        sent.param2.ShouldBe((float)Apm.COPTER_MODE.GUIDED);
        sent.param3.ShouldBe(0f, "ArduPilot has no sub mode");
    }

    [Fact]
    public async Task Firmware_IsInferredFromTheVehicleType()
    {
        await using var session = await StartAsync(BasePort + 2, MAV_TYPE.VTOL_TILTROTOR);

        ((ArduPilotController)session.Mav).Firmware.ShouldBe(ArduPilotFirmware.Plane);
    }

    [Fact]
    public async Task DescribeMode_UsesTheFirmwaresTable()
    {
        await using var session = await StartAsync(BasePort + 3, MAV_TYPE.FIXED_WING, v =>
        {
            v.BaseMode = MAV_MODE_FLAG.CUSTOM_MODE_ENABLED;
            v.CustomMode = (uint)Apm.PLANE_MODE.QHOVER;
            v.HeartbeatInterval = TimeSpan.FromMilliseconds(20);
        });
        var mav = (ArduPilotController)session.Mav;

        var heartbeat = await mav.HeartbeatRx.FirstAsync().ToTask(Ct).WaitAsync(Loopback.ArrivalBudget, Ct);

        mav.DescribeMode(heartbeat.Payload).ShouldBe("QHOVER");
    }

    [Fact]
    public void DescribeMode_SameNumber_DiffersByFirmware()
    {
        using var mav = new ArduPilotController(BasePort + 4);

        // custom_mode 5 is LOITER on Copter and FLY_BY_WIRE_A on Plane.
        var copter = new mavlink_heartbeat_t { type = MAV_TYPE.QUADROTOR, base_mode = MAV_MODE_FLAG.CUSTOM_MODE_ENABLED, custom_mode = 5 };
        var plane = copter with { type = MAV_TYPE.FIXED_WING };
        var unknown = copter with { type = MAV_TYPE.GIMBAL };

        mav.DescribeMode(copter).ShouldBe("LOITER");
        mav.DescribeMode(plane).ShouldBe("FLY_BY_WIRE_A");
        mav.DescribeMode(unknown).ShouldBe("CUSTOM(0x00000005)", "unknown firmware falls back to the base description");
    }

    [Theory]
    [InlineData(MAV_TYPE.QUADROTOR, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.HELICOPTER, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.HEXAROTOR, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.OCTOROTOR, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.TRICOPTER, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.COAXIAL, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.DODECAROTOR, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.DECAROTOR, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.GENERIC_MULTIROTOR, ArduPilotFirmware.Copter)]
    [InlineData(MAV_TYPE.FIXED_WING, ArduPilotFirmware.Plane)]
    [InlineData(MAV_TYPE.VTOL_TAILSITTER, ArduPilotFirmware.Plane)]
    [InlineData(MAV_TYPE.VTOL_TAILSITTER_DUOROTOR, ArduPilotFirmware.Plane)]
    [InlineData(MAV_TYPE.VTOL_TAILSITTER_QUADROTOR, ArduPilotFirmware.Plane)]
    [InlineData(MAV_TYPE.VTOL_TILTROTOR, ArduPilotFirmware.Plane)]
    [InlineData(MAV_TYPE.VTOL_FIXEDROTOR, ArduPilotFirmware.Plane)]
    [InlineData(MAV_TYPE.VTOL_TILTWING, ArduPilotFirmware.Plane)]
    [InlineData(MAV_TYPE.GROUND_ROVER, ArduPilotFirmware.Rover)]
    [InlineData(MAV_TYPE.SURFACE_BOAT, ArduPilotFirmware.Rover)]
    [InlineData(MAV_TYPE.SUBMARINE, ArduPilotFirmware.Sub)]
    [InlineData(MAV_TYPE.ANTENNA_TRACKER, ArduPilotFirmware.Tracker)]
    [InlineData(MAV_TYPE.GCS, ArduPilotFirmware.Unknown)]
    public void FirmwareOf_MapsVehicleTypes(MAV_TYPE type, ArduPilotFirmware expected)
        => ArduPilotController.FirmwareOf(type).ShouldBe(expected);

    [Fact]
    public void ModeName_UnknownNumbers_AreShownNotGuessed()
    {
        ArduPilotController.ModeName(ArduPilotFirmware.Copter, 999).ShouldBe("UNKNOWN(999)");
        ArduPilotController.ModeName(ArduPilotFirmware.Unknown, 3).ShouldBe("UNKNOWN(3)");
        ArduPilotController.ModeName(ArduPilotFirmware.Rover, uint.MaxValue).ShouldBe($"UNKNOWN({uint.MaxValue})");
    }

    /// <summary>
    /// Every mode in each firmware's table is named from that table, and a gap in a table -- a number
    /// the firmware does not define -- is shown rather than borrowed from another firmware's table.
    /// </summary>
    [Theory]
    [InlineData(ArduPilotFirmware.Copter, typeof(Apm.COPTER_MODE), 999u)]
    [InlineData(ArduPilotFirmware.Plane, typeof(Apm.PLANE_MODE), 999u)]
    [InlineData(ArduPilotFirmware.Rover, typeof(Apm.ROVER_MODE), 2u)]      // Rover has no mode 2
    [InlineData(ArduPilotFirmware.Sub, typeof(Apm.SUB_MODE), 5u)]          // nor Sub mode 5
    [InlineData(ArduPilotFirmware.Tracker, typeof(Apm.TRACKER_MODE), 5u)]  // nor Tracker mode 5
    public void ModeName_NamesEveryModeInTheFirmwaresTable(ArduPilotFirmware firmware, Type table, uint undefined)
    {
        foreach (object mode in Enum.GetValues(table))
        {
            uint number = Convert.ToUInt32(mode, System.Globalization.CultureInfo.InvariantCulture);
            ArduPilotController.ModeName(firmware, number).ShouldBe(mode.ToString(), $"{firmware} mode {number}");
        }

        Enum.IsDefined(table, Convert.ChangeType(undefined, Enum.GetUnderlyingType(table), System.Globalization.CultureInfo.InvariantCulture))
            .ShouldBeFalse("the test needs a number the table does not define");
        ArduPilotController.ModeName(firmware, undefined).ShouldBe($"UNKNOWN({undefined})");
    }

    /// <summary>
    /// Each typed overload sends DO_SET_MODE with its mode's number. The overloads exist so a caller
    /// cannot pass a Copter number to a Plane by accident, so each is checked with a mode whose number
    /// differs from the others.
    /// </summary>
    [Fact]
    public async Task SetModeAsync_EveryTypedOverload_SendsItsModeNumber()
    {
        await using var session = await StartAsync(BasePort + 6);
        var mav = (ArduPilotController)session.Mav;

        async Task Expect(Task<CommandOutcome> setting, int number)
        {
            (await setting).Result.ShouldBe(MAV_RESULT.ACCEPTED);
            var sent = session.Vehicle.LastCommand.ShouldNotBeNull();
            sent.command.ShouldBe(MAV_CMD.DO_SET_MODE);
            sent.param1.ShouldBe((float)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED);
            sent.param2.ShouldBe((float)number);
        }

        await Expect(mav.SetModeAsync(Apm.PLANE_MODE.FLY_BY_WIRE_A, cancellationToken: Ct), (int)Apm.PLANE_MODE.FLY_BY_WIRE_A);
        await Expect(mav.SetModeAsync(Apm.ROVER_MODE.HOLD, cancellationToken: Ct), (int)Apm.ROVER_MODE.HOLD);
        await Expect(mav.SetModeAsync(Apm.SUB_MODE.SURFACE, cancellationToken: Ct), (int)Apm.SUB_MODE.SURFACE);
        await Expect(mav.SetModeAsync(Apm.TRACKER_MODE.AUTO, cancellationToken: Ct), (int)Apm.TRACKER_MODE.AUTO);
        await Expect(mav.SetModeAsync(7u, cancellationToken: Ct), 7);
    }

    [Fact]
    public void Firmware_BeforeStart_IsUnknown()
    {
        using var mav = new ArduPilotController(BasePort + 7);

        mav.Firmware.ShouldBe(ArduPilotFirmware.Unknown);
    }

    // ---- missions ----------------------------------------------------------------------------------

    private static MissionItem Waypoint(int lat, float alt)
        => new(0, MAV_FRAME.GLOBAL_RELATIVE_ALT_INT, MAV_CMD.WAYPOINT, true, 0, 0, 0, 0, lat, 85_455_940, alt);

    [Fact]
    public void WithHome_PrependsASlot_AndRenumbers()
    {
        var mission = ArduPilotMission.WithHome([Waypoint(473_977_420, 50), Waypoint(473_980_000, 60)]);

        mission.Count.ShouldBe(3);
        mission.Select(i => i.Seq).ShouldBe(new ushort[] { 0, 1, 2 });
        mission[0].X.ShouldBe(0, "placeholder; the vehicle writes the real home");
        mission[2].Z.ShouldBe(60f);
    }

    [Fact]
    public void WithoutHome_DropsItemZero_AndRenumbers()
    {
        var downloaded = ArduPilotMission.WithHome([Waypoint(1, 50), Waypoint(2, 60)]);

        var mission = ArduPilotMission.WithoutHome(downloaded);

        mission.Select(i => i.X).ShouldBe(new[] { 1, 2 });
        mission.Select(i => i.Seq).ShouldBe(new ushort[] { 0, 1 });
        ArduPilotMission.HomeOf(downloaded).ShouldNotBeNull().Seq.ShouldBe((ushort)0);
        ArduPilotMission.WithoutHome([]).ShouldBeEmpty();
        ArduPilotMission.HomeOf([]).ShouldBeNull();
    }

    [Fact]
    public async Task Mission_RoundTrips_WithTheHomeSlot()
    {
        await using var session = await StartAsync(BasePort + 5);
        var planned = new[] { Waypoint(473_977_420, 50), Waypoint(473_980_000, 60) };

        (await session.Mav.UploadMissionAsync(ArduPilotMission.WithHome(planned), cancellationToken: Ct)).Accepted.ShouldBeTrue();
        session.Vehicle.Mission.Count.ShouldBe(3, "the vehicle's list includes the home slot");

        var downloaded = (await session.Mav.DownloadMissionAsync(cancellationToken: Ct)).ShouldNotBeNull();
        var mission = ArduPilotMission.WithoutHome(downloaded);

        mission.Count.ShouldBe(2);
        (planned[1] with { Seq = 1 }).DifferencesFrom(mission[1]).ShouldBeEmpty();
    }
}
