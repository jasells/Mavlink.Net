using System.Collections.Immutable;
using MavLink.Net.Dialects.Common;
using MavLink.Net.Dialects.Minimal;
using MavLink.Net.Dialects.Standard;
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
        => IsSameWireDefinitionAs(other) && PayloadType == other.PayloadType;

    /// <summary>
    /// Whether two entries put identical frames on the wire: same id, name, CRC_EXTRA and lengths.
    /// <see cref="PayloadType"/> and <see cref="Dialect"/> are ignored.
    /// </summary>
    /// <remarks>
    /// CRC_EXTRA is computed from the message name and every field's type and name, so two entries
    /// that agree here decode each other's frames. Two generated copies of one message (say, the same
    /// dialect generated into two assemblies) are wire-identical but different C# types; the registry
    /// treats them as aliases rather than a conflict.
    /// </remarks>
    /// <param name="other"> The other entry. </param>
    /// <returns> True when frames of one are valid frames of the other. </returns>
    public bool IsSameWireDefinitionAs(in MavlinkMessageInfo other)
        => MsgId == other.MsgId
           && Name == other.Name
           && CrcExtra == other.CrcExtra
           && PayloadLength == other.PayloadLength
           && MinPayloadLength == other.MinPayloadLength;
}

/// <summary>
/// The process-wide message and command registry the frame reader, writer and listener use.
/// </summary>
/// <remarks>
/// <para>
/// A static facade over <see cref="Default"/>. The dialects built into core -- <c>minimal</c>,
/// <c>standard</c> and <c>common</c> -- are registered when the type initializes. Everything else is
/// registered explicitly, e.g. <c>MavlinkRegistry.RegisterDialect(DevelopmentDialect.Instance)</c> at
/// application startup; generated dialects never register themselves.
/// </para>
/// <para>
/// <b>Order is call order, and the last registration wins.</b> Message and command ids are meant to be
/// unique across dialects (upstream guarantees it for its own), so registering several dialects -- say
/// PX4's <c>development</c> and ArduPilot's <c>ardupilotmega</c> for a mixed fleet -- is a union. A
/// conflicting id is resolved by <see cref="MavlinkConflictPolicy"/> (default
/// <see cref="MavlinkConflictPolicy.Replace"/>), reported in the returned
/// <see cref="MavlinkRegistrationResult"/>, and traced as a warning. Overriding is supported but not
/// preferred: give a custom message or command its own id instead.
/// </para>
/// <para>
/// Lookups are lock-free reads of an immutable snapshot, so the <see cref="MavlinkFrameReader"/> hot
/// path costs what it did when the table was frozen at type-init. See <see cref="MavlinkMessageTable"/>.
/// </para>
/// </remarks>
public static class MavlinkRegistry
{
    /// <summary>Gets the table behind this facade.</summary>
    public static MavlinkMessageTable Default { get; } = MavlinkMessageTable.CreateWithBuiltIns();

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
    /// <param name="payloadType"> The generated payload struct, e.g. <c>mavlink_attitude_t</c>. </param>
    /// <param name="msgId"> The matching message id, when the type is registered. </param>
    /// <returns> True when the type is the registered payload of some message id. </returns>
    public static bool TryGetId(Type payloadType, out uint msgId) => Default.TryGetId(payloadType, out msgId);

