---
title: Editable values, drafts and forms
description: Choose single-value and async primitives, buffer local edits, and validate multi-field forms.
---

Forms and interactive editors mix owned inputs, optimistic overrides, derived validation, and
async state. Start with the primitive whose write capability, lifetime, and upstream-refresh rule
match each value.

## Choosing a single-value or async primitive

| Primitive | Builder / factory | Cost & footprint | Use when |
| --- | --- | --- | --- |
| `Signal<'T>`{fsharp} | `signal`{fsharp} / `createSignal`{fsharp} | $O(1)$ read, $O(\text{affected})$ write; `~48 B` node | Mutable source cell owned by this component or graph (see [Signals](signals.md)). |
| `ReadOnlySignal<'T>`{fsharp} | `sig.AsReadOnly ()`{fsharp} / `Signal.readOnly`{fsharp} | **No perf win; adds wrapper indirection** (`0 B` heap node vs identity `Memo`{fsharp}) | Restricting callers to read-only access across a module boundary without allocating a `Memo`{fsharp}. |
| `Editable<'T>`{fsharp} | `editable`{fsharp} / `createEditable`{fsharp} | $O(1)$ local edit; 1 signal + 2 memos | Optimistic local override that **resets automatically** when the upstream seed moves. |
| `Editable<'T>`{fsharp} (draft) | `draft`{fsharp} / `createDraft`{fsharp} | $O(1)$ local edit; 1 signal + 2 memos | Buffered form input (`IsEdited`{fsharp}) that **preserves uncommitted edits** across upstream refreshes until `Reset ()`{fsharp} or commit. |
| `Memo<'T>`{fsharp} | `memo`{fsharp} / `createMemo`{fsharp} | $O(1)$ clean hit; `0 B` struct `MergedPair`{fsharp} on `and!`{fsharp} | Pure cached derivation with Phase-1 key + Phase-2 output cutoff (see [Memos and computation expressions](memos-and-ce.md)). |
| `Memo<'T>`{fsharp} (owning) | `memo { owning ... }`{fsharp} / `createMemoWith`{fsharp} | Owns a per-run child scope | Derived computation whose Phase-2 body creates child reactive nodes or `cleanup`{fsharp} blocks. |
| `AsyncSource<'T>`{fsharp} | `createAsyncSource`{fsharp} | 3-state push cell; no equality cutoff | Externally settled `Pending`{fsharp} / `Ready`{fsharp} / `Failed`{fsharp} outcomes pushed from callbacks or tests. |
| `AsyncMemo<'T>`{fsharp} | `asyncMemo`{fsharp} / `createAsync`{fsharp} | Reuses `CancellationTokenSource`{fsharp} (`TryReset`{fsharp}) | Cancellable `Task<'T>`{fsharp} / `ValueTask<'T>`{fsharp} flight with concurrency policy and settled-value cutoff (see [Async sources, flights and boundaries](async-and-boundaries.md)). |
| `StreamMemo<'T>`{fsharp} | `stream`{fsharp} / `createStream*`{fsharp} | `0 B` coalesced off-thread burst wakeup | Folded push or `IAsyncEnumerable<'T>`{fsharp} accumulator that restarts when Phase-1 inputs change (see [Streams, threading and multi-graph dispatch](streams-and-threading.md)). |
| `Boundary<'T>`{fsharp} | `boundary`{fsharp} / `createBoundary`{fsharp} | Owns body scope; output cutoff | Catches `Pending`{fsharp} and/or `Failed`{fsharp} reads into displayable `Ready`{fsharp} values (optionally retaining `last`{fsharp} via `'T voption`{fsharp}). |
| `Timed<'T>`{fsharp} | `debounced`{fsharp} / `throttled`{fsharp} | $O(1)$ capture; $\le 1$ timer (`0` for `throttledFirst`{fsharp}) | Timed admission gate ahead of expensive memos, effects, or async flights (see [Equality, buffers and timing](equality-and-timing.md)). |

For shared key-indexed remote caches with lease retention and mutation invalidation, see
[`Ranvier.Query`](queries.md); for open-key bounded caches, see [Memo tables](memo-tables.md).

## Editable values

An `Editable<'T>`{fsharp} built with `editable`{fsharp} (or `createEditable`{fsharp}, C#
`Reactive.Editable`{fsharp}) derives its initial value from upstream sources. Assign a local value
with `field.Value <- v`{fsharp}.

