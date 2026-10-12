# BUDGET: accepted WorkerBudget contract

S5-R6 accepts Phase A 80623c9e; S5-R7 adds the recorder and single-flight foundation.

## Exact API (Buk.Base, WorkerBudget.fs)

```fsharp
[<Sealed>]
type WorkerBudget =
    member Capacity: int
    member Active: int
    member Peak: int
    member Acquire: cancellation: CancellationToken -> IDisposable
    member Run: cancellation: CancellationToken * action: (unit -> 'T) -> 'T
    member Map: jobs: int * cancellation: CancellationToken * inputs: 'T array * work: ('T -> 'U) -> 'U array
    member Await: cancellation: CancellationToken * demanded: Task<'T> -> 'T
    member SingleFlight: comparer: IComparer<'K> * cycle: ('K list -> 'T) -> WorkerSingleFlight<'K,'T>
type WorkerSingleFlight<'K,'T> =
    member Demand: cancellation: CancellationToken * key: 'K * compute: (unit -> 'T) -> 'T
module WorkerBudget =
    val create: logicalProcessors: int -> configured: int -> WorkerBudget
    val shared: WorkerBudget
    val resolveJobs: logicalProcessors: int -> defaultJobs: int -> optionValue: string option -> environmentValue: string option -> Result<int, string>
```

create rejects non-positive inputs; capacity = min(configured, CPUs). shared is the CPU ceiling; jobs
limits batch width. Explicit option wins over BUK_JOBS, then request default; selected invalid
text refuses work. CLI/host default logical CPUs; in-process default 1 even with UserStore.
Jobs enters no product/output identity. Isolated test budgets control schedules.

Acquire is synchronous and same-thread. Nested scopes reuse a physical permit; child tasks
never inherit it. Dispose releases once. Run scopes acquisition and native cleanup.
Map writes canonical-index slots, limits active workers and executes nested batches inline.
Joins and Await surrender any held permit and restore it before catch/finally resumes.
Started work drains on failure/cancellation; thrown failures select canonical input order.
Typed source failures remain values until the domain's canonical merge.

SingleFlight claims a fresh demand and runs it inline, or awaits its current owner.
Its request-local registry is coordination, not retained products. Logical dependency paths
flow to child tasks; permits do not. Sorted iterative wait-graph traversal detects cycles
and rotates the actual directed cycle to its least key, repeating that key at the end.
The domain callback constructs the outcome. Exceptions/cancellation remove failed flights;
waiter cancellation preserves the running owner. No QueryExecutor mutation occurs here.

## Recorder and data flow

Buk.Semantics.QueryWorkRecorder.Record(limit, maximum, amount, calls, distinct) preserves
the displaced Query.fs run collector exactly; Take(): WorkCharge list flushes/drains.
One worker owns one recorder. Query's existing capture, child recipes and replay use it;
the executor alone decides capacity at canonical merge. The old collector is deleted.

BuildRequest carries Workers, JobsOverride and DefaultJobs; CompilationWork exposes Workers
and resolved Jobs. Driver inputs/session carry them without keying them. Session creation
returns configuration failures before constructing a driver. Driver query compute envelopes
count root phase work within existing cancellation/accounting. Backend entries take the same
budget and token; LlvmModule.withModule scopes every route. nativeEmissionGate is deleted.
Context/module/machine/options/buffer/builders and cleanup state are emission-local; target
initialization remains a thread-safe lazy. Controlled tests cover counters/cycles/retries;
sixteen-program serial/concurrent bytes cover LLVM. KILL is any concurrent LLVM corruption.
Pricing stays indicative until interleaved parent/candidate N ≥ 5; no timing gain claimed.
