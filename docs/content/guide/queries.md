---
title: Queries and mutations
order: 24
---

`Ranvier.Query` keeps **visited remote data** consistent across pages while leaving navigation history and unsaved drafts in your application model. Fetched results remain ordinary immutable records; reads never start I/O.

```fsharp
open Ranvier
open Ranvier.CE
open Ranvier.Query

let client = new QueryClient(graph)
let index = client.Define(loadIndex)       // unit -> CancellationToken -> Task<Index>
let sections = client.Define(loadSection)  // int -> CancellationToken -> Task<Section>
let words = client.Define(loadWord)        // int -> CancellationToken -> Task<Word>

let lease = sections.AcquireOwned(sectionId, pageOwner)
let loading = lease.EnsureAsync()
```

## Acquisition, staleness, and retained refresh

Define each `QueryFamily<'Key, 'T>` once on a `QueryClient` (`Define(fetch)` uses `EqualityComparer<'Key>.Default`; pass `Define(keyComparer, fetch)` when distinct key representations name the same resource). Acquire a `QueryLease<'T>` per consumer (`Acquire` attaches to the ambient `Owner`; `AcquireOwned(key, owner)` attaches to an explicit page scope).

- **Explicit demand & prefetching:** `Acquire` and `AcquireOwned` call `Ensure()` synchronously to start missing or stale loads. To prefetch ahead of navigation, acquire a short-lived lease on the upcoming key (its data stays warm while any lease holds it; final lease disposal evicts the entry: [`query_lease_dispose_idempotent_refcount`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Extensions.html#query_lease_dispose_idempotent_refcount), [`query_lease_dispose_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Extensions.html#query_lease_dispose_spec)).
- **`Value` vs `State`:** `lease.Value` is a tracked read that suspends during initial load and throws on initial failure. `lease.State` is a tracked read of `QuerySnapshot<'T>` (`{ Data; FetchStatus; Error; IsStale }`); metadata transitions (`FetchStatus.Fetching` / `Idle`, refresh errors, `IsStale`) leave `Value` readers quiet ([`publication_comparer_guarded_refines_cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Extensions.html#publication_comparer_guarded_refines_cutoff)).
- **Retained refresh & fenced publication:** `Ensure` / `EnsureAsync` load missing or stale entries or join an active flight; `Refresh` / `RefreshAsync` supersede the flight while keeping accepted `Data` visible across reloads and failures ([`query_refresh_retains_data`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Extensions.html#query_refresh_retains_data), [`query_start_refresh_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Extensions.html#query_start_refresh_spec)). Async variants complete *after* graph publication; superseded flights or disposed leases cancel only their own waiters ([`query_publish_fenced`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Extensions.html#query_publish_fenced), [`query_publish_fenced_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Extensions.html#query_publish_fenced_spec)). See the [query API reference](/reference/ranvier-query/index.md).

```fsharp map replay code=collapsed code-max-height=22rem
let desk = Desk<string>()
let demand = signal { return 0 }
let fetch = createAsync (fun _ _ -> desk.Quote demand.Value)
let cached = signal { return "No data" }
let outcome =
    boundary {
        pending (fun _ -> None)
        failed (fun error _ -> Some (Result.Error error.Message))
        let! v = fetch
        return Some (Result.Ok v)
    }
effect {
    let! res = outcome
    match res with
    | Some (Result.Ok value) -> cached.Value <- value
    | _ -> ()
}
let page = memo {
    let! value = cached
    and! res = outcome
    return
        match res with
        | None -> value + " (loading)"
        | Some (Result.Error error) -> value + " (" + error + ")"
        | Some (Result.Ok _) -> value
}
effect {
    let! text = page
    printfn "%s" text
}

controls [
    button "Answer initial load" (fun () -> desk.Settle "Tea")
    |> describe "The accepted record becomes available to the page."
    |> expect "initial value published" (fun () -> cached.Peek = "Tea" && page.Peek = "Tea")
    button "Refresh" (fun () -> demand.Value <- demand.Peek + 1)
    |> describe "Refresh starts a request; the accepted Tea record remains visible."
    |> expect "refresh retains data" (fun () -> cached.Peek = "Tea" && desk.Pending = 1)
    button "Fail refresh" (fun () -> desk.Fail "offline")
    |> describe "Failure is metadata: the page still has Tea."
    |> expect "failure retains data" (fun () -> cached.Peek = "Tea" && page.Peek.Contains "offline")
    button "Retry and answer" (fun () ->
        demand.Value <- demand.Peek + 1
        desk.Settle "Coffee")
    |> describe "Explicit demand retries; only the new response publishes."
    |> expect "retry publishes" (fun () -> cached.Peek = "Coffee" && page.Peek = "Coffee")
]
```

## Save once, reconcile loaded queries

`UpdateIfLoaded`, `SetIfLoaded`, `Invalidate`, and `InvalidateWhere` return deferred `QueryEdit` values applied atomically in one FIFO batch via `client.Commit(edits)` or `client.Mutate(input, send, reconcile)` ([`query_commit_atomic_staging`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Extensions.html#query_commit_atomic_staging), [`query_commit_staging_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Extensions.html#query_commit_staging_spec)):

```fsharp
let reconcile saved = [
    index.UpdateIfLoaded((), fun old ->
        { old with TotalWordCount = saved.TotalWordCount })
    sections.UpdateIfLoaded(saved.SectionId, fun old ->
        { old with Words = upsertById (toPreview saved.Word) old.Words })
    words.SetIfLoaded(saved.Word.Id, saved.Word)
]

let pending = client.Mutate(draft, saveWord, reconcile)
```

- **Loaded with data:** patches `Data` and retires any superseded in-flight request.
- **Loaded without data:** retires its active request and marks the entry stale.
- **Absent key:** stays absent — unvisited detail records are never allocated, and invalidation starts no I/O.

Awaiting `Mutate` returns `MutationOutcome<'T>`:

- `Applied saved`: server write and cache reconciliation both succeeded.
- `RequestFailed error`: server call failed; cache is untouched (no automatic retry).
- `ReconciliationFailed (saved, error)`: `Mutate` invalidates every cached query. **The server already committed the write — refresh active queries rather than repeating the mutation.**
- Client disposal cancels `Mutate` (`OperationCanceledException`) so late replies from a prior session never overwrite a fresh session. Updaters must be pure and non-reentrant, and client methods must run on the graph thread ([Streams and threading](streams-and-threading.md)). See [query benchmarks](../benchmarks/queries.md) for commit and retirement measurements.

## Navigation and pagination

For filtered, sorted, or paginated endpoints, include every parameter (`SectionId`, `Filter`, `Cursor` / `Page`) in the query key and reconcile writes by invalidating matching pages:

```fsharp
type SectionPageKey = { SectionId: int; Page: int; Filter: string }
let pages = client.Define<SectionPageKey, SectionSlice>(loadSectionPage)

// Inside mutation reconciliation:
pages.InvalidateWhere(fun key -> key.SectionId = saved.SectionId)
```

In multi-page workflows (see [`examples/Ranvier.Query.Dictionary`](https://github.com/ranvier-org/Ranvier/tree/master/examples/Ranvier.Query.Dictionary)), one session owns the `QueryClient`, each navigation stack entry owns its `Owner` and `QueryLease<_>` handles, and editors keep local drafts independent of cached records:

```fsharp
type Editor = { SectionId: int; Detail: QueryLease<Word> option; Draft: Word option; Saving: bool }
type Content = IndexPage of QueryLease<Index> | SectionPage of QueryLease<Section> | EditorPage of Editor
type Page = { Owner: Owner; Content: Content; Error: exn option }
```

```fsharp map replay code=collapsed code-max-height=22rem
let sectionQuery = signal { return "Tea" }
let saved = createAsyncSource<string> ()
let currentPage = signal { return "editor" }
let editorOwner, wordQuery, draft =
    createRoot (fun owner ->
        let wordQuery = Trace.named "wordQuery" (fun () -> signal { return "Tea" })
        let draft = Trace.named "draft" (fun () -> signal { return wordQuery.Peek })
        owner, wordQuery, draft)
let mutable submitted = "Tea"
effect {
    let! value = saved
    batched {
        sectionQuery.Value <- value
        if not editorOwner.IsDisposed then wordQuery.Value <- value
    }
}
let view = memo {
    let! pg = currentPage
    if pg = "editor" then
        let! d = draft
        return "Draft: " + d
    else
        let! s = sectionQuery
        return "Section: " + s
}
effect {
    let! v = view
    printfn "%s" v
}

controls [
    button "Edit draft" (fun () -> if not editorOwner.IsDisposed then draft.Value <- "Green tea")
    |> describe "Typing changes only the editor draft; shared fetched records stay unchanged."
    |> expect "draft is independent" (fun () -> sectionQuery.Peek = "Tea" && wordQuery.Peek = "Tea")
    button "Save" (fun () -> if not editorOwner.IsDisposed then submitted <- draft.Peek)
    |> describe "The client owns the pending save; it has captured the draft."
    button "Back" (fun () ->
        batched {
            currentPage.Value <- "section"
            editorOwner.Dispose ()
        })
    |> describe "The draft and final detail lease disappear. The section and client-owned save remain."
    |> expect "editor released" (fun () -> editorOwner.IsDisposed && view.Peek = "Section: Tea")
    button "Server replies" (fun () -> saved.Settle submitted)
    |> describe "Reconciliation updates the retained section, and its view follows the cache."
    |> expect "view sees save after Back" (fun () -> view.Peek = "Section: Green tea" && sectionQuery.Peek = "Green tea")
]
```

Combine navigation state and `lease.State` in a reactive view so UI updates fire on either message dispatch or query publication:

```fsharp
let renderSnapshot render (state: QuerySnapshot<_>) =
    match state.Data, state.Error with
    | Some data, Some err -> $"{render data} ({err.Message})"
    | Some data, None when state.FetchStatus = FetchStatus.Fetching -> $"{render data} (refreshing)"
    | Some data, None -> render data
    | None, Some err -> $"Error: {err.Message}"
    | None, None -> "Loading…"

let view = memo {
    let! current = model
    match current.History.Head.Content with
    | IndexPage lease -> return renderSnapshot (fun idx -> $"{idx.TotalWordCount} words") lease.State
    | SectionPage lease -> return renderSnapshot _.Name lease.State
    | EditorPage ed -> return ed.Draft |> Option.map _.Def1 |> Option.defaultValue "Loading…"
}
```

- **Open:** create a page `Owner`, call `AcquireOwned(key, owner)`, and await `EnsureAsync` (seed `Draft` only if unset).
- **Back:** dispose the popped page's `Owner` and call `Ensure()` on the revealed page; in-flight `client.Mutate` saves outlive the closed editor and reconcile retained queries on reply.
- **Home / logout:** dispose the session `QueryClient` to fence all pending loads and mutations.
