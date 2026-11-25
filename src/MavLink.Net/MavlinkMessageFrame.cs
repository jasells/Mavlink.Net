namespace MavLink.Net;

/// <summary>
/// Inline storage for a MAVLink payload, sized to the protocol maximum.
/// </summary>
/// <remarks>
/// Storing the payload inline is what makes <see cref="MavlinkMessageFrame"/> self-contained: it holds no
/// reference to the pooled receive buffer, so it is safe to replay, queue, or hand across threads.
/// </remarks>
[InlineArray(MavlinkMessageFrame.MaxPayloadLength)]
public struct MavlinkPayloadBuffer
{
    private byte _element0;
}

/// <summary>
/// A decoded MAVLink frame, carrying its payload by value.
/// </summary>
public struct MavlinkMessageFrame
{
    /// <summary>The largest payload MAVLink 2 permits.</summary>
    public const int MaxPayloadLength = 255;

    private MavlinkPayloadBuffer _payload;

    /// <summary>
    /// Initializes a new instance of the <see cref="MavlinkMessageFrame"/> struct, copying the payload
    /// out of the receive buffer and zero-extending it.
    /// </summary>
    /// <param name="msgId"> The message id. </param>
    /// <param name="systemId"> The sending system id. </param>
    /// <param name="componentId"> The sending component id. </param>
    /// <param name="sequence"> The frame sequence number. </param>
    /// <param name="payload"> The payload exactly as it appeared on the wire, possibly truncated. </param>
    /// <param name="source"> The address the datagram arrived from. </param>
    /// <param name="receivedUtc"> The time the datagram was read from the socket. </param>
    public MavlinkMessageFrame(uint msgId,
                               byte systemId,
                               byte componentId,
                               byte sequence,
                               ReadOnlySpan<byte> payload,
                               IPAddress? source,
                               DateTime receivedUtc)
    {
        if (payload.Length > MaxPayloadLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(payload), payload.Length, $"A MAVLink payload cannot exceed {MaxPayloadLength} bytes.");
        }

        MsgId = msgId;
        SystemId = systemId;
        ComponentId = componentId;
        Sequence = sequence;
        WirePayloadLength = (byte)payload.Length;
        Source = source;
        ReceivedUtc = receivedUtc;

        // Default-initialize first: MAVLink 2 drops trailing zero bytes, so a short payload has to be
        // zero-extended before it can be read as a fixed-size struct.
        _payload = default;
        Span<byte> destination = _payload;
        payload.CopyTo(destination);
    }

    /// <summary>Gets the message id.</summary>
    public uint MsgId { get; }

    /// <summary>Gets the sending system id.</summary>
    public byte SystemId { get; }

    /// <summary>Gets the sending component id.</summary>
    public byte ComponentId { get; }

    /// <summary>Gets the frame sequence number, useful for spotting dropped frames.</summary>
    public byte Sequence { get; }

    /// <summary>
    /// Gets the payload length as it appeared on the wire, before zero-extension.
    /// </summary>
    public byte WirePayloadLength { get; }

    /// <summary>Gets the address the datagram arrived from.</summary>
    public IPAddress? Source { get; }

    /// <summary>Gets the time the datagram was read from the socket.</summary>
    public DateTime ReceivedUtc { get; }

    /// <summary>
    /// Decodes the payload as one of the generated Pack=1 dialect structs.
    /// </summary>
    /// <typeparam name="T"> The generated payload struct, e.g. <c>MAVLink.mavlink_attitude_t</c>. </typeparam>
    /// <returns> The decoded payload. </returns>
    /// <remarks>
    /// <para>
    /// For the 144 dialect messages whose payload struct is unmanaged this is a reinterpret, not a
    /// copy-and-parse: they are laid out sequentially with Pack=1 in wire order, so the bytes map
    /// straight onto the fields.
    /// </para>
    /// <para>
    /// The other 102 carry fixed-size arrays -- <c>byte[]</c> with
    /// <c>[MarshalAs(ByValArray, SizeConst = n)]</c> -- which makes them managed types that cannot be
    /// blitted: reinterpreting wire bytes into a reference field would hand the GC a pointer chosen
    /// by whoever sent the datagram. Those go through <see cref="MavlinkUtil"/> instead, which
    /// marshals the arrays properly at the cost of an allocation.
    /// </para>
    /// <para>
    /// The branch is on <see cref="RuntimeHelpers.IsReferenceOrContainsReferences{T}"/>, a JIT
    /// intrinsic that folds to a constant per closed generic. The unused half is compiled away, so
    /// an unmanaged payload costs exactly what it did when this method was constrained to
    /// <c>unmanaged</c>.
    /// </para>
    /// </remarks>
    public readonly T Payload<T>()
        where T : struct
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            return MarshalPayload<T>();
        }

        if (Unsafe.SizeOf<T>() > MaxPayloadLength)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} is {Unsafe.SizeOf<T>()} bytes, larger than a MAVLink payload.", nameof(T));
        }

        return Unsafe.ReadUnaligned<T>(
            ref Unsafe.As<MavlinkPayloadBuffer, byte>(ref Unsafe.AsRef(in _payload)));
    }

    /// <summary>
    /// Decodes a payload struct that contains managed fields.
    /// </summary>
    /// <remarks>
    /// Defers to the generated <see cref="MavlinkUtil"/> rather than hand-rolling the marshalling:
    /// it is the same code the packet generator uses, so a message encoded by this library and one
    /// encoded upstream decode identically. The full-length buffer gives the MAVLink 2
    /// zero-extension for free, since anything the sender truncated stays zero.
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct. </typeparam>
    /// <returns> The decoded payload. </returns>
    private readonly T MarshalPayload<T>()
        where T : struct
    {
        int size = Marshal.SizeOf<T>();

        if (size > MaxPayloadLength)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} marshals to {size} bytes, larger than a MAVLink payload.", nameof(T));
        }

        byte[] buffer = new byte[MaxPayloadLength];
        CopyPayloadTo(buffer);

        // startoffset is explicitly 0: the default is 6, a MAVLink 1 header offset that does not
        // apply to a payload that has already been separated from its frame.
        return MavlinkUtil.ByteArrayToStructure<T>(buffer, 0);
    }

    /// <summary>
    /// Copies the wire payload bytes into the destination.
    /// </summary>
    /// <param name="destination"> The span to copy into. </param>
    public readonly void CopyPayloadTo(Span<byte> destination)
    {
        ReadOnlySpan<byte> source = _payload;
        source[..WirePayloadLength].CopyTo(destination);
    }

    /// <summary>
    /// Looks up the dialect metadata for this message.
    /// </summary>
    /// <param name="info"> The metadata, when the id is known. </param>
    /// <returns> True when the id belongs to the compiled dialect. </returns>
    public readonly bool TryGetInfo(out MavlinkMessageInfo info) => MavlinkRegistry.TryGet(MsgId, out info);

    /// <inheritdoc/>
    public override readonly string ToString()
    {
        string name = MavlinkRegistry.TryGet(MsgId, out var info) ? info.Name : "UNKNOWN";
        return $"{name}({MsgId}) sys={SystemId} comp={ComponentId} seq={Sequence} len={WirePayloadLength}";
    }
}
