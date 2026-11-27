namespace MavLink.Net;

/// <summary>
/// Helpers for HEARTBEAT.base_mode (<see cref="MAV_MODE_FLAG"/>), which every autopilot reports the
/// same way. What custom_mode means is autopilot-specific; see the autopilot libraries.
/// </summary>
public static class MavModeFlags
{
    /// <summary>
    /// Names the set flags of a base_mode, e.g. <c>CUSTOM_MODE_ENABLED|STABILIZE_ENABLED</c>.
    /// </summary>
    /// <param name="baseMode"> HEARTBEAT.base_mode. </param>
    /// <returns> The flag names joined by '|', or <c>NONE</c>. </returns>
    public static string Describe(MAV_MODE_FLAG baseMode)
    {
        if (baseMode == 0)
        {
            return "NONE";
        }

        var names = Enum.GetValues<MAV_MODE_FLAG>()
                        .Where(f => f != 0 && (baseMode & f) == f)
                        .Select(f => f.ToString());

        return string.Join("|", names);
    }

    /// <summary>
    /// Whether base_mode says custom_mode is meaningful. Without the flag, custom_mode is not to be
    /// interpreted.
    /// </summary>
    /// <param name="baseMode"> HEARTBEAT.base_mode. </param>
    /// <returns> True if MAV_MODE_FLAG_CUSTOM_MODE_ENABLED is set. </returns>
    public static bool IsCustomModeEnabled(MAV_MODE_FLAG baseMode) => (baseMode & MAV_MODE_FLAG.CUSTOM_MODE_ENABLED) != 0;

    /// <summary>Whether base_mode says the vehicle is armed (MAV_MODE_FLAG_SAFETY_ARMED).</summary>
    /// <param name="baseMode"> HEARTBEAT.base_mode. </param>
    /// <returns> True if armed. </returns>
    public static bool IsArmed(MAV_MODE_FLAG baseMode) => (baseMode & MAV_MODE_FLAG.SAFETY_ARMED) != 0;
}
