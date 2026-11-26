# MavLink.Net.Benchmarks

Performance measurements for the MAVLink receive path. Two very different kinds of measurement
live in this one project, and they are run differently:

| What | Command | Measures |
| --- | --- | --- |
| Parser microbenchmarks | `dotnet run -c Release` | nanoseconds and bytes per frame, via BenchmarkDotNet |
| Socket comparison | `dotnet run -c Release -- --socket` | datagrams dropped and bytes allocated per datagram, over real UDP loopback |

`Program.cs` intercepts `--socket` before BenchmarkDotNet ever starts; everything else is forwarded
to `BenchmarkRunner`.

## Headline result

> Legacy MavlinkParse rows are historical (pre-Phase 2); the split-layout generator no longer emits MavlinkParse, so these baselines were removed from the suite.

The span reader replaces the legacy stream parser on the receive path. Measured per frame, it is
**5.9-9.0x faster and allocates nothing at all**:

| Kind | Legacy (new MemoryStream) | Span TryRead | Legacy + ToStructure | Span + `Payload<T>` |
| --- | ---: | ---: | ---: | ---: |
| ATTITUDE (28 B) | 462.97 ns / 528 B | **78.45 ns / 0 B** | 582.50 ns / 624 B | **92.05 ns / 0 B** |
| ESTIMATOR_STATUS (42 B) | 480.64 ns / 520 B | **55.82 ns / 0 B** | 596.11 ns / 648 B | **66.40 ns / 0 B** |
| POSITION_TARGET_GLOBAL_INT (51 B) | 443.42 ns / 520 B | **55.60 ns / 0 B** | 575.45 ns / 664 B | **67.80 ns / 0 B** |

Compare like with like: *TryRead* against *new MemoryStream* (both stop at the header), and
`Payload<T>` against *ToStructure* (both materialize the typed struct). On the frame-only
comparison the span reader runs at ratio 0.17 / 0.12 / 0.13; with the payload, 0.20 / 0.14 / 0.15.
Gen0 drops from ~0.03 collections per operation to zero.

### Speed and allocation are two separate wins

It is tempting to say the span reader is faster *because* it allocates less. The benchmark includes
a control that shows otherwise. `Legacy ReadPacket (reused stream)` is the same legacy parser with
the per-datagram `MemoryStream` hoisted out:

| | Mean | Allocated |
| --- | ---: | ---: |
| Legacy, new MemoryStream | 462.97 ns | 528 B |
| Legacy, reused stream | 453.29 ns | 464 B |

Removing 64 B of allocation bought ~10 ns — about 2%. The span rewrite bought ~83%. So:

- **The CPU win comes mostly from the work avoided**, not the allocation avoided: no stream
  abstraction, no intermediate copy of the payload, no `ToStructure` marshalling. The reader
  reinterprets the received bytes in place.
- **The allocation win stands on its own.** Going from 520-664 B per frame to zero removes GC
  pressure from the receive path entirely, which is what matters under sustained load — see the
  socket comparison below, where it is worth ~540 B/datagram end to end.

Numbers above are from an Intel Core Ultra 9 285HX, .NET 9.0.20 / SDK 10.0.401, X64 RyuJIT
x86-64-v3, DefaultJob. They are machine-specific; compare runs from the same machine only. The
legacy rows show a bimodal distribution (mValue ~3.5), so treat their means as approximate.

## Running them

Preferred — from **this directory**, always in **Release**:

```sh
cd MavLink.Net.Benchmarks

dotnet run -c Release                      # parser microbenchmarks (several minutes)
dotnet run -c Release -- --socket          # socket comparison (~30 s, 100,000 datagrams)
```

From the solution directory instead, `--project` is **required**:

```sh
dotnet run --project MavLink.Net.Benchmarks\MavLink.Net.Benchmarks.csproj -c Release
```

Three things that will bite you:

- **`--project` is not optional.** `dotnet run <path>\MavLink.Net.Benchmarks.csproj -c Release`
  looks like it should work and does not: the bare path is treated as an argument to the benchmark
  app, so the SDK then looks for a project in the *current* directory and fails with
  `Couldn't find a project to run`.
- **Release is not optional.** BenchmarkDotNet refuses to trust a non-optimized build and will
  abort. The socket comparison will run under Debug but the numbers are meaningless.
- **Artifacts land in the current working directory**, not next to the project. That is the real
  reason to prefer `cd`-ing here: the `--project` form run from the solution directory scatters a
  stray `BenchmarkDotNet.Artifacts/` there instead of updating the committed one under this
  directory.

