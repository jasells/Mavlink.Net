namespace MavLink.Net;

/// <summary>
/// One UDP datagram, exposed as a view over the pooled receive buffer.
/// </summary>
/// <param name="Buffer"> The datagram bytes, exactly as received. </param>
/// <param name="Source"> The address the datagram arrived from. </param>
/// <param name="ReceivedUtc"> The time the datagram was read from the socket. </param>
/// <remarks>
/// <para>
/// <see cref="Buffer"/> points straight at a rented buffer that is reused for the next receive, so it
/// is only valid for the duration of the <c>OnNext</c> callback. A subscriber that needs to keep the
/// bytes must copy them.
/// </para>
/// <para>
/// This contract is why <see cref="BroadcastListener.PacketRx"/> is internal and is a plain
/// <c>Subject</c> rather than a <c>ReplaySubject</c> — a replayed view would point at bytes that have
/// since been overwritten. Consume <see cref="BroadcastListener.Messages"/> instead, which carries
/// self-contained values.
/// </para>
/// </remarks>
internal readonly record struct MavlinkDatagram(ReadOnlyMemory<byte> Buffer,
                                                IPAddress? Source,
                                                DateTime ReceivedUtc);
