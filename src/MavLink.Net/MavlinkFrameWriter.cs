namespace MavLink.Net;

/// <summary>
/// A MAVLink 2 frame writer, the counterpart to <see cref="MavlinkFrameReader"/>.
/// </summary>
/// <remarks>
/// <para>
/// This exists rather than calling the generated <c>MavlinkParse.GenerateMAVLinkPacket20</c> because
/// that method takes its payload as <see cref="object"/> and routes through
/// <c>MavlinkUtil.StructureToByteArray</c>, which per message reflects over every field through a LINQ
/// chain, calls <c>Marshal.SizeOf</c>, and does an <c>AllocHGlobal</c>/<c>StructureToPtr</c>/<c>Copy</c>
/// round trip -- then copies the payload into the packet one byte at a time. The boxing is the smallest
/// part of that.
/// </para>
/// <para>
/// For the 144 messages whose payload struct is unmanaged, writing a frame is the exact reverse of
/// reading one and allocates nothing: those structs are Pack=1 in wire order, so the payload bytes
/// are a reinterpret of the struct, just as <see cref="MavlinkMessageFrame.Payload{T}"/> reinterprets
/// them on the way in.
/// </para>
/// <para>
/// The other 102 carry fixed-size arrays and so are managed types that cannot be blitted. They are
/// marshalled instead, which does allocate -- see <see cref="MarshalPayload{T}"/>. The choice is made
/// per closed generic type by a JIT intrinsic and costs nothing at runtime, so the fast path is
/// unaffected by the slow one existing.
/// </para>
/// <para>
/// Signing is not implemented. <see cref="MavlinkFrameReader"/> parses the signature block but does not
/// verify it, so there is nothing here to be symmetric with yet.
/// </para>
/// </remarks>
public static class MavlinkFrameWriter
{
    /// <summary>
    /// The largest frame this writer can produce, and so the smallest buffer that always suffices.
    /// </summary>
    public const int MaxFrameLength = Header2Length + MavlinkMessageFrame.MaxPayloadLength + ChecksumLength;

    private const int Header2Length = 10;
    private const int ChecksumLength = 2;

