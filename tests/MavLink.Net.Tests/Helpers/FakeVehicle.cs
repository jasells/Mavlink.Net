using MavLink.Net;
using MavLink.Net.Utilities;

namespace UnitTests;

/// <summary>
/// A synthetic PX4 vehicle over loopback UDP, shared by every unit test that needs something to
/// answer commands and parameter requests without PX4 SITL running.
/// </summary>
/// <remarks>
/// <para>
/// A real socket rather than a mock, for the same reason the <see cref="BroadcastListener"/> tests
/// use one: the behaviour under test is the ordering between subscribing, sending and receiving, and
/// a mock would only assert the ordering it was written to expect.
/// </para>
/// <para>
/// Two ways to use it:
/// <list type="bullet">
/// <item><description>
/// <c>new FakeVehicle(port, dropFirst)</c> owns its own <see cref="BroadcastListener"/> and
/// <see cref="MavCommander"/>, for tests of the command/ack layer on its own.
/// </description></item>
/// <item><description>
/// <see cref="StartControllerAsync"/> stands up a full <see cref="MavController"/> against the vehicle
/// and completes its handshake, for tests that go through the controller -- parameters, the
/// command side effects, anything the integration tests do against SITL.
/// </description></item>
/// </list>
/// </para>
/// <para>
/// What it does as a vehicle:
/// <list type="bullet">
/// <item><description>Heartbeats until the GCS side has heard it, so the listener learns where to send.</description></item>
/// <item><description>Acks COMMAND_LONG and COMMAND_INT, after optionally ignoring the first <see cref="DropFirst"/>.</description></item>
/// <item><description>Serves a parameter table: PARAM_REQUEST_READ (by name or index) and PARAM_SET.</description></item>
/// <item><description>
/// Runs <see cref="OnAcceptedCommandLong"/> for each COMMAND_LONG it accepts, so a test can give a
/// command a side effect (e.g. writing a parameter).
/// </description></item>
/// </list>
/// </para>
/// <para>
/// Every test must use its own port. See <see cref="Loopback"/> for why a clash fails silently.
/// </para>
/// </remarks>
public sealed class FakeVehicle : IAsyncDisposable
{
    /// <summary>A real PX4 parameter the table is seeded with.</summary>
    public const string QnhParameter = "SENS_BARO_QNH";

    /// <summary>Standard sea-level pressure, and the QNH the vehicle starts with.</summary>
    public const float DefaultQnhHpa = 1013.25f;

    /// <summary>
    /// Default per-attempt ack budget for an owned <see cref="Commander"/>. Loopback is immediate, so
    /// this only has to outlast scheduling jitter.
    /// </summary>
    public static readonly TimeSpan DefaultAttemptTimeout = TimeSpan.FromMilliseconds(75);

    /// <summary>The component the vehicle speaks as. PX4 answers on the autopilot component.</summary>
    public const byte VehicleComponent = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1;

    private readonly UdpClient _socket;
    private readonly CancellationTokenSource _canceller = new();
    private readonly Task _loop;
    private readonly Func<bool> _heard;
    private readonly MavCommander? _commander;
    private readonly BroadcastListener? _ownedListener;
    private readonly MAVLink.MavlinkParse _parse = new();

    // Every recorded collection below is guarded by this one lock.
    private readonly Lock _gate = new();
    private readonly List<byte> _confirmations = [];
    private readonly List<MAVLink.mavlink_command_long_t> _longCommands = [];
    private readonly List<MAVLink.mavlink_command_int_t> _intCommands = [];

    private int _commandsReceived;
    private int _paramReadsReceived;
    private int _paramSetsReceived;

