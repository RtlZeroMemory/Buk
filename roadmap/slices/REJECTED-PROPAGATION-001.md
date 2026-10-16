# REJECTED-PROPAGATION-001: `try` propagates an obligation-free `Rejected` as its error

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (failure semantics; binder, HIR, MIR and projection owners) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; E2 [SYNTAX-ERGO-001](SYNTAX-ERGO-001.md) (`try` markers); failure sets from [ERROR-COMPOSE-001](ERROR-COMPOSE-001.md) (landed, PR70); follows [ALLOC-PROTOCOL-001](ALLOC-PROTOCOL-001.md) and [OWNER-FACTS-001](OWNER-FACTS-001.md) in writer B's order (plan §4 schedule). Borrow outcomes: the total disposition join for fallible Take (BORROW-CORE-001), which replaces the base this design read (`BoundListAdd … marks Returned`); FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` disposition (BORROW-PRECISION-001) for the shapes it re-admits. It takes from BORROW-QUALIFY-001's assessment whether the fallible-Take disposition is qualified; if it is not, this slice builds it under its own Tier-C gate (plan §4). |
| Unblocks | STD-MEMORY-001 M4, then every later fallible insertion (List, SmallList, Pool, HashMap, Deque, PriorityQueue) |
| Decisions | SR31 (with SR27's insertion APIs); IT1–IT4; D1, D12; BF-G3; GC4, BF-G5C; BA4; SB7; SB8; P3 |
| Profile | advanced-concurrency (SR3) |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

A fallible insertion that hands back an owner without obligations propagates
its error with `try`, with no catch:

```buk
func Pair(first: StringView, second: StringView, in storage: Allocator): List[String] fails AllocError
{
    var owned = List[String].Create();
    let one = try first.ToOwned();
    try owned.Add(take one);
    let two = try second.ToOwned();
    try owned.Add(take two);
    return take owned;
}
```

`owned.Add` fails `Rejected[String, AllocError]`. On that edge StorageReclaim
reclaims the rejected `String`, and `AllocError` propagates. Today each `Add`
needs `catch { rejected => fail rejected.Error, }`, a forwarding catch that also
drops `rejected.Value`. Code standard 3.1 forbids that catch. A rejected owner
that carries an obligation is still handled explicitly.

## Why now

- Plan §4 attaches this slice to STD-MEMORY-001 M4. From there on, each
  container family written in Buk has insertions that fail `Rejected[T, E]`
  (SR27, and the Std profile rule "a taken owner is returned on failure"), and
  Std's own code inserts into them.
- `language/failure.md` and IT2 admit identity, `Never` and exactly one eligible
  direct `From`. No `From[Rejected[T, E]]` exists, and none can be declared for
  every `E` (design gate 1).
- Std works around the gap. `lib/` has no `.Add(` call, and
  `ByteBuilder.AppendByte` (`lib/Std.Memory/src/text.buk`) writes `Reserve(1)`
  then `AddReserved(byte)` on every call. The Std rewrite source profile rules
  that out: "Never call `Reserve(1)` in a loop; fallible insertion propagates
  with `try`."

## Design gate

The owner ratifies questions 1–3 and the amendment texts. Item 4 is decided.

**1. Mechanism.**

| Option | Verdict |
| --- | --- |
| (a) Kernel blanket `conform[T, E] E to From[Rejected[T, E]]` | Not admissible. Its head is the bare parameter `E`. `language/generics-interfaces.md`: "Conditional conformances require a concrete generic/constructor head" and "Blanket bare-parameter heads remain absent". It would also overlap every user conformance to `From[Rejected[…]]`. |
| (b) One conformance per error domain, such as `conform[T] AllocError to From[Rejected[T, AllocError]]` | Legal (concrete head), but every domain needs its own, an associated error such as `W.Error` cannot have one, and IT2 still refuses to inject a `From` result into a set. |
| (c) **Recommended:** a `failure.md` rule keyed on the authenticated `Rejected` identity | One compiler-defined structural step. Nothing is declared or searched. BF-G3's predicate supplies the obligation condition. |

**2. What may follow the unwrap.** The unwrap moves out `Error`; then:
- **(A)** `E` continues only by identity or by injection into a set containing
  `E`. This is SR31's minimal reading. A caller whose failure is a nominal
  wrapper with `From[E]` still needs a catch.
- **(B) Recommended:** `E` continues by its ordinary single step: identity,
  `Never`, injection, or exactly one eligible direct `From[E]`. An
  obligation-free `Rejected[T, E]` then propagates exactly where `E` would.
  The unwrap converts no failure domain, so "no chains" still bounds
  user-declared conversions to one. bsum's `Summarize` (`fails BsumError`,
  which has `From[AllocError]`) needs (B) to write `try rows.Add(…)`.

