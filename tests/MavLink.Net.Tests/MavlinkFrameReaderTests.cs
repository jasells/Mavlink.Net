using System.Runtime.InteropServices;
using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Offline checks for the span frame reader. These build known-good frames with the package's own
/// generator, so they do not depend on PX4 SITL running.
/// </summary>
public class MavlinkFrameReaderTests
{
    private static readonly IPAddress Sender = IPAddress.Parse("127.0.0.1");

    private static byte[] Generate<T>(in T payload, byte sysId, byte compId, int sequence)
        where T : struct
        => Frames.Encode(in payload, sysId, compId, sequence);

    [Fact]
    public void TryRead_RoundTripsAttitude()
    {
        var sent = new mavlink_attitude_t
        {
            time_boot_ms = 123456,
            roll = 0.25f,
            pitch = -0.5f,
            yaw = 1.75f,
            rollspeed = 0.125f,
            pitchspeed = -0.0625f,
            yawspeed = 2.5f,
        };

        byte[] frame = Generate(sent, 42, 7, 123);

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow,
                                                out var message, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Ok);
        consumed.ShouldBe(frame.Length);
        message.MsgId.ShouldBe(mavlink_attitude_t.MsgId);
        message.SystemId.ShouldBe((byte)42);
        message.ComponentId.ShouldBe((byte)7);
        message.Sequence.ShouldBe((byte)123);

