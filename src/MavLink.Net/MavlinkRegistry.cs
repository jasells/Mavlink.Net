using System.Collections.Immutable;
using System.Reflection;

namespace MavLink.Net;

/// <summary>
/// Wire metadata for a single MAVLink message id.
/// </summary>
public interface IMavlinkMessageInfo
{
    /// <summary>Gets the message id.</summary>
    uint MsgId { get; }

    /// <summary>Gets the message name, e.g. ATTITUDE.</summary>
    string Name { get; }

    /// <summary>Gets the CRC_EXTRA seed the checksum is finished with.</summary>
    byte CrcExtra { get; }

    /// <summary>Gets the full, untruncated payload length in bytes, extensions included.</summary>
    int PayloadLength { get; }

    /// <summary>Gets the payload length without extension fields; 0 when not known.</summary>
    int MinPayloadLength { get; }

    /// <summary>Gets the generated Pack=1 struct describing the payload.</summary>
    Type PayloadType { get; }

    /// <summary>Gets the dialect that defines the message; null when registered on its own.</summary>
    string? Dialect { get; }
}

/// <summary>
/// Wire metadata for a single MAVLink message id.
/// </summary>
/// <param name="MsgId"> The message id. </param>
/// <param name="Name"> The message name, e.g. ATTITUDE. </param>
/// <param name="CrcExtra"> The CRC_EXTRA seed the checksum is finished with. </param>
/// <param name="PayloadLength"> The full, untruncated payload length in bytes. </param>
/// <param name="PayloadType"> The generated Pack=1 struct describing the payload. </param>
public readonly record struct MavlinkMessageInfo(uint MsgId,
                                                 string Name,
                                                 byte CrcExtra,
                                                 int PayloadLength,
                                                 Type PayloadType) : IMavlinkMessageInfo
{
    /// <inheritdoc/>
    public int MinPayloadLength { get; init; }

    /// <inheritdoc/>
    public string? Dialect { get; init; }

    /// <summary>
    /// Builds the metadata of a self-describing generated struct.
    /// </summary>
    /// <typeparam name="T"> The generated payload struct. </typeparam>
    /// <param name="dialect"> The dialect to record; null to leave it unset. </param>
    /// <returns> The metadata. </returns>
    public static MavlinkMessageInfo Of<T>(string? dialect = null)
        where T : struct, IMavlinkMessage<T>
        => new(T.MsgId, T.Name, T.CrcExtra, T.PayloadLength, typeof(T))
        {
            MinPayloadLength = T.MinPayloadLength,
            Dialect = dialect,
        };

    /// <summary>
    /// Whether two entries describe the same wire format and payload type. <see cref="Dialect"/> is
    /// ignored, so a message reachable through two dialects' tables is not a conflict.
    /// </summary>
    /// <param name="other"> The other entry. </param>
    /// <returns> True when they are interchangeable. </returns>
    public bool IsSameMessageAs(in MavlinkMessageInfo other)
        => MsgId == other.MsgId
           && Name == other.Name
           && CrcExtra == other.CrcExtra
           && PayloadLength == other.PayloadLength
           && MinPayloadLength == other.MinPayloadLength
           && PayloadType == other.PayloadType;
}

/// <summary>
/// The process-wide message and command registry the frame reader, writer and listener use.
/// </summary>
/// <remarks>
/// <para>
/// A static facade over <see cref="Default"/>. Built-in dialects are registered when the type
/// initializes; generated dialect assemblies register themselves from a module initializer, and
/// anything else can call <see cref="Register(IMavlinkDialect, MavlinkConflictPolicy)"/> at any time.
/// </para>
/// <para>
/// Lookups are lock-free reads of an immutable snapshot, so the <see cref="MavlinkFrameReader"/> hot
/// path costs what it did when the table was frozen at type-init. See <see cref="MavlinkMessageTable"/>.
/// </para>
/// </remarks>
public static class MavlinkRegistry
{
    /// <summary>Gets the table behind this facade.</summary>
    public static MavlinkMessageTable Default { get; } = CreateDefault();

    /// <summary>Gets the number of registered message ids.</summary>
    public static int Count => Default.Count;

    /// <summary>Gets the registered dialects, in registration order.</summary>
    public static IReadOnlyList<IMavlinkDialect> Dialects => Default.Dialects;

