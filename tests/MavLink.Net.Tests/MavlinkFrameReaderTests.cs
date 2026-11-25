using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Offline checks for the span frame reader. These build known-good frames with the package's own
/// generator, so they do not depend on PX4 SITL running.
/// </summary>
public class MavlinkFrameReaderTests
{
    private static readonly IPAddress Sender = IPAddress.Parse("127.0.0.1");

    private static byte[] Generate(MAVLink.MAVLINK_MSG_ID id, object payload, byte sysId, byte compId, int sequence)
        => new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(id, payload, false, sysId, compId, sequence);

    [Fact]
    public void TryRead_RoundTripsAttitude()
    {
        var sent = new MAVLink.mavlink_attitude_t
        {
            time_boot_ms = 123456,
            roll = 0.25f,
            pitch = -0.5f,
            yaw = 1.75f,
            rollspeed = 0.125f,
            pitchspeed = -0.0625f,
            yawspeed = 2.5f,
        };

        byte[] frame = Generate(MAVLink.MAVLINK_MSG_ID.ATTITUDE, sent, 42, 7, 123);

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow,
                                                out var message, out int consumed);

        status.ShouldBe(MavlinkFrameStatus.Ok);
        consumed.ShouldBe(frame.Length);
        message.MsgId.ShouldBe((uint)MAVLink.MAVLINK_MSG_ID.ATTITUDE);
        message.SystemId.ShouldBe((byte)42);
        message.ComponentId.ShouldBe((byte)7);
        message.Sequence.ShouldBe((byte)123);

        var decoded = message.Payload<MAVLink.mavlink_attitude_t>();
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
        var sent = new MAVLink.mavlink_attitude_t { time_boot_ms = 7 };

        byte[] frame = Generate(MAVLink.MAVLINK_MSG_ID.ATTITUDE, sent, 1, 1, 0);

        // Guard the premise: if this is not truncated the test proves nothing.
        frame[1].ShouldBeLessThan((byte)28, "expected MAVLink 2 to truncate the trailing zero bytes");

        var status = MavlinkFrameReader.TryRead(frame, Sender, DateTime.UtcNow, out var message, out _);

        status.ShouldBe(MavlinkFrameStatus.Ok);
        message.WirePayloadLength.ShouldBe(frame[1]);

        var decoded = message.Payload<MAVLink.mavlink_attitude_t>();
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
        byte[] first = Generate(MAVLink.MAVLINK_MSG_ID.ATTITUDE, new MAVLink.mavlink_attitude_t { roll = 1f }, 1, 1, 10);
        byte[] second = Generate(MAVLink.MAVLINK_MSG_ID.VIBRATION, new MAVLink.mavlink_vibration_t { time_usec = 99 }, 1, 1, 11);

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

        decoded.ShouldBe([(uint)MAVLink.MAVLINK_MSG_ID.ATTITUDE, (uint)MAVLink.MAVLINK_MSG_ID.VIBRATION]);
    }

    //[Fact] test is not valid
    //public void TryRead_DetectsCorruptedMsgID() 
    //{

    //    var heartbeat = new MAVLink.mavlink_heartbeat_t
    //    {
    //        autopilot = 12,
    //        base_mode = 157,
    //        custom_mode = 84148224,
    //        mavlink_version = 3,
    //        system_status = 4,
    //        type = 21
    //    };
    //    byte[] frame = Generate(MAVLink.MAVLINK_MSG_ID.HEARTBEAT, heartbeat, 1, 1, 0);

    //    frame[7] ^= 0x01;

    //   // var status = MavlinkFrameReader.TryRead(frame Sender, DateTime.Utc)



    //    //frame[7].ShouldNotBe(msgId);
    //}

    [Fact]
    public void TryRead_DetectsCorruptedPayload()
    {
        byte[] frame = Generate(MAVLink.MAVLINK_MSG_ID.ATTITUDE, new MAVLink.mavlink_attitude_t { roll = 1f }, 1, 1, 0);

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
        byte[] frame = Generate(MAVLink.MAVLINK_MSG_ID.ATTITUDE, new MAVLink.mavlink_attitude_t { roll = 1f }, 1, 1, 0);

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
        MavlinkRegistry.TryGet((uint)MAVLink.MAVLINK_MSG_ID.ATTITUDE, out var attitude).ShouldBeTrue();
        attitude.Name.ShouldBe("ATTITUDE");
        attitude.PayloadLength.ShouldBe(28);

        MavlinkRegistry.TryGet((uint)MAVLink.MAVLINK_MSG_ID.VIBRATION, out var vibration).ShouldBeTrue();
        vibration.PayloadLength.ShouldBe(32);
    }
}
