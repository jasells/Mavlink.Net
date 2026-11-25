using MavLink.Net;
using System.Net;
using System.Net.Sockets;

namespace UnitTests;

/// <summary>
/// A synthetic MAVLink sender over loopback, shared by the <c>BroadcastListener</c> test classes.
/// </summary>
/// <remarks>
/// <para>
/// These tests drive a real socket rather than mocking it, because the behaviour under test is the
/// interaction between the receive loop and the Rx pipeline. The sender is synthetic, so they need
/// neither PX4 SITL nor the firewall rule that <c>IntegrationTests</c> requires.
/// </para>
/// <para>
/// Ports are allocated in a band per test class, and every test within a class binds its own. Get
/// this wrong and the failure is silent rather than loud: <c>BroadcastSocket.CreateListener</c> sets
/// SO_REUSEADDR and binds <see cref="IPAddress.Any"/>, so two listeners on one port both bind
/// successfully and Windows hands each unicast datagram to only one of them. A clash shows up as an
/// intermittently missing message, never as a <see cref="SocketException"/>.
/// </para>
/// </remarks>
internal static class Loopback
{
    /// <summary>How long to keep trying before giving up on a message that should arrive.</summary>
    /// <remarks>A ceiling, not a cost: every use of it exits as soon as the message lands.</remarks>
    internal static readonly TimeSpan ArrivalBudget = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Long enough that a message would have arrived had one been coming.
    /// </summary>
    /// <remarks>
    /// Delivery here is loopback and sub-millisecond, so this is already a ~100x margin. It is only
    /// used to prove an absence, which is the one thing that cannot be done with a signal.
    /// </remarks>
    internal static readonly TimeSpan NegativeWait = TimeSpan.FromMilliseconds(100);

    internal static byte[] AttitudeFrom(float roll, byte sysId, byte compId)
        => new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(
            MAVLink.MAVLINK_MSG_ID.ATTITUDE,
            new MAVLink.mavlink_attitude_t { roll = roll },
            false, sysId, compId, 7);

    internal static void Send(int port, float roll)
        => SendFrom(port, roll, sysId: 1, compId: 1);

    /// <summary>
    /// Sends one frame carrying <paramref name="payload"/> from a chosen sender.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The general form of <see cref="SendFrom"/>, for tests that need a message type other than
    /// ATTITUDE -- the named streams on <c>MavlinkController</c> need five of them. Written once
    /// generically rather than as a sender per message, since the only thing that varies is the
    /// payload type and the frame writer is already generic.
    /// </para>
    /// <para>
    /// Note this encodes with <see cref="MavlinkFrameWriter"/>, the library's own writer, where
    /// <see cref="AttitudeFrom"/> deliberately uses the upstream <c>MavlinkParse</c> generator
    /// instead. That asymmetry is on purpose and worth keeping: the ATTITUDE path stays an
    /// independent check that the reader agrees with an encoder it does not share code with, while
    /// this one buys reach across the whole dialect. A test that cares about cross-encoder agreement
    /// should use the former.
    /// </para>
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct to send. </typeparam>
    /// <param name="port"> The listener's port. </param>
    /// <param name="payload"> The payload. </param>
    /// <param name="sysId"> Sending system id. </param>
    /// <param name="compId"> Sending component id. </param>
    internal static void SendMessage<T>(int port, in T payload, byte sysId = 1, byte compId = 1)
        where T : struct
    {
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        if (!MavlinkFrameWriter.TryWrite(in payload, frame, sysId, compId, sequence: 7, out int written))
        {
            throw new ArgumentException(
                $"{typeof(T).Name} is not a message in the compiled dialect.", nameof(payload));
        }

        using var sender = new UdpClient();
        sender.Send(frame[..written], new IPEndPoint(IPAddress.Loopback, port));
    }

    /// <summary>
    /// Sends arbitrary bytes as one datagram, for tests that need the reader to reject a frame.
    /// </summary>
    /// <param name="port"> The listener's port. </param>
    /// <param name="datagram"> The bytes to send, as they are. </param>
    internal static void SendRaw(int port, byte[] datagram)
    {
        using var sender = new UdpClient();
        sender.Send(datagram, datagram.Length, new IPEndPoint(IPAddress.Loopback, port));
    }

    internal static void SendFrom(int port, float roll, byte sysId, byte compId)
    {
        using var sender = new UdpClient();
        byte[] frame = AttitudeFrom(roll, sysId, compId);
        sender.Send(frame, frame.Length, new IPEndPoint(IPAddress.Loopback, port));
    }

    /// <summary>
    /// Sends one datagram and waits for <paramref name="arrived"/> to be signalled.
    /// </summary>
    /// <remarks>
    /// Preferred over <see cref="SendUntil"/> wherever the test later asserts that nothing *else*
    /// turns up. Resending leaves extra datagrams in flight, and one of those landing after the
    /// assertion window opens would fail the test for the wrong reason. A single send is safe here
    /// because the listener binds its socket inside its constructor, before the receive loop starts,
    /// so a datagram sent after construction cannot lose a race against the bind.
    /// </remarks>
    /// <param name="port"> The listener's port. </param>
    /// <param name="roll"> Payload value, used to tell one message from another. </param>
    /// <param name="arrived"> Signalled by the subscription under test. </param>
    /// <param name="sysId"> Sending system id. </param>
    /// <param name="compId"> Sending component id. </param>
    /// <returns> A task that completes once the message has been seen. </returns>
    /// <exception cref="TimeoutException"> Nothing arrived within <see cref="ArrivalBudget"/>. </exception>
    internal static async Task SendOnceAndWait(int port,
                                               float roll,
                                               TaskCompletionSource arrived,
                                               byte sysId = 1,
                                               byte compId = 1)
    {
        SendFrom(port, roll, sysId, compId);

        await arrived.Task.WaitAsync(ArrivalBudget, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Sends repeatedly until the awaited work completes, or the arrival budget runs out.
    /// </summary>
    /// <remarks>
    /// Re-tests the predicate before every sleep rather than after the send, which is what the
    /// earlier version did -- that put a fixed tick under every positive test in the suite even when
    /// the first datagram landed immediately.
    /// </remarks>
    /// <param name="port"> The listener's port. </param>
    /// <param name="roll"> Payload value, used to tell one message from another. </param>
    /// <param name="complete"> Polled; sending stops as soon as it returns true. </param>
    /// <param name="sysId"> Sending system id. </param>
    /// <param name="compId"> Sending component id. </param>
    /// <returns> A task that completes when the predicate does, or the budget expires. </returns>
    internal static async Task SendUntil(int port,
                                         float roll,
                                         Func<bool> complete,
                                         byte sysId = 1,
                                         byte compId = 1)
    {
        var deadline = DateTime.UtcNow + ArrivalBudget;

        while (DateTime.UtcNow < deadline)
        {
            SendFrom(port, roll, sysId, compId);

            // ~20ms between resends, checked every 2ms so a prompt delivery costs about that much.
            for (int i = 0; i < 10; i++)
            {
                if (complete())
                {
                    return;
                }

                await Task.Delay(2, TestContext.Current.CancellationToken);
            }
        }
    }
}
