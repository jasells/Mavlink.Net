# ParseBenchmarks history

`ParseBenchmarks` decodes one MAVLink 2 frame per operation from a byte buffer. Three message kinds:
ATTITUDE, ESTIMATOR_STATUS and SET_POSITION_TARGET_GLOBAL_INT (`PositionTarget`). The latest raw
BenchmarkDotNet output is in `BenchmarkDotNet.Artifacts/results/`, and each run overwrites it. This
file keeps every run, so the earlier comparisons aren't lost.

**Compare within a run, not across runs.** The runs below come from different machines and different
BenchmarkDotNet jobs. Across runs, only order-of-magnitude differences and allocation counts carry over.

## Summary

| Kind | Legacy `ReadPacket` + `ToStructure` (Phase 1) | Span `TryRead` + `Payload<T>` (Phase 1) | Span `TryRead` + `Payload<T>` (Phase 2) |
|---|---:|---:|---:|
| Attitude        | 527.51 ns / 624 B | 86.40 ns / 0 B | 86.35 ns / 0 B |
| EstimatorStatus | 553.50 ns / 648 B | 65.40 ns / 0 B | 64.27 ns / 0 B |
| PositionTarget  | 532.32 ns / 664 B | 63.90 ns / 0 B | 62.79 ns / 0 B |

The span reader decodes a frame and its payload about 6-8x faster than the legacy stream parser, with
no allocation. Phase 2 (split-layout generated code, blittable structs) kept that.

## Phase 2: split-layout generated code (2026-11-26)

The legacy `MavlinkParse` baselines are gone, because the split-layout generator no longer emits
`MavlinkParse`. Span `TryRead` is the baseline.

```
BenchmarkDotNet v0.15.8, Windows 11 (10.0.22631.6199/23H2/2023Update/SunValley3)
AMD Ryzen 7 7700X 4.50GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 10.0.302
  [Host]     : .NET 10.0.10 (10.0.10, 10.0.1026.32716), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.10 (10.0.10, 10.0.1026.32716), X64 RyuJIT x86-64-v4
```

| Method                    | Kind            | Mean     | Error    | StdDev   | Ratio | Allocated |
|---------------------------|-----------------|---------:|---------:|---------:|------:|----------:|
| Span TryRead              | Attitude        | 71.24 ns | 0.173 ns | 0.162 ns |  1.00 |         - |
| Span TryRead + Payload<T> | Attitude        | 86.35 ns | 0.344 ns | 0.269 ns |  1.21 |         - |
| Span TryRead              | EstimatorStatus | 48.98 ns | 0.111 ns | 0.098 ns |  1.00 |         - |
| Span TryRead + Payload<T> | EstimatorStatus | 64.27 ns | 0.276 ns | 0.258 ns |  1.31 |         - |
| Span TryRead              | PositionTarget  | 49.23 ns | 0.146 ns | 0.122 ns |  1.00 |         - |
| Span TryRead + Payload<T> | PositionTarget  | 62.79 ns | 0.184 ns | 0.163 ns |  1.28 |         - |

## Phase 1: runtime-registrable registry (2026-11-25)

The legacy stream parser (pymavlink's generated `MavlinkParse.ReadPacket` over a `MemoryStream`) is
the baseline, next to the span reader. `ShortRun` job, so error bars are wider.

```
BenchmarkDotNet v0.15.8, Windows 11 (10.0.26200.9974/25H2/2025Update/HudsonValley2)
AMD RYZEN AI MAX+ 392 w/ Radeon 8060S 3.20GHz, 1 CPU, 24 logical and 12 physical cores
.NET SDK 10.0.403
  [Host]   : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  ShortRun : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4

Job=ShortRun  IterationCount=3  LaunchCount=1  WarmupCount=3
```

| Method                               | Kind            | Mean      | Error      | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------------------|-----------------|----------:|-----------:|---------:|------:|--------:|-------:|----------:|------------:|
| Legacy ReadPacket (new MemoryStream) | Attitude        | 415.30 ns |  70.643 ns | 3.872 ns |  1.00 |    0.01 | 0.0315 |     528 B |        1.00 |
| Legacy ReadPacket (reused stream)    | Attitude        | 403.49 ns |  22.439 ns | 1.230 ns |  0.97 |    0.01 | 0.0277 |     464 B |        0.88 |
| Legacy ReadPacket + ToStructure      | Attitude        | 527.51 ns |  99.278 ns | 5.442 ns |  1.27 |    0.02 | 0.0372 |     624 B |        1.18 |
| Span TryRead                         | Attitude        |  75.01 ns |   6.458 ns | 0.354 ns |  0.18 |    0.00 |      - |         - |        0.00 |
| Span TryRead + Payload<T>            | Attitude        |  86.40 ns |   1.592 ns | 0.087 ns |  0.21 |    0.00 |      - |         - |        0.00 |
| Legacy ReadPacket (new MemoryStream) | EstimatorStatus | 408.53 ns | 139.790 ns | 7.662 ns |  1.00 |    0.02 | 0.0310 |     520 B |        1.00 |
| Legacy ReadPacket (reused stream)    | EstimatorStatus | 407.52 ns | 125.507 ns | 6.879 ns |  1.00 |    0.02 | 0.0272 |     456 B |        0.88 |
| Legacy ReadPacket + ToStructure      | EstimatorStatus | 553.50 ns |  40.670 ns | 2.229 ns |  1.36 |    0.02 | 0.0381 |     648 B |        1.25 |
| Span TryRead                         | EstimatorStatus |  51.69 ns |  10.081 ns | 0.553 ns |  0.13 |    0.00 |      - |         - |        0.00 |
| Span TryRead + Payload<T>            | EstimatorStatus |  65.40 ns |   9.030 ns | 0.495 ns |  0.16 |    0.00 |      - |         - |        0.00 |
| Legacy ReadPacket (new MemoryStream) | PositionTarget  | 403.30 ns |  19.712 ns | 1.080 ns |  1.00 |    0.00 | 0.0310 |     520 B |        1.00 |
| Legacy ReadPacket (reused stream)    | PositionTarget  | 391.13 ns |  19.696 ns | 1.080 ns |  0.97 |    0.00 | 0.0272 |     456 B |        0.88 |
| Legacy ReadPacket + ToStructure      | PositionTarget  | 532.32 ns |  12.744 ns | 0.699 ns |  1.32 |    0.00 | 0.0391 |     664 B |        1.28 |
| Span TryRead                         | PositionTarget  |  51.46 ns |   6.651 ns | 0.365 ns |  0.13 |    0.00 |      - |         - |        0.00 |
| Span TryRead + Payload<T>            | PositionTarget  |  63.90 ns |   4.807 ns | 0.264 ns |  0.16 |    0.00 |      - |         - |        0.00 |
