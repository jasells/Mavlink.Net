```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26200.9974/25H2/2025Update/HudsonValley2)
AMD RYZEN AI MAX+ 392 w/ Radeon 8060S 3.20GHz, 1 CPU, 24 logical and 12 physical cores
.NET SDK 10.0.403
  [Host]   : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  ShortRun : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4

Job=ShortRun  IterationCount=3  LaunchCount=1  
WarmupCount=3  

```
| Method                                 | Kind            | Mean      | Error      | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------------------- |---------------- |----------:|-----------:|---------:|------:|--------:|-------:|----------:|------------:|
| **&#39;Legacy ReadPacket (new MemoryStream)&#39;** | **Attitude**        | **415.30 ns** |  **70.643 ns** | **3.872 ns** |  **1.00** |    **0.01** | **0.0315** |     **528 B** |        **1.00** |
| &#39;Legacy ReadPacket (reused stream)&#39;    | Attitude        | 403.49 ns |  22.439 ns | 1.230 ns |  0.97 |    0.01 | 0.0277 |     464 B |        0.88 |
| &#39;Legacy ReadPacket + ToStructure&#39;      | Attitude        | 527.51 ns |  99.278 ns | 5.442 ns |  1.27 |    0.02 | 0.0372 |     624 B |        1.18 |
| &#39;Span TryRead&#39;                         | Attitude        |  75.01 ns |   6.458 ns | 0.354 ns |  0.18 |    0.00 |      - |         - |        0.00 |
| &#39;Span TryRead + Payload&lt;T&gt;&#39;            | Attitude        |  86.40 ns |   1.592 ns | 0.087 ns |  0.21 |    0.00 |      - |         - |        0.00 |
|                                        |                 |           |            |          |       |         |        |           |             |
| **&#39;Legacy ReadPacket (new MemoryStream)&#39;** | **EstimatorStatus** | **408.53 ns** | **139.790 ns** | **7.662 ns** |  **1.00** |    **0.02** | **0.0310** |     **520 B** |        **1.00** |
| &#39;Legacy ReadPacket (reused stream)&#39;    | EstimatorStatus | 407.52 ns | 125.507 ns | 6.879 ns |  1.00 |    0.02 | 0.0272 |     456 B |        0.88 |
| &#39;Legacy ReadPacket + ToStructure&#39;      | EstimatorStatus | 553.50 ns |  40.670 ns | 2.229 ns |  1.36 |    0.02 | 0.0381 |     648 B |        1.25 |
| &#39;Span TryRead&#39;                         | EstimatorStatus |  51.69 ns |  10.081 ns | 0.553 ns |  0.13 |    0.00 |      - |         - |        0.00 |
| &#39;Span TryRead + Payload&lt;T&gt;&#39;            | EstimatorStatus |  65.40 ns |   9.030 ns | 0.495 ns |  0.16 |    0.00 |      - |         - |        0.00 |
|                                        |                 |           |            |          |       |         |        |           |             |
| **&#39;Legacy ReadPacket (new MemoryStream)&#39;** | **PositionTarget**  | **403.30 ns** |  **19.712 ns** | **1.080 ns** |  **1.00** |    **0.00** | **0.0310** |     **520 B** |        **1.00** |
| &#39;Legacy ReadPacket (reused stream)&#39;    | PositionTarget  | 391.13 ns |  19.696 ns | 1.080 ns |  0.97 |    0.00 | 0.0272 |     456 B |        0.88 |
| &#39;Legacy ReadPacket + ToStructure&#39;      | PositionTarget  | 532.32 ns |  12.744 ns | 0.699 ns |  1.32 |    0.00 | 0.0391 |     664 B |        1.28 |
| &#39;Span TryRead&#39;                         | PositionTarget  |  51.46 ns |   6.651 ns | 0.365 ns |  0.13 |    0.00 |      - |         - |        0.00 |
| &#39;Span TryRead + Payload&lt;T&gt;&#39;            | PositionTarget  |  63.90 ns |   4.807 ns | 0.264 ns |  0.16 |    0.00 |      - |         - |        0.00 |
