# BUDGET: accepted WorkerBudget contract

R6/R7 fix accounting/recording; R32 corrects cyclic publication; R40/R43 fix depth/lifetime.

```fsharp
[<RequireQualifiedAccess>]
type WorkerFlightResult<'T> = Complete of 'T | NeedsCanonicalResolution
type WorkerFlightStep<'K,'T> = Complete of 'T | Demand of WorkerFlightDemand<'K,'T>
and WorkerFlightTask<'K,'T> = { Advance: 'T option -> WorkerFlightStep<'K,'T>; Dispose: unit -> unit }
and WorkerFlightDemand<'K,'T> // opaque owner/scope/parent-generation suspension
type WorkerBudget =
    member Capacity: int
    member Active: int
    member Peak: int
    member Acquire: CancellationToken -> IDisposable
    member Run: CancellationToken * (unit -> 'T) -> 'T
    member Map: int * CancellationToken * 'T array * ('T -> 'U) -> 'U array
    member Await: CancellationToken * Task<'T> -> 'T
    member Await: CancellationToken * (unit -> 'T) -> 'T
    member SingleFlight: IComparer<'K> * ('K list -> 'T) -> WorkerSingleFlight<'K,'T>
type WorkerSingleFlight<'K,'T> =
    member Capture: CancellationToken * 'K * (unit -> WorkerFlightTask<'K,'T>) -> WorkerFlightResult<'T>
    member Resolve: CancellationToken * 'K * (unit -> WorkerFlightTask<'K,'T>) -> 'T
    member Demand: CancellationToken * 'K * (unit -> WorkerFlightTask<'K,'T>) -> WorkerFlightStep<'K,'T>
module WorkerBudget =
    val create: int -> int -> WorkerBudget
    val shared: WorkerBudget
    val resolveJobs: int -> int -> string option -> string option -> Result<int,string>
```

create rejects non-positive inputs; capacity = min(configured, CPUs). shared is the CPU ceiling;
request jobs limits batch width. Option wins over BUK_JOBS then default. CLI/host default CPUs;
in-process default 1 even with UserStore. Jobs enters no product/output identity.
Acquire is synchronous/same-thread; nested scopes reuse permits, child tasks never inherit them.
Map returns canonical slots, drains work and selects thrown errors in input order; nested Map
runs inline. Both Await forms restore before catch/finally; sync has no post-acquisition cancel check.
Capture/Resolve own iterative private frame stacks in the same request-local registry/graph.
Advance(None) starts once; Advance(Some child) resumes once per consumed dependency, without
callback replay or CLR depth. Demand issues a live owner/parent-generation single-use step;
Unused/reused/escaped/foreign/wrong-parent steps refuse; one ambient guard spans registries/budgets and rejects inherited live/stale roots.
Child Task/Map constructs ordered steps only. Dispose runs once before success or during full
iterative cleanup; edges live through Dispose until parent resume. Original failure/cancel wins;
real Dispose failure outranks private cycle interruption. Waiter cancel preserves the owner.

The caller drains captures, then visits canonical roots through its existing Query owner.
Cycles mark actual flights and active incoming consumers pending iteratively; Capture returns
NeedsCanonicalResolution without a domain callback/T, even after swallowed control signals.
Resolve replaces pending cells with fresh private tasks and alone calls the domain cycle owner.
RunCanonical flows to child contexts; generic Map stays unchanged, unrelated work parallel.
Pending/cancel/live checks after Dispose suppress T. Complete children retain safe immutable
read/work/diagnostic receipts; interrupted prefixes discard. Query alone merges terminal traces
and replays their work at original demand sites, preserving exact first capacity crossings.

QueryWorkRecorder.Record(limit,maximum,amount,calls,distinct) and Take():WorkCharge list preserve
the displaced collector; one private capture owns a recorder. QueryExecutor alone decides
capacity/admission/fingerprint/publication; its old collector is deleted.
BuildRequest/CompilationWork/DriverInputs/session carry one Workers/Jobs owner, without keying
it. Root phase compute envelopes remain inside Evaluate. Backend entries take the same budget
and cancellation; LlvmModule owns acquisition and native cleanup. nativeEmissionGate is deleted.
Native handles/cleanup are local; target init is thread-safe lazy. KILL: concurrent LLVM corruption; no timing saving claimed (prices INT's).
