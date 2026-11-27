using MavLink.Net.Utilities;

namespace MavLink.Net;

public interface IMavController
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
    MAV_AUTOPILOT? Autopilot { get; }
    MAV_TYPE? VehicleType { get; }
    string DescribeMode(in mavlink_heartbeat_t heartbeat);
    Task<CommandOutcome> ArmAsync(bool arm, bool force = false, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task<CommandOutcome> SetMessageIntervalAsync(uint messageId, TimeSpan? interval, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Owns a <see cref="BroadcastListener"/> and the <see cref="MavCommander"/> that talks over it,
/// discovers the vehicle, and tears both down in the right order.
/// </summary>
/// <remarks>
/// <para>
/// The two underneath are deliberately separate -- the listener moves frames, the commander
/// understands the command protocol on top of them -- but they are coupled in use, and assembling
/// them correctly takes a handshake and a disposal order that every caller otherwise repeats by hand.
/// Getting the disposal order wrong is not theoretical: a commander left undisposed over a disposed
/// listener kept a heartbeat timer sending on a dead socket once per test case for a whole run. This
/// type exists so that is written once.
/// </para>
/// <para>
/// Construction and starting are separate, and the reason is the commander: it needs a target system
/// id, and that is only known once a HEARTBEAT has arrived. The listener has no such dependency -- it
/// binds and begins receiving in its own constructor -- so it is created eagerly and usable straight
/// away. Code that only wants the raw stream, with no vehicle to address, can use a
/// <see cref="BroadcastListener"/> directly and skip this type entirely.
/// </para>
/// <para>
/// Readiness is reported two ways on purpose: <b>nullable for asking whether it is ready, an
/// exception for using it before it is.</b> <see cref="Commander"/> and <see cref="TargetSystem"/>
/// return null before <see cref="StartAsync"/> succeeds, because "is there one yet?" is a real
/// question with a useful negative answer. The message streams throw instead -- a null
/// <see cref="IObservable{T}"/> answers nothing, it is merely something that cannot be subscribed to.
/// </para>
/// <para>
/// Customization lives here rather than on <see cref="MavCommander"/>, which stays a basic
/// command/ack correlator.
/// </para>
/// </remarks>
public partial class MavController : IDisposable, IAsyncDisposable, IMavController
{
    /// <summary>Sentinel for <see cref="_targetSystem"/> meaning no vehicle has been discovered.</summary>
    private const int NoTargetSystem = -1;

    /// <summary>
    /// Initializes a new instance of the <see cref="MavController"/> class and starts listening.
    /// </summary>
    /// <remarks>
    /// Binds the socket and starts receiving immediately, as <see cref="BroadcastListener"/> does.
    /// It does not reach the vehicle -- call <see cref="StartAsync"/> for that.
    /// </remarks>
    /// <param name="localPort"> The port to listen on. Default 18570. </param>
    /// <param name="localAddress"> The interface to bind. Defaults to any. </param>
    /// <param name="defaultTarget">
    /// Where to send when no per-call target is given. Null replies to whoever is heard from, which
    /// is the usual case. See <see cref="BroadcastListener.DefaultTarget"/>.
    /// </param>
    /// <param name="stateFreshness"> How long a <see cref="BroadcastListener.Latest{T}"/> value stays servable. </param>
    /// <param name="systemId"> The system id to send as. Defaults to 255, the conventional GCS id. </param>
    /// <param name="componentId"> The component id to send as. Defaults to the GCS component. </param>
    public MavController(int localPort = 18570,
                             IPAddress? localAddress = null,
                             IPEndPoint? defaultTarget = null,
                             TimeSpan? stateFreshness = null,
                             byte systemId = 255,
                             byte componentId = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER)
        => Listener = new BroadcastListener(localPort, localAddress, stateFreshness, systemId, componentId)
        {
            DefaultTarget = defaultTarget,
        };

    #region customization

    /// <summary>
    /// Gets how long <see cref="StartAsync"/> waits for a HEARTBEAT before giving up. Default 10s.
    /// </summary>
    /// <remarks>
    /// Generous because it is a once-per-session cost and the failure is confusing when it is too
    /// tight: a vehicle heartbeating at 1 Hz, bound mid-interval, with a link that has to come up
    /// first.
    /// </remarks>
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the per-attempt acknowledgement budget given to <see cref="Commander"/>. Default 2s.
    /// </summary>
    /// <remarks>Becomes <see cref="MavCommander.DefaultTimeout"/>; see there for what it covers.</remarks>
    public TimeSpan AckTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets how many times <see cref="Commander"/> sends a command before giving up. Default 3.
    /// </summary>
    /// <remarks>Becomes <see cref="MavCommander.Attempts"/>; see there for why retrying is the right answer.</remarks>
    public int Attempts { get; init; } = 3;

    /// <summary>
    /// Gets the component commands are addressed to, and that telemetry is filtered on. Defaults to
    /// the autopilot.
    /// </summary>
    /// <remarks>
    /// One value for both so commands and telemetry cannot end up pointed at different components of
    /// the same system.
    /// </remarks>
    public byte TargetComponent { get; init; } = (byte)MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1;

    /// <summary>
    /// Gets whether <see cref="Commander"/> runs a <see cref="GcsHeartbeat"/>. Default true.
    /// </summary>
    /// <remarks>
    /// Leave it on unless something else is already presenting as a GCS on this link. PX4 judges its
    /// data link solely by GCS heartbeats and enters a failsafe without them -- see
    /// <see cref="GcsHeartbeat"/>.
    /// </remarks>
    public bool SendHeartbeat { get; init; } = true;

    /// <summary>
    /// Test seam: the heartbeat interval, or null for <see cref="GcsHeartbeat.DefaultPeriod"/>.
    /// </summary>
    /// <remarks>
    /// Internal for the same reason <see cref="MavCommander"/>'s equivalent is: tests need a short
    /// period to watch several ticks without waiting seconds for each, and production has no business
    /// changing the rate PX4's timeouts are tuned for.
    /// </remarks>
    internal TimeSpan? HeartbeatPeriod { get; init; }
    #endregion

    #region members

    /// <summary>Gets the transport. Owned by this controller and disposed with it.</summary>
    public BroadcastListener Listener { get; }

    /// <summary>
    /// Gets the commander, or null until <see cref="StartAsync"/> has succeeded.
    /// </summary>
    /// <remarks>
    /// Null rather than throwing: whether a vehicle has been found yet is a reasonable thing to ask,
    /// and an exception is a poor way to answer it. Pattern-match it --
    /// <c>if (mav.Commander is { } cmdr)</c> -- and the nullable analysis puts the check in the one
    /// place it belongs.
    /// </remarks>
    public MavCommander? Commander => Volatile.Read(ref _commander);

    /// <summary>
    /// Gets the discovered vehicle's system id, or null until <see cref="StartAsync"/> has succeeded.
    /// </summary>
    /// <remarks>
    /// Backed by an int rather than being a <c>byte?</c> auto-property. <see cref="Nullable{T}"/> is
    /// two fields and its write is not atomic, so a reader on another thread -- the parser thread, a
    /// heartbeat timer -- could observe <c>HasValue</c> set before the value was published and come
    /// away with a system id of zero.
    /// </remarks>
    public byte? TargetSystem
    {
        get
        {
            int id = Volatile.Read(ref _targetSystem);

            return id == NoTargetSystem ? null : (byte)id;
        }
    }

    /// <summary>Gets whether <see cref="StartAsync"/> has succeeded.</summary>
    public bool IsStarted => Volatile.Read(ref _state) == Started;
    #endregion

    #region start

    /// <summary>
    /// Waits for a vehicle to announce itself, then builds the <see cref="Commander"/> addressed to it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Discovery, not verification: the wait accepts a HEARTBEAT from any system and any component,
    /// because assuming system 1 is exactly what this is here to avoid. The vehicle that answers
    /// becomes <see cref="TargetSystem"/>.
    /// </para>
    /// <para>
    /// A timeout returns false rather than throwing, matching the rest of this library -- see
    /// <see cref="BroadcastListener.NextAsync{T}"/> and <see cref="MavCommander.SendCommandAsync(MAV_CMD, mavlink_command_long_t, TimeSpan?, CancellationToken)"/>.
    /// It is also the more useful contract: the interesting diagnostic for "no vehicle answered" is
    /// whether the simulator is running and the firewall rule is in place, and this assembly cannot
    /// know either. The caller can say so; it cannot.
    /// </para>
    /// <para>
    /// A failed start leaves the controller reusable, so a caller can wait and try again without
    /// rebuilding it and rebinding the port.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> True if a vehicle was found and the commander is ready. </returns>
    /// <exception cref="InvalidOperationException"> Start is already in progress, or has succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    /// <exception cref="OperationCanceledException"> <paramref name="cancellationToken"/> fired. </exception>
    public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (Interlocked.CompareExchange(ref _state, Starting, NotStarted) != NotStarted)
        {
            throw new InvalidOperationException(
                IsStarted
                    ? $"{nameof(StartAsync)} has already succeeded; a controller addresses one vehicle."
                    : $"{nameof(StartAsync)} is already in progress.");
        }

        mavlink_heartbeat_t heartbeat;

        try
        {
            var first = await Listener.NextAsync<mavlink_heartbeat_t>(
                HandshakeTimeout,
                systemId: null,
                componentId: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (first is null)
            {
                // Nothing announced itself in time. Back to not-started so this can be retried.
                Volatile.Write(ref _state, NotStarted);
                return false;
            }

            byte target = first.Value.SystemId;
            heartbeat = first.Value.Payload;

            var commander = new MavCommander(
                Listener,
                target,
                TargetComponent,
                SendHeartbeat ? HeartbeatPeriod ?? GcsHeartbeat.DefaultPeriod : null)
            {
                DefaultTimeout = AckTimeout,
                Attempts = Attempts,
            };

            var parameters = Guarded(
                Listener.FilterByType<mavlink_param_value_t>(target, TargetComponent),
                static m => new Parameter(m.Payload, m.SystemId, m.ComponentId),
                nameof(ParameterRx)); // the same PARAM_VALUE traffic ParameterRx exposes

            // Passive: every PARAM_VALUE from the vehicle lands in the cache, whoever asked for it.
            var cacheFeed = parameters.Subscribe(CacheParameter);

            // All published before the state flips, so anything that sees IsStarted sees them set.
            _firstHeartbeat = heartbeat;
            Volatile.Write(ref _targetSystem, target);
            Volatile.Write(ref _commander, commander);
            Volatile.Write(ref _parameters, parameters);
            Volatile.Write(ref _parameterCacheFeed, cacheFeed);
            Volatile.Write(ref _state, Started);
        }
        catch
        {
            // Includes a caller cancel and anything the commander's construction could raise. Resetting
            // here rather than only on the null path is what keeps a thrown start from wedging the
            // controller as permanently Starting.
            Volatile.Write(ref _state, NotStarted);
            throw;
        }

        // Outside the try: the controller is started by now, and a derived class's setup failing must
        // not roll that back -- the commander is already live. Its exception reaches the caller.
        await OnStartedAsync(heartbeat, cancellationToken).ConfigureAwait(false);

        return true;
    }
    #endregion

    #region message streams

    /// <summary>Gets the vehicle's HEARTBEAT stream.</summary>
    /// <remarks>
    /// Live, not cached, and that is load-bearing rather than incidental. A replayed heartbeat can
    /// satisfy a wait for a mode the vehicle entered <em>before</em> the command that was supposed to
    /// cause it, which turns a verification into a tautology -- the hazard
    /// <see cref="BroadcastListener.Messages"/> describes. Use <see cref="BroadcastListener.Latest{T}"/>
    /// directly if you want current state and accept that caveat.
    /// </remarks>
    public IObservable<MavlinkMessage<mavlink_heartbeat_t>> HeartbeatRx
        => FilterForVehicle<mavlink_heartbeat_t>(TargetComponent);

    /// <summary>Gets the vehicle's SYS_STATUS stream: battery, load and sensor health.</summary>
    public IObservable<MavlinkMessage<mavlink_sys_status_t>> SystemStatusRx
        => FilterForVehicle<mavlink_sys_status_t>(TargetComponent);

    /// <summary>Gets the vehicle's ATTITUDE stream.</summary>
    public IObservable<MavlinkMessage<mavlink_attitude_t>> AttitudeRx
        => FilterForVehicle<mavlink_attitude_t>(TargetComponent);

    /// <summary>Gets the vehicle's STATUSTEXT stream, from any of its components.</summary>
    /// <remarks>
    /// Not filtered by component, unlike the others: cameras, gimbals and other peripherals emit
    /// status text too, and a caller watching for messages wants all of them rather than only the
    /// autopilot's.
    /// </remarks>
    public IObservable<MavlinkMessage<mavlink_statustext_t>> StatusTextRx
        => FilterForVehicle<mavlink_statustext_t>(componentId: null);

    /// <summary>Gets the vehicle's PARAM_VALUE stream.</summary>
    /// <remarks>
    /// A stream, not a parameter store: a late subscriber does not get earlier values. The store is
    /// <see cref="CachedParameters"/>, a map keyed by <c>param_id</c> that this same traffic feeds --
    /// a one-slot replay could not be one, since a vehicle has hundreds of parameters and
    /// <c>PARAM_REQUEST_LIST</c> streams them all. To read or write a parameter, use
    /// <see cref="GetParameterAsync"/> and <see cref="SetParameterAsync"/> rather than this.
    /// </remarks>
    public IObservable<MavlinkMessage<mavlink_param_value_t>> ParameterRx
        => FilterForVehicle<mavlink_param_value_t>(TargetComponent);

    /// <summary>
    /// Builds a stream of one message type from the discovered vehicle.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Throws before <see cref="StartAsync"/> rather than quietly matching every system. The
    /// alternative is tempting and wrong: <see cref="BroadcastListener.FilterByType{T}"/> takes a
    /// nullable system id where null means "any", so passing an unset <see cref="TargetSystem"/>
    /// straight through would compile. But the filter is fixed when the stream is built, not
    /// re-evaluated per message, so one early <c>Subscribe</c> would keep a match-everything filter
    /// for its whole life -- and a property named for the vehicle would be delivering every vehicle.
    /// </para>
    /// <para>
    /// Once disposed these throw <see cref="ObjectDisposedException"/> instead, from the listener's
    /// own guard. No work needed here: the two conditions do not overlap in a way that matters, and
    /// a controller that was never started reports that first, which is the more actionable of the two.
    /// </para>
    /// <para>
    /// Delivery is <see cref="Guarded{TIn, TOut}"/>: a subscriber whose handler throws is reported on
    /// <see cref="Errors"/> and loses only its own subscription, rather than taking down the parser
    /// thread every stream shares.
    /// </para>
    /// </remarks>
    /// <typeparam name="T"> The generated payload struct to match. </typeparam>
    /// <param name="componentId"> Sending component to accept, or null for any. </param>
    /// <param name="origin">
    /// The calling property's name, e.g. <c>AttitudeRx</c>, so a fault reported on <see cref="Errors"/>
    /// names the stream the caller actually subscribed to. Supplied by the compiler.
    /// </param>
    /// <returns> The matching frames from the discovered vehicle. </returns>
    private IObservable<MavlinkMessage<T>> FilterForVehicle<T>(byte? componentId,
                                                               [CallerMemberName] string origin = "")
        where T : struct
    {
        byte target = TargetSystem
            ?? throw new InvalidOperationException(
                $"No vehicle has been discovered yet, so this stream cannot be filtered to one. Call "
                + $"{nameof(StartAsync)} first, or use {nameof(Listener)}."
                + $"{nameof(BroadcastListener.FilterByType)} to watch every system.");


        // Built eagerly, outside Guarded's deferred subscribe, so the listener's disposed guard still
        // throws here on property access rather than later on Subscribe.
        return Guarded(Listener.FilterByType<T>(target, componentId), static m => m, origin);
    }
    #endregion

    #region errors

    /// <summary>
    /// Gets every fault this controller and its listener report, as one stream.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The primary use is logging.</b> Subscribe once, near startup, and every fault lands in one
    /// handler, decoupled from where it happened: a bad frame on the receive loop, a malformed
    /// message, a bug in a handler elsewhere in the application. None of these surface at a call site
    /// you could wrap in a try/catch -- they happen on the listener's thread, between your calls --
    /// so without this they are invisible.
    /// </para>
    /// <code>
    /// using var log = mav.Errors.Subscribe(e => logger.LogWarning(e, "{Origin}: {Message}", e.Origin, e.Message));
    /// </code>
    /// <para>
    /// Every fault is a <see cref="MavException"/>. Its type says what kind it is, and
    /// <see cref="MavException.Origin"/> names the stream it arose on:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="MavSocketException"/>: from <see cref="BroadcastListener.SocketErrors"/>; the
    /// socket's own exception is the inner one.
    /// </description></item>
    /// <item><description>
    /// <see cref="MavFrameException"/>: from <see cref="BroadcastListener.FrameErrors"/>.
    /// </description></item>
    /// <item><description>
    /// <see cref="MavMessageException"/>: a message decoded but was unusable and was dropped,
    /// such as a PARAM_VALUE with an empty <c>param_id</c>.
    /// </description></item>
    /// <item><description>
    /// <see cref="MavSubscriberException"/>: a handler threw. On one of this controller's streams,
    /// <see cref="MavException.Origin"/> names that stream. A handler subscribed to
    /// <see cref="Listener"/> directly, or <see cref="MavCommander"/>'s own, is caught further down by
    /// <see cref="BroadcastListener.SubscriberErrors"/>, which cannot tell which stream it was; those
    /// report an <c>Origin</c> of <c>Listener</c>.
    /// </description></item>
    /// </list>
    /// <para>
    /// Nothing here is thrown. Faults are published where they happen -- on the listener's parser
    /// thread, so keep the handler quick and hand slow work (a remote sink, file I/O) off to a queue.
    /// Each source replays its most recent fault to a late subscriber, as the listener's own error
    /// streams always have. Use <c>OfType&lt;T&gt;()</c> to watch one kind.
    /// </para>
    /// <para>
    /// Available from construction, since none of it depends on a vehicle. Throws
    /// <see cref="ObjectDisposedException"/> once disposed, from the listener's guard. A handler on
    /// this stream that throws is traced, naming the fault it was handling, rather than reported --
    /// reporting it here would feed it straight back to the handler that threw.
    /// </para>
    /// </remarks>
    public IObservable<MavException> Errors
    {
        get
        {
            var errors = Observable.Merge(
                Listener.SocketErrors.Select(static e => (MavException)new MavSocketException(e)),
                Listener.FrameErrors.Select(static s => (MavException)new MavFrameException(s)),
                Listener.SubscriberErrors.Select(static e => (MavException)new MavSubscriberException(nameof(Listener), e)),
                _errors.AsObservable());

            return Guarded(
                errors,
                static e => e,
                nameof(Errors),
                onSubscriberFault: static (fault, ex) => Trace.TraceError(
                    $"A subscriber to {nameof(Errors)} threw while handling a {fault.GetType().Name} "
                    + $"from {fault.Origin}, and was not reported: {ex}"));
        }
    }

    /// <summary>
    /// Projects a stream and shields the parser thread from anything thrown while delivering it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every stream this controller hands out, and every one it consumes itself, is delivered on the
    /// listener's parser thread, and Rx does not route an observer's throw to <c>OnError</c>: it
    /// unwinds into the scheduler, which kills the thread -- and with it delivery on every stream the
    /// listener has -- or ends the process. A nameless PARAM_VALUE reaching the parameter cache did
    /// exactly that. So both places a throw can start are caught here, and neither reaches the thread:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// <paramref name="project"/> is this library's own decoding. A throw from it means the message
    /// was unusable: reported as <see cref="MavMessageException"/>, and that message is dropped.
    /// </description></item>
    /// <item><description>
    /// The subscriber is the caller's code. A throw from it is reported as
    /// <see cref="MavSubscriberException"/>. That subscription ends -- Rx's own subscribe wrapper
    /// detaches an observer that throws before rethrowing to here -- but every other one carries on.
    /// This also covers a throw from an operator the caller chained on, since an unhandled
    /// <c>OnError</c> at the end of a chain rethrows into this call.
    /// </description></item>
    /// </list>
    /// </remarks>
    /// <typeparam name="TIn"> The source element. </typeparam>
    /// <typeparam name="TOut"> The delivered element. </typeparam>
    /// <param name="source"> The stream to deliver. </param>
    /// <param name="project"> Decodes each element. Pass an identity to only guard delivery. </param>
    /// <param name="origin">
    /// The stream's public name, recorded as <see cref="MavException.Origin"/> on what is reported.
    /// </param>
    /// <param name="onSubscriberFault">
    /// Handles a subscriber's throw, given the element it was handling. Null reports it on
    /// <see cref="Errors"/>; only <see cref="Errors"/> itself, which cannot report to itself, passes one.
    /// </param>
    /// <returns> The guarded stream. </returns>
    private IObservable<TOut> Guarded<TIn, TOut>(IObservable<TIn> source,
                                                 Func<TIn, TOut> project,
                                                 string origin,
                                                 Action<TOut, Exception>? onSubscriberFault = null)
        => Observable.Create<TOut>(observer => source.Subscribe(
            value =>
            {
                TOut item;

                try
                {
                    item = project(value);
                }
                catch (Exception ex)
                {
                    Report(new MavMessageException(
                        origin,
                        $"A message on {origin} could not be decoded and was dropped: {ex.Message}",
                        innerException: ex));
                    return;
                }

                try
                {
                    observer.OnNext(item);
                }
                catch (Exception ex)
                {
                    if (onSubscriberFault is null)
                    {
                        Report(new MavSubscriberException(origin, ex));
                    }
                    else
                    {
                        onSubscriberFault(item, ex);
                    }
                }
            },
            observer.OnError,
            observer.OnCompleted));

    /// <summary>Publishes one fault on <see cref="Errors"/>.</summary>
    /// <param name="error"> The fault. </param>
    private void Report(MavException error) => _errors.OnNext(error);
    #endregion

    #region parameters

    /// <summary>
    /// Gets every parameter the vehicle has reported, keyed by <c>param_id</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Parameters are cached where telemetry is not, because they are not volatile: a value changes
    /// only when something sets it, and the vehicle echoes the new value when it does. So every
    /// PARAM_VALUE from the vehicle is recorded here, whether it answered one of the methods below or
    /// arrived unprompted.
    /// </para>
    /// <para>
    /// A live view, not a snapshot. It is never cleared, so it stays readable after a load that
    /// timed out and after disposal. A PARAM_VALUE with an empty <c>param_id</c> is malformed and is
    /// never recorded -- see <see cref="Parameter.Name"/>.
    /// </para>
    /// <para>
    /// Keyed by name alone, not by vehicle. That is sound today because a controller addresses one
    /// vehicle for its whole life -- <see cref="StartAsync"/> refuses to run twice -- and the feed is
    /// filtered to it. Anything that lets one cache span vehicles must clear it between them, or two
    /// vehicles' values for the same name overwrite each other. Each entry's
    /// <see cref="Parameter.SystemId"/> at least makes the source of a value visible.
    /// </para>
    /// </remarks>
    public IReadOnlyDictionary<string, Parameter> CachedParameters => _cache;

    /// <summary>
    /// Looks a parameter up in <see cref="CachedParameters"/>, without touching the link.
    /// </summary>
    /// <param name="name"> The <c>param_id</c>. </param>
    /// <param name="value"> The cached value, if there is one. </param>
    /// <returns> True if the parameter is cached. </returns>
    public bool TryGetParameter(string name, [MaybeNullWhen(false)] out Parameter value)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > Param.MaxIdLength)
        {
            value = null;
            return false;
        }

        return _cache.TryGetValue(name, out value);
    }

    /// <summary>
    /// Reads one parameter by name, from the cache unless <paramref name="forceRefresh"/> is set.
    /// </summary>
    /// <remarks>
    /// Sends PARAM_REQUEST_READ by name and waits for the matching PARAM_VALUE, retrying up to
    /// <see cref="Attempts"/> times. A timeout is reported in the outcome rather than thrown, as
    /// <see cref="MavCommander.SendCommandAsync(MAV_CMD, mavlink_command_long_t, TimeSpan?, CancellationToken)"/> does: "we never heard back" is not "it failed".
    /// </remarks>
    /// <param name="name"> The <c>param_id</c>, at most <see cref="Param.MaxIdLength"/> characters. </param>
    /// <param name="forceRefresh"> Ask the vehicle even if the value is cached. </param>
    /// <param name="timeout"> Per-attempt budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The value, where it came from, or that it timed out. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public async Task<ParameterOutcome> GetParameterAsync(string name,
                                                          bool forceRefresh = false,
                                                          TimeSpan? timeout = null,
                                                          CancellationToken cancellationToken = default)
    {
        var parameters = RequireParameters();
        ValidateName(name);

        var perAttempt = timeout ?? AckTimeout;

        // Validate before sending, like MavCommander: avoid transmitting if the deadline is unobservable.
        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        long started = Stopwatch.GetTimestamp();

        if (!forceRefresh && _cache.TryGetValue(name, out var cached))
        {
            return ParameterOutcome.FromCache(name, cached, Stopwatch.GetElapsedTime(started));
        }

        // Request by name: param_index -1 tells the vehicle to look at param_id instead.
        var req = new mavlink_param_request_read_t
        {
            param_index = -1,
            target_system = TargetSystem!.Value,
            target_component = TargetComponent,
            param_id = name,
        };

        return await RequestByNameAsync(name, parameters, () => Listener.Send(in req), perAttempt, started, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Sets one parameter and waits for the vehicle to echo it back.
    /// </summary>
    /// <remarks>
    /// The echo is the confirmation, and its value is the one to believe: PX4 validates and may clamp
    /// what it was sent, so <see cref="ParameterOutcome.Value"/> can differ from
    /// <paramref name="value"/>. PARAM_SET is idempotent, so resending on a timeout is safe.
    /// </remarks>
    /// <param name="name"> The <c>param_id</c>, at most <see cref="Param.MaxIdLength"/> characters. </param>
    /// <param name="value"> The value to set. </param>
    /// <param name="type"> The parameter's wire type. </param>
    /// <param name="timeout"> Per-attempt budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The echoed value, or that it timed out. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public async Task<ParameterOutcome> SetParameterAsync(string name,
                                                          float value,
                                                          MAV_PARAM_TYPE type,
                                                          TimeSpan? timeout = null,
                                                          CancellationToken cancellationToken = default)
    {
        var parameters = RequireParameters();
        ValidateName(name);

        var perAttempt = timeout ?? AckTimeout;
        TimeoutGuard.Validate(perAttempt, nameof(timeout));

        long started = Stopwatch.GetTimestamp();

        var set = new mavlink_param_set_t
        {
            target_system = TargetSystem!.Value,
            target_component = TargetComponent,
            param_type = type,
            param_value = value,
            param_id = name,
        };

        return await RequestByNameAsync(name, parameters, () => Listener.Send(in set), perAttempt, started, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Opt-in bulk load. Sends PARAM_REQUEST_LIST, collects PARAM_VALUE until <c>param_count</c>
    /// distinct indices have arrived or the budget expires, then re-requests any missing indices one
    /// at a time by index.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PX4 has ~1000 parameters and streams them over seconds; budget generously. A load that runs
    /// out of time is not an error: whatever arrived is cached, and the returned map holds it. Compare
    /// its <c>Count</c> with any entry's <see cref="Parameter.Count"/> to tell a partial load from a
    /// complete one.
    /// </para>
    /// <para>
    /// Ordering is load-bearing: the collector is armed before the list request goes out. The
    /// listener does not replay, and SITL on loopback can answer faster than the next statement runs.
    /// </para>
    /// </remarks>
    /// <param name="timeout">
    /// Overall budget for the list stream. Defaults to ten times <see cref="AckTimeout"/>. Must be at
    /// least 1ms, or <see cref="Timeout.InfiniteTimeSpan"/> to wait without a deadline.
    /// </param>
    /// <param name="cancellationToken"> Abandons the load. </param>
    /// <returns>
    /// <see cref="CachedParameters"/> itself -- the same live map, not a copy -- once the load ends.
    /// </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public async Task<IReadOnlyDictionary<string, Parameter>> LoadAllParametersAsync(TimeSpan? timeout = null,
                                                                                      CancellationToken cancellationToken = default)
    {
        var parameters = RequireParameters();

        var overall = timeout ?? (AckTimeout * 10);
        TimeoutGuard.Validate(overall, nameof(timeout));

        // Index bookkeeping, separate from the cache: it decides which indices to re-request, and it
        // counts nameless replies -- which the cache refuses -- so those are not asked for forever.
        // Shared between the collector on the parser thread and this method's continuations, hence
        // the lock: disposing the collector does not wait for an OnNext already in flight.
        var gate = new object();
        int expectedCount = -1;                   // param_count as reported; unknown until the first value
        bool[] gotIndex = Array.Empty<bool>();    // sized once expectedCount is known
        int distinct = 0;

        // Records one index; returns true once every index has been seen.
        bool Record(Parameter v)
        {
            lock (gate)
            {
                if (expectedCount < 0 && v.Count > 0)
                {
                    expectedCount = v.Count;
                    gotIndex = new bool[expectedCount];
                }

                if (v.Index < expectedCount && !gotIndex[v.Index])
                {
                    gotIndex[v.Index] = true;
                    distinct++;
                }

                return expectedCount > 0 && distinct == expectedCount;
            }
        }

        // Phase 1: request the full list.
        var listCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (var overallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        using (parameters.Subscribe(v =>
               {
                   // Caching is the passive feed's job; this only tracks indices.
                   if (Record(v))
                   {
                       listCompleted.TrySetResult();
                   }
               }))
        {
            overallCts.CancelAfter(overall);

            var listReq = new mavlink_param_request_list_t
            {
                target_system = TargetSystem!.Value,
                target_component = TargetComponent,
            };

            // A throw here disposes the collector on the way out; there is no task to orphan.
            Listener.Send(in listReq);

            try
            {
                await listCompleted.Task.WaitAsync(overallCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Only the overall deadline fired; partial results stand.
            }
        }

        // Phase 2: re-request missing indices by index, if param_count is known.
        int[] missing;

        lock (gate)
        {
            missing = Enumerable.Range(0, Math.Max(expectedCount, 0)).Where(i => !gotIndex[i]).ToArray();
        }

        foreach (int i in missing)
        {
            if (Listener.IsDisposed)
            {
                break;
            }

            // param_id is ignored when param_index >= 0, so it is left empty.
            var readByIndex = new mavlink_param_request_read_t
            {
                param_index = (short)i,
                target_system = TargetSystem!.Value,
                target_component = TargetComponent,
            };

            var received = await RequestAsync(
                    parameters.Where(v => v.Index == i),
                    () => Listener.Send(in readByIndex),
                    AckTimeout,
                    cancellationToken)
                .ConfigureAwait(false);

            if (received.Value is { } v)
            {
                Record(v);
            }
        }

        return _cache;
    }

    /// <summary>
    /// Sends a request that is answered by a PARAM_VALUE carrying <paramref name="name"/>, and
    /// shapes the result.
    /// </summary>
    private async Task<ParameterOutcome> RequestByNameAsync(string name,
                                                            IObservable<Parameter> parameters,
                                                            Action send,
                                                            TimeSpan perAttempt,
                                                            long started,
                                                            CancellationToken cancellationToken)
    {
        // string.Equals rather than ==: a nameless reply is a null here, which never matches.
        var (received, attempt) = await RequestAsync(
                parameters.Where(v => string.Equals(v.Name, name, StringComparison.Ordinal)),
                send,
                perAttempt,
                cancellationToken)
            .ConfigureAwait(false);

        // No explicit cache write: the passive feed has already recorded the reply.
        return received is null
            ? ParameterOutcome.Timeout(name, Math.Max(Attempts, 1), Stopwatch.GetElapsedTime(started))
            : ParameterOutcome.FromReceived(name, received, attempt, Stopwatch.GetElapsedTime(started));
    }

    /// <summary>
    /// Sends, waits for the first matching reply, and retries on timeout up to <see cref="Attempts"/>.
    /// </summary>
    /// <remarks>
    /// The wait is armed before each send, for the reason <see cref="MavCommander"/> gives: the
    /// listener does not replay, and a reply can beat the next statement.
    /// </remarks>
    /// <param name="replies"> The matching replies. </param>
    /// <param name="send"> Sends the request once. </param>
    /// <param name="perAttempt"> Per-attempt budget. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The reply and the attempt it answered, or null if none came. </returns>
    private async Task<(Parameter? Value, int Attempt)> RequestAsync(IObservable<Parameter> replies,
                                                                     Action send,
                                                                     TimeSpan perAttempt,
                                                                     CancellationToken cancellationToken)
    {
        for (int attempt = 1; attempt <= Math.Max(Attempts, 1); attempt++)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(perAttempt);

            var wait = replies.FirstAsync().ToTask(deadline.Token);

            try
            {
                send();
            }
            catch
            {
                // The wait is live; cancel to tear down its subscription and observe the orphan.
                deadline.Cancel();
                AbandonedTask.Observe(wait);
                throw;
            }

            try
            {
                return (await wait.ConfigureAwait(false), attempt);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // This attempt timed out; retry if attempts remain.
            }
            catch (InvalidOperationException) when (Listener.IsDisposed)
            {
                // Listener disposed under the wait: the stream completed empty. Report no reply.
                break;
            }
        }

        return (null, 0);
    }

    /// <summary>
    /// Records one PARAM_VALUE in <see cref="CachedParameters"/>. The only place the cache is written.
    /// </summary>
    /// <remarks>
    /// Runs on the listener's parser thread, as the passive feed's observer. A nameless PARAM_VALUE is
    /// refused explicitly rather than left to the dictionary's null-key throw: <see cref="Guarded{TIn, TOut}"/>
    /// would contain that, but report it as a subscriber fault, which misnames a bad message as a bug.
    /// </remarks>
    /// <param name="p"> The reported parameter. </param>
    private void CacheParameter(Parameter p)
    {
        if (p.Name is string name)
        {
            _cache[name] = p;
        }
        else
        {
            Report(new MavMessageException(
                nameof(ParameterRx),
                $"A PARAM_VALUE, index: [{p.Index}] arrived with an empty param_id and was dropped: it cannot be cached or "
                + "matched to a request.",
                p.SystemId,
                p.ComponentId));
        }
    }

    /// <summary>
    /// The guard for every parameter operation: not disposed, and a vehicle to address.
    /// </summary>
    /// <remarks>
    /// Once this returns, <see cref="TargetSystem"/> is non-null as well, which is why callers can
    /// address requests with <c>TargetSystem!.Value</c>. The replies need no such help: each
    /// <see cref="Parameter"/> carries the <see cref="Parameter.SystemId"/> that sent it.
    /// </remarks>
    /// <returns> The discovered vehicle's PARAM_VALUE stream. </returns>
    private IObservable<Parameter> RequireParameters()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        // Keyed on the state rather than TargetSystem: the state flips last in StartAsync, so once it
        // reads Started everything it publishes is set. TargetSystem is written first and would not do.
        if (!IsStarted)
        {
            throw new InvalidOperationException(
                $"No vehicle has been discovered yet, so there is nothing to address parameters to. "
                + $"Call {nameof(StartAsync)} first.");
        }

        return Volatile.Read(ref _parameters)!;
    }

    /// <summary>Checks a <c>param_id</c> before anything is sent.</summary>
    /// <param name="name"> The <c>param_id</c>. </param>
    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentNullException(nameof(name));
        }

        if (name.Length > Param.MaxIdLength)
        {
            throw new ArgumentOutOfRangeException(nameof(name), $"param_id must be ≤ {Param.MaxIdLength} characters.");
        }

        // MAVLink defines param_id as 7-bit ASCII, so one character is one byte and the length check
        // above is the wire limit.
        if (!System.Text.Ascii.IsValid(name))
        {
            throw new ArgumentException("param_id must be ASCII.", nameof(name));
        }
    }
    #endregion

    #region IDisposable Support

    /// <summary>
    /// Stops the commander, then the listener.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The order is the point. The commander does not own the listener but its
    /// <see cref="GcsHeartbeat"/> sends on it, and <see cref="GcsHeartbeat.Dispose"/> blocks for an
    /// in-flight tick, so nothing is on the wire by the time the listener closes. Reversed, the
    /// heartbeat fires into a disposed socket -- survivable, because the tick swallows it, but it
    /// leaves a timer running against a dead object for as long as the process lives.
    /// </para>
    /// <para>
    /// Correct whether or not <see cref="StartAsync"/> ever ran, and idempotent across both disposal
    /// paths.
    /// </para>
    /// </remarks>
    public void Dispose()
    {
        if (!ClaimTeardown())
        {
            return;
        }

        OnDisposing();
        StopParameters();
        StopCommander();
        Listener.Dispose();
        StopErrors();
    }

    /// <summary>
    /// Tears down exactly as <see cref="Dispose"/> does, without blocking a thread on the listener's
    /// receive-loop join.
    /// </summary>
    /// <remarks>
    /// Preferred wherever the caller is already asynchronous -- see
    /// <see cref="BroadcastListener.DisposeAsync"/> for why the join is better awaited than blocked on.
    /// </remarks>
    /// <returns> A task that completes once teardown is done. </returns>
    public async ValueTask DisposeAsync()
    {
        if (!ClaimTeardown())
        {
            return;
        }

        OnDisposing();
        StopParameters();
        StopCommander();
        await Listener.DisposeAsync().ConfigureAwait(false);
        StopErrors();
    }

    /// <summary>Takes ownership of teardown, once, whichever disposal path got here first.</summary>
    /// <returns> True for the caller that claimed it, false for every other. </returns>
    private bool ClaimTeardown() => Interlocked.Exchange(ref _disposed, 1) == 0;

    /// <summary>
    /// Stops the commander if there is one.
    /// </summary>
    /// <remarks>
    /// Null when <see cref="StartAsync"/> was never called or did not find a vehicle, which is an
    /// ordinary way for a controller to end its life -- the simulator was not running.
    /// </remarks>
    private void StopCommander() => Volatile.Read(ref _commander)?.Dispose();

    /// <summary>
    /// Stops the passive parameter cache feed, if there is one. The cache itself stays readable.
    /// </summary>
    private void StopParameters() => Interlocked.Exchange(ref _parameterCacheFeed, null)?.Dispose();

    /// <summary>
    /// Completes this controller's part of <see cref="Errors"/>, so a subscriber sees it end.
    /// </summary>
    /// <remarks>
    /// Last, after the listener, because the listener is what feeds it: its parser thread is where
    /// faults are reported from. Completed but deliberately not disposed. If the listener's join gave
    /// up on its receive loop, a late report can still arrive; a completed subject ignores it, where a
    /// disposed one would throw it back onto the parser thread.
    /// </remarks>
    private void StopErrors() => _errors.OnCompleted();
    #endregion

    #region private members

    private const int NotStarted = 0;
    private const int Starting = 1;
    private const int Started = 2;

    /// <summary>Guards <see cref="StartAsync"/> against re-entry. One of the three constants above.</summary>
    private int _state;

    /// <summary>Zero until teardown is claimed, then one. See <see cref="ClaimTeardown"/>.</summary>
    private int _disposed;

    /// <summary>Backs <see cref="TargetSystem"/>. See there for why this is an int.</summary>
    private int _targetSystem = NoTargetSystem;

    /// <summary>Backs <see cref="Commander"/>.</summary>
    private MavCommander? _commander;

    /// <summary>The HEARTBEAT that <see cref="StartAsync"/> discovered the vehicle by. Written once, before the state flips.</summary>
    private mavlink_heartbeat_t _firstHeartbeat;

    /// <summary>The vehicle's PARAM_VALUE stream, built by <see cref="StartAsync"/>.</summary>
    private IObservable<Parameter>? _parameters;

    /// <summary>The passive subscription that feeds <see cref="_cache"/>. Ended by <see cref="StopParameters"/>.</summary>
    private IDisposable? _parameterCacheFeed;

    /// <summary>Backs <see cref="CachedParameters"/>. Written only by <see cref="CacheParameter"/>.</summary>
    private readonly ConcurrentDictionary<string, Parameter> _cache = new(StringComparer.Ordinal);

    /// <summary>
    /// This controller's own faults, merged into <see cref="Errors"/>. Replays one, matching the
    /// listener's error streams.
    /// </summary>
    private readonly ReplaySubject<MavException> _errors = new(1);
    #endregion
}
