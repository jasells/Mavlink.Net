namespace MavLink.Net;

/// <summary>
/// What a command cost, and what the vehicle answered.
/// </summary>
/// <example>
/// public members CommandOutcome
/// bool Acknowledged { get; }
///
/// int Attempts { get; init; }
///
/// MAV_CMD Command { get; init; }
///
/// TimeSpan Elapsed { get; init; }
///
/// int LostAcks { get; }
///
/// MAV_RESULT? Result { get; init; }
///
/// void Deconstruct(out MAV_CMD Command, out MAV_RESULT? Result, out int Attempts, out TimeSpan Elapsed);
/// 
/// bool Equals(CommandOutcome other);
/// 
/// bool Equals(object obj);
/// 
/// int GetHashCode();
/// 
/// string ToString();
/// </example>
/// <remarks>
/// <para>
/// Returned rather than published on a diagnostic stream so the cost stays attached to the call that
/// paid it. A subscriber would have to correlate an attempt back to a command, and two calls sending
/// the same <c>MAV_CMD</c> -- which <c>CommandSurfaceCheck</c> does twice per case -- give it nothing
/// to correlate on.
/// </para>
/// <para>
/// An aggregate, not a per-attempt log. Every caller here wants "did this cost extra, and how much",
/// and recording each attempt separately would hand the caller a collection to own for a question
/// nobody is asking.
/// </para>
/// <para>
/// <see cref="Attempts"/> above one is normal rather than a defect, and is the reason this type
/// exists: see the <see cref="MavCommander"/> remarks for the measured COMMAND_ACK loss rate against
/// PX4 SITL. Without this, a command that cost four retries and one that landed first time are
/// indistinguishable to the caller, and the difference shows up only as unexplained wall-clock time.
/// </para>
/// </remarks>
/// <param name="Command"> The command that was sent. </param>
/// <param name="Result">
/// The result the vehicle reported, or null if no acknowledgement arrived within any attempt. Null
/// is distinct from <see cref="MAV_RESULT.FAILED"/> on purpose: "we never heard back" and
/// "the vehicle refused" are different problems and want different follow-up.
/// </param>
/// <param name="Attempts"> How many times the command was actually transmitted. One or more. </param>
/// <param name="Elapsed"> Total time across every attempt, not just the one that was answered. </param>
public readonly record struct CommandOutcome(MAV_CMD Command,
                                             MAV_RESULT? Result,
                                             int Attempts,
                                             TimeSpan Elapsed) 
{
    /// <summary>
    /// Gets whether the vehicle answered at all, whatever it answered.
    /// </summary>
    /// <remarks>
    /// Says nothing about whether the command was accepted -- an ACCEPTED and a DENIED are both
    /// acknowledged. Check <see cref="Result"/> for that.
    /// </remarks>
    public bool Acknowledged => Result is not null;

    /// <summary>
    /// Gets how many transmissions went unanswered.
    /// </summary>
    /// <remarks>
    /// Every attempt but the last when one was finally answered, and every attempt when none was.
    /// The vehicle executes a command it does not acknowledge, so this counts lost acknowledgements
    /// rather than lost commands.
    /// </remarks>
    public int LostAcks => Acknowledged ? Attempts - 1 : Attempts;

    /// <summary>
    /// Gets the command's name: from the registry when registered (so commands from any registered
    /// dialect are named), else the common <see cref="MAV_CMD"/> member name, else the number.
    /// </summary>
    /// <remarks>
    /// <see cref="Command"/> is typed <see cref="MAV_CMD"/> because that is the wire field's type; a
    /// command from another dialect is carried as its numeric value, which has no common member name.
    /// </remarks>
    public string CommandName
        => MavlinkRegistry.TryGetCommand((ushort)Command, out var info) ? info.Name
           : Enum.IsDefined(Command) ? Command.ToString()
           : ((ushort)Command).ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override string ToString()
        => $"{CommandName} {(Result?.ToString() ?? "(no ack)")} in {Attempts} "
           + $"attempt{(Attempts == 1 ? string.Empty : "s")}, {Elapsed.TotalSeconds:0.00}s"
           + (LostAcks > 0 ? $" ({LostAcks} ack{(LostAcks == 1 ? string.Empty : "s")} lost)" : string.Empty);
}
