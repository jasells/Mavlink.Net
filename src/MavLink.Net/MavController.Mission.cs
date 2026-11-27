using MavLink.Net.Utilities;

namespace MavLink.Net;

public interface IMavControllerMission
{
    TimeSpan AckTimeout { get; init; }
    int Attempts { get; init; }
    IObservable<MavlinkMessage<mavlink_attitude_t>> AttitudeRx { get; }
    IReadOnlyDictionary<string, Parameter> CachedParameters { get; }
    MavCommander? Commander { get; }
    IObservable<MavException> Errors { get; }
    TimeSpan HandshakeTimeout { get; init; }
    IObservable<MavlinkMessage<mavlink_heartbeat_t>> HeartbeatRx { get; }
    bool IsStarted { get; }
    BroadcastListener Listener { get; }
    IObservable<MavlinkMessage<mavlink_param_value_t>> ParameterRx { get; }
    bool SendHeartbeat { get; init; }
    IObservable<MavlinkMessage<mavlink_statustext_t>> StatusTextRx { get; }
    IObservable<MavlinkMessage<mavlink_sys_status_t>> SystemStatusRx { get; }
    byte TargetComponent { get; init; }
    byte? TargetSystem { get; }

    void Dispose();
    ValueTask DisposeAsync();
    Task<IReadOnlyList<MissionItem>?> DownloadMissionAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<ParameterOutcome> GetParameterAsync(string name, bool forceRefresh = false, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, Parameter>> LoadAllParametersAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<bool> SetCurrentMissionItemAsync(ushort seq, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<ParameterOutcome> SetParameterAsync(string name, float value, MAV_PARAM_TYPE type, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<bool> StartAsync(CancellationToken cancellationToken = default);
    bool TryGetParameter(string name, [MaybeNullWhen(false)] out Parameter value);
    Task<MissionOutcome> UploadMissionAsync(IReadOnlyList<MissionItem> items, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<MAV_MISSION_RESULT?> ClearMissionAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Mission upload, download and set-current: the MAVLink mission microservice for
/// <c>mission_type</c> MISSION.
/// </summary>
/// <remarks>
/// <para>
/// Not built on <see cref="MavCommander"/>. A mission transfer is not one command and one
/// COMMAND_ACK; the vehicle drives it, asking for each item by seq, and ends it with MISSION_ACK. So
/// these follow the request/response style of the parameter methods instead, with the same rules:
/// every wait is armed before the frame that provokes the reply is sent, a silent wait is retried up
/// to <see cref="Attempts"/> times, and a timeout is reported in the result rather than thrown.
/// </para>
/// <para>
/// Upload sequence, as QGroundControl and the MAVLink spec do it:
/// </para>
/// <code>
/// GCS  MISSION_COUNT(n)        ->
///      &lt;- MISSION_REQUEST_INT(0)  vehicle
/// GCS  MISSION_ITEM_INT(0)     ->
///      ...                          (repeats for 1 .. n-1, any order, repeats allowed)
///      &lt;- MISSION_ACK(result)     vehicle
/// </code>
/// </remarks>
public partial class MavController : IMavControllerMission
{
    #region upload

    /// <summary>
    /// Replaces the vehicle's mission with <paramref name="items"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Answers each request by the seq it names rather than walking a counter, because the vehicle may
    /// ask for the same item twice when an item frame is lost. A legacy MISSION_REQUEST is answered the
    /// same way as MISSION_REQUEST_INT.
    /// </para>
    /// <para>
    /// If a wait goes silent, the last frame sent is sent again: MISSION_COUNT before any request has
    /// arrived, otherwise the last item. After <see cref="Attempts"/> silent waits in a row the upload
    /// is abandoned with a null <see cref="MissionOutcome.Result"/>.
    /// </para>
    /// <para>
    /// The items' own <see cref="MissionItem.Seq"/> values are ignored; position in the list is the seq.
    /// An empty list clears the mission, which the vehicle acknowledges straight away.
    /// </para>
    /// </remarks>
    /// <param name="items"> The mission, in order. </param>
    /// <param name="timeout"> Per-wait budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the upload. </param>
    /// <returns> The MISSION_ACK result, or that the vehicle went silent. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public async Task<MissionOutcome> UploadMissionAsync(IReadOnlyList<MissionItem> items,
                                                         TimeSpan? timeout = null,
                                                         CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        RequireStarted();

        if (items.Count > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(items), $"A mission holds at most {ushort.MaxValue} items.");
        }

        var perAttempt = timeout ?? AckTimeout;
        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        long started = Stopwatch.GetTimestamp();
        byte target = TargetSystem!.Value;
        int count = items.Count;
        int attempts = Math.Max(Attempts, 1);

        var requested = new List<int>();
        int sends = 0;
        int resends = 0;
        int silent = 0;

        var countMsg = new mavlink_mission_count_t
        {
            target_system = target,
            target_component = TargetComponent,
            count = (ushort)count,
            mission_type = MAV_MISSION_TYPE.MISSION,
        };

        Action sendLast = () => Listener.Send(in countMsg);
        var replies = UploadReplies(target);

        while (true)
        {
            var next = NextAsync(replies, perAttempt, cancellationToken);

            try
            {
                sendLast();
                sends++;
            }
            catch
            {
                AbandonedTask.Observe(next);
                throw;
            }

            var reply = await next.ConfigureAwait(false);

            if (reply is null)
            {
                if (++silent >= attempts)
                {
                    return Outcome(null);
                }

                resends++;
                continue;
            }

            silent = 0;

            if (reply.Ack is { } result)
            {
                return Outcome(result);
            }

            int seq = reply.Seq;
            requested.Add(seq);

            if (seq >= count)
            {
                // Asking for an item that was never offered: the vehicle and this side disagree about the
                // count. Tell it to stop rather than leave it waiting, and report the mismatch.
                SendMissionAck(target, MAV_MISSION_RESULT.MAV_MISSION_INVALID_SEQUENCE);
                return Outcome(MAV_MISSION_RESULT.MAV_MISSION_INVALID_SEQUENCE);
            }

            var wire = TransformUploadItem(items[seq], (ushort)seq).ToWire(target, TargetComponent);
            wire.seq = (ushort)seq;
            sendLast = () => Listener.Send(in wire);
        }

        MissionOutcome Outcome(MAV_MISSION_RESULT? result)
            => new(count, result, requested, sends, resends, Stopwatch.GetElapsedTime(started));
    }

    /// <summary>
    /// What the vehicle can say next during an upload: a request for an item, or the final ack.
    /// </summary>
    private IObservable<MissionReply> UploadReplies(byte target)
    {
        byte me = Listener.SystemId;

        var requestInt = Listener.FilterByType<mavlink_mission_request_int_t>(target, componentId: null)
            .Where(m => m.Payload.mission_type == MAV_MISSION_TYPE.MISSION && m.Payload.target_system == me)
            .Select(m => new MissionReply(m.Payload.seq, null));

        // MISSION_REQUEST is deprecated in favour of MISSION_REQUEST_INT, but vehicles still send it,
        // and the reply is the same MISSION_ITEM_INT either way.
#pragma warning disable CS0618
        var requestLegacy = Listener.FilterByType<mavlink_mission_request_t>(target, componentId: null)
#pragma warning restore CS0618
            .Where(m => m.Payload.mission_type == MAV_MISSION_TYPE.MISSION && m.Payload.target_system == me)
            .Select(m => new MissionReply(m.Payload.seq, null));

        var ack = Listener.FilterByType<mavlink_mission_ack_t>(target, componentId: null)
            .Where(m => m.Payload.mission_type == MAV_MISSION_TYPE.MISSION && m.Payload.target_system == me)
            .Select(m => new MissionReply(0, m.Payload.type));

        return Observable.Merge(requestInt, requestLegacy, ack);
    }

    /// <summary>One upload reply: <see cref="Ack"/> set for MISSION_ACK, otherwise a request for <see cref="Seq"/>.</summary>
    private sealed record MissionReply(int Seq, MAV_MISSION_RESULT? Ack);
    #endregion

    #region set current

    /// <summary>
    /// Makes <paramref name="seq"/> the item the vehicle will fly next, and waits for it to say so.
    /// </summary>
    /// <remarks>
    /// <para>
    /// MISSION_SET_CURRENT has no ack of its own. The confirmation is a MISSION_CURRENT reporting
    /// <paramref name="seq"/>, which PX4 sends on change and also streams.
    /// </para>
    /// <para>
    /// Because it streams, a vehicle already at <paramref name="seq"/> confirms immediately. That is the
    /// right answer to "is it set?" but proves nothing about whether this message was acted on.
    /// </para>
    /// </remarks>
    /// <param name="seq"> The item to make current. </param>
    /// <param name="timeout"> Per-attempt budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> True once the vehicle reports <paramref name="seq"/> as current. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public async Task<bool> SetCurrentMissionItemAsync(ushort seq,
                                                       TimeSpan? timeout = null,
                                                       CancellationToken cancellationToken = default)
    {
        RequireStarted();

        var perAttempt = timeout ?? AckTimeout;
        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        byte target = TargetSystem!.Value;

        var set = new mavlink_mission_set_current_t
        {
            target_system = target,
            target_component = TargetComponent,
            seq = seq,
        };

        var current = Listener.FilterByType<mavlink_mission_current_t>(target, componentId: null)
            .Where(m => m.Payload.seq == seq)
            .Select(m => m.Payload.seq);

        var (confirmed, _, _) = await RequestReplyAsync(current, () => Listener.Send(in set), perAttempt, cancellationToken)
            .ConfigureAwait(false);

        return confirmed;
    }
    #endregion

    #region download

    /// <summary>
    /// Reads the vehicle's whole mission back.
    /// </summary>
    /// <remarks>
    /// MISSION_REQUEST_LIST, then MISSION_REQUEST_INT for each seq in turn, each retried up to
    /// <see cref="Attempts"/> times, then a MISSION_ACK to close the transfer. The ack is sent even for
    /// an empty mission, as the protocol requires.
    /// </remarks>
    /// <param name="timeout"> Per-request budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the download. </param>
    /// <returns> The items in seq order, or null if any request went unanswered. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public async Task<IReadOnlyList<MissionItem>?> DownloadMissionAsync(TimeSpan? timeout = null,
                                                                       CancellationToken cancellationToken = default)
    {
        RequireStarted();

        var perAttempt = timeout ?? AckTimeout;
        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        byte target = TargetSystem!.Value;
        byte me = Listener.SystemId;

        var list = new mavlink_mission_request_list_t
        {
            target_system = target,
            target_component = TargetComponent,
            mission_type = MAV_MISSION_TYPE.MISSION,
        };

        var counts = Listener.FilterByType<mavlink_mission_count_t>(target, componentId: null)
            .Where(m => m.Payload.mission_type == MAV_MISSION_TYPE.MISSION && m.Payload.target_system == me)
            .Select(m => (int)m.Payload.count);

        var (gotCount, count, _) = await RequestReplyAsync(counts, () => Listener.Send(in list), perAttempt, cancellationToken)
            .ConfigureAwait(false);

        if (!gotCount)
        {
            return null;
        }

        var items = new List<MissionItem>(count);

        for (ushort seq = 0; seq < count; seq++)
        {
            ushort wanted = seq;

            var request = new mavlink_mission_request_int_t
            {
                target_system = target,
                target_component = TargetComponent,
                seq = wanted,
                mission_type = MAV_MISSION_TYPE.MISSION,
            };

            var replies = Listener.FilterByType<mavlink_mission_item_int_t>(target, componentId: null)
                .Where(m => m.Payload.mission_type == MAV_MISSION_TYPE.MISSION
                            && m.Payload.target_system == me
                            && m.Payload.seq == wanted)
                .Select(m => MissionItem.FromWire(m.Payload));

            var (gotItem, item, _) = await RequestReplyAsync(replies, () => Listener.Send(in request), perAttempt, cancellationToken)
                .ConfigureAwait(false);

            if (!gotItem)
            {
                return null;
            }

            items.Add(item);
        }

        SendMissionAck(target, MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED);

        return OnMissionDownloaded(items);
    }
    #endregion

    #region clear

    /// <summary>
    /// Removes the vehicle's mission (MISSION_CLEAR_ALL) and waits for its MISSION_ACK.
    /// </summary>
    /// <remarks>
    /// The explicit form of clearing. Uploading an empty list does the same through MISSION_COUNT(0);
    /// this is the message the protocol defines for it, and the one ArduPilot documents.
    /// </remarks>
    /// <param name="timeout"> Per-attempt budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The MISSION_ACK result, or null if no ack arrived. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public async Task<MAV_MISSION_RESULT?> ClearMissionAsync(TimeSpan? timeout = null,
                                                             CancellationToken cancellationToken = default)
    {
        RequireStarted();

        var perAttempt = timeout ?? AckTimeout;
        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        byte target = TargetSystem!.Value;
        byte me = Listener.SystemId;

        var clear = new mavlink_mission_clear_all_t
        {
            target_system = target,
            target_component = TargetComponent,
            mission_type = MAV_MISSION_TYPE.MISSION,
        };

        // Matched on mission_type, not on the result field -- the legacy controller compared the
        // result with the mission type and so only ever matched by accident.
        var acks = Listener.FilterByType<mavlink_mission_ack_t>(target, componentId: null)
            .Where(m => m.Payload.mission_type == MAV_MISSION_TYPE.MISSION && m.Payload.target_system == me)
            .Select(m => m.Payload.type);

        var (received, result, _) = await RequestReplyAsync(acks, () => Listener.Send(in clear), perAttempt, cancellationToken)
            .ConfigureAwait(false);

        return received ? result : null;
    }
    #endregion

