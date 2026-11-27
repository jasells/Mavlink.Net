using MavLink.Net;

namespace MavLink.Net.TestKit;

/// <summary>
/// Builds whole MAVLink 2 frames for tests that send them over a socket or feed them to the reader.
/// </summary>
/// <remarks>
/// Uses <see cref="MavlinkFrameWriter"/>, the library's own encoder. Before Phase 2 the tests also
/// encoded with pymavlink's generated <c>MavlinkParse</c> as an independent cross-check; split-layout
/// generation no longer emits it, and the golden vectors (Phase 4) take over that role.
/// </remarks>
public static class Frames
{
    /// <summary>
    /// Encodes one frame.
    /// </summary>
    /// <typeparam name="T"> The generated payload struct. </typeparam>
    /// <param name="payload"> The payload. </param>
    /// <param name="sysId"> Sending system id. </param>
    /// <param name="compId"> Sending component id. </param>
    /// <param name="sequence"> Frame sequence number. </param>
    /// <returns> The frame bytes. </returns>
    public static byte[] Encode<T>(in T payload, byte sysId, byte compId, int sequence = 0)
        where T : struct
    {
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        if (!MavlinkFrameWriter.TryWrite(in payload, frame, sysId, compId, (byte)sequence, out int written))
        {
            throw new ArgumentException($"{typeof(T).Name} is not a registered message.", nameof(payload));
        }

        return frame[..written].ToArray();
    }
}
