This project adds some commonly used helper code for 
.net handling/processing of Mavlink msgs.

* A Udp socket sender/receiver
* Reactive Extensions (Rx) for handling msgs as streams, filtering, and easy async patterns.
* Min - alloc message decoding
* `MavlinkMessage<T>` generic for simpler decoding from the frame/packet non-generic type.

## Disposal

`BroadcastListener` owns a UDP socket, a background receive loop, four Rx subjects and a dedicated
parser thread. Tearing those down in the wrong order publishes messages into a pipeline that has
already gone, so the order matters and the type does it for you -- but two things are the caller's
to get right.

**Dispose the commander before the listener.** `MavCommander` does not own the listener it was given,
and it runs a `GcsHeartbeat` that sends on that listener until the commander is disposed. Declare them
in that order and C# reverse-order disposal handles it:

```csharp
await using var listener = new BroadcastListener(18570);
using var commander = new MavCommander(listener, targetSystem: 1);
```

A commander that is never disposed leaves a timer running for the life of the process, still sending
on a listener that may be long gone. The failures are swallowed, so the only symptom is the thread
pressure it adds everywhere else.

**Prefer `await using` wherever you can.** `BroadcastListener` implements both `IDisposable` and
`IAsyncDisposable`. They do the same work, in the same order; the difference is the join. Teardown
waits for the receive loop to actually stop before it touches the Rx pipeline, and the synchronous
path has to block a thread to do that -- waiting on a loop that itself needs a thread-pool thread to
resume. Under load that is exactly how the join runs out of time. `DisposeAsync` hands the thread
back while it waits. The synchronous path remains supported for callers that cannot await.

If the join does run out of time, `ReceiveLoopJoined` is set to `false` rather than an exception being
thrown: there is nothing the caller can do about it, and throwing from a `using` block's implicit
finally would mask whatever the block was already failing with. A `false` there points at thread-pool
starvation, not at the listener.

**What a pending wait sees.** Disposal completes the message stream, so a `NextAsync` that is still
waiting ends there rather than at its own deadline. It returns `null`, the same as a timeout -- in
both cases nothing arrived and nothing is going to. Anything that touches the listener *after*
disposal throws `ObjectDisposedException` instead: `Send`, and every subscription entry point.

## Putting it together

`MavlinkController` owns a listener and a commander, discovers the vehicle, and disposes both in the
right order. For the ordinary case of talking to one vehicle, it is the entry point:

```csharp
await using var mav = new MavlinkController(localPort: 18570)
{
    AckTimeout = TimeSpan.FromSeconds(1),
    Attempts = 4,
};

if (!await mav.StartAsync(cancellationToken))
{
    // Nothing announced itself within HandshakeTimeout. Not an exception: whether that means the
    // vehicle is off, the link is down or a firewall rule is missing is something only the caller
    // can say. The controller can be started again later.
    return;
}

var result = await mav.Commander!.SendSetCustomModeAsync(Px4CustomMode.Manual, cancellationToken: ct);

using var modes = mav.HeartbeatRx.Subscribe(m => Console.WriteLine(Px4CustomMode.Name(m.Payload.custom_mode)));
```

Construction binds the socket and starts receiving; `StartAsync` waits for a HEARTBEAT and builds the
commander addressed to whichever system sent it. Until that succeeds, `Commander` and `TargetSystem`
are null and the named message streams throw -- nullable for asking whether it is ready, an exception
for using it before it is.

The five named streams (`HeartbeatRx`, `SystemStatusRx`, `AttitudeRx`, `StatusTextRx`, `ParameterRx`)
are filtered to the discovered vehicle and are live, not cached. For anything else in the dialect, or
for cached state, go through `mav.Listener.FilterByType<T>()` and `Listener.Latest<T>()`.

