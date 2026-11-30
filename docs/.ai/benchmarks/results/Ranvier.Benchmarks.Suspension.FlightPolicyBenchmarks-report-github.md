```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.9974)
AMD Ryzen 9 9900X 4.40GHz, 1 CPU, 24 logical and 12 physical cores
.NET SDK 10.0.404
  [Host]          : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4 DEBUG
  UnrollFactor=16 : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4

Job=UnrollFactor=16  UnrollFactor=16  Categories=Suspension  

```
| Method         | Flight     | Mean      | Error    | StdDev    | Op/s         | Ratio        | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------- |----------- |----------:|---------:|----------:|-------------:|-------------:|--------:|-------:|----------:|------------:|
| **KeepLatest**     | **Completed**  |  **97.75 ns** | **4.091 ns** | **12.063 ns** | **10,230,621.4** |     **baseline** |        **** | **0.0148** |     **248 B** |            **** |
| CancelPrevious | Completed  | 104.29 ns | 2.111 ns |  3.913 ns |  9,588,670.3 | 1.08x slower |   0.14x | 0.0148 |     248 B |  1.00x more |
|                |            |           |          |           |              |              |         |        |           |             |
| **KeepLatest**     | **Superseded** |  **99.63 ns** | **2.293 ns** |  **6.579 ns** | **10,036,784.6** |     **baseline** |        **** | **0.0281** |     **472 B** |            **** |
| CancelPrevious | Superseded | 114.34 ns | 2.368 ns |  6.832 ns |  8,745,680.5 | 1.15x slower |   0.10x | 0.0310 |     520 B |  1.10x more |
