# Buk Language Constitution

This document owns Buk's language-wide promises. Detailed topic documents may
refine these rules but cannot weaken them.

## Identity

Buk is a human-first, algebraic, statically typed native systems language. It
is brace-based, semicolon-terminated, nominal by default, compiled through
LLVM, and has no garbage collector or managed runtime.

The initial product focus is native infrastructure and data-processing tools.
The governing design objective is minimum total reasoning burden for the
capability a program requires: writing, reading, diagnosing, verifying,
operating, and changing it. Preserve explicit authority and predictable costs;
source length alone is not a quality measure. Broader accepted capabilities
remain available in their dependency order.

Safe Buk guarantees:

- explicit ownership transfer and mutation authority;
- no hidden allocation, dynamic dispatch, hidden ambient service, blocking pool,
  source-level exception model, user catch/unwind system, foreign unwind, or
  hidden async runtime; compiler/runtime-owned Panic may use verified target
  mechanics while preserving Buk semantics and never unwinds across C;
- explicit storage, capability, unsafe, and foreign boundaries;
- deterministic resource obligations rather than implicit destruction;
- projection-first public contracts and explainable compiler decisions.
- typed deterministic metaprogramming over stable semantic views, with no host
  plugins, token substitution, or ambient compile-time authority. Ordinary
  functions, `const`, `$` and `quote` own the Meta surface. Authorized Code
  inspection and explicit body transforms pass ordinary verification; no hook
  exposes compiler IR or mints facts. `Meta.Scratch` is an explicit compile-time
  request capability, not a runtime allocator default. Ordinary allocator
  parameters remain usable at either stage.

Ratified changes ([decisions D1 and D9](../development/decision-log.md#language-decisions))
refine two of these guarantees.

"No hidden ambient service" means no service is reached implicitly. Std
platform operations such as files, console and processes are reached through
explicit calls; capability-scoped platform authority is a designed refinement,
not a prerequisite for Std IO. `System` is the process-root allocator value
handed to a `Main` that declares `in storage: Allocator`; it is never a hidden
fallback.

Call and capture authority and control effects are visible at their use sites:
`change`, `take`, `await`, and `try` for propagated typed failure. Local bindings,
assignments and aggregate construction also transfer values under the settled
Copy, borrowed-place and MustDrop rules in [ownership](ownership.md); the storage
construct itself expresses that transfer. The `try`
marker is ratified design; until the language capability ledger records it as
implemented, typed failure propagates without it.

The canonical declaration shape is:

    export func Parse(
        input: StringView,
        in storage: Allocator,
    ): Ast fails ParseError
    {
        ...
    }

Named value slots are name-first: `value: T`, `Field: T`, `in storage: Allocator`
and `using capability: C`. Authority and inferred types are unchanged.
Declaration visibility is module-
private by default, internal within a package, and export outside it; ordinary
fields/cases inherit their containing type. Let creates an
immutable binding; var permits reassignment; `change` means Change authority;
`take` means Take.

## Algebra and control

Structs, view structs, enums, flags enums, tagged unions, Option, and Result
are nominal values. Match owns exhaustive dispatch, is owns a refutable test,
and ordinary if/CFG dominance owns Boolean refinement after divergence. Match
and is share one pattern algebra; match arms may add an `if` condition.

Typed failure is a distinct control edge:

    func F(): T fails E       success T, failure E
    func F(): Result[T, E]    success Result data, no failure edge

Cancellation, panic, trap, process exit, and foreign unwind are separate.

## Ownership and cost

Buk uses Look, Change, and Take. Calls visibly spell Change and Take on ordinary arguments under the existing
Copy/fresh-value rules; method receivers carry their mode in the declaration
(`change self` or `take self`) and need no call-site marker. A named
non-Copy value passed to a Take parameter requires visible `take`; explicit capture
lists pin modes, and principal Take capture inference requires visible consuming
intent in the body ([callables](callables.md)). Local and aggregate storage
copies proven-Copy values and moves other
owned values under the [ownership rules](ownership.md), retiring the source;
borrowed ownership cannot move and MustDrop still requires explicit transfer.
Every fallible Take has a verified
Returned, Transferred, Discharged, Committed, or Reclaimed disposition on every failure
edge. MustDrop is a semantic ownership obligation, not a destructor or memory
reclamation. A resource must be transferred, returned, stored, explicitly
consumed, or bound with use.

Storage policy is explicit at ownership boundaries, lexical within them, and
captured by allocating owners. Compiler-owned StorageReclaim automatically
reclaims final backing and is distinct from MustDrop and meaningful fallible
finalization. New owned materialization selects `in:`. Existing owners/views
receive ordinary Change authority; `into:` applies when the API declares a
caller-owned storage destination. There is no global allocator.

Native fixed arrays use `[T; N]`, with exact compile-time length and inline
storage. `SmallList[T,N]` is inline bounded runtime-count storage with no spill;
`OwnedArray[T]` is separately allocated exact runtime-length ownership with no
growth; `List[T]` is the growable contiguous owner. These distinctions expose
real storage/lifetime/cost semantics rather than interchangeable collection
spellings. Fixed/bounded inline storage never acquires hidden System fallback or
hidden recursive resource destruction. See [arrays](arrays.md).

## Contracts

Body-bearing code normally omits inferred effects, allocation, backing,
execution, crossing, and ownership facts. It may publish a deliberate execution
ceiling while actual body execution remains inferred. Public borrowing reduces
to a finite boundary relation algebra; associated relation descriptors provide
generic lending without lifetime variables. Public truth is projected into .bki.
Bodyless, unsafe, foreign, trusted, and deliberate ceiling declarations use a
single trailing fact list.

Canonical owners are [syntax](syntax.md), [types](types.md),
[arrays](arrays.md), [failure](failure.md), [ownership](ownership.md),
[borrowing](borrowing.md), [memory](memory-allocation.md),
[async execution](async-execution.md), [concurrency](concurrency.md), and
[unsafe/FFI](unsafe-ffi.md).

[Iteration](iteration.md), [metaprogramming](metaprogramming.md), and
[derivation](derivation.md) own their single public surfaces. Const/meta/derive
work shares one typed evaluator; generated Buk follows every ordinary semantic
and tooling owner.

Callable invocation kind is visibly `func`, `func change`, or `func take`.
Static interface abstraction uses named generics, hidden static results spell
`opaque I`, and runtime dispatch spells `erased I`. Advanced HKT, meta,
generative domains, open sums, Shared/Weak, Smart FFI automation, concurrency
breadth, globalization, SIMD, and specialization remain designed but are staged
after their semantic dependencies; deferral does not delete them.
