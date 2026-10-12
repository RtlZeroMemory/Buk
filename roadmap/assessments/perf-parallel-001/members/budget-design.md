# BUDGET: proposed WorkerBudget contract

Phase A at base `2d5e2a3b`; awaiting GO. Readers: PARTS, FRONT5, MIR5, INT, scheduler reviewers.
## Exact proposed API (`Buk.Base`, `WorkerBudget.fs`)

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
module WorkerBudget =
    val create: logicalProcessors: int -> configured: int -> WorkerBudget
    val shared: WorkerBudget
    val resolveJobs: logicalProcessors: int -> defaultJobs: int -> optionValue: string option -> environmentValue: string option -> Result<int, string>
```
`create` rejects non-positive inputs; capacity is min(configured, logicalProcessors).
`shared` is the sole production counting owner, with the logical-CPU ceiling. Inject it into
requests; isolated test budgets exercise controlled schedules. `resolveJobs` selects explicit
option, then BUK_JOBS, then request default; selected invalid/zero/negative/overflow text fails.
CLI/host default logical CPUs; test-host default 1. Jobs never enters keys or output.
Recommendation requiring ruling: jobs limits each request's scheduling width, while all
requests use one shared CPU ceiling. This keeps concurrent test requests from multiplying pools
and permits explicit parity jobs 2/8 without mutating process-wide state between requests.

`Acquire` is a synchronous same-thread scope. The first scope takes a cancelable counting
permit; nested scopes on that physical worker reuse it. Dispose releases exactly once,
including exception/cancellation. Ownership is thread-local, never inherited by child tasks.
`Run` wraps Acquire in `use`; native cleanup stays inside it. `Map` uses at most min(jobs,
Capacity, input count) active workers and stores results by input index. Its caller suspends
any held permit while joining, then restores ownership; jobs 1 uses the same owning scheduler.
External cancellation and thrown failures drain all started workers before returning/throwing;
exception selection is canonical input order. Typed source errors stay captured task results.

Demanded queries retain their own single-flight/cycle state outside this budget. The waiting
worker claims and executes an unstarted demand through `Run` inline, using its existing permit.
If another worker owns it, `Await` suspends the waiter's permit for the wait and restores it
before continuation. No occupied permit waits for another queued permit. Neither Map nor Await
touches QueryExecutor; worker work/diagnostics merge at the existing canonical owner.

## Owners, data flow and verification

`BuildRequest` resolves environment/CLI jobs once; `CompilationWork` exposes `Workers` and
`Jobs`; request/session/driver inputs carry them to FRONT5/MIR5/PARTS. Backend entry points
carry the same budget and cancellation to `LlvmModule.withModule`; raw test callers explicitly
use the test-host budget. Delete `nativeEmissionGate`, retain `withModuleCore` as the sole route.
Current `initialization` is an F# lazy; context, module and target machine are created and
disposed per `withModuleCore`; pass options and object buffers are local. Inspect sibling
lowering state before removal. Register file/owner, test affinity and architecture lock ban.

Risks: inherited leases, nested joins, cancellation during permit restoration, native globals,
and accidentally charging/mutating the single-thread executor on workers. Controlled saturation
tests cover scheduler risks; sixteen-program serial/concurrent bytes and native suites cover
LLVM. KILL: any concurrent LLVM corruption is reported and stops concurrent emission.
Pricing: post-GO interleaved parent/candidate N ≥ 5 for gains; private stores; jobs 1/2/8
through the heavy wrapper. No Phase A measurement or sprint-gate claim.
