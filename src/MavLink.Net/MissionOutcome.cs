using static MAVLink;

namespace MavLink.Net;

public interface IMissionOutcome
{
    bool Accepted { get; }
    bool AllItemsRequested { get; }
    int Count { get; init; }
    TimeSpan Elapsed { get; init; }
    IReadOnlyList<int> RequestedSeqs { get; init; }
    int Resends { get; init; }
    MAV_MISSION_RESULT? Result { get; init; }
    int Sends { get; init; }

    void Deconstruct(out int Count, out MAV_MISSION_RESULT? Result, out IReadOnlyList<int> RequestedSeqs, out int Sends, out int Resends, out TimeSpan Elapsed);
    bool Equals(MissionOutcome other);
    bool Equals(object obj);
    int GetHashCode();
    string ToString();
}

/// <summary>
/// How a mission upload ended, and what it cost.
/// </summary>
/// <remarks>
/// The upload counterpart of <see cref="CommandOutcome"/>: returned, not thrown, so "the vehicle
/// refused it" and "we never heard back" stay distinguishable and the cost stays attached to the call.
/// </remarks>
/// <param name="Count"> How many items were offered in MISSION_COUNT. </param>
/// <param name="Result">
/// The MISSION_ACK result, or null if the handshake went silent for every attempt. Null is not
/// <see cref="MAV_MISSION_RESULT.MAV_MISSION_ERROR"/>: it means no answer, not a refusal.
/// </param>
/// <param name="RequestedSeqs">
/// Every seq the vehicle asked for, in order, repeats included. A vehicle re-requests an item whose
/// MISSION_ITEM_INT it did not receive, so a repeat is normal on a lossy link.
/// </param>
/// <param name="Sends"> Total frames sent: MISSION_COUNT plus every MISSION_ITEM_INT, resends included. </param>
/// <param name="Resends"> How many of <see cref="Sends"/> were repeats after a silent wait. </param>
/// <param name="Elapsed"> Wall-clock time for the whole handshake. </param>
public readonly record struct MissionOutcome(int Count,
                                             MAV_MISSION_RESULT? Result,
                                             IReadOnlyList<int> RequestedSeqs,
                                             int Sends,
                                             int Resends,
                                             TimeSpan Elapsed) : IMissionOutcome
{
    /// <summary>Gets whether the vehicle answered with MAV_MISSION_ACCEPTED.</summary>
    public bool Accepted => Result == MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED;

    /// <summary>Gets whether every seq from 0 to <see cref="Count"/> - 1 was requested at least once.</summary>
    public bool AllItemsRequested
        => Enumerable.Range(0, Count).Except(RequestedSeqs).Any() == false;

    /// <inheritdoc/>
    public override string ToString()
        => $"MISSION upload of {Count} item{(Count == 1 ? string.Empty : "s")}: "
           + $"{(Result?.ToString() ?? "(no ack)")} in {Elapsed.TotalSeconds:0.00}s, "
           + $"{Sends} sent ({Resends} resent), requested [{string.Join(",", RequestedSeqs)}]";
}
