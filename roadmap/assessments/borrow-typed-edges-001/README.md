# BORROW-TYPED-EDGES-001 evidence

Implemented in this PR. Supported callable refinements now survive match,
catch and bounded-interface handoffs without rewriting producer signatures.
Authenticated Never match arms contribute no payload. Scope binds actual child
failure separately from its declared error contract; MapError removes impossible
conversion chains while preserving reachable edge provenance and item cleanup.
One complete callable predicate checks binder/HIR/MIR admission, including
effect ceilings and bidirectional Change write-back. LLVM rebuilding requires
callable semantic types. No production Std, primitive or allowance is added.

## Candidate and evidence identity

Base commit: `14654d0b5e67caa56f877444ff30302c48983989`.
Fresh base compiler: `673f4aa88a560ec458defd812fc3f74dda81af2df4d971d2e297a768bfd78e10`.
Final candidate compiler: `7f57106bf2d66de505750e43f8d08f97511d3942364746fe039b5afaf037e507`.
The snapshots were executed before the PR commit: their commit field names the
base and explicitly records uncommitted source changes. Final commit/tree
identity is recorded by the harness after documentary finalization and in the PR.

The fresh base has 3,077 cases. `baseline-combined` is an explicit view of that
run plus ten exact-input matrix supplements, totaling 3,087; it is not a new run.
#49's different compiler digest remains prior evidence only. All full changed
records, compiler identities and raw-artifact SHA-256 values are preserved in
[evidence.json](evidence.json). Raw files remain under this worktree's
`.buk/reviews/borrow-typed-edges-001/`; they are not an S3 receipt.

## Executed checks

| Check | Actual result |
| --- | --- |
| Fresh base and candidate Release builds | zero warnings/errors |
| Focused new corpus/native/verifier tests | 156/156 passed, zero skipped |
| Formatted review candidate native/MIR/fact-producer tests | 229/229 passed, zero skipped |
| Stricter Scope Completed/Failed oracle recheck | 2/2 passed, zero skipped |
| One final combined corpus/smoke/architecture/changed-owner batch | 5,899/5,900 passed; one obsolete SEM064 expectation; zero skipped |
| Header-only expectation replacement | 1/1 passed; separate SEM130 catch rejection retained |
| Matrix store | 2,903: 2,806 ok, 54 unsupported, 43 known failures; every error/stale class zero |
| Exact full-record comparison | 3,087 cases: 14 intended changes, 3,073 identical; no missing IDs or lost acceptance |
| Exact native-counter input supplements | all nine execute 42; eight new acceptances and one unchanged real-failure control |
| Truth / format / architecture / locks / scalars / diff | passed; architecture self-test 46 rejection cases; ten tracked locks current |

The original broad run has a retained failed TRX and no passing harness receipt.
The focused replacement corrects only the intentional Never-match expectation;
all program text and line positions are unchanged. It does not invent a green
5,900-test rerun or extend Never catch semantics.

Commands use `pwsh ./tools/buk.ps1`: `build`, `test -Filter <filter> -Output <receipt>`,
`truth`, `format -Check`, `locks`, `scalars`, and `profile-step` for architecture
(`semantic-generics-interfaces`) and diff (`foundation`). The exact final test
filter is [final-filter.txt](final-filter.txt); it includes the named changed-owner
classes and #48/#49 ownership/loan controls once. `tools/borrow-matrix.ps1` ran
store, snapshots and compare with exact saved inputs/compiler identity. Compare
exit 1 denotes the fourteen inspected differences. An initial architecture step
used an unsupported foundation profile; it executed no gate and is superseded
by the passing supported-profile receipt. No full suite/generated triples ran.

## Every changed matrix verdict

