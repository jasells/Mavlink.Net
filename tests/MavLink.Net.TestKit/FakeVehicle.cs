using CommonMessageId = MavLink.Net.Dialects.Common.MessageId;
using MavLink.Net;
using MavLink.Net.Utilities;

namespace MavLink.Net.TestKit;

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
/// <item><description>
/// Heartbeats until the GCS side has heard it, so the listener learns where to send, or keeps
/// heartbeating every <see cref="HeartbeatInterval"/>. Reports the configurable <see cref="Autopilot"/>,
/// <see cref="VehicleType"/>, <see cref="BaseMode"/> and <see cref="CustomMode"/>.
/// </description></item>
/// <item><description>
/// Acks COMMAND_LONG and COMMAND_INT, after optionally ignoring the first <see cref="DropFirst"/>, with
/// <see cref="CommandResult"/> or a per-command <see cref="ResultFor"/>. An accepted
/// COMPONENT_ARM_DISARM sets or clears SAFETY_ARMED in <see cref="BaseMode"/>.
/// </description></item>
/// <item><description>Serves a parameter table: PARAM_REQUEST_READ (by name or index), PARAM_REQUEST_LIST and PARAM_SET.</description></item>
/// <item><description>
/// Runs the mission microservice for mission_type MISSION: uploads it drives by request (optionally
/// the legacy MISSION_REQUEST, optionally dropping items to force resends), download, MISSION_CLEAR_ALL
/// and MISSION_SET_CURRENT.
/// </description></item>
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
    /// Default per-attempt ack budget for an owned <see cref="Commander"/>.
    /// </summary>
    /// <remarks>
    /// Loopback is immediate, but the vehicle's receive loop and the listener's parser thread both have
    /// to be scheduled before an ack is seen, and a loaded CI agent can take far longer than a
    /// workstation to do that. At 75ms, an ack that should have arrived on the first attempt sometimes
    /// missed all three (CI, Windows). A ceiling, not a cost, for a vehicle that answers: the wait ends
    /// when the ack lands. Tests that expect silence should pass their own short timeout rather than
    /// pay this per attempt.
    /// </remarks>
    public static readonly TimeSpan DefaultAttemptTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>The component the vehicle speaks as. PX4 answers on the autopilot component.</summary>
    public const byte VehicleComponent = (byte)MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1;

    private readonly UdpClient _socket;
    private readonly CancellationTokenSource _canceller = new();
    private readonly Task _loop;
    private readonly Func<bool> _heard;
    private readonly MavCommander? _commander;
    private readonly BroadcastListener? _ownedListener;

    // Every recorded collection below is guarded by this one lock.
    private readonly Lock _gate = new();
    private readonly List<byte> _confirmations = [];
    private readonly List<mavlink_command_long_t> _longCommands = [];
    private readonly List<mavlink_command_int_t> _intCommands = [];

    private int _commandsReceived;
    private int _paramReadsReceived;
    private int _paramSetsReceived;
    private int _missionAcksReceived;
    private int _disposed;
    private int _missionClearsReceived;
    private int _missionCountsReceived;

    // Mission state, guarded by _gate. The upload fields track one transfer in progress.
    private readonly List<mavlink_mission_item_int_t> _mission = [];
    private readonly List<mavlink_mission_item_int_t> _upload = [];
    private int _uploadCount = -1;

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
    /// <param name="configure"> Applied before the vehicle first speaks, e.g. to set its autopilot type. </param>
    private FakeVehicle(int listenerPort, byte systemId, Func<bool> heard, Action<FakeVehicle>? configure)
    {
        SystemId = systemId;
        _heard = heard;
        configure?.Invoke(this);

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
    /// <param name="ackTimeout">
    /// The controller's per-attempt <see cref="MavController.AckTimeout"/>. Default 500ms: a ceiling for
    /// replies that are expected. A test that waits out silence should pass a short timeout to that call.
    /// </param>
    /// <param name="create">
    /// Builds the controller, e.g. a derived one; given the port and the default settings to apply.
    /// Null builds a plain <see cref="MavController"/>.
    /// </param>
    /// <param name="configure"> Configures the vehicle before it first speaks. </param>
    /// <returns> The started controller and its vehicle. Dispose the returned session. </returns>
    public static async Task<FakeVehicleSession> StartControllerAsync(int port,
                                                                      byte systemId = 7,
                                                                      int attempts = 2,
                                                                      TimeSpan? ackTimeout = null,
                                                                      Func<int, TimeSpan, int, MavController>? create = null,
                                                                      Action<FakeVehicle>? configure = null)
    {
        // Generous for the same reason as DefaultAttemptTimeout; tests of silence pass a short one.
        var timeout = ackTimeout ?? TimeSpan.FromMilliseconds(500);
        var mav = create?.Invoke(port, timeout, attempts) ?? new MavController(port)
        {
            SendHeartbeat = false,
            AckTimeout = timeout,
            Attempts = attempts,
        };

        // Keyed on IsStarted rather than Peer: the controller may not have armed its heartbeat wait
        // when the first datagram lands, and a vehicle that stopped beating then would never be found.
        var vehicle = new FakeVehicle(port, systemId, () => mav.IsStarted, configure);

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
    public MAV_CMD? AckAs { get; init; }

    /// <summary>Answer the first command with IN_PROGRESS before the real result.</summary>
    public bool InProgressFirst { get; init; }

    /// <summary>
    /// Gets or sets the final result every command is acked with. Default ACCEPTED. A command that is
    /// not accepted changes no vehicle state.
    /// </summary>
    public MAV_RESULT CommandResult { get; set; } = MAV_RESULT.ACCEPTED;

    /// <summary>Gets or sets a value indicating whether PARAM_REQUEST_READ goes unanswered.</summary>
    public bool IgnoreParamReads { get; set; }

    /// <summary>
    /// Gets or sets the parameter indices left out of the reply to PARAM_REQUEST_LIST, as if those
    /// PARAM_VALUE frames were lost. They are still served when requested by index. Set before the
    /// list is requested.
    /// </summary>
    public IReadOnlySet<int> OmitFromParamList { get; set; } = new HashSet<int>();

    /// <summary>
    /// Gets or sets the side effect of an accepted COMMAND_LONG, run before the ack is sent. None by
    /// default.
    /// </summary>
    public Action<FakeVehicle, mavlink_command_long_t>? OnAcceptedCommandLong { get; set; }

    /// <summary>
    /// Gets or sets a per-command result, consulted before <see cref="CommandResult"/>. Return null to
    /// fall back to it.
    /// </summary>
    public Func<ushort, MAV_RESULT?>? ResultFor { get; set; }

    // ---- heartbeat ----------------------------------------------------------------------------

    /// <summary>Gets or sets the autopilot the HEARTBEAT reports. Default PX4.</summary>
    public MAV_AUTOPILOT Autopilot { get; set; } = MAV_AUTOPILOT.PX4;

    /// <summary>Gets or sets the vehicle type the HEARTBEAT reports. Default fixed wing.</summary>
    public MAV_TYPE VehicleType { get; set; } = MAV_TYPE.FIXED_WING;

    /// <summary>
    /// Gets or sets the HEARTBEAT base_mode. An accepted COMPONENT_ARM_DISARM sets or clears
    /// SAFETY_ARMED here.
    /// </summary>
    public MAV_MODE_FLAG BaseMode { get; set; }

    /// <summary>Gets or sets the HEARTBEAT custom_mode.</summary>
    public uint CustomMode { get; set; }

    /// <summary>
    /// Gets or sets how often to keep heartbeating once heard. Null (default) stops once the GCS side
    /// has heard the vehicle, which is all the command and parameter tests need.
    /// </summary>
    public TimeSpan? HeartbeatInterval { get; set; }

    // ---- mission ------------------------------------------------------------------------------

    /// <summary>Gets the vehicle's stored mission (mission_type MISSION), in seq order.</summary>
    public IReadOnlyList<mavlink_mission_item_int_t> Mission
    {
        get
        {
            lock (_gate)
            {
                return [.. _mission];
            }
        }
    }

    /// <summary>Replaces the stored mission, e.g. to have something to download.</summary>
    /// <param name="items"> The items; their seq fields are renumbered by position. </param>
    public void SetMission(IEnumerable<mavlink_mission_item_int_t> items)
    {
        lock (_gate)
        {
            _mission.Clear();
            foreach (var item in items)
            {
                var copy = item;
                copy.seq = (ushort)_mission.Count;
                _mission.Add(copy);
            }
        }
    }

    /// <summary>Gets the item MISSION_SET_CURRENT last made current.</summary>
    public ushort CurrentSeq { get; private set; }

    /// <summary>Gets or sets whether upload requests use the deprecated MISSION_REQUEST instead of MISSION_REQUEST_INT.</summary>
    public bool UseLegacyMissionRequest { get; set; }

    /// <summary>Gets or sets how many MISSION_ITEM_INT frames to ignore during an upload, to force the GCS to resend.</summary>
    public int DropMissionItems { get; set; }

    /// <summary>
    /// Gets or sets whether the vehicle ignores every mission message from the GCS -- MISSION_COUNT,
    /// MISSION_REQUEST_LIST, MISSION_REQUEST_INT and MISSION_CLEAR_ALL -- as if the link were down in
    /// one direction. They are still counted.
    /// </summary>
    public bool IgnoreMissionMessages { get; set; }

    /// <summary>
    /// Gets or sets whether a download stalls after the count: MISSION_REQUEST_LIST is answered, but
    /// MISSION_REQUEST_INT never is.
    /// </summary>
    public bool IgnoreMissionItemRequests { get; set; }

    /// <summary>
    /// Gets or sets the seq the vehicle asks for first when an upload starts, instead of 0. A seq at or
    /// beyond the offered count models a vehicle that disagrees with the GCS about the count.
    /// </summary>
    public ushort? FirstMissionRequestSeq { get; set; }

    /// <summary>
    /// Gets or sets the target_system put in mission replies, instead of the GCS that asked: replies
    /// meant for another ground station on the same link.
    /// </summary>
    public byte? MissionReplyTargetSystem { get; set; }

    /// <summary>
    /// Gets or sets the mission_type put in mission replies. Default MISSION; FENCE or RALLY models
    /// traffic from a different mission transfer on the same link.
    /// </summary>
    public MAV_MISSION_TYPE MissionReplyType { get; set; } = MAV_MISSION_TYPE.MISSION;

    /// <summary>Gets the number of MISSION_ACK frames the GCS sent (it acks the end of a download).</summary>
    public int MissionAcksReceived => Volatile.Read(ref _missionAcksReceived);

    /// <summary>Gets the result in the last MISSION_ACK the GCS sent, or null if it has sent none.</summary>
    public MAV_MISSION_RESULT? LastMissionAckResult { get; private set; }

    /// <summary>Gets the number of MISSION_COUNT frames received (mission_type MISSION), answered or not.</summary>
    public int MissionCountsReceived => Volatile.Read(ref _missionCountsReceived);

    /// <summary>Gets the number of MISSION_CLEAR_ALL received.</summary>
    public int MissionClearsReceived => Volatile.Read(ref _missionClearsReceived);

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
    public mavlink_command_long_t? LastCommand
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
    public IReadOnlyList<mavlink_command_long_t> LongCommands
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
    public IReadOnlyList<mavlink_command_int_t> IntCommands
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
    /// <remarks>Idempotent, so a test can dispose explicitly inside an <c>await using</c>.</remarks>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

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

        if (HeartbeatInterval is { } every)
        {
            _ = Task.Run(() => StreamHeartbeatsAsync(listenerEndpoint, every, token), token);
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
        switch ((CommonMessageId)frame.MsgId)
        {
            case CommonMessageId.COMMAND_LONG:
                {
                    var command = frame.Payload<mavlink_command_long_t>();

                    lock (_gate)
                    {
                        _confirmations.Add(command.confirmation);
                        _longCommands.Add(command);
                    }

                    await AnswerCommandAsync((ushort)command.command, () => ApplyLong(command), replyTo, token);
                    break;
                }

            // COMMAND_INT is recorded separately rather than normalised into the COMMAND_LONG shape:
            // the point of the COMMAND_INT tests is that its payload survives a retry byte for byte,
            // which a lossy common view would hide.
            case CommonMessageId.COMMAND_INT:
                {
                    var command = frame.Payload<mavlink_command_int_t>();

                    lock (_gate)
                    {
                        _intCommands.Add(command);
                    }

                    await AnswerCommandAsync((ushort)command.command, static () => { }, replyTo, token);
                    break;
                }

            case CommonMessageId.PARAM_REQUEST_READ:
                {
                    Interlocked.Increment(ref _paramReadsReceived);

                    if (IgnoreParamReads)
                    {
                        break;
                    }

                    var request = frame.Payload<mavlink_param_request_read_t>();
                    string? name = request.param_index >= 0
                        ? OrderedNames().ElementAtOrDefault(request.param_index)
                        : request.param_id is { Length: > 0 } requested ? requested : null;

                    if (name is not null && Parameters.ContainsKey(name))
                    {
                        await SendParameterAsync(name, replyTo, token);
                    }

                    break;
                }

            case CommonMessageId.PARAM_SET:
                {
                    Interlocked.Increment(ref _paramSetsReceived);

                    var set = frame.Payload<mavlink_param_set_t>();
                    string? name = set.param_id;

                    if (!string.IsNullOrEmpty(name))
                    {
                        Parameters[name] = set.param_value;
                        await SendParameterAsync(name, replyTo, token);
                    }

                    break;
                }

            case CommonMessageId.PARAM_REQUEST_LIST:
                {
                    var names = OrderedNames();
                    for (int i = 0; i < names.Count; i++)
                    {
                        if (!OmitFromParamList.Contains(i))
                        {
                            await SendParameterAsync(names[i], replyTo, token);
                        }
                    }

                    break;
                }

            case CommonMessageId.MISSION_COUNT:
                {
                    var count = frame.Payload<mavlink_mission_count_t>();
                    if (count.mission_type != MAV_MISSION_TYPE.MISSION)
                    {
                        break;
                    }

                    Interlocked.Increment(ref _missionCountsReceived);
                    if (IgnoreMissionMessages)
                    {
                        break;
                    }

                    bool empty;
                    lock (_gate)
                    {
                        _upload.Clear();
                        _uploadCount = count.count;
                        empty = count.count == 0;
                        if (empty)
                        {
                            _mission.Clear();
                            _uploadCount = -1;
                        }
                    }

                    await (empty
                        ? SendAsync(MissionAck(frame.SystemId, MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED), replyTo, token)
                        : SendAsync(MissionRequest(frame.SystemId, FirstMissionRequestSeq ?? 0), replyTo, token));
                    break;
                }

            case CommonMessageId.MISSION_ITEM_INT:
                {
                    var item = frame.Payload<mavlink_mission_item_int_t>();
                    if (item.mission_type != MAV_MISSION_TYPE.MISSION)
                    {
                        break;
                    }

                    byte[]? reply = null;
                    lock (_gate)
                    {
                        if (_uploadCount < 0)
                        {
                            break;
                        }

                        if (DropMissionItems > 0)
                        {
                            DropMissionItems--;
                            break;
                        }

                        if (item.seq == _upload.Count)
                        {
                            _upload.Add(item);
                        }

                        if (_upload.Count == _uploadCount)
                        {
                            _mission.Clear();
                            _mission.AddRange(_upload);
                            _uploadCount = -1;
                            reply = MissionAck(frame.SystemId, MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED);
                        }
                        else
                        {
                            // A duplicate (the GCS resent) re-requests what is still missing.
                            reply = MissionRequest(frame.SystemId, (ushort)_upload.Count);
                        }
                    }

                    if (reply is not null)
                    {
                        await SendAsync(reply, replyTo, token);
                    }

                    break;
                }

            case CommonMessageId.MISSION_REQUEST_LIST:
                {
                    if (frame.Payload<mavlink_mission_request_list_t>().mission_type != MAV_MISSION_TYPE.MISSION
                        || IgnoreMissionMessages)
                    {
                        break;
                    }

                    int count;
                    lock (_gate)
                    {
                        count = _mission.Count;
                    }

                    await SendAsync(Frames.Encode(new mavlink_mission_count_t
                    {
                        target_system = MissionReplyTarget(frame.SystemId),
                        target_component = frame.ComponentId,
                        count = (ushort)count,
                        mission_type = MissionReplyType,
                    }, SystemId, VehicleComponent), replyTo, token);
                    break;
                }

            case CommonMessageId.MISSION_REQUEST_INT:
                {
                    if (IgnoreMissionMessages || IgnoreMissionItemRequests)
                    {
                        break;
                    }

                    var request = frame.Payload<mavlink_mission_request_int_t>();
                    mavlink_mission_item_int_t? item = null;
                    lock (_gate)
                    {
                        if (request.mission_type == MAV_MISSION_TYPE.MISSION && request.seq < _mission.Count)
                        {
                            item = _mission[request.seq];
                        }
                    }

                    if (item is { } found)
                    {
                        found.target_system = MissionReplyTarget(frame.SystemId);
                        found.target_component = frame.ComponentId;
                        found.mission_type = MissionReplyType;
                        await SendAsync(Frames.Encode(found, SystemId, VehicleComponent), replyTo, token);
                    }

                    break;
                }

            case CommonMessageId.MISSION_ACK:
                LastMissionAckResult = frame.Payload<mavlink_mission_ack_t>().type;
                Interlocked.Increment(ref _missionAcksReceived);
                break;

            case CommonMessageId.MISSION_CLEAR_ALL:
                {
                    if (frame.Payload<mavlink_mission_clear_all_t>().mission_type != MAV_MISSION_TYPE.MISSION)
                    {
                        break;
                    }

                    Interlocked.Increment(ref _missionClearsReceived);
                    if (IgnoreMissionMessages)
                    {
                        break;
                    }

                    lock (_gate)
                    {
                        _mission.Clear();
                    }

                    await SendAsync(MissionAck(frame.SystemId, MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED), replyTo, token);
                    break;
                }

            case CommonMessageId.MISSION_SET_CURRENT:
                {
                    ushort seq = frame.Payload<mavlink_mission_set_current_t>().seq;
                    bool valid;
                    lock (_gate)
                    {
                        valid = seq < _mission.Count;
                    }

                    if (valid)
                    {
                        CurrentSeq = seq;
                        await SendAsync(Frames.Encode(new mavlink_mission_current_t { seq = seq }, SystemId, VehicleComponent), replyTo, token);
                    }

                    break;
                }
        }
    }

    private Task SendAsync(byte[] frame, IPEndPoint to, CancellationToken token)
        => _socket.SendAsync(frame, to, token).AsTask();

    // Who a mission reply is addressed to: the GCS that asked, unless MissionReplyTargetSystem says otherwise.
    private byte MissionReplyTarget(byte gcsSystem) => MissionReplyTargetSystem ?? gcsSystem;

    private byte[] MissionAck(byte gcsSystem, MAV_MISSION_RESULT result)
        => Frames.Encode(new mavlink_mission_ack_t
        {
            target_system = MissionReplyTarget(gcsSystem),
            target_component = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
            type = result,
            mission_type = MissionReplyType,
        }, SystemId, VehicleComponent);

    private byte[] MissionRequest(byte gcsSystem, ushort seq)
    {
#pragma warning disable CS0618 // the deprecated request is the point of UseLegacyMissionRequest
        return UseLegacyMissionRequest
            ? Frames.Encode(new mavlink_mission_request_t
            {
                target_system = MissionReplyTarget(gcsSystem),
                target_component = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
                seq = seq,
                mission_type = MissionReplyType,
            }, SystemId, VehicleComponent)
#pragma warning restore CS0618
            : Frames.Encode(new mavlink_mission_request_int_t
            {
                target_system = MissionReplyTarget(gcsSystem),
                target_component = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
                seq = seq,
                mission_type = MissionReplyType,
            }, SystemId, VehicleComponent);
    }

    private async Task StreamHeartbeatsAsync(IPEndPoint listenerEndpoint, TimeSpan every, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await _socket.SendAsync(Heartbeat(), listenerEndpoint, token);
                await Task.Delay(every, token);
            }
        }
        catch (Exception)
        {
            // Teardown: cancelled, or the socket is gone.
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
            await _socket.SendAsync(Ack(commandId, MAV_RESULT.IN_PROGRESS), replyTo, token);
        }

        var result = ResultFor?.Invoke(commandId) ?? CommandResult;

        if (result == MAV_RESULT.ACCEPTED)
        {
            apply();
        }

        await _socket.SendAsync(Ack(commandId, result), replyTo, token);
    }

    private void ApplyLong(mavlink_command_long_t command)
    {
        if (command.command == MAV_CMD.COMPONENT_ARM_DISARM)
        {
            BaseMode = command.param1 >= 0.5f
                ? BaseMode | MAV_MODE_FLAG.SAFETY_ARMED
                : BaseMode & ~MAV_MODE_FLAG.SAFETY_ARMED;
        }

        OnAcceptedCommandLong?.Invoke(this, command);
    }

    private List<string> OrderedNames() => [.. Parameters.Keys.Order(StringComparer.Ordinal)];

    private async Task SendParameterAsync(string name, IPEndPoint replyTo, CancellationToken token)
    {
        var names = OrderedNames();

        var value = new mavlink_param_value_t
        {
            param_value = Parameters[name],
            param_type = MAV_PARAM_TYPE.REAL32,
            param_index = (ushort)names.IndexOf(name),
            param_count = (ushort)names.Count,
            param_id = name,
        };

        byte[] packet = Frames.Encode(value, SystemId, VehicleComponent);

        await _socket.SendAsync(packet, replyTo, token);
    }

    private byte[] Heartbeat()
        => Frames.Encode(new mavlink_heartbeat_t
            {
                type = VehicleType,
                autopilot = Autopilot,
                base_mode = BaseMode,
                custom_mode = CustomMode,
                system_status = MAV_STATE.STANDBY,
                mavlink_version = 3,
            }, SystemId, VehicleComponent);

    private byte[] Ack(ushort command, MAV_RESULT result)
        => Frames.Encode(new mavlink_command_ack_t
            {
                command = AckAs ?? (MAV_CMD)command,
                result = result,
                target_system = 255,
                target_component = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER,
            }, SystemId, VehicleComponent);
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
