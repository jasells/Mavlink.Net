```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.22631.6199/23H2/2023Update/SunValley3)
AMD Ryzen 7 7700X 4.50GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 10.0.302
  [Host]     : .NET 10.0.10 (10.0.10, 10.0.1026.32716), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.10 (10.0.10, 10.0.1026.32716), X64 RyuJIT x86-64-v4


```
| Method                      | Kind            | Mean     | Error    | StdDev   | Ratio | Allocated | Alloc Ratio |
|---------------------------- |---------------- |---------:|---------:|---------:|------:|----------:|------------:|
| **&#39;Span TryRead&#39;**              | **Attitude**        | **71.24 ns** | **0.173 ns** | **0.162 ns** |  **1.00** |         **-** |          **NA** |
| &#39;Span TryRead + Payload&lt;T&gt;&#39; | Attitude        | 86.35 ns | 0.344 ns | 0.269 ns |  1.21 |         - |          NA |
|                             |                 |          |          |          |       |           |             |
| **&#39;Span TryRead&#39;**              | **EstimatorStatus** | **48.98 ns** | **0.111 ns** | **0.098 ns** |  **1.00** |         **-** |          **NA** |
| &#39;Span TryRead + Payload&lt;T&gt;&#39; | EstimatorStatus | 64.27 ns | 0.276 ns | 0.258 ns |  1.31 |         - |          NA |
|                             |                 |          |          |          |       |           |             |
| **&#39;Span TryRead&#39;**              | **PositionTarget**  | **49.23 ns** | **0.146 ns** | **0.122 ns** |  **1.00** |         **-** |          **NA** |
| &#39;Span TryRead + Payload&lt;T&gt;&#39; | PositionTarget  | 62.79 ns | 0.184 ns | 0.163 ns |  1.28 |         - |          NA |
