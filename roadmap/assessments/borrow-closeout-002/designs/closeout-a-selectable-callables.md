# CLOSEOUT-A: field-carried Selectable callables (BP-R173, BP-R177; TV-14 precision, C20 MIR051)

## Problem
`MirAsync.prepareSpecialization.exactCallableExecutions` refines a Selectable callable *type* to one
execution when every slot that observes a value of that type is closed and all agree. A value read out
of an aggregate (`let work = holder.Work`: `MirField`) is not a producer the walk understands, so its slot
is marked open, the type stays Selectable and CodegenReady raises the MIR051 invariant (C20 fixture,
c20s with a Direct producer, c20r with Run called).

## Mechanism (owner: MirAsync.prepareSpecialization)
1. A read out of an aggregate place (`MirField`, `MirCasePayload`, a read through a view, a fixed-array
   element) produces no new callable: the value was stored by some construction or store, and every such
   value of the type is itself an occurrence the walk observes (the refinement is per type, whole
   program, after instantiation). Such a read marks its slot *aggregate-only* instead of open.
2. It stays sound only if no value of the type can enter the program inside an aggregate from outside.
   The type is *aggregate-external* when an import's parameter or result type, an interface method's
   types, or a boundary function's parameter type strictly contains it (struct and case fields, tuples,
   Box/List/OwnedArray/SmallList/Span/View/Shared/Weak/Atomic/opaque payloads, fixed arrays), or when a
   raw or C function pointer type contains it. Then an aggregate read stays open, as today.
3. Resolution per type: aggregate-only slots without observations are skipped; every other slot needs
   exactly one agreed non-Selectable execution, as today. A type with no open slot and no producer at
   all (no observation anywhere: dead code such as the C20 fixture's uncalled Run) has no value at run
   time; it refines to Direct (vacuous, sound: no invocation can execute).
4. Anything still Selectable at an invocation after refinement is genuinely runtime-erased Selectable
   dispatch (language/async-execution.md: rejected). It becomes a located rejection with a new SEM id
   instead of the MIR051 invariant (step (b), BP-R177), carried on the specialization's located
   conflicts.

## P3-2 (generic closure, template Selectable, Direct instance): keep SEM229
Generic bodies are checked at template level (BA12, GC4: the template rule already checked an
instance). A closure coerced to a Direct callable type must be Direct for every admissible `S`; `s.Get()`
through a `suspends` interface method is Selectable at template level, so a consumer could instantiate a
Selectable `Get` and the published Direct contract would be false after the fact. "A Direct
specialization erases await" is about code generation of a Direct instance, not about admitting a
template whose contract depends on the instance. The author's tool is to declare `Get` Direct in the
interface (or the closure type `suspends`). Recorded as the argument; no verdict move.

## c20p
`Run(take Answer)` (CMP001 KeyNotFound 'Answer'): fixed at the binder's take-argument owner, a located diagnostic
or the ordinary function-value coercion, whichever the contract admits.

## Evidence
c20, c20s, c20r run natively and in an oracle build; BorrowBaselineProductionTests' MIR051 pin flips to the
run; twins: a Holder entering through an exported function (library shape) stays rejected (located), two
producers of different executions stay rejected (located); TV-14 corpus; full matrix snapshot.
