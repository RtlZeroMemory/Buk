# Runtime oracle provisional assessment

Member [BORROW-BASELINE-ORACLE-001](../../slices/BORROW-BASELINE-ORACLE-001.md)
of BORROW-BASELINE-001. Base: `f542889c50698bcf42873b74bb2dd5ba39918eeb`.
Current status: IMPLEMENTED work in progress; no executed result or final clearance.

The production owner remains `src/Buk.Backend.Llvm/LlvmStorage.fs`. Oracle mode
allocates a retained physical block with metadata outside usable bytes, two front
guards and an end guard. Reclaim atomically retires and poisons every usable byte;
metadata is published through one process list. Native libraries declare the
same helpers, and the executable defines them. No quarantined block is returned
to the OS. Existing user outstanding-count increment/decrement and `storage_leaked`
remain independent of physical quarantine. An exit sweep verifies guards and every
retired payload; a violation exits 125 through the target's existing process-exit
ABI. Poison-observing read controls produce actual changed output, not synthetic
reports. Read detection is bounded: unused, self-compared or eliminated reads can
escape observation.

Scratch keeps its admitted capacity, alignment padding and monotonic cursor.
Oracle mode reserves an actual retained parent and obtains usable physical child
payloads from the same owner. Physical child replacement preserves the parent
identity; shrink/same-size resize moves without increasing the semantic cursor.
Region end retires live descendants then its reservation. New lexical entry
gets fresh physical backing. Local context pointers are cleared after end and
unentered slots start null; function terminals end only local reservations after
payload evaluation. Caller-owned allocator contexts are never entered in that
function's local Scratch table. Trap does not become a normal cleanup exit.

[Activation contract](activation-contract.md) names the single request/policy/cache
seam and the staged shared-consumer adoption. [Completion matrix](completion-matrix.md)
contains the full scenario and research obligations. Initial observations use the
CENSUS `buk.borrow-baseline-census.v1` provisional shape, binding source, tree,
compiler, test assembly, driver, policy, native objects and complete outputs.
Actual suite time/memory, compile-host/cache adoption after PR78, final reviews and
S3 remain dependency(PERF-PARALLEL-001).

Region acceptance remains QUESTION: same-owner native evidence must pass and final
INT review must accept its bounded reservation/end proof. There is no Arena API
implementation or source-run claim in this member.