    #region extension points

    /// <summary>
    /// Adjusts an item just before it is uploaded. The base returns it unchanged.
    /// </summary>
    /// <remarks>
    /// For autopilot conventions the caller should not have to know, e.g. ArduPilot treating seq 0 as
    /// the home position. Called once per request, so it may be called more than once for an item
    /// the vehicle asks for twice; keep it a pure function of its arguments.
    /// </remarks>
    /// <param name="item"> The caller's item. </param>
    /// <param name="seq"> Its position in the upload, which is the seq sent. </param>
    /// <returns> The item to send. </returns>
    protected virtual MissionItem TransformUploadItem(MissionItem item, ushort seq) => item;

    /// <summary>
    /// Adjusts a complete downloaded mission before it is returned. The base returns it unchanged.
    /// </summary>
    /// <remarks>The download counterpart of <see cref="TransformUploadItem"/>.</remarks>
    /// <param name="items"> The items as the vehicle sent them, in seq order. </param>
    /// <returns> The mission to return. </returns>
    protected virtual IReadOnlyList<MissionItem> OnMissionDownloaded(IReadOnlyList<MissionItem> items) => items;
    #endregion

    #region helpers

    private void SendMissionAck(byte target, MAV_MISSION_RESULT result)
    {
        var ack = new mavlink_mission_ack_t
        {
            target_system = target,
            target_component = TargetComponent,
            type = result,
            mission_type = MAV_MISSION_TYPE.MISSION,
        };

        Listener.Send(in ack);
    }

