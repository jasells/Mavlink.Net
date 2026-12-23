# mavlink-net-extensible.md — extensible MavLink.Net core + custom dialects

> Lives at the root of `MavLink.Net` on branch `mavlink-net-extensible` (created from `master-dev`).

## Context

Previously a private fork owned everything: a patched `common.xml` with custom messages mixed in, a pymavlink fork whose `mavgen_cs.py` flattens a dialect + all includes into one `mavlink.g.cs` under the global `partial class MAVLink`, and a predecessor library whose span-based decoder (`MavlinkRegistry`) is frozen at type-init from that one generated `MAVLINK_MESSAGE_INFOS[]` table. Nothing outside the core DLL can add messages.

**API baseline:** Public names stay:
- `MavController`, `MavCommander`, `BroadcastListener`
- `MavException` and its subclasses
- `CommandOutcome`/`MissionOutcome`/`ParameterOutcome`
- `MissionPlan`, `QgcPlanFile`

Breaking changes are limited to what the core/dialect split needs.

Target:
- **Public `MavLink.Net`** owns the generic parts: span/Rx protocol core, a runtime-registrable message/command registry, autopilot-agnostic controller bases, upstream dialects (minimal/common, development, ardupilotmega), PX4 and ArduPilot extension libs, and the forked split-layout code generator shipped as a packaged MSBuild task.

> **Scope of this branch: Phases 0–4.** Phase 5 (test app) follows once packages exist. Phases 0–4 are validated by unit tests and golden-vector tests only. Versioning & CI is a separate track after Phase 4.

