namespace MavLink.Net;

public interface IGcsHeartbeat1
{
    int Failures { get; }
    int Sent { get; }

    static abstract GcsHeartbeat Start(BroadcastListener listener, TimeSpan? period = null);
    void Dispose();
}

/// <summary>
/// Announces this endpoint as a ground station with a periodic HEARTBEAT, the way any GCS does.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="MavCommander"/> runs one of these for its whole lifetime. Start one directly only when
/// talking to the vehicle without a commander.
/// </para>
/// <para>
/// PX4 judges its data link solely by HEARTBEATs of type GCS from another system id
/// (mavlink_receiver.cpp, handle_message_heartbeat). Commands, acks and the vehicle's own stream do
/// not count. Without this the vehicle declares "All data links lost" COM_DL_LOSS_T seconds after the
/// last GCS heartbeat and, with NAV_DLL_ACT set as it is in SITL, enters a failsafe whose navigation
/// mode replaces the commanded one in its own HEARTBEAT. That is how a mode change can be
/// acknowledged and logged as activated, yet never be reported.
/// </para>
/// <para>
/// Ticks before <see cref="BroadcastListener.Peer"/> is known are skipped rather than failed, so this
/// can be started before the handshake. Send failures are counted, never thrown: they would surface
/// on a timer thread, where an unhandled exception ends the process.
/// </para>
/// </remarks>
public sealed class GcsHeartbeat : IDisposable, IGcsHeartbeat1
{
    /// <summary>The rate MAVLink expects of a GCS, and what PX4's timeouts are tuned for.</summary>
    public static readonly TimeSpan DefaultPeriod = TimeSpan.FromSeconds(1);

    private GcsHeartbeat(BroadcastListener listener, TimeSpan period)
    {
        _listener = listener;

        // Due immediately: the vehicle should see a GCS as soon as there is somewhere to send.
        _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, period);
    }

    /// <summary>Gets how many heartbeats have gone out.</summary>
    public int Sent => Volatile.Read(ref _sent);

    /// <summary>Gets how many sends failed at the socket.</summary>
    public int Failures => Volatile.Read(ref _failures);

    /// <summary>
    /// Starts sending a GCS HEARTBEAT to the listener's peer until disposed.
    /// </summary>
    /// <param name="listener"> The transport. Not owned. Dispose this first. </param>
    /// <param name="period"> Interval between heartbeats. Defaults to <see cref="DefaultPeriod"/>. </param>
    /// <returns> The running heartbeat; dispose to stop it. </returns>
    public static GcsHeartbeat Start(BroadcastListener listener, TimeSpan? period = null)
    {
        ArgumentNullException.ThrowIfNull(listener);

        var interval = period ?? DefaultPeriod;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero, nameof(period));

        return new GcsHeartbeat(listener, interval);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Waits for an in-flight tick, so nothing is sent on the listener after this returns.
        using var done = new ManualResetEvent(false);
        if (_timer.Dispose(done))
        {
            done.WaitOne();
        }
    }

    private void Tick()
    {
        if (_listener.Peer is null)
        {
            return;
        }

        try
        {
            _listener.Send(in Heartbeat);
            Interlocked.Increment(ref _sent);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            Interlocked.Increment(ref _failures);
        }
    }

    private static readonly MAVLink.mavlink_heartbeat_t Heartbeat = new()
    {
        type = (byte)MAVLink.MAV_TYPE.GCS,
        autopilot = (byte)MAVLink.MAV_AUTOPILOT.INVALID,
        system_status = (byte)MAVLink.MAV_STATE.ACTIVE,
        mavlink_version = 3,
    };

    private readonly BroadcastListener _listener;
    private readonly Timer _timer;
    private int _sent;
    private int _failures;
}