    /// <summary>
    /// Initializes a new instance of the <see cref="FakeVehicle"/> class that owns its own listener
    /// and commander.
    /// </summary>
    /// <param name="listenerPort"> The listener's port. </param>
    /// <param name="dropFirst"> How many commands to ignore before acking. </param>
    /// <param name="heartbeatPeriod">
    /// Commander heartbeat interval. Null keeps the production default, which is too slow to watch
    /// several ticks of in a unit test.
    /// </param>
    public FakeVehicle(int listenerPort, int dropFirst, TimeSpan? heartbeatPeriod = null)
    {
        DropFirst = dropFirst;
        SystemId = 1;

        _ownedListener = new BroadcastListener(listenerPort);
        _commander = new MavCommander(_ownedListener, SystemId, VehicleComponent,
                                      heartbeatPeriod ?? GcsHeartbeat.DefaultPeriod)
        {
            DefaultTimeout = DefaultAttemptTimeout,
        };

        var listener = _ownedListener;
        _heard = () => listener.Peer is not null;

        // Ephemeral port: the vehicle's identity on the wire is its source endpoint, and that is
        // what the listener records as its Peer.
        _socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        _loop = Task.Run(() => RunAsync(new IPEndPoint(IPAddress.Loopback, listenerPort), _canceller.Token));
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FakeVehicle"/> class that answers somebody
    /// else's listener -- a <see cref="MavController"/>'s. Use <see cref="StartControllerAsync"/>.
    /// </summary>
    /// <param name="listenerPort"> The controller's port. </param>
    /// <param name="systemId"> The system id to announce as. </param>
    /// <param name="heard"> Heartbeating stops once this returns true. </param>
    private FakeVehicle(int listenerPort, byte systemId, Func<bool> heard)
    {
        SystemId = systemId;
        _heard = heard;

        _socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        _loop = Task.Run(() => RunAsync(new IPEndPoint(IPAddress.Loopback, listenerPort), _canceller.Token));
    }

    /// <summary>
    /// Stands up a <see cref="MavController"/> on <paramref name="port"/>, a fake vehicle answering
    /// it, and completes the handshake.
    /// </summary>
    /// <param name="port"> The controller's port, unique to the calling test. </param>
    /// <param name="systemId">
    /// The vehicle's system id. Deliberately not 1 by default, so a test proves the controller
    /// addresses the system it discovered rather than a hardcoded one.
    /// </param>
    /// <param name="attempts"> The controller's <see cref="MavController.Attempts"/>. </param>
    /// <param name="ackTimeout"> The controller's per-attempt <see cref="MavController.AckTimeout"/>. </param>
    /// <returns> The started controller and its vehicle. Dispose the returned session. </returns>
    public static async Task<FakeVehicleSession> StartControllerAsync(int port,
                                                                      byte systemId = 7,
                                                                      int attempts = 2,
                                                                      TimeSpan? ackTimeout = null)
    {
        var mav = new MavController(port)
        {
            SendHeartbeat = false,
            AckTimeout = ackTimeout ?? TimeSpan.FromMilliseconds(250),
            Attempts = attempts,
        };

        // Keyed on IsStarted rather than Peer: the controller may not have armed its heartbeat wait
        // when the first datagram lands, and a vehicle that stopped beating then would never be found.
        var vehicle = new FakeVehicle(port, systemId, () => mav.IsStarted);

        try
        {
            (await mav.StartAsync(TestContext.Current.CancellationToken))
                .ShouldBeTrue("the fake vehicle never completed the handshake");
        }
        catch
        {
            await vehicle.DisposeAsync();
            await mav.DisposeAsync();
            throw;
        }

        return new FakeVehicleSession(mav, vehicle);
    }

    /// <summary>Gets the system id the vehicle speaks as.</summary>
    public byte SystemId { get; }

    /// <summary>
    /// Gets the listener this vehicle owns. Only for a vehicle built with the public constructor.
    /// </summary>
    public BroadcastListener Listener
        => _ownedListener ?? throw new InvalidOperationException(
            "This vehicle answers a MavController; use the controller's Listener.");

    /// <summary>
    /// Gets the commander this vehicle owns. Only for a vehicle built with the public constructor.
    /// </summary>
    public MavCommander Commander
        => _commander ?? throw new InvalidOperationException(
            "This vehicle answers a MavController; use the controller's Commander.");

    /// <summary>Gets or sets how many commands to ignore before acking. Parameters are never dropped.</summary>
    public int DropFirst { get; set; }

    /// <summary>The command id to name in the ack. Defaults to whatever was asked for.</summary>
    public MAVLink.MAV_CMD? AckAs { get; init; }

    /// <summary>Answer the first command with IN_PROGRESS before the real result.</summary>
    public bool InProgressFirst { get; init; }

    /// <summary>
    /// Gets or sets the final result every command is acked with. Default ACCEPTED. A command that is
    /// not accepted changes no vehicle state.
    /// </summary>
    public MAVLink.MAV_RESULT CommandResult { get; set; } = MAVLink.MAV_RESULT.ACCEPTED;

    /// <summary>Gets or sets a value indicating whether PARAM_REQUEST_READ goes unanswered.</summary>
    public bool IgnoreParamReads { get; set; }

    /// <summary>
    /// Gets or sets the side effect of an accepted COMMAND_LONG, run before the ack is sent. None by
    /// default.
    /// </summary>
    public Action<FakeVehicle, MAVLink.mavlink_command_long_t>? OnAcceptedCommandLong { get; set; }

    /// <summary>The vehicle's parameter table. Seeded with <see cref="QnhParameter"/> at the default.</summary>
    public ConcurrentDictionary<string, float> Parameters { get; } = new()
    {
        [QnhParameter] = DefaultQnhHpa,
    };

    /// <summary>Gets the number of COMMAND_LONG and COMMAND_INT received, dropped or not.</summary>
    public int CommandsReceived => Volatile.Read(ref _commandsReceived);

    /// <summary>Gets the number of PARAM_REQUEST_READ received, answered or not.</summary>
    public int ParamReadsReceived => Volatile.Read(ref _paramReadsReceived);

    /// <summary>Gets the number of PARAM_SET received.</summary>
    public int ParamSetsReceived => Volatile.Read(ref _paramSetsReceived);

    /// <summary>The most recent COMMAND_LONG received, dropped or not.</summary>
    public MAVLink.mavlink_command_long_t? LastCommand
    {
        get
        {
            lock (_gate)
            {
                return _longCommands.Count == 0 ? null : _longCommands[^1];
            }
        }
    }

    /// <summary>The confirmation byte of every COMMAND_LONG received, in order.</summary>
    public IReadOnlyList<byte> Confirmations
    {
        get
        {
            lock (_gate)
            {
                return [.. _confirmations];
            }
        }
    }

    /// <summary>Every COMMAND_LONG received, in the order it arrived, dropped or not.</summary>
    public IReadOnlyList<MAVLink.mavlink_command_long_t> LongCommands
    {
        get
        {
            lock (_gate)
            {
                return [.. _longCommands];
            }
        }
    }

    /// <summary>Every COMMAND_INT received, in the order it arrived, dropped or not.</summary>
    public IReadOnlyList<MAVLink.mavlink_command_int_t> IntCommands
    {
        get
        {
            lock (_gate)
            {
                return [.. _intCommands];
            }
        }
    }

    /// <summary>Gets the vehicle's current QNH in hPa.</summary>
    public float Qnh => Parameters[QnhParameter];

    /// <summary>
    /// Completes once the owned listener has heard the vehicle and so knows where to send.
    /// </summary>
    /// <param name="token"> Abandons the wait. </param>
    /// <returns> A task that completes when the handshake is done. </returns>
    public async Task ReadyAsync(CancellationToken token)
    {
        // Polls rather than awaiting a heartbeat through NextAsync. The vehicle stops heartbeating
        // the moment it has been heard, so a subscription armed after that first datagram would wait
        // for a message that is never sent again.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);

        while (!_heard() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, token);
        }

        _heard().ShouldBeTrue("the fake vehicle never reached the listener over loopback");
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _canceller.CancelAsync();
        _socket.Dispose();

        try
        {
            await _loop.WaitAsync(TimeSpan.FromSeconds(1));
        }
        catch (Exception)
        {
            // Teardown only: the loop is cancelled and the socket is gone either way.
        }

        _canceller.Dispose();

        // Commander first: it does not own the listener, and its heartbeat sends on it.
        _commander?.Dispose();

        if (_ownedListener is not null)
        {
            await _ownedListener.DisposeAsync();
        }
    }

