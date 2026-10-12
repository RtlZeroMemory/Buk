# BUDGET: accepted WorkerBudget contract

S5-R6 fixes worker accounting, R7 extracts work recording; S5-R32 corrects cyclic publication.

## Exact API (Buk.Base, WorkerBudget.fs)

```fsharp
[<RequireQualifiedAccess>]
type WorkerFlightResult<'T> = Complete of 'T | NeedsCanonicalResolution
type WorkerBudget =
    member Capacity: int
    member Active: int
    member Peak: int
    member Acquire: CancellationToken -> IDisposable
    member Run: CancellationToken * (unit -> 'T) -> 'T
    member Map: int * CancellationToken * 'T array * ('T -> 'U) -> 'U array
    member Await: CancellationToken * Task<'T> -> 'T
    member SingleFlight: IComparer<'K> * ('K list -> 'T) -> WorkerSingleFlight<'K,'T>
type WorkerSingleFlight<'K,'T> =
    member Capture: CancellationToken * 'K * (unit -> 'T) -> WorkerFlightResult<'T>
    member Resolve: CancellationToken * 'K * (unit -> 'T) -> 'T
    member Demand: CancellationToken * 'K * (unit -> 'T) -> 'T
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
runs inline. Await/joins surrender and restore permits before enclosing catch/finally resumes.

Capture/Resolve are live root scopes; Demand is dependency-only. Parallel captures may share
complete acyclic flights. A cycle marks its actual flights and incoming active consumers pending,
using the same graph's iterative reverse walk. A private owner-matched signal unwinds opaque
callbacks into NeedsCanonicalResolution; no domain cycle callback/T or successful pending flight
publishes, even after a swallowed signal. Edges name flight instances, excluding retired retries.
Root/mode overlap and escaped/undrained child scopes refuse. Failures/cancellation release;
canceled waiters preserve owners. Successful request-local coordination is not retained products.

The caller drains captures, then visits canonical roots through its existing Query owner.
Resolve receives a fresh private factory; it replaces pending cells in the same registry and
invokes the domain cycle callback in canonical demand order. Internal RunCanonical keeps nested
Map canonical within that resolution, including inherited child contexts; unrelated work remains
parallel. Generic Map performs no hidden replay. Complete acyclic dependencies retain full
read/work receipts. Interrupted private prefixes discard reads/charges/diagnostics/counters;
only resolved products replay work, preserving terminal work and first capacity crossings.

QueryWorkRecorder.Record(limit,maximum,amount,calls,distinct) and Take():WorkCharge list preserve
the displaced collector; one private capture owns a recorder. QueryExecutor alone decides
capacity/admission/fingerprint/publication; its old collector is deleted.
BuildRequest/CompilationWork/DriverInputs/session carry one Workers/Jobs owner, without keying
it. Root phase compute envelopes remain inside Evaluate. Backend entries take the same budget
and cancellation; LlvmModule owns acquisition and native cleanup. nativeEmissionGate is deleted.
Context/module/machine/options/buffer/builders/cleanup are local; target init is thread-safe lazy.
KILL: any concurrent LLVM corruption. No timing saving is claimed; partition/gate prices are INT's.