**3. The enclosing function's own Take parameters.**
- **Recommended:** unchanged. A fallible function still needs a Returned,
  Transferred, Discharged or Committed disposition for each non-Copy Take
  parameter on every failure edge (`language/ownership.md`; GC4, BF-G5C).
  The unwrap is never that disposition. `Push` below stays SEM174; to
  return the owner it declares `fails Rejected[String, AllocError]`.
- Alternative: extend FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` disposition
  (BORROW-PRECISION-001) to the unwrap's reclaim, so an obligation-free owner
  reclaimed by the unwrap counts as disposed. It is not part of SR31; the
  default stays SEM174.

```buk
func Push(change names: List[String], take name: String) fails AllocError
{
    try names.Add(take name);   // SEM174: 'name' has no disposition on this edge
}
```

**4. Decided.**
- **Where the rule applies.** Wherever the conversion law applies: call
  propagation, `fail value`, and `try` re-entry of a `Result[_, Rejected[T, E]]`
  value.
- **Precedence.** Identity, and injection of `Rejected[T, E]` itself, win over
  the unwrap. A function that fails `Rejected[T, E]` returns the owner.
- **One unwrap per edge.** `Rejected[A, Rejected[B, E]]` does not reach `E`.
- **Where the reclaim runs.** At the conversion point on the failure edge,
  where a `From` conversion runs today, before the frame's `use` and `defer`
  cleanups. StorageReclaim is Direct, infallible, noalloc, panic-free and
  trap-free, so the order is visible only to allocator accounting.
- **Native failure is still observable.** `catch` observes the native
  `Rejected[T, E]` before ambient conversion and can recover the value.
  `attempt` materializes it unchanged. Private bare `fails` (IT4) infers the
  native type, because identity applies.
- **Obligation-free** is BF-G3's one predicate (`OwnershipObligations`): no
  MustDrop root and no member that carries one. Until STD-MEMORY-001 M7 a
  Shared or Weak claim counts as one; from M7 on, Shared and Weak carry an
  obligation exactly when their payload does (SR18), so `Shared[String]`
  unwraps and `Shared[File]` does not. An
  unbounded type parameter is obligation-free. `requires T: MustDrop` is not.
  Unknown is never obligation-free (BA4). `E`'s own obligations move with `E`.

**Amendment texts** (recommended form (B); (A) drops the `From` clause):

- `language/failure.md`, after the paragraph on identity and the one direct
  `From`:
  > A failure of the authenticated `Rejected[T, E]` whose `T` carries no
  > cleanup obligation also propagates by the Rejected unwrap. The unwrap moves
  > out `Error`, and StorageReclaim reclaims `Value` on that edge before the
  > frame's cleanups run. `E` then propagates by identity, `Never`, injection
  > into a set containing `E`, or exactly one eligible direct `From[E]`. The
  > unwrap is compiler-defined and declares nothing. It has StorageReclaim's
  > facts and no capability effect, so the edge keeps its eligibility. One
  > unwrap applies per edge. Identity, and injection of `Rejected[T, E]` itself,
  > take precedence. `catch` and `attempt` still see the native value. A
  > rejected value whose `T` carries an obligation never unwraps: handle it, or
  > propagate it by identity.

  The sentence "Moving an error … does not … discharge them implicitly" gains:
  "The Rejected unwrap reclaims only an obligation-free value; it discharges
  nothing."
- **IT2** (decision log, amendment row):
  > `E` propagates into any set containing `E` (injection). An obligation-free
  > `Rejected[T, E]` first unwraps to `E` (`language/failure.md`); `E` then
  > follows this rule. A set converts into a nominal target only if every
  > member converts by identity, `Never`, exactly one eligible direct `From`,
  > or the unwrap followed by one of these. A set converts into another set
  > only if every member is in it, or unwraps to a member of it. One unwrap per
  > edge, no chains of user-declared conversions, and no `Into` search.
- `language/generics-interfaces.md`: "`From[Source]` … is the sole implicit
  typed-failure conversion edge" becomes "the sole user-declared implicit
  typed-failure conversion edge; `failure.md`'s Rejected unwrap is the one
  compiler-defined structural step".

## Scope

1. **Selection (binder).**
   - Owners: `MemberBinding.resolveFailureConversion` and
     `DeclarationCompletion.resolveFailureConversion`, reached from
     `FailureBinding.prepareCallFailure` (`CallFailureConversion`), the `fail`
     site in `BodyBinding`, and the `try` re-entry of Result data.
   - The source must be an application of `AuthenticatedTypeIdentity.RejectedType`
     (`Builtins.fs`), matched by identity, never by shape or spelling. A
     user-declared struct with `Value` and `Error` fields never unwraps.
     Matching by identity needs no `semanticDecisionAdmissions` row.
   - Extend `BoundFailureConversion` (`SemanticModel.fs`, today
     `BoundFailureIdentity | BoundFailureFrom`, plus ERROR-COMPOSE-001's
     injection) with one case. It records the payload type and the step that
     follows: identity, injection or one `From`.
   - Identity and native injection are tried first.
2. **HIR.**
   - `HirModel` gains the matching `HirFailure*` case, and `HirLowering` maps it.
   - `HirExpressionVerification` checks the case: an authenticated source, an
     obligation-free payload under the function's bounds, and a valid following
     step.
   - `HirFacts` gives it no call, no allocation, no Panic and no Trap edge.
3. **MIR.**
   - `MirLowering.lowerFailureConversionWithRetirement` lowers the unwrap. It
     moves the `Error` field out of the failed value and retires the `Value`
     field through the existing StorageReclaim retirement. Both happen in the
     failure block, before the conversion that follows and before cleanup.
   - MIR flow and ownership verification admit the partial move and the
     reclaim. They reject a forged unwrap whose payload carries an obligation.
4. **Dispositions.** `FunctionSummaries` (Take-failure disposition analysis)
   must not count a payload that reaches an unwrapped failure as Returned.
   Today `BoundListAdd(…, BoundPropagate _)` marks the added value Returned, and
   call dependencies inherit the callee's Returned row; both become conditional
   on a non-unwrap conversion. A Take parameter reclaimed by an unwrap therefore
   has no disposition, and SEM174 fires (gate 3).
5. **Projection.**
   - `ProjectionGenericBody` encodes the new conversion node next to
     `failure.identity`. `ProjectionRehydration` and `ImportedGenericHir`
     decode and canonicalize it.
   - Rehydration re-verifies the node with the HIR rules. It rejects a forged
     node (an obligation-carrying payload, or a source that is not the
     authenticated identity) with a BKI code, and never re-selects a conversion.
   - Exported non-generic bodies still project no selected edge.
6. **Explanation.** `SemanticExplanations` records the call as propagated, with
   the conversion "Rejected unwrap" and the step that follows. The facts JSON
   carries the same record, for source and for source-free capsule
   instantiations.
7. **Diagnostics** (codes registered in `compiler/diagnostics.md`):
   - **New binder code: obligation-carrying payload.** Reported at the
     propagating `try`, call or `fail`. Message: "failure 'Rejected[Lease,
     AllocError]' does not propagate as 'AllocError': the rejected value 'Lease'
     carries a cleanup obligation". A note names the obligation path ("'Lease'
     is MustDrop", "field 'Item' of 'Holder[File]' is MustDrop", "'T' is
     bounded by MustDrop", or "cannot be proven free of obligations"). Two more
     notes: "handle the rejected value with catch" and "or return it: declare
     fails Rejected[Lease, AllocError]". There is no fix-it, because both
     choices change intent.
   - **Target does not admit `E`.** SEM137, or IT2's missing-member diagnostic
     naming `E`, with the note "'Rejected[T, E]' propagates as 'E' after its
     value is reclaimed".
   - **Second unwrap needed.** SEM137 with the note "only one rejected value is
     reclaimed per propagation".
   - **SEM174.** When the parameter reaches an unwrapped failure, SEM174 gains
     the note "'name' would be reclaimed here; declare fails Rejected[T, E] to
     return it".
   - **Canonical-fix warning (SB7).** It fires on a catch whose only arm is
     `fail <binding>.Error` (or destructures `Rejected` and fails with the bound
     error) over an obligation-free `Rejected[T, E]`, when the unwrap selects
     the same conversion. The machine-applicable fix removes the catch and
     covers the call with `try`. Both forms reclaim `Value` before the frame's
     cleanups, so the fix is equivalent. It does not fire when the payload
     carries an obligation or when the arm does anything else.
8. **Std use and flagship use** below, applied with `bukc fix` (STD-LINT-001),
   or by applying the reported fixes if that has not landed.

## Out of scope

- Which insertion APIs return `Rejected` and with which errors (SR27; the
  owning sprints).
- Unwrapping an obligation-carrying payload, or discharging one through a
  captured policy during propagation.
- `From` followed by injection for an ordinary `E` (IT2 unchanged there), and
  any second unwrap.
- Extending FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` disposition to the
  unwrap's reclaim (gate 3's alternative); the default stays SEM174.
