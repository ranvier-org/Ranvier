```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.9974)
AMD Ryzen 9 9900X 4.40GHz, 1 CPU, 24 logical and 12 physical cores
.NET SDK 10.0.404
  [Host]          : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4 DEBUG
  UnrollFactor=16 : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4

Job=UnrollFactor=16  UnrollFactor=16  Categories=Suspension  

```
| Method                     | Policy           | Writes | Mean         | Error      | StdDev     | Median       | Op/s         | Ratio          | RatioSD | Gen0   | Gen1   | Allocated | Alloc Ratio |
|--------------------------- |----------------- |------- |-------------:|-----------:|-----------:|-------------:|-------------:|---------------:|--------:|-------:|-------:|----------:|------------:|
| **RelaunchSettled**            | **CancelPrevious**   | **1**      |     **89.41 ns** |   **5.016 ns** |  **14.790 ns** |     **95.76 ns** | **11,185,026.2** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | CancelPrevious   | 1      |    306.85 ns |   5.862 ns |   7.199 ns |    303.97 ns |  3,258,874.1 |   3.54x slower |   0.64x | 0.0644 |      - |    1080 B |  4.35x more |
| WritesDuringObservedFlight | CancelPrevious   | 1      |  2,295.61 ns |  45.930 ns | 120.190 ns |  2,323.71 ns |    435,614.7 |  26.45x slower |   4.94x | 0.1106 |      - |    1864 B |  7.52x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **CancelPrevious**   | **10**     |    **115.74 ns** |   **2.327 ns** |   **6.825 ns** |    **117.32 ns** |  **8,640,016.1** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | CancelPrevious   | 10     |  2,356.52 ns |  45.823 ns |  50.932 ns |  2,355.78 ns |    424,353.7 |  20.44x slower |   1.44x | 0.3605 | 0.0019 |    6048 B | 24.39x more |
| WritesDuringObservedFlight | CancelPrevious   | 10     | 20,844.50 ns | 416.230 ns | 964.676 ns | 20,955.89 ns |     47,974.3 | 180.80x slower |  14.69x | 0.7629 |      - |   12880 B | 51.94x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **Drop**             | **1**      |    **102.38 ns** |   **2.729 ns** |   **8.047 ns** |    **103.63 ns** |  **9,767,519.0** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Drop             | 1      |    223.87 ns |  12.710 ns |  37.475 ns |    237.35 ns |  4,466,812.3 |   2.20x slower |   0.42x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | Drop             | 1      |    314.94 ns |   6.269 ns |  12.228 ns |    315.65 ns |  3,175,163.8 |   3.10x slower |   0.30x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **Drop**             | **10**     |    **101.86 ns** |   **3.067 ns** |   **9.044 ns** |    **104.05 ns** |  **9,817,060.0** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Drop             | 10     |    389.48 ns |   7.796 ns |  14.058 ns |    389.37 ns |  2,567,501.4 |   3.86x slower |   0.42x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | Drop             | 10     |    436.69 ns |   8.673 ns |  18.293 ns |    437.08 ns |  2,289,946.5 |   4.33x slower |   0.48x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **DropWhilePending** | **1**      |     **98.15 ns** |   **3.225 ns** |   **9.508 ns** |    **100.59 ns** | **10,188,100.7** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | DropWhilePending | 1      |    213.76 ns |  10.011 ns |  29.518 ns |    224.42 ns |  4,678,062.6 |   2.20x slower |   0.39x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | DropWhilePending | 1      |    274.80 ns |   9.699 ns |  28.597 ns |    281.13 ns |  3,638,993.5 |   2.83x slower |   0.43x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **DropWhilePending** | **10**     |     **92.17 ns** |   **5.636 ns** |  **16.619 ns** |     **99.07 ns** | **10,849,999.1** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | DropWhilePending | 10     |    255.19 ns |   1.809 ns |   1.510 ns |    255.66 ns |  3,918,609.3 |   2.87x slower |   0.59x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | DropWhilePending | 10     |    290.89 ns |   1.646 ns |   1.459 ns |    290.76 ns |  3,437,773.3 |   3.28x slower |   0.67x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **FinishCurrent**    | **1**      |     **64.36 ns** |   **0.742 ns** |   **0.694 ns** |     **64.43 ns** | **15,536,498.4** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | FinishCurrent    | 1      |    301.86 ns |   2.793 ns |   2.613 ns |    302.55 ns |  3,312,751.9 |   4.69x slower |   0.06x | 0.0629 |      - |    1056 B |  4.26x more |
| WritesDuringObservedFlight | FinishCurrent    | 1      |    496.87 ns |  25.914 ns |  76.409 ns |    538.83 ns |  2,012,599.4 |   7.72x slower |   1.18x | 0.0763 |      - |    1280 B |  5.16x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **FinishCurrent**    | **10**     |    **100.06 ns** |   **3.561 ns** |  **10.500 ns** |    **102.77 ns** |  **9,994,192.1** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | FinishCurrent    | 10     |    567.54 ns |  16.514 ns |  48.692 ns |    568.79 ns |  1,762,004.4 |   5.75x slower |   0.88x | 0.0629 |      - |    1056 B |  4.26x more |
| WritesDuringObservedFlight | FinishCurrent    | 10     |    614.90 ns |  15.550 ns |  45.849 ns |    626.01 ns |  1,626,272.4 |   6.23x slower |   0.91x | 0.0763 |      - |    1280 B |  5.16x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **KeepLatest**       | **1**      |     **92.39 ns** |   **2.047 ns** |   **6.037 ns** |     **93.20 ns** | **10,823,910.7** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | KeepLatest       | 1      |    387.92 ns |   7.668 ns |  15.663 ns |    390.76 ns |  2,577,823.8 |   4.22x slower |   0.35x | 0.0615 |      - |    1032 B |  4.16x more |
| WritesDuringObservedFlight | KeepLatest       | 1      |    464.81 ns |   9.264 ns |  25.671 ns |    469.06 ns |  2,151,429.4 |   5.05x slower |   0.46x | 0.0749 |      - |    1256 B |  5.06x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **KeepLatest**       | **10**     |     **90.84 ns** |   **2.200 ns** |   **6.488 ns** |     **92.19 ns** | **11,008,902.3** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | KeepLatest       | 10     |  2,162.46 ns |  42.557 ns |  81.993 ns |  2,179.24 ns |    462,435.3 |  23.94x slower |   2.11x | 0.3319 | 0.0019 |    5568 B | 22.45x more |
| WritesDuringObservedFlight | KeepLatest       | 10     |  2,190.98 ns | 104.911 ns | 309.333 ns |  2,106.53 ns |    456,417.2 |  24.26x slower |   3.93x | 0.4044 | 0.0038 |    6800 B | 27.42x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **Queue**            | **1**      |     **75.26 ns** |   **1.529 ns** |   **3.721 ns** |     **73.52 ns** | **13,288,007.6** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Queue            | 1      |    311.33 ns |   3.037 ns |   2.693 ns |    311.47 ns |  3,212,048.2 |   4.15x slower |   0.20x | 0.0615 |      - |    1032 B |  4.16x more |
| WritesDuringObservedFlight | Queue            | 1      |    370.14 ns |   5.330 ns |   4.725 ns |    370.07 ns |  2,701,689.4 |   4.93x slower |   0.24x | 0.0749 |      - |    1256 B |  5.06x more |
|                            |                  |        |              |            |            |              |              |                |         |        |        |           |             |
| **RelaunchSettled**            | **Queue**            | **10**     |     **74.67 ns** |   **1.466 ns** |   **1.439 ns** |     **74.67 ns** | **13,392,257.6** |       **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Queue            | 10     |  1,670.71 ns |  31.738 ns |  35.276 ns |  1,658.08 ns |    598,548.1 |  22.38x slower |   0.62x | 0.3319 | 0.0019 |    5568 B | 22.45x more |
| WritesDuringObservedFlight | Queue            | 10     |  1,963.96 ns |  28.046 ns |  32.298 ns |  1,954.04 ns |    509,176.1 |  26.31x slower |   0.65x | 0.4044 | 0.0038 |    6800 B | 27.42x more |
