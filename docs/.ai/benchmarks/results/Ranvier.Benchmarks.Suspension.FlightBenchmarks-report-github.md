```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.9974)
AMD Ryzen 9 9900X 4.40GHz, 1 CPU, 24 logical and 12 physical cores
.NET SDK 10.0.404
  [Host]          : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4 DEBUG
  UnrollFactor=16 : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v4

Job=UnrollFactor=16  UnrollFactor=16  Categories=Suspension  

```
| Method                     | Policy           | Writes | Mean        | Error      | StdDev     | Median      | Op/s         | Ratio         | RatioSD | Gen0   | Gen1   | Allocated | Alloc Ratio |
|--------------------------- |----------------- |------- |------------:|-----------:|-----------:|------------:|-------------:|--------------:|--------:|-------:|-------:|----------:|------------:|
| **RelaunchSettled**            | **CancelPrevious**   | **1**      |   **102.67 ns** |   **3.081 ns** |   **9.084 ns** |   **103.93 ns** |  **9,739,821.0** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | CancelPrevious   | 1      |   436.30 ns |  11.926 ns |  35.165 ns |   447.47 ns |  2,291,987.6 |  4.29x slower |   0.56x | 0.0644 |      - |    1080 B |  4.35x more |
| WritesDuringObservedFlight | CancelPrevious   | 1      |   544.82 ns |  10.327 ns |   9.154 ns |   544.68 ns |  1,835,461.2 |  5.35x slower |   0.55x | 0.0992 |      - |    1664 B |  6.71x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **CancelPrevious**   | **10**     |    **99.20 ns** |   **3.082 ns** |   **9.088 ns** |   **102.05 ns** | **10,080,942.0** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | CancelPrevious   | 10     | 2,345.20 ns |  58.706 ns | 173.095 ns | 2,398.60 ns |    426,403.3 | 23.87x slower |   3.09x | 0.3605 | 0.0019 |    6048 B | 24.39x more |
| WritesDuringObservedFlight | CancelPrevious   | 10     | 4,559.28 ns | 120.576 ns | 355.521 ns | 4,636.26 ns |    219,333.0 | 46.41x slower |   6.12x | 0.6485 | 0.0076 |   10880 B | 43.87x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **Drop**             | **1**      |    **94.53 ns** |   **3.152 ns** |   **9.293 ns** |    **96.03 ns** | **10,578,342.5** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Drop             | 1      |   217.35 ns |   7.391 ns |  21.791 ns |   222.16 ns |  4,600,839.8 |  2.32x slower |   0.33x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | Drop             | 1      |   278.73 ns |   5.547 ns |  12.406 ns |   281.47 ns |  3,587,721.4 |  2.98x slower |   0.33x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **Drop**             | **10**     |   **112.61 ns** |   **2.254 ns** |   **4.603 ns** |   **113.05 ns** |  **8,879,885.5** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Drop             | 10     |   413.11 ns |   7.699 ns |   7.202 ns |   415.58 ns |  2,420,676.5 |  3.67x slower |   0.16x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | Drop             | 10     |   448.52 ns |  12.920 ns |  38.096 ns |   456.38 ns |  2,229,533.0 |  3.99x slower |   0.37x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **DropWhilePending** | **1**      |   **113.01 ns** |   **2.635 ns** |   **7.770 ns** |   **113.17 ns** |  **8,849,131.2** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | DropWhilePending | 1      |   262.12 ns |   5.251 ns |   9.197 ns |   261.60 ns |  3,815,047.2 |  2.33x slower |   0.19x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | DropWhilePending | 1      |   301.40 ns |   5.776 ns |  12.920 ns |   300.55 ns |  3,317,832.2 |  2.68x slower |   0.22x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **DropWhilePending** | **10**     |   **116.15 ns** |   **2.351 ns** |   **4.640 ns** |   **116.21 ns** |  **8,609,514.9** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | DropWhilePending | 10     |   420.46 ns |   8.377 ns |  21.625 ns |   421.89 ns |  2,378,368.9 |  3.63x slower |   0.24x | 0.0315 |      - |     528 B |  2.13x more |
| WritesDuringObservedFlight | DropWhilePending | 10     |   481.70 ns |   9.495 ns |  10.159 ns |   481.02 ns |  2,075,974.0 |  4.15x slower |   0.19x | 0.0381 |      - |     640 B |  2.58x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **FinishCurrent**    | **1**      |   **119.79 ns** |   **2.367 ns** |   **2.726 ns** |   **119.63 ns** |  **8,348,281.1** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | FinishCurrent    | 1      |   520.18 ns |   7.187 ns |   6.371 ns |   520.26 ns |  1,922,426.6 |  4.34x slower |   0.11x | 0.0629 |      - |    1056 B |  4.26x more |
| WritesDuringObservedFlight | FinishCurrent    | 1      |   642.79 ns |  12.792 ns |  11.339 ns |   642.47 ns |  1,555,725.2 |  5.37x slower |   0.15x | 0.0763 |      - |    1280 B |  5.16x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **FinishCurrent**    | **10**     |   **122.81 ns** |   **2.426 ns** |   **2.269 ns** |   **123.17 ns** |  **8,142,391.6** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | FinishCurrent    | 10     |   676.05 ns |  11.968 ns |  11.195 ns |   676.29 ns |  1,479,174.0 |  5.51x slower |   0.13x | 0.0629 |      - |    1056 B |  4.26x more |
| WritesDuringObservedFlight | FinishCurrent    | 10     |   816.13 ns |  16.277 ns |  24.362 ns |   814.43 ns |  1,225,302.5 |  6.65x slower |   0.23x | 0.0763 |      - |    1280 B |  5.16x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **KeepLatest**       | **1**      |   **122.43 ns** |   **2.361 ns** |   **2.208 ns** |   **122.81 ns** |  **8,167,748.6** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | KeepLatest       | 1      |   489.83 ns |   9.799 ns |  12.034 ns |   490.97 ns |  2,041,505.3 |  4.00x slower |   0.12x | 0.0610 |      - |    1032 B |  4.16x more |
| WritesDuringObservedFlight | KeepLatest       | 1      |   563.53 ns |  11.127 ns |  16.654 ns |   567.10 ns |  1,774,541.4 |  4.60x slower |   0.16x | 0.0744 |      - |    1256 B |  5.06x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **KeepLatest**       | **10**     |   **117.84 ns** |   **2.327 ns** |   **3.411 ns** |   **117.88 ns** |  **8,486,271.8** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | KeepLatest       | 10     | 2,496.93 ns |  49.619 ns |  86.903 ns | 2,498.51 ns |    400,491.3 | 21.21x slower |   0.95x | 0.3319 |      - |    5568 B | 22.45x more |
| WritesDuringObservedFlight | KeepLatest       | 10     | 2,702.61 ns |  63.227 ns | 186.427 ns | 2,677.82 ns |    370,012.2 | 22.95x slower |   1.71x | 0.4044 | 0.0038 |    6800 B | 27.42x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **Queue**            | **1**      |   **117.75 ns** |   **2.378 ns** |   **6.589 ns** |   **117.25 ns** |  **8,492,291.7** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Queue            | 1      |   434.47 ns |   8.575 ns |  22.740 ns |   436.73 ns |  2,301,667.1 |  3.70x slower |   0.28x | 0.0615 |      - |    1032 B |  4.16x more |
| WritesDuringObservedFlight | Queue            | 1      |   520.55 ns |  14.006 ns |  41.298 ns |   520.89 ns |  1,921,035.0 |  4.43x slower |   0.43x | 0.0749 |      - |    1256 B |  5.06x more |
|                            |                  |        |             |            |            |             |              |               |         |        |        |           |             |
| **RelaunchSettled**            | **Queue**            | **10**     |   **107.28 ns** |   **2.498 ns** |   **7.365 ns** |   **107.28 ns** |  **9,321,677.4** |      **baseline** |        **** | **0.0148** |      **-** |     **248 B** |            **** |
| WritesDuringFlight         | Queue            | 10     | 2,090.29 ns |  41.236 ns |  78.456 ns | 2,085.78 ns |    478,402.1 | 19.58x slower |   1.56x | 0.3319 | 0.0019 |    5568 B | 22.45x more |
| WritesDuringObservedFlight | Queue            | 10     | 2,454.19 ns |  46.354 ns |  87.064 ns | 2,458.44 ns |    407,466.7 | 22.99x slower |   1.80x | 0.4044 | 0.0038 |    6800 B | 27.42x more |
