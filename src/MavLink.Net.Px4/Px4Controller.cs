using MavLink.Net.Dialects.Development;

namespace MavLink.Net.Px4;

/// <summary>
/// A <see cref="MavController"/> for PX4: flight-mode setting and decoding, and the development dialect
/// PX4 uses.
/// </summary>
/// <remarks>
/// <para>
/// Constructing one registers <see cref="DevelopmentDialect"/> with <see cref="MavlinkRegistry"/>
/// (idempotent), so PX4's development messages decode as soon as the listener runs. Register any other
/// dialect your firmware uses yourself, at startup.
/// </para>
/// <para>
/// Unsealed: a vehicle- or firmware-specific controller derives from this, overriding the
/// <see cref="MavController"/> extension points, and can name its own modes through
/// <see cref="Px4CustomMode.RegisterMainMode"/>/<see cref="Px4CustomMode.RegisterSubMode"/>.
/// </para>
/// </remarks>
public class Px4Controller : MavController
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Px4Controller"/> class and starts listening. See
    /// <see cref="MavController(int, IPAddress?, IPEndPoint?, TimeSpan?, byte, byte)"/>.
    /// </summary>
    /// <param name="localPort"> The port to listen on. Default 18570, PX4 SITL's GCS port. </param>
    /// <param name="localAddress"> The interface to bind. Defaults to any. </param>
    /// <param name="defaultTarget"> Where to send when no per-call target is given; null replies to whoever is heard from. </param>
    /// <param name="stateFreshness"> How long a cached latest value stays servable. </param>
    /// <param name="systemId"> The system id to send as. Defaults to 255. </param>
    /// <param name="componentId"> The component id to send as. Defaults to the GCS component. </param>
    public Px4Controller(int localPort = 18570,
                         IPAddress? localAddress = null,
                         IPEndPoint? defaultTarget = null,
                         TimeSpan? stateFreshness = null,
                         byte systemId = 255,
                         byte componentId = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER)
        : base(localPort, localAddress, defaultTarget, stateFreshness, systemId, componentId)
        => MavlinkRegistry.RegisterDialect(DevelopmentDialect.Instance);

    /// <summary>
    /// Switches the vehicle to a PX4 flight mode (DO_SET_MODE with the custom main/sub mode).
    /// </summary>
    /// <remarks>
    /// An ACCEPTED ack means commander took the command, not that the vehicle is flying the mode yet:
    /// confirm from the heartbeat (<see cref="ModeOf"/>). PX4 refuses a mode whose preconditions aren't
    /// met (e.g. POSCTL without a position estimate) and says why in STATUSTEXT.
    /// </remarks>
    /// <param name="mode"> The mode, e.g. <see cref="Px4Mode.Position"/>. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="MavController.AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="MavController.StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public virtual Task<CommandOutcome> SetModeAsync(Px4Mode mode,
                                                     TimeSpan? timeout = null,
                                                     CancellationToken cancellationToken = default)
        => RequireCommander().SendSetCustomModeAsync(mode.MainMode, mode.SubMode, timeout ?? AckTimeout, cancellationToken);

    /// <summary>
    /// The PX4 mode a HEARTBEAT reports, or null when base_mode says custom_mode isn't meaningful.
    /// </summary>
    /// <param name="heartbeat"> The HEARTBEAT. </param>
    /// <returns> The mode, or null. </returns>
    public static Px4Mode? ModeOf(in mavlink_heartbeat_t heartbeat)
        => MavModeFlags.IsCustomModeEnabled(heartbeat.base_mode) ? Px4Mode.FromCustomMode(heartbeat.custom_mode) : null;

    /// <summary>
    /// Names the PX4 mode a HEARTBEAT reports, the way the firmware does: <c>POSCTL</c>,
    /// <c>AUTO.MISSION</c>. Falls back to the base description when custom_mode isn't meaningful.
    /// </summary>
    /// <param name="heartbeat"> The HEARTBEAT to describe. </param>
    /// <returns> The mode name. </returns>
    public override string DescribeMode(in mavlink_heartbeat_t heartbeat)
        => MavModeFlags.IsCustomModeEnabled(heartbeat.base_mode)
            ? Px4CustomMode.Name(heartbeat.custom_mode)
            : base.DescribeMode(heartbeat);
}
