using MavLink.Net.Utilities;

namespace MavLink.Net;

public interface IBroadcastListener
{
    byte ComponentId { get; }
    IPEndPoint? DefaultTarget { get; init; }
    IObservable<MavlinkFrameStatus> FrameErrors { get; }
    bool IsDisposed { get; }
    Exception? LastError { get; }
    IObservable<MavlinkMessageFrame> Messages { get; }
    IPEndPoint? Peer { get; }
    bool? ReceiveLoopJoined { get; }
    IObservable<Exception> SocketErrors { get; }
    TimeSpan StateFreshness { get; }
    IObservable<Exception> SubscriberErrors { get; }
    byte SystemId { get; }
    void Dispose();
    ValueTask DisposeAsync();
    IObservable<MavlinkMessage<T>> FilterByType<T>(byte? systemId = 1, byte? componentId = 1) where T : struct;
    IObservable<MavlinkMessage<T>> Latest<T>(byte? systemId = 1, byte? componentId = 1) where T : struct;
    Task<MavlinkMessage<T>?> NextAsync<T>(TimeSpan timeout, Func<MavlinkMessage<T>, bool>? where = null, byte? systemId = 1, byte? componentId = 1, CancellationToken cancellationToken = default) where T : struct;
    int Send<T>(in T payload, IPEndPoint? target = null) where T : struct;
    IDisposable SubscribeTo<T>(Action<MavlinkMessage<T>> action, byte? systemId = 1, byte? componentId = 1) where T : struct;
}

/// <summary>
/// Listens for MAVLink carried over UDP broadcast and publishes decoded messages.
/// </summary>
/// <remarks>
/// One receive equals one datagram. The datagram is framed and decoded in place on the receive
/// thread, straight out of a pooled buffer, and only self-contained <see cref="MavlinkMessageFrame"/>
/// values are published.
/// </remarks>
public class BroadcastListener : IDisposable, IAsyncDisposable, IBroadcastListener
{
    /// <summary>The largest payload an IPv4 UDP datagram can carry.</summary>
    public const int MaxDatagramLength = 65507;

    /// <summary>
    /// Stands in for the id of a type the dialect does not define. Message ids are 24-bit on the
    /// wire, so this can never equal a real one and a filter using it simply matches nothing.
    /// </summary>
    private const uint NotADialectMessage = uint.MaxValue;

    /// <summary>
    /// Gets the raw datagram stage of the pipeline.
    /// </summary>
    /// <remarks>
    /// Internal on purpose. Each <see cref="MavlinkDatagram"/> is a view over the pooled receive
    /// buffer and is only valid inside the callback, so this is a plain <see cref="Subject{T}"/> —
    /// replaying it would hand out bytes that have already been overwritten.
    /// </remarks>
    internal IObservable<MavlinkDatagram> PacketRx
    {
        get
        {
            // See Messages for why the subscription entry points are guarded.
            ThrowIfDisposed();

            return _packetPipeline.AsObservable();
        }
    }

    /// <summary>
    /// Gets the decoded message stream.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not replayed: a subscriber sees only what arrives after it subscribes. A replay buffer would
    /// let a response from before a request satisfy the wait, so send-and-await-response must
    /// subscribe first and send second. <see cref="NextAsync{T}"/> subscribes before it returns,
    /// which is what makes that ordering expressible.
    /// </para>
    /// <para>
    /// Delivery is moved onto the parser thread here rather than by the subject itself. A plain
    /// <see cref="Subject{T}"/> would invoke subscribers inline on the receive loop, where a slow
    /// one stalls <c>ReceiveFromAsync</c> and drops datagrams. <see cref="MavlinkMessageFrame"/> stores
    /// its payload inline and holds no reference to the receive buffer, so handing it to another
    /// thread is safe.
    /// </para>
    /// </remarks>
    public IObservable<MavlinkMessageFrame> Messages
    {
        get
        {
            // Guarded here rather than in each of FilterByType, SubscribeTo and NextAsync: they all
            // compose on top of this one, so this is the single place a subscription to a dead
            // transport can be refused. Handing one out instead would give the caller a stream that
            // has already ended and can never produce anything -- the silent version of the failure.
            ThrowIfDisposed();

            return _messagePipeline.ObserveOn(_deliveryThread);
        }
    }

    /// <summary>
    /// Gets exceptions thrown by subscribers' own handlers, which were caught to keep the parser
    /// thread alive.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every subscriber to <see cref="Messages"/> and the streams built on it runs on the one parser
    /// thread, and Rx does not route an observer's own throw to its <c>OnError</c> -- it unwinds into
    /// the scheduler. Uncaught, that kills the thread: every other subscription on this listener
    /// goes silent, and nothing says why. So the scheduler is wrapped with <c>Scheduler.Catch</c>, and
    /// what it catches is published here instead.
    /// </para>
    /// <para>
    /// The subscriber that threw receives nothing more -- Rx ends a subscription whose observer
    /// throws -- but everyone else carries on. This is a backstop: the exception is all it has, so
    /// it cannot say which stream or subscriber threw. <see cref="MavController"/> guards its own
    /// streams before a throw gets this far, and reports those with their origin; what arrives here
    /// came from a direct subscription to this listener, or from <see cref="MavCommander"/>.
    /// </para>
    /// </remarks>
    public IObservable<Exception> SubscriberErrors
    {
        get
        {
            // See Messages for why the subscription entry points are guarded.
            ThrowIfDisposed();

            return _subscriberErrors.AsObservable();
        }
    }

    /// <summary>Gets errors raised by the socket.</summary>
    public IObservable<Exception> SocketErrors
    {
        get
        {
            // See Messages for why the subscription entry points are guarded.
            ThrowIfDisposed();

            return _sockErrors.AsObservable();
        }
    }