    /// <summary>Looks up a command by its MAV_CMD value.</summary>
    /// <param name="commandId"> The command id. </param>
    /// <param name="command"> The matching command, when registered. </param>
    /// <returns> True when the command is registered. </returns>
    public static bool TryGetCommand(ushort commandId, out MavlinkCommandInfo command)
        => Default.TryGetCommand(commandId, out command);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterDialect(IMavlinkDialect, MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterDialect(IMavlinkDialect dialect, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Default.RegisterDialect(dialect, policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterDialect(IMavlinkDialect, Func{MavlinkMessageInfo, bool}, Func{MavlinkCommandInfo, bool}?, MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterDialect(IMavlinkDialect dialect,
                                                            Func<MavlinkMessageInfo, bool> includeMessage,
                                                            Func<MavlinkCommandInfo, bool>? includeCommand = null,
                                                            MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Default.RegisterDialect(dialect, includeMessage, includeCommand, policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterMessage{T}(MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterMessage<T>(MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        where T : struct, IMavlinkMessage<T>
        => Default.RegisterMessage<T>(policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterMessage(MavlinkMessageInfo, MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterMessage(MavlinkMessageInfo message, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Default.RegisterMessage(message, policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterMessages(IEnumerable{MavlinkMessageInfo}, MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterMessages(IEnumerable<MavlinkMessageInfo> messages, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Default.RegisterMessages(messages, policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterCommand(MavlinkCommandInfo, MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterCommand(MavlinkCommandInfo command, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Default.RegisterCommand(command, policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterCommand{TEnum}(TEnum, MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterCommand<TEnum>(TEnum command, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        where TEnum : struct, Enum
        => Default.RegisterCommand(command, policy);

    /// <inheritdoc cref="MavlinkMessageTable.RegisterCommands(IEnumerable{MavlinkCommandInfo}, MavlinkConflictPolicy)"/>
    public static MavlinkRegistrationResult RegisterCommands(IEnumerable<MavlinkCommandInfo> commands, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Default.RegisterCommands(commands, policy);
}

/// <summary>
/// A message and command table that can grow at run time.
/// </summary>
/// <remarks>
/// <para>
/// Copy-on-write: readers take a <see langword="volatile"/> reference to an immutable snapshot of
/// frozen dictionaries and never lock. Writers serialize on a lock, resolve the whole registration,
/// then build and publish a new snapshot -- so a registration that throws leaves nothing behind, and
/// a reader never sees half of one.
/// </para>
/// <para>
/// Every <c>Register*</c> method resolves conflicts by <see cref="MavlinkConflictPolicy"/> (default
/// <see cref="MavlinkConflictPolicy.Replace"/>: the last registration wins) and returns what changed.
/// See <see cref="MavlinkRegistry"/> for the ordering rules.
/// </para>
/// <para>
/// <see cref="MavlinkRegistry"/> wraps one instance for the process. Tests create their own.
/// </para>
/// </remarks>
public sealed class MavlinkMessageTable
{
    private static readonly IMavlinkDialect[] BuiltIns =
        [MinimalDialect.Instance, StandardDialect.Instance, CommonDialect.Instance];

    private readonly object _gate = new();
    private volatile Snapshot _snapshot = Snapshot.Empty;

    /// <summary>
    /// Creates a table holding the dialects built into core: <c>minimal</c>, <c>standard</c> and
    /// <c>common</c>, in include order.
    /// </summary>
    /// <returns> The table. </returns>
    public static MavlinkMessageTable CreateWithBuiltIns()
    {
        var table = new MavlinkMessageTable();

        foreach (var dialect in BuiltIns)
        {
            // Throw: the built-ins never conflict, and a generator regression should fail loudly.
            table.RegisterDialect(dialect, MavlinkConflictPolicy.Throw);
        }

        return table;
    }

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
    /// Registers every message and command a dialect defines, in one step, and lists the dialect in
    /// <see cref="Dialects"/>.
    /// </summary>
    /// <param name="dialect"> The dialect, e.g. <c>DevelopmentDialect.Instance</c>. </param>
    /// <param name="policy"> What to do when an id is already registered differently. </param>
    /// <returns> What changed, including any conflicts and how they were resolved. </returns>
    /// <exception cref="MavlinkRegistrationException">
    /// <paramref name="policy"/> is <see cref="MavlinkConflictPolicy.Throw"/> and an entry conflicts.
    /// Nothing is registered.
    /// </exception>
    public MavlinkRegistrationResult RegisterDialect(IMavlinkDialect dialect, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        return Apply(dialect, dialect.Messages, dialect.Commands, policy);
    }

    /// <summary>
    /// Registers the messages and commands of a dialect that pass the filters, in one step, and lists
    /// the dialect in <see cref="Dialects"/>.
    /// </summary>
    /// <remarks>
    /// For the rare case where a dialect you don't control reuses an id you need to keep, e.g.
    /// <c>RegisterDialect(VendorDialect.Instance, m => m.MsgId != 150)</c>. Ids are meant to be unique
    /// across dialects; prefer fixing the dialect.
    /// </remarks>
    /// <param name="dialect"> The dialect. </param>
    /// <param name="includeMessage"> Which messages to register. </param>
    /// <param name="includeCommand"> Which commands to register; null for all. </param>
    /// <param name="policy"> What to do when an id is already registered differently. </param>
    /// <returns> What changed, including any conflicts and how they were resolved. </returns>
    /// <exception cref="MavlinkRegistrationException">
    /// <paramref name="policy"/> is <see cref="MavlinkConflictPolicy.Throw"/> and an entry conflicts.
    /// Nothing is registered.
    /// </exception>
    public MavlinkRegistrationResult RegisterDialect(IMavlinkDialect dialect,
                                                     Func<MavlinkMessageInfo, bool> includeMessage,
                                                     Func<MavlinkCommandInfo, bool>? includeCommand = null,
                                                     MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(includeMessage);

        return Apply(dialect,
                     [.. dialect.Messages.Where(includeMessage)],
                     [.. includeCommand is null ? dialect.Commands : dialect.Commands.Where(includeCommand)],
                     policy);
    }

    /// <summary>Registers a self-describing generated message struct.</summary>
    /// <typeparam name="T"> The generated payload struct. </typeparam>
    /// <param name="policy"> What to do when the id is already registered differently. </param>
    /// <returns> What changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> The id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public MavlinkRegistrationResult RegisterMessage<T>(MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        where T : struct, IMavlinkMessage<T>
        => RegisterMessage(MavlinkMessageInfo.Of<T>(), policy);

    /// <summary>Registers a single message.</summary>
    /// <param name="message"> The message metadata. </param>
    /// <param name="policy"> What to do when the id is already registered differently. </param>
    /// <returns> What changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> The id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public MavlinkRegistrationResult RegisterMessage(MavlinkMessageInfo message, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Apply(null, [message], [], policy);

    /// <summary>Registers several messages in one step, e.g. a dialect's <see cref="IMavlinkDialect.Messages"/>.</summary>
    /// <param name="messages"> The message metadata. Within the batch, a later entry for the same id wins. </param>
    /// <param name="policy"> What to do when an id is already registered differently. </param>
    /// <returns> What changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> An id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>; nothing is registered. </exception>
    public MavlinkRegistrationResult RegisterMessages(IEnumerable<MavlinkMessageInfo> messages, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
    {
        ArgumentNullException.ThrowIfNull(messages);

        return Apply(null, [.. messages], [], policy);
    }

    /// <summary>Registers a single command.</summary>
    /// <param name="command"> The command. </param>
    /// <param name="policy"> What to do when the id is already registered differently. </param>
    /// <returns> What changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> The id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public MavlinkRegistrationResult RegisterCommand(MavlinkCommandInfo command, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        => Apply(null, [], [command], policy);

    /// <summary>
    /// Registers a command from a generated command enum value, e.g. <c>MAV_CMD.DO_SET_MODE</c>.
    /// </summary>
    /// <remarks>
    /// The id is the enum value and the name its member name. The dialect is the registered dialect
    /// whose namespace holds the enum, else the namespace's last segment in lower case; the description
    /// comes from <see cref="MavlinkDescriptionAttribute"/> when the member has one.
    /// </remarks>
    /// <typeparam name="TEnum"> The command enum. </typeparam>
    /// <param name="command"> The command. </param>
    /// <param name="policy"> What to do when the id is already registered differently. </param>
    /// <returns> What changed. </returns>
    /// <exception cref="ArgumentOutOfRangeException"> The value is not a named member, or does not fit a 16-bit MAV_CMD id. </exception>
    /// <exception cref="MavlinkRegistrationException"> The id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>. </exception>
    public MavlinkRegistrationResult RegisterCommand<TEnum>(TEnum command, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
        where TEnum : struct, Enum
    {
        string name = Enum.GetName(command)
                      ?? throw new ArgumentOutOfRangeException(nameof(command), command, $"Not a named {typeof(TEnum).Name} member.");

        // Via decimal so a negative value of a signed enum is rejected rather than wrapped.
        decimal raw = Convert.ToDecimal(command, CultureInfo.InvariantCulture);
        if (raw is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(command), command, "A MAV_CMD id is 16 bits.");
        }

        string? ns = typeof(TEnum).Namespace;
        string dialect = _snapshot.Dialects.FirstOrDefault(d => d.Namespace == ns)?.Name
                         ?? ns?[(ns.LastIndexOf('.') + 1)..].ToLowerInvariant()
                         ?? string.Empty;
        string? description = typeof(TEnum).GetField(name)?.GetCustomAttribute<MavlinkDescriptionAttribute>()?.Text;

        return RegisterCommand(new MavlinkCommandInfo((ushort)raw, name, dialect, description), policy);
    }

    /// <summary>Registers several commands in one step, e.g. a dialect's <see cref="IMavlinkDialect.Commands"/>.</summary>
    /// <param name="commands"> The commands. Within the batch, a later entry for the same id wins. </param>
    /// <param name="policy"> What to do when an id is already registered differently. </param>
    /// <returns> What changed. </returns>
    /// <exception cref="MavlinkRegistrationException"> An id conflicts under <see cref="MavlinkConflictPolicy.Throw"/>; nothing is registered. </exception>
    public MavlinkRegistrationResult RegisterCommands(IEnumerable<MavlinkCommandInfo> commands, MavlinkConflictPolicy policy = MavlinkConflictPolicy.Replace)
    {
        ArgumentNullException.ThrowIfNull(commands);

        return Apply(null, [], [.. commands], policy);
    }

    private MavlinkRegistrationResult Apply(IMavlinkDialect? dialect,
                                            IReadOnlyList<MavlinkMessageInfo> messages,
                                            IReadOnlyList<MavlinkCommandInfo> commands,
                                            MavlinkConflictPolicy policy)
    {
        lock (_gate)
        {
            var current = _snapshot;
            var conflicts = new List<MavlinkRegistrationConflict>();
            int unchanged = 0;

            // Resolve everything into working copies before publishing anything, so a Throw leaves the
            // table untouched. Entries apply in order, so within one batch the last entry for an id wins
            // as well.
            var byId = new Dictionary<uint, MavlinkMessageInfo>(current.ById);
            var idByType = new Dictionary<Type, uint>(current.IdByType);
            int messagesAdded = 0;
            int aliased = 0;

            foreach (var message in messages)
            {
                ArgumentNullException.ThrowIfNull(message.PayloadType, nameof(MavlinkMessageInfo.PayloadType));
                ArgumentNullException.ThrowIfNull(message.Name, nameof(MavlinkMessageInfo.Name));

                if (byId.TryGetValue(message.MsgId, out var existing))
                {
                    if (existing.IsSameMessageAs(message))
                    {
                        unchanged++;
                        continue;
                    }

                    // Same frames, different C# struct: not a conflict. The existing entry stays the
                    // id's canonical payload type, and the new type also maps to the id. Both decode
                    // the same bytes, so FilterByType/Payload/TryWrite work with either.
                    if (existing.IsSameWireDefinitionAs(message))
                    {
                        if (!idByType.TryGetValue(message.PayloadType, out uint mapped) || mapped != message.MsgId)
                        {
                            idByType[message.PayloadType] = message.MsgId;
                            aliased++;
                        }
                        else
                        {
                            unchanged++;
                        }

                        continue;
                    }

                    var conflict = Resolve(policy, MavlinkRegistrationKind.Message, message.MsgId, Describe(existing), Describe(message));
                    conflicts.Add(conflict);

                    if (conflict.Outcome == MavlinkConflictOutcome.KeptExisting)
                    {
                        continue;
                    }

                    // The replaced definition's struct and any aliases of it no longer describe this id.
                    foreach (var stale in idByType.Where(p => p.Value == message.MsgId).Select(p => p.Key).ToList())
                    {
                        idByType.Remove(stale);
                    }
                }

                byId[message.MsgId] = message;
                idByType[message.PayloadType] = message.MsgId;
                messagesAdded++;
            }

            var byCommand = new Dictionary<ushort, MavlinkCommandInfo>(current.Commands);
            int commandsAdded = 0;

            foreach (var command in commands)
            {
                ArgumentNullException.ThrowIfNull(command.Name, nameof(MavlinkCommandInfo.Name));

                if (byCommand.TryGetValue(command.Id, out var existing))
                {
                    // Description is documentation, not identity.
                    if (existing.Name == command.Name)
                    {
                        unchanged++;
                        continue;
                    }

                    var conflict = Resolve(policy, MavlinkRegistrationKind.Command, command.Id,
                                           $"{existing.Name} ({existing.Dialect})", $"{command.Name} ({command.Dialect})");
                    conflicts.Add(conflict);

                    if (conflict.Outcome == MavlinkConflictOutcome.KeptExisting)
                    {
                        continue;
                    }
                }

                byCommand[command.Id] = command;
                commandsAdded++;
            }

            foreach (var conflict in conflicts)
            {
                Trace.TraceWarning("MAVLink registration conflict{0}: {1}. Prefer an id unique across dialects.",
                                   dialect is null ? "" : $" ({dialect.Name})", conflict);
            }

            var result = new MavlinkRegistrationResult(messagesAdded + commandsAdded, unchanged, conflicts) { Aliased = aliased };
            bool newDialect = dialect is not null && !current.Dialects.Any(d => ReferenceEquals(d, dialect) || d.Name == dialect.Name);

            if (messagesAdded == 0 && commandsAdded == 0 && aliased == 0 && !newDialect)
            {
                return result;
            }

            _snapshot = new Snapshot(
                byId.ToFrozenDictionary(),
                idByType.ToFrozenDictionary(),
                byCommand.ToFrozenDictionary(),
                newDialect ? current.Dialects.Add(dialect!) : current.Dialects,
                current.Version + 1);

            return result;
        }
    }

    private static MavlinkRegistrationConflict Resolve(MavlinkConflictPolicy policy, MavlinkRegistrationKind kind, uint id, string existing, string incoming)
        => policy switch
        {
            MavlinkConflictPolicy.Replace => new(kind, id, existing, incoming, MavlinkConflictOutcome.Replaced),
            MavlinkConflictPolicy.KeepExisting => new(kind, id, existing, incoming, MavlinkConflictOutcome.KeptExisting),
            _ => throw new MavlinkRegistrationException($"{kind} {id} is already registered as {existing}; cannot register {incoming}."),
        };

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