| Matrix input | Base diagnostic | Candidate |
| --- | --- | --- |
| `g1c2/catch-result-coerced.buk` | MIR013 | accept, exit 42 |
| `g1c2/iface-bounded-result-coerced.buk` | HIR024 | accept, exit 42 |
| `g1c2/match-arm-call-coerced.buk` | HIR017 | accept, exit 42 |
| `g1c2/match-arm-local-coerced.buk` | HIR017 | accept, exit 42 |
| `g1c2/runtime-scope-struct-failure.buk` | HIR058 | accept, exit 42 |
| `g3c/maperror-handles.buk` | MIR034 | accept, exit 42 |
| `typed-edges/borrowed-never.buk` | SEM064 | accept, exit 42 |
| `typed-edges/catch-branches.buk` | MIR013 | accept, exit 42 |
| `typed-edges/never-first.buk` | SEM064 | accept, exit 42 |
| `typed-edges/never-last.buk` | SEM064 | accept, exit 42 |
| `typed-edges/published-missing-bound` | HIR017 | reject SEM095 |
| `typed-edges/published-selection` | HIR017 | accept, exit 42 |
| `typed-edges/select-local.buk` | HIR017 | accept, exit 42 |
| `typed-edges/select-produced.buk` | HIR017 | accept, exit 42 |

All thirteen acceptances are individually justified by the
[semantic reviewer](review-semantics.md). The missing-bound consumer reaches its
required SEM095 after the now-valid library compiles. Direct trap, producing-arm
mismatch and all other records retain their exact outcomes.

The eight newly accepted exact native inputs are `typed-callable-local`,
`typed-callable-produced`, `typed-callable-bounded`, `typed-callable-catch`,
`typed-maperror-False-False`, `typed-maperror-False-True`, `typed-scope-False`
and `typed-scope-True`. Native callback/producer counters distinguish both
11/31 selections and real recovery error 7. MapError records each created/closed
item once, zero Never conversions, one real conversion (17 to 22), and no empty
phantom item. Scope requires Started then the parameter's exact Completed(42)
or Failed(Local{Code:23}) tag, body once and child cleanup once. The ninth
`typed-maperror-True-False` input stays accepted on both compilers. Each new
acceptance has a separate semantic justification in the review report.

Malformed HIR/MIR fixtures start from valid seeds and reject narrowed effects,
bounded result forgeries and field/MutView Change writer contracts. An isolated
preserved-base assembly probe confirmed the prior MIR effect gap. The actual
artifact-only test removes only verified scratch library/application sources,
compiles the published generic consumer, links/executes and rejects a missing
Maker bound. Matrix `source-free` cases still retain sources and are identified
only as source-present evidence.

## Independent reviews and limits

Three independent GPT-6.1 Sol reports clear their assigned surfaces with no
unresolved finding: [semantics](review-semantics.md),
[architecture/standards](review-architecture.md), [tests/outcomes](review-tests.md).
Each covers specification alignment, strategic maintainability and test adequacy.
The tests reviewer required the stricter Scope tag oracle; its focused recheck
passed. Reports acknowledge actual evidence rather than claiming execution by
the reviewers. The independent final tree attestation applies to the original reviewed tree
`b48c4ac12c0646ed3c6bc061f250542855da11ab` and is retained outside the tree.
A subsequent whitespace-only correction removes extra blank lines at EOF from
two review reports and the MapError corpus twin, updating their hashes and
recording the new documentary identity outside the tree. Executable program
text and production code are unchanged; no new reviewer attestation or runtime
rerun is claimed. The original harness diff checks omitted then-untracked
additions; the replacement checks include the complete base-to-candidate diff.
[evidence.json](evidence.json) records the exact correction and retained logs.

Windows x64 evidence only; 43 unrelated known failures remain visible.
[Unrelated findings](unrelated-findings.md) retain Scope's unsupported MustDrop
capture permission, nongeneric library callable symbol collisions and parallel
copied-package grant contamination with owners. Supported tests use child-local
resources and generic published capsules; exact counter snapshots run isolated.
Invalid relocation/grant attempts remain visible and supply no clearance.
The preexisting Never catch rejection remains outside this finite match repair.
The [manifest](manifest.md) retains the original phase trace and scope exclusions.
Owner reviews/merges; no merge, main push or next slice is performed.