## Prerequisites (outside the code)
- Add a LICENSE to MavLink.Net (MIT matches MAVLink's generated-code terms). The forked mavgen stays under pymavlink's GPLv3/LGPL; generated output is unaffected.
- **Python 3** on dev machines. It is needed from the Phase 0 gate onward (mavgen), and later by CodeGen and the vector generator.
- **Licensing of templates:** pymavlink's C# templates `MavlinkUtil`/`MavlinkCRC`/`MavlinkParse` derive from Mission Planner (LGPL/GPL). Core reimplements what it needs (marshalling fallback, CRC; `MavlinkCrc.cs` already exists) rather than copying them into MIT source.
- Package feed: **decided later**. Until then use project references plus local `dotnet pack` to a folder feed. Once a feed is chosen, `Publish.ps1` targets that ADO feed.
- **README (TODO):** add `README.md` with links to:
  - the public ADO repo: `https://xdevapps.visualstudio.com/DefaultCollection/MavLink.Net/_git/MavLink.Net`
  - the GitHub mirror (URL TBD, being set up for visibility)

  Follow the XDev.Camera.Maui README pattern: `https://xdevapps.visualstudio.com/XDev.Maui/_git/XDev.Camera.Maui`.

  Also add a **"Why this fork: generator differences"** section, kept in sync with Phase 2. For each item, say whether it is intended as an upstream PR:
  - **Split layout:** one file and namespace per XML dialect, `<namespace>` support, a per-dialect `IMavlinkDialect`, and module-initializer registration.
  - **Runtime-registrable dialects** (the core registry), instead of one flattened `MAVLINK_MESSAGE_INFOS` table.
  - **Blittable payload structs:** arrays as fixed buffers, no `MarshalAs`/managed fields, zero-allocation read and write.
  - **Typed enum fields:** deterministic enum underlying types, with typed accessors where the wire width differs.
  - **`[Flags]` on bitmask enums**, if upstream lacks it.
  - **Existing C# naming kept**, so call sites change only by namespace usings.
  - **Legacy layout kept byte-identical** behind `--cs-layout legacy`.
  - **Golden-vector generator** (`mavgen_vectors.py`).

  Also add a **Unity / .NET Framework note**:
  - `--cs-layout legacy` generator output is standalone C# with no MavLink.Net dependency, and works there.
  - A netstandard2.0 build of core can be added if needed; see "Future: netstandard2.0 target".

## Phase 0 — New major in MavLink.Net
- This branch (`mavlink-net-extensible`, from `master-dev`). Tag current `master-dev` as `legacy/0.3` for anything pinned to 0.3.x. The new major is `1.0.0`; see Versioning & CI (after Phase 4).
- Remove legacy `MavLink.Net.Core`/`Extensions` (Stream `PacketDecoder`, `Packet`, `PacketFactory`, `MAVLINK_MESSAGE_INFOS.First(...)` lookups), `MavTesting` (WinForms), `PacketDecoder` (WPF), `mav-gen/` (vendored py2.7 pymavlink). They stay reachable via the tag; the two apps come back in Phase 5.
- **TFMs:**
  - libraries (core, dialects, Px4, ArduPilot): **net8.0**; move to net10 later
  - tests and benchmarks: **net10.0**
  - CodeGen task: netstandard2.0, as the MSBuild host requires
- **Generated code for the gate:**
  - Generate **upstream** `common.xml` with stock pymavlink's C# generator (legacy single-file layout) as a temporary stand-in until Phase 2.
- - Fix the ReadMe naming drift while porting: it says `MavlinkController`/`MavlinkSocketException`, but the types are `MavController`/`MavSocketException`.
- `MavlinkPayloadBuffer` (the `[InlineArray]` behind `MavlinkMessageFrame`'s private `_payload`) becomes `internal`. **Rule from here on:** keep .NET 8-only types out of public signatures (see Future: netstandard2.0 target).
- Gate: it builds and the unit tests pass against the temporary `common` generation before any refactor.
- **Status: done.** Builds with 0 warnings; 209/209 unit tests pass (pymavlink 2.4.50, Python 3.12).
  - **Known flaky test (not fixed, by choice):** `MavlinkControllerTests.Dispose_StopsTheHeartbeatBeforeClosingTheListener` failed once in VS with `Sent` 2 vs 1.
    - Likely cause: the test snapshots `Sent` *before* `Dispose`, and an in-flight 40ms tick legitimately completes during `Dispose`, because `GcsHeartbeat.Dispose` waits for in-flight callbacks.
    - Fix if it recurs: snapshot after `Dispose` returns, wait a few periods, then assert unchanged. Keep the `Failures == 0` order check.
  - **Flaky test, resolved (Phase 4):** `MavCommanderTests.SendCommandInt_WhenAcked_SendsOnce` failed again under Fine Code Coverage (317 ms, 2 sends).
    - **Confirmed cause:** test timing, not the commander. The "acked first time, so sent once" tests ran with the 75ms per-attempt `AttemptTimeout`. Under coverage instrumentation the loopback round trip can exceed it: attempt 1 times out, the commander legitimately retries, and the vehicle acks both.
    - **Fix:** a new `AckedBudget` (2 s) for tests that expect the first-attempt ack. It's a ceiling, not a cost; the suite's duration is unchanged. Applied to:
      - `SendCommandInt_WhenAcked_SendsOnce`, which also now asserts `Attempts == 1`
      - the `SendOneCommandAsync` helper when `dropFirst == 0` (covering `DoesNotResendWhenAckedFirstTime` and `ReportsOneAttemptWhenAckedFirstTime`, which had the same race)
      - `SendCommandInt_FillsTargetFromTheCommander` (`Attempts = 1`, so its race was receipt-versus-assert)
    - `SendCommandInt_KeepsAnExplicitTarget` never gets an ack (`dropFirst = int.MaxValue`), so it keeps the short budget and now waits for the vehicle to record the command before asserting.
    - Tests that deliberately burn attempts keep 75ms.
    - **Verified:** 5 plain runs and 3 coverage runs, all 280 passing.

- MSBump goes away with the legacy projects (the `.msbump` files and package refs live in `MavLink.Net.Core`/`.Extensions`). Until the CI track lands, csproj `PackageVersion`/`AssemblyVersion` are local placeholders (`1.0.0-local`) in the first `PropertyGroup`, which is where EasyVersion.Core stamps later. No CI script work in this phase.

## Phase 1 — Core contracts + registry (`MavLink.Net`)
New `Dialects/Contracts.cs`:
```csharp
public interface IMavlinkMessage<TSelf> where TSelf : struct, IMavlinkMessage<TSelf>
{
    static abstract uint MsgId { get; }       static abstract byte CrcExtra { get; }
    static abstract int PayloadLength { get; } static abstract int MinPayloadLength { get; }
    static abstract string Name { get; }
}
public interface IMavlinkDialect
{
    string Name { get; } string Namespace { get; }
    IReadOnlyList<MavlinkMessageInfo> Messages { get; }
    IReadOnlyList<MavlinkCommandInfo> Commands { get; }   // MAV_CMD-style entries the dialect adds
}
public readonly record struct MavlinkCommandInfo(ushort Id, string Name, string Dialect, string? Description);
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)] public sealed class MavlinkDialectAttribute(Type dialect) : Attribute;
```
- `MavlinkMessageInfo` gains `MinPayloadLength` and `Dialect`.
- **`MavlinkRegistry` rewrite.** Replaces the type-init `BuildIndex()` over `global::MAVLink.MAVLINK_MESSAGE_INFOS`:
  - Copy-on-write snapshots: a `volatile` reference to an immutable record holding a `FrozenDictionary<uint, MavlinkMessageInfo>`, a `FrozenDictionary<Type, uint>` and a `FrozenDictionary<ushort, MavlinkCommandInfo>`. Writers lock, rebuild and swap; readers on the `MavlinkFrameReader.TryRead` hot path stay lock-free at today's speed.
  - Keep `TryGet`/`TryGetId`/`Count`. Add `Register(IMavlinkDialect, MavlinkConflictPolicy = Throw)`, `Register<T>() where T : IMavlinkMessage<T>`, `Register(MavlinkMessageInfo)`, `TryGetCommand`, `Dialects`, and `RegisterFromAssembly(Assembly)` (scans `[assembly: MavlinkDialect]`).
  - Conflict policy `Throw | KeepExisting | Replace`. Registering an identical entry again is always a no-op, so module initializers and explicit calls can safely overlap.
  - The static facade sits over an instance `MavlinkMessageTable`, so tests get isolated tables.
- **Fix the per-T caches.** `MavlinkFrameWriter.MessageOf<T>` and `BroadcastListener.MsgIdOf<T>` resolve once, as `static readonly` values. That is correct today, because the registry is frozen at type-init. Once the registry is writable, a type used before its dialect registers would cache "unknown" forever.
  - C# can't overload on constraints alone, so there are no separate `IMavlinkMessage<T>` overloads. Instead, one internal resolver, `MessageMetadata<T>`, sits behind `FilterByType`/`Latest`/`NextAsync`/`TryWrite`/`RequestMessageAsync<T>`:
    - If `T` implements `IMavlinkMessage<T>`, it reads `T.MsgId`/`T.CrcExtra` once, through a closed generic created by reflection on first use. This needs no registration and can't go stale.
    - Otherwise it asks the registry and caches only a hit, so a miss is retried until the dialect registers.
  - `FilterByType` resolves lazily per message while `T` is still unknown, so a filter created before registration starts matching afterwards.
  - Constrained convenience APIs with new names can be added later if a compile-time "is a message" check is wanted.
- **Phase 0 bridge (temporary):** until Phase 2 emits split-layout dialects, the legacy generated `MAVLINK_MESSAGE_INFOS` table and `MAV_CMD` enum are wrapped in an internal `IMavlinkDialect` ("common"). The default registry registers it at type-init through the same public API.
- **Templates.** Core owns its own ByValArray marshalling fallback, reimplemented rather than copied from `MavlinkUtil` (see Prerequisites/licensing), and the `Units`/`Description` attributes. Legacy `MavlinkParse`/`MAVLinkMessage` are dropped. Golden vectors replace `MavlinkParse` as the cross-encoder check that `Loopback`/`FakeVehicle` use today.
- `MavCommander.RequestMessageAsync` takes a `uint` id, or a `T : IMavlinkMessage<T>`, instead of the generated `MAVLINK_MSG_ID` enum.
- **Status: done.**
  - New/changed files (all in `src/MavLink.Net/`):
    - `Dialects/Contracts.cs`: `IMavlinkMessage<T>`, `IMavlinkDialect`, `MavlinkCommandInfo`, `MavlinkConflictPolicy`, `MavlinkDialectAttribute`, `MavlinkRegistrationException` (Phase 2 replaced the `Register`/`RegisterFromAssembly` surface and the attribute with explicit `Register*` methods returning `MavlinkRegistrationResult`)
    - `MavlinkRegistry.cs`: `MavlinkMessageTable` plus the static facade
    - `MessageMetadata.cs`
    - `MavlinkMarshal.cs`
    - `Dialects/LegacyGeneratedDialect.cs`: the bridge
  - `RequestMessageAsync(uint)` plus `RequestMessageAsync<T>()`. `MavlinkPayloadBuffer` is now internal.
  - Core no longer calls the generator templates (`MavlinkUtil`/`MavlinkParse`); tests and benchmarks still use `MavlinkParse` as a cross-encoder until golden vectors land.
  - Results:
    - 223/223 tests pass, 14 of them new in `MavlinkRegistryTests`: policies, all-or-nothing, late registration after first use, self-describing write before registration, null and short ByValArray round-trip.
    - `ParseBenchmarks` `TryRead` shows no regression: 75/52/51 ns against the README's 78/56/56 ns, still 0 B.
  - **Deferred to Phase 2:** core-owned `Units`/`Description` attributes. Their names will be decided with the generator; plain `Description` would clash with `System.ComponentModel`.

## Phase 2 — Generator fork (public pymavlink fork, submodule of MavLink.Net)
Fork upstream `ArduPilot/pymavlink` publicly and keep the changes small enough to upstream as a PR:
- `mavschema.xsd` + `mavparse.py`: optional top-level `<namespace>` element. If absent, the namespace is `<root>.Dialects.<PascalCase(basename)>`, with the root from `--cs-namespace-root` (default `MavLink.Net`).
- `mavgen_cs.py`:
  - New `--cs-layout {legacy,split}`, defaulting to `legacy`, which stays byte-identical to today's output.
  - New `--cs-emit {root,all}`.
  - **Type placement (decided):** in split mode, generated structs and enums are top-level types in the dialect namespace, e.g. `namespace MavLink.Net.Dialects.Common; public struct mavlink_heartbeat_t`. There is no `MAVLink` wrapper class.
    - Call sites drop the `MAVLink.` prefix and `using static MAVLink;`, and add the dialect namespace `using`. This is a mechanical change in core and tests.
    - An enum extended across dialects (e.g. `MAV_CMD` in common and ardupilotmega) exists once per namespace, so code that imports both needs an alias or a qualifier.
  - In split mode, each XML file gets its own `<basename>.cs` in its namespace containing:
    - `partial struct mavlink_x_t : IMavlinkMessage<mavlink_x_t>` with the static metadata
    - its own enums; an extending dialect emits only the entries that originate in its file, found via `entry.origin_file`
    - a per-dialect `MessageId` enum
    - `sealed class <Pascal>Dialect : IMavlinkDialect` with a static `Instance`
    - **no** self-registration (no `[ModuleInitializer]`, no `[assembly: MavlinkDialect]`): registration is explicit, see the Phase 2 status
  - No template copies in split mode.
  - **Make every payload struct unmanaged (blittable).** Today array fields (`char[N]` strings and every `type[N]`) are emitted as `[MarshalAs(ByValArray, SizeConst=N)] public byte[] x;`. The array reference makes the struct managed, so `MavlinkMessageFrame.Payload<T>` (the `RuntimeHelpers.IsReferenceOrContainsReferences<T>()` branch) and `MavlinkFrameWriter.TryWrite` fall back to `MavlinkMarshal`, which allocates and reflects.
    - Scale: 89 of the temporary `common` structs.
    - Examples: STATUSTEXT `byte[] text` (50); PARAM_VALUE `byte[] param_id` (16); AUTOPILOT_VERSION `flight_custom_version`/`middleware_custom_version` (8 each); HIL_ACTUATOR_CONTROLS `float[] controls` (16); GPS_RTCM_DATA `byte[] data` (180).
    - Element types are all primitives: byte 83, float 56, uint 8, ushort 5, short 2, sbyte 2, double 1.
    - **Options for the generator:**
      - **`fixed` buffers** (`public fixed byte text[50];`, in an `unsafe struct`). Every element type above is allowed, and they work on netstandard2.0, consistent with the "no .NET 8-only types in public signatures" rule. The cost: element access and span creation need an `unsafe` context in the consumer, unless the generator also emits accessors.
      - **`[InlineArray(N)]` wrapper structs**, generic over element type, one per distinct length. They're safe code, and `Span<T> s = msg.text;` works implicitly. The cost: they're .NET 8-only, so they'd break that rule.
      - Either way, emit convenience accessors for `char[N]` fields, e.g. a `string`-returning `TextString`/`SetText(string)`, or keep using `StringHelpers.EncodeAscii`/`DecodeAscii` over a span.
    - **Payoff:**
      - every message reads and writes with zero allocation
      - the managed branches in `Payload<T>` and `TryWrite` go away
      - `MavlinkMarshal` is deleted
      - struct size equals wire size for every message
    - **API impact:**
      - Field types change from `T[]` to a buffer type.
      - Call sites that assign arrays (`text = bytes`) or treat the field as an array need updating. In core: parameter-id handling in `MavController`/`Parameter` and STATUSTEXT handling. Inventory these at the start of Phase 2.
      - A `--cs-arrays {marshal,fixed,inline}` option keeps legacy output byte-identical.
  - **Typed enum fields.** Upstream's C# generator emits every enum-typed field as a raw integer, with the enum only in a comment:
    - Examples: `public /*MAV_SEVERITY*/byte severity;` (STATUSTEXT), `/*MAV_PARAM_TYPE*/byte param_type` (PARAM_VALUE), `/*MAV_MODE_FLAG*/byte base_mode` (HEARTBEAT), `/*MAV_RESULT*/byte result` (COMMAND_ACK).
    - Scale in the temporary `common`: 167 fields over 102 enums. Callers cast everywhere, e.g. `(byte)MAV_TYPE.GCS`, `(MAV_RESULT)ack.result`.
    - **Proposal:** emit the enum type when the enum's underlying type matches the field's wire width. That keeps the struct blittable and wire-identical.
    - **Width conflicts.** The widths come from the XML and are wire-format, so they are kept as-is:
      - `GIMBAL_DEVICE_INFORMATION`: `cap_flags` is `uint16_t` (`common.xml:7100`) and `cap_flags2` is `uint32_t` (`common.xml:7110`). The flags appear to have outgrown 16 bits. `storm32.xml:307` uses `uint32_t` too.
      - `MAV_BOOL`: `position_valid` is `uint8_t` (`common.xml:6506`); `capture_result` is `int8_t` (`common.xml:6916`).
      - Retyping a field would change the payload layout and CRC_EXTRA.
    - **The actual generator bug:** upstream mavgen_cs sets an enum's underlying type from whichever field it sees last. The generation log prints "X is type …" per use, and the last one wins. That's why `MAV_BOOL` ends up `: sbyte` even though most uses are unsigned.
    - **Fix in split mode:**
      - Give each enum a deterministic underlying type: the widest unsigned type any field uses (`GIMBAL_DEVICE_CAP_FLAGS : uint`, `MAV_BOOL : byte`).
      - Fields whose width equals that type get the enum type directly.
      - Narrower or differently-signed fields keep their wire type and get a typed accessor with a checked conversion, so a flag that doesn't fit fails loudly instead of truncating: `public GIMBAL_DEVICE_CAP_FLAGS cap_flags_enum { get => (GIMBAL_DEVICE_CAP_FLAGS)cap_flags; set => cap_flags = checked((ushort)value); }`.
      - Legacy layout is untouched (byte-identical); retire it once nothing depends on it.
    - Also check that bitmask enums get `[Flags]`.
    - **API impact:** call sites that assign or compare with casts change; the casts become unnecessary or invalid. Inventory in core: `GcsHeartbeat`, `MavCommander` (`DO_SET_MODE`, acks), `MavController` (`param_type`, heartbeat fields), `MissionItems` (`frame`, `command`, `mission_type`). Put it behind the same opt-in as the array change, so `--cs-layout legacy` stays byte-identical.
  - **Keep today's C# naming** so existing call sites compile with only namespace `using` changes:
    - enum prefix stripping (`MAV_CMD.WAYPOINT`)
    - `mavlink_x_t` struct names
    - existing exceptions such as `MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED`
- ~~New `tools/mavgen_vectors.py`~~ **moved to Phase 4** (decided): see Testing through Phase 4.
- **Status: done.** Submodules: `external/pymavlink` (fork `jasells/pymavlink`, work branch `mavlink-net/split-layout`) and `external/mavlink` (upstream XML, pinned at `ecb6b2cb`; it moved from `f39c787b`, and the only change, in `development.xml`, leaves core's generated code identical).
  - **Generator (fork branch `mavlink-net/split-layout`):**
    - `<namespace>` in `mavschema.xsd` and `mavparse.py`; options `--cs-layout {legacy,split}`, `--cs-emit {root,all}`, `--cs-namespace-root`, and the repeatable `--cs-check-against <xml>`.
    - New `generator/mavgen_cs_split.py`; legacy `mavgen_cs.py` is untouched, and legacy output is byte-identical to fork `master` (re-checked: all 7 files).
    - Split output: top-level types per namespace; `IMavlinkMessage<T>` statics; typed enum fields with deterministic underlying types and checked `_enum` accessors; `[Flags]`; per-file enum entries; `MessageId`; `<Name>Dialect` with a static `Instance` and **no self-registration**; `MavlinkUnits`/`MavlinkDescription` attributes; `[Obsolete]` on deprecated messages and entries.
    - **Arrays** are a private `fixed` buffer. Numeric arrays are a public `[UnscopedRef] Span<T> name`. **Text fields (`char[N]`) are a `string name` property** (UTF-8, NUL-padded, truncating on set) plus `Span<byte> name_span` for the raw bytes (`name_bytes` if `name_span` is already a field). Every text field's doc summary ends with a uniform length note, because the XML descriptions mention the limit only sometimes.
    - **Collision warnings:** `--cs-check-against` parses other dialects (with includes) and prints MSBuild-style `warning MAVGEN001` (message id) / `MAVGEN002` (`MAV_CMD` value) for ids defined differently there. Shared includes are skipped, and generation still succeeds. Checked on a scratch dialect reusing id 150 and command 42001 against `ardupilotmega.xml`.
  - **Generated code is committed**: `src/MavLink.Net/Generated/{minimal,standard,common}.g.cs` + `GENERATED-BY.txt` (both commits, XML hashes). `tools/Generate-Dialects.ps1` replaces `Generate-TempCommon.ps1`: it runs the submodule generator from a venv holding only lxml, checks against upstream `all.xml` by default, and `-Check` reports drift. 235 messages, no collision warnings.
    - Upstream `common.xml` includes `standard.xml`, which includes `minimal.xml`, so core has **three** built-in dialects, not two.
  - **Registration is explicit; last registration wins (decided).**
    - The only implicit registration is core's baseline: `minimal`/`standard`/`common`, registered by `MavlinkRegistry`'s static init (`MavlinkMessageTable.CreateWithBuiltIns()`). Every other dialect is registered by an explicit call, so the order is call order.
    - API (facade and table): `RegisterDialect`, `RegisterMessage<T>`, `RegisterMessage(info)`, `RegisterMessages(...)`, `RegisterCommand(info)`, `RegisterCommand<TEnum>(value)`, `RegisterCommands(...)`. Every method takes `MavlinkConflictPolicy` (default `Replace`) and returns a `MavlinkRegistrationResult` (`Added`, `Unchanged`, `Conflicts`, `HasConflicts`).
    - **Conflicts are warnings**: they are resolved, listed in the result as `MavlinkRegistrationConflict(Kind, Id, Existing, Incoming, Outcome)`, and traced. Only the opt-in `Throw` throws. Within a batch the last entry wins too.
    - **Aliases (follow-up).** Ids are the key; a conflict is a different **wire** definition (name, CRC_EXTRA, lengths). A message with the same wire definition from a different C# struct, e.g. one dialect generated into two assemblies, is an **alias**, not a conflict. The first entry stays canonical, the new struct also maps to the id (`TryGetId`), and it's counted in `MavlinkRegistrationResult.Aliased`. Even under `Throw` it isn't refused. Both structs send and decode, because each carries the same id and CRC_EXTRA and the layouts match. Replacing an aliased id unmaps every alias. Commands are unchanged: same id with a different name is a conflict, and a different description alone is a no-op.
    - **Filtered registration (follow-up):** `RegisterDialect(dialect, includeMessage, includeCommand = null, policy)` registers only what passes and still lists the dialect. `RegisterMessages`/`RegisterCommands` already take LINQ.
    - The ReadMe section "Ids, conflicts, and when the rules bend" leads with the design rule (don't reuse ids), then gives an outcome table, why the wire definition decides, a result-checking example, and when the rules bend.
    - **Removed:** `Register(...)` overloads, `RegisterFromAssembly`, `MavlinkDialectAttribute`.
    - Intended use is ids unique across dialects. Upstream guarantees this, and the pinned XML confirms minimal/standard/common/development/ardupilotmega share no message ids, and development/ardupilotmega share no `MAV_CMD` values. So a PX4 + ArduPilot fleet registers both dialects into one table. Overriding is documented as supported but not preferred (ReadMe "Dialects and registration").
  - **Core switch:**
    - The bridge `LegacyGeneratedDialect` and `MavlinkMarshal` are deleted. `Payload<T>`/`TryWrite` throw `NotSupportedException` for a struct with references; that check folds to a constant per closed generic.
    - The `MAVLink.` prefixes and `using static MAVLink` are gone. `MAVLINK_MSG_ID.X` became `mavlink_x_t.MsgId`; a `switch` needs constants, so it uses the per-dialect enum (`Common.MessageId`) through an alias.
    - Enum casts are removed. `(byte)MAV_MISSION_TYPE.MISSION` had compiled only because `MISSION = 0`. `param_id` is assigned as a string, and `ValidateName` now rejects non-ASCII names, since the spec says 7-bit ASCII.
    - The deliberate use of deprecated `MISSION_REQUEST` in mission upload carries a scoped `#pragma`.
    - `StringHelpers.EncodeAscii`/`DecodeAscii` stay (public API, own tests); core no longer uses them.
  - **Tests/benchmarks:**
    - `MavlinkParse` is replaced by `MavlinkFrameWriter` (tests: `Helpers/Frames.cs`). The independent cross-encoder check lapses until the Phase 4 golden vectors, which is accepted.
    - Benchmark `Legacy`/`MavlinkParse` baselines are removed; the README keeps the historical numbers.
    - New `GeneratedDialectTests` (seed of Phase 4 `DialectConformance`): every struct unmanaged with `SizeOf == PayloadLength`; self-metadata matches registration; built-ins registered with no call and re-registration a no-op; no module initializers; namespace/own-entries rules; text round-trip/padding/UTF-8-boundary truncation; spans over numeric arrays; typed enums, underlying widths, checked accessor overflow, `[Flags]`, units/description attributes.
    - `MavlinkRegistryTests` was rewritten for the new API.
  - **API: `RequestMessageAsync` returns an outcome type, not a tuple (follow-up).**
    - `MessageRequestOutcome(Ack, MavlinkMessageFrame? Message)` comes from the id overload, and `MessageRequestOutcome<T>(Ack, MavlinkMessage<T>? Message)` from the typed one.
    - The pair mirrors `MavlinkMessageFrame`/`MavlinkMessage<T>`: composition, because structs can't inherit. `As<T>()` types an untyped outcome and checks the frame id against `T.MsgId`; an implicit conversion drops the type.
    - The typed overload and type are constrained to `T : struct, IMavlinkMessage<T>`, so they need no registry lookup to send. The broader constraint question is an open decision in Phase 4.
    - Member names and deconstruction match the old tuple, so call sites are unchanged. With 6 new tests the total is **260/260**.
  - **Results:** build 0 warnings; **254/254 tests pass** (`dotnet test --project tests/MavLink.Net.Tests/MavLink.Net.Tests.csproj`; under MTP a bare path finds zero tests). `ParseBenchmarks` `TryRead`: 71/49/49 ns (Attitude/EstimatorStatus/PositionTarget), 0 B; `+ Payload<T>` 86/64/63 ns, 0 B. No regression against Phase 1 (75/52/51 ns), on a different machine.
- Collision note: mavgen still runs `check_duplicates` over includes. 

## Phase 3 — `MavLink.Net.CodeGen`: packaged MSBuild task
This is a custom build task shipped in a NuGet package, following the same pattern as `Xdev.Android.MavenBindings`. That fork's own files couldn't be listed anonymously, so the details below come from its public upstream `jpobst/Prototype.Android.MavenBindings`. Before implementing, check the fork for anything it changed.

**Decisions (2026-11-26, these supersede the bullets below where they differ):**
- **The fork matches the pattern.** It also adds a generated `deps.json`, `.pdb` files in the package, LICENSE/README/icon package content, and a `.targets` named after the assembly (`$(MSBuildThisFileName).dll`). Its ILRepack step exists only because it has five NuGet dependencies. **This task has none** (BCL only: process, hashing, text), so there is no ILRepack and no copy-local dependency packaging.
- **The generator is bundled in the package, with no pip and no download.** The C#-path pymavlink files (`generator/{mavgen,mavparse,mavgen_cs_split}.py`, `mavschema.xsd`, `tools/mavgen.py`, `__init__.py`s; about 100 KB, stdlib only) ship under `tools/pymavlink/`, copied from the `external/pymavlink` submodule at pack time, so the package version *is* the generator pin. `MavlinkGeneratorPath` overrides the location; core's dogfood points it at `external/pymavlink`. lxml is optional: validate when it is importable, else `--no-validate` plus a build message.
  - Alternatives considered: a source-archive download at a pinned sha (needs network, adds a cache and unzip), pip install from git (pymavlink's `setup.py` generates every dialect at install and a git install has no submodule), a frozen PyInstaller exe (per-OS binaries, antivirus noise), and embedded Python (IronPython stops at 3.4; pythonnet still needs CPython). A **C# reimplementation** (e.g. a Roslyn source generator) is viable later, since the golden vectors could prove equivalence, but it would be its own phase.
  - **Licensing:** the bundled files are GPL-3.0-or-later (`mavgen.py` header; the repo says "(L)GPL v3"). The task *runs* them as a separate process and does not link them, which is aggregation, so the task DLL stays MIT. Package license expression: `MIT AND GPL-3.0-or-later`, plus `THIRD-PARTY-NOTICES` (files, license, fork URL). pymavlink's COPYING says generated code is under different terms, and the package is a development dependency, so nothing GPL reaches consumers' binaries. Added to the company sign-off item.
  - **README:** Python 3 is a declared requirement only for machines that regenerate.
- **Output is committed, behind a hash gate.** `Generated/<dialect>/*.g.cs` (one file per message, plus `Enums.g.cs` and `<Name>Dialect.g.cs`; see `split-dialect-msgs.md`) lives in the project and is committed, along with `MavlinkBuildInfo.g.cs` recording the hashes of the XML closure, the generator files and the options. Python runs only when a hash differs. If it differs and no Python is found, the build fails with a clear error. `Clean` never deletes committed output.
- **"Is it a dialect?" input:** a new fork option `--cs-namespace <ns>` sets the namespace of the **root XML only**, from `MavlinkDialect` `Namespace` metadata. Includes keep `<namespace>` or the default rule, which matches how the MavLink.Net packages are generated, so `acme.xml`'s typed fields resolve to `global::MavLink.Net.Dialects.Common.MAV_CMD`. (`--cs-namespace-root` changes includes too, which is wrong for an extension.) A namespace map is deferred until a package uses a non-default root. Extension projects get a build message reminding them to call `MavlinkRegistry.RegisterDialect(<Name>Dialect.Instance)`.
- **Core dogfoods the task in Phase 3.** It imports the task from the in-repo project rather than the package, `tools/Generate-Dialects.ps1` is deleted, and the committed minimal/standard/common output must stay byte-identical. A scratch consumer of the packed `.nupkg` from a local folder feed proves the package layout.

**Status: implemented; the fork's `--cs-namespace` change is not yet committed or pushed.**
- **Fork:** `--cs-namespace <ns>` names the root XML only, overriding its `<namespace>`. Checked on a scratch extension: its types land in its own namespace, and its `MAV_FRAME`/`MAV_CMD` fields are `global::MavLink.Net.Dialects.Common.*`.
- **`src/MavLink.Net.CodeGen`** (netstandard2.0, BCL only):
  - `MavlinkGenerate` (a plain `Task`, not `ToolTask`, because it runs one mavgen per dialect and parses the output).
  - `IncludeClosure` resolves includes from the includer's folder and then `MavlinkIncludePath`. It stages flat under `obj/mavgen/`, rewriting `<include>` to bare names, because mavgen only looks next to the includer.
  - `BuildInfo` is the manifest and hash gate.
  - `Python` handles discovery (`MavlinkPython`, then `py -3`/`python3`/`python`, then per-user installs) and runs the generator.
  - `MavgenOutput` maps mavgen's `file(line): warning CODE:` lines to MSBuild diagnostics, pointed back at the user's file rather than the staged copy.
- **Hash gate:**
  - `inputs-hash` covers each closure file's LF-normalised content, the bundled generator files and the options (Emit, Namespace, WireProtocol). `CheckAgainst` is excluded because it only adds warnings.
  - It is written into the committed `Generated/MavlinkBuildInfo.g.cs`, together with an `internal static class MavlinkBuildInfo` holding `InputsHash`, `GeneratorHash` and per-file `XmlHashes`, for the Phase 4 golden-vector staleness guard.
  - On a match: no Python and no writes. On a mismatch: regenerate, or error MAVGEN010 if there's no Python.
  - Publishing removes only files the previous manifest listed.
- **Diagnostics:**
  - MAVGEN001/002: collisions, warnings.
  - MAVGEN010: no Python.
  - MAVGEN020–025: XML, include and metadata problems.
  - MAVGEN030–032: generator missing, timed out or failed. A generator failure is one error carrying the exception line; the full output appears at `-v:d`.
- **build/ props and targets:**
  - The props set the defaults and `AllowUnsafeBlocks`.
  - The targets define `MavlinkCodeGen` (before `BeforeCompile`/`CoreCompile`, skipped in design-time builds, which use the committed files). It adds generated files to `Compile` only when not already globbed, comparing on `FullPath`: a literal `Remove`/`Include` double-compiled them (CS2002).
  - Upstream `all.xml` is checked by default (`MavlinkCheckAgainstUpstream`).
  - `Clean` removes only `obj/mavgen`.
  - `MavlinkUseTaskHost` runs the task out of proc, so this repo can rebuild the task DLL.
- **Package:**
  - `tasks/netstandard2.0/` (dll, pdb, xml docs)
  - `build/` (props, targets)
  - `lib/netstandard2.0/_._`
  - `tools/pymavlink/` (the 9 C#-path files plus COPYING)
  - `message_definitions/v1.0/*.xml` (19 files)
  - README and `THIRD-PARTY-NOTICES.txt`
  - license `MIT AND GPL-3.0-or-later`, and `developmentDependency`
  - Packing core shows no CodeGen dependency leaking into `MavLink.Net`.
- **Core:** it imports the task from the in-repo project and generates `common.xml` with `Emit="all"` from the submodules. Output is **byte-identical** to the committed minimal/standard/common, and `GENERATED-BY.txt` is replaced by `MavlinkBuildInfo.g.cs`.
- **The scratch consumer found a real bug.** The bundle lacked `generator/mavcrc.py`, which `mavparse` imports lazily for CRC_EXTRA. In-repo builds can't see that. The fix:
  - `GeneratorFiles` is now the single list that is hashed and bundled.
  - The tests run the generator from a copy of only that list.
  - A test checks that the csproj packs every file on it.
- **Verified:**
  - **Tests:** `MavLink.Net.CodeGen.Tests` 22/22. They run the real task against scratch dialects. Python cases skip without Python; the gate cases don't need it. Coverage:
    - generate root-only in its own namespace
    - an unchanged second run needs no Python
    - line endings alone don't regenerate
    - XML or namespace changes regenerate
    - MAVGEN010 without Python
    - a collision warning lands on the user's file
    - stale outputs are removed while hand-written files are kept
    - include, metadata and generator-path errors
    - closure order, Pascal names, output parsing
  - **Scratch consumer** (`obj/scratch`, packages only, from a local folder feed): the first build generates and compiles a file that didn't exist at evaluation; the program registers and round-trips `ACME_STATUS` (typed `MAV_FRAME`, `char[8]` as string); the second build skips; `dotnet clean` keeps `Generated/`.
  - **Visual Studio 18 `MSBuild.exe`** (.NET Framework host): a full regenerate-and-build works.
  - **Solution:** builds with 0 warnings apart from `NU1900` (an unreachable NuGet feed in the local machine config, unrelated to the code); `MavLink.Net.Tests` 260/260.
  - **Not verified: Linux.** There's no Docker or Linux host here. The task avoids Windows-only APIs (`py` and the `%LOCALAPPDATA%` search are skipped when absent), but run it on a Linux agent before relying on it in CI.

Copied from that pattern:
- The task project targets **`netstandard2.0`**, so it loads in Visual Studio's .NET Framework MSBuild as well as `dotnet build`.
- `Microsoft.Build.Utilities.Core` is referenced with `ExcludeAssets="Runtime"`; third-party dependencies use `PrivateAssets="all"`.
- Packaging: `BuildOutputTargetFolder=tasks`, `CopyLocalLockFileAssemblies=true`, the `.targets`/`.props` packed to `build/`, and a `_._` placeholder in `lib/netstandard2.0/`.
- The `.targets` file resolves `$(MSBuildThisFileDirectory)..\tasks\netstandard2.0\` and declares `<UsingTask AssemblyFile=...>` for each task.
- Release builds can ILRepack-internalize dependencies; CI runs `dotnet pack` + `dotnet test` and uploads the nupkg.
- Consumers use `PrivateAssets="All"`, or set `DevelopmentDependency=true` in the package so that happens automatically.

Additions that pattern doesn't have:
- Inputs/Outputs incrementality. The Maven target re-runs on every build.
- Generated `Compile` items, added in the same target.
- A `Clean` target.
- Cache stored under `obj/`, not `%LocalAppData%`. The pip deps are per-project and pinned.

The task:
- `MavlinkGenerate : ToolTask` (wraps `python -m pymavlink.tools.mavgen`). Inputs: `@(MavlinkDialect)` items with metadata `Emit`, `Namespace`, `WireProtocol`. Outputs `[Output] ITaskItem[] GeneratedFiles` under `$(MavlinkGeneratedDir)/<dialect>/*.g.cs`.
- Async work is wrapped as `ExecuteAsync().GetAwaiter().GetResult()`, as in `MavenDownloadTask`.
- C# port of the predecessor's codegen script logic (no `powershell.exe`, so Linux CI works):
  - include-closure resolution
  - LF-normalised content hash plus manifest recorded in `MavlinkBuildInfo.g.cs` as the authoritative gate
  - staging dir under `obj/`; publish wipes only `*.g.cs`
  - python discovery (`py -3`/`python3`/`python`)
- pymavlink acquisition: pip-install the public fork at a **pinned commit** (package property, overridable) plus its requirements into `obj/pip-deps`, keyed on that pin. No submodule is needed by consumers.
- Package layout:
  - `tasks/netstandard2.0/MavLink.Net.CodeGen.dll` (+ deps)
  - `lib/netstandard2.0/_._`
  - `build/MavLink.Net.CodeGen.props`, holding defaults: `MavlinkGeneratedDir`, `MavlinkIncludePath`, `MavlinkPymavlinkRef`, `MavlinkCheckAgainst` (default: the bundled upstream `all.xml`, passed as `--cs-check-against`, so id collisions surface as build warnings MAVGEN001/002), and `AllowUnsafeBlocks=true` (generated structs declare fixed buffers)
  - `build/MavLink.Net.CodeGen.targets`, which declares the `UsingTask` and defines target `MavlinkCodeGen` with `BeforeTargets="CoreCompile"`. That target has Inputs (dialect XML + include closure + props) and Outputs (stamp) for incrementality, adds `<Compile Include="@(GeneratedFiles)" Exclude="@(Compile)" />`, and cleans staging plus the stamp on `Clean`.
  - `DevelopmentDependency=true`
- **Open question (raised after Phase 2): does the `.csproj` need an explicit input telling the generator it is building a dialect?** Decide before implementing the task. What is already planned, and what might be missing:
  - **Already planned:** the `@(MavlinkDialect)` item marks which XML files to generate. `Emit` chooses root-only or the whole include closure, and `Namespace` overrides the namespace.
  - **Possibly missing: whose types does the closure use?** A dialect project (e.g. `Acme.Mavlink` with `Acme.xml` including `common.xml`) must generate only its own file and use core's `Minimal`/`Standard`/`Common` types, never a second copy. `Emit="root"` covers the files, but nothing tells the generator which namespace an included enum or struct lives in. Typed enum fields in `acme.xml` that reference `MAV_CMD` or `MAV_FRAME` need `global::MavLink.Net.Dialects.Common.X`, and the include's `<namespace>` or default rule must agree with how the referenced package was generated. A project-level input (e.g. `MavlinkReferenceDialect` items or a namespace map) may be needed instead of relying on the default rule.
  - **Possibly missing: is this core or an extension?** Core registers its built-ins itself. An extension project has to register its dialect explicitly (no module initializer). The task could emit a small helper, or at least a build message, so the project knows it must call `MavlinkRegistry.RegisterDialect(<Name>Dialect.Instance)`.
  - **Possibly missing:** the dialect name and the `--cs-check-against` list, per item or per project.
- Upstream XML: MavLink.Net carries `mavlink/mavlink` as a submodule pinned to a tag, used only to build its own dialect packages. Consumers point `MavlinkDialect` at their own XML and resolve `<include>common.xml</include>` via a `MavlinkIncludePath` property that the package defaults to its bundled copy of upstream `message_definitions`.

## Phase 4 — MavLink.Net project layout

**Plan and decisions (2026-11-26; these supersede the older text below where they differ):**
- **Findings:**
  - **Legacy controllers (`origin/master-dev`, `MavLink.Net.Extensions/`)** had few real hooks. Most autopilot behaviour was new subclass methods, and PX4's `RequestDatastream` *hid* the base one with `new`. Legacy bugs not to port:
    - ArduPilot's `ArmSystem` ignores `arm`, so it can't disarm.
    - PX4 `Manual = AUTO << 16` and `RTL = AUTO+LAND`.
    - The clear-ack check compares the result field with the mission type.
    - PX4 sends `MESSAGE_INTERVAL` (the reply message) instead of `MAV_CMD_SET_MESSAGE_INTERVAL`.
    - `ToMissionAck` always returns ERROR.
  - **The tag `legacy/0.3` was never created.** Create it at `942ce46` (`master-dev`) and push it.
  - **Current core:**
    - `MavController` is `sealed` with no protected members. `StartAsync` discards the first heartbeat's autopilot and type.
    - There is no arm, mode, message-interval or clear API.
    - The mission code has no seams, and no test calls it.
    - `FakeVehicle` exists three times (the shared helper with no consumers, the nested copy in `MavCommanderTests`, and the inline one in `MavlinkControllerTests`), and none has a mission protocol.
  - **`ardupilotmega.xml` includes five non-core dialects:** `uAvionix`, `icarous`, `loweheiser`, `cubepilot`, `csAirLink` (18 messages).
- **Decided:**
  - PX4 types move to the `MavLink.Net.Px4` assembly **and namespace**; ArduPilot follows the same pattern.
  - `CommandOutcome.Command` stays `MAV_CMD`. A dialect command is carried as `(MAV_CMD)id`, and a new `CommandName` plus `ToString()` resolve the name via `MavlinkRegistry.TryGetCommand`.
  - `MavLink.Net.ArduPilot` has **one `MavlinkDialect` item per file** (`ardupilotmega` plus its five includes, each `Emit="root"`, each in its own namespace), all registered by the library.
  - **Scope is core hooks only.** No RC override, `LaunchAsync`, `SERIALn_PROTOCOL` MAVLink 2 negotiation or `REQUEST_DATA_STREAM` (superseded since 2015 by `SET_MESSAGE_INTERVAL`).
  - `RC_CHANNELS_OVERRIDE` is current, not legacy, and `MANUAL_CONTROL` is the joystick alternative PX4/QGC prefer. A generic manual-control feature (both messages, a send timer, explicit release) is a post-Phase-4 item.
- **Core changes:**
  - `MavController` is unsealed; `MavCommander` stays sealed.
  - New `protected virtual Task OnStartedAsync(mavlink_heartbeat_t first, CancellationToken)`, plus public `Autopilot` and `VehicleType` from the first heartbeat.
  - `ArmAsync(bool arm, bool force = false)`: `COMPONENT_ARM_DISARM` (force = 21196), and it can disarm.
  - `SetMessageIntervalAsync(uint msgId | <T>, rate)` via `MAV_CMD_SET_MESSAGE_INTERVAL`.
  - `ClearMissionAsync()` via `MISSION_CLEAR_ALL`.
  - Mission hooks: `protected virtual MissionItem TransformUploadItem(MissionItem)` and `protected virtual IReadOnlyList<MissionItem> OnMissionDownloaded(IReadOnlyList<MissionItem>)` (ArduPilot: seq 0 is home).
  - `protected virtual string? DescribeMode(in mavlink_heartbeat_t)` behind a public `CurrentModeName`.
  - `protected virtual void Dispose(bool)`.
  - `SendCommandAsync` gains `ushort` and `<TCmd> where TCmd : struct, Enum` overloads; the `MAV_CMD` overloads are kept.
  - `MissionItem.Command` keeps `MAV_CMD`, cast the same way.
  - Generic `base_mode` helpers (`BaseModeFlags`, `IsCustomModeEnabled`) stay in core as `MavModeFlags`.
- **`MavLink.Net.Dialects.Development`:** generated `development.xml`, `Emit="root"`.
- **`MavLink.Net.Px4`:**
  - `Px4Controller`, which registers `development`, with `SetModeAsync(Px4Mode)` and `DescribeMode`
  - `Px4CustomMode`, with an extensible name table and corrected values
  - `SendSetCustomModeAsync` as an `IMavCommander` extension, so the `nameof(MavCommander.SendSetCustomModeAsync)` test cases need rewriting
  - `ActuatorControlTargetView`
- **`MavLink.Net.ArduPilot`:** the six generated dialects, `ArduPilotController` with `SetModeAsync(ArduMode)` and `DescribeMode`, Copter/Plane/Rover mode tables, and the home-at-seq-0 mission handling.
- **Tests:**
  - `DialectConformance` (metadata + round trip) runs for every dialect.
  - **Golden vectors:** `tools/mavgen_vectors.py` in the fork, with **4 cases per message**:
    1. all zeros (maximal truncation)
    2. max values (integers all-bits-set; floats a large finite value, never NaN)
    3. seeded random, non-zero
    4. seeded random with the trailing fields and extensions zeroed (partial truncation, old sender)

    The seed is `msgid + case`, so the output is reproducible. Floats are exact in float32, 64-bit integers are strings, and **`char[N]` fields are hex bytes**. One JSON file per dialect goes in `tests/vectors/`.
  - **The C# vector consumer can't use reflection on the `Span<T>` array properties** (ref-struct returns), so it reads and writes payload bytes at field offsets from `Marshal.OffsetOf` (public scalar fields and the private `_name` fixed buffers). Its `xmlHash` guard checks against each assembly's `MavlinkBuildInfo.XmlHashes`.
  - **One shared `FakeVehicle`**, with:
    - the mission microservice
    - `PARAM_REQUEST_LIST`
    - per-command handlers
    - configurable autopilot, type, base_mode and custom_mode
    - a streaming heartbeat
    - the nested and inline copies folded in
  - **Mission tests** (upload, download, set current, clear) and a test controller derived from `MavController`.
- **Also:** fix the core ReadMe's `MavlinkController`/`MavlinkSocketException` naming drift, and rerun the benchmarks.
- **Status:**
  - **Step 1 done:** tag `legacy/0.3` → `942ce46`, pushed.
  - **Step 2 done (core):**
    - `MavController` is unsealed. New `Autopilot`/`VehicleType` (from the first heartbeat), `OnStartedAsync`, `ArmAsync`, `SetMessageIntervalAsync(id | <T>)`, `ClearMissionAsync`, and the mission hooks `TransformUploadItem`/`OnMissionDownloaded`.
    - `OnStartedAsync` runs after the controller is started, outside the start try/catch, so a derived class's setup failure doesn't roll back a live commander.
    - `SendCommandAsync` gains `ushort` and `<TCmd>` overloads. `CommandOutcome.CommandName` resolves through the registry, then the `MAV_CMD` name, then the number.
    - `MavModeFlags` is in core (`Describe`, `IsCustomModeEnabled`, `IsArmed`); `Px4CustomMode`'s copies delegate to it until step 5.
    - **Deviations from the plan:**
      - `DescribeMode` is **`public virtual`** with no `CurrentModeName`, because `Listener.Latest<T>` is an observable, not a stored value. Use `HeartbeatRx.Select(h => mav.DescribeMode(h.Payload))`.
      - Teardown uses a **`protected virtual OnDisposing()`** hook called by both `Dispose` and `DisposeAsync` while the commander and listener are alive, instead of `Dispose(bool)`.
    - Tests: 270/270, including 4 new ones (numeric and enum command ids with range rejection, `CommandName`, `MavModeFlags`). The controller-level arm/interval/clear/hook tests come in step 3 with the shared `FakeVehicle`.
  - **Step 3 done (test infrastructure + mission coverage):**
    - **One shared `FakeVehicle`.** The nested copy in `MavCommanderTests` (231 lines) was a drop-in for the shared one and is deleted. The `MavlinkControllerTests` inline vehicle is kept: it is a different style, injecting heartbeats through `Loopback` to test the controller's own lifecycle, not a duplicate.
    - **The shared vehicle gains:**
      - a configurable heartbeat (`Autopilot`, `VehicleType`, `BaseMode`, `CustomMode`) with optional streaming (`HeartbeatInterval`)
      - arming reflected in `BaseMode`
      - per-command `ResultFor`
      - `PARAM_REQUEST_LIST`
      - the mission microservice: request-driven upload, `UseLegacyMissionRequest`, `DropMissionItems`, download, clear, set current
      - `StartControllerAsync(create:, configure:)` for derived controllers and vehicle setup
      - idempotent `DisposeAsync`
    - **`MavControllerVehicleTests`** (new port band 21250, 20 tests):
      - Autopilot/VehicleType
      - arm and disarm, forced arm, denied arm
      - message intervals (µs, default, stop, zero rejected before sending)
      - pre-start guards
      - base `DescribeMode`
      - mission upload (also legacy requests and a resend after a dropped item), download round trip with the closing ack, empty download, clear, empty upload, set current (valid and out of range)
      - a derived controller exercising every hook (`OnStartedAsync` after start, `TransformUploadItem`, `OnMissionDownloaded`, `DescribeMode`, `OnDisposing` exactly once)
      - `OnStartedAsync` throwing propagates while the controller stays started
    - **Result: 290/290**, stable across 3 consecutive full runs. **These are the first tests of the mission protocol.** The existing upload/download/set-current code passed them unchanged.
  - **Step 4 done (`MavLink.Net.Dialects.Development`):**
    - The in-repo CodeGen wiring now lives in **`src/CodeGen.InRepo.props/.targets`**: generator and XML from `external/`, the task assembly from the task project's output, the out-of-proc task host, the task project reference, the registration hint off, and `NoWarn CS1591`. A dialect project imports the pair and adds `MavlinkDialect` items. Core uses it too, and is unchanged (same inputs hash, no regeneration).
    - **New project** (net8.0, references core): `development.xml`, `Emit="root"`.
      - Generated: 15 messages in `MavLink.Net.Dialects.Development`, plus its own `MAV_CMD` holding only development's entries.
      - Typed fields from the include point at core's `MavLink.Net.Dialects.Common.*`, with no second copy of common. This is the first real use of the Phase 3 `--cs-namespace`/`Emit="root"` design outside core, and it worked first time.
    - **`DevelopmentDialectTests` (6 tests):**
      - namespace and only its own entries
      - registers into a built-ins table under `Throw` with no conflicts and no aliases
      - typed fields are core's types, and the assembly contains no `Common` namespace
      - every struct unmanaged and exactly its wire size
      - command enum holds only development's entries
      - a message round-trips once registered
    - **Result: 296/296.** The solution builds with 0 warnings (except NU1900) with Python unavailable.
  - **Step 5 done (`MavLink.Net.Px4`):**
    - **PX4 baseline: v1.12** (decided). Mode tables verified against PX4 **v1.12.3** `src/modules/commander/px4_custom_mode.h` (fetched). Corrections to the old core table:
      - main mode 9 is `SIMPLE`, not `KNOBS`
      - AUTO sub mode 7 is `RESERVED_DO_NOT_USE` ("was RTGS, deleted 2020-03-05") and is now unnamed, so it prints as `AUTO.UNKNOWN(7)` unless a firmware names it (Griffon's RTGS belongs in the Griffon lib)
      - `FOLLOW_TARGET = 8` and `PRECLAND = 9` were added
      - the POSCTL sub mode `ORBIT = 1` is now handled (the old code assumed only AUTO had sub modes)

      The README names the v1.12 baseline, and the NuGet version is to match (owner).
    - **Moved into `MavLink.Net.Px4`** (namespace `MavLink.Net.Px4`):
      - `Px4CustomMode`: constants; mutable name tables with `RegisterMainMode`/`RegisterSubMode` for newer or custom firmware; the `base_mode` helpers removed (use core `MavModeFlags`)
      - `ActuatorControlTargetView`: documented, the stray duplicate summary removed, `Packet` now get-only
      - `SendSetCustomModeAsync`, as an `IMavCommander` extension (`Px4CommanderExtensions`), removed from `IMavCommander`/`MavCommander`
    - **New `Px4Mode`** (a main/sub record struct): named QGC modes (Manual … PrecisionLand), plus `CustomMode`/`Name`/`FromCustomMode`. Legacy `Manual = AUTO<<16` and `RTL = AUTO+LAND` are fixed by construction.
    - **New `Px4Controller : MavController`:** the ctor registers `DevelopmentDialect`; `SetModeAsync(Px4Mode)`, static `ModeOf(heartbeat)`, PX4 `DescribeMode`. The base `RequireCommander()` is now `protected`, for derived controllers' commands.
    - **Found a port clash I introduced in step 2.** Step 2's two command tests used offsets 17/18, which the `CommandMethods_ThrowAfterDispose` theory passes through `[InlineData]` (invisible to a `BasePort + N` grep). They were moved to 24/25. When checking ports, also check offsets passed as data.
    - **Tests:** `Px4ControllerTests` (new band 21300) cover dialect registration on construction, `SetModeAsync` encoding, the pre-start guard, `DescribeMode`/`ModeOf` from a streamed heartbeat, the base fallback without the custom flag, every named mode's firmware name and round trip, custom-mode registration, and the extension on any commander. The `MavCommanderTests` PX4 cases were updated to v1.12. The test aliases the development namespace, because importing both it and Common makes `MAV_CMD` ambiguous (as the README warns).
    - **Result: 321/321**, stable across 2 runs.
    - **Follow-up: dialect-specific test projects.** New **`tests/MavLink.Net.Px4.Tests`** holds `DevelopmentDialectTests`, `Px4ControllerTests` and the new `Px4CustomModeTests`, which takes the PX4 cases out of `MavCommanderTests` (DO_SET_MODE encoding, union decode, names, and the extension-after-dispose case from the dispose theory). `MavLink.Net.Tests` is core-only again, with no PX4/development references.
      - Shared helpers (`FakeVehicle`, `Frames`, `Loopback`) are **linked**, not copied. A real test-kit project comes with `DialectConformance` in step 7.
      - Core grants `InternalsVisibleTo` to `MavLink.Net.Px4.Tests` and `MavLink.Net.ArduPilot.Tests`, because the linked `FakeVehicle` uses the commander's internal heartbeat-period ctor. Without it, the call silently bound to the public `bool sendHeartbeat` overload and failed to compile.
      - Totals are unchanged (279 core + 42 PX4 = 321).
      - `MavLink.Net.Standard.sln` is stale: it lists only the legacy projects removed in Phase 0. `MavLink.Net.slnx` is the solution. Recommend deleting the `.sln` (owner to decide).
  - **Step 6 done (`MavLink.Net.ArduPilot` + `tests/MavLink.Net.ArduPilot.Tests`):**
    - **Library:** six `MavlinkDialect` items (`Emit="root"`): ardupilotmega (73 messages), uAvionix (8), icarous (2), loweheiser (1), cubepilot (5), csAirLink (2), each in its own namespace (`MavLink.Net.Dialects.Ardupilotmega`, `.Uavionix`, …). It imports only `Common` globally and reaches ardupilotmega through an `Apm` alias, because it also defines `MAV_CMD`.
    - **`ArduPilotController : MavController`:**
      - the ctor registers all six (`RegisterDialects()`, also public static)
      - `SetModeAsync(uint)` plus typed overloads for `COPTER_MODE`/`PLANE_MODE`/`ROVER_MODE`/`SUB_MODE`/`TRACKER_MODE` (DO_SET_MODE, param1 CUSTOM_MODE_ENABLED, param2 the mode number)
      - `Firmware` and `FirmwareOf(MAV_TYPE)` (multirotor/heli → Copter, fixed wing/VTOL → Plane, rover/boat → Rover, sub, tracker)
      - `ModeName`; `DescribeMode` uses the firmware's table (the same number means LOITER on Copter and FLY_BY_WIRE_A on Plane)
      - arming uses core's `ArmAsync` (component 1); no legacy component-250 special case
    - **ArduPilot baseline: the mode tables are generated from the pinned `ardupilotmega.xml`**, with no hand-maintained table. Named in the README.
    - **Home at seq 0: explicit, not hidden (decided in implementation).** `ArduPilotMission.WithHome`/`WithoutHome`/`HomeOf` helpers. Hiding home would need an item-inserting upload hook *and* a seq offset on set-current and MISSION_CURRENT. Explicit keeps item numbers equal to the vehicle's.
    - **Generator bug found by the struct-size test, and fixed in the fork:** an enum's underlying type was computed from every field in the *generation run*, so a package generating on top of another could assume a width the already-generated referenced type didn't have. ardupilotmega's `MOUNT_CONFIGURE.mount_mode` (`uint8_t`) was typed as common's `MAV_MOUNT_MODE`, which is `int` in core (no common message uses it): **9 bytes for a 6-byte payload, a silent wire corruption.**
      - The fix (`resolve_underlying_types`): an enum's width comes only from fields in the **closure of the file that defines it**, never from files that include it. That makes it a property of the enum, the same for every package. Narrower downstream fields keep their wire type with the checked `_enum` accessor (`mount_mode` + `mount_mode_enum`).
      - **The one core change:** standard's `MAV_BOOL` is now `int` (no standard message uses it), so common's `LANDING_TARGET.position_valid` is `byte` + `position_valid_enum`. That was the same latent mismatch inside core.
      - Development is unchanged apart from its manifest. Core's test was updated, plus a new test of the narrower-field accessor.
      - **The fork change is uncommitted in `external/pymavlink`. It must be committed and pushed (owner OK), then the pin bumped, before a fresh clone's generator hash matches the committed manifests.**
    - **Tests (30):**
      - `ArduPilotDialectTests`: per-dialect message counts and namespaces; all six register over the built-ins with no conflicts/aliases; no copy of core generated; every struct unmanaged with `SizeOf == PayloadLength` (the test that found the bug); command enum has only ardupilotmega entries; a message round-trips
      - `ArduPilotControllerTests` (band 21350): ctor registration; DO_SET_MODE encoding; firmware inference; DescribeMode from a streamed heartbeat and per firmware; FirmwareOf theory; unknown-mode naming; mission helpers; upload/download round trip with the home slot
    - **Result:** core 280, PX4 42, ArduPilot 30, CodeGen 22, all passing, built with Python unavailable.
  - **Step 7 done (conformance, golden vectors, shared test kit):**
    - **`tests/MavLink.Net.TestKit`** (class library, not a test project) replaces the linked files. It holds `FakeVehicle`, `Frames` and `Loopback` (moved; namespace `MavLink.Net.TestKit`, now public), plus:
      - `PayloadLayout`: field offsets by reflection (public scalars, private `_name` fixed buffers via `FixedBufferAttribute`), because `Span` properties can't be reflected
      - `DialectConformance`
      - `GoldenVectors`

      All three test projects reference it. Core grants `InternalsVisibleTo` to `MavLink.Net.TestKit` instead of to each autopilot test project.
    - **`DialectConformance.Check(IMavlinkDialect)`** lists every failure, for any dialect:
      - metadata: dialect name, namespace, lengths, and the struct's static `IMavlinkMessage` members equal to the registration
      - layout: unmanaged, `SizeOf == PayloadLength`, contiguous fields, base fields in MAVLink 2 wire order (largest element first), a field at the extensions boundary
      - a writer → reader round trip, full and with the trailing half zero (truncation)
      - command dialects, and no duplicate command ids

      It proves internal consistency. Cross-implementation agreement is the vectors' job. The XML-derived CRC_EXTRA recomputation the plan sketched is unnecessary: the vectors check CRC_EXTRA against pymavlink's own computation.
    - **`tools/mavgen_vectors.py` (fork, uncommitted):**
      - runs pymavlink's **Python** generator on the same XML in a temp dir and imports the module from the file (self-contained, with its own CRC)
      - 4 cases per message, as agreed: `zeros`, `max` (integers all bits set, floats `float32.MaxValue`, char `0xFF`), `random`, `trailing` (random with the trailing half of base fields and all extensions zero)
      - seeded by `msgid*4+case`, so it is **deterministic** (regenerating gives identical files; verified)
      - JSON: 64-bit integers as strings, `char[N]` as hex, float32-exact values
      - the header carries the XML hash with the same definition as CodeGen's `XmlHashes`, verified equal for `minimal.xml`
    - **`tools/Generate-Vectors.ps1`** writes `tests/vectors/<dialect>.v2.json` for all 10 dialects: **1,364 vectors, 824 KB**, committed (`tests/vectors/README.md`).
    - **`GoldenVectors`** loads a file. For each vector it decodes the frame (header plus fields compared by offset), then re-encodes the vector's fields and compares the frame byte for byte. `CheckXmlHash` compares the file's hash with the dialect assembly's `MavlinkBuildInfo.XmlHashes`.
    - **`GoldenVectorTests`** in each project: core (minimal/standard/common), PX4 (development), ArduPilot (6) each run conformance, vectors (with count = 4 × messages) and the XML hash. Core adds tamper tests proving the checks catch a corrupted frame, a changed field (both decode and encode), and stale vectors.
    - **Result: every one of the 1,364 vectors matched pymavlink in both directions on the first run**, and all 10 dialects conform. Core 292, PX4 45, ArduPilot 48, CodeGen 22. The vector headers say `pymavlink … (with uncommitted changes)` until the fork is committed; regenerating afterwards changes only that header field.
    - **Follow-up (2026-12-23): one test result per message.** `GoldenVectorTests` reported one result per dialect, so a pass didn't say which messages were tested. `Conforms` and `MatchesPymavlink` are now theories with a row per message (`DialectMessages.Rows` in the TestKit), named like `Conforms [common: ATTITUDE (30)]`.
      - The TestKit gains `DialectConformance.CheckMessage`/`CheckCommands` and `GoldenVectors.CheckMessage`; the whole-dialect `Check` methods remain. Vector files are parsed once per process.
      - Command, vector-count and XML-hash checks stay one result per dialect.
      - **Result:** these classes go from 33 results to 715, for about 0.2 s more in total. Core 797, PX4 88, ArduPilot 255, all passing.

| Project | Contents |
|---|---|
| `MavLink.Net` (core) | Protocol: frame reader/writer, `MavlinkMessageFrame`, `MavlinkMessage<T>`, CRC, registry + contracts, `MavlinkUtil`, `BroadcastListener`/socket. **Generated minimal + standard + common** (`--cs-emit all`) in `MavLink.Net.Dialects.Minimal`/`.Standard`/`.Common`, registered as the built-in baseline through the same public API. **Controllers:** `MavCommander`, `MavController` (concrete, unsealed), `Parameter*`, outcomes, `GcsHeartbeat`, mission protocol, `MissionPlan` with a registrable file-format reader table (QGC `.plan` built in), `QgcPlanFile`, Utilities. |
| `MavLink.Net.Dialects.Development` | generated `development.xml` (`--cs-emit root`), used by PX4 |
| `MavLink.Net.Px4` | `Px4Controller : MavController`, `Px4CustomMode` with an extensible name table (custom firmware can add its own modes), PX4 `MavCommander` extension methods (`SendSetCustomModeAsync`, …), PX4 mission quirks, `ActuatorControlTargetView` |
| `MavLink.Net.ArduPilot` | generated `ardupilotmega` (`--cs-emit root`), `ArduPilotController`, `ArduModes` |
| `MavLink.Net.CodeGen` | Phase 3 task package; also used internally by the dialect projects above |
| `MavLink.Net.Tests` | ported UnitTests + generated-code conformance suite + golden-vector tests |
| `tests/vectors/` | committed `<dialect>.v2.json` vectors for minimal/common/development/ardupilotmega |
| `MavLink.Net.Benchmarks` | ported Benchmarks |

Extension points. Today's `MavController` is `sealed partial` with no virtuals, and `MavCommander` is sealed with PX4 methods built in.
- `MavController` keeps its name and stays concrete; it is the generic controller. It is **unsealed**, and `Px4Controller`/`ArduPilotController` derive from it. There is no separate abstract base or `GenericMavController`.
- PX4-only `MavCommander` methods (`SendSetCustomModeAsync`, …) move to `MavLink.Net.Px4` as **extension methods on `IMavCommander`**, so call syntax is unchanged with a `using`. Firmware-specific commands live in their own libraries, as extension methods in the same way.
- The hook list follows the shape of the prior repo (`MavController.cs`, `MissionProtocol/MavControllerMission.cs`, `PX4Mission.cs`, `PX4Controller.cs`, `ArduPilotController.cs` on `legacy/0.3`). It is grafted onto the current code.
- `protected virtual` hooks for: custom-mode encode/decode, arm/disarm, mission upload/clear/item filtering (`FilterMissionItemsReceived`, `FilterMissionItemRequests`, `SendMissionCount`), datastream/message-rate requests, preflight checks.
- `SendCommandAsync` accepts a `ushort` id (or any enum convertible to one), so dialect command enums work. `TryGetCommand` names commands in logs and acks.
- Derived libs have no module initializer. The controller ctor calls `MavlinkRegistry.RegisterDialect(...)` (idempotent), and apps call it explicitly at startup when override order matters (call order is registration order).

**Decided (2026-11-26): keep `T : struct`; don't tighten to `T : struct, IMavlinkMessage<T>` everywhere.** For generated structs, `MessageMetadata<T>` resolves from the type's own statics, so `FilterByType<T>` takes the direct id-comparison branch with no registry involved. Registry-only structs take the fallback branch, which re-checks per message only until the dialect registers and then is a cached static read. So late registration works, a filter created before registration starts matching afterwards, and there's no measurable cost: `ParseBenchmarks` already include it. Constrained APIs stay where they add value (`RequestMessageAsync<T>`, `MessageRequestOutcome<T>`, `RegisterMessage<T>`). The considerations, kept for the record:
- **Where `T : struct` remains:** `BroadcastListener.FilterByType<T>`/`Latest<T>`/`NextAsync<T>`/`Send<T>`, `MavlinkFrameWriter.TryWrite<T>`, `MavlinkMessageFrame.Payload<T>`, and `MavlinkMessage<T>`. These resolve ids through `MessageMetadata<T>`: a static read when `T` implements `IMavlinkMessage<T>`, else a registry lookup that caches only a hit.
- **Already constrained (Phase 2):** `MavCommander.RequestMessageAsync<T>`, `MessageRequestOutcome<T>` and `MessageRequestOutcome.As<T>`.
- **Background:** the loose constraint is historical. In Phase 1 the generated code was the legacy layout, with no `IMavlinkMessage<T>` on any struct. External dialects don't need it: core can constrain on the interface without knowing the types, because the check happens at the caller's compile time. Registration is a separate matter. Receiving always needs the registry, because the reader has only the wire id, whatever the constraint.
- **For tightening:**
  - compile-time "is a message" checks on every API
  - `MessageMetadata<T>`'s registry fallback and its cache-only-a-hit subtlety go away
  - one rule everywhere
- **Against tightening:**
  - Hand-written or registry-only structs, such as the `LateMessage` test struct, must implement the five static members.
  - **The netstandard2.0 option** (see Future) can't use static abstract members (.NET 7+). Its design falls back to a `[MavlinkMessage]` attribute plus registry, so tightening would need `#if` on public signatures or a loose netstandard surface.

## Testing through Phase 4

### a) Generated C# unit tests (conformance suite)
Make it reflection/registry-driven, so every dialect gets coverage automatically. Ship it as a reusable `DialectConformance` helper that Acme can run against its own dialect in Phase 5. For every `IMavlinkDialect` × message:
- **Metadata:** compute `CRC_EXTRA` independently in the test. Parse the source XML and run x25 over the message name plus fields in wire order, the same way pymavlink does. Compare against `T.CrcExtra`. Also check `MsgId`, `PayloadLength`, `MinPayloadLength` (base fields without extensions) and `Name`.
- **Round trip:** fill each field with deterministic values derived from (msgid, field index), covering type ranges, arrays and `char[]` strings. Then writer → reader → `Payload<T>()` must be equal.
- **MAVLink2 specifics:**
  - trailing-zero payload truncation, then re-expansion on read
  - extension fields default to zero when absent
  - v1 framing is rejected or handled per the wire-protocol setting
- **Split layout:**
  - a dialect's `Messages`/enums contain only entries originating in its own file
  - namespaces match `<namespace>` or the default rule
  - the built-in dialects are registered without any call; other dialects only after `RegisterDialect`
  - registering it again is a no-op

**Ported-test gaps to fill.** No existing test covers mission upload/download/set-current or `ActuatorControlTargetView`. `FakeVehicle` (UnitTestsHelpers) grows into a loopback fake autopilot with:
- the mission microservice
- PARAM_REQUEST_LIST
- a pluggable command handler
- a configurable autopilot type and custom mode

Then add mission tests. The older nested `FakeVehicle` in MavCommanderTests is folded into it.

### b) Golden vectors from pymavlink (cross-language)
The vectors are language-neutral: one generator produces them, and every generated language consumes them. If two languages each match the vectors, they match each other, so no pairwise interop harness is needed.

**Generator.** `tools/mavgen_vectors.py` lives in the public pymavlink fork. MavLink.Net, Acme C# and Acme C/C++ all use it at the same pin. It is upstreamable and is run on demand rather than in CI.
- It runs `mavgen --lang=Python3` from the **same XML** into a temp dir. The stock `pymavlink.dialects` may not match the pinned XML, so they aren't used.
- It walks every message in the dialect closure via `mavparse` and builds each one with deterministic field values; nothing is hand-written. Each message gets several cases:
  - `full`: every field is non-zero
  - `truncated`: trailing fields are zero, which exercises MAVLink2 payload trimming
  - `no-ext`: extension fields are zero or absent, for messages that have extensions
- Value rules that keep every language exact:
  - floats are exactly representable in float32 (e.g. `k + 0.5`), with no NaN/Inf
  - `int64`/`uint64` values are written as JSON strings, to avoid precision loss in JSON numbers
  - `char[]` values are strings; arrays are lists
- The header block records the dialect, wire protocol, pymavlink commit, and the **XML content hash**. That hash matches the one the CodeGen manifest records in `MavlinkBuildInfo.g.cs`.

```python
# pymavlink fork: tools/mavgen_vectors.py  (sketch)
mod = generate_python(xml, tmpdir)                    # mavgen --lang=Python3, same XML/pin
mav = mod.MAVLink(None, srcSystem=1, srcComponent=1)
for m in dialect_messages(xml):                       # via mavparse
    for case in cases_for(m):                         # full / truncated / no-ext
        values = deterministic_values(m, case)        # exact-in-float32, int64 as str, ...
        msg = getattr(mod, f"MAVLink_{m.name.lower()}_message")(**values)
        mav.seq = case.seq
        vectors.append({"name": m.name, "id": m.id, "case": case.name,
                        "sys": 1, "comp": 1, "seq": case.seq,
                        "fields": to_json(values), "frame": msg.pack(mav).hex()})
json.dump({"dialect": "common", "wire": 2, "pymavlink": pin, "xmlHash": h,
           "vectors": vectors}, out, indent=1)
```
```json
{ "name": "HEARTBEAT", "id": 0, "case": "full", "sys": 1, "comp": 1, "seq": 0,
  "fields": { "type": 2, "autopilot": 12, "base_mode": 81, "custom_mode": 65536,
              "system_status": 4, "mavlink_version": 3 },
  "frame": "fd09000000010100..." }
```

**C# consumer (Phase 4).** `MavLink.Net.Tests` gets one theory per vector:
```csharp
[Theory, MemberData(nameof(Vectors.All))]
public void Matches_pymavlink(Vector v)
{
    var bytes = Convert.FromHexString(v.Frame);
    Assert.True(MavlinkFrameReader.TryRead(bytes, out var f));        // CRC_EXTRA, framing
    Assert.Equal(v.Id, f.MsgId);
    AssertFieldsEqual(v.Fields, f);                                    // by field name, reflection
    Assert.Equal(bytes, Encode(v.Id, v.Fields, v.Sys, v.Comp, v.Seq)); // byte-exact incl. truncation
}
```
- **Staleness guard**, which needs no Python in CI: a test asserts that each vector file's `xmlHash` equals the hash in `MavlinkBuildInfo.g.cs`. If the XML pin moves without the vectors being regenerated, the build fails.

**Other languages (for consumers generating more than C#).** Each generated language needs only a small runner over the same JSON:
1. Decode `frame` and compare fields by name.
2. Encode from `fields` and compare bytes exactly.

For C/C++, the runner uses:
- mavgen's C/C++11 headers and `mavlink_parse_char`
- the `MAVLINK_MESSAGE_INFO` tables, for generic by-name field access with no per-message code
- a JSON library such as nlohmann/json, or a `.h` vector table that the generator also emits

### c) Optional follow-on: direct C ↔ C# native shim (P/Invoke)
- `native/mavlink_shim` (CMake) exports generic `parse`/`get_field`/`set_field`/`finalize` over `MAVLINK_MESSAGE_INFO`.
- xUnit round-trips run in both directions.
- Only worth it if the vectors miss something, e.g. live-stream parser state across fragmented reads.
- Not in Phase 0–4 scope.

## Future: netstandard2.0 target (design only; build if Unity/.NET Framework is needed)
Libraries are net8.0 only for now. If a netstandard2.0 build is needed (e.g. a `MavLink.Net.Unity` package):
- **Generator:** an opt-in flag adds a `[MavlinkMessage(id, crcExtra, len, minLen)]` attribute to each struct, and puts the `IMavlinkMessage<T>` impl under `#if NET8_0_OR_GREATER`. Static abstract members need .NET 7+.
- **Core on netstandard:**
  - The per-T caches read the attribute once per `T` and never cache a miss.
  - APIs constrained to `IMavlinkMessage<T>` exist only on net8+.
- **Porting work** (about 2–3 days):
  - polyfills (PolySharp; `Microsoft.Bcl.*`, `System.Memory`, `System.Collections.Immutable` packages)
  - roughly 30 small helper call sites (`ThrowIfNull`, `Stopwatch.GetElapsedTime`, `Task.WaitAsync`, non-generic TCS)
  - `#if NET` around the static-abstract factory members on `IGcsHeartbeat1`/`IMissionItem`/`IParameterOutcome`/`BroadcastSocket`
  - a fixed-buffer version of the internal `MavlinkPayloadBuffer`
  - generated array accessors: the `[UnscopedRef] Span<T>` property needs .NET 7+ (`UnscopedRef`, `MemoryMarshal.CreateSpan`). The netstandard build would emit copy-style accessors instead, e.g. `name_CopyTo(Span<T>)`/`name_Set(ReadOnlySpan<T>)`.
  - a per-T reflection check replacing `RuntimeHelpers.IsReferenceOrContainsReferences` in `MavlinkFrameWriter`/`MavlinkMessageFrame`
  - an `ArraySegment` receive loop in `BroadcastListener`. There is no `Memory`/`CancellationToken` `ReceiveFromAsync`; it allocates per datagram, and cancellation is by closing the socket. This is the riskiest item.
  - a **net48** test run, so the netstandard build is actually exercised
- **Unity caveats:**
  - Unity doesn't consume NuGet natively.
  - Registration is explicit (`RegisterDialect`), so nothing depends on module initializers running under IL2CPP.

## Versioning & CI (after Phase 4; may run in parallel)
- **Timing/owner:** no script development before Phase 4 is done. This may be set up in parallel while the other phases are worked.
- **Pipeline kind is undecided:**
  - ADO **classic**, configured in the GUI (the usual approach), or
  - **YAML**, if Claude builds it.
- **Shape**, modelled on an existing EasyVersion-based pipeline:
  - root `BuildInfo.txt` (`[Package Name]`, `[Release Version] 1.0.0`) is the single source of truth for versions
  - EasyVersion (`xdev.easyversion` 1.1.0.4) rolls the build number
  - port `build/*.ps1` where useful: `Use-Sdk`, `DotnetRestore`, `DotnetBuild`, `Test`, `Version`, `Set-ProjectVersion`, `History`, `Pack`, `Publish`, `Package-Local`
- **ADO adaptations** of the GitLab-specific parts:
  - `##[group]`/`##[endgroup]` log sections
  - `##vso[task.setvariable]` for `PACKAGE_VERSION`/`FILE_VERSION`, instead of dotenv
  - `ReleaseHistory/BuildHistory.json` kept in an Azure Artifacts Universal Package, instead of the GitLab Generic Package Registry
  - `dotnet nuget push` to the ADO feed with `System.AccessToken`
- **Tagging** is configured in the classic pipeline GUI, not scripted. There is no `Tag.ps1`.
- **Builds:**
  - PR validation via a branch policy: build, test, then publish test and coverage (Cobertura) results.
  - Release builds on `master-dev` / `release/*` / `master`: the same validation, then roll the version, pack and publish.
  - A `DROP_TYPE` queue-time variable (`auto|Alpha|Beta|Release`). With `auto`: `master-dev` → Alpha, `release/*` → Beta, `master` → Release.
- The test agent needs neither Python nor a native toolchain, because the golden vectors are committed. Python is only needed where CodeGen runs.

## Phase 5  — Test app (after the infrastructure, code gen and packages are working)
Port the legacy test apps from the `legacy/0.3` tag onto the new core:
- `MavTesting` (WinForms: `DirectControlTest`, `ThrottleControl`) is ported to WPF, net8.0-windows.
- `PacketDecoder` (WPF, legacy `PacketDecoder`/`Packet` pipeline, `MissionItemDisplay`) is moved onto `BroadcastListener`/`FilterByType<T>`.
- Consider merging the two into one WPF tool, e.g. `MavLink.Net.TestApp`.
- The app uses `MavLink.Net` + `MavLink.Net.Px4`/`.ArduPilot` only through the public API, so it doubles as a sample of the extension model. The message list comes from `MavlinkRegistry.Dialects`/`TryGet`, not hard-coded types.

## Critical files
- MavLink.Net (new branch):
  - new `MavLink.Net/` core, `Dialects/Contracts.cs`, `MavlinkRegistry.cs`
  - `MavLink.Net.CodeGen/` (task + `build/*.targets`)
  - `MavLink.Net.Px4/`, `MavLink.Net.ArduPilot/`
  - `tests/vectors/*.v2.json`
  - `BuildInfo.txt`, `build/*.ps1` 
  - `README.md` (repo/mirror links)
  - submodules `pymavlink` (public fork) and `mavlink` (upstream XML)
- pymavlink fork: `generator/mavgen_cs.py`, `generator/mavparse.py`, `generator/mavschema.xsd`, `tools/mavgen.py` (options), new `tools/mavgen_vectors.py`.
- Sources ported from:
  - the predecessor library (newest internal copy)
  - the predecessor's codegen script (hash/manifest logic)
  - `MavLink.Net@legacy/0.3` Extensions (virtual hooks)

## Verification
Phases 0–4 (this branch):
1. **Generator.** `--cs-layout=legacy` output is byte-identical to today's `mavlink.g.cs`. Split mode on `common.xml` produces `minimal.cs` + `common.cs` in separate namespaces that compile. In split mode, no struct in any upstream dialect is managed (`RuntimeHelpers.IsReferenceOrContainsReferences<T>()` is false for all). The structs with array and typed-enum fields are byte-identical on the wire to legacy, checked against the golden vectors.
2. **CodeGen task.**
   - A clean build generates; a second build is skipped (Inputs/Outputs plus hash); editing the XML regenerates.
   - It works in Visual Studio (`msbuild.exe`, .NET Framework host), with `dotnet build`, and in a Linux container.
   - `dotnet clean` leaves the committed `*.g.cs` alone.
   - Consuming it from a local folder feed in a scratch project proves the package layout.
3. **Registry and conformance.**
   - Register and look up; identical re-registration is a no-op; a conflict throws, keeps or replaces per policy.
   - Late registration after first use of an unconstrained `T` resolves; `IMavlinkMessage<T>` paths need no registration.
   - The conformance suite passes for minimal/common/development/ardupilotmega.
4. **External dialect.** A test assembly with a fake 4xxxx-range message: before registration `TryRead` returns `UnknownMessageId`; after registration the message round-trips through writer → reader → `Payload<T>()`, and `DialectConformance` passes on it.
5. **Extension.**
   - A test controller deriving from `MavController` overrides the mode/arm hooks against the loopback fake autopilot (`FakeVehicle`).
   - `Px4Controller` passes the ported `MavlinkControllerTests`.
   - The new mission upload/download/set-current tests pass.
   - PX4 extension-method call sites compile unchanged apart from a `using`.
6. **Golden vectors.** Every vector in minimal/common/development/ardupilotmega decodes with matching fields and re-encodes byte-exact. The `xmlHash` staleness guard passes.
7. **Benchmarks.** `ParseBenchmarks` `TryRead` shows no regression versus the current FrozenDictionary.

