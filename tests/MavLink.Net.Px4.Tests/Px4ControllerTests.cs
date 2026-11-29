using MavLink.Net;
using System.Reactive.Threading.Tasks;
// An alias, not a namespace import: development also defines MAV_CMD, which would make the common one ambiguous.
using Development = MavLink.Net.Dialects.Development;
using MavLink.Net.Px4;

namespace UnitTests;

/// <summary>
/// MavLink.Net.Px4: <see cref="Px4Controller"/> against the loopback <see cref="FakeVehicle"/>, and the
/// PX4 v1.12 mode tables.
/// </summary>
public sealed class Px4ControllerTests
{
    // Each test owns one port in this band. See Loopback for why a clash fails silently.
    private const int BasePort = 21300;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<FakeVehicleSession> StartAsync(int port, Action<FakeVehicle>? configure = null)
        => FakeVehicle.StartControllerAsync(
            port,
            create: (p, timeout, attempts) => new Px4Controller(p) { SendHeartbeat = false, AckTimeout = timeout, Attempts = attempts },
            configure: configure);

    [Fact]
    public void Constructing_RegistersTheDevelopmentDialect()
    {
        using var mav = new Px4Controller(BasePort + 0);

        MavlinkRegistry.Dialects.ShouldContain(Development.DevelopmentDialect.Instance);
        MavlinkRegistry.TryGet(Development.mavlink_velocity_limits_t.MsgId, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task SetModeAsync_SendsDoSetModeWithMainAndSubMode()
    {
        await using var session = await StartAsync(BasePort + 1);
        var mav = (Px4Controller)session.Mav;

        var outcome = await mav.SetModeAsync(Px4Mode.Mission, cancellationToken: Ct);

        outcome.Result.ShouldBe(MAV_RESULT.ACCEPTED);
        var sent = session.Vehicle.LastCommand.ShouldNotBeNull();
        sent.command.ShouldBe(MAV_CMD.DO_SET_MODE);
        sent.param1.ShouldBe((float)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED);
        sent.param2.ShouldBe((float)Px4CustomMode.Auto);
        sent.param3.ShouldBe((float)Px4CustomMode.AutoMission);
    }

    [Fact]
    public async Task SetModeAsync_BeforeStart_Throws()
    {
        using var mav = new Px4Controller(BasePort + 2);

        await Should.ThrowAsync<InvalidOperationException>(() => mav.SetModeAsync(Px4Mode.Position));
    }

    [Fact]
    public async Task DescribeMode_NamesTheStreamedHeartbeat()
    {
        await using var session = await StartAsync(BasePort + 3, v =>
        {
            v.BaseMode = MAV_MODE_FLAG.CUSTOM_MODE_ENABLED;
            v.CustomMode = Px4Mode.ReturnToLaunch.CustomMode;
            v.HeartbeatInterval = TimeSpan.FromMilliseconds(20);
        });
        var mav = (Px4Controller)session.Mav;

        var heartbeat = await mav.HeartbeatRx.FirstAsync().ToTask(Ct).WaitAsync(Loopback.ArrivalBudget, Ct);

        mav.DescribeMode(heartbeat.Payload).ShouldBe("AUTO.RTL");
        Px4Controller.ModeOf(heartbeat.Payload).ShouldBe(Px4Mode.ReturnToLaunch);
    }

    [Fact]
    public void DescribeMode_WithoutCustomModeFlag_FallsBackToTheBaseFlags()
    {
        using var mav = new Px4Controller(BasePort + 4);
        var heartbeat = new mavlink_heartbeat_t { base_mode = MAV_MODE_FLAG.SAFETY_ARMED, custom_mode = Px4Mode.Mission.CustomMode };

        mav.DescribeMode(heartbeat).ShouldBe("SAFETY_ARMED");
        Px4Controller.ModeOf(heartbeat).ShouldBeNull("custom_mode isn't meaningful without the flag");
    }

    [Theory]
    [InlineData(nameof(Px4Mode.Manual), "MANUAL")]
    [InlineData(nameof(Px4Mode.Stabilized), "STABILIZED")]
    [InlineData(nameof(Px4Mode.Acro), "ACRO")]
    [InlineData(nameof(Px4Mode.Altitude), "ALTCTL")]
    [InlineData(nameof(Px4Mode.Position), "POSCTL")]
    [InlineData(nameof(Px4Mode.Orbit), "POSCTL.ORBIT")]
    [InlineData(nameof(Px4Mode.Offboard), "OFFBOARD")]
    [InlineData(nameof(Px4Mode.Hold), "AUTO.LOITER")]
    [InlineData(nameof(Px4Mode.Mission), "AUTO.MISSION")]
    [InlineData(nameof(Px4Mode.ReturnToLaunch), "AUTO.RTL")]
    [InlineData(nameof(Px4Mode.Land), "AUTO.LAND")]
    [InlineData(nameof(Px4Mode.Takeoff), "AUTO.TAKEOFF")]
    [InlineData(nameof(Px4Mode.FollowTarget), "AUTO.FOLLOW_TARGET")]
    [InlineData(nameof(Px4Mode.PrecisionLand), "AUTO.PRECLAND")]
    public void NamedModes_HaveTheFirmwaresNames(string mode, string expected)
    {
        // Guards the legacy bugs too: Manual was encoded as AUTO, and RTL as AUTO.LAND.
        var value = (Px4Mode)typeof(Px4Mode).GetProperty(mode)!.GetValue(null)!;

        value.Name.ShouldBe(expected);
        Px4Mode.FromCustomMode(value.CustomMode).ShouldBe(value);

        // ToString is the name, so a mode reads the same in a log line as in QGroundControl -- not the
        // record's default "Px4Mode { MainMode = 4, SubMode = 3 }".
        $"{value}".ShouldBe(expected);
    }

    [Fact]
    public void ToString_OfAnUnnamedMode_ShowsTheNumbersRatherThanGuessing()
    {
        new Px4Mode(11).ToString().ShouldBe("UNKNOWN(11)");
        new Px4Mode(Px4CustomMode.Auto, 10).ToString().ShouldBe("AUTO.UNKNOWN(10)");
    }

    [Fact]
    public void CustomFirmwareModes_CanBeNamed()
    {
        // Values no PX4 release uses, so this cannot disturb other tests.
        Px4CustomMode.RegisterMainMode(201, "TEST_MAIN");
        Px4CustomMode.RegisterSubMode(Px4CustomMode.Auto, 201, "TEST_SUB");

        new Px4Mode(201).Name.ShouldBe("TEST_MAIN");
        new Px4Mode(Px4CustomMode.Auto, 201).Name.ShouldBe("AUTO.TEST_SUB");

        Should.Throw<ArgumentOutOfRangeException>(() => Px4CustomMode.RegisterSubMode(Px4CustomMode.Auto, 0, "NOPE"));
        Should.Throw<ArgumentException>(() => Px4CustomMode.RegisterMainMode(202, " "));
    }

    [Fact]
    public async Task SendSetCustomModeAsync_IsAnExtensionOnAnyCommander()
    {
        await using var vehicle = new FakeVehicle(BasePort + 5, dropFirst: 0);
        await vehicle.ReadyAsync(Ct);

        IMavCommander commander = vehicle.Commander;
        (await commander.SendSetCustomModeAsync(Px4CustomMode.Position, cancellationToken: Ct)).Result.ShouldBe(MAV_RESULT.ACCEPTED);

        vehicle.LastCommand.ShouldNotBeNull().param2.ShouldBe((float)Px4CustomMode.Position);
    }
}
