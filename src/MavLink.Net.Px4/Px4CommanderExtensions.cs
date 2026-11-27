namespace MavLink.Net.Px4;

/// <summary>
/// PX4-specific commands, as extension methods on <see cref="IMavCommander"/>.
/// </summary>
/// <remarks>
/// Extension methods rather than members, so the generic commander carries nothing autopilot-specific
/// while call sites keep the same shape (<c>commander.SendSetCustomModeAsync(...)</c>) with a
/// <c>using MavLink.Net.Px4;</c>.
/// </remarks>
public static class Px4CommanderExtensions
{
    /// <summary>
    /// Sends DO_SET_MODE with base_mode = CUSTOM_MODE_ENABLED and the given PX4 custom main/sub mode.
    /// See <see cref="Px4CustomMode"/>.
    /// </summary>
    /// <remarks>
    /// PX4's encoding: param1 base_mode, param2 main mode, param3 sub mode. (ArduPilot puts its mode
    /// number in param2 and ignores param3, so this is not portable.) An ACCEPTED ack means commander
    /// took the command, not that the vehicle is now flying the mode: confirm that from
    /// HEARTBEAT.custom_mode.
    /// </remarks>
    /// <param name="commander"> The commander. </param>
    /// <param name="mainMode"> The custom main mode, e.g. <see cref="Px4CustomMode.Manual"/>. </param>
    /// <param name="subMode"> The custom sub mode. Only AUTO (and POSCTL) use one. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to the commander's <see cref="IMavCommander.DefaultTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> What the vehicle answered and what it cost. </returns>
    public static Task<CommandOutcome> SendSetCustomModeAsync(this IMavCommander commander,
                                                              byte mainMode,
                                                              byte subMode = 0,
                                                              TimeSpan? timeout = null,
                                                              CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commander);

        var command = new mavlink_command_long_t
        {
            param1 = (float)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED,
            param2 = mainMode,
            param3 = subMode,
        };

        return commander.SendCommandAsync(MAV_CMD.DO_SET_MODE, command, timeout, cancellationToken);
    }
}
