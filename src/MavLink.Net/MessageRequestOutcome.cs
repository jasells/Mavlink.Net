namespace MavLink.Net;

/// <summary>
/// What a MAV_CMD_REQUEST_MESSAGE cost, what the vehicle acknowledged, and the message it sent.
/// </summary>
/// <remarks>
/// <para>
/// The untyped result of <see cref="MavCommander.RequestMessageAsync(uint, TimeSpan?, CancellationToken)"/>,
/// which knows only a message id. <see cref="MessageRequestOutcome{T}"/> is the typed form, and the
/// pair mirrors <see cref="MavlinkMessageFrame"/> and <see cref="MavlinkMessage{T}"/>: composition
/// rather than inheritance (structs cannot inherit), with <see cref="As{T}"/> to add the type and an
/// implicit conversion to drop it.
/// </para>
/// <para>
/// <see cref="Ack"/> and <see cref="Message"/> are independent. The response can and does overtake its
/// own acknowledgement, and either can be lost, so a message with no ack, and an ack with no message,
/// are both normal outcomes.
/// </para>
/// </remarks>
/// <param name="Ack"> The command's cost and acknowledgement. </param>
/// <param name="Message"> The requested message, or null if it did not arrive. </param>
public readonly record struct MessageRequestOutcome(CommandOutcome Ack, MavlinkMessageFrame? Message)
{
    /// <summary>Gets whether the requested message arrived, whatever happened to the acknowledgement.</summary>
    public bool Received => Message.HasValue;

    /// <summary>
    /// Types the result after the fact, as <see cref="MavlinkMessageFrame.Payload{T}"/> does for a frame.
    /// </summary>
    /// <typeparam name="T"> The generated payload struct. </typeparam>
    /// <returns> The typed outcome. </returns>
    /// <exception cref="InvalidOperationException">
    /// A message arrived and its id is not <typeparamref name="T"/>'s. Reinterpreting it would read
    /// another message's bytes as <typeparamref name="T"/>.
    /// </exception>
    public MessageRequestOutcome<T> As<T>()
        where T : struct, IMavlinkMessage<T>
    {
        if (Message is not { } frame)
        {
            return new(Ack, null);
        }

        if (frame.MsgId != T.MsgId)
        {
            throw new InvalidOperationException(
                $"The message is id {frame.MsgId}, not {T.Name} ({T.MsgId}).");
        }

        return new(Ack, new MavlinkMessage<T>(frame));
    }

    /// <inheritdoc/>
    public override string ToString() => Ack + (Message is { } m ? $", message: {m}" : ", no message");
}

/// <summary>
/// What a MAV_CMD_REQUEST_MESSAGE cost, what the vehicle acknowledged, and the typed message it sent.
/// </summary>
/// <remarks>
/// The typed result of <see cref="MavCommander.RequestMessageAsync{T}(TimeSpan?, CancellationToken)"/>.
/// Converts implicitly to <see cref="MessageRequestOutcome"/>, so it can go anywhere the untyped form
/// is expected. See that type for how <see cref="Ack"/> and <see cref="Message"/> relate.
/// </remarks>
/// <typeparam name="T"> The generated payload struct. </typeparam>
/// <param name="Ack"> The command's cost and acknowledgement. </param>
/// <param name="Message"> The requested message, or null if it did not arrive. </param>
public readonly record struct MessageRequestOutcome<T>(CommandOutcome Ack, MavlinkMessage<T>? Message)
    where T : struct, IMavlinkMessage<T>
{
    /// <summary>Gets whether the requested message arrived, whatever happened to the acknowledgement.</summary>
    public bool Received => Message.HasValue;

    /// <summary>Drops the type, keeping the frame.</summary>
    /// <param name="typed"> The typed outcome. </param>
    public static implicit operator MessageRequestOutcome(MessageRequestOutcome<T> typed)
        => new(typed.Ack, typed.Message?.Frame);

    /// <inheritdoc/>
    public override string ToString() => Ack + (Message is { } m ? $", message: {m}" : ", no message");
}
