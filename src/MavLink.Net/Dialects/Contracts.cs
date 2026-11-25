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
/// Registering metadata identical to what is already there is always a no-op, whatever the policy, so
/// module initializers and explicit calls can overlap safely.
/// </remarks>
public enum MavlinkConflictPolicy
{
    /// <summary>Throw <see cref="MavlinkRegistrationException"/> and change nothing.</summary>
    Throw,

    /// <summary>Keep the existing entry and ignore the new one.</summary>
    KeepExisting,

    /// <summary>Replace the existing entry with the new one.</summary>
    Replace,
}

/// <summary>
/// Declares a dialect an assembly provides, for <see cref="MavlinkRegistry.RegisterFromAssembly"/>.
/// </summary>
/// <remarks>
/// The type must expose a public static <c>Instance</c> property of type <see cref="IMavlinkDialect"/>,
/// or implement <see cref="IMavlinkDialect"/> with a public parameterless constructor.
/// </remarks>
/// <param name="dialectType"> The dialect type. </param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class MavlinkDialectAttribute(Type dialectType) : Attribute
{
    /// <summary>Gets the dialect type.</summary>
    public Type DialectType { get; } = dialectType;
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