    /// <summary>
    /// Writes <paramref name="payload"/> into <paramref name="destination"/> as a MAVLink 2 frame.
    /// </summary>
    /// <typeparam name="T"> The generated Pack=1 payload struct, e.g. <c>MAVLink.mavlink_heartbeat_t</c>. </typeparam>
    /// <param name="payload"> The payload to send. </param>
    /// <param name="destination"> The buffer to write into; <see cref="MaxFrameLength"/> always fits. </param>
    /// <param name="systemId"> The sending system id. </param>
    /// <param name="componentId"> The sending component id. </param>
    /// <param name="sequence"> The frame sequence number. </param>
    /// <param name="written"> The number of bytes written, when this returns true. </param>
    /// <returns>
    /// True when the frame was written. False when <typeparamref name="T"/> is not a message in the
    /// compiled dialect, or <paramref name="destination"/> is too small to hold the frame.
    /// </returns>
    public static bool TryWrite<T>(in T payload,
                                   Span<byte> destination,
                                   byte systemId,
                                   byte componentId,
                                   byte sequence,
                                   out int written)
        where T : struct
    {
        written = 0;

        if (!MessageOf<T>.Known)
        {
            return false;
        }

        // The mirror of MavlinkMessageFrame.Payload<T>: unmanaged payloads are already their own wire
        // bytes and need no serialization, while the 102 messages carrying fixed-size arrays have to
        // be marshalled. The branch is a JIT intrinsic that folds per closed generic, so the
        // zero-allocation path is unchanged by the managed one existing.
        ReadOnlySpan<byte> bytes = RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            ? MarshalPayload(in payload)
            : MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in payload), 1));

        // MAVLink 2 drops trailing zero bytes. One byte is always kept, matching what the generated
        // MavlinkUtil.trim_payload does, so frames from this writer look like the generator's.
        int payloadLength = bytes.Length;
        while (payloadLength > 1 && bytes[payloadLength - 1] == 0)
        {
            payloadLength--;
        }

        int frameLength = Header2Length + payloadLength + ChecksumLength;

        if (destination.Length < frameLength)
        {
            return false;
        }

        uint msgId = MessageOf<T>.Id;

        destination[0] = MavlinkFrameReader.Stx2;
        destination[1] = (byte)payloadLength;
        destination[2] = 0; // incompat flags: unsigned, so nothing set
        destination[3] = 0; // compat flags
        destination[4] = sequence;
        destination[5] = systemId;
        destination[6] = componentId;
        destination[7] = (byte)msgId;
        destination[8] = (byte)(msgId >> 8);
        destination[9] = (byte)(msgId >> 16);

        bytes[..payloadLength].CopyTo(destination[Header2Length..]);

        // Covers everything after the start-of-text byte through the payload, finished with the
        // message's CRC_EXTRA -- the same span MavlinkFrameReader.TryRead checksums on the way in.
        ushort checksum = MavlinkCrc.Calculate(destination.Slice(1, Header2Length - 1 + payloadLength));
        checksum = MavlinkCrc.Accumulate(MessageOf<T>.CrcExtra, checksum);

        destination[Header2Length + payloadLength] = (byte)checksum;
        destination[Header2Length + payloadLength + 1] = (byte)(checksum >> 8);

        written = frameLength;
        return true;
    }

    /// <summary>
    /// Serializes a payload struct that contains managed fields.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Defers to the generated <see cref="MavlinkUtil"/>, which is the same code the packet generator
    /// uses, so a message written here is byte-identical to one written upstream.
    /// </para>
    /// <para>
    /// Hand-rolling <see cref="Marshal.StructureToPtr{T}(T, IntPtr, bool)"/> here would be faster and
    /// wrong: a <c>[MarshalAs(ByValArray)]</c> field left null -- which is what you get from
    /// <c>default(T)</c>, and so from any caller who sets only the fields they care about -- makes it
    /// throw. MavlinkUtil normalises null and mis-sized arrays to their declared SizeConst first.
    /// </para>
    /// <para>
    /// This allocates and reflects. That is the price of a payload that cannot be blitted, and it is
    /// paid only by the messages that cannot.
    /// </para>
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct. </typeparam>
    /// <param name="payload"> The payload to serialize. </param>
    /// <returns> The marshalled payload bytes, at the struct's full untruncated length. </returns>
    private static ReadOnlySpan<byte> MarshalPayload<T>(in T payload)
        where T : struct
        => MavlinkUtil.StructureToByteArray(payload);

    /// <summary>
    /// The dialect metadata for one payload struct, resolved once per closed generic type.
    /// </summary>
    /// <remarks>
    /// Both halves depend only on <typeparamref name="T"/>, so a send costs no dictionary lookup at
    /// all. This is the same trick <c>BroadcastListener.MsgIdOf{T}</c> uses on the receive side, kept
    /// separate because this one also needs the CRC_EXTRA.
    /// </remarks>
    /// <typeparam name="T"> The generated Pack=1 payload struct. </typeparam>
    private static class MessageOf<T>
        where T : struct
    {
        /// <summary>True when <typeparamref name="T"/> is a message in the compiled dialect.</summary>
        internal static readonly bool Known;

        /// <summary>The message id, meaningful only when <see cref="Known"/>.</summary>
        internal static readonly uint Id;

        /// <summary>The CRC_EXTRA seed, meaningful only when <see cref="Known"/>.</summary>
        internal static readonly byte CrcExtra;

        static MessageOf()
        {
            if (MavlinkRegistry.TryGetId(typeof(T), out uint id) && MavlinkRegistry.TryGet(id, out var info))
            {
                Known = true;
                Id = id;
                CrcExtra = info.CrcExtra;
            }
        }
    }
}