    /// <summary>
    /// Looks up the wire metadata for a message id.
    /// </summary>
    /// <param name="msgId"> The message id from the frame header. </param>
    /// <param name="info"> The matching metadata, when known. </param>
    /// <returns> True when the id is registered. </returns>
    public static bool TryGet(uint msgId, out MavlinkMessageInfo info) => Default.TryGet(msgId, out info);

    /// <summary>
    /// Looks up the message id that carries a given payload struct.
    /// </summary>
    /// <param name="payloadType"> The generated Pack=1 struct, e.g. <c>MAVLink.mavlink_attitude_t</c>. </param>
    /// <param name="msgId"> The matching message id, when the type is registered. </param>
    /// <returns> True when the type is the registered payload of some message id. </returns>
    public static bool TryGetId(Type payloadType, out uint msgId) => Default.TryGetId(payloadType, out msgId);

    /// <summary>Looks up a command by its MAV_CMD value.</summary>
    /// <param name="commandId"> The command id. </param>
    /// <param name="command"> The matching command, when registered. </param>
    /// <returns> True when the command is registered. </returns>
    public static bool TryGetCommand(ushort commandId, out MavlinkCommandInfo command)
        => Default.TryGetCommand(commandId, out command);

    /// <inheritdoc cref="MavlinkMessageTable.Register(IMavlinkDialect, MavlinkConflictPolicy)"/>
    public static bool Register(IMavlinkDialect dialect, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        => Default.Register(dialect, policy);

    /// <inheritdoc cref="MavlinkMessageTable.Register(MavlinkMessageInfo, MavlinkConflictPolicy)"/>
    public static bool Register(MavlinkMessageInfo message, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        => Default.Register(message, policy);

    /// <inheritdoc cref="MavlinkMessageTable.Register{T}(MavlinkConflictPolicy)"/>
    public static bool Register<T>(MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        where T : struct, IMavlinkMessage<T>
        => Default.Register<T>(policy);

    /// <inheritdoc cref="MavlinkMessageTable.Register(MavlinkCommandInfo, MavlinkConflictPolicy)"/>
    public static bool Register(MavlinkCommandInfo command, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        => Default.Register(command, policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterFromAssembly(Assembly, MavlinkConflictPolicy)"/>
    public static int RegisterFromAssembly(Assembly assembly, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        => Default.RegisterFromAssembly(assembly, policy);

    private static MavlinkMessageTable CreateDefault()
    {
        var table = new MavlinkMessageTable();

        // Phase 0 bridge: the legacy single-file generation flattens common + its includes into one
        // table. Replaced by the split-layout Minimal/Common dialects once the generator emits them.
        table.Register(LegacyGeneratedDialect.Common, MavlinkConflictPolicy.KeepExisting);

        return table;
    }
}

/// <summary>
/// A message and command table that can grow at run time.
/// </summary>
/// <remarks>
/// <para>
/// Copy-on-write: readers take a <see langword="volatile"/> reference to an immutable snapshot of
/// frozen dictionaries and never lock. Writers serialize on a lock, validate the whole registration,
/// then build and publish a new snapshot -- so a registration that throws leaves nothing behind, and
/// a reader never sees half of one.
/// </para>
/// <para>
/// <see cref="MavlinkRegistry"/> wraps one instance for the process. Tests create their own.
/// </para>
/// </remarks>
public sealed class MavlinkMessageTable
{
    private readonly object _gate = new();
    private volatile Snapshot _snapshot = Snapshot.Empty;

    /// <summary>Gets the number of registered message ids.</summary>
    public int Count => _snapshot.ById.Count;

    /// <summary>Gets the registered dialects, in registration order.</summary>
    public IReadOnlyList<IMavlinkDialect> Dialects => _snapshot.Dialects;

    /// <summary>Gets the registered messages.</summary>
    public IEnumerable<MavlinkMessageInfo> Messages => _snapshot.ById.Values;

    /// <summary>Gets the registered commands.</summary>
    public IEnumerable<MavlinkCommandInfo> Commands => _snapshot.Commands.Values;

    /// <summary>
    /// Gets a number that changes whenever a registration changes the table. Identical
    /// re-registrations leave it alone.
    /// </summary>
    public int Version => _snapshot.Version;

    /// <summary>Looks up the wire metadata for a message id.</summary>
    /// <param name="msgId"> The message id from the frame header. </param>
    /// <param name="info"> The matching metadata, when known. </param>
    /// <returns> True when the id is registered. </returns>
    public bool TryGet(uint msgId, out MavlinkMessageInfo info) => _snapshot.ById.TryGetValue(msgId, out info);

    /// <summary>Looks up the message id that carries a given payload struct.</summary>
    /// <param name="payloadType"> The generated payload struct. </param>
    /// <param name="msgId"> The matching message id, when registered. </param>
    /// <returns> True when the type is the registered payload of some message id. </returns>
    public bool TryGetId(Type payloadType, out uint msgId) => _snapshot.IdByType.TryGetValue(payloadType, out msgId);

    /// <summary>Looks up a command by its MAV_CMD value.</summary>
    /// <param name="commandId"> The command id. </param>
    /// <param name="command"> The matching command, when registered. </param>
    /// <returns> True when the command is registered. </returns>
    public bool TryGetCommand(ushort commandId, out MavlinkCommandInfo command)
        => _snapshot.Commands.TryGetValue(commandId, out command);

    /// <summary>
    /// Registers every message and command a dialect defines, all or nothing.
    /// </summary>
    /// <param name="dialect"> The dialect. </param>
    /// <param name="policy"> What to do when an id is already registered differently. </param>
    /// <returns> True when the table changed; false when everything was already registered. </returns>
    /// <exception cref="MavlinkRegistrationException">
    /// <paramref name="policy"/> is <see cref="MavlinkConflictPolicy.Throw"/> and an entry conflicts.
    /// Nothing is registered.
    /// </exception>
    public bool Register(IMavlinkDialect dialect, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        return Apply(dialect, dialect.Messages, dialect.Commands, policy);
    }

    /// <summary>
    /// Registers a single message.
    /// </summary>
    /// <param name="message"> The message metadata. </param>
    /// <param name="policy"> What to do when the id is already registered differently. </param>
    /// <returns> True when the table changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> The id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public bool Register(MavlinkMessageInfo message, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        => Apply(null, [message], [], policy);

    /// <summary>
    /// Registers a self-describing generated struct.
    /// </summary>
    /// <typeparam name="T"> The generated payload struct. </typeparam>
    /// <param name="policy"> What to do when the id is already registered differently. </param>
    /// <returns> True when the table changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> The id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public bool Register<T>(MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        where T : struct, IMavlinkMessage<T>
        => Register(MavlinkMessageInfo.Of<T>(), policy);

    /// <summary>
    /// Registers a single command.
    /// </summary>
    /// <param name="command"> The command. </param>
    /// <param name="policy"> What to do when the id is already registered differently. </param>
    /// <returns> True when the table changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> The id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public bool Register(MavlinkCommandInfo command, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
        => Apply(null, [], [command], policy);

    /// <summary>
    /// Registers every dialect an assembly declares with <see cref="MavlinkDialectAttribute"/>.
    /// </summary>
    /// <param name="assembly"> The assembly to scan. </param>
    /// <param name="policy"> What to do when an id is already registered differently. </param>
    /// <returns> The number of dialects found. </returns>
    /// <exception cref="ArgumentException"> A declared type cannot supply an <see cref="IMavlinkDialect"/>. </exception>
    /// <exception cref="MavlinkRegistrationException"> An entry conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public int RegisterFromAssembly(Assembly assembly, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Throw)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var attributes = assembly.GetCustomAttributes<MavlinkDialectAttribute>().ToList();

        foreach (var attribute in attributes)
        {
            Register(ResolveDialect(attribute.DialectType), policy);
        }

        return attributes.Count;
    }

    private static IMavlinkDialect ResolveDialect(Type type)
    {
        var instance = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);

        if (instance is IMavlinkDialect fromProperty)
        {
            return fromProperty;
        }

        if (typeof(IMavlinkDialect).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) is not null)
        {
            return (IMavlinkDialect)Activator.CreateInstance(type)!;
        }

        throw new ArgumentException(
            $"{type.FullName} has no public static IMavlinkDialect Instance and is not a constructible IMavlinkDialect.",
            nameof(type));
    }

    private bool Apply(IMavlinkDialect? dialect,
                       IReadOnlyList<MavlinkMessageInfo> messages,
                       IReadOnlyList<MavlinkCommandInfo> commands,
                       MavlinkConflictPolicy policy)
    {
        lock (_gate)
        {
            var current = _snapshot;

            // Validate everything before changing anything, so a Throw leaves the table untouched.
            var messageChanges = new List<MavlinkMessageInfo>();
            var seenIds = new Dictionary<uint, MavlinkMessageInfo>();

            foreach (var message in messages)
            {
                ArgumentNullException.ThrowIfNull(message.PayloadType, nameof(MavlinkMessageInfo.PayloadType));
                ArgumentNullException.ThrowIfNull(message.Name, nameof(MavlinkMessageInfo.Name));

                // Within one registration, a duplicate id is only acceptable if it is the same message.
                if (seenIds.TryGetValue(message.MsgId, out var earlier))
                {
                    if (!earlier.IsSameMessageAs(message))
                    {
                        throw new MavlinkRegistrationException(
                            $"Message id {message.MsgId} appears twice in one registration: {Describe(earlier)} and {Describe(message)}.");
                    }

                    continue;
                }

                seenIds.Add(message.MsgId, message);

                if (current.ById.TryGetValue(message.MsgId, out var existing))
                {
                    if (existing.IsSameMessageAs(message))
                    {
                        continue;
                    }

                    switch (policy)
                    {
                        case MavlinkConflictPolicy.KeepExisting:
                            continue;
                        case MavlinkConflictPolicy.Replace:
                            break;
                        default:
                            throw new MavlinkRegistrationException(
                                $"Message id {message.MsgId} is already registered as {Describe(existing)}; cannot register {Describe(message)}.");
                    }
                }

                messageChanges.Add(message);
            }

            var commandChanges = new List<MavlinkCommandInfo>();

            foreach (var command in commands)
            {
                ArgumentNullException.ThrowIfNull(command.Name, nameof(MavlinkCommandInfo.Name));

                if (current.Commands.TryGetValue(command.Id, out var existing))
                {
                    // Description is documentation, not identity.
                    if (existing.Name == command.Name)
                    {
                        continue;
                    }

                    switch (policy)
                    {
                        case MavlinkConflictPolicy.KeepExisting:
                            continue;
                        case MavlinkConflictPolicy.Replace:
                            break;
                        default:
                            throw new MavlinkRegistrationException(
                                $"Command {command.Id} is already registered as {existing.Name} ({existing.Dialect}); cannot register {command.Name} ({command.Dialect}).");
                    }
                }

                commandChanges.Add(command);
            }

            bool newDialect = dialect is not null && !current.Dialects.Any(d => ReferenceEquals(d, dialect) || d.Name == dialect.Name);

            if (messageChanges.Count == 0 && commandChanges.Count == 0 && !newDialect)
            {
                return false;
            }

            var byId = new Dictionary<uint, MavlinkMessageInfo>(current.ById);
            var idByType = new Dictionary<Type, uint>(current.IdByType);

            foreach (var message in messageChanges)
            {
                if (byId.TryGetValue(message.MsgId, out var replaced) && idByType.TryGetValue(replaced.PayloadType, out uint mapped) && mapped == message.MsgId)
                {
                    // The replaced struct no longer describes the canonical payload for this id.
                    idByType.Remove(replaced.PayloadType);
                }

                byId[message.MsgId] = message;
                idByType[message.PayloadType] = message.MsgId;
            }

            var byCommand = new Dictionary<ushort, MavlinkCommandInfo>(current.Commands);

            foreach (var command in commandChanges)
            {
                byCommand[command.Id] = command;
            }

            _snapshot = new Snapshot(
                byId.ToFrozenDictionary(),
                idByType.ToFrozenDictionary(),
                byCommand.ToFrozenDictionary(),
                newDialect ? current.Dialects.Add(dialect!) : current.Dialects,
                current.Version + 1);

            return true;
        }
    }

    private static string Describe(in MavlinkMessageInfo info)
        => $"{info.Name} ({info.PayloadType.FullName}, CRC_EXTRA {info.CrcExtra}, {info.PayloadLength} bytes{(info.Dialect is null ? "" : ", " + info.Dialect)})";

    private sealed record Snapshot(FrozenDictionary<uint, MavlinkMessageInfo> ById,
                                   FrozenDictionary<Type, uint> IdByType,
                                   FrozenDictionary<ushort, MavlinkCommandInfo> Commands,
                                   ImmutableArray<IMavlinkDialect> Dialects,
                                   int Version)
    {
        public static readonly Snapshot Empty = new(
            FrozenDictionary<uint, MavlinkMessageInfo>.Empty,
            FrozenDictionary<Type, uint>.Empty,
            FrozenDictionary<ushort, MavlinkCommandInfo>.Empty,
            [],
            0);
    }
}