    /// <summary>
    /// Sends, waits for the first matching reply, and retries on silence up to <see cref="Attempts"/>.
    /// </summary>
    /// <remarks>The wait is armed before each send; see <see cref="MavCommander"/> for why.</remarks>
    private async Task<(bool Received, T Value, int Attempt)> RequestReplyAsync<T>(IObservable<T> replies,
                                                                    Action send,
                                                                    TimeSpan perAttempt,
                                                                    CancellationToken cancellationToken)
    {
        for (int attempt = 1; attempt <= Math.Max(Attempts, 1); attempt++)
        {
            var wait = NextAsync(replies.Select(static v => new Box<T>(v)), perAttempt, cancellationToken);

            try
            {
                send();
            }
            catch
            {
                AbandonedTask.Observe(wait);
                throw;
            }

            if (await wait.ConfigureAwait(false) is { } box)
            {
                return (true, box.Value, attempt);
            }
        }

        return (false, default!, 0);
    }

    /// <summary>
    /// The first element of <paramref name="source"/>, or null on timeout or listener disposal.
    /// </summary>
    /// <remarks>
    /// Subscribes before returning -- an async method runs synchronously up to its first await -- so a
    /// caller can start this, then send, and not miss a fast reply.
    /// </remarks>
    private async Task<T?> NextAsync<T>(IObservable<T> source, TimeSpan timeout, CancellationToken cancellationToken)
        where T : class
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            return await source.FirstAsync().ToTask(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (InvalidOperationException) when (Listener.IsDisposed)
        {
            return null;
        }
    }

    /// <summary>Lets a value-type reply ride through a null-means-timeout wait.</summary>
    private sealed record Box<T>(T Value);

    /// <summary>The guard for every mission operation: not disposed, and a vehicle to address.</summary>
    private void RequireStarted()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!IsStarted)
        {
            throw new InvalidOperationException(
                "No vehicle has been discovered yet, so there is nothing to send a mission to. "
                + $"Call {nameof(StartAsync)} first.");
        }
    }
    #endregion
}
