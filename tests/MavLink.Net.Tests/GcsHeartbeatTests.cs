using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Offline checks for the GCS keep-alive, against a synthetic vehicle over loopback.
/// </summary>
/// <remarks>
/// Ports count up from <see cref="BasePort"/>, clear of the other classes' bands. See
/// <see cref="Loopback"/> for why a clash here would fail silently.
/// </remarks>
public class GcsHeartbeatTests
{
    private const int BasePort = 21100;

    // Fast enough that a few ticks fit comfortably inside the arrival budget.
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(20);

    [Fact]
    public async Task Start_SendsRepeatedGcsHeartbeatsToThePeer()
    {
        using var listener = new BroadcastListener(BasePort);
        using var vehicle = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

        // Speak first, so the listener learns where the vehicle is.
        await SendUntilPeerKnownAsync(vehicle, listener, BasePort);

        using var gcs = GcsHeartbeat.Start(listener, Period);

        var heartbeats = new List<(byte SysId, MAVLink.mavlink_heartbeat_t Payload)>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(Loopback.ArrivalBudget);

        while (heartbeats.Count < 3)
        {
            var received = await vehicle.ReceiveAsync(deadline.Token);

            if (MavlinkFrameReader.TryRead(received.Buffer, IPAddress.Loopback, DateTime.UtcNow,
                                           out var frame, out _) == MavlinkFrameStatus.Ok
                && frame.MsgId == (uint)MAVLink.MAVLINK_MSG_ID.HEARTBEAT)
            {
                heartbeats.Add((frame.SystemId, frame.Payload<MAVLink.mavlink_heartbeat_t>()));
            }
        }

        // PX4 ignores a heartbeat unless it is type GCS and from a system id other than its own.
        heartbeats.ShouldAllBe(h => h.Payload.type == (byte)MAVLink.MAV_TYPE.GCS);
        heartbeats.ShouldAllBe(h => h.SysId == listener.SystemId);
        gcs.Failures.ShouldBe(0);
    }

    [Fact]
    public async Task Start_WaitsQuietlyUntilThePeerIsKnown()
    {
        using var listener = new BroadcastListener(BasePort + 1);

        using var gcs = GcsHeartbeat.Start(listener, Period);

        // Several ticks with nowhere to send: each should be skipped, none should throw.
        await Task.Delay(Period * 5, TestContext.Current.CancellationToken);

        gcs.Sent.ShouldBe(0);
        gcs.Failures.ShouldBe(0);
    }

    [Fact]
    public async Task Dispose_StopsSending()
    {
        using var listener = new BroadcastListener(BasePort + 2);
        using var vehicle = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

        await SendUntilPeerKnownAsync(vehicle, listener, BasePort + 2);

        var gcs = GcsHeartbeat.Start(listener, Period);
        await Task.Delay(Period * 3, TestContext.Current.CancellationToken);
        gcs.Dispose();

        int sentAtDispose = gcs.Sent;
        await Task.Delay(Period * 5, TestContext.Current.CancellationToken);

        gcs.Sent.ShouldBe(sentAtDispose, "no tick may run after Dispose returns");
    }

    private static async Task SendUntilPeerKnownAsync(UdpClient vehicle, BroadcastListener listener, int port)
    {
        byte[] frame = Loopback.AttitudeFrom(0.1f, sysId: 1, compId: 1);
        var deadline = DateTime.UtcNow + Loopback.ArrivalBudget;

        while (listener.Peer is null && DateTime.UtcNow < deadline)
        {
            await vehicle.SendAsync(frame, new IPEndPoint(IPAddress.Loopback, port), TestContext.Current.CancellationToken);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        listener.Peer.ShouldNotBeNull("the fake vehicle never reached the listener over loopback");
    }
}
