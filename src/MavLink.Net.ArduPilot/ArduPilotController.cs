using Apm = MavLink.Net.Dialects.Ardupilotmega;

namespace MavLink.Net.ArduPilot;

/// <summary>Which ArduPilot firmware a vehicle runs, which decides what its custom_mode numbers mean.</summary>
public enum ArduPilotFirmware
{
    /// <summary>Not an ArduPilot vehicle type this library maps (or not yet known).</summary>
    Unknown,

    /// <summary>ArduCopter (multirotors, helicopters). Modes: <see cref="Apm.COPTER_MODE"/>.</summary>
    Copter,

    /// <summary>ArduPlane (fixed wing, QuadPlane/VTOL). Modes: <see cref="Apm.PLANE_MODE"/>.</summary>
    Plane,

    /// <summary>ArduRover (rovers, boats). Modes: <see cref="Apm.ROVER_MODE"/>.</summary>
    Rover,

    /// <summary>ArduSub. Modes: <see cref="Apm.SUB_MODE"/>.</summary>
    Sub,

    /// <summary>AntennaTracker. Modes: <see cref="Apm.TRACKER_MODE"/>.</summary>
    Tracker,
}

/// <summary>
/// A <see cref="MavController"/> for ArduPilot: flight-mode setting and decoding for Copter, Plane,
/// Rover, Sub and Tracker, and the ardupilotmega dialect.
/// </summary>
/// <remarks>
/// <para>
/// <b>Mode tables come from the dialect, not from this library.</b> ArduPilot publishes its mode
/// numbers in <c>ardupilotmega.xml</c> (<c>COPTER_MODE</c>, <c>PLANE_MODE</c>, ...), so the baseline is
/// the pinned upstream mavlink XML this package was generated from. custom_mode is a plain mode number
/// whose meaning depends on the firmware, which is inferred from the HEARTBEAT vehicle type
/// (<see cref="FirmwareOf"/>).
/// </para>
/// <para>
/// Constructing one registers <c>ardupilotmega</c> and its five includes with
/// <see cref="MavlinkRegistry"/> (idempotent), so ArduPilot's messages decode as soon as the listener
/// runs.
/// </para>
/// <para>
/// <b>Missions:</b> ArduPilot keeps the home position as mission item 0 and overwrites whatever is
/// uploaded there. This controller does not hide that: uploads and downloads are exactly the vehicle's
/// list. Use <see cref="ArduPilotMission.WithHome"/>/<see cref="ArduPilotMission.WithoutHome"/> to add
/// or strip the home slot, and remember mission item numbers (e.g. for
/// <see cref="MavController.SetCurrentMissionItemAsync"/>) count it.
/// </para>
/// </remarks>
public class ArduPilotController : MavController
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ArduPilotController"/> class and starts listening.
    /// See <see cref="MavController(int, IPAddress?, IPEndPoint?, TimeSpan?, byte, byte)"/>.
    /// </summary>
    /// <param name="localPort"> The port to listen on. Default 14550, ArduPilot SITL's GCS port. </param>
    /// <param name="localAddress"> The interface to bind. Defaults to any. </param>
    /// <param name="defaultTarget"> Where to send when no per-call target is given; null replies to whoever is heard from. </param>
    /// <param name="stateFreshness"> How long a cached latest value stays servable. </param>
    /// <param name="systemId"> The system id to send as. Defaults to 255. </param>
    /// <param name="componentId"> The component id to send as. Defaults to the GCS component. </param>
    public ArduPilotController(int localPort = 14550,
                               IPAddress? localAddress = null,
                               IPEndPoint? defaultTarget = null,
                               TimeSpan? stateFreshness = null,
                               byte systemId = 255,
                               byte componentId = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER)
        : base(localPort, localAddress, defaultTarget, stateFreshness, systemId, componentId)
        => RegisterDialects();

    /// <summary>
    /// Gets the dialects this library generates: ardupilotmega and the non-core files it includes.
    /// </summary>
    public static IReadOnlyList<IMavlinkDialect> Dialects { get; } =
    [
        Apm.ArdupilotmegaDialect.Instance,
        global::MavLink.Net.Dialects.Uavionix.UavionixDialect.Instance,
        global::MavLink.Net.Dialects.Icarous.IcarousDialect.Instance,
        global::MavLink.Net.Dialects.Loweheiser.LoweheiserDialect.Instance,
        global::MavLink.Net.Dialects.Cubepilot.CubepilotDialect.Instance,
        global::MavLink.Net.Dialects.Csairlink.CsairlinkDialect.Instance,
    ];

    /// <summary>
    /// Registers <see cref="Dialects"/> with <see cref="MavlinkRegistry"/>. Idempotent; the constructor
    /// calls it. Call it yourself to decode ArduPilot messages without a controller.
    /// </summary>
    public static void RegisterDialects()
    {
        foreach (var dialect in Dialects)
        {
            MavlinkRegistry.RegisterDialect(dialect);
        }
    }

    /// <summary>
    /// Gets the firmware the discovered vehicle runs, from its first HEARTBEAT's type, or
    /// <see cref="ArduPilotFirmware.Unknown"/> before <see cref="MavController.StartAsync"/>.
    /// </summary>
    public ArduPilotFirmware Firmware => VehicleType is { } type ? FirmwareOf(type) : ArduPilotFirmware.Unknown;

    /// <summary>
    /// Switches the vehicle to a flight mode by number (DO_SET_MODE, base_mode CUSTOM_MODE_ENABLED,
    /// param2 the mode number).
    /// </summary>
    /// <remarks>
    /// The number means different things on different firmware; prefer the typed overloads. An
    /// ACCEPTED ack means the autopilot took the command; confirm the mode from the heartbeat.
    /// </remarks>
    /// <param name="customMode"> The firmware's mode number. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="MavController.AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="MavController.StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public virtual Task<CommandOutcome> SetModeAsync(uint customMode,
                                                     TimeSpan? timeout = null,
                                                     CancellationToken cancellationToken = default)
    {
        var commander = RequireCommander();

        var command = new mavlink_command_long_t
        {
            param1 = (float)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED,
            param2 = customMode,
        };

        return commander.SendCommandAsync(MAV_CMD.DO_SET_MODE, command, timeout ?? AckTimeout, cancellationToken);
    }

    /// <summary>Switches an ArduCopter vehicle to a flight mode.</summary>
    /// <param name="mode"> The mode. </param>
    /// <param name="timeout"> Per-attempt ack budget. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    public Task<CommandOutcome> SetModeAsync(Apm.COPTER_MODE mode, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        => SetModeAsync(checked((uint)mode), timeout, cancellationToken);

    /// <summary>Switches an ArduPlane vehicle to a flight mode.</summary>
    /// <param name="mode"> The mode. </param>
    /// <param name="timeout"> Per-attempt ack budget. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    public Task<CommandOutcome> SetModeAsync(Apm.PLANE_MODE mode, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        => SetModeAsync(checked((uint)mode), timeout, cancellationToken);

    /// <summary>Switches an ArduRover vehicle to a flight mode.</summary>
    /// <param name="mode"> The mode. </param>
    /// <param name="timeout"> Per-attempt ack budget. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    public Task<CommandOutcome> SetModeAsync(Apm.ROVER_MODE mode, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        => SetModeAsync(checked((uint)mode), timeout, cancellationToken);

    /// <summary>Switches an ArduSub vehicle to a flight mode.</summary>
    /// <param name="mode"> The mode. </param>
    /// <param name="timeout"> Per-attempt ack budget. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    public Task<CommandOutcome> SetModeAsync(Apm.SUB_MODE mode, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        => SetModeAsync(checked((uint)mode), timeout, cancellationToken);

    /// <summary>Switches an AntennaTracker to a mode.</summary>
    /// <param name="mode"> The mode. </param>
    /// <param name="timeout"> Per-attempt ack budget. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    public Task<CommandOutcome> SetModeAsync(Apm.TRACKER_MODE mode, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        => SetModeAsync(checked((uint)mode), timeout, cancellationToken);

    /// <summary>
    /// Names the mode a HEARTBEAT reports, using the mode table of the firmware its vehicle type
    /// implies: <c>LOITER</c>, <c>AUTO</c>, <c>QHOVER</c>. Falls back to the base description when
    /// custom_mode isn't meaningful or the firmware is unknown.
    /// </summary>
    /// <param name="heartbeat"> The HEARTBEAT to describe. </param>
    /// <returns> The mode name. </returns>
    public override string DescribeMode(in mavlink_heartbeat_t heartbeat)
        => MavModeFlags.IsCustomModeEnabled(heartbeat.base_mode) && FirmwareOf(heartbeat.type) != ArduPilotFirmware.Unknown
            ? ModeName(FirmwareOf(heartbeat.type), heartbeat.custom_mode)
            : base.DescribeMode(heartbeat);

    /// <summary>The ArduPilot firmware a HEARTBEAT vehicle type implies.</summary>
    /// <param name="type"> HEARTBEAT.type. </param>
    /// <returns> The firmware, or <see cref="ArduPilotFirmware.Unknown"/>. </returns>
    public static ArduPilotFirmware FirmwareOf(MAV_TYPE type) => type switch
    {
        MAV_TYPE.QUADROTOR or MAV_TYPE.HEXAROTOR or MAV_TYPE.OCTOROTOR or MAV_TYPE.TRICOPTER
            or MAV_TYPE.COAXIAL or MAV_TYPE.HELICOPTER or MAV_TYPE.DODECAROTOR or MAV_TYPE.DECAROTOR
            or MAV_TYPE.GENERIC_MULTIROTOR => ArduPilotFirmware.Copter,
        MAV_TYPE.FIXED_WING or MAV_TYPE.VTOL_TAILSITTER_DUOROTOR or MAV_TYPE.VTOL_TAILSITTER_QUADROTOR
            or MAV_TYPE.VTOL_TILTROTOR or MAV_TYPE.VTOL_FIXEDROTOR or MAV_TYPE.VTOL_TAILSITTER
            or MAV_TYPE.VTOL_TILTWING => ArduPilotFirmware.Plane,
        MAV_TYPE.GROUND_ROVER or MAV_TYPE.SURFACE_BOAT => ArduPilotFirmware.Rover,
        MAV_TYPE.SUBMARINE => ArduPilotFirmware.Sub,
        MAV_TYPE.ANTENNA_TRACKER => ArduPilotFirmware.Tracker,
        _ => ArduPilotFirmware.Unknown,
    };

    /// <summary>Names a mode number in a firmware's mode table, or <c>UNKNOWN(n)</c>.</summary>
    /// <param name="firmware"> The firmware. </param>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The mode name. </returns>
    public static string ModeName(ArduPilotFirmware firmware, uint customMode)
    {
        if (customMode > int.MaxValue)
        {
            return $"UNKNOWN({customMode})";
        }

        int value = (int)customMode;
        return firmware switch
        {
            ArduPilotFirmware.Copter => NameOf((Apm.COPTER_MODE)value),
            ArduPilotFirmware.Plane => NameOf((Apm.PLANE_MODE)value),
            ArduPilotFirmware.Rover => NameOf((Apm.ROVER_MODE)value),
            ArduPilotFirmware.Sub => NameOf((Apm.SUB_MODE)value),
            ArduPilotFirmware.Tracker => NameOf((Apm.TRACKER_MODE)value),
            _ => $"UNKNOWN({customMode})",
        };

        static string NameOf<TMode>(TMode mode)
            where TMode : struct, Enum
            => Enum.IsDefined(mode) ? mode.ToString() : $"UNKNOWN({Convert.ToInt64(mode, System.Globalization.CultureInfo.InvariantCulture)})";
    }
}