        var decoded = message.Payload<mavlink_attitude_t>();
        decoded.time_boot_ms.ShouldBe(sent.time_boot_ms);
        decoded.roll.ShouldBe(sent.roll);
        decoded.pitch.ShouldBe(sent.pitch);
        decoded.yaw.ShouldBe(sent.yaw);
        decoded.rollspeed.ShouldBe(sent.rollspeed);
        decoded.pitchspeed.ShouldBe(sent.pitchspeed);
        decoded.yawspeed.ShouldBe(sent.yawspeed);
    }

    /// <summary>
    /// Tests that our decoder properly handles a trunkated msg.
    /// </summary>
    [Fact]
    public void TryRead_ZeroExtendsTruncatedPayload()
    {
        // Only the leading field is set, so MAVLink 2 drops the 24 trailing zero bytes on the wire.
        var sent = new mavlink_attitude_t { time_boot_ms = 7 };

        byte[] frame = Generate(sent, 1, 1, 0);

        // Guard the premise: if this is not truncated the test proves nothing.
        frame[1].ShouldBeLessThan((byte)28, "expected MAVLink 2 to truncate the trailing zero bytes");

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow, out var message, out _);

        status.ShouldBe(MavlinkFrameStatus.Ok);
        message.WirePayloadLength.ShouldBe(frame[1]);

        var decoded = message.Payload<mavlink_attitude_t>();
        decoded.time_boot_ms.ShouldBe(7u);
        decoded.roll.ShouldBe(0f);
        decoded.yawspeed.ShouldBe(0f);
    }

    /// <summary>
    /// Tests that our decoder can pull out > 1 msg from a single packet (udp-datagram).
    /// </summary>
    [Fact]
    public void TryRead_WalksMultipleFramesInOneBuffer()
    {
        byte[] first = Generate(new mavlink_attitude_t { roll = 1f }, 1, 1, 10);
        byte[] second = Generate(new mavlink_vibration_t { time_usec = 99 }, 1, 1, 11);

        byte[] buffer = [.. first, .. second];

        var decoded = new List<uint>();
        var remaining = buffer.AsSpan();


        //arrange
        while (!remaining.IsEmpty)
        {
            var status = MavlinkFrameReader.TryRead(remaining, Sender,
                                                    DateTime.UtcNow,
                                                    out var message, out int consumed);
            status.ShouldBe(MavlinkFrameStatus.Ok);
            decoded.Add(message.MsgId);
            remaining = remaining[consumed..];
        }

        decoded.ShouldBe([mavlink_attitude_t.MsgId, mavlink_vibration_t.MsgId]);
    }

    /// <summary>
    /// A message id nobody registered is skipped as a whole frame, not byte by byte: the header is
    /// intact, so its length can be trusted even though there is no CRC_EXTRA to check it with.
    /// </summary>
    [Fact]
    public void TryRead_UnknownMessageId_SkipsTheWholeFrame()
    {
        const uint unregistered = 0xFFFFFE;
        MavlinkRegistry.TryGet(unregistered, out _).ShouldBeFalse("the test needs an id no dialect defines");

        byte[] frame = Generate(new mavlink_attitude_t { roll = 1f }, 1, 1, 0);
        frame[7] = unchecked((byte)unregistered);
        frame[8] = unchecked((byte)(unregistered >> 8));
        frame[9] = unchecked((byte)(unregistered >> 16));

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow, out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.UnknownMessageId);
        consumed.ShouldBe(frame.Length);
    }

    /// <summary>MAVLink 1 framing: 0xFE, a 6-byte header and an 8-bit message id.</summary>
    [Fact]
    public void TryRead_DecodesAMavlink1Frame()
    {
        var sent = new mavlink_heartbeat_t
        {
            custom_mode = 84148224,
            type = MAV_TYPE.QUADROTOR,
            autopilot = MAV_AUTOPILOT.ARDUPILOTMEGA,
            base_mode = MAV_MODE_FLAG.CUSTOM_MODE_ENABLED,
            system_status = MAV_STATE.ACTIVE,
            mavlink_version = 3,
        };

        byte[] frame = Mavlink1Frame(sent, sysId: 9, compId: 1, sequence: 77);

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow, out var message, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Ok);
        consumed.ShouldBe(frame.Length);
        message.MsgId.ShouldBe(mavlink_heartbeat_t.MsgId);
        message.SystemId.ShouldBe((byte)9);
        message.ComponentId.ShouldBe((byte)1);
        message.Sequence.ShouldBe((byte)77);

        var decoded = message.Payload<mavlink_heartbeat_t>();
        decoded.custom_mode.ShouldBe(sent.custom_mode);
        decoded.type.ShouldBe(sent.type);
        decoded.autopilot.ShouldBe(sent.autopilot);
        decoded.mavlink_version.ShouldBe(sent.mavlink_version);
    }

    [Fact]
    public void TryRead_Mavlink1_WithACorruptChecksum_IsAMismatch()
    {
        byte[] frame = Mavlink1Frame(new mavlink_heartbeat_t { mavlink_version = 3 }, 1, 1, 0);
        frame[^1] ^= 0xFF;

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow, out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.ChecksumMismatch);
        consumed.ShouldBe(1);
    }

    /// <summary>
    /// A signed MAVLink 2 frame carries a 13-byte signature after the checksum. The reader does not
    /// verify it, but it must consume it, or the signature's bytes would be read as the next frame.
    /// </summary>
    [Fact]
    public void TryRead_SignedFrame_ConsumesTheSignature()
    {
        byte[] frame = Signed(Generate(new mavlink_attitude_t { roll = 1f }, 1, 1, 0));
        byte[] next = Generate(new mavlink_vibration_t { clipping_0 = 5 }, 1, 1, 1);
        byte[] buffer = [.. frame, .. next];

        var status = MavlinkFrameReader.TryRead(buffer, Sender, DateTime.UtcNow, out var message, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Ok);
        message.Payload<mavlink_attitude_t>().roll.ShouldBe(1f);
        consumed.ShouldBe(frame.Length, "the signature belongs to this frame");

        MavlinkFrameReader.TryRead(buffer.AsSpan(consumed), Sender, DateTime.UtcNow, out var second, out _)
            .ShouldBe(MavlinkFrameStatus.Ok);
        second.MsgId.ShouldBe(mavlink_vibration_t.MsgId);
    }

    [Fact]
    public void TryRead_SignedFrame_WithoutItsSignature_IsIncomplete()
    {
        byte[] frame = Signed(Generate(new mavlink_attitude_t { roll = 1f }, 1, 1, 0));

        var status = MavlinkFrameReader.TryRead(frame.AsSpan(0, frame.Length - 1), Sender, DateTime.UtcNow,
                                                out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Incomplete);
        consumed.ShouldBe(0);
    }

    [Fact]
    public void TryRead_EmptyBuffer_IsIncomplete()
    {
        var status = MavlinkFrameReader.TryRead([], Sender, DateTime.UtcNow, out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Incomplete);
        consumed.ShouldBe(0);
    }

    /// <summary>Fewer bytes than the header: wait for more rather than guess at a length.</summary>
    [Theory]
    [InlineData(2)]   // MAVLink 2: 10-byte header
    [InlineData(1)]   // MAVLink 1: 6-byte header
    public void TryRead_TruncatedHeader_IsIncomplete(int version)
    {
        byte[] frame = version == 2
            ? Generate(new mavlink_attitude_t { roll = 1f }, 1, 1, 0)
            : Mavlink1Frame(new mavlink_heartbeat_t { mavlink_version = 3 }, 1, 1, 0);

        var status = MavlinkFrameReader.TryRead(frame.AsSpan(0, 5), Sender, DateTime.UtcNow, out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Incomplete);
        consumed.ShouldBe(0);
    }

    /// <summary>
    /// Builds a MAVLink 1 frame by hand, since the package only writes MAVLink 2. The payload is sent
    /// at full length: MAVLink 1 never truncates trailing zeros.
    /// </summary>
    private static byte[] Mavlink1Frame<T>(T payload, byte sysId, byte compId, byte sequence)
        where T : unmanaged, IMavlinkMessage<T>
    {
        ReadOnlySpan<byte> body = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref payload, 1));
        T.MsgId.ShouldBeLessThanOrEqualTo(255u, "MAVLink 1 message ids are 8-bit");

        byte[] frame = new byte[6 + body.Length + 2];
        frame[0] = 0xFE;
        frame[1] = (byte)body.Length;
        frame[2] = sequence;
        frame[3] = sysId;
        frame[4] = compId;
        frame[5] = (byte)T.MsgId;
        body.CopyTo(frame.AsSpan(6));

        WriteChecksum(frame, headerLength: 6, body.Length, T.CrcExtra);
        return frame;
    }

    /// <summary>
    /// Sets the signed flag on a MAVLink 2 frame and appends a 13-byte signature. The flag is inside
    /// the checksummed header, so the checksum is recomputed.
    /// </summary>
    private static byte[] Signed(byte[] unsigned)
    {
        MavlinkRegistry.TryGet((uint)(unsigned[7] | unsigned[8] << 8 | unsigned[9] << 16), out var info).ShouldBeTrue();

        byte[] frame = new byte[unsigned.Length + 13];
        unsigned.CopyTo(frame, 0);
        frame[2] |= 0x01;                                   // MAVLINK_IFLAG_SIGNED
        WriteChecksum(frame, headerLength: 10, unsigned[1], info.CrcExtra);

        for (int i = unsigned.Length; i < frame.Length; i++)
        {
            frame[i] = (byte)(0xA0 + i);                    // link id, timestamp, signature: not checked
        }

        return frame;
    }

    private static void WriteChecksum(byte[] frame, int headerLength, int payloadLength, byte crcExtra)
    {
        ushort crc = MavlinkCrc.Calculate(frame.AsSpan(1, headerLength - 1 + payloadLength));
        crc = MavlinkCrc.Accumulate(crcExtra, crc);
        frame[headerLength + payloadLength] = (byte)crc;
        frame[headerLength + payloadLength + 1] = (byte)(crc >> 8);
    }

    [Fact]
    public void TryRead_DetectsCorruptedPayload()
    {
        byte[] frame = Generate(new mavlink_attitude_t { roll = 1f }, 1, 1, 0);

        frame[12] ^= 0xFF;      // flip a payload bit

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow, out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.ChecksumMismatch);
        consumed.ShouldBe(1, "a corrupt frame should resynchronize one byte at a time");
    }

    /// <summary>
    /// Tests that an incomplete frame does not advance the decoder's starting point in the buffer,
    /// so that we can try again if the full data arrives.
    /// </summary>
    [Fact]
    public void TryRead_ReportsIncompleteFrame()
    {
        byte[] frame = Generate(new mavlink_attitude_t { roll = 1f }, 1, 1, 0);

        var status = MavlinkFrameReader.TryRead(frame.AsSpan(0, frame.Length - 1), Sender, DateTime.UtcNow, out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Incomplete);
        consumed.ShouldBe(0);
    }

    [Fact]
    public void TryRead_RejectsNonFrameByte()
    {
        var status = MavlinkFrameReader.TryRead([0x00, 0x01], Sender, DateTime.UtcNow, out _, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.NotAFrame);
        consumed.ShouldBe(1);
    }

    [Fact]
    public void Registry_ResolvesKnownDialectMessages()
    {
        MavlinkRegistry.TryGet(mavlink_attitude_t.MsgId, out var attitude).ShouldBeTrue();
        attitude.Name.ShouldBe("ATTITUDE");
        attitude.PayloadLength.ShouldBe(28);

        MavlinkRegistry.TryGet(mavlink_vibration_t.MsgId, out var vibration).ShouldBeTrue();
        vibration.PayloadLength.ShouldBe(32);
    }
}
