using System.Globalization;
using MavLink.Net.Px4;

namespace UnitTests;

/// <summary>
/// <see cref="ActuatorControlTargetView"/>: which <c>controls[]</c> index each axis reads, the group, the
/// copy semantics, and the fixed-width line its <see cref="ActuatorControlTargetView.ToString"/> promises.
/// </summary>
public sealed class ActuatorControlTargetViewTests
{
    private static mavlink_actuator_control_target_t Sample(byte group, params float[] controls)
    {
        var packet = new mavlink_actuator_control_target_t { group_mlx = group, time_usec = 123 };
        controls.CopyTo(packet.controls);
        return packet;
    }

    // ---- axes --------------------------------------------------------------------------------------

    /// <summary>
    /// The mapping is PX4's actuator_controls order, which the wire does not record: roll, pitch, yaw,
    /// throttle in indices 0-3, and 4-7 airframe-specific and unnamed.
    /// </summary>
    [Fact]
    public void Axes_ReadControlsZeroToThree_InPx4Order()
    {
        var view = new ActuatorControlTargetView(Sample(0, 0.125f, -0.25f, 0.5f, -1f, 9f, 9f, 9f, 9f));

        view.Roll.ShouldBe(0.125f);
        view.Pitch.ShouldBe(-0.25f);
        view.Yaw.ShouldBe(0.5f);
        view.Throttle.ShouldBe(-1f);
    }

    [Theory]
    [InlineData(0, VtolActuatorGroup.Multicopter)]
    [InlineData(1, VtolActuatorGroup.FixedWing)]
    [InlineData(2, (VtolActuatorGroup)2)]   // a group this does not name is still reported, not hidden
    public void GroupMlx_IsTheSamplesGroup(byte group, VtolActuatorGroup expected)
    {
        new ActuatorControlTargetView(Sample(group)).GroupMlx.ShouldBe(expected);
    }

    /// <summary>
    /// A view copies its payload, so it outlives the frame it came from: samples are recorded on the
    /// parser thread and inspected later, by which time the source has moved on.
    /// </summary>
    [Fact]
    public void View_CopiesThePayload()
    {
        var packet = Sample(0, 0.5f);
        var view = new ActuatorControlTargetView(packet);

        packet.controls[0] = -0.75f;
        packet.group_mlx = 1;

        view.Roll.ShouldBe(0.5f);
        view.GroupMlx.ShouldBe(VtolActuatorGroup.Multicopter);
        view.Packet.time_usec.ShouldBe(123UL, "fields the view does not name stay reachable through Packet");
    }

    // ---- ToString ----------------------------------------------------------------------------------

    /// <summary>
    /// Lines are read as columns: across groups of different name lengths, and values that are
    /// positive, negative, zero and -1, every label starts at the same position on every line.
    /// </summary>
    [Fact]
    public void ToString_KeepsEveryColumnAligned_AcrossGroupsAndValues()
    {
        string[] lines =
        [
            new ActuatorControlTargetView(Sample(0, 1f, -1f, 0f, -1f)).ToString(),
            new ActuatorControlTargetView(Sample(1, 0f, 0.25f, -0.3f, 0.5f)).ToString(),
            new ActuatorControlTargetView(Sample(0, -0.004f, 0.999f, 0.001f, 0f)).ToString(),
            new ActuatorControlTargetView(Sample(2, 0.5f, 0f, 0f, 1f)).ToString(),
        ];

        lines.Select(l => l.Length).Distinct().ShouldHaveSingleItem($"lines differ in length:\n{string.Join('\n', lines)}");

        foreach (string label in (string[])["roll[0]=", "pitch[1]=", "yaw[2]=", "throttle[3]="])
        {
            lines.Select(l => l.IndexOf(label, StringComparison.Ordinal)).Distinct()
                 .ShouldHaveSingleItem($"{label} moves between lines:\n{string.Join('\n', lines)}");
        }
    }

    /// <summary>
    /// The whole line, exactly: the group padded to the longest group name, then each axis signed to
    /// three decimals -- the tolerance the surface checks compare with, so the printout neither hides a
    /// difference that matters nor implies precision finer than the comparison.
    /// </summary>
    [Fact]
    public void ToString_IsTheGroup_ThenEachAxisSignedToThreeDecimals()
    {
        new ActuatorControlTargetView(Sample(1, 0.5f, -0.25f, 0f, -1f)).ToString()
            .ShouldBe("group=FixedWing   roll[0]=+0.500 pitch[1]=-0.250 yaw[2]= 0.000 throttle[3]=-1.000");

        new ActuatorControlTargetView(Sample(0, 0.1234f, -0.0006f, 0.0004f, 0.9996f)).ToString()
            .ShouldBe("group=Multicopter roll[0]=+0.123 pitch[1]=-0.001 yaw[2]= 0.000 throttle[3]=+1.000");
    }

    /// <summary>
    /// Zero prints unsigned but as wide as a signed value: "+0" would read as a commanded deflection
    /// rather than the absence of one. A value that rounds to zero is zero too.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(0.0001f)]
    [InlineData(-0.0001f)]
    public void ToString_PrintsZero_Unsigned(float value)
    {
        string line = new ActuatorControlTargetView(Sample(0, value)).ToString();

        line.ShouldContain("roll[0]= 0.000 ");
    }

    /// <summary>A comma decimal separator would make a space-delimited line ambiguous.</summary>
    [Fact]
    public void ToString_IgnoresTheMachinesCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            string line = new ActuatorControlTargetView(Sample(0, 0.5f, -0.25f)).ToString();

            line.ShouldContain("roll[0]=+0.500 pitch[1]=-0.250");
            line.ShouldNotContain(",");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
