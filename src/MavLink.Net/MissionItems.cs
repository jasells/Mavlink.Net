using MavLink.Net.Utilities;
using static MAVLink;

namespace MavLink.Net;

public interface IMissionItem
{
    bool AutoContinue { get; init; }
    MAV_CMD Command { get; init; }
    MAV_FRAME Frame { get; init; }
    double Latitude { get; }
    double Longitude { get; }
    float Param1 { get; init; }
    float Param2 { get; init; }
    float Param3 { get; init; }
    float Param4 { get; init; }
    ushort Seq { get; init; }
    int X { get; init; }
    int Y { get; init; }
    float Z { get; init; }

    static abstract MAV_FRAME Canonical(MAV_FRAME frame);
    static abstract MissionItem FromWire(in mavlink_mission_item_int_t wire);
    static abstract bool IsGlobal(MAV_FRAME frame);
    void Deconstruct(out ushort Seq, out MAV_FRAME Frame, out MAV_CMD Command, out bool AutoContinue, out float Param1, out float Param2, out float Param3, out float Param4, out int X, out int Y, out float Z);
    IReadOnlyList<string> DifferencesFrom(MissionItem actual, float floatTolerance = 0.001F, int positionTolerance = 1);
    bool Equals(MissionItem? other);
    bool Equals(object? obj);
    int GetHashCode();
    string ToString();
    mavlink_mission_item_int_t ToWire(byte targetSystem, byte targetComponent);
}

