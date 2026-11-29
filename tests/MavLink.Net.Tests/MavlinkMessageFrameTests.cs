using System.Runtime.InteropServices;
using MavLink.Net;

namespace UnitTests;

/// <summary>
/// The guards on <see cref="MavlinkMessageFrame"/>: what it refuses to hold, and what it refuses to
/// decode a payload as.
/// </summary>
public sealed class MavlinkMessageFrameTests
{
    private static MavlinkMessageFrame Frame(uint msgId, ReadOnlySpan<byte> payload)
        => new(msgId, 1, 1, 0, payload, IPAddress.Loopback, DateTime.UtcNow);

    [Fact]
    public void Constructor_RejectsAPayloadLongerThanMavlinkAllows()
    {
        var thrown = Should.Throw<ArgumentOutOfRangeException>(() => Frame(0, new byte[256]));

        thrown.ParamName.ShouldBe("payload");
    }

    [Fact]
    public void Constructor_AcceptsTheLongestPayload()
    {
        var frame = Frame(0, new byte[255]);

        frame.WirePayloadLength.ShouldBe((byte)255);
    }

    /// <summary>
    /// Reinterpreting wire bytes as a struct holding a reference would hand the GC a pointer chosen by
    /// whoever sent the datagram.
    /// </summary>
    [Fact]
    public void Payload_RejectsAStructThatHoldsReferences()
    {
        var frame = Frame(0, new byte[12]);

        Should.Throw<NotSupportedException>(() => frame.Payload<ManagedMessage>())
              .Message.ShouldContain(nameof(ManagedMessage));
    }

    [Fact]
    public void Payload_RejectsAStructLargerThanAnyPayload()
    {
        var frame = Frame(0, new byte[4]);

        Should.Throw<ArgumentException>(() => frame.Payload<OversizedPayload>())
              .Message.ShouldContain("256 bytes");
    }

    [Fact]
    public void ToString_NamesAKnownMessage_AndMarksAnUnknownOne()
    {
        Frame(mavlink_heartbeat_t.MsgId, new byte[9]).ToString().ShouldStartWith("HEARTBEAT(0) sys=1 comp=1");

        MavlinkRegistry.TryGet(0xFFFFFD, out _).ShouldBeFalse("the test needs an id no dialect defines");
        Frame(0xFFFFFD, [1, 2]).ToString().ShouldBe("UNKNOWN(16777213) sys=1 comp=1 seq=0 len=2");
    }

    /// <summary>One byte longer than the largest MAVLink payload.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 256)]
    private struct OversizedPayload
    {
#pragma warning disable CS0649 // never assigned: only its size matters
        public byte First;
#pragma warning restore CS0649
    }
}
