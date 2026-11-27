using MavLink.Net.Utilities;
namespace MavLink.Net;

public interface IMavCommander
{
    int Attempts { get; set; }
    TimeSpan DefaultTimeout { get; set; }
    GcsHeartbeat? Heartbeat { get; }
    byte TargetComponent { get; }
    byte TargetSystem { get; }

    void Dispose();
    Task<MessageRequestOutcome> RequestMessageAsync(uint messageId, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<MessageRequestOutcome<T>> RequestMessageAsync<T>(TimeSpan? timeout = null, CancellationToken cancellationToken = default) where T : struct, IMavlinkMessage<T>;
    Task<CommandOutcome> SendCommandAsync(MAV_CMD cmdId, mavlink_command_int_t command, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<CommandOutcome> SendCommandAsync(MAV_CMD cmdId, mavlink_command_long_t command, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<CommandOutcome> SendCommandAsync(ushort commandId, mavlink_command_long_t command, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<CommandOutcome> SendCommandAsync(ushort commandId, mavlink_command_int_t command, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<CommandOutcome> SendCommandAsync<TCmd>(TCmd commandId, mavlink_command_long_t command, TimeSpan? timeout = null, CancellationToken cancellationToken = default) where TCmd : struct, Enum;
    Task<CommandOutcome> SendCommandAsync<TCmd>(TCmd commandId, mavlink_command_int_t command, TimeSpan? timeout = null, CancellationToken cancellationToken = default) where TCmd : struct, Enum;
    Task<CommandOutcome> SendSetCustomModeAsync(byte mainMode, byte subMode = 0, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sends MAVLink commands over a <see cref="BroadcastListener"/> and correlates the acknowledgements.
/// </summary>
/// <remarks>
/// <para>
/// Kept separate from <see cref="BroadcastListener"/> so the listener stays a transport: it moves
/// frames, this understands the command protocol on top of them.
/// </para>
/// <para>
/// The ordering is load-bearing and is why this type exists rather than a bare
/// <see cref="BroadcastListener.Send{T}"/> call: the acknowledgement wait has to be live *before* the
/// command goes out, because <see cref="BroadcastListener.Messages"/> does not replay and a SITL
/// instance on loopback can answer faster than the next statement runs.
/// </para>
/// <para>
/// Measured against PX4 SITL over WSL, a
/// single-shot command failed to see its COMMAND_ACK on roughly one run in three. The command itself
/// was executed every time -- the requested message came back -- and the receive path was healthy,
/// decoding ~1446 frames with zero frame errors in the same window. So the ack was being lost, not
/// mishandled.
/// </para>
/// <para>
/// Where it was lost was never established. Candidates include the datagram being dropped in transit
/// across the WSL2 virtual network and the vehicle not emitting the ack at all; both are consistent
/// with the evidence and neither was ruled out. It does not matter much here, because MAVLink
/// provides the <c>confirmation</c> byte for exactly this situation and a GCS is expected to use it:
/// retrying is the right answer whichever explanation holds. Retries took the integration test from
/// one failure in three to fourteen consecutive clean runs.
/// </para>
/// <para>
/// A commander also presents itself as a GCS, with a <see cref="GcsHeartbeat"/> for as long as it
/// lives. PX4 judges its data link solely by GCS heartbeats, so a commander that only sent commands
/// would see the vehicle declare the link lost and enter a failsafe whose mode overrides the one just
/// commanded. Owning the heartbeat here, rather than leaving it to every caller, follows the older
/// MavLink.Net MavController, which ran its heartbeat timer for its whole lifetime for the same reason.
/// </para>
/// </remarks>
public sealed class MavCommander : IDisposable, IMavCommander
{

    /// <summary>
    /// Initializes a new instance of the <see cref="MavCommander"/> class.
    /// </summary>
    /// <param name="listener"> The transport. Not owned: disposing this does not dispose it. </param>
    /// <param name="targetSystem"> The system to address. </param>
    /// <param name="targetComponent"> The component to address. PX4 answers on the autopilot component. </param>
    /// <param name="sendHeartbeat">
    /// Whether to run a <see cref="GcsHeartbeat"/> until disposed. A constructor parameter rather than
    /// an init property because the heartbeat starts here, before any init setter would run.
    /// </param>
    public MavCommander(BroadcastListener listener,
                        byte targetSystem = 1,
                        byte targetComponent = (byte)MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1,
                        bool sendHeartbeat = true)
        : this(listener, targetSystem, targetComponent, sendHeartbeat ? GcsHeartbeat.DefaultPeriod : null)
    {
    }

    /// <summary>
    /// Test seam: as the public constructor, with the heartbeat period chosen. Unit tests use a short
    /// one so they can watch several ticks without waiting seconds for each.
    /// </summary>
    /// <param name="listener"> The transport. Not owned. </param>
    /// <param name="targetSystem"> The system to address. </param>
    /// <param name="targetComponent"> The component to address. </param>
    /// <param name="heartbeatPeriod"> Heartbeat interval, or null for no heartbeat. </param>
    internal MavCommander(BroadcastListener listener,
                          byte targetSystem,
                          byte targetComponent,
                          TimeSpan? heartbeatPeriod)
    {
        _listener = listener ?? throw new ArgumentNullException(nameof(listener));
        TargetSystem = targetSystem;
        TargetComponent = targetComponent;
        Heartbeat = heartbeatPeriod is { } period ? GcsHeartbeat.Start(listener, period) : null;
    }

    /// <summary>
    /// Gets the GCS heartbeat this commander runs, or null if it was constructed without one.
    /// </summary>
    public GcsHeartbeat? Heartbeat { get; }

    #region IDisposable
    /// <summary>
    /// Stops the heartbeat. The listener is not owned and stays open, so dispose this before it.
    /// </summary>
    /// <remarks>
    /// After this, every command method throws <see cref="ObjectDisposedException"/> before sending
    /// anything. Commands would otherwise still go out, just without the heartbeat -- and so work or
    /// not depending on whether the vehicle's data-link timeout had yet expired. A call already in
    /// progress is not interrupted.
    /// </remarks>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Heartbeat?.Dispose();
        }
    }
    private int _disposed;
    #endregion

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    /// <summary>Gets the system id commands are addressed to.</summary>
    public byte TargetSystem { get; }

    /// <summary>Gets the component id commands are addressed to.</summary>
    public byte TargetComponent { get; }

    /// <summary>
    /// Gets how long to wait for an acknowledgement when no timeout is given. This is the budget per
    /// attempt, not for the call as a whole.
    /// </summary>
    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets how many times a command is sent before giving up. Each resend carries an incremented
    /// <c>confirmation</c> byte, which is how the receiver tells a retry from a new command.
    /// </summary>
    public int Attempts { get; set; } = 3;

    /// <summary>
    /// Sends a COMMAND_LONG and waits for its COMMAND_ACK.
    /// </summary>
    /// <param name="cmdId"> The command-ID. Written into <paramref name="command"/>, so it cannot disagree. </param>
    /// <param name="command">
    /// The command parameters. <c>target_system</c> and <c>target_component</c> are filled in from
    /// this commander when left at zero.
    /// </param>
    /// <param name="timeout">
    /// How long to wait. Defaults to <see cref="DefaultTimeout"/>. Must be at least 1ms, or
    /// <see cref="Timeout.InfiniteTimeSpan"/> to wait without a deadline.
    /// </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns>
    /// What the vehicle answered and what getting that answer cost. See <see cref="CommandOutcome"/>;
    /// a null <see cref="CommandOutcome.Result"/> means no acknowledgement arrived in time, which is
    /// distinct from <see cref="MAV_RESULT.FAILED"/> on purpose: "we never heard back" and
    /// "the vehicle refused" are different problems and want different follow-up.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is too small to observe an acknowledgement. Nothing is transmitted
    /// in that case -- see <see cref="TimeoutGuard"/>.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// This commander has been disposed, or the listener underneath it was. Nothing is transmitted
    /// in either case. The two are distinguishable from the exception message, which names whichever
    /// object was disposed.
    /// </exception>
    public async Task<CommandOutcome> SendCommandAsync(MAV_CMD cmdId,
                                                        mavlink_command_long_t command,
                                                        TimeSpan? timeout = null,
                                                        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        command.command = cmdId;

        if (command.target_system == 0)
        {
            command.target_system = TargetSystem;
        }

        if (command.target_component == 0)
        {
            command.target_component = TargetComponent;
        }

        var perAttempt = timeout ?? DefaultTimeout;

        // Checked here, before the loop, rather than being left to NextAsync inside it. By the time
        // NextAsync saw it the first Send would already have gone out, and a command the caller is
        // about to be told failed would have been executed by the vehicle. Validating the resolved
        // value also covers a DefaultTimeout set too small at construction.
        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        return await SendWithRetriesAsync(
            cmdId,
            attempt =>
            {
                // 0 on the first transmission, then incremented. This is the field MAVLink provides
                // for exactly this, and it is what lets the receiver tell a resend from a genuinely
                // repeated command.
                command.confirmation = (byte)attempt;
                return command;
            },
            perAttempt,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a COMMAND_INT and waits for its COMMAND_ACK.
    /// </summary>
    /// <remarks>
    /// <para>
    /// As the COMMAND_LONG overload, with one difference that is the caller's to respect:
    /// <b>COMMAND_INT has no <c>confirmation</c> field</b>, so a retry is byte-identical to the
    /// original and the receiver cannot tell the two apart. <b>Only send idempotent commands through
    /// this.</b> "Put this control surface at this position" is safe to repeat; "increment", "arm",
    /// or anything that advances a state machine is not -- use COMMAND_LONG, which has the
    /// confirmation byte, or set <see cref="Attempts"/> to 1.
    /// </para>
    /// <para>
    /// The absence is inherent to the message, not an oversight to work around. An earlier version of
    /// this method borrowed <c>param1</c> as a stand-in counter, which silently destroyed the
    /// caller's payload on every attempt: a command asking for value 7 transmitted 0, then 1, then 2,
    /// and took the acknowledgement from the first. Do not reuse a payload field for protocol
    /// bookkeeping.
    /// </para>
    /// </remarks>
    /// <param name="cmdId"> The command-ID. Written into <paramref name="command"/>, so it cannot disagree. </param>
    /// <param name="command">
    /// The command parameters. <c>target_system</c> and <c>target_component</c> are filled in from
    /// this commander when left at zero; everything else is transmitted exactly as given.
    /// </param>
    /// <param name="timeout">
    /// How long to wait per attempt. Defaults to <see cref="DefaultTimeout"/>. Must be at least 1ms,
    /// or <see cref="Timeout.InfiniteTimeSpan"/> to wait without a deadline.
    /// </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns>
    /// What the vehicle answered and what getting that answer cost, as the COMMAND_LONG overload.
    /// See <see cref="CommandOutcome"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is too small to observe an acknowledgement. Nothing is transmitted
    /// in that case -- see <see cref="TimeoutGuard"/>.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// This commander has been disposed, or the listener underneath it was. Nothing is transmitted
    /// in either case.
    /// </exception>
    public async Task<CommandOutcome> SendCommandAsync(MAV_CMD cmdId,
                                                        mavlink_command_int_t command,
                                                        TimeSpan? timeout = null,
                                                        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        command.command = cmdId;

        if (command.target_system == 0)
        {
            command.target_system = TargetSystem;
        }

        if (command.target_component == 0)
        {
            command.target_component = TargetComponent;
        }

        var perAttempt = timeout ?? DefaultTimeout;

        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        // The same frame every attempt. Nothing varies because there is nowhere for a retry counter
        // to live -- see the remarks. The payload the caller gave is what goes on the wire, each time.
        return await SendWithRetriesAsync(cmdId, _ => command, perAttempt, cancellationToken)
                        .ConfigureAwait(false);
    }

    /// <summary>Sends a COMMAND_LONG by numeric id, e.g. a command from a dialect other than common.</summary>
    /// <remarks>
    /// As <see cref="SendCommandAsync(MAV_CMD, mavlink_command_long_t, TimeSpan?, CancellationToken)"/>.
    /// The id travels as <see cref="MAV_CMD"/> because that is the type of the wire field; every
    /// <see cref="ushort"/> is a valid value of it. <see cref="CommandOutcome.CommandName"/> names it
    /// from the registry.
    /// </remarks>
    /// <param name="commandId"> The MAV_CMD value. </param>
    /// <param name="command"> The command parameters. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="DefaultTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> What the vehicle answered and what it cost. </returns>
    public Task<CommandOutcome> SendCommandAsync(ushort commandId,
                                                 mavlink_command_long_t command,
                                                 TimeSpan? timeout = null,
                                                 CancellationToken cancellationToken = default)
        => SendCommandAsync((MAV_CMD)commandId, command, timeout, cancellationToken);

    /// <summary>Sends a COMMAND_INT by numeric id. Only for idempotent commands; see the <see cref="MAV_CMD"/> overload.</summary>
    /// <param name="commandId"> The MAV_CMD value. </param>
    /// <param name="command"> The command parameters. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="DefaultTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> What the vehicle answered and what it cost. </returns>
    public Task<CommandOutcome> SendCommandAsync(ushort commandId,
                                                 mavlink_command_int_t command,
                                                 TimeSpan? timeout = null,
                                                 CancellationToken cancellationToken = default)
        => SendCommandAsync((MAV_CMD)commandId, command, timeout, cancellationToken);

    /// <summary>
    /// Sends a COMMAND_LONG for a command from any dialect's command enum, e.g. a generated
    /// <c>MAV_CMD</c> in another namespace.
    /// </summary>
    /// <typeparam name="TCmd"> The command enum. Its values must fit in 16 bits. </typeparam>
    /// <param name="commandId"> The command. </param>
    /// <param name="command"> The command parameters. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="DefaultTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> What the vehicle answered and what it cost. </returns>
    /// <exception cref="ArgumentOutOfRangeException"> The value does not fit a 16-bit MAV_CMD id. </exception>
    public Task<CommandOutcome> SendCommandAsync<TCmd>(TCmd commandId,
                                                       mavlink_command_long_t command,
                                                       TimeSpan? timeout = null,
                                                       CancellationToken cancellationToken = default)
        where TCmd : struct, Enum
        => SendCommandAsync(CommandIdOf(commandId), command, timeout, cancellationToken);

    /// <summary>Sends a COMMAND_INT for a command from any dialect's command enum. Only for idempotent commands.</summary>
    /// <typeparam name="TCmd"> The command enum. Its values must fit in 16 bits. </typeparam>
    /// <param name="commandId"> The command. </param>
    /// <param name="command"> The command parameters. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="DefaultTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> What the vehicle answered and what it cost. </returns>
    /// <exception cref="ArgumentOutOfRangeException"> The value does not fit a 16-bit MAV_CMD id. </exception>
    public Task<CommandOutcome> SendCommandAsync<TCmd>(TCmd commandId,
                                                       mavlink_command_int_t command,
                                                       TimeSpan? timeout = null,
                                                       CancellationToken cancellationToken = default)
        where TCmd : struct, Enum
        => SendCommandAsync(CommandIdOf(commandId), command, timeout, cancellationToken);

    private static ushort CommandIdOf<TCmd>(TCmd commandId)
        where TCmd : struct, Enum
    {
        // Via decimal, so a negative value of a signed enum is rejected rather than wrapped.
        decimal raw = Convert.ToDecimal(commandId, CultureInfo.InvariantCulture);

        return raw is < 0 or > ushort.MaxValue
            ? throw new ArgumentOutOfRangeException(nameof(commandId), commandId, "A MAV_CMD id is 16 bits.")
            : (ushort)raw;
    }

    /// <summary>
    /// Sends a command up to <see cref="Attempts"/> times, waiting for its acknowledgement each time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The retry and ack-correlation half of both <c>SendCommandAsync</c> overloads, which differ
    /// only in their payload type and in whether a retry is distinguishable on the wire.
    /// </para>
    /// <para>
    /// <paramref name="forAttempt"/> is a factory rather than a single value because COMMAND_LONG
    /// stamps the attempt number into its <c>confirmation</c> field, so the frame genuinely differs
    /// per attempt. COMMAND_INT has no such field and returns the same value every time.
    /// </para>
    /// </remarks>
    /// <typeparam name="T"> The command payload struct. </typeparam>
    /// <param name="cmdId"> The command being sent, used to match the acknowledgement. </param>
    /// <param name="forAttempt"> Builds the payload for a given zero-based attempt number. </param>
    /// <param name="perAttempt"> The acknowledgement budget for each attempt. Already validated. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> The outcome, including how many attempts it took. See <see cref="CommandOutcome"/>. </returns>
    private async Task<CommandOutcome> SendWithRetriesAsync<T>(MAV_CMD cmdId,
                                                               Func<int, T> forAttempt,
                                                               TimeSpan perAttempt,
                                                               CancellationToken cancellationToken)
        where T : struct
    {
        // Spans every attempt, not just the answered one, because the retries are the cost worth
        // reporting -- a command that took three attempts spent two whole budgets getting nowhere.
        long started = Stopwatch.GetTimestamp();

        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            T command = forAttempt(attempt);

            // Armed before the send. See the type remarks.
            //
            // The predicate skips IN_PROGRESS rather than accepting the first ack of any kind: a
            // vehicle executing a long command sends IN_PROGRESS updates and only then the final
            // result, so taking the first one would report an outcome that has not happened yet.
            // Filtering here rather than re-subscribing in a loop means there is no window between
            // acks to miss one in.
            //
            // componentId is null because the ack comes from the autopilot component, not from
            // whichever component the stream is otherwise being filtered on.
            var ack = _listener.NextAsync<mavlink_command_ack_t>(
                perAttempt,
                where: m => m.Payload.command == cmdId
                            && m.Payload.result != MAV_RESULT.IN_PROGRESS,
                systemId: TargetSystem,
                componentId: null,
                cancellationToken);

            try
            {
                _listener.Send(in command);
            }
            catch
            {
                // The ack wait is live, and this attempt is over before anything could await it.
                // NextAsync owns its own deadline and tears its subscription down when that expires,
                // so nothing leaks -- but the task itself is now abandoned, and an abandoned task
                // that faults is re-raised on the finalizer thread, arbitrarily later and blamed on
                // unrelated code. It can fault: a listener disposed under a pending wait completes
                // the message stream, and what Rx reports for that surfaces on this task.
                AbandonedTask.Observe(ack);
                throw;
            }

            var received = await ack.ConfigureAwait(false);

            if (received is not null)
            {
                // attempt is zero-based; the count of transmissions made is one more.
                return new CommandOutcome(cmdId,
                                          received.Value.Payload.result,
                                          attempt + 1,
                                          Stopwatch.GetElapsedTime(started));
            }
        }

        // Every attempt went unanswered. The vehicle has very likely executed the command anyway --
        // see the type remarks -- so this is "we never heard back", not "it did not happen".
        return new CommandOutcome(cmdId, null, Attempts, Stopwatch.GetElapsedTime(started));
    }

    /// <summary>
    /// Sends DO_SET_MODE with base_mode = 1 (MAV_MODE_FLAG_CUSTOM_MODE_ENABLED) and the given PX4
    /// custom main/sub mode. See <see cref="Px4CustomMode"/>.
    /// </summary>
    /// <remarks>
    /// An ACCEPTED ack means commander took the command, not that the vehicle is now flying the mode:
    /// confirm that from HEARTBEAT.custom_mode.
    /// </remarks>
    /// <param name="mainMode"> The custom main mode, e.g. <see cref="Px4CustomMode.Manual"/>. </param>
    /// <param name="subMode"> The custom sub mode. Only AUTO uses one. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="DefaultTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> As <see cref="SendCommandAsync(MAV_CMD, mavlink_command_long_t, TimeSpan?, CancellationToken)"/>. </returns>
    /// <exception cref="ObjectDisposedException">
    /// This commander has been disposed. Surfaces through the returned task, as from <see cref="SendCommandAsync(MAV_CMD, mavlink_command_long_t, TimeSpan?, CancellationToken)"/>.
    /// </exception>
    public Task<CommandOutcome> SendSetCustomModeAsync(byte mainMode,
                                                            byte subMode = 0,
                                                            TimeSpan? timeout = null,
                                                            CancellationToken cancellationToken = default)
    {
        var cmdId = MAV_CMD.DO_SET_MODE;
        var command = new mavlink_command_long_t
        {
            param1 = (float)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED,
            param2 = mainMode,
            param3 = subMode,
        };

        return SendCommandAsync(cmdId, command, timeout, cancellationToken);
    }

    /// <summary>
    /// Asks the vehicle to send one message, and waits for both the acknowledgement and the message.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Uses MAV_CMD_REQUEST_MESSAGE (512). Both waits are armed before the command goes out, so
    /// neither the ack nor the response can arrive in the gap between sending and subscribing -- the
    /// response in particular can and does overtake its own acknowledgement.
    /// </para>
    /// <para>
    /// Takes a message id and returns the undecoded frame, so any id works, registered or not. For a
    /// typed result use <see cref="RequestMessageAsync{T}(TimeSpan?, CancellationToken)"/>, or call
    /// <see cref="MavlinkMessageFrame.Payload{T}"/> on the frame.
    /// </para>
    /// <para>
    /// <paramref name="timeout"/> is the per-attempt budget for the acknowledgement, and the response
    /// is given that budget times <see cref="Attempts"/>, so a request that times out entirely takes
    /// roughly twice <see cref="Attempts"/> times the timeout.
    /// </para>
    /// </remarks>
    /// <param name="messageId"> The message to ask for. </param>
    /// <param name="timeout">
    /// How long to wait for each half. Defaults to <see cref="DefaultTimeout"/>. Must be at least
    /// 1ms, or <see cref="Timeout.InfiniteTimeSpan"/> to wait without a deadline.
    /// </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns>
    /// The acknowledgement and the frame. <see cref="MessageRequestOutcome.Message"/> is null if the
    /// frame did not arrive, and <see cref="CommandOutcome.Result"/> on <see cref="MessageRequestOutcome.Ack"/>
    /// is null if the acknowledgement did not -- the two are independent, because the response can and
    /// does overtake its own acknowledgement. Type it with <see cref="MessageRequestOutcome.As{T}"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is too small to observe a reply. Nothing is transmitted in that
    /// case -- see <see cref="TimeoutGuard"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"> <paramref name="cancellationToken"/> fired. </exception>
    /// <exception cref="ObjectDisposedException">
    /// This commander has been disposed, or the listener underneath it was. Nothing is transmitted
    /// in either case. The two are distinguishable from the exception message, which names whichever
    /// object was disposed.
    /// </exception>
    public async Task<MessageRequestOutcome>
                RequestMessageAsync(uint messageId,
                                    TimeSpan? timeout = null,
                                    CancellationToken cancellationToken = default)
    {
        // Here as well as in SendCommandAsync, so a disposed commander does not subscribe first.
        ThrowIfDisposed();

        var wait = timeout ?? DefaultTimeout;

        // Before the response subscription and before the command goes out, for the same reason as
        // in SendCommandAsync.
        TimeoutGuard.Validate(wait, nameof(timeout));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Covers every attempt, because the command may not get through on the first one. Infinite
        // is excluded from the multiplication: scaling it would give a negative TimeSpan, which
        // CancelAfter rejects outright, turning "no deadline" into an exception.
        deadline.CancelAfter(wait == Timeout.InfiniteTimeSpan
                                 ? Timeout.InfiniteTimeSpan
                                 : wait * Math.Max(Attempts, 1));

        // Armed first. Matches on the raw frame so any message id works, registered or not.
        var response = _listener.Messages
                                .Where(m => m.MsgId == messageId && m.SystemId == TargetSystem)
                                .FirstAsync()
                                .ToTask(deadline.Token);

        CommandOutcome ack;

        try
        {
            ack = await SendCommandAsync(MAV_CMD.REQUEST_MESSAGE,
                                        new mavlink_command_long_t { param1 = (uint)messageId },
                                        wait,
                                        cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The response wait above is live, and on this path nothing will ever await it.
            // Cancelling is what detaches its subscription from Messages; falling out of the method
            // does not. The `using var deadline` runs CancellationTokenSource.Dispose, which tears
            // down the pending CancelAfter timer *without* cancelling the token -- so the token
            // could never fire, the ToTask registration would never run, and the subscription would
            // sit on the message stream for the life of the listener, still being handed every
            // message, read by nobody.
            deadline.Cancel();
            throw;
        }

        try
        {
            return new(ack, await response.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Only our deadline fired. A caller cancel still propagates, same as NextAsync.
            return new(ack, null);
        }
        catch (InvalidOperationException) when (_listener.IsDisposed)
        {
            // The listener was disposed under this wait, so the stream ended rather than delivering.
            // Reported as "no message", the same as a timeout, for the reasons set out in NextAsync.
            return new(ack, null);
        }
    }

    /// <summary>
    /// Asks the vehicle to send one message of type <typeparamref name="T"/>, and waits for both the
    /// acknowledgement and the message.
    /// </summary>
    /// <remarks>
    /// The typed form of <see cref="RequestMessageAsync(uint, TimeSpan?, CancellationToken)"/>. The id
    /// comes from <typeparamref name="T"/> itself, so the dialect needs no registration to send the
    /// request; receiving the reply still does, because the frame reader has only the wire id to go on.
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct to ask for. </typeparam>
    /// <param name="timeout"> As <see cref="RequestMessageAsync(uint, TimeSpan?, CancellationToken)"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns> The acknowledgement and the typed message, null if it did not arrive. </returns>
    public async Task<MessageRequestOutcome<T>>
                RequestMessageAsync<T>(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : struct, IMavlinkMessage<T>
    {
        var outcome = await RequestMessageAsync(T.MsgId, timeout, cancellationToken).ConfigureAwait(false);

        // The untyped request matched on T.MsgId, so the id check in As<T> cannot fail here.
        return outcome.As<T>();
    }

    private readonly BroadcastListener _listener;
}
