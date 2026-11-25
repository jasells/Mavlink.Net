namespace MavLink.Net;

/// <summary>
/// The message id and CRC_EXTRA of a payload struct, resolved per closed generic type.
/// </summary>
/// <remarks>
/// <para>
/// What the writer and the listener use to go from <typeparamref name="T"/> to wire metadata without a
/// dictionary lookup per message. Two sources, in order:
/// </para>
/// <list type="number">
/// <item><description>
/// <typeparamref name="T"/> implements <see cref="IMavlinkMessage{TSelf}"/>: the answer comes from the
/// type itself, once, and is final. No registration is needed.
/// </description></item>
/// <item><description>
/// Otherwise the registry is asked. A hit is cached; a miss is not, so a type used before its
/// dialect registers resolves as soon as it does. Caching a miss is the bug this replaces: the old
/// per-type caches were <c>static readonly</c>, computed once, and a dialect registered later stayed
/// unknown for the life of the process.
/// </description></item>
/// </list>
/// <para>
/// A cached registry hit assumes a payload struct keeps its id and CRC_EXTRA, which holds for
/// generated types. Replacing an id with a different struct does not affect the old struct's cache.
/// </para>
/// </remarks>
/// <typeparam name="T"> The payload struct. </typeparam>
internal static class MessageMetadata<T>
    where T : struct
{
    // Written before _resolved is published; read only after observing it set.
    private static uint _msgId;
    private static byte _crcExtra;
    private static volatile bool _resolved;

    static MessageMetadata()
    {
        // IMavlinkMessage<T> cannot even be named for an unconstrained T, so look for it by definition.
        bool selfDescribing = typeof(T).GetInterfaces().Any(
            i => i.IsGenericType
                 && i.GetGenericTypeDefinition() == typeof(IMavlinkMessage<>)
                 && i.GenericTypeArguments[0] == typeof(T));

        if (selfDescribing)
        {
            // T.MsgId needs the constraint, which an unconstrained T cannot satisfy statically. Close a
            // constrained reader over T once; after this the answer is plain static fields.
            var reader = typeof(SelfDescribedMetadata<>).MakeGenericType(typeof(T));
            _msgId = (uint)reader.GetProperty(nameof(SelfDescribedMetadata<Placeholder>.MsgId))!.GetValue(null)!;
            _crcExtra = (byte)reader.GetProperty(nameof(SelfDescribedMetadata<Placeholder>.CrcExtra))!.GetValue(null)!;
            _resolved = true;
        }
    }

    /// <summary>
    /// Gets the message id and CRC_EXTRA of <typeparamref name="T"/>.
    /// </summary>
    /// <param name="msgId"> The message id, when known. </param>
    /// <param name="crcExtra"> The CRC_EXTRA seed, when known. </param>
    /// <returns> True when <typeparamref name="T"/> is self-describing or registered. </returns>
    public static bool TryGet(out uint msgId, out byte crcExtra)
    {
        if (_resolved)
        {
            msgId = _msgId;
            crcExtra = _crcExtra;
            return true;
        }

        if (MavlinkRegistry.TryGetId(typeof(T), out msgId) && MavlinkRegistry.TryGet(msgId, out var info))
        {
            crcExtra = info.CrcExtra;

            _msgId = msgId;
            _crcExtra = crcExtra;
            _resolved = true;
            return true;
        }

        msgId = 0;
        crcExtra = 0;
        return false;
    }

    /// <summary>Gets the message id of <typeparamref name="T"/>.</summary>
    /// <param name="msgId"> The message id, when known. </param>
    /// <returns> True when <typeparamref name="T"/> is self-describing or registered. </returns>
    public static bool TryGetId(out uint msgId) => TryGet(out msgId, out _);

    // Only for nameof() above.
    private struct Placeholder : IMavlinkMessage<Placeholder>
    {
        public static uint MsgId => 0;

        public static byte CrcExtra => 0;

        public static int PayloadLength => 0;

        public static int MinPayloadLength => 0;

        public static string Name => string.Empty;
    }
}

/// <summary>
/// Reads a self-describing message's statics. Top level rather than nested in
/// <see cref="MessageMetadata{T}"/>, so its open definition has exactly one type parameter to close.
/// </summary>
/// <typeparam name="TMessage"> The self-describing payload struct. </typeparam>
internal static class SelfDescribedMetadata<TMessage>
    where TMessage : struct, IMavlinkMessage<TMessage>
{
    public static uint MsgId => TMessage.MsgId;

    public static byte CrcExtra => TMessage.CrcExtra;
}
