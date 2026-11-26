namespace MavLink.Net;

/// <summary>
/// A MAVLink 2 frame writer, the counterpart to <see cref="MavlinkFrameReader"/>.
/// </summary>
/// <remarks>
/// <para>
/// Writing a frame is the exact reverse of reading one and allocates nothing: every generated payload
/// struct is unmanaged and Pack=1 in wire order (array fields are fixed buffers), so the payload bytes
/// are a reinterpret of the struct, just as <see cref="MavlinkMessageFrame.Payload{T}"/> reinterprets
/// them on the way in.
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
    /// <typeparam name="T"> The generated Pack=1 payload struct, e.g. <c>mavlink_heartbeat_t</c>. </typeparam>
    /// <param name="payload"> The payload to send. </param>
    /// <param name="destination"> The buffer to write into; <see cref="MaxFrameLength"/> always fits. </param>
    /// <param name="systemId"> The sending system id. </param>
    /// <param name="componentId"> The sending component id. </param>
    /// <param name="sequence"> The frame sequence number. </param>
    /// <param name="written"> The number of bytes written, when this returns true. </param>
    /// <returns>
    /// True when the frame was written. False when <typeparamref name="T"/> is not a registered message (and does not
    /// describe itself through <see cref="IMavlinkMessage{TSelf}"/>), or <paramref name="destination"/> is too small to hold the frame.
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

        if (!MessageMetadata<T>.TryGet(out uint msgId, out byte crcExtra))
        {
            return false;
        }

        // The mirror of MavlinkMessageFrame.Payload<T>: generated payloads are unmanaged and already
        // their own wire bytes. The check folds to a constant per closed generic.
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            throw new NotSupportedException(
                $"{typeof(T).Name} contains references; MAVLink payload structs must be unmanaged.");
        }

        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in payload), 1));

        // MAVLink 2 drops trailing zero bytes. One byte is always kept, matching what the reference
        // implementations do (pymavlink, mavgen C), so frames from this writer look like theirs.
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
        checksum = MavlinkCrc.Accumulate(crcExtra, checksum);

        destination[Header2Length + payloadLength] = (byte)checksum;
        destination[Header2Length + payloadLength + 1] = (byte)(checksum >> 8);

        written = frameLength;
        return true;
    }
}
