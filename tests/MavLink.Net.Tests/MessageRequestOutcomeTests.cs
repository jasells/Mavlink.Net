using MavLink.Net;

namespace UnitTests;

/// <summary>
/// The untyped/typed outcome pair returned by <see cref="MavCommander.RequestMessageAsync(uint, TimeSpan?, CancellationToken)"/>
/// and <see cref="MavCommander.RequestMessageAsync{T}(TimeSpan?, CancellationToken)"/>.
/// </summary>
public sealed class MessageRequestOutcomeTests
{
    private static readonly CommandOutcome Accepted = new(MAV_CMD.REQUEST_MESSAGE, MAV_RESULT.ACCEPTED, 1, TimeSpan.FromMilliseconds(5));

    private static MavlinkMessageFrame Frame<T>(in T payload)
        where T : struct
    {
        byte[] bytes = Frames.Encode(in payload, sysId: 1, compId: 1);
        MavlinkFrameReader.TryRead(bytes, null, DateTime.UtcNow, out var frame, out _).ShouldBe(MavlinkFrameStatus.Ok);
        return frame;
    }

    [Fact]
    public void As_TypesTheFrame()
    {
        var untyped = new MessageRequestOutcome(Accepted, Frame(new mavlink_attitude_t { roll = 0.25f }));

        var typed = untyped.As<mavlink_attitude_t>();

        typed.Ack.ShouldBe(Accepted);
        typed.Received.ShouldBeTrue();
        typed.Message!.Value.Payload.roll.ShouldBe(0.25f);
    }

    [Fact]
    public void As_WithNoMessage_KeepsTheAck()
    {
        var untyped = new MessageRequestOutcome(Accepted, null);

        var typed = untyped.As<mavlink_attitude_t>();

        typed.Received.ShouldBeFalse();
        typed.Message.ShouldBeNull();
        typed.Ack.ShouldBe(Accepted);
    }

    [Fact]
    public void As_TheWrongType_Throws()
    {
        var untyped = new MessageRequestOutcome(Accepted, Frame(new mavlink_attitude_t { roll = 0.25f }));

        Should.Throw<InvalidOperationException>(() => untyped.As<mavlink_sys_status_t>())
              .Message.ShouldContain("SYS_STATUS");
    }

    [Fact]
    public void Typed_ConvertsImplicitly_ToUntyped()
    {
        var frame = Frame(new mavlink_attitude_t { roll = 0.25f });
        var typed = new MessageRequestOutcome(Accepted, frame).As<mavlink_attitude_t>();

        MessageRequestOutcome untyped = typed;

        untyped.Ack.ShouldBe(Accepted);
        untyped.Message!.Value.MsgId.ShouldBe(mavlink_attitude_t.MsgId);
    }

    [Fact]
    public void Deconstructs_LikeTheTupleItReplaced()
    {
        var (ack, message) = new MessageRequestOutcome(Accepted, null);

        ack.ShouldBe(Accepted);
        message.ShouldBeNull();
    }

    [Fact]
    public void ToString_SaysWhetherTheMessageArrived()
    {
        new MessageRequestOutcome(Accepted, null).ToString().ShouldEndWith(", no message");
        new MessageRequestOutcome(new CommandOutcome(MAV_CMD.REQUEST_MESSAGE, null, 4, TimeSpan.FromSeconds(1)), null)
            .ToString().ShouldContain("(no ack)");
    }
}
