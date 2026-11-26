namespace MavLink.Net;

/// <summary>
/// A generated MAVLink payload struct that describes its own wire metadata.
/// </summary>
/// <remarks>
/// <para>
/// Split-layout generated code implements this on every message struct. Code that knows <typeparamref name="TSelf"/>
/// reads the id and CRC_EXTRA straight from the type, so it needs no registry lookup and works before
/// the dialect is registered. Receiving still needs registration: the frame reader only has an id to
/// go on.
/// </para>
/// <para>
/// Static abstract members need .NET 7 or later, which is one reason the libraries target net8.0.
/// </para>
/// </remarks>
/// <typeparam name="TSelf"> The implementing struct. </typeparam>
public interface IMavlinkMessage<TSelf>
    where TSelf : struct, IMavlinkMessage<TSelf>
{
    /// <summary>Gets the message id.</summary>
    static abstract uint MsgId { get; }

    /// <summary>Gets the CRC_EXTRA seed the frame checksum is finished with.</summary>
    static abstract byte CrcExtra { get; }

    /// <summary>Gets the full payload length in bytes, extensions included.</summary>
    static abstract int PayloadLength { get; }

    /// <summary>Gets the payload length without extension fields (the MAVLink 1 length).</summary>
    static abstract int MinPayloadLength { get; }

    /// <summary>Gets the message name, e.g. <c>HEARTBEAT</c>.</summary>
    static abstract string Name { get; }
}

/// <summary>
/// A set of MAVLink messages and commands that can be registered at run time.
/// </summary>
/// <remarks>
/// Each generated dialect (one per XML file in split layout) exposes one of these as a static
/// <c>Instance</c>. An extending dialect lists only what its own XML file adds; its includes are
/// registered as their own dialects.
/// </remarks>
public interface IMavlinkDialect
{
    /// <summary>Gets the dialect name, normally the XML file's base name, e.g. <c>common</c>.</summary>
    string Name { get; }

    /// <summary>Gets the namespace the dialect's generated types live in.</summary>
    string Namespace { get; }

    /// <summary>Gets the messages this dialect defines.</summary>
    IReadOnlyList<MavlinkMessageInfo> Messages { get; }

    /// <summary>Gets the MAV_CMD-style commands this dialect defines.</summary>
    IReadOnlyList<MavlinkCommandInfo> Commands { get; }
}

/// <summary>
/// A command id, for naming commands in logs and acknowledgements.
/// </summary>
/// <param name="Id"> The MAV_CMD value. </param>
/// <param name="Name"> The command name, e.g. <c>NAV_WAYPOINT</c> or <c>WAYPOINT</c>. </param>
/// <param name="Dialect"> The dialect that defines it. </param>
/// <param name="Description"> A one-line description, when the XML has one. </param>
public readonly record struct MavlinkCommandInfo(ushort Id, string Name, string Dialect, string? Description = null);

/// <summary>
/// What a registration does when an id is already registered with different metadata.
/// </summary>
/// <remarks>
/// <para>
/// Registering metadata identical to what is already there is always a no-op, whatever the policy.
/// </para>
/// <para>
/// The default is <see cref="Replace"/>: registration order is call order, and the last registration
/// wins. Conflicts are not expected -- message and command ids are meant to be unique across dialects --
/// so each one is reported in the returned <see cref="MavlinkRegistrationResult"/> and traced as a warning.
/// </para>
/// </remarks>
public enum MavlinkConflictPolicy
{
    /// <summary>Replace the existing entry with the new one, and report the conflict.</summary>
    Replace,

    /// <summary>Keep the existing entry, ignore the new one, and report the conflict.</summary>
    KeepExisting,

    /// <summary>Throw <see cref="MavlinkRegistrationException"/> and change nothing.</summary>
    Throw,
}

/// <summary>Whether a registration conflict was about a message or a command.</summary>
public enum MavlinkRegistrationKind
{
    /// <summary>A message id.</summary>
    Message,

    /// <summary>A MAV_CMD value.</summary>
    Command,
}

/// <summary>How a registration conflict was resolved.</summary>
public enum MavlinkConflictOutcome
{
    /// <summary>The new entry replaced the existing one.</summary>
    Replaced,

    /// <summary>The existing entry was kept and the new one ignored.</summary>
    KeptExisting,
}

/// <summary>
/// An id that was already registered with different metadata.
/// </summary>
/// <param name="Kind"> Message or command. </param>
/// <param name="Id"> The message id or MAV_CMD value. </param>
/// <param name="Existing"> A description of the entry that was registered. </param>
/// <param name="Incoming"> A description of the entry being registered. </param>
/// <param name="Outcome"> Which of the two is registered now. </param>
public sealed record MavlinkRegistrationConflict(MavlinkRegistrationKind Kind,
                                                 uint Id,
                                                 string Existing,
                                                 string Incoming,
                                                 MavlinkConflictOutcome Outcome)
{
    /// <inheritdoc/>
    public override string ToString()
        => $"{Kind} {Id}: {(Outcome == MavlinkConflictOutcome.Replaced ? $"{Incoming} replaced {Existing}" : $"kept {Existing}, ignored {Incoming}")}";
}

/// <summary>
/// What a registration changed.
/// </summary>
/// <remarks>
/// Conflicts are warnings: under <see cref="MavlinkConflictPolicy.Replace"/> and
/// <see cref="MavlinkConflictPolicy.KeepExisting"/> they are resolved and listed here. Prefer a
/// dialect-specific message or command id over overriding one; replacing a message another peer still
/// uses makes its frames fail with a checksum mismatch.
/// </remarks>
/// <param name="Added"> Entries (messages plus commands) that were new or replaced an existing one. </param>
/// <param name="Unchanged"> Entries that were already registered identically. </param>
/// <param name="Conflicts"> Ids that were registered differently, and how each was resolved. </param>
public sealed record MavlinkRegistrationResult(int Added, int Unchanged, IReadOnlyList<MavlinkRegistrationConflict> Conflicts)
{
    /// <summary>
    /// Gets how many messages were wire-identical to a registered one but a different C# struct (e.g. the
    /// same dialect generated into two assemblies). Not a conflict: the registered entry stays, and the
    /// new struct also maps to its id, so both work.
    /// </summary>
    public int Aliased { get; init; }

    /// <summary>Gets whether any id was already registered differently.</summary>
    public bool HasConflicts => Conflicts.Count > 0;
}

/// <summary>
/// A registration conflicted with an existing entry under <see cref="MavlinkConflictPolicy.Throw"/>.
/// Nothing from the failed registration was applied.
/// </summary>
public sealed class MavlinkRegistrationException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="MavlinkRegistrationException"/> class.</summary>
    /// <param name="message"> What conflicted with what. </param>
    public MavlinkRegistrationException(string message)
        : base(message)
    {
    }
}
