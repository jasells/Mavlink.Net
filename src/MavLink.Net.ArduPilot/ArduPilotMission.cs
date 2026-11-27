namespace MavLink.Net.ArduPilot;

/// <summary>
/// ArduPilot's mission convention: item 0 is the home position.
/// </summary>
/// <remarks>
/// <para>
/// ArduPilot stores home as mission item 0 and overwrites whatever is uploaded in that slot, so the
/// first real item is seq 1. A mission planned without a home slot (e.g. read from a QGroundControl
/// <c>.plan</c>) needs one added before upload, and a downloaded mission starts with the vehicle's home.
/// </para>
/// <para>
/// <see cref="ArduPilotController"/> does not do this implicitly: the uploaded and downloaded lists are
/// exactly the vehicle's, so mission item numbers (e.g. for
/// <see cref="MavController.SetCurrentMissionItemAsync"/>) always match what the vehicle reports. These
/// helpers make the conversion explicit.
/// </para>
/// </remarks>
public static class ArduPilotMission
{
    /// <summary>
    /// Prepends a home slot to a mission that has none.
    /// </summary>
    /// <param name="items"> The mission without a home slot. </param>
    /// <param name="home">
    /// What to put in slot 0. ArduPilot replaces it with the real home, so the default -- a waypoint
    /// at 0,0,0 in the global frame -- is only a placeholder.
    /// </param>
    /// <returns> The mission with item 0 the home slot, renumbered from 0. </returns>
    public static IReadOnlyList<MissionItem> WithHome(IReadOnlyList<MissionItem> items, MissionItem? home = null)
    {
        ArgumentNullException.ThrowIfNull(items);

        var slot = home ?? new MissionItem(0, MAV_FRAME.GLOBAL, MAV_CMD.WAYPOINT, true, 0, 0, 0, 0, 0, 0, 0);

        return [slot with { Seq = 0 }, .. items.Select((item, i) => item with { Seq = (ushort)(i + 1) })];
    }

    /// <summary>
    /// Drops the home slot from a mission downloaded from an ArduPilot vehicle.
    /// </summary>
    /// <param name="items"> The downloaded mission, item 0 being home. </param>
    /// <returns> The items after home, renumbered from 0. An empty mission stays empty. </returns>
    public static IReadOnlyList<MissionItem> WithoutHome(IReadOnlyList<MissionItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return [.. items.Skip(1).Select((item, i) => item with { Seq = (ushort)i })];
    }

    /// <summary>Gets the home position item of a downloaded mission, or null for an empty one.</summary>
    /// <param name="items"> The downloaded mission. </param>
    /// <returns> Item 0, or null. </returns>
    public static MissionItem? HomeOf(IReadOnlyList<MissionItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return items.Count > 0 ? items[0] : null;
    }
}