    /// <summary>Gets frames that arrived but could not be decoded.</summary>
    public IObservable<MavlinkFrameStatus> FrameErrors
    {
        get
        {
            // See Messages for why the subscription entry points are guarded.
            ThrowIfDisposed();

            return _frameErrors.AsObservable();
        }
    }

    /// <summary>Gets the most recent socket error, or null if there has not been one.</summary>
    /// <remarks>
    /// Written on the parser thread -- the feed is a <see cref="ReplaySubject{T}"/> scheduled onto it
    /// -- and read from anywhere, so both ends go through <see cref="Volatile"/>. Note the asynchrony
    /// that implies: an error published moments before teardown may never be assigned at all.
    /// </remarks>
    public Exception? LastError => Volatile.Read(ref _lastError);

    /// <summary>
    /// Gets the endpoint the most recent datagram arrived from, or null before the first one.
    /// </summary>
    /// <remarks>
    /// The fallback target for <see cref="Send{T}"/> when no <see cref="DefaultTarget"/> is
    /// configured, so a reply goes back to whoever is talking to us without the address having to be
    /// known up front. The endpoint is recorded rather than used to <c>Connect</c> the socket: a
    /// connected UDP socket only accepts datagrams from that one peer, which would stop the listener
    /// hearing anyone else.
    /// </remarks>
    public IPEndPoint? Peer { get; private set; }

    /// <summary>
    /// Gets the endpoint <see cref="Send{T}"/> addresses by default, or null to reply to
    /// <see cref="Peer"/> instead.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Null is the usual case and keeps the original behaviour: nothing is configured, and sends go
    /// back to whoever was last heard from. Setting it covers the two cases <see cref="Peer"/> cannot.
    /// A vehicle that does not announce itself first has to be addressed before it has said anything,
    /// and on a port several systems broadcast to, "reply to whoever spoke last" means a neighbour
    /// talking at the wrong moment silently redirects the next command. A configured target is never
    /// reassigned by traffic.
    /// </para>
    /// <para>
    /// Init-only rather than settable. Retargeting a live listener would race every in-flight
    /// <see cref="Send{T}"/>, and the per-call <c>target</c> argument already covers addressing one
    /// message somewhere else.
    /// </para>
    /// </remarks>
    public IPEndPoint? DefaultTarget { get; init; }

    /// <summary>Gets the system id this listener sends as.</summary>
    public byte SystemId { get; }