    private async Task RunAsync(IPEndPoint listenerEndpoint, CancellationToken token)
    {
        // Speak first, so the listener learns where to send. This is the same handshake the SITL
        // tests rely on, and it is why no address has to be configured anywhere.
        //
        // Repeated until it lands: loopback UDP drops, and the first datagram can race the
        // listener's bind. Mirrors the SendUntil idiom in Loopback.
        try
        {
            while (!token.IsCancellationRequested && !_heard())
            {
                await _socket.SendAsync(Heartbeat(), listenerEndpoint, token);
                await Task.Delay(20, token);
            }
        }
        catch (Exception)
        {
            return;
        }

        while (!token.IsCancellationRequested)
        {
            UdpReceiveResult received;

            try
            {
                received = await _socket.ReceiveAsync(token);
            }
            catch (Exception)
            {
                return;
            }

            if (MavlinkFrameReader.TryRead(received.Buffer, IPAddress.Loopback, DateTime.UtcNow,
                                           out var frame, out _) != MavlinkFrameStatus.Ok)
            {
                continue;
            }

            try
            {
                await HandleAsync(frame, received.RemoteEndPoint, token);
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task HandleAsync(MavlinkMessageFrame frame, IPEndPoint replyTo, CancellationToken token)
    {
        switch ((MAVLink.MAVLINK_MSG_ID)frame.MsgId)
        {
            case MAVLink.MAVLINK_MSG_ID.COMMAND_LONG:
                {
                    var command = frame.Payload<MAVLink.mavlink_command_long_t>();

                    lock (_gate)
                    {
                        _confirmations.Add(command.confirmation);
                        _longCommands.Add(command);
                    }

                    await AnswerCommandAsync(command.command, () => ApplyLong(command), replyTo, token);
                    break;
                }

            // COMMAND_INT is recorded separately rather than normalised into the COMMAND_LONG shape:
            // the point of the COMMAND_INT tests is that its payload survives a retry byte for byte,
            // which a lossy common view would hide.
            case MAVLink.MAVLINK_MSG_ID.COMMAND_INT:
                {
                    var command = frame.Payload<MAVLink.mavlink_command_int_t>();

                    lock (_gate)
                    {
                        _intCommands.Add(command);
                    }

                    await AnswerCommandAsync(command.command, static () => { }, replyTo, token);
                    break;
                }

            case MAVLink.MAVLINK_MSG_ID.PARAM_REQUEST_READ:
                {
                    Interlocked.Increment(ref _paramReadsReceived);

                    if (IgnoreParamReads)
                    {
                        break;
                    }

                    var request = frame.Payload<MAVLink.mavlink_param_request_read_t>();
                    string? name = request.param_index >= 0
                        ? OrderedNames().ElementAtOrDefault(request.param_index)
                        : request.param_id.DecodeAscii();

                    if (name is not null && Parameters.ContainsKey(name))
                    {
                        await SendParameterAsync(name, replyTo, token);
                    }

                    break;
                }

            case MAVLink.MAVLINK_MSG_ID.PARAM_SET:
                {
                    Interlocked.Increment(ref _paramSetsReceived);

                    var set = frame.Payload<MAVLink.mavlink_param_set_t>();
                    string? name = set.param_id.DecodeAscii();

                    if (!string.IsNullOrEmpty(name))
                    {
                        Parameters[name] = set.param_value;
                        await SendParameterAsync(name, replyTo, token);
                    }

                    break;
                }
        }
    }

    private async Task AnswerCommandAsync(ushort commandId, Action apply, IPEndPoint replyTo, CancellationToken token)
    {
        int seen = Interlocked.Increment(ref _commandsReceived);

        if (seen <= DropFirst)
        {
            return;
        }

        if (InProgressFirst && seen == 1)
        {
            // The real outcome follows the progress update, on the same attempt.
            await _socket.SendAsync(Ack(commandId, MAVLink.MAV_RESULT.IN_PROGRESS), replyTo, token);
        }

        var result = CommandResult;

        if (result == MAVLink.MAV_RESULT.ACCEPTED)
        {
            apply();
        }

        await _socket.SendAsync(Ack(commandId, result), replyTo, token);
    }

    private void ApplyLong(MAVLink.mavlink_command_long_t command)
    {
        OnAcceptedCommandLong?.Invoke(this, command);
    }

    private List<string> OrderedNames() => [.. Parameters.Keys.Order(StringComparer.Ordinal)];

    private async Task SendParameterAsync(string name, IPEndPoint replyTo, CancellationToken token)
    {
        var names = OrderedNames();

        var value = new MAVLink.mavlink_param_value_t
        {
            param_value = Parameters[name],
            param_type = (byte)MAVLink.MAV_PARAM_TYPE.REAL32,
            param_index = (ushort)names.IndexOf(name),
            param_count = (ushort)names.Count,
            param_id = new byte[Param.MaxIdLength],
        };
        name.EncodeAscii(value.param_id);

        byte[] packet = _parse.GenerateMAVLinkPacket20(
            MAVLink.MAVLINK_MSG_ID.PARAM_VALUE, value, false, SystemId, VehicleComponent);

        await _socket.SendAsync(packet, replyTo, token);
    }

    private byte[] Heartbeat()
        => _parse.GenerateMAVLinkPacket20(
            MAVLink.MAVLINK_MSG_ID.HEARTBEAT,
            new MAVLink.mavlink_heartbeat_t
            {
                type = (byte)MAVLink.MAV_TYPE.FIXED_WING,
                autopilot = (byte)MAVLink.MAV_AUTOPILOT.PX4,
                system_status = (byte)MAVLink.MAV_STATE.STANDBY,
                mavlink_version = 3,
            },
            false, SystemId, VehicleComponent);

    private byte[] Ack(ushort command, MAVLink.MAV_RESULT result)
        => _parse.GenerateMAVLinkPacket20(
            MAVLink.MAVLINK_MSG_ID.COMMAND_ACK,
            new MAVLink.mavlink_command_ack_t
            {
                command = AckAs is null ? command : (ushort)AckAs,
                result = (byte)result,
                target_system = 255,
                target_component = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
            },
            false, SystemId, VehicleComponent);
}

/// <summary>
/// A started <see cref="MavController"/> and the <see cref="FakeVehicle"/> answering it.
/// Disposing tears down the vehicle, then the controller.
/// </summary>
/// <param name="Mav"> The started controller. </param>
/// <param name="Vehicle"> The vehicle it is talking to. </param>
public sealed record FakeVehicleSession(MavController Mav, FakeVehicle Vehicle) : IAsyncDisposable
{
    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Vehicle.DisposeAsync();
        await Mav.DisposeAsync();
    }
}
