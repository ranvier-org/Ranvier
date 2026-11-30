# A cancelled flight's exception, created when it fails the memo

Measured here on 2026-11-30 for commit `659821d` (branch `perf/cancel-without-throw`) against its parent
`dcdd717`. The baseline tree is `dcdd717` with the commit's `bench/Ranvier.Benchmarks/Suspension.fs`, so both
trees run the same benchmark code.

## The change

An async memo built the exception of a cancelled flight by awaiting the task and catching the throw
(`Platform.cancellation`). It did so for every cancelled flight, including one superseded under `CancelPrevious`,
whose outcome is then dropped. A cancelled flight's outcome now carries a placeholder (`Platform.deferredOutcome`).
`AsyncMemo.ApplyResult` turns it into the awaited exception through `Platform.reasonOf`, in the two branches that
publish the failure. A failed reader sees the same exception as before.

## Environment

Windows 11, AMD Ryzen 9 9900X (12 cores, 24 threads), .NET SDK 10.0.404, BenchmarkDotNet 0.15.8,
`Ranvier.Benchmarks.Config.full` (UnrollFactor 16). The machine was not idle: `Get-Counter` sampled 14–27% total CPU
before each full run.

## Full job

`dotnet run --project bench/Ranvier.Benchmarks -c Release -- --filter '*.FlightBenchmarks.*' '*.FlightPolicyBenchmarks.*'`,
once per tree, 45 minutes apart. Reports: [`before/`](before/) and
[`../results/`](../results/Ranvier.Benchmarks.Suspension.FlightBenchmarks-report-github.md).
Mean per iteration.

| Case | Before | After | After / before | Allocated before | Allocated after |
|---|---:|---:|---:|---:|---:|
| `WritesDuringObservedFlight`, `CancelPrevious`, `Writes=1` | 2,295.6 ns | 544.8 ns | 0.24 | 1,864 B | 1,664 B |
| `WritesDuringObservedFlight`, `CancelPrevious`, `Writes=10` | 20,844.5 ns | 4,559.3 ns | 0.22 | 12,880 B | 10,880 B |

Each superseded flight that cancels with its token costs about 1.8 µs and 200 B less. Under the other policies the
token stays uncancelled, and allocations are equal in every other case of both classes.

The two full runs disagree by up to 1.86× on cases that reach no cancellation (`RelaunchSettled`, `FinishCurrent`,
`Writes=1`: 64.4 ns before, 119.8 ns after), in both directions. The interleaved runs below attribute that to drift
between the runs.

## Interleaved short job

`--short` with `--filter '*.FlightPolicyBenchmarks.*' '*.FlightBenchmarks.RelaunchSettled' '*.FlightBenchmarks.WritesDuringObservedFlight'`,
run as baseline, fix, baseline, fix. The ratio is the fix tree's two means over the baseline tree's two.

| Cases | Fix / baseline |
|---|---|
| `RelaunchSettled`, 12 cases | 0.88 to 1.11 |
| `WritesDuringObservedFlight`, 10 cases without `CancelPrevious` | 0.97 to 1.12 |
| `FlightPolicyBenchmarks`, 4 cases | 0.74 to 1.02 |
| `WritesDuringObservedFlight`, `CancelPrevious`, `Writes=1` | 0.29 (2,185 / 2,449 ns to 707 / 618 ns) |
| `WritesDuringObservedFlight`, `CancelPrevious`, `Writes=10` | 0.21 (19,370 / 19,956 ns to 4,550 / 3,747 ns) |

Within one tree, the two rounds of a case differ by up to 66 % (`FlightPolicyBenchmarks.CancelPrevious`,
`Completed`, baseline: 129.3 and 77.8 ns), so the spread of the other cases is noise of the short job.

## The throw on its own

A `Stopwatch` loop in `dotnet fsi --optimize+` timed `t.GetAwaiter().GetResult()` and its catch at 1.5–1.9 µs per
call on a cancelled `TaskCompletionSource` task, against 67–146 ns for `TaskCanceledException(t)` without a throw.
These figures are noisy and come from a different harness from the tables above.
