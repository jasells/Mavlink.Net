# MavLink.Net.Core

<img src="https://dev.azure.com/xdevapps/MavLink.Net/_apis/git/repositories/CodeGenerator.Task/items?path=/src/Designer-mav-dark.png&versionDescriptor.versionType=commit&versionDescriptor.version=de171a197c0646ae70a9bb1db6a68b5105c93db6&api-version=7.0" alt="MavLink.Net" width="200" height="200" align="left">

Latest release: [![NuGet stable](https://img.shields.io/nuget/v/MavLink.Net.Core)](https://www.nuget.org/packages/MavLink.Net.Core)

Latest build: [![NuGet pre-release](https://img.shields.io/nuget/vpre/MavLink.Net.Core)](https://www.nuget.org/packages/MavLink.Net.Core)

Alpha builds: [Mavlink.Net feed](https://dev.azure.com/xdevapps/MavLink.Net/_artifacts/feed/Mavlink.Net/NuGet/MavLink.Net.Core)
(NuGet source `https://pkgs.dev.azure.com/xdevapps/MavLink.Net/_packaging/Mavlink.Net/nuget/v3/index.json`)

Build status: [![Build status](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/164?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=164&branchName=master-dev) [ReleasePipeline](https://xdevapps.visualstudio.com/MavLink.Net/_release?_a=deployments&view=mine&definitionId=1)

Tests: [![PR validation](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/155?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155&branchName=master-dev) [![Tests](https://img.shields.io/azure-devops/tests/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155) [![Coverage](https://img.shields.io/azure-devops/coverage/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155)

Source [repo](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net) · GitHub [mirror](https://github.com/jasells/Mavlink.Net)

The core of MavLink.Net: MAVLink v2 for .NET. Part of the [MavLink.Net](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net)
packages; `dotnet add package MavLink.Net` adds them all.

- **Zero-allocation encoding and decoding.** Every message is an unmanaged struct laid out exactly as its
  MAVLink payload, so `MavlinkFrameWriter` and `MavlinkFrameReader` copy it to and from a `Span<byte>`
  directly. Text fields are `string` properties; reading or setting one allocates, so on hot paths use
  the matching `<field>_span` accessor, which gives the raw bytes without allocating.
- **Messages as Rx streams.** `BroadcastListener` (UDP) publishes every received message as an
  `IObservable` stream: a publish/subscribe message bus in the spirit of PX4's internal uORB bus, with
  the full power of Rx. Subscribing by message type (`FilterByType<T>()`), filtering by system and
  component, async command/acknowledge handling and composing streams are each a LINQ expression.
- **`MavlinkMessage<T>`**, a typed view of a received frame, so handlers get the decoded payload and its
  header together.
- **Vehicle helpers.** `MavCommander` and `MavController` handle discovery, commands with retries,
  parameters, missions, arming and message rates for any autopilot; PX4 and ArduPilot specifics are in
  [their own packages](#autopilot-libraries).
- **The `minimal`, `standard` and `common` dialects**, generated from the upstream MAVLink XML by
  [MavLink.Net.CodeGen](https://dev.azure.com/xdevapps/MavLink.Net/_git/CodeGenerator.Task), which can generate your own dialects too.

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

`MavController` owns a listener and a commander, discovers the vehicle, and disposes both in the
right order. For the ordinary case of talking to one vehicle, it -- or the autopilot-specific
controller deriving from it (see [Autopilot libraries](#autopilot-libraries)) -- is the entry point:

```csharp
await using var mav = new Px4Controller(localPort: 18570)   // MavLink.Net.Px4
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

var result = await mav.SetModeAsync(Px4Mode.Position, cancellationToken: ct);
await mav.ArmAsync(true, cancellationToken: ct);

using var modes = mav.HeartbeatRx.Subscribe(m => Console.WriteLine(mav.DescribeMode(m.Payload)));  // e.g. "AUTO.MISSION"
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

## Autopilot libraries

Core is autopilot-agnostic: `MavController` handles discovery, parameters, missions, arming
(`ArmAsync`), message rates (`SetMessageIntervalAsync`) and commands for any vehicle. Autopilot
behaviour lives in separate packages, each with a controller deriving from `MavController`:

| Package | Controller | Baseline | Adds |
|---|---|---|---|
| `MavLink.Net.Px4` | `Px4Controller` | **PX4 v1.12** | `SetModeAsync(Px4Mode)`, PX4 mode names in `DescribeMode`, `Px4CustomMode` tables, `SendSetCustomModeAsync` on any commander, the `development` dialect |
| `MavLink.Net.ArduPilot` | `ArduPilotController` | **`ardupilotmega.xml` at the pinned mavlink commit** | `SetModeAsync` for Copter/Plane/Rover/Sub/Tracker modes, per-firmware mode names in `DescribeMode` (firmware inferred from the vehicle type), `ArduPilotMission` home-slot helpers, the `ardupilotmega` dialect and its five includes |

**PX4 baseline.** The mode tables (`Px4CustomMode`, `Px4Mode`) match PX4 v1.12's
`px4_custom_mode.h`. PX4 only ever adds modes, so newer firmware works. Modes added after v1.12
show as `UNKNOWN(n)` until you name them with `Px4CustomMode.RegisterMainMode`/`RegisterSubMode`, the
same way custom firmware names its own.

**ArduPilot baseline.** ArduPilot publishes its mode numbers in `ardupilotmega.xml` (`COPTER_MODE`,
`PLANE_MODE`, `ROVER_MODE`, `SUB_MODE`, `TRACKER_MODE`), so the tables are generated with the dialect
and match the pinned upstream mavlink XML. Nothing is hand-maintained. ArduPilot keeps home as mission
item 0; `ArduPilotController` does not hide that, so item numbers always match the vehicle. Use
`ArduPilotMission.WithHome`/`WithoutHome` to add or strip the slot.

`Px4Controller` registers the `development` dialect when constructed, and `ArduPilotController` registers
`ardupilotmega` and its includes. Import only one dialect's
namespace per file, or use an alias: `development` defines its own `MAV_CMD` with only its additions,
so importing both `MavLink.Net.Dialects.Common` and `MavLink.Net.Dialects.Development` makes `MAV_CMD`
ambiguous (the same applies to `MavLink.Net.Dialects.Ardupilotmega`):

```csharp
using MavLink.Net.Dialects.Common;
using Development = MavLink.Net.Dialects.Development;
```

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
MavlinkRegistry.RegisterDialect(MyCustomDialect.Instance);

// Or piece by piece:
MavlinkRegistry.RegisterMessage<mavlink_my_message_t>();
MavlinkRegistry.RegisterMessages(MyCustomDialect.Instance.Messages);
MavlinkRegistry.RegisterCommand(MY_CMD.DO_MY_THING);  // a single custom command
// All commands in the custom dialect. Keyed by MAV_CMD id, not by name.
MavlinkRegistry.RegisterCommands(MyCustomDialect.Instance.Commands);
```

### Ids, conflicts, and when the rules bend

> **Design rule: don't reuse ids.** In MAVLink a message id or MAV_CMD value means one thing across
> every dialect. Upstream reserves id ranges per dialect (see `all.xml`) to guarantee it. Give a custom
> message or command an id from your own range. Everything below describes how this library copes when
> that rule is broken. It is resilience, not a feature to design around.

**The id is the key.** Both tables, messages by message id and commands by MAV_CMD value, are keyed by
id, as on the wire. Registering an id that is already present compares the two definitions:

| Same id, and... | Outcome | Reported as |
|---|---|---|
| identical definition (re-registering the same dialect) | no-op | `Unchanged` |
| **message:** same wire definition (name, CRC_EXTRA, lengths), different C# struct | **alias**: both structs work, the first stays canonical | `Aliased` |
| **message:** different wire definition | **conflict** | `Conflicts` |
| **command:** same name, different description | no-op; the first description stays | `Unchanged` |
| **command:** different name | **conflict** | `Conflicts` |

**Why the wire definition decides.** A frame carries only the message id. The receiver checks it with
CRC_EXTRA, a seed computed from the message name and every field's type and name, **_order-dependent_** (via CRC_EXTRA). Two definitions that
differ there can't read each other's frames: whichever isn't registered fails with a checksum mismatch.
For commands, only the id goes on the wire; the name is the only thing that can tell two definitions apart.

**Conflicts: the last registration wins.** Under the default `MavlinkConflictPolicy.Replace` the new entry
replaces the old one. The conflict is listed in the returned `MavlinkRegistrationResult` (`HasConflicts`,
`Conflicts`) and traced as a warning. `KeepExisting` keeps the first, and `Throw` refuses and changes
nothing. The CodeGen package warns about the same collisions at build time (MAVGEN001/002, from
`--cs-check-against`).

Check the result at startup, so a collision shows up in your log rather than as dropped frames later:

```csharp
var result = MavlinkRegistry.RegisterDialect(MyCustomDialect.Instance);

foreach (var conflict in result.Conflicts)
{
    // e.g. "Message 150: ACME_STATUS (...) replaced SENSOR_OFFSETS (...)"
    log.Warn($"MAVLink id collision: {conflict}");
}

if (result.Aliased > 0)
{
    // Not an error: the same messages generated into another assembly. Usually means a dialect
    // project generates its includes itself; Emit="root" avoids it.
    log.Info($"{result.Aliased} MAVLink message(s) aliased to already-registered structs.");
}

// Or fail fast instead: Throw refuses the whole registration and changes nothing.
MavlinkRegistry.RegisterDialect(MyCustomDialect.Instance, MavlinkConflictPolicy.Throw);
```

Each `MavlinkRegistrationConflict` carries `Kind` (message or command), `Id`, both definitions
(`Existing`, `Incoming`), and `Outcome` (`Replaced` or `KeptExisting`).

**Where the rules bend:**
- **Several dialects in one process.** Upstream dialects never collide, so a PX4 + ArduPilot fleet simply
  registers `development` and `ardupilotmega` together. The result is a union.
- **The same dialect generated twice.** This happens when two assemblies each generate the same XML,
  e.g. an extension that generates `common` itself, or two vendor packages each shipping a copy of one
  dialect. Their structs are different C# types ( different C#-namespaces, same name ) with identical wire definitions, so they are aliases,
  not conflicts. Sending with either works (each reads its own id and CRC_EXTRA), and receiving decodes
  into either through `FilterByType<T>`/`Payload<T>`. The registry's canonical `PayloadType` for the id
  is the first one registered. Better: generate only your own file (`Emit="root"`, the default) and use
  MavLink.Net's types for what you include.
- **A dialect you don't control reuses an id you need.** Register it without the offending entries; the
  dialect is still listed in `MavlinkRegistry.Dialects`:
  ```csharp
  MavlinkRegistry.RegisterDialect(VendorDialect.Instance,
                                  includeMessage: m => m.MsgId != 150,
                                  includeCommand: c => c.Id != 42001);
  ```
  `RegisterMessages`/`RegisterCommands` take any `IEnumerable`, so LINQ filters work there too.
- **Deliberately overriding a definition** is supported (`Replace`), but every peer must agree on it.
  Anything still sending the original definition is dropped with a checksum mismatch.
- **Conflicting dialects on two vehicles on one link** (vehicle A means one thing by id 150, vehicle B
  another) is the one case a single registry can't serve. Renumbering in one of the dialect XMLs is the
  fix. This library and the companion code-gen task are designed to make that easy. 