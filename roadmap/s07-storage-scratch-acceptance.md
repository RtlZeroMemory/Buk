# S07 storage and Scratch acceptance

S07 implements the bounded CORE-STORAGE-001 and CORE-SCRATCH-001 contract on
base `e41251059037ffb3f3a46630b93beea18f01b9f1`. Its
`semantic-storage-reclaim` terminal receipt governs publication. The temporary
review mode is `deferred-combined`: the writer applies and attests the Buk,
Stdlib and F# source standards; no independent review clearance is claimed.
The combined review follows S08.

## Report 1 — effect and storage guarantees

The compiler admits `scratch CAP as name { ... }` only with a required
compile-time `usize` capacity. The lexical name is an ordinary explicit
Allocator value. It neither becomes nor replaces a StorageDestination, and
allocation still requires explicit `in: name`. Scratch has no external provider
and no System fallback.

`noalloc` admits the bounded compiler reservation itself and ordinary reclaim,
but rejects Allocate and Resize even when explicitly routed through Scratch.
Inline storage remains semantic owner storage rather than a physical native
stack promise. Environmental native-stack exhaustion is fatal; capacity and
checked arithmetic violations retain controlled Panic.

Binding rejects a Scratch-backed owner, view or callable that leaves the block,
and rejects an active region across suspension. HIR and MIR carry an
authenticated Scratch allocator value and exact constant extent. Generic
projection transports dependent extents; materialization must substitute an
exact admitted `usize` before codegen. The existing ID owners, opaque admission,
eight assemblies and FS1182 boundary remain unchanged.

## Report 2 — lifecycle, alignment and native behavior

LLVM reserves one backing object and separate cursor metadata for each lexical
Scratch local in a function activation. Each block entry resets that cursor, so
bounded repeated loop entry reuses storage rather than accumulating a new
reservation per iteration. Nested regions retain distinct provider/context
identities.

Allocation aligns the monotonic cursor with checked arithmetic. Both alignment
padding and payload bytes consume usable capacity; metadata does not. Reclaim
does not replenish the cursor. Resize returns existing backing when it is large
enough, otherwise consumes one newly aligned region allocation and copies the
old prefix. There is no fallback. Exhaustion sets the ordinary controlled-Panic
continuation, distinct from AllocError and from environmental fatal exhaustion.
Cleanup and StorageReclaim execute before the lexical backing is invalidated.

Focused Windows evidence in `ScratchStorageTests` covers zero, exact and
one-over capacity; alignment pressure; repeated allocation after reclaim;
resize; loop reset; nested and generic regions; normal owner cleanup; explicit
noalloc rejection; owner/view/callable escape; suspension rejection; and a
source-deleted projected generic instantiation. The raw-pointer case confirms
that Offset advances by `T` elements and permits one-past formation without
authorizing dereference. The terminal receipt supplies the configured Windows
native, Panic, ownership, projection and verifier lanes. This profile does not
run a Linux lane, so S07 does not claim Linux Scratch execution evidence.

## Report 3 — explanations, source ergonomics and limits

`bukc explain storage` reports the selected target and known semantic bytes for
locals, temporary environments, ABI parameters/results and lexical Scratch
capacity. It explicitly marks recursive call depth, foreign frame contribution,
unknown layouts and final optimized machine-frame bytes as unknown or excluded.
The report states that one lexical reservation is reused across loop entry. It
does not claim exact optimizer padding, native frame placement or total
call-stack depth.

The author Buk-source ergonomics check retains one low-ceremony form: a const
capacity, a named lexical allocator and explicit `in:` only at real allocation
sites. There is no Stack type, implicit allocator, compatibility spelling,
hidden clone, fallback, destruction policy or collection family. Public memory
documentation distinguishes usable capacity from metadata and alignment,
monotonic reclaim from destruction, controlled capacity Panic from fatal stack
exhaustion, and element-unit raw Offset from dereference authority.

This slice does not add a stack collection, segmented stack, heap fallback,
recoverable native-stack overflow, implicit StorageDestination, or recursive
resource destruction. The exhaustive implemented-Std numeric/source migration
remains S08.
