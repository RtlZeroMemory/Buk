# Parallelism

Parallel iteration is an explicit semantic family over the one Iterator
protocol, never implicit execution of an ordinary loop and never a hidden
global pool. Its canonical public execution capability is a bounded
`ParallelExecutor`; ordinary iteration never consults ambient CPU count.
`ParallelExecutor.Create(workers:, capacity:, runtime: runtime, in: storage)` is
the one owner. Initial APIs accept only infallible Iterator[Error=Never].
`ForEach` uses a repeatable Direct/nonblocking/no-panic/no-trap action and a residual
discharge policy; `SumOrdered` and `SumUnordered` are admitted only for the
sealed compiler-known ParallelSumValue and narrower
ParallelUnorderedSumValue domains, respectively.

Admission requires verifier-owned capture Send/Share facts, Direct/nonblocking/
nonsuspending callback effects, nonescaping backing, disjoint writes or explicit
synchronization, worker-suitable allocator/storage, scope drain, and named
failure/cancellation/reduction policy. Allocator contention is normally a
performance explanation, not a safety error; a contention-free contract may
require per-worker Arena.

Initial callbacks are Direct and bounded by an explicit effect ceiling. A
future fallible/effectful operation must define observation order, cancellation,
cleanup, and residual ownership before admission. No winner/result becomes
observable before pending workers drain.

Parallel plans retain source item order, ownership mode, error/residual policy,
partition coverage, backing, and explicit execution capacity. Pairwise-disjoint
write proof is required; synchronized mutation remains explicit and does not
prove a logical transaction.

ParallelSumValue is sealed to primitive signed/unsigned integers plus f32/f64;
identity is numeric zero and addition is the ordinary type operation.
`SumOrdered` is exactly the sequential left fold: integer overflow panics at the
same element and floats preserve sequential rounding. ParallelUnorderedSumValue
is sealed to f32/f64; `SumUnordered` explicitly permits scheduler/tree
reordering and changed rounding. Checked integers are excluded because
reassociation could change the Panic point. Ordinary Sum never silently gains reassociation permission. Public
reduction/execution semantics project into `.bki`.

Specialized MIR owns ParallelPlan over verified iterator/callable facts;
Primitive retains partitions, execution capacity, reduction mode, ownership,
and drain. Queries key iterator instance, partition/proof generations,
callbacks/effects, static executor/runtime policy and storage/backing contracts,
const-specialized capacity when present, and reduction mode—never dynamic
executor/storage/capacity values or ambient CPU count. Optimization cannot manufacture
crossing, disjointness, associativity, or backing facts.

Diagnostics distinguish safety blockers from profitability advice: NoSend
capture, aliased write, escaping borrow, suspending/blocking callback,
unsupported effect, missing capacity/drain, allocator contention policy, and
ambiguous reduction order. Tests cover sequential equivalence, disjoint and
aliased partitions, arena drain, shared allocation, cancellation, MustDrop
residuals, hidden-worker rejection, and ordered/unordered floating reductions.
