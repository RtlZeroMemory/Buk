# BORROW-PRECISION-001 member RELATIONS: completion matrix

Branch `slice/borrow-precision-relations-001`, base `ffe430cce` (BP-R94 fast track). Writer
RELATIONS-W1. Verdict moves are reported against `ffe430cce` (BP-R38). Status: `open`,
`done`, `deferred` (with REPAIR/NEW verdict), `struck`.

## T4.1 BA11: Take inputs of bodyless slots read as transfer sources (C17)

| Item | Acceptance line | Test / evidence | Status |
| --- | --- | --- | --- |
| T4.1-a | slot completion admits the transfer reading for Take inputs under the three guards | code + corpus | open |
| T4.1-b | `fail/from-union-borrowed-case` becomes a run case (native 42, oracle 42) | corpus run | open |
| T4.1-c | the two `g10r-` neighbours flip SEM356 -> SEM202 at the caller write (census rows: three candidates) | corpus fail | open |
| T4.1-d | `From[Wrap]` returning a view of the input's own storage stays SEM351 | corpus fail | open |
| T4.1-e | guard 1: a non-carrying Take type gains no transfer | corpus fail | open |
| T4.1-f | guard 3: writable path with >= 2 exclusive-capable sources (transfer + lending, two writable transfers) keeps no reading | corpus fail pair | open |
| T4.1-g | lone writable transfer positive | corpus run | open |
| T4.1-h | `take self` receiver form | corpus run/fail | open |
| T4.1-i | source-free consumers agree | BorrowRelationNativeTests `.bki`-only | open |
| T4.1-j | forged descriptor claiming a transfer for a Look input is refused | hostile descriptor test | open |
| T4.1-k | `language/borrowing.md` EL1 text gains the transfer source; BA11 row implemented | docs | open |

## REPLACE-RESULT-BACKING-001 (FN2, `prior_backed_by`)

| Item | Acceptance line | Test / evidence | Status |
| --- | --- | --- | --- |
| FN2-a | atom `PriorBackedBy(result, <Change input>)` in the relation model; source spelling `prior_backed_by` | code | open |
| FN2-b | body inference only for the moved-out payload of `MirViewReplace`, with proven entry-referent lineage and no store, Replace or write-through before it | code + F# tests | open |
| FN2-c | caller applies only the prior payload's loans, no loan of the token place | code | open |
| FN2-d | `fail/borrow-precision/exchange-old-payload-backing` back to run, exit 42 | corpus run | open |
| FN2-e | native test mutateOld=false accepted, native 42; mutateOld=true stays SEM202 | BorrowRelationNativeTests | open |
| FN2-f | unsafe twins stay SEM202: exchange-call-source-write, retention-call-source-write, retention-call-holder-write, set-holder-source-write | corpus fail | open |
| FN2-g | `slot.Replace(x); return slot.Get();` keeps borrowing the token | corpus fail | open |
| FN2-h | rebind-then-Replace (direct, alias, call-mediated), double-Replace and unknown-lineage joins refuse the atom; unchanged-token positive | corpus + F# | open |
| FN2-i | never EL1-default-read; refines only an identical atom | F# raw descriptor tests | open |
| FN2-j | new `.bki` atom kind, cohort advance, forged-input verification | projection + hostile tests | open |
| FN2-k | source-free exchange cells agree; writing the returned payload's source while live stays SEM202 | BorrowRelationNativeTests | open |
| FN2-l | `status/compiler-primitives.json`, `language/borrowing.md`, `compiler/borrow-solver.md`, `lang.borrow-core` | docs/ledgers | open |

## RELATION-ANY-SOURCE-002 remainder

| Item | Acceptance line | Test / evidence | Status |
| --- | --- | --- | --- |
| RA-1 (FR-15) | EL1 reading of represented opaque results: one borrowed path at the root; inline opaque keeps fields; cells over Span, struct, view struct, nested, inline; slot and callable; run and conflict; source-free | corpus + native | open |
| RA-2 (IE-20, MIR006) | RE5 coercion in a generic body (ra02b) gives a located diagnostic, never MIR006; one owner for the MIR006 rule (BP-R93) | corpus fail | open |
| RA-3 | one RE5 validator (slot `statedFactValid` vs `BodylessReading.sharedOnWritable`); SEM359 names the callable type | code + corpus | open |
| RA-4 (FR-16) | multi-field union payload through a callable type (ra03) accepted, 42 | corpus run + twin | open |
| RA-5 | forged any-source set test asserts the refusing check per forgery | F# test | open |
| RA-6 (DQ-11) | closure capture of a Look write token returning a SplitAtMut half: located, fail cell | corpus fail | open |
| RA-7 (CS-13) | one return walker and one mismatch channel: confirm no HIR copy remains | inspection | open |
| RA-8 (CS-12) | one `sourceLends` predicate derived from the classifier; message fits `change` sources | code + corpus | open |
| RA-9 (ra06) | overlapping sources normalize to one identity or are rejected; corpus cell and projection identity test | corpus + F# | open |
| RA-10 | panic edge of an any-source result: run and fail cell; source-free negatives for callable-type, generic-bound and shared-list routes | corpus + native | open |

## Census rows

| Row | Status |
| --- | --- |
| precision/tests/corpus/fail/from-union-borrowed-case.buk | open |
| precision/BA11-unnamed-neighbor/g10r-* (three) | open |
| precision/tests/corpus/fail/borrow-precision/exchange-old-payload-backing.buk | open |
| precision/REPLACE-native-mutateOld-false | open |
| precision/.../ra01-opaque-slot-result.buk | open |
| precision/.../ra03-union-payload-callable.buk | open |
| internal/RELATION-ANY-SOURCE-002 (MIR006) | open |
| backlog FR-15, FR-16, IE-20, CS-12, DQ-11; plan-disposition BA11, RELATION-ANY-SOURCE-002, REPLACE; ra06 | open |

## Evidence (READY)

Focused selections in Production and `BUK_VERIFY=shadow-assert`; borrow corpus (heavy); matrix
sample (heavy) with BP-R38 moves; native and `BUK_RUNTIME_ORACLE=poison-quarantine-v1` runs of
every flip; `Slice=architecture`; `check`. TRX paths counted here.