    /// <summary>Gets the component id this listener sends as.</summary>
    public byte ComponentId { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="BroadcastListener"/> class.
    /// Creates a listener for broadcast messages on the endpoint specified. <para/>
    /// Defaults to any interface, port 18570.
    /// </summary>
    /// <param name="port"> Default = 18570. </param>
    /// <param name="localInterface"> The nic to Tx/Rx data. </param>
    /// <param name="stateFreshness">
    /// How long a <see cref="Latest{T}"/> value stays servable. Default 10 seconds.
    /// </param>
    /// <param name="systemId"> The system id to send as. Defaults to 255, the conventional GCS id. </param>
    /// <param name="componentId"> The component id to send as. Defaults to the GCS component. </param>
    public BroadcastListener(int port = 18570,
                             IPAddress? localInterface = null,
                             TimeSpan? stateFreshness = null,
                             byte systemId = 255,
                             byte componentId = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER)
    {
        StateFreshness = stateFreshness ?? TimeSpan.FromSeconds(10);
        SystemId = systemId;
        ComponentId = componentId;

        // Raw stage: no replay, the buffers underneath are pooled and reused.
        _packetPipeline = new Subject<MavlinkDatagram>();

        // No replay on messages: see the Messages remarks. Delivery is scheduled by that property.
        _messagePipeline = new Subject<MavlinkMessageFrame>();

        // Everything delivered to subscribers goes through the guarded scheduler. See SubscriberErrors.
        _deliveryThread = _parserThread.Catch<Exception>(CatchSubscriberFault);

        // Errors do replay. They are terminal-ish state a late subscriber still wants to see, and
        // unlike a message there is no request to correlate a stale one against.
        _sockErrors = new ReplaySubject<Exception>(1, _deliveryThread);
        _frameErrors = new ReplaySubject<MavlinkFrameStatus>(1, _deliveryThread);
        _subscriberErrors = new ReplaySubject<Exception>(1, _deliveryThread);

        // The handle is kept rather than discarded. This is a live sink on the parser thread for as
        // long as the listener runs, so dropping it meant the subscription could only ever be torn
        // down as a side effect of disposing the subject -- by which point the scheduler underneath
        // it had already been written off.
        _lastErrorFeed = _sockErrors.Subscribe(e => Volatile.Write(ref _lastError, e));

        _sock = BroadcastSocket.CreateListener(new IPEndPoint(localInterface ?? IPAddress.Any, port));

        _receiveLoop = Task.Run(() => ReceiveLoopAsync(_canceller.Token));
    }

    /// <summary>
    /// Filters the stream down to one message type from one sender.
    /// </summary>
    /// <remarks>
    /// A MAVLink stream can carry several systems, and several components within a system. Matching
    /// on type alone would mix them -- two vehicles both sending ATTITUDE, or two instances of an
    /// instanced message such as <c>HYGROMETER_SENSOR</c>, whose <c>id</c> field is declared
    /// <c>instance="true"</c> precisely because more than one can report. The sender defaults to
    /// system 1, component 1 (the usual autopilot) rather than to everything, so the common case is
    /// unambiguous; pass null to opt out of either check.
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct to match. </typeparam>
    /// <param name="systemId"> Sending system to accept, or null for any. </param>
    /// <param name="componentId">
    /// Sending component to accept, or null for any. Non-autopilot components are common -- cameras
    /// are 100, gimbals 154 -- so a message published by a peripheral needs this widened.
    /// </param>
    /// <returns> The matching frames, header included. </returns>
    public IObservable<MavlinkMessage<T>> FilterByType<T>(byte? systemId = 1, byte? componentId = 1)
        where T : struct
    {
        // Resolved once per closed generic type, so the per-message test is an integer compare rather
        // than a registry lookup. All three tests run per message per subscriber.
        uint msgId = MsgIdOf<T>.Id;

        return Messages
                .Where(m => (systemId is null || m.SystemId == systemId)
                            &&
                            (componentId is null || m.ComponentId == componentId)
                            &&
                            m.MsgId == msgId)
                .Select(m => new MavlinkMessage<T>(m));
    }

    /// <summary>
    /// The message id carrying <typeparamref name="T"/>, resolved once per closed generic type.
    /// </summary>
    /// <remarks>
    /// This is the part of a type-keyed filter that is genuinely cacheable: the answer depends only
    /// on <typeparamref name="T"/>, not on any message. (The payload read itself is not worth
    /// caching -- it is an unaligned struct copy of a few dozen bytes.)
    /// </remarks>
    private static class MsgIdOf<T>
        where T : struct
    {
        /// <summary>
        /// The id, or <see cref="NotADialectMessage"/> when <typeparamref name="T"/> is not one.
        /// </summary>
        internal static readonly uint Id =
            MavlinkRegistry.TryGetId(typeof(T), out uint id) ? id : NotADialectMessage;
    }

    /// <summary>
    /// Subscribes to one message type from one sender.
    /// </summary>
    /// <typeparam name="T"> The generated payload struct to match. </typeparam>
    /// <param name="action"> Invoked per matching frame, on the parser thread. </param>
    /// <param name="systemId"> Sending system to accept, or null for any. </param>
    /// <param name="componentId"> Sending component to accept, or null for any. </param>
    /// <returns> Disposing this ends the subscription. </returns>
    public IDisposable SubscribeTo<T>(Action<MavlinkMessage<T>> action, byte? systemId = 1, byte? componentId = 1)
        where T : struct
        => FilterByType<T>(systemId, componentId)
            .Subscribe(action);

    /// <summary>
    /// Gets how long a <see cref="Latest{T}"/> value stays servable before it is treated as stale.
    /// </summary>
    public TimeSpan StateFreshness { get; }

    /// <summary>
    /// The most recent <typeparamref name="T"/> from one sender, replayed to new subscribers for up
    /// to <see cref="StateFreshness"/> after it arrived.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A state cache, as opposed to <see cref="FilterByType{T}"/>'s live stream: subscribe at any
    /// time and the current value is delivered immediately, if there is one. The window is what
    /// stops a dead link from looking like healthy state -- once nothing has arrived for
    /// <see cref="StateFreshness"/>, the cache goes empty rather than serving the last value
    /// forever. An empty result therefore means "not known right now", covering both never-received
    /// and gone-stale; subscribe and wait if you need to tell them apart.
    /// </para>
    /// <para>
    /// One cache is created per distinct (type, system, component) on first request and lives until
    /// this listener is disposed. Each one holds its own subscription to the message stream, so
    /// caching many types adds a filter per message -- fine for a handful of state messages, not for
    /// blanket use.
    /// </para>
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct to cache. </typeparam>
    /// <param name="systemId"> Sending system to accept, or null for any. </param>
    /// <param name="componentId"> Sending component to accept, or null for any. </param>
    /// <returns> The cached value, then subsequent ones as they arrive. </returns>
    public IObservable<MavlinkMessage<T>> Latest<T>(byte? systemId = 1, byte? componentId = 1)
        where T : struct
    {
        // Guarded separately from Messages because this touches _latestFeeds before composing on it.
        // Without the guard the failure is silent and sticky: _latestFeeds has already been disposed,
        // and CompositeDisposable.Add on a disposed composite disposes the item it is handed -- so
        // CreateLatest would build a subject, have it killed on the way in, return the corpse, and
        // cache it, leaving every later call for that key returning the same dead subject.
        ThrowIfDisposed();

        // Lazy, not a bare factory: ConcurrentDictionary may run an add factory more than once under
        // contention, which would leave an orphaned subject subscribed to the stream forever.
        var cache = _latest.GetOrAdd(
            (typeof(T), systemId, componentId),
            _ => new Lazy<object>(() => CreateLatest<T>(systemId, componentId)));

        return (IObservable<MavlinkMessage<T>>)cache.Value;
    }

    /// <summary>
    /// Builds one state cache and keeps it fed for the lifetime of this listener.
    /// </summary>
    private object CreateLatest<T>(byte? systemId, byte? componentId)
        where T : struct
    {
        // Buffer of one with a time window: the subject does the expiry, so there is no timer to
        // own and no sweep to schedule.
        var subject = new ReplaySubject<MavlinkMessage<T>>(1, StateFreshness);

        _latestFeeds.Add(FilterByType<T>(systemId, componentId).Subscribe(subject));
        _latestFeeds.Add(subject);

        return subject;
    }

    /// <summary>
    /// Completes with the next <typeparamref name="T"/> to arrive, or <see langword="null"/> if none
    /// does before <paramref name="timeout"/> elapses.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A timeout is an ordinary outcome and is reported as null rather than an exception, so callers
    /// can branch on the result instead of wrapping the await. Cancellation is not an outcome -- it
    /// means the caller is tearing down -- so it still throws.
    /// </para>
    /// <para>
    /// The subscription is live before this returns, which is what makes send-and-await-response
    /// expressible: start the wait, then send, then await. <see cref="Messages"/> does not replay, so
    /// awaiting first is the only way to be sure a fast response is not missed.
    /// </para>
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct to wait for. </typeparam>
    /// <param name="timeout">
    /// How long to wait before giving up. Must be at least 1ms, or
    /// <see cref="Timeout.InfiniteTimeSpan"/> to wait without a deadline. See
    /// <see cref="TimeoutGuard"/> for why anything smaller is refused rather than honoured.
    /// </param>
    /// <param name="where">
    /// Optional filter. Frames of type <typeparamref name="T"/> that do not match are ignored and do
    /// not end the wait; null matches everything. Takes the whole frame rather than the payload, so a
    /// response can be matched on header fields -- which sender answered, or the sequence number --
    /// and not only on payload contents.
    /// </param>
    /// <param name="systemId"> Sending system to accept, or null for any. </param>
    /// <param name="componentId"> Sending component to accept, or null for any. </param>
    /// <param name="cancellationToken"> Abandons the wait early. </param>
    /// <returns>
    /// The matching frame, or null if none arrived -- either because <paramref name="timeout"/>
    /// elapsed or because the listener was disposed while the wait was pending.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is too small to observe a reply.
    /// </exception>
    /// <exception cref="OperationCanceledException"> <paramref name="cancellationToken"/> fired. </exception>
    public async Task<MavlinkMessage<T>?> NextAsync<T>(TimeSpan timeout,
                                       Func<MavlinkMessage<T>, bool>? where = null,
                                       byte? systemId = 1,
                                       byte? componentId = 1,
                                       CancellationToken cancellationToken = default)
        where T : struct
    {
        // Checked before anything is subscribed, so a bad budget costs nothing. This being an async
        // method, the throw surfaces on the returned task rather than at the call -- which is what
        // every caller here sees anyway, since they all await.
        TimeoutGuard.Validate(timeout, nameof(timeout));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            return await FilterByType<T>(systemId, componentId)
                             .Where(where ?? (_ => true))
                             .FirstAsync()
                             .ToTask(deadline.Token)
                             .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Only the linked deadline fired. The filter is what keeps a caller cancel from being
            // silently reported as a timeout -- it propagates instead.
            return null;
        }
        catch (InvalidOperationException) when (IsDisposed)
        {
            // The listener was disposed while this wait was live. Dispose completes the message
            // stream on its way out, and that completion is the only reason this wait ends at all --
            // without it the wait would sit here until its own deadline, long after the transport it
            // is waiting on had gone.
            //
            // What Rx reports for a stream that ends without ever producing is an empty-sequence
            // InvalidOperationException. That is an implementation detail of FirstAsync, not an
            // answer to the caller's question, so it is translated rather than propagated. Null,
            // because the caller's question was "did one arrive?" and the answer is no -- the same
            // answer a timeout gives, and for the caller's purposes the same situation: nothing
            // arrived and nothing is going to.
            return null;
        }
    }