/// <summary>
/// One mission item as it travels on the wire in MISSION_ITEM_INT.
/// </summary>
/// <remarks>
/// <para>
/// Wire-level on purpose: <see cref="X"/> and <see cref="Y"/> are already scaled integers, so what is
/// uploaded, what is downloaded back and what is compared are the same numbers. Converting from a
/// QGroundControl plan is <see cref="QgcPlanFile"/>'s job.
/// </para>
/// <para>
/// A record, so two items compare by value. <see cref="float.NaN"/> equals itself under record
/// equality (it uses <see cref="float.Equals(float)"/>, not <c>==</c>), which is what a round-trip
/// check wants: a NaN param4 sent is a NaN param4 expected back.
/// </para>
/// </remarks>
/// <param name="Seq"> Position in the mission, from zero. </param>
/// <param name="Frame"> The coordinate frame of <see cref="X"/>, <see cref="Y"/> and <see cref="Z"/>. </param>
/// <param name="Command"> The MAV_CMD, e.g. NAV_WAYPOINT (16) or NAV_LOITER_TIME (19). </param>
/// <param name="AutoContinue"> Whether the vehicle moves on to the next item by itself. </param>
/// <param name="Param1"> Command parameter 1. </param>
/// <param name="Param2"> Command parameter 2. </param>
/// <param name="Param3"> Command parameter 3. </param>
/// <param name="Param4"> Command parameter 4. NaN means "leave unchanged" for many commands. </param>
/// <param name="X"> Latitude × 1e7 in a global frame; param5 unscaled otherwise. </param>
/// <param name="Y"> Longitude × 1e7 in a global frame; param6 unscaled otherwise. </param>
/// <param name="Z"> Altitude in metres in a global frame; param7 otherwise. </param>
public sealed record MissionItem(ushort Seq,
                                 MAV_FRAME Frame,
                                 MAV_CMD Command,
                                 bool AutoContinue,
                                 float Param1,
                                 float Param2,
                                 float Param3,
                                 float Param4,
                                 int X,
                                 int Y,
                                 float Z) : IMissionItem
{
    /// <summary>Scale between degrees and the integer lat/lon MISSION_ITEM_INT carries.</summary>
    public const double DegreesScale = 1e7;

    /// <summary>Gets <see cref="X"/> as degrees. Meaningful only in a global frame.</summary>
    public double Latitude => X / DegreesScale;

    /// <summary>Gets <see cref="Y"/> as degrees. Meaningful only in a global frame.</summary>
    public double Longitude => Y / DegreesScale;

    /// <summary>
    /// Gets whether <paramref name="frame"/> carries latitude/longitude in x/y, and so is scaled by 1e7.
    /// </summary>
    /// <param name="frame"> The frame. </param>
    /// <returns> True for the global frames, with or without the _INT suffix. </returns>
    public static bool IsGlobal(MAV_FRAME frame)
        => Canonical(frame) is MAV_FRAME.GLOBAL or MAV_FRAME.GLOBAL_RELATIVE_ALT or MAV_FRAME.GLOBAL_TERRAIN_ALT;

    /// <summary>
    /// Folds each <c>_INT</c> frame onto its plain twin.
    /// </summary>
    /// <remarks>
    /// The pairs mean the same thing; the suffix only said which message type carried them, and
    /// MISSION_ITEM_INT made that redundant. PX4 is known to hand back GLOBAL_INT for an item uploaded
    /// as GLOBAL, so a round-trip comparison has to treat the two as one.
    /// </remarks>
    /// <param name="frame"> The frame. </param>
    /// <returns> The frame without the <c>_INT</c> suffix. </returns>
    public static MAV_FRAME Canonical(MAV_FRAME frame) => frame switch
    {
        MAV_FRAME.GLOBAL_INT => MAV_FRAME.GLOBAL,
        MAV_FRAME.GLOBAL_RELATIVE_ALT_INT => MAV_FRAME.GLOBAL_RELATIVE_ALT,
        MAV_FRAME.GLOBAL_TERRAIN_ALT_INT => MAV_FRAME.GLOBAL_TERRAIN_ALT,
        _ => frame,
    };

    /// <summary>Builds the MISSION_ITEM_INT that uploads this item.</summary>
    /// <param name="targetSystem"> The vehicle's system id. </param>
    /// <param name="targetComponent"> The vehicle's component id. </param>
    /// <returns> The payload. </returns>
    public mavlink_mission_item_int_t ToWire(byte targetSystem, byte targetComponent) => new()
    {
        target_system = targetSystem,
        target_component = targetComponent,
        seq = Seq,
        frame = (byte)Frame,
        command = (ushort)Command,
        current = 0,
        autocontinue = (byte)(AutoContinue ? 1 : 0), //1 to continue and 0 to not
        param1 = Param1,
        param2 = Param2,
        param3 = Param3,
        param4 = Param4,
        x = X,
        y = Y,
        z = Z,
        mission_type = (byte)MAV_MISSION_TYPE.MISSION,
    };

    /// <summary>Reads an item from a MISSION_ITEM_INT the vehicle sent.</summary>
    /// <param name="wire"> The payload. </param>
    /// <returns> The item. </returns>
    public static MissionItem FromWire(in mavlink_mission_item_int_t wire) => new(
        wire.seq,
        (MAV_FRAME)wire.frame,
        (MAV_CMD)wire.command,
        wire.autocontinue != 0,
        wire.param1,
        wire.param2,
        wire.param3,
        wire.param4,
        wire.x,
        wire.y,
        wire.z);

    /// <summary>
    /// Lists every way <paramref name="actual"/>, as read back from the vehicle, differs from this
    /// item as it was sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A list of readable differences rather than a bool, so a failing check says which field moved
    /// and by how much without the caller dumping both items and diffing by eye.
    /// </para>
    /// <para>
    /// Tolerant only where the vehicle legitimately re-encodes:
    /// </para>
    /// <list type="bullet">
    /// <item><description>Frames compare by <see cref="Canonical"/>.</description></item>
    /// <item><description>
    /// x/y may be off by <paramref name="positionTolerance"/> counts, one by default (1e-7°, about a
    /// centimetre): PX4 stores lat/lon as a double and rounds on the way back out.
    /// </description></item>
    /// <item><description>Floats compare within <paramref name="floatTolerance"/>.</description></item>
    /// <item><description>
    /// A NaN param sent matches anything returned. NaN asks the vehicle to use its own default, and
    /// the vehicle is free to report the value it chose.
    /// </description></item>
    /// </list>
    /// </remarks>
    /// <param name="actual"> The item the vehicle reported. </param>
    /// <param name="floatTolerance"> Allowed difference for params and z. </param>
    /// <param name="positionTolerance">
    /// Allowed difference in x/y counts. 1 for a round trip; wider when comparing two files that store
    /// coordinates to different precision (1e-6° is 10 counts).
    /// </param>
    /// <returns> One line per difference; empty when they match. </returns>
    public IReadOnlyList<string> DifferencesFrom(MissionItem actual, float floatTolerance = 1e-3f, int positionTolerance = 1)
    {
        ArgumentNullException.ThrowIfNull(actual);

        var diffs = new List<string>();

        if (actual.Seq != Seq)
        {
            diffs.Add($"seq: sent {Seq}, got {actual.Seq}");
        }

        if (actual.Command != Command)
        {
            diffs.Add($"command: sent {Command} ({(ushort)Command}), got {actual.Command} ({(ushort)actual.Command})");
        }

        if (Canonical(actual.Frame) != Canonical(Frame))
        {
            diffs.Add($"frame: sent {Frame}, got {actual.Frame}");
        }

        if (actual.AutoContinue != AutoContinue)
        {
            diffs.Add($"autocontinue: sent {AutoContinue}, got {actual.AutoContinue}");
        }

        CompareParam("param1", Param1, actual.Param1);
        CompareParam("param2", Param2, actual.Param2);
        CompareParam("param3", Param3, actual.Param3);
        CompareParam("param4", Param4, actual.Param4);

        if (Math.Abs((long)actual.X - X) > positionTolerance)
        {
            diffs.Add($"x: sent {X}, got {actual.X}");
        }

        if (Math.Abs((long)actual.Y - Y) > positionTolerance)
        {
            diffs.Add($"y: sent {Y}, got {actual.Y}");
        }

        CompareParam("z", Z, actual.Z);

        return diffs;

        void CompareParam(string name, float sent, float got)
        {
            if (float.IsNaN(sent))
            {
                return;
            }

            if (float.IsNaN(got) || Math.Abs(got - sent) > floatTolerance)
            {
                diffs.Add($"{name}: sent {sent}, got {got}");
            }
        }
    }

    /// <inheritdoc/>
    public override string ToString()
        => IsGlobal(Frame)
            ? $"#{Seq} {Command} ({(ushort)Command}) {Frame} lat={Latitude:F7} lon={Longitude:F7} alt={Z:F2} "
              + $"p=[{Param1}, {Param2}, {Param3}, {Param4}] auto={AutoContinue}"
            : $"#{Seq} {Command} ({(ushort)Command}) {Frame} p=[{Param1}, {Param2}, {Param3}, {Param4}, {X}, {Y}, {Z}] "
              + $"auto={AutoContinue}";
}
