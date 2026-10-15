# GENERIC-SEND-BOUND-001: the `requires T: Send` bound for type parameters

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics, projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; GENERIC-COPY-BOUND-001 (landed; the builtin predicate in bound position); MODULES-NAMESPACE-001 (landed; M10 prelude resolution); OWNER-FACTS-001 (lane order: role crossing provable inside generic bodies) |
| Unblocks | generic helpers that spawn; the generic Std adapters and ChildSet of ASYNC-SCOPES-001 and ASYNC-WORKERS-001 (AT5, AT6) |
| Decisions | BF-G1C2 (owner ruling, 2026-10-03); GC4; M10; AT5; AT6; SB7 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A generic declaration can state that a type parameter must be Send with
`requires T: Send`, so a generic body can spawn work whose outcome types are
its own type parameters. BF-G1C2 rejects such a body today with SEM297,
because "a generic `E` cannot state Send". The owner accepted that rejection
and ruled that the bound is added after the fix round, "a compiler builtin
identity in bound position like GC4's `Copy`".

## Why now

The async design needs it:
- `Scope.SpawnRequired`, `ChildSet` and `Supervisor.StartRequired`
  (ASYNC-SCOPES-001), and `BlockingExecutor.RunRequired` (ASYNC-WORKERS-001),
  are ordinary generic Std code that spawns (AT5, AT6).
- Without the bound, each adapter would need a trusted role or an intrinsic,
  which the greenfield rules forbid.

The lost acceptance `g1b/generic-helper-n-parent-backed` is restored by this
slice.

## Decision (BF-G1C2 ruling, following GC4)

The design is decided; it is not a gate for the implementer.

1. **Representation.** `Send` in bound position is a compiler builtin identity,
   `buk.builtin/predicate/Send`, supplied by the prelude in bound position and
   authenticated like `Copy`.
   - It is not an interface and not a Kernel declaration. Nothing conforms to
     it or derives it, and an interface cannot require it.
   - A module's own `Send` declaration shadows the prelude name under M10.
   - Bounds combine with `+`, for example `requires T: Ord + Send`. The grammar
     is unchanged.
2. **Satisfaction** is the existing structural Send fact of
   [effects and capabilities](../../language/effects-capabilities.md), with
   explicit negative facts (NoSend, ThreadLocal) winning.
   - It is checked from the signature at every instantiation: at each call, at
     each literal of a generic type that declares the bound, and at each
     conformance selection.
   - An unsatisfied bound is SEM095 at the call, as for every other bound, and
     names the component that is not Send.
   - A generic caller that forwards an unbound parameter to a Send-bound callee
     is rejected at that call inside its own body.
   - There are no errors after monomorphization.
3. **In the body.** A type parameter with the bound is proven Send.
   - The BF-G1C2 spawn-site check (SEM297) accepts it.
   - That check stays the one owner of the outcome rule. A concrete non-Send
     outcome type, or an unbound type parameter, is still SEM297 at the spawn.
   - A bound stated on a generic struct or union holds inside that type's own
     methods, so `Scope[E] requires E: Send` lets Scope's methods spawn with E.
4. **Projection.**
   - The bound is an ordinary constraint row keyed by the builtin identity.
   - Bundle verification rejects a conformance, derive or capsule claim that
     targets the identity, and a forged row that attaches the bound to a
     non-Send argument.
   - A source-free consumer checks the bound from the signature without the
     body, and a capsule body is re-verified against it.

Rejected alternative: inferring a Send requirement from a generic body. As
GC4 found for Copy, that would make the body part of the public contract and
need errors after monomorphization.

## Scope

- Binding: resolve the prelude identity in bound position, prove the bound in
  the body, check satisfaction at instantiation, and feed the proven fact to
  the spawn-site check.
- Projection: constraint rows, bundle verification and capsule re-verification.
- Tests and Std (SB7): restore the g1b acceptance with `requires E: Send` in
  `tests/borrow-matrix/g1b/` and the matching corpus `run` case. Keep
  `tests/corpus/fail/borrow-fix-g1c2/generic-helper-n-parent-backed.buk` as the
  unbound negative.

## Out of scope

- `Share` and `Sync` bounds.
- Relaxing BF-G1C2 for children that run in one context.
- Callable capture crossing through a forwarded callable parameter. Async
  Sprint 1 probes it (ASYNC-PROTOCOL-001 M5) and names its owner if it is
  missing.

## Acceptance

1. A generic helper with `requires E: Send` spawns into `ThreadScope[E]` and
   into a Runtime `Scope[E]`. The restored g1b program compiles and runs.
2. Without the bound, the same helper is still SEM297 at the spawn.
3. A call that instantiates a Send-bound parameter with a non-Send type (a
   NoSend field, a ThreadLocal value, a `Shared[T]` whose T is not Send) is
   SEM095 at that call, naming the component. A generic caller forwarding an
   unbound parameter is rejected at its own call.
4. A generic struct with `requires T: Send` checks its literals, and its own
   methods can spawn with T.
5. Combined bounds (`requires T: Ord + Send`, `requires T: Copy + Send`) work.
6. A module that declares its own `Send` shadows the prelude name.
7. Projection:
   - a source-free consumer checks the bound without the body, with the same
     diagnostics;
   - forged rows, and conformance, derive or capsule claims on the identity,
     are rejected;
   - a capsule body is re-verified against the bound.
8. No diagnostic arises after monomorphization.

## Tests

- Corpus `run` cases: the restored g1b helper; a Send-bound struct whose
  methods spawn; combined bounds.
- Corpus `fail` cases: SEM297 without the bound; SEM095 for each non-Send
  argument kind; a forwarded unbound parameter; a conformance claim on the
  identity.
- Unit tests for projection round trip, forged rows and capsule
  re-verification.
- A source-free consumer case.

## Documents and ledgers to update

`language/generics-interfaces.md` (bounds), `language/effects-capabilities.md`
(the Send bound), `language/modules-packages.md` (prelude names in bound
position), the BF-G1C2 implementation note in the decision log, and the
language capability ledger.

## Flagship use

None directly; the async runtime is its first consumer.