    /// <summary>
    /// Sends one MAVLink 2 frame carrying <paramref name="payload"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sends from the listener's own socket, so the reply comes back to the port this listener is
    /// already reading. A separate send socket would receive the response on a port nothing is
    /// watching, which is what makes send-and-await-response work here at all.
    /// </para>
    /// <para>
    /// The message id is taken from <typeparamref name="T"/>, so there is no id argument to get out
    /// of step with the payload.
    /// </para>
    /// </remarks>
    /// <typeparam name="T"> The generated Pack=1 payload struct to send. </typeparam>
    /// <param name="payload"> The payload. </param>
    /// <param name="target">
    /// Where to send it. Defaults to <see cref="DefaultTarget"/>, then to <see cref="Peer"/>.
    /// </param>
    /// <returns> The number of bytes sent. </returns>
    /// <exception cref="InvalidOperationException">
    /// No <paramref name="target"/> was given, no <see cref="DefaultTarget"/> is configured, and
    /// nothing has been received yet, so there is no <see cref="Peer"/> to reply to either.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <typeparamref name="T"/> is not a message in the compiled dialect.
    /// </exception>
    public int Send<T>(in T payload, IPEndPoint? target = null)
        where T : struct
    {
        // Before the target resolution, so a disposed listener is reported as itself rather than as
        // "nothing has been received yet": a disposed listener has no Peer either, and that message
        // would send the caller looking in entirely the wrong place.
        ThrowIfDisposed();

        // Most specific wins: this one call, then the configured default, then whoever was last heard
        // from. The configured default sits above Peer so that traffic cannot redirect it.
        IPEndPoint destination = target ?? DefaultTarget ?? Peer
            ?? throw new InvalidOperationException(
                $"No {nameof(target)} was given, no {nameof(DefaultTarget)} is configured, and nothing "
                + $"has been received yet so {nameof(Peer)} is unset. Pass {nameof(target)}, set "
                + $"{nameof(DefaultTarget)}, or wait for the first message to arrive.");

        // Rolls per sender, so a receiver can spot dropped frames. Interlocked because a send can
        // come from any thread -- a timer, a test, an Rx callback on the parser thread.
        byte sequence = unchecked((byte)(Interlocked.Increment(ref _sequence) - 1));

        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        // MaxFrameLength always fits, so the only reachable failure is an unknown payload type.
        if (!MavlinkFrameWriter.TryWrite(in payload, frame, SystemId, ComponentId, sequence, out int written))
        {
            throw new ArgumentException(
                $"{typeof(T).Name} is not a message in the compiled dialect.", nameof(payload));
        }

        return _sock.SendTo(frame[..written], destination);
    }

    /// <summary>
    /// Reads datagrams until cancelled, one datagram per receive.
    /// </summary>
    /// <param name="token"> Stops the loop. </param>
    /// <returns> A task that completes when the loop stops. </returns>
    private async Task ReceiveLoopAsync(CancellationToken token)
    {
        // Rented once for the lifetime of the loop; decoding copies out before the next receive.
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxDatagramLength);
        EndPoint anySender = new IPEndPoint(IPAddress.Any, 0);

