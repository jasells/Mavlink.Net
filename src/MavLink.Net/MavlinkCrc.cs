using System.Runtime.CompilerServices;

namespace MavLink.Net;

/// <summary>
/// The X.25 (CRC-16/MCRF4XX) checksum used by MAVLink.
/// </summary>
/// <remarks>
/// The MAVLink2 package ships an equivalent implementation, but it is non-public and only accepts
/// <see cref="byte"/>[], which would force a copy out of the receive buffer. This span-based version
/// lets us checksum a frame in place.
/// </remarks>
internal static class MavlinkCrc
{
    /// <summary>The seed every MAVLink checksum starts from.</summary>
    public const ushort InitialValue = 0xFFFF;

    /// <summary>
    /// Folds a single byte into a running checksum.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort Accumulate(byte value, ushort crc)
    {
        byte tmp = (byte)(value ^ (byte)(crc & 0xFF));
        tmp ^= (byte)(tmp << 4);
        return (ushort)((crc >> 8) ^ (tmp << 8) ^ (tmp << 3) ^ (tmp >> 4));
    }

    /// <summary>
    /// Folds a whole span into a running checksum.
    /// </summary>
    public static ushort Calculate(ReadOnlySpan<byte> buffer, ushort crc = InitialValue)
    {
        foreach (byte value in buffer)
        {
            crc = Accumulate(value, crc);
        }

        return crc;
    }
}
