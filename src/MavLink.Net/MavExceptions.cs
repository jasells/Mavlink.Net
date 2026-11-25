namespace MavLink.Net;

/// <summary>
/// A fault reported on <see cref="MavController.Errors"/>: published, never thrown.
/// </summary>
/// <remarks>
/// <para>
/// The common base is what lets one stream carry every kind of fault and still say where each one
/// came from. The kind is the type -- filter with <c>OfType&lt;T&gt;()</c> -- and the place is
/// <see cref="Origin"/>.
/// </para>
/// <para>
/// Abstract, so every fault is one of the kinds below; the kinds are sealed, so a filter written for
/// one never matches a subclass of it by surprise.
/// </para>
/// </remarks>
public abstract class MavException : Exception
{
    /// <param name="origin"> The stream the fault arose on. </param>
    /// <param name="message"> What went wrong. </param>
    /// <param name="innerException"> The underlying exception, if there is one. </param>
    protected MavException(string origin, string message, Exception? innerException = null)
        : base(message, innerException)
        => Origin = origin;

    /// <summary>
    /// Gets the stream the fault arose on, by the name of the property that exposes it -- for example
    /// <c>AttitudeRx</c>, <c>ParameterRx</c> or <c>SocketErrors</c>.
    /// </summary>
    /// <remarks>
    /// Named <c>Origin</c> rather than <c>Source</c>, which <see cref="Exception"/> already uses for
    /// the name of the assembly that threw.
    /// </remarks>
    public string Origin { get; }
}

/// <summary>
/// The socket reported an error. The original is <see cref="Exception.InnerException"/>.
/// </summary>
/// <remarks>
/// A wrapper around <see cref="BroadcastListener.SocketErrors"/>, so socket faults share the base
/// type and its <see cref="MavException.Origin"/> with everything else on the stream.
/// </remarks>
public sealed class MavSocketException : MavException
{
    /// <param name="innerException"> What the socket raised. </param>
    public MavSocketException(Exception innerException)
        : base(nameof(BroadcastListener.SocketErrors), $"The socket reported an error: {innerException.Message}", innerException)
    {
    }
}

/// <summary>
/// A datagram arrived but did not decode as a MAVLink frame.
/// </summary>
/// <remarks>
/// The exception form of <see cref="BroadcastListener.FrameErrors"/>. The status is all the reader
/// reports; the bytes are gone.
/// </remarks>
public sealed class MavFrameException : MavException
{
    /// <param name="status"> Why the frame was rejected. </param>
    public MavFrameException(MavlinkFrameStatus status)
        : base(nameof(BroadcastListener.FrameErrors), $"A received frame was rejected: {status}.")
        => Status = status;

    /// <summary>Gets why the frame was rejected.</summary>
    public MavlinkFrameStatus Status { get; }
}

/// <summary>
/// A frame decoded, but the message it carried was unusable and was dropped.
/// </summary>
/// <remarks>
/// For example a PARAM_VALUE with an empty <c>param_id</c>, which cannot be cached or matched to a
/// request. The sender is reported where it is known, so a misbehaving component can be found.
/// </remarks>
public sealed class MavMessageException : MavException
{
    /// <param name="origin"> The stream the message arrived on. </param>
    /// <param name="message"> What was wrong with it. </param>
    /// <param name="systemId"> The sending system, if known. </param>
    /// <param name="componentId"> The sending component, if known. </param>
    /// <param name="innerException"> The failure that rejected it, if one was thrown. </param>
    public MavMessageException(string origin,
                                   string message,
                                   byte? systemId = null,
                                   byte? componentId = null,
                                   Exception? innerException = null)
        : base(origin, message, innerException)
    {
        SystemId = systemId;
        ComponentId = componentId;
    }

    /// <summary>Gets the system that sent it, or null if not known.</summary>
    public byte? SystemId { get; }

    /// <summary>Gets the component that sent it, or null if not known.</summary>
    public byte? ComponentId { get; }
}

/// <summary>
/// A subscriber's own handler threw while a message was being delivered to it. The original is
/// <see cref="Exception.InnerException"/>.
/// </summary>
/// <remarks>
/// <para>
/// Caught rather than left to propagate because of where handlers run: on the listener's parser
/// thread. Rx does not turn an observer's throw into <c>OnError</c> -- it unwinds into the scheduler,
/// which kills that thread and with it delivery on every stream the listener has, or ends the process
/// outright. One faulty handler should not be able to do that to all the others.
/// </para>
/// <para>
/// The handler that threw receives nothing more: Rx ends a subscription whose observer throws, which
/// is the right outcome for code left in an unknown state. Every other subscription, on that stream
/// and the rest, carries on. Resubscribe if the fault is recoverable.
/// </para>
/// </remarks>
public sealed class MavSubscriberException : MavException
{
    /// <param name="origin"> The stream whose subscriber threw. </param>
    /// <param name="innerException"> What the handler threw. </param>
    public MavSubscriberException(string origin, Exception innerException)
        : base(origin, $"A subscriber to {origin} threw: {innerException.Message}", innerException)
    {
    }
}
