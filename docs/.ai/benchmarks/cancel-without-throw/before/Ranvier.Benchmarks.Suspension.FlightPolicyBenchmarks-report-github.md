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
| **KeepLatest**     | **Completed**  |  **72.38 ns** | **1.472 ns** |  **2.248 ns** | **13,815,557.9** |     **baseline** |        **** | **0.0148** |     **248 B** |            **** |
| CancelPrevious | Completed  |  83.57 ns | 3.589 ns | 10.583 ns | 11,966,022.1 | 1.16x slower |   0.15x | 0.0148 |     248 B |  1.00x more |
|                |            |           |          |           |              |              |         |        |           |             |
| **KeepLatest**     | **Superseded** |  **81.25 ns** | **1.854 ns** |  **5.409 ns** | **12,308,367.0** |     **baseline** |        **** | **0.0281** |     **472 B** |            **** |
| CancelPrevious | Superseded | 103.15 ns | 3.221 ns |  9.242 ns |  9,694,449.2 | 1.27x slower |   0.14x | 0.0310 |     520 B |  1.10x more |