### Useful switches

Everything except `--socket` is passed straight through to BenchmarkDotNet:

```sh
dotnet run -c Release -- --job short               # fewer iterations, rougher numbers, much faster
dotnet run -c Release -- --job dry                 # one iteration; for checking it runs at all, not for numbers
dotnet run -c Release -- --filter '*Span*'         # only the span reader benchmarks
dotnet run -c Release -- --list flat               # show benchmark ids without running them
```

The socket comparison takes a datagram count instead:

```sh
dotnet run -c Release -- --socket --count 2000     # quick smoke run
```

## What the microbenchmarks compare

> Legacy MavlinkParse rows are historical (pre-Phase 2); the split-layout generator no longer emits MavlinkParse, so these baselines were removed from the suite.

`ParseBenchmarks.cs` puts the legacy stream parser (`MAVLink.MavlinkParse.ReadPacket`) next to the
new span reader (`MavlinkFrameReader.TryRead`), across three payload sizes — `ATTITUDE` (28 B),
`ESTIMATOR_STATUS` (42 B) and `POSITION_TARGET_GLOBAL_INT` (51 B) — to show how cost scales with
payload.

The comparison is made at **two matched levels**, because the two APIs do not naturally do the same
amount of work:

- *frame only* — stops at the header
- *plus payload* — materializes the typed struct

Comparing only the first level would credit the span reader for decoding it has not done yet.
`Legacy ReadPacket (reused stream)` exists to separate the `MemoryStream` wrapper allocation from
the parsing cost itself; the real legacy path allocates a fresh stream per datagram.

Frames are built with the package's own generator in `[GlobalSetup]`, so they are known-good rather
than hand-rolled.

## What the socket comparison does

> Legacy MavlinkParse rows are historical (pre-Phase 2); the split-layout generator no longer emits MavlinkParse, so these baselines were removed from the suite.

`SocketComparison.cs` varies the **receive loop** (pooled buffers vs `byte[]` per datagram) and the
**parser** (none / legacy / span) independently over UDP loopback, then attributes the allocation
cost to each component and cross-checks the model against the rows it was *not* derived from.

It uses a synthetic sender rather than live PX4 SITL, so runs are reproducible and need neither WSL
nor the firewall rule that `IntegrationTests` requires. Each configuration binds its own port from
`20777` up, so a lingering socket from a previous run cannot deliver into the next one.

Output is a table of six configurations followed by a cost attribution, a cross-check, and an
additivity summary. The `recv/sec` column is only meaningful when something actually dropped — when
every configuration keeps up with the sender it reflects send rate, not receive capacity, and the
run is discriminating on allocation instead. The report says so inline.

BenchmarkDotNet is deliberately not used here: the work happens on other threads and the interesting
output is lost datagrams, not nanoseconds.

### What it currently reports

The live receive path costs **265.3 B/datagram**: a 144.0 B floor for socket machinery plus the span
parse, and 121.2 B for Rx publishing. The legacy parser would add a further 540.0 B on top, which is
the end-to-end value of the span rewrite.

That Rx figure used to be ~557 B. The decoded-message pipeline was a `ReplaySubject<MavlinkMessage>(5)`,
and the five-deep buffer was costing roughly 436 B per datagram on its own. It is now a plain
`Subject<T>`, with delivery scheduled onto the parser thread by the `Messages` property rather than by
the subject. The replay was only ever meant to cover the window where datagrams arrive while the rest
of the stack is still starting; on the decoded stream it also meant a late subscriber could be handed
a message from before it subscribed, which would let a stale response satisfy a later request.

Treat the before/after as indicative rather than exact: the ~557 B measurement came from a run in
which the listener dropped 0.6% of datagrams, and `alloc/dgram` is normalised by datagrams *received*.

## Artifacts

`BenchmarkDotNet.Artifacts/` is committed, so a run shows up as a diff against the last recorded
numbers. The checked-in `ParseBenchmarks` report is a real `DefaultJob` run from Phase 2 (2026-11-26,
Ryzen 7 7700X). It is not the source of the headline table above, which predates it and includes
the removed legacy baselines. Before quoting figures, check the environment block at the top of the
report: numbers from different machines or jobs aren't directly comparable.

Each run overwrites those reports. [`results/ParseBenchmarks-history.md`](results/ParseBenchmarks-history.md)
keeps every recorded `ParseBenchmarks` run, including the Phase 1 legacy-vs-span comparison that the
current suite can no longer produce. Add a section there when you record a new run.

Results are machine-specific. Compare runs from the same machine, not across machines.