- Implicit conversion of `Rejected` inside `Result` or other data; only failure
  edges convert.

## Acceptance

1. A local owner: take a variant of `Pair` (Goal) whose `String` comes from
   the working storage and whose `List` comes from an always-failing
   `AllocatorProvider` conformance written in the test. Its first
   `try owned.Add(take one);` fails with `AllocError`. The program ends with
   balanced storage under the leak oracle current at landing (today the
   startup storage-balance check; later SR12's leak-check build), so the
   rejected `String` was reclaimed exactly once.
2. A user function failing `Rejected[String, StoreError]` propagates into
   `fails StoreError` and into `fails ParseError | StoreError` (injection).
   `fail rejected` and `try stored` (with `stored: Result[Unit,
   Rejected[String, StoreError]]`) unwrap the same way.
3. Under (B), the same call propagates into a nominal `LoadError` that
   conforms to `From[StoreError]`. Under (A), it is SEM137 with the unwrap note.
4. Native failure stays observable:
   - `catch` sees `Rejected[String, StoreError]` and can recover `Value`;
   - `attempt` yields `Result[Unit, Rejected[String, StoreError]]`;
   - a function failing `Rejected[String, StoreError]` returns the owner
     (identity), and its caller recovers it;
   - a set target containing `Rejected[String, StoreError]` injects it
     unchanged.
5. An obligation-carrying payload is the new diagnostic, naming the obligation
   path, for each of: a `@must_drop` struct; `Shared[T]`; a struct with a
   MustDrop field; a `requires T: MustDrop` parameter in a generic body; a
   payload whose obligation cannot be proven absent.
6. In a generic body, an unbounded `T` unwraps at the template. Instantiating
   that template with a MustDrop argument is SEM095 at the call (BF-G3). No
   diagnostic arises after monomorphization.
7. `Rejected[A, Rejected[B, E]]` into `E` is SEM137 with the one-unwrap note. A
   target that admits neither the Rejected type nor `E` gets the target
   diagnostic with the unwrap note.
8. A user-declared `struct Rejected[T, E] { Value: T; Error: E; }` never
   unwraps (SEM137).
9. Dispositions:
   - `Push` (gate 3) is SEM174 naming `name`, with the note;
   - the version declaring `fails Rejected[String, AllocError]` publishes
     Returned for `name`;
   - a function that passes its Take parameter to a callee and unwraps the
     callee's `Rejected` failure never publishes Returned for that parameter.
10. The unwrap adds no call, allocation, Panic or Trap. A function's effect
    facts (noalloc, no_panic, no_trap) are the same with the forwarding catch
    and with the unwrapping `try` that replaces it (facts output).
11. `try` inside a closure body unwraps toward the closure's own failure
    contract.
12. Source-free:
    - a consumer that sees the callee only through `.bki` gets the same
      results and diagnostics;
    - a generic capsule whose body unwraps instantiates and runs in a
      consumer;
    - a forged capsule node (an obligation-carrying payload, or a lookalike
      source) is rejected with a BKI code.
13. Explanation and facts output record "Rejected unwrap" and the following
    step, at the source site and for a source-free capsule instantiation.
14. The canonical-fix warning fires on the forwarding catch. After the fix the
    program has the same exit code and storage balance. The warning is absent
    when the payload carries an obligation or the arm does more than forward.
15. After the Std and flagship changes, `lib/` and `dogfood/` have zero
    canonical-fix findings (the SB7 idiom gate).

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR (run) | Acceptance 1: local insertion under a failing provider, storage balanced | both |
| T2 | COR (run) | Acceptance 2–4: user `Rejected` into a nominal target, a set, `fail`, `try` re-entry, (B) `From`, catch recovery, attempt, identity, native injection | both |
| T3 | COR (fail) | Acceptance 5: each obligation-carrying payload kind, with the exact code and obligation note | both |
| T4 | COR (run, fail) | Acceptance 6: unbounded generic unwrap; SEM095 at a MustDrop instantiation | both |
| T5 | COR (fail) | Acceptance 7–8: nested `Rejected`, missing target member, lookalike | both |
| T6 | COR (fail, run) | Acceptance 9: SEM174 for `Push` with its note; the identity form returns the owner | both |
| T7 | COR (run) | Acceptance 11 and IT4: closure contract; bare `fails` infers the native type | both |
| T8 | UNIT (F#) | MIR order (Error moved, Value reclaimed in the failure block before cleanup); HIR and MIR verifiers reject forged unwraps | both |
| T9 | UNIT (F#) | Acceptance 9–10 and 13: published dispositions, effect facts, explanation records | both |
| T10 | SF (F#) | Acceptance 12: `.bki`-only consumer parity, downstream capsule instantiation, hostile capsule nodes | both |
| T11 | UNIT (F#) | Acceptance 14: canonical-fix trigger, application and non-trigger neighbors | both |
| T12 | LINT | Acceptance 15: idiom gate over `lib/` and `dogfood/` | both |

Each new F# test file gets its `development/test-affinity.json` rule. The
failing provider is a stateless `AllocatorProvider` conformance in the test
package (ALLOC-PROTOCOL-001 lands earlier in writer B's order).

## Std use

- `lib/Std.Memory/src/text.buk`, `ByteBuilder.AppendByte`: `Reserve(1)` and
  `AddReserved(byte)` become `try self.Value.Add(byte);`.
- No other `lib/` site forwards a rejected owner:
  - `lib/` has no `.Add(` call;
  - `StringMap.Add` re-wraps the entry into its own `Rejected` domain, and
    STD-COLLECTIONS-001 deletes `StringMap`;
  - Kernel's `CollectIntoList` holds MustDrop-bounded items, so its explicit
    handling stays (STD-COLLECT-001 owns it).

## Adoption list

Empty. A Std stand-in written before this slice lands, such as `Reserve(1)`
followed by `AddReserved`, or a forwarding catch over an obligation-free
`Rejected`, is added here by its writer, and this slice migrates it.

## Documents and ledgers to update

- `language/failure.md`: the rule (amendment text above).
- `language/generics-interfaces.md`: the `From` sentence.
- `language/ownership.md`: the sentence "Inserting values into fallible
  containers returns the rejected value…" gains "a caller that propagates an
  obligation-free rejected value with `try` lets StorageReclaim reclaim it
  (`failure.md`)", and the disposition paragraph gains gate 3's ruling.
- `development/decision-log.md`: the IT2 amendment (owner-ratified) and SR31's
  implementation note.
- `development/buk-code-standards.md` §3.1: `try values.Add(take item);` as the
  preferred form.
- `std/collections.md`: "it must not discard Rejected payloads to pretend every
  target fails AllocError" is limited to obligation-carrying payloads.
- `std/foundation-api.md`: the Rejected product paragraph gains propagation.
- `compiler/diagnostics.md`: the new code, the notes and the canonical fix.
- `compiler/services-tooling.md`: failure-site records list the Rejected unwrap.
- `compiler/projection-interface.md`: the capsule conversion node.
- `status/language-capabilities.json`: new evidence IDs on `lang.typed-failure`
  and `lang.fallible-take-disposition`. Their state stays validated.

## Flagship use

- bsum's `SummarizeStandardInputRow` writes `rows.AddReserved(…)` and relies on
  the reservation its caller made. It becomes `try rows.Add(…)`, and the
  function fails `ConsoleError | AllocError`. `Summarize` converts that set
  member by member through `BsumError`'s two `From` conformances (IT2).
- Under (B), `Summarize`'s own `rows.AddReserved(…)` also becomes
  `try rows.Add(…)`. `List[FileRow].Create(arguments.Count())` stays as a
  capacity hint.
