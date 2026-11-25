namespace MavLink.Net;

/// <summary>
/// A decoded MAVLink frame whose payload type is already established.
/// </summary>
/// <remarks>
/// <para>
/// This is the currency of the <see cref="BroadcastListener"/> helpers. They could project straight
/// to <typeparamref name="T"/>, but that would discard the frame header -- and with it
/// <see cref="Sequence"/>, the only way a subscriber can notice dropped frames, and
/// <see cref="WirePayloadLength"/>, the only way to tell a field that was genuinely zero from one the
/// sender never transmitted.
/// </para>
/// <para>
/// Despite the name it does <em>not</em> derive from <see cref="MavlinkMessageFrame"/>; it composes one.
/// Inheritance could not work here even if that type were a class, because
/// <see cref="MavlinkFrameReader"/> builds the frame from the wire message id and has no
/// <typeparamref name="T"/> -- the payload type is only known further downstream, where a caller
/// names it.
/// </para>
/// <para>
/// A struct, so wrapping costs no allocation.
/// </para>
/// </remarks>
/// <typeparam name="T"> The generated Pack=1 payload struct this frame carries. </typeparam>
public readonly struct MavlinkMessage<T>
    where T : struct
{
    private readonly MavlinkMessageFrame _frame;

    /// <summary>
    /// Initializes a new instance of the <see cref="MavlinkMessage{T}"/> struct around a frame whose
    /// message id has already been matched to <typeparamref name="T"/>.
    /// </summary>
    /// <param name="frame"> The decoded frame. </param>
    public MavlinkMessage(MavlinkMessageFrame frame) => _frame = frame;

    /// <summary>
    /// Gets the decoded payload.
    /// </summary>
    /// <remarks>
    /// A property rather than a method because the type argument sits on the containing type.
    /// <see cref="MavlinkMessageFrame.Payload{T}"/> has to stay a method: C# has no generic properties.
    /// </remarks>
    public T Payload => _frame.Payload<T>();

    /// <summary>Gets the underlying frame, for anything not forwarded here.</summary>
    public MavlinkMessageFrame Frame => _frame;

    /// <summary>Gets the message id.</summary>
    public uint MsgId => _frame.MsgId;

    /// <summary>Gets the sending system id.</summary>
    public byte SystemId => _frame.SystemId;

    /// <summary>Gets the sending component id.</summary>
    public byte ComponentId => _frame.ComponentId;

    /// <summary>
    /// Gets the frame sequence number. It rolls per sender, so gaps are dropped frames.
    /// </summary>
    public byte Sequence => _frame.Sequence;

    /// <summary>
    /// Gets the payload length as it appeared on the wire, before zero-extension.
    /// </summary>
    /// <remarks>
    /// MAVLink 2 truncates trailing zero bytes, and a sender on an older dialect omits extension
    /// fields entirely, while <see cref="Payload"/> zero-extends. Comparing this against
    /// <see cref="MavlinkMessageInfo.PayloadLength"/> is what separates "the field was zero" from
    /// "the field was never sent".
    /// </remarks>
    public byte WirePayloadLength => _frame.WirePayloadLength;

    /// <summary>Gets the address the datagram arrived from.</summary>
    public IPAddress? Source => _frame.Source;

    /// <summary>Gets the time the datagram was read from the socket.</summary>
    public DateTime ReceivedUtc => _frame.ReceivedUtc;

    /// <inheritdoc/>
    public override string ToString() => _frame.ToString();
}
