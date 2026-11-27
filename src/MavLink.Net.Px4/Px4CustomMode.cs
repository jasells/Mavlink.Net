namespace MavLink.Net.Px4;

/// <summary>
/// PX4's custom flight modes: the main/sub mode numbers carried in HEARTBEAT.custom_mode and
/// DO_SET_MODE, and their names. Baseline: <b>PX4 v1.12</b>.
/// </summary>
/// <remarks>
/// <para>
/// Values and names mirror <c>PX4_CUSTOM_MAIN_MODE</c>, <c>PX4_CUSTOM_SUB_MODE_AUTO</c> and
/// <c>PX4_CUSTOM_SUB_MODE_POSCTL</c> in PX4 v1.12.3's <c>src/modules/commander/px4_custom_mode.h</c>.
/// PX4 has never renumbered these, only added to them, so newer firmware's extra modes show as
/// <c>UNKNOWN(n)</c> until named with <see cref="RegisterMainMode"/>/<see cref="RegisterSubMode"/> --
/// which is also how custom firmware names its own modes.
/// </para>
/// <para>
/// AUTO sub mode 7 is unnamed: v1.12 calls it <c>RESERVED_DO_NOT_USE</c> ("was RTGS, deleted
/// 2020-03-05"). Main mode 9 is <c>SIMPLE</c>, "unused, but reserved for future use".
/// </para>
/// <para>
/// On the wire, custom_mode is the firmware's <c>px4_custom_mode</c> union laid over a uint32:
/// <c>{ uint16 reserved; uint8 main_mode; uint8 sub_mode; }</c>. HEARTBEAT reports the navigation
/// state, not the commanded main state, so a failsafe can make the two disagree.
/// </para>
/// <para>
/// The generic base_mode helpers that used to live here are <see cref="MavModeFlags"/> in core.
/// </para>
/// </remarks>
public static class Px4CustomMode
{
    /// <summary>PX4_CUSTOM_MAIN_MODE_MANUAL. Commander always permits it, and disarmed it has no failsafe.</summary>
    public const byte Manual = 1;

    /// <summary>PX4_CUSTOM_MAIN_MODE_ALTCTL (Altitude mode).</summary>
    public const byte Altitude = 2;

    /// <summary>PX4_CUSTOM_MAIN_MODE_POSCTL (Position mode). Sub modes: <see cref="PosctlOrbit"/>.</summary>
    public const byte Position = 3;

    /// <summary>PX4_CUSTOM_MAIN_MODE_AUTO. Sub modes: the <c>Auto*</c> constants.</summary>
    public const byte Auto = 4;

    /// <summary>PX4_CUSTOM_MAIN_MODE_ACRO.</summary>
    public const byte Acro = 5;

    /// <summary>PX4_CUSTOM_MAIN_MODE_OFFBOARD.</summary>
    public const byte Offboard = 6;

    /// <summary>PX4_CUSTOM_MAIN_MODE_STABILIZED.</summary>
    public const byte Stabilized = 7;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_READY.</summary>
    public const byte AutoReady = 1;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_TAKEOFF.</summary>
    public const byte AutoTakeoff = 2;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_LOITER (Hold).</summary>
    public const byte AutoLoiter = 3;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_MISSION.</summary>
    public const byte AutoMission = 4;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_RTL (Return).</summary>
    public const byte AutoRtl = 5;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_LAND.</summary>
    public const byte AutoLand = 6;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_FOLLOW_TARGET.</summary>
    public const byte AutoFollowTarget = 8;

    /// <summary>PX4_CUSTOM_SUB_MODE_AUTO_PRECLAND (precision land).</summary>
    public const byte AutoPrecland = 9;

    /// <summary>PX4_CUSTOM_SUB_MODE_POSCTL_ORBIT.</summary>
    public const byte PosctlOrbit = 1;

    /// <summary>Extracts main_mode from a HEARTBEAT custom_mode.</summary>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The main mode byte. </returns>
    public static byte MainMode(uint customMode) => (byte)(customMode >> 16);

    /// <summary>Extracts sub_mode from a HEARTBEAT custom_mode.</summary>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The sub mode byte. </returns>
    public static byte SubMode(uint customMode) => (byte)(customMode >> 24);

    /// <summary>Builds a custom_mode word from a main and sub mode.</summary>
    /// <param name="mainMode"> The main mode. </param>
    /// <param name="subMode"> The sub mode. </param>
    /// <returns> The custom_mode as HEARTBEAT carries it. </returns>
    public static uint CustomMode(byte mainMode, byte subMode = 0) => ((uint)subMode << 24) | ((uint)mainMode << 16);

    /// <summary>
    /// Names a HEARTBEAT custom_mode the way the firmware's enums do: <c>MANUAL</c>, <c>POSCTL</c>,
    /// <c>POSCTL.ORBIT</c>, <c>AUTO.MISSION</c>. Unknown values come out as <c>UNKNOWN(n)</c>.
    /// </summary>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The mode name. </returns>
    public static string Name(uint customMode)
    {
        byte main = MainMode(customMode);
        byte sub = SubMode(customMode);

        string mainName = MainModeNames.TryGetValue(main, out var m) ? m : $"UNKNOWN({main})";

        return sub == 0 ? mainName
             : SubModeNames.TryGetValue((main, sub), out var s) ? $"{mainName}.{s}"
             : $"{mainName}.UNKNOWN({sub})";
    }

    /// <summary>
    /// Names a main mode, e.g. one a newer or custom firmware adds. Replaces any existing name.
    /// </summary>
    /// <param name="mainMode"> The main mode number. </param>
    /// <param name="name"> Its name, as it should appear in <see cref="Name"/>. </param>
    public static void RegisterMainMode(byte mainMode, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        MainModeNames[mainMode] = name;
    }

    /// <summary>
    /// Names a sub mode of a main mode, e.g. one a newer or custom firmware adds. Replaces any
    /// existing name.
    /// </summary>
    /// <param name="mainMode"> The main mode it belongs to, e.g. <see cref="Auto"/>. </param>
    /// <param name="subMode"> The sub mode number (non-zero). </param>
    /// <param name="name"> Its name, as it should appear after the dot in <see cref="Name"/>. </param>
    public static void RegisterSubMode(byte mainMode, byte subMode, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfZero(subMode);
        SubModeNames[(mainMode, subMode)] = name;
    }

    // PX4 v1.12.3. Mutable so firmware can name its own modes; reads vastly outnumber writes.
    private static readonly ConcurrentDictionary<byte, string> MainModeNames = new(
    [
        new(Manual, "MANUAL"),
        new(Altitude, "ALTCTL"),
        new(Position, "POSCTL"),
        new(Auto, "AUTO"),
        new(Acro, "ACRO"),
        new(Offboard, "OFFBOARD"),
        new(Stabilized, "STABILIZED"),
        new(8, "RATTITUDE_LEGACY"),
        new(9, "SIMPLE"),
    ]);

    private static readonly ConcurrentDictionary<(byte Main, byte Sub), string> SubModeNames = new(
    [
        new((Auto, AutoReady), "READY"),
        new((Auto, AutoTakeoff), "TAKEOFF"),
        new((Auto, AutoLoiter), "LOITER"),
        new((Auto, AutoMission), "MISSION"),
        new((Auto, AutoRtl), "RTL"),
        new((Auto, AutoLand), "LAND"),
        new((Auto, AutoFollowTarget), "FOLLOW_TARGET"),
        new((Auto, AutoPrecland), "PRECLAND"),
        new((Position, PosctlOrbit), "ORBIT"),
    ]);
}
