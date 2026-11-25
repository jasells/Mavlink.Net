namespace MavLink.Net;

/// <summary>
/// Defines groups in <see cref="MAVLink.mavlink_actuator_control_target_t.group_mlx"/>
/// </summary>
public enum VtolActuatorGroup : byte
{
    Multicopter = 0,
    FixedWing = 1,
}

/// <summary>
/// The read-only axis contract a decoded ACTUATOR_CONTROL_TARGET sample satisfies.
/// </summary>
///<example>
/// // public members
/// {
///    VtolActuatorGroup GroupMlx { get; }
///    float Pitch { get; }
///    float Roll { get; }
///    float Throttle { get; }
///    float Yaw { get; }
///    string ToString();
/// }
///</example>
/// <summary>
/// Names the axes in an ACTUATOR_CONTROL_TARGET payload.
/// </summary>
/// <remarks>
/// <para>
/// The wire carries a bare <c>controls[8]</c>, and the index-to-axis mapping is a convention the
/// payload itself does not record. PX4 copies <c>actuator_controls.control[]</c> into it with no
/// remapping, so the order is that topic's: roll, pitch, yaw, throttle, then four airframe-specific
/// channels this does not name.
/// </para>
/// <para>
/// These are the pre-mixer normalized values, not servo positions. Roll and pitch run to the full
/// <c>[-1, 1]</c>; yaw on a tiltrotor is bounded by <c>VT_TILT_THR_MAX</c> because the hover yaw axis
/// is differential tilt rather than a surface; throttle sits at <c>-1</c> whenever the autopilot is
/// holding the motors down.
/// </para>
/// </remarks>
public struct ActuatorControlTargetView
{
    /// <summary>Gets the roll command, <c>controls[0]</c>. Positive is right.</summary>
    public float Roll => Packet.controls[0];

    /// <summary>Gets the pitch command, <c>controls[1]</c>. Positive is up.</summary>
    public float Pitch => Packet.controls[1];

    /// <summary>Gets the yaw command, <c>controls[2]</c>. Positive is right.</summary>
    public float Yaw => Packet.controls[2];

    /// <summary>Gets the throttle command, <c>controls[3]</c>.</summary>
    /// <remarks>
    /// Worth checking even when the question is about a surface. The autopilot forces this to
    /// <c>-1</c> while it is holding the motors down -- preflight control being one such state -- so
    /// a value of anything else says the vehicle is not in the mode the caller believes it is in.
    /// That is a distinction an acknowledgement does not always make.
    /// </remarks>
    public float Throttle => Packet.controls[3];

    /// <summary>
    /// Gets which actuator group this sample describes.
    /// </summary>
    /// <remarks>
    /// Both the message id and the field are shared across groups, so a subscriber on
    /// ACTUATOR_CONTROL_TARGET sees every configured group interleaved and can only tell them apart
    /// by this. On a VTOL, group 0 is the multicopter path and group 1 the fixed-wing one; PX4
    /// streams both, which is why a 1 Hz stream appears to arrive at 2 Hz.
    /// </remarks>
    public VtolActuatorGroup GroupMlx => (VtolActuatorGroup)Packet.group_mlx;

    /// <summary>
    /// Initializes a new instance of the <see cref="ActuatorControlTargetView"/> struct.
    /// </summary>
    /// <remarks>
    /// Copies the payload rather than referencing it, so a view outlives the frame it came from --
    /// which it has to, since the usual pattern is to record samples on the parser thread and inspect
    /// them later.
    /// </remarks>
    /// <param name="msg"> The decoded payload. </param>
    public ActuatorControlTargetView(MAVLink.mavlink_actuator_control_target_t msg) => Packet = msg;

    /// <summary>
    /// Returns the sample as one fixed-width line, a labelled column per axis.
    /// </summary>
    /// <returns> The group, then roll, pitch, yaw and throttle, each signed to three decimals. </returns>
    /// <remarks>
    /// <para>
    /// Every field is fixed-width, because these are read as a column rather than one at a time: the
    /// surface checks print one line per sample and the question being asked of them is which frame
    /// an axis changed on. Ragged widths are the norm here rather than the exception -- the group
    /// names differ in length, roll and pitch run to +-1 while yaw rides on <c>VT_TILT_THR_MAX</c>,
    /// and throttle sits at -1, so a single dump holds "Multicopter", "FixedWing", "0", "-1" and
    /// "-0.3". Left unpadded, every column downstream of the widest value shifts line to line.
    /// </para>
    /// <para>
    /// Three decimals because that is the tolerance the surface checks compare with: a difference
    /// finer than this could not have changed their outcome, so printing it would imply a precision
    /// the reader does not actually have. Invariant, so the decimal separator cannot vary with the
    /// machine's locale and turn a space-delimited line into an ambiguous one.
    /// </para>
    /// </remarks>
    public override string ToString()
        => $"group={GroupMlx.ToString().PadRight(GroupWidth)} roll[0]={Axis(Roll)} "
           + $"pitch[1]={Axis(Pitch)} yaw[2]={Axis(Yaw)} throttle[3]={Axis(Throttle)}";

    /// <summary>Formats one axis to the fixed width <see cref="ToString"/> relies on.</summary>
    /// <param name="value"> The reported axis value. </param>
    /// <returns> The value, signed, to three decimals. </returns>
    private static string Axis(float value) => value.ToString(AxisFormat, CultureInfo.InvariantCulture);

    // positive;negative;zero. The negative section has to carry its own sign -- .NET does not add one
    // -- and the zero section leads with a space so an unsigned zero is still as wide as a signed
    // value. Without that third section zero would print as "+0.000", which reads as a commanded
    // deflection rather than the absence of one.
    private const string AxisFormat = "+0.00;-0.00; 0.00";

    // Computed rather than written as a literal so that naming a third group cannot silently break
    // the alignment this type promises. Runs once.
    private static readonly int GroupWidth = Enum.GetNames<VtolActuatorGroup>().Max(name => name.Length);

    public MAVLink.mavlink_actuator_control_target_t Packet { get; set; }

}