Parameters are the exception: they are not volatile, so the controller caches every PARAM_VALUE the
vehicle reports in `CachedParameters`, keyed by `param_id`. Use `GetParameterAsync` (cache-first unless
`forceRefresh`), `SetParameterAsync` (returns the vehicle's echo, which may be clamped) and
`LoadAllParametersAsync` (returns the cache once the list has streamed in) rather than `ParameterRx`.
Like the streams, these throw until `StartAsync` has succeeded. A PARAM_VALUE with an empty `param_id`
is malformed and is never cached; it is reported on `Errors` instead.

`mav.Errors` is the one place to watch for faults, from construction on. Its main use is logging:
subscribe once at startup and every fault reaches one handler, whichever thread or stream it happened
on. Every item is a `MavlinkException`; its type says what kind of fault it is, and `Origin` names the
stream it came from (`SocketErrors`, `FrameErrors`, `AttitudeRx`, `ParameterRx`, ...):

| Type | Raised when |
| --- | --- |
| `MavlinkSocketException` | the socket reports an error (the original is `InnerException`) |
| `MavlinkFrameException` | a datagram does not decode as a frame (`Status` says why) |
| `MavlinkMessageException` | a message decodes but is unusable, e.g. a PARAM_VALUE with no `param_id` |
| `MavlinkSubscriberException` | your own handler throws: on a controller stream, `Origin` names it; on a raw `mav.Listener` subscription, `Origin` is `Listener` |

The last row matters: handlers run on the listener's parser thread, and an unguarded throw there stops
delivery on every stream. Now it is reported, the handler that threw is unsubscribed, and everything
else carries on. Nothing on `Errors` is thrown. The handler runs on that same thread, so keep it quick.

```csharp
using var faults = mav.Errors.Subscribe(e => log.Warn($"{e.Origin}: {e.Message}"));
using var bugs = mav.Errors.OfType<MavlinkSubscriberException>().Subscribe(e => log.Error(e.InnerException));
```

`Errors` is the safety net, not the only option. To keep a fault with the code that caused it, handle it
in the subscription itself; anything handled there never reaches `Errors`. Which tool depends on where the
throw starts:

- **In your handler:** wrap the body in `try`/`catch`. An `onError` callback does *not* see these; Rx
  does not route an observer's own throw to its `onError`. Catching it yourself also keeps the
  subscription alive. Left uncaught, it is reported as a `MavlinkSubscriberException` and the
  subscription ends.
- **In an operator you chained on** (`Select`, `Where`, ...): Rx routes these to `onError`. Note that
  `onError` is terminal: the subscription ends after it runs. Without one, the throw is reported on
  `Errors` instead.

```csharp
// Handled at the source: logged here, and the subscription keeps receiving.
using var attitude = mav.AttitudeRx.Subscribe(m =>
{
    try
    {
        Display(m.Payload);
    }
    catch (Exception ex)
    {
        log.Warn($"display failed: {ex.Message}");
    }
});

// A throw in the chained Select reaches onError, which ends this subscription.
using var rolls = mav.AttitudeRx
    .Select(m => Convert(m.Payload.roll))
    .Subscribe(Plot, onError: ex => log.Error($"roll conversion failed: {ex.Message}"));
```

```csharp
var qnh = await mav.GetParameterAsync("SENS_BARO_QNH", forceRefresh: true, cancellationToken: ct);
if (qnh.Received) Console.WriteLine($"QNH {qnh.Value} hPa");

var all = await mav.LoadAllParametersAsync(cancellationToken: ct);
Console.WriteLine($"{all.Count} parameters loaded");
```

Use a `BroadcastListener` directly when there is no vehicle to address -- watching the raw stream,
decoding whatever is on the wire. See the Disposal section above for the lifetime rules either way.

## Dialects and registration

Generated code is one namespace per MAVLink XML file. Core ships `minimal`, `standard` and `common`:

```csharp
using MavLink.Net.Dialects.Minimal;   // HEARTBEAT, MAV_TYPE, MAV_AUTOPILOT, ...
using MavLink.Net.Dialects.Standard;  // GLOBAL_POSITION_INT, MAV_BOOL, ...
using MavLink.Net.Dialects.Common;    // everything else in common.xml, MAV_CMD, ...
```

Message structs keep their usual names (`mavlink_heartbeat_t`), and each one describes itself:
`mavlink_heartbeat_t.MsgId`, `.CrcExtra`, `.PayloadLength`, `.Name`. Every struct is unmanaged and
exactly its wire size, so reading and writing never allocates.

- **Text fields** (`char[N]`) are strings: `status.text = "hello"`, `p.param_id`. Setting text longer
  than the field truncates it. `text_span` / `param_id_span` give the raw NUL-padded bytes.
- **Other arrays** are spans over the struct: `hil.controls[3] = 0.5f`. A span can't outlive its struct
  variable, so copy a struct held in a `readonly` field or `in` parameter to a local before taking one.
- **Enum fields are typed**: `heartbeat.type = MAV_TYPE.GCS`, `ack.result == MAV_RESULT.ACCEPTED`, with
  no casts. Where the wire field is narrower than the enum (e.g. `GIMBAL_DEVICE_INFORMATION.cap_flags`),
  the field keeps its wire type and `cap_flags_enum` gives a checked typed view.

**Registration is explicit.** The three built-in dialects are registered when `MavlinkRegistry` is
first used. Nothing else registers itself, so the order you call in is the order that applies:

```csharp
MavlinkRegistry.RegisterDialect(DevelopmentDialect.Instance);
MavlinkRegistry.RegisterDialect(MyCompanyDialect.Instance);

// Or piece by piece:
MavlinkRegistry.RegisterMessage<mavlink_my_message_t>();
MavlinkRegistry.RegisterMessages(MyCompanyDialect.Instance.Messages);
MavlinkRegistry.RegisterCommand(MY_CMD.DO_MY_THING);
MavlinkRegistry.RegisterCommands(MyCompanyDialect.Instance.Commands);
```

Message and command ids are meant to be unique across dialects (upstream guarantees it for its own),
so registering several -- PX4's `development` and ArduPilot's `ardupilotmega` for a mixed fleet -- is
simply a union. If an id *is* already registered differently, **the last registration wins**. The
conflict is reported in the returned `MavlinkRegistrationResult` (`HasConflicts`, `Conflicts`) and
traced as a warning; pass `MavlinkConflictPolicy.KeepExisting` or `Throw` to change that. Overriding is
supported but not recommended: give a custom message or command its own id. Replacing a message changes
its CRC_EXTRA, so frames from any peer still using the original definition fail with a checksum
mismatch. The generator warns about such collisions at build time (`--cs-check-against`).
