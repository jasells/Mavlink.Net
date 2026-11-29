using MavLink.Net;
using MavLink.Net.Px4;

namespace UnitTests;

/// <summary>
/// PX4 custom modes on the wire: DO_SET_MODE encoding through the <see cref="Px4CommanderExtensions"/>
/// extension, and decoding/naming HEARTBEAT.custom_mode against the PX4 v1.12 tables. Moved from
/// MavCommanderTests when PX4 support left core.
/// </summary>
public sealed class Px4CustomModeTests
{
    // Shares the PX4 band with Px4ControllerTests, which uses offsets 0-9.
    private const int BasePort = 21300;


    /// <summary>
    /// DO_SET_MODE carries the PX4 mode in its params, not in a custom_mode word: commander reads
    /// param1 as base_mode and param2/param3 as the custom main/sub mode.
    /// </summary>
    [Fact]
    public async Task SendSetCustomModeAsync_EncodesTheModeInTheParams()
    {
        await using var vehicle = new FakeVehicle(BasePort + 10, dropFirst: 0);

        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        // A ceiling for an ack that is expected on the first attempt. The vehicle's per-attempt default
        // once proved too short on a loaded CI agent: all three attempts missed and Result was null.
        var result = await vehicle.Commander.SendSetCustomModeAsync(
            Px4CustomMode.Manual,
            timeout: TimeSpan.FromSeconds(2),
            cancellationToken: TestContext.Current.CancellationToken);

        result.Result.ShouldBe(MAV_RESULT.ACCEPTED);

        var sent = vehicle.LastCommand.ShouldNotBeNull();
        sent.command.ShouldBe(MAV_CMD.DO_SET_MODE);
        sent.param1.ShouldBe((float)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED);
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
        Px4CustomMode.CustomMode(Px4CustomMode.Auto, 4).ShouldBe(customMode);
        Px4Mode.FromCustomMode(customMode).ShouldBe(Px4Mode.Mission);
        Px4Mode.Mission.CustomMode.ShouldBe(customMode);
    }


    /// <summary>
    /// Names follow PX4 v1.12's PX4_CUSTOM_MAIN_MODE / PX4_CUSTOM_SUB_MODE_AUTO /
    /// PX4_CUSTOM_SUB_MODE_POSCTL enums, and values outside them are shown rather than guessed.
    /// </summary>
    [Theory]
    [InlineData(Px4CustomMode.Manual, 0, "MANUAL")]
    [InlineData(Px4CustomMode.Position, 0, "POSCTL")]
    [InlineData(Px4CustomMode.Position, Px4CustomMode.PosctlOrbit, "POSCTL.ORBIT")]
    [InlineData(Px4CustomMode.Auto, 4, "AUTO.MISSION")]
    [InlineData(Px4CustomMode.Auto, 7, "AUTO.UNKNOWN(7)")] // v1.12: RESERVED_DO_NOT_USE, was RTGS
    [InlineData(Px4CustomMode.Auto, 8, "AUTO.FOLLOW_TARGET")]
    [InlineData(Px4CustomMode.Auto, 9, "AUTO.PRECLAND")]
    [InlineData(Px4CustomMode.Auto, 10, "AUTO.UNKNOWN(10)")]
    [InlineData(9, 0, "SIMPLE")]
    [InlineData(Px4CustomMode.Manual, 2, "MANUAL.UNKNOWN(2)")]
    [InlineData(11, 0, "UNKNOWN(11)")]
    [InlineData(0, 0, "UNKNOWN(0)")]
    public void Px4CustomMode_NamesModesAsTheFirmwareDoes(byte main, byte sub, string expected)
    {
        uint customMode = ((uint)sub << 24) | ((uint)main << 16);

        Px4CustomMode.Name(customMode).ShouldBe(expected);
    }

    /// <summary>
    /// The extension method on a disposed commander throws before transmitting, as the commander's own
    /// command methods do (the rest of that theory stays in MavCommanderTests).
    /// </summary>
    [Fact]
    public async Task SendSetCustomModeAsync_AfterDispose_ThrowsWithoutTransmitting()
    {
        await using var vehicle = new FakeVehicle(BasePort + 11, dropFirst: 0);
        await vehicle.ReadyAsync(TestContext.Current.CancellationToken);

        var commander = vehicle.Commander;
        commander.Dispose();

        await Should.ThrowAsync<ObjectDisposedException>(
            () => commander.SendSetCustomModeAsync(Px4CustomMode.Manual, cancellationToken: TestContext.Current.CancellationToken));

        await Task.Delay(Loopback.NegativeWait, TestContext.Current.CancellationToken);
        vehicle.CommandsReceived.ShouldBe(0, "a disposed commander must not reach the vehicle");
    }
}
