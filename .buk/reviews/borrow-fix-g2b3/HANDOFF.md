# BORROW-FIX-G2B3 handoff (implementer -> lander)

Branch `slice/borrow-fix-g2b3`, base origin/main `dd7845e9`. Scratch: `F:\Buk-worktrees\borrow-fix-g2b3-scratch`
(base compiler copy: `base-bukc\bukc.exe`; probe runner `runp.ps1 -Dir <dir> -Tag <t>`).
Coordinator base snapshot: `F:\Buk-worktrees\coord-20261002\snap-dd7845e9\snapshot.json`.

## Findings (all rerun on dd7845e9 first; class there -> now)

| Item | On dd7845e9 | Now | Fix |
| --- | --- | --- | --- |
| backlog g2a `return arr[0].A` (array of view structs) | I MIR027 | ok 42 | `MirRelationInference` publicPath/namedPath stop at a fixed array (an array is one borrowed path); the inferred source was `param0.["A"]` on `[V; 2]`, which `validBoundaryPath` rejects |
| `g2a/generic-callable-get-span-valid` | I MIR062 (marked) | ok 42, mark removed | `MirFacts.callableCallRelationsFor` takes `isParameter`; the scheduler and BorrowModel pass the type parameters, so a template's call through `func(x: T)` has an undetermined reading, the template leaves its result undescribed and P3c completes it per application ([p0; p1]). Before, T read as holding no view, so the template stated [p1] and the "not read again" shortcut kept it |
| backlog g2a `return GetB(h).X` | F SEM351 | ok 42 | `BorrowForwarding.exactMaterialization` returnedDirectly: a field or case payload of the borrowed call result returned is a direct return (new helper `returnedProjection`); the export check still authenticates it against the result relation |
| FR-15 ra01 opaque view wrapper from a conformance member | F SEM356 | ok 42 | `BorrowClassifier.create` shape: an opaque type (`BorrowComposite(_, lendsWhenEmpty=true, ...)`) is one borrowed path; the slot's EL1 reading named `Result.Value`, inference names `Result` (publicPath cuts at owners). Public-semantics notice sent to main |
| FR-16 ra03 union with a two-field case coerced to a callable | F SEM359 | ok 42 | `boundaryType` (moved to module-level `boundaryTypeAt`) resolves `[case; field]` of a multi-field case, so the member gets its BackedBy fact and refines the completed callable reading (fact counts matched) |
| backlog g10 vF `var z = x; if c {} else { z = y; } return z` | F SEM202 | correct rejection, no change | the SEM202 is Main's own: `HeadM(h.Span)` lends a write token read through the immutable local `h` (shared downgrade). The case is `reject SEM202`; the `var h` twin is accepted |
| FR-03 / AX-C04 failure payload | F SEM351 | unchanged, known-failure marks | taken out of G2B3 by the coordinator (follow-up slice); see below |
| RR-15b, RR-15d | I MIR061 (marked in g2b2) | unchanged | not attempted (token budget); marks stay as they are |

## FR-03 experiment (for the follow-up slice)

With `authenticateFailure`'s parameter arm disabled (`retainsBacking` parameter disjunct), the 18 consumer
probes in `F:\Buk-worktrees\borrow-fix-g2b3-scratch\p-fr03b\` gave (run `run-fr03b-x1`): every valid probe accepted,
but 10 were wrong: `look-fail-arg-conflict`, `take-fail-arg-conflict`, `holder-field-fail-conflict`,
`product-fail-conflict`, `forwarded-fail-conflict` ran (write while the catch payload was held);
`catch-value-let-write-read`, `catch-value-assign-write-read`, `catch-value-product-write-read` ran with 7;
`local-fail-propagate-escape` (a local's view rethrown by `fail e`) was accepted; `catch-value-return-*` and
`local-fail-return-escape` hit MIR062 "relation contract was not produced". Cause: the caller issues no argument
loans into a `MirInvokeFailure` value (BorrowArguments only walks it for argument facts); the failure needs a
caller-side relation, the conservative reading of the failure type over the call's arguments, issued where call
results get theirs, and a failure-relation slot for `try`/`fail e` propagation. The callee arm must stay until then.

## New cases

- `tests/borrow-matrix/g2b3/` (29 files incl. 2 marked FR-03 cases); corpus mirrors in
  `tests/corpus/run/borrow-fix-g2b3/` (13) and `tests/corpus/fail/borrow-fix-g2b3/` (14).
- Every relaxed arm has invalid twins: write while held (SEM202), local escape (SEM351), nested call, case payload,
  let store of a projected field (stays SEM351, pre-existing inexact-materialization rule), scalar field (ok).

## Newly accepted programs (guardrail list)

1. `g2b3/return-array-element-view-field`, `return-struct-array-element-view-field`,
   `return-array-element-view-field-read-then-write` (were MIR027): the result borrows the whole array parameter.
2. `g2a/generic-callable-get-span-valid`, `g2b3/generic-callable-get-span-read-then-write` (were MIR062): the
   application's completed contract borrows x and f.
3. `g2b3/getter-result-field`, `getter-result-field-span-param` (were SEM351): a field of a borrowing call result
   returned directly; the return is authenticated against the inferred result relation.
4. `g2b3/fr15-ra01-opaque-slot-result`, `fr15-ra01-opaque-slot-read-then-write` (were SEM356).
5. `g2b3/fr16-ra03-union-payload-callable`, `fr16-ra03-union-callable-read-then-write` (were SEM359).
6. `g2b3/branch-reassign-moveonly-holder-var`: accepted on the base too.
Any other newly accepted program in the compare is unexplained: classify it (c) and look first at the opaque
shape change (EL1 readings of bodyless contracts and callable types returning opaques).

## What ran

- builds; the 29 g2b3 cases + g2a/generic-callable via `runp.ps1` (`run-all2`: ok 27, known-failure 2);
- `test -Filter "FullyQualifiedName~CorpusTests&FullyQualifiedName~borrow-fix-g2b3"` was queued at the gate and not
  waited for (coordinator order); the matrix runs of the same programs passed;

## Opaque one-path EL1 change: expected Std .bki effect

`BorrowClassifier.create` now gives an opaque type one borrowed path (writable if anything it holds can write).
Bodyless readings (interface slots, callable types, P3c completions, ceilings) of a result or parameter that is
an opaque holding a view name the opaque's root instead of its field paths (e.g. `Result.Value` becomes `Result`).
Inferred and stated relations already cut at opaque types (publicPath), so only EL1-completed facts change:
expect Std `.bki` relation sections to change only for bodyless or completed contracts whose result is an opaque
holding a view. Compare the Std `.bki` sections on the ladder if the corpus shows any projection difference.
- NOT run: whole corpus, smoke set, ArchitectureGate/FactProducerGate, store, snapshot/compare (lander ladder).

## Lander steps

1. `ladder.ps1 -Worktree F:\Buk-worktrees\borrow-fix-g2b3 -Scratch <scratch> -Baseline F:\Buk-worktrees\coord-20261002\snap-dd7845e9\snapshot.json`.
2. Watch FactProducerGate: new helpers `boundaryTypeAt` (MirRelationInference, no catch-all) and
   `returnedProjection` (BorrowForwarding, uses `.IsMirField`, no catch-all); inferFrom shrank.
3. Review round, squash with the commit format of the writer notes, update the G2b row of the execution status
   table and the FR-15/FR-16 group column ("fixed"; FR-03 stays open, moved to a follow-up).
