namespace MavLink.Net;

/// <summary>
/// The PX4 custom flight modes this library commands, and the decoding of HEARTBEAT.custom_mode.
/// </summary>
/// <remarks>
/// <para>
/// Values mirror <c>PX4_CUSTOM_MAIN_MODE</c> in PX4's <c>src/modules/commander/px4_custom_mode.h</c>.
/// TODO(Phase 4): verify the name tables against upstream PX4 and make them extensible, so firmware
/// forks can name their own modes.
/// </para>
/// <para>
/// On the wire, custom_mode is the firmware's <c>px4_custom_mode</c> union laid over a uint32:
/// <c>{ uint16 reserved; uint8 main_mode; uint8 sub_mode; }</c>. Note that HEARTBEAT reports the
/// navigation state, not the commanded main state, so a failsafe can make the two disagree.
/// </para>
/// </remarks>
public static class Px4CustomMode
{
    /// <summary>PX4_CUSTOM_MAIN_MODE_MANUAL. Commander always permits it, and disarmed it has no failsafe.</summary>
    public const byte Manual = 1;

    /// <summary>PX4_CUSTOM_MAIN_MODE_AUTO. The only main mode with sub modes.</summary>
    public const byte Auto = 4;

    /// <summary>Extracts main_mode from a HEARTBEAT custom_mode.</summary>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The main mode byte. </returns>
    public static byte MainMode(uint customMode) => (byte)(customMode >> 16);

    /// <summary>Extracts sub_mode from a HEARTBEAT custom_mode.</summary>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The sub mode byte. </returns>
    public static byte SubMode(uint customMode) => (byte)(customMode >> 24);

    /// <summary>
    /// Names a HEARTBEAT custom_mode the way the firmware's enums do: <c>MANUAL</c>, <c>POSCTL</c>,
    /// <c>AUTO.MISSION</c>. Values not in the tables come out as <c>UNKNOWN(n)</c>.
    /// </summary>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The mode name. </returns>
    public static string Name(uint customMode)
    {
        byte main = MainMode(customMode);
        byte sub = SubMode(customMode);

        string mainName = NameOf(MainModeNames, main);

        // Only AUTO has sub modes; anything else non-zero is shown raw rather than guessed.
        return sub == 0 ? mainName
             : main == Auto ? $"{mainName}.{NameOf(AutoSubModeNames, sub)}"
             : $"{mainName}.UNKNOWN({sub})";
    }

    /// <summary>
    /// Names the set flags of HEARTBEAT.base_mode, e.g. <c>CUSTOM_MODE_ENABLED|STABILIZE_ENABLED</c>.
    /// </summary>
    /// <param name="baseMode"> HEARTBEAT.base_mode. </param>
    /// <returns> The flag names joined by '|', or <c>NONE</c>. </returns>
    public static string BaseModeFlags(byte baseMode)
    {
        var names = Enum.GetValues<MAVLink.MAV_MODE_FLAG>()
                        .Where(f => (byte)f != 0 && (baseMode & (byte)f) == (byte)f)
                        .Select(f => f.ToString());

        return baseMode == 0 ? "NONE" : string.Join("|", names);
    }

    /// <summary>
    /// Whether HEARTBEAT.base_mode says custom_mode is meaningful. Without the flag, custom_mode is
    /// not to be interpreted.
    /// </summary>
    /// <param name="baseMode"> HEARTBEAT.base_mode. </param>
    /// <returns> True if MAV_MODE_FLAG_CUSTOM_MODE_ENABLED is set. </returns>
    public static bool IsCustomModeEnabled(byte baseMode)
        => (baseMode & (byte)MAVLink.MAV_MODE_FLAG.CUSTOM_MODE_ENABLED) != 0;

    private static string NameOf(string[] names, byte value)
        => value >= 1 && value <= names.Length ? names[value - 1] : $"UNKNOWN({value})";

    // Indexed by value; PX4_CUSTOM_MAIN_MODE and PX4_CUSTOM_SUB_MODE_AUTO both start at 1.
    private static readonly string[] MainModeNames =
    [
        "MANUAL", "ALTCTL", "POSCTL", "AUTO", "ACRO", "OFFBOARD", "STABILIZED", "RATTITUDE_LEGACY",
        "KNOBS",
    ];

    private static readonly string[] AutoSubModeNames =
        ["READY", "TAKEOFF", "LOITER", "MISSION", "RTL", "LAND", "RTGS"];
}
