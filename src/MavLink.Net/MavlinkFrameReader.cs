namespace MavLink.Net;

/// <summary>
/// The outcome of attempting to read one frame from a buffer.
/// </summary>
public enum MavlinkFrameStatus
{
    /// <summary>A complete, checksum-valid frame was decoded.</summary>
    Ok,

    /// <summary>The buffer does not yet hold a whole frame.</summary>
    Incomplete,

    /// <summary>The buffer does not start on a MAVLink start-of-text byte.</summary>
    NotAFrame,

    /// <summary>The frame is well-formed but its id is not in the compiled dialect.</summary>
    UnknownMessageId,

    /// <summary>The frame's checksum did not match.</summary>
    ChecksumMismatch,
}

/// <summary>
/// A zero-copy MAVLink 1 / MAVLink 2 frame reader that works directly over the receive buffer.
/// </summary>
public static class MavlinkFrameReader
{
    /// <summary>The MAVLink 2 start-of-text byte.</summary>
    public const byte Stx2 = 0xFD;

    /// <summary>The MAVLink 1 start-of-text byte.</summary>
    public const byte Stx1 = 0xFE;

    /// <summary>
    /// mavlink 2 
    /// </summary>
    private const int Header2Length = 10;

    /// <summary>
    /// mavlink1
    /// </summary>
    private const int Header1Length = 6;
    private const int ChecksumLength = 2;
    private const int SignatureLength = 13;
    private const byte IncompatFlagSigned = 0x01;

    /// <summary>
    /// Attempts to read a single frame from the start of <paramref name="source"/>.
    /// </summary>
    /// <param name="source"> The buffer, positioned at a candidate start-of-text byte. </param>
    /// <param name="sender"> The address the datagram arrived from. </param>
    /// <param name="receivedUtc"> The time the datagram was read from the socket. </param>
    /// <param name="message"> The decoded message, when the status is <see cref="MavlinkFrameStatus.Ok"/>. </param>
    /// <param name="bytesConsumed"> How far to advance before reading again. </param>
    /// <returns> The outcome of the read. </returns>
    public static MavlinkFrameStatus TryRead(ReadOnlySpan<byte> source,
                                             IPAddress? sender,
                                             DateTime receivedUtc,
                                             out MavlinkMessageFrame message,
                                             out int bytesConsumed)
    {
        message = default;
        bytesConsumed = 0;

        if (source.IsEmpty)
        {
            return MavlinkFrameStatus.Incomplete;
        }

        int headerLength = source[0] switch
        {
            Stx2 => Header2Length,
            Stx1 => Header1Length,
            _ => 0,
        };

        if (headerLength == 0)
        {
            // Not a frame start; the caller resynchronizes by skipping this byte.
            bytesConsumed = 1;
            return MavlinkFrameStatus.NotAFrame;
        }

        if (source.Length < headerLength)
        {
            return MavlinkFrameStatus.Incomplete;
        }

        int payloadLength = source[1];
        byte incompatFlags = 0;
        uint msgId;
        byte sequence;
        byte systemId;
        byte componentId;

        if (headerLength == Header2Length)
        {
            incompatFlags = source[2];
            sequence = source[4];
            systemId = source[5];
            componentId = source[6];
            msgId = (uint)(source[7] | (source[8] << 8) | (source[9] << 16));
        }
        else
        {
            sequence = source[2];
            systemId = source[3];
            componentId = source[4];
            msgId = source[5];
        }

        int signatureLength = (incompatFlags & IncompatFlagSigned) != 0 ? SignatureLength : 0;
        int frameLength = headerLength + payloadLength + ChecksumLength + signatureLength;

        if (source.Length < frameLength)
        {
            return MavlinkFrameStatus.Incomplete;
        }

        if (!MavlinkRegistry.TryGet(msgId, out var info))
        {
            // The frame is structurally sound, so we can still skip it cleanly.
            bytesConsumed = frameLength;
            return MavlinkFrameStatus.UnknownMessageId;
        }

        // The checksum covers everything after the start-of-text byte through the payload, finished
        // with the message's CRC_EXTRA.
        ushort expected = MavlinkCrc.Calculate(source.Slice(1, headerLength - 1 + payloadLength));
        expected = MavlinkCrc.Accumulate(info.CrcExtra, expected);

        int checksumOffset = headerLength + payloadLength;
        ushort actual = (ushort)(source[checksumOffset] | (source[checksumOffset + 1] << 8));

        if (expected != actual)
        {
            // Resynchronize a byte at a time rather than trusting a length from a corrupt header.
            bytesConsumed = 1;
            return MavlinkFrameStatus.ChecksumMismatch;
        }

        message = new MavlinkMessageFrame(
            msgId,
            systemId,
            componentId,
            sequence,
            source.Slice(headerLength, payloadLength),
            sender,
            receivedUtc);

        bytesConsumed = frameLength;
        return MavlinkFrameStatus.Ok;
    }
}