        try
        {
            while (!token.IsCancellationRequested)
            {
                SocketReceiveFromResult result;

                try
                {
                    // Sized to the protocol maximum, so a datagram can never be truncated and the
                    // receive can never fail with WSAEMSGSIZE.
                    result = await _sock.ReceiveFromAsync(buffer, SocketFlags.None, anySender, token)
                                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // A stale ICMP port-unreachable, not a broken socket. Keep listening.
                    _sockErrors.OnNext(ex);
                    continue;
                }
                catch (Exception ex)
                {
                    _sockErrors.OnNext(ex);
                    continue;//we don't want to crash the whole system for an error here, we'll let higher in app-stack decide
                }

                var sender = result.RemoteEndPoint as IPEndPoint;

                // Remembered for Send: replies need the sender's port, which Dispatch does not carry
                // because a decoded frame only records the address it came from.
                if (sender is not null)
                {
                    Peer = sender;
                }

                Dispatch(buffer.AsMemory(0, result.ReceivedBytes), sender?.Address);
            }
        }
        catch (ObjectDisposedException) when (IsDisposed)
        {
            // Teardown won the race while this loop was publishing a socket error. Dispatch has its
            // own guard for the common case; this covers the _sockErrors.OnNext calls above, which
            // sit outside it. Same reasoning as there: a throw from here faults a task that nobody
            // is awaiting any more.
            Interlocked.Increment(ref _droppedDuringShutdown);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Publishes one datagram and every frame inside it.
    /// </summary>
    /// <param name="datagram"> A view over the pooled receive buffer. </param>
    /// <param name="sender"> The address the datagram arrived from. </param>
    private void Dispatch(ReadOnlyMemory<byte> datagram, IPAddress? sender)
    {
        var receivedUtc = DateTime.UtcNow;

        try
        {
            DispatchCore(datagram, sender, receivedUtc);
        }
        catch (ObjectDisposedException) when (IsDisposed)
        {
            // Belt and braces for the teardown race. Dispose joins this loop before it touches the
            // subjects, so reaching here means the join gave up on us -- see ReceiveLoopJoined --
            // and this datagram has nowhere to go. Dropping it is the right answer: the alternative
            // is faulting the receive loop's task, which by then nobody is awaiting, so the fault
            // would resurface on the finalizer thread at an unrelated moment and be blamed on
            // unrelated code.
            //
            // The `when` filter is load-bearing. A bare catch would also swallow an
            // ObjectDisposedException thrown by a subscriber's own handler -- PacketRx subscribers
            // run inline on this thread -- and disguise a caller's bug as one of ours.
            Interlocked.Increment(ref _droppedDuringShutdown);
        }
    }

    /// <summary>
    /// Publishes one datagram and every frame inside it, assuming the pipeline is still alive.
    /// </summary>
    /// <remarks>
    /// Split out from <see cref="Dispatch"/> only so the span locals here are not in scope for the
    /// exception filter, which keeps the ref-struct rules from constraining how either is written.
    /// </remarks>
    /// <param name="datagram"> A view over the pooled receive buffer. </param>
    /// <param name="sender"> The address the datagram arrived from. </param>
    /// <param name="receivedUtc"> When the datagram was read from the socket. </param>
    private void DispatchCore(ReadOnlyMemory<byte> datagram, IPAddress? sender, DateTime receivedUtc)
    {
        // Synchronous by contract: the view dies when this returns.
        _packetPipeline.OnNext(new MavlinkDatagram(datagram, sender, receivedUtc));

        var remaining = datagram.Span;

        while (remaining.IsEmpty == false)
        {
            // Re-checked per frame because teardown can begin at any point inside this loop and
            // nothing can signal us out of it: the cancellation token and the socket close only
            // reach the loop while it is parked in ReceiveFromAsync, never once it is in here.
            // This bounds how much of a multi-frame datagram is decoded into a pipeline that is
            // going away. It does nothing about a subscriber blocking inside OnNext below, which
            // is what the catch is for.
            if (IsDisposed)
            {
                Interlocked.Increment(ref _droppedDuringShutdown);
                return;
            }

            var status = MavlinkFrameReader.TryRead(remaining, sender, receivedUtc, out var message, out int consumed);

            if (status == MavlinkFrameStatus.Incomplete)
            {
                // A partial trailing frame. UDP preserves datagram boundaries, so this means a
                // malformed sender rather than a split read.
                _frameErrors.OnNext(status);
                break;
            }

            if (status == MavlinkFrameStatus.Ok)
            {
                _messagePipeline.OnNext(message);
            }
            else
            {
                _frameErrors.OnNext(status);
            }

            remaining = remaining[consumed..];
        }
    }

    #region IDisposable Support

    /// <summary>
    /// Zero until teardown is claimed, then one.
    /// </summary>
    /// <remarks>
    /// An int rather than a bool so the claim can be an <see cref="Interlocked.Exchange(ref int, int)"/>.
    /// A plain check-then-set lets two threads disposing at once both pass the check and run the whole
    /// sequence twice, and the second run would call <c>OnCompleted</c> on an already-disposed
    /// subject, which throws. Matches how <c>MavCommander</c> guards its own disposal.
    /// </remarks>
    private int _disposed;

    /// <summary>Counts datagrams dropped because teardown started while they were being published.</summary>
    private int _droppedDuringShutdown;

    /// <summary>Gets whether this listener has been disposed.</summary>
    /// <remarks>
    /// Set at the <em>start</em> of teardown rather than the end, so a <see cref="Send{T}"/> racing
    /// <see cref="Dispose()"/> is refused by this class rather than by the socket. Public because
    /// callers holding a listener they did not create -- <c>MavCommander</c> among them -- otherwise
    /// have no way to tell a dead transport from a quiet one.
    /// </remarks>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>
    /// Gets whether the receive loop was actually joined during teardown: null before disposal,
    /// false if the join gave up after <see cref="ShutdownTimeout"/>.
    /// </summary>
    /// <remarks>
    /// False means a datagram may still have been mid-decode when disposal returned. That is
    /// survivable -- <see cref="Dispatch"/> drops whatever it can no longer publish, and
    /// <see cref="DroppedDuringShutdown"/> counts it -- but it is not normal, and it points at
    /// thread-pool starvation rather than at this class. Reported rather than thrown: a throw out of
    /// Dispose surfaces from a <c>using</c> block's implicit finally, where it would mask whatever
    /// the block was already failing with.
    /// </remarks>
    public bool? ReceiveLoopJoined { get; private set; }

    /// <summary>
    /// Gets how long teardown waits for the receive loop, and then for the parser thread.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The loop is normally back within microseconds: closing the socket makes the parked
    /// <c>ReceiveFromAsync</c> throw and the loop returns. But it returns on a thread-pool thread,
    /// and under a loaded run -- xunit's parallel collections, an integration pass driving SITL --
    /// that continuation can sit queued far longer than the one second this used to allow. One
    /// second is inside the range plain queue latency reaches, which is exactly why the old bound
    /// expired and teardown carried on regardless.
    /// </para>
    /// <para>
    /// Still bounded rather than infinite: a Dispose that can hang is worse than one that gives up,
    /// because it turns a leak into a deadlock inside a <c>using</c>. What changed is that giving up
    /// is no longer silent -- see <see cref="ReceiveLoopJoined"/>.
    /// </para>
    /// <para>
    /// Internal with an init accessor purely as a test seam, the way <c>MavCommander</c>'s heartbeat
    /// period is: the disposal tests shrink it so the timeout path is reachable in milliseconds
    /// rather than seconds.
    /// </para>
    /// </remarks>
    internal TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets how many datagrams were dropped because they arrived after teardown had started.
    /// </summary>
    /// <remarks>
    /// Non-zero only when <see cref="ReceiveLoopJoined"/> is false. Exposed so a test can prove the
    /// defensive path in <see cref="Dispatch"/> actually ran rather than passing vacuously.
    /// </remarks>
    internal int DroppedDuringShutdown => Volatile.Read(ref _droppedDuringShutdown);

    /// <summary>Test seam: the receive loop task, so a test can assert it finished rather than faulted.</summary>
    internal Task ReceiveLoop => _receiveLoop;

    /// <summary>Test seam: whether anything is still subscribed to the undecorated message subject.</summary>
    /// <remarks>
    /// The direct way to prove an abandoned Rx wait really was torn down. Every subscription built on
    /// <see cref="Messages"/> -- including the <c>ToTask</c> waits inside <c>MavCommander</c> --
    /// shows up here as one observer on the subject underneath.
    /// </remarks>
    internal bool HasMessageObservers => _messagePipeline.HasObservers;

    /// <summary>
    /// Refuses work on a listener whose transport is gone.
    /// </summary>
    /// <remarks>
    /// Mirrors <c>MavCommander.ThrowIfDisposed</c>. The difference is which object is named: a
    /// commander only knows its own flag, so a live commander over a dead listener used to surface a
    /// bare socket <see cref="ObjectDisposedException"/> from somewhere inside <see cref="Send{T}"/>.
    /// Now the listener names itself and the message says which of the two was disposed.
    /// </remarks>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposed, this);

    /// <summary>
    /// Stops the receive loop, ends every published stream, and releases the socket, the parser
    /// thread and every subscription this listener owns.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The order is the substance of this method. Each step is here because the one before it does
    /// not finish the job:
    /// </para>
    /// <list type="number">
    /// <item><description>
    /// <b>Claim the teardown.</b> See <see cref="_disposed"/>. Claiming first also closes
    /// <see cref="Send{T}"/> and the subscription entry points before the socket goes, so a racing
    /// caller gets a clear exception naming this listener rather than whatever the socket happened
    /// to throw.
    /// </description></item>
    /// <item><description>
    /// <b>Stop the source.</b> Cancelling alone does not do it: the loop is parked inside
    /// <c>ReceiveFromAsync</c>, and only closing the socket unblocks it promptly.
    /// </description></item>
    /// <item><description>
    /// <b>Join the loop.</b> The step the old implementation had but did not act on -- it discarded
    /// what <c>Wait</c> returned. Everything below assumes nothing is still inside
    /// <see cref="Dispatch"/>; carrying on while the loop was alive is what made it publish onto
    /// disposed subjects, fault its own task, and have that fault resurface later on the finalizer
    /// thread, attributed to whatever happened to be running by then.
    /// </description></item>
    /// <item><description>
    /// <b>Complete the streams.</b> <see cref="Subject{T}.Dispose"/> swaps the observer list out and
    /// drops it; it does not call <c>OnCompleted</c>. Disposing alone therefore leaves every pending
    /// <see cref="NextAsync{T}"/> and every <c>ObserveOn</c> drain waiting on a notification that is
    /// never coming -- they end only at their own deadlines, long after the transport did.
    /// Completing first is what lets them unwind, and it is why a pending wait now ends at disposal.
    /// </description></item>
    /// <item><description>
    /// <b>Let the parser thread run what step 4 queued.</b> Those completions go out through
    /// <see cref="Messages"/>'s <c>ObserveOn</c>, so they are queued on the parser thread rather
    /// than delivered inline. See <see cref="DrainParserThread"/>.
    /// </description></item>
    /// <item><description>
    /// <b>Release: feeds, then subjects, then the scheduler.</b> This order round because an
    /// <c>ObserveOn</c> sink schedules from inside its own <c>OnNext</c>, and
    /// <c>EventLoopScheduler.Schedule</c> on a disposed scheduler throws. Rx swallows that throw
    /// when it is raised on the scheduler's own thread -- <c>EventLoopScheduler.Run</c> filters on
    /// an <see cref="ObjectDisposedException"/> whose <c>ObjectName</c> is
    /// <c>"EventLoopScheduler"</c> -- but it does nothing for the same throw raised on a producer
    /// thread. Disposing the scheduler before the subjects would put it exactly there, on the
    /// receive thread.
    /// </description></item>
    /// </list>
    /// </remarks>
    /// <param name="disposing"> False when called from a finalizer. There is no unmanaged state here. </param>
    protected virtual void Dispose(bool disposing)
    {
        if (!ClaimTeardown() || !disposing)
        {
            return;
        }

        StopSource();

        ReceiveLoopJoined = JoinReceiveLoop();
        _canceller.Dispose();

        CompleteStreams();
        DrainParserThread();
        ReleasePipeline();
    }

    /// <summary>
    /// This code added to correctly implement the disposable pattern.
    /// </summary>
    public void Dispose()
    {
        // Do not change this code. Put cleanup code in Dispose(bool disposing) above.
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Tears down exactly as <see cref="Dispose()"/> does, without blocking a thread on the join.
    /// </summary>
    /// <remarks>
    /// Preferred wherever the caller is already asynchronous. The join is the reason: the
    /// synchronous path has to block a thread waiting for a loop that itself needs a thread-pool
    /// thread to resume, which is the very shape that makes the join time out on a loaded run.
    /// Awaiting hands the thread back. The synchronous path is kept, and kept under test, because
    /// plenty of call sites -- field disposal, a <c>using</c> in a non-async method -- cannot await.
    /// </remarks>
    /// <returns> A task that completes once teardown is done. </returns>
    public async ValueTask DisposeAsync()
    {
        if (!ClaimTeardown())
        {
            return;
        }

        StopSource();

        ReceiveLoopJoined = await JoinReceiveLoopAsync().ConfigureAwait(false);
        _canceller.Dispose();

        CompleteStreams();
        await DrainParserThreadAsync().ConfigureAwait(false);
        ReleasePipeline();

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Takes ownership of teardown, once.
    /// </summary>
    /// <remarks>
    /// Both disposal paths share the one flag, so the second call returns immediately whichever path
    /// made it -- as <see cref="IDisposable"/> requires, and as a <c>using</c> plus an explicit
    /// Dispose routinely produces.
    /// </remarks>
    /// <returns> True for the caller that claimed it, false for every other. </returns>
    private bool ClaimTeardown() => Interlocked.Exchange(ref _disposed, 1) == 0;

    /// <summary>
    /// Cancels the loop and closes the socket out from under its pending receive.
    /// </summary>
    private void StopSource()
    {
        _canceller.Cancel();

        // Close then Dispose: Close releases the handle and makes the parked ReceiveFromAsync fail,
        // which is how the loop learns to stop. No null checks -- _sock is readonly and assigned in
        // the constructor, so the null-conditional this used to carry read as if it could be null
        // and it cannot.
        _sock.Close();
        _sock.Dispose();
    }

    /// <summary>
    /// Waits for <see cref="ReceiveLoopAsync"/> to return, and makes sure its task is looked at
    /// either way.
    /// </summary>
    /// <remarks>
    /// The <see cref="AbandonedTask.Observe"/> call is unconditional and comes before the wait, not
    /// on the path where the wait sees a result. A loop that outlives the join and only then faults
    /// still faults a task nobody is holding, and an unobserved faulted task is re-raised on the
    /// finalizer thread whenever the collector reaches it. That continuation is the one thing that
    /// guarantees somebody looked, and it is what makes a missed join survivable rather than merely
    /// quiet.
    /// </remarks>
    /// <returns> True if the loop finished within <see cref="ShutdownTimeout"/>. </returns>
    private bool JoinReceiveLoop()
    {
        AbandonedTask.Observe(_receiveLoop);

        try
        {
            return _receiveLoop.Wait(ShutdownTimeout);
        }
        catch (AggregateException)
        {
            // The loop faulted rather than returned. It is finished either way, which is all this
            // step needs to know, and the fault was already observed above.
            return true;
        }
    }

    /// <summary>
    /// As <see cref="JoinReceiveLoop"/>, awaited rather than blocked on.
    /// </summary>
    /// <returns> True if the loop finished within <see cref="ShutdownTimeout"/>. </returns>
    private async Task<bool> JoinReceiveLoopAsync()
    {
        AbandonedTask.Observe(_receiveLoop);

        try
        {
            await _receiveLoop.WaitAsync(ShutdownTimeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (Exception)
        {
            // Faulted or cancelled: finished, and already observed above.
            return true;
        }
    }

    /// <summary>
    /// Ends every published stream, so downstream sinks see a terminal notification.
    /// </summary>
    /// <remarks>
    /// Called only once the receive loop has been joined, or written off, so this cannot interleave
    /// with a <see cref="Dispatch"/> still pushing values -- which would be an Rx grammar violation.
    /// </remarks>
    private void CompleteStreams()
    {
        _packetPipeline.OnCompleted();
        _messagePipeline.OnCompleted();
        _frameErrors.OnCompleted();
        _sockErrors.OnCompleted();
        _subscriberErrors.OnCompleted();
    }

    /// <summary>
    /// Waits for the parser thread to run what <see cref="CompleteStreams"/> queued onto it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="EventLoopScheduler"/> offers no flush, and its <c>Dispose</c> is not one: it
    /// signals the thread to exit, and whatever is still queued is dropped rather than run. A
    /// sentinel is the substitute. The scheduler runs ready items in the order they were scheduled,
    /// so an item queued behind the completions runs behind them.
    /// </para>
    /// <para>
    /// Best effort, deliberately, and the limit is worth knowing. The Rx <c>ObserveOn</c> sink
    /// re-schedules itself from inside its own drain when more work arrived mid-drain, and that
    /// re-schedule lands <em>behind</em> this sentinel -- so the sentinel returning does not prove
    /// the queue is empty. It proves the common case. The remainder is covered by the Rx guard
    /// itself: a re-schedule onto a disposed scheduler raises <see cref="ObjectDisposedException"/>
    /// whose <c>ObjectName</c> is <c>EventLoopScheduler</c>, and <c>EventLoopScheduler.Run</c>
    /// catches exactly that. The worst outcome is a terminal notification not reaching a subscriber
    /// that is being torn down anyway.
    /// </para>
    /// </remarks>
    private void DrainParserThread() => ParserThreadSentinel()?.Wait(ShutdownTimeout);

    /// <summary>As <see cref="DrainParserThread"/>, awaited rather than blocked on.</summary>
    /// <returns> A task that completes when the sentinel runs, or the budget expires. </returns>
    private async Task DrainParserThreadAsync()
    {
        if (ParserThreadSentinel() is { } sentinel)
        {
            try
            {
                await sentinel.WaitAsync(ShutdownTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // The queue did not quiesce in time. See the DrainParserThread remarks: survivable.
            }
        }
    }

    /// <summary>
    /// Queues a do-nothing item behind everything already scheduled on the parser thread.
    /// </summary>
    /// <remarks>
    /// A <see cref="TaskCompletionSource"/> rather than a <see cref="ManualResetEventSlim"/>, because
    /// there is nothing to dispose. Disposing an event here would be a real hazard: if the wait gave
    /// up, a later <c>Set</c> from the parser thread would throw an
    /// <see cref="ObjectDisposedException"/> that the Rx filter does <em>not</em> match -- the
    /// ObjectName would be ManualResetEventSlim, not EventLoopScheduler -- and it would escape
    /// <c>Run</c> as an unhandled exception on a non-pool thread, which ends the process.
    /// </remarks>
    /// <returns> A task that completes when it runs, or null if the scheduler is already gone. </returns>
    private Task? ParserThreadSentinel()
    {
        // RunContinuationsAsynchronously so an awaiting DisposeAsync does not resume on the parser
        // thread and then finish tearing that same thread's scheduler down from inside one of its
        // own work items.
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            _parserThread.Schedule(() => drained.TrySetResult());
        }
        catch (ObjectDisposedException)
        {
            // Only reachable if something else disposed the scheduler, which this class never does
            // before this point. Nothing left to drain.
            return null;
        }

        return drained.Task;
    }

    /// <summary>
    /// Releases what this listener owns, innermost first: the subscriptions feeding the caches, the
    /// subjects they feed, then the thread those subjects were scheduling onto.
    /// </summary>
    private void ReleasePipeline()
    {
        _lastErrorFeed.Dispose();
        _latestFeeds.Dispose();

        _packetPipeline.Dispose();
        _messagePipeline.Dispose();
        _frameErrors.Dispose();
        _sockErrors.Dispose();
        _subscriberErrors.Dispose();

        (_parserThread as EventLoopScheduler)?.Dispose();
    }
    #endregion

    #region subscriber faults

    /// <summary>
    /// The <c>Scheduler.Catch</c> handler: decides, per exception escaping a work item on the parser
    /// thread, whether to contain it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One exception is passed through on purpose: the <see cref="ObjectDisposedException"/> naming
    /// <c>EventLoopScheduler</c>, raised when an <c>ObserveOn</c> sink re-schedules onto a scheduler
    /// that teardown has already disposed. <c>EventLoopScheduler.Run</c> filters on exactly that and
    /// swallows it -- the teardown in <see cref="ReleasePipeline"/> relies on it -- so it is left for
    /// Run rather than misreported as a subscriber's bug.
    /// </para>
    /// <para>
    /// Must not throw itself: anything escaping here escapes Run too, which is the very failure this
    /// exists to prevent. Hence the guard on publishing, which can lose a race with teardown
    /// disposing the subject.
    /// </para>
    /// </remarks>
    /// <param name="ex"> What a subscriber threw. </param>
    /// <returns> True to contain it; false to let it propagate as before. </returns>
    private bool CatchSubscriberFault(Exception ex)
    {
        if (ex is ObjectDisposedException { ObjectName: nameof(EventLoopScheduler) })
        {
            return false;
        }

        try
        {
            _subscriberErrors.OnNext(ex);
        }
        catch (ObjectDisposedException)
        {
            // Teardown has released the subject. The fault is contained either way; there is just
            // no one left to tell.
        }

        return true;
    }
    #endregion

    #region private members

    private readonly Socket _sock;
    private readonly CancellationTokenSource _canceller = new();
    private readonly Task _receiveLoop;
    private readonly Subject<MavlinkDatagram> _packetPipeline;
    private readonly Subject<MavlinkMessageFrame> _messagePipeline;
    private readonly ReplaySubject<MavlinkFrameStatus> _frameErrors;
    private readonly ReplaySubject<Exception> _sockErrors;
    private readonly ReplaySubject<Exception> _subscriberErrors;
    private readonly IScheduler _parserThread = new EventLoopScheduler();

    /// <summary>
    /// <see cref="_parserThread"/> wrapped by <see cref="CatchSubscriberFault"/>. Every delivery to a
    /// subscriber is scheduled through this; the raw scheduler is kept for teardown, which owns it.
    /// </summary>
    private readonly IScheduler _deliveryThread;

    /// <summary>Outgoing frame sequence. Int rather than byte so it can be Interlocked.</summary>
    private int _sequence;

    /// <summary>One state cache per (payload type, system, component). See <see cref="Latest{T}"/>.</summary>
    private readonly ConcurrentDictionary<(Type Type, byte? SystemId, byte? ComponentId), Lazy<object>> _latest = new();

    /// <summary>The caches and the subscriptions feeding them, all torn down together.</summary>
    private readonly CompositeDisposable _latestFeeds = new();

    /// <summary>Backs <see cref="LastError"/>. See there for why access is volatile.</summary>
    private Exception? _lastError;

    /// <summary>The subscription keeping <see cref="LastError"/> fed.</summary>
    private readonly IDisposable _lastErrorFeed;
    #endregion
}