The field **drops its local edit** when the seed publishes an unequal value under the graph's
equality policy (matching Solid 2's writable memo semantics).

| Member / descriptor | Behavior |
| --- | --- |
| `field.Value`{fsharp} / `field.Value <- v`{fsharp} | Tracked read of the active edit or seed; setting records a local edit against the seed's current version. |
| `field.IsEdited`{fsharp} / `Editable.isEdited field`{fsharp} | Tracked `bool`{fsharp} (`true`{fsharp} while a local edit is in force). |
| `field.Upstream`{fsharp} / `Editable.upstream field`{fsharp} | Tracked read of the live upstream seed, ignoring any local edit. |
| `field.Reset ()`{fsharp} | Clears the local edit and reveals `Upstream`{fsharp}. |
| `TryValue`{fsharp}, `Peek`{fsharp}, `Status`{fsharp} | Non-throwing `Reading<'T>`{fsharp}, untracked read, and `Status`{fsharp} flags. |

Bind `let! prev = editable.previous`{fsharp} (`'T voption`{fsharp}) or
`editable.previousOr seed`{fsharp} when the seed needs its own prior publication.

:::warning Reference-type seeds under `JsIdentityPolicy`
Under the default `JsIdentityPolicy`{fsharp}, returning a freshly allocated record on every run
looks like a new value and drops local edits. Project a primitive/string field per
`editable`{fsharp}, return `prev`{fsharp} when fields match, or configure equality (see
[Equality, buffers and timing](equality-and-timing.md)).
:::

## Drafts

`draft`{fsharp} (or `createDraft`{fsharp}, C# `Reactive.Draft`{fsharp}) returns an
`Editable<'T>`{fsharp} whose local edit **survives upstream reloads**, `Pending`{fsharp}
refreshes, and `Failed`{fsharp} seeds until `Reset ()`{fsharp} is called.

While edited, `field.Upstream`{fsharp} still tracks the latest server value so the UI can surface
a reload banner without overwriting user input. The `draft.previous`{fsharp} and
`draft.previousOr seed`{fsharp} tokens track the seed's own history.

Edit both fields to `"Grace"`{fsharp}, then push `"Katherine"`{fsharp} to `savedName`{fsharp}:
`quickEdit`{fsharp} adopts `"Katherine"`{fsharp}, while `formDraft`{fsharp} preserves
`"Grace"`{fsharp} until **Reset draft**.

```fsharp map timeline
let savedName = signal { return "Ada" }
let quickEdit =
    editable {
        let! s = savedName
        return s
    }
let formDraft =
    draft {
        let! s = savedName
        return s
    }
let summary =
    memo {
        let! q = quickEdit
        and! d = formDraft
        return $"{q} | {d}"
    }
effect {
    let! text = summary
    printfn "%s" text
}

controls [
    button "Edit both to Grace" (fun () ->
        batched {
            quickEdit.Value <- "Grace"
            formDraft.Value <- "Grace"
        })
    |> describe "Both fields now hold the local edit Grace."
    |> expect "both show Grace" (fun () ->
        quickEdit.Peek = "Grace" && formDraft.Peek = "Grace" && formDraft.IsEdited)
    button "Upstream -> Katherine" (fun () -> savedName.Value <- "Katherine")
    |> describe "quickEdit resets to Katherine; formDraft preserves Grace."
    |> expect "editable follows upstream while draft retains edit" (fun () ->
        quickEdit.Peek = "Katherine" && formDraft.Peek = "Grace" && formDraft.Upstream = "Katherine")
    button "Reset draft" (fun () -> formDraft.Reset ())
    |> describe "Reset drops the buffered edit and reveals Katherine."
    |> expect "draft reveals Katherine" (fun () ->
        formDraft.Peek = "Katherine" && not formDraft.IsEdited)
]
```

## Form validation

Represent a form as a record of per-field `draft`{fsharp}s (or `signal`{fsharp}s for purely local
forms) rather than one whole-record signal. Typing in `Name`{fsharp} wakes only `Name`{fsharp}'s
readers and validator without copying the record or running unrelated field selectors.

Wrap multi-field resets and commits in `batched { ... }`{fsharp} so downstream observers flush
once:

```fsharp
open Ranvier
open Ranvier.CE

type Profile = { Name: string; Age: int }

type ProfileForm =
    {
        Name: Editable<string>
        Age: Editable<int>
        NameError: Memo<string option>
        AgeError: Memo<string option>
        IsDirty: Memo<bool>
        CanSubmit: Memo<bool>
    }

module ProfileForm =
    let create (saved: Signal<Profile>) =
        let name = draft { let! p = saved in return p.Name }
        let age = draft { let! p = saved in return p.Age }

        let nameError =
            memo {
                let! raw = name
                return if System.String.IsNullOrWhiteSpace raw then Some "Required" else None
            }

        let ageError =
            memo {
                let! n = age
                return if n < 0 || n > 130 then Some "Out of range" else None
            }

        let isDirty =
            memo {
                let! d1 = Editable.isEdited name
                and! d2 = Editable.isEdited age
                return d1 || d2
            }

        let canSubmit =
            memo {
                let! dirty = isDirty
                and! e1 = nameError
                and! e2 = ageError
                return dirty && e1.IsNone && e2.IsNone
            }

        { Name = name; Age = age; NameError = nameError; AgeError = ageError; IsDirty = isDirty; CanSubmit = canSubmit }

    let reset (f: ProfileForm) =
        batched {
            f.Name.Reset ()
            f.Age.Reset ()
        }

    let commit (saved: Signal<Profile>) (f: ProfileForm) =
        batched {
            saved.Value <- { Name = f.Name.Peek.Trim (); Age = f.Age.Peek }
            reset f
        }
```
