# BORROW-ALIASES-001 architecture review

Reviewer: GPT-6.1 Sol, `/root/architecture_review`.
Base: `5eb4d89f9b1ebda4959ce70f5b201472cfc86b79`.
Final reviewed tree: `8987f815a47ab6a30ace163d7548bc2ffbca41a9`.
Final verdict: **clear within the architecture review surface**. AR1 is
resolved; no unresolved confirmed finding remains. Final conclusions and
exact evidence reconciliation are recorded below. Earlier verdicts are
preserved as review history.
Initial staged review tree: `75f5b8c4be13f7a523e610597ccaefe73d99ccfc`.
Initial verdict: blocked on AR1; final execution and comparison evidence pending.
Correction recheck tree: `98c0502db20d0ec59e820dba7f537107e97934f4`.
Current disposition: AR1 resolved; no unresolved confirmed code finding within
this surface. Final ladder/comparison evidence remains pending. Initial findings
and analysis below are retained as review history.

## Confirmed finding

**AR1 — prevent growth of the existing oversized binder owner.**
Location: `src/Buk.Semantics/Binding/BodyBinding.fs:3646`,
`bindExpressionCore`, and its enclosing `prepareOrdinary`/`prepareDefinition`.
The supplied Sol contract says “no growth of allowlisted oversized functions”.
The base's `bindExpressionCore` begins at 3633 and its next sibling
`bindTransfer` begins at 9526; the candidate's corresponding lines are 3646
and 9550. The unchanged trailing separators mean its span grows 11 lines.
The enclosing `prepareDefinition` still begins at 46 and its next sibling
`prepareFunction` moves from 11435 to 11459: 24 added lines.
These functions are explicitly size-allowlisted in
`tests/Buk.Tests/FactProducerGateAllowlist.fs`.

The gate at `FactProducerGateTests.fs:564` compares the count of oversized
sites, not their actual lengths. Consequently a passing architecture gate
does not satisfy this stricter contract. Keep the repair at the existing
PatternBinding/place classification owners, extract only cohesive new
classification/join helpers as needed, and show these existing spans do not
grow. This is a maintainability/contract finding, not an observed runtime
failure; the regression is an exact base/candidate span comparison. No
compiler execution is needed to demonstrate it.

## Independent checks

**Spec alignment.** Read AGENTS/CONTEXT, supplied attachment and Sol contract,
the slice/manifest/evidence mapping, relevant BA10/OD2b/BF-G4A material,
ownership/borrowing/callables/control-patterns and the cleanup slice.
The repair preserves the separate meanings of descriptor ownership,
referent authority and backing: held write-token fields lend, direct freshly
owned token locals still move, and live match arms must agree on disposition.
Non-returning arms are excluded through the existing authenticated Never/control
facts. The binder's SEM207 mixed-join restriction matches the explicit slice
restriction. Immutable-root writes use the same tokenRootedWrite query already
passed into closure/defer capture inference; whole-root capture remains.
The recorded typed-Never admission issue is separate and not repaired here.

**Strategic maintainability and architecture.** Traced PatternBinding and
BodyBinding source facts into the canonical HirBorrowedFacts fixed point,
MirLowering stores/results and MirFlowVerification outgoing ownership. The
HIR collector replaces its ordinary expression inventory with HirFacts;
no second expression traversal survives. The MIR borrowed classifier remains
independent in MirCleanupVerification and consumes raw MIR stores rather than
HIR's borrowed set. Explicit retiring transfers still reach ordinary
ownership rejection. Mixed borrowed/owning storage checks remain intact;
the change does not erase an owning store's obligation based on its destination.
The source local determines implicit handoff retirement.

Contextual CopyBounds are retained in the HIR disposition query, and unresolved
generic Change roots retain their established phase distinction. Builtin
application classification uses named BuiltinTypes identities and prefers
materialized definitions. Semantic locals still come from SemanticContext;
no numeric ID meaning or public primitive is added. The query dictionary uses
exact HirBody reference identity and is created within one verification
invocation, capturing immutable catalogs/applications and the authenticated
Never query. It is not retained in accepted HIR or a process cache. Failures
publish no query product. Existing independent MIR admission and cleanup/reclaim
owners are preserved.

All changed production files retain maintainer headers. FactProducerGateAllowlist
changes move one existing path and remove superseded traversal/default sites;
they add no allowance. No new exception handling or dependency/compile-order
edge is added. AR1 is the outstanding size requirement. The architecture
ledger's old “five frozen normalized catalogs” description should name all
current frozen inputs, including applications and the Never query.

**Test adequacy within this surface.** Independently inspected BindingHirTests'
valid held-token alias/join admission followed by injected retiring assignment,
OwnershipAgreementTests' body-reference/environment/Copy-bound distinctions,
existing MirVerifierTests malformed borrowed transfer/mixed-store controls,
and RuntimeCancellationTests' both-arm heap oracle. The new heap theory observes
actual 42 versus untouched 7, zero live frees, final one free per allocation,
zero duplicate/unknown frees, and zero semantic cleanups. This proves the claimed
primitive backing balance when executed; semantic cleanup is explicitly covered
by separate existing #48 controls. The selected true owned non-Copy Storage
result retains its independent allocation and eventual release.

The finite fixtures include both arms/nested projection, last-use reborrow,
live-holder/capture/defer conflicts, explicit Take/store rejection, returned-loan
caller conflict, immutable downgrade, supported Trap arm and generic
published-library/capsule consumer. The latter has source available and is
accurately not claimed as artifact-only qualification. The combined final
filter includes OwnershipAgreement, BindingHir, MirVerifier, RuntimeCancellation,
MirAsync and the required borrower/closure owner classes. I found no additional
confirmed implementation blocker within this surface. Execution/comparison
results have not yet been independently admitted; a final verdict waits for them.

## Standards and execution scope

Applied `development/fsharp-code-standards.md`
(`8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`)
to changed compiler/test F#, including headers, semantic IDs, phase ownership,
exhaustive fact classification, exception and size allowances.
Applied `development/buk-code-standards.md`
(`2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`)
to the finite source fixtures and embedded native source: ordinary aliases,
visible Take/Change, no stronger ownership workaround, and justified test FFI.
Read/applied `development/buk-stdlib-code-standards.md`
(`c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`)
within this surface: cleanup and reclaim remain separate; no Std implementation,
public API or numeric policy is edited, so its production literal/API requirements
are not newly exercised.

Read-only commands: `git diff`, `git status`, `git show`, `git write-tree`,
`rg`, PowerShell source reads and SHA-256 hashes. No compiler/build/test command
was run by this reviewer, and no production/test file was edited. The reviewer
report is the only written tracked file. Focused results reported by the writer
(109 passes before repaired malformed assertions, BindingHir 46/46 and
boundaries-2 14/14) are preliminary context, not independent final clearance.

Required lenses: `architecture`, `spec-alignment`,
`strategic-maintainability`, `test-adequacy`.

## AR1 correction recheck

Rechecked only the coherent correction and immediate consequences on
`98c0502db20d0ec59e820dba7f537107e97934f4`. The original recursive
BodyBinding classification is removed; the driver now delegates to
PatternBinding.borrowedValue. Its callbacks read current BodyBindingState,
current type/Copy/definition queries and the invocation's current borrowed-join
set at use, preserving declaration-demand context and short-circuit order.
They do not cache or freeze the mutable binder environment. Completed match
publication delegates to PatternBinding.publishMatchResult; it admits the
live arm disposition before allocating subject/result locals through
SemanticContext and registering borrowed provenance. These are cohesive
helpers in the existing source pattern owner, not another binding route.
They do not depend on a later compiler stage.

Measured the actual base/candidate spans with the gate's definition/end rules:

| Existing oversized owner | Base lines | Corrected lines | Delta |
| --- | ---: | ---: | ---: |
| BodyBinding.prepareDefinition | 11387 | 11376 | -11 |
| prepareDefinition/prepareOrdinary | 11228 | 11217 | -11 |
| prepareOrdinary/bindExpressionCore | 5892 | 5891 | -1 |
| MirFlowVerification.verifyFunction | 3043 | 3036 | -7 |
| verifyFunction/simulate | 1803 | 1796 | -7 |

All other common measured oversized spans in the affected gate-scanned owners
are unchanged. New helpers fit the ceilings. No size/exception allowance was
added, and the superseded borrowedBound catch-all allowance was removed.
The compiler architecture ledger now accurately names frozen applications
and authenticated Never facts. AR1 is resolved.

The immediate test-source corrections assert selected and unselected backing
individually, and observe the second post-last-use write of 11. This strengthens
the branch/reborrow observable without changing source policy or admission.
Read the writer-produced corrected TRX:
`.buk/test-results/6a0dfcc6ee4e4350b895170ad93fb9a3/k3nig_NULLPTRXDE_2026-10-05_18_47_45_net10.0.trx`:
111 executed, 111 passed, zero failed/error/notExecuted. It includes both
held-token HIR mutation cells, both heap-join flags, contextual Copy/query
distinctions, architecture gates and existing cleanup controls.
Read every corrected boundary summary in
`.buk/reviews/borrow-aliases-001/boundaries-3/results.json`: all 14 classify
ok; four supported cases execute 42 and ten negative cases reject with their
intended SEM202/SEM207 family; zero wrong code, false rejection, internal/tool
error, unsupported, absent verdict or stale mark. Its compiler SHA-256 is
`9098660ab4ff6e0d7e75f1659ea3f1e6f188e31cc0245cbb952ec0f4300423f3`.

Recheck source hashes: BodyBinding
`6e6f38f37fdee235c28f11549b3e09760e09b03b583c8fdd4a94a0657122cd34`,
PatternBinding
`cc61d91be5fbcbe2ec940342d176e31cb02a461e5269e16a090bafb4ba69d4a5`,
compiler architecture ledger
`7b7ba289ac4ee93242c099ff4969159f4cb568275b76a5918d6c6fbffc11a72e`.
No tests were executed by this reviewer. Final broad preservation and classified
snapshot comparison remain separate required evidence.

## Narrow final-ladder assertion assessment

The writer reported two SharedDowngradeTests rows reaching earlier binder
diagnostics, plus one corpus diagnostic-family assertion. Independently traced
the affected rows and existing malformed-HIR controls. Moving the immutable
HV holder direct field write to a located SEM202 source test and the explicit
Take of a held-token var alias to a located SEM207 source test is consistent
with phase precedence. The corpus failure at
`g4b2d-guard-consumer-failure-lent.buk:10:140` attempts to fail with a borrowed
held-token alias; SEM207 at the same source place is an earlier ownership
rejection, with no previously accepted behavior lost.

However, removing the immutable HV row outright would remove its independent
imported-capsule **direct HirFieldAssignment** downgrade neighbor. Preserve that
cell with one small raw-HIR mutation: bind/lower/verify the existing mutable
`var k = HV { Slot: x }; k.Slot.X = 7;` positive, change only its HV local
declaration's mutable flag to false, mark the forged body an imported capsule,
and require HIR086. Identify the body/declaration semantically rather than
assuming numeric IDs. Existing BindingHir alias retirement injections (HIR027)
and MirVerifier borrowed-transfer/mixed-store controls already independently
cover the Take row's retirement invariant, so no duplicate mutation is required
for that row. SharedDowngrade's blanket header statement that binding no longer
decides downgrade must be reconciled with these earlier source rejections.

This is an assessment of the smallest complete test repair, not a verification
of a completed correction or the still-running ladder. Production code was
unchanged, and no execution was requested or performed by this reviewer.

## Final evidence and conclusion

Final review binds to `8987f815a47ab6a30ace163d7548bc2ffbca41a9` and the
58 source/test entries in `verified-content.json`, whose SHA-256 is
`63b55d818d21f0eda8c802aaedca2365af348cc6e648c9c3095c3353b4c36ffe`.
Independently recalculated every entry: zero mismatches. Production code is
unchanged since the AR1 correction. The three applied standard hashes above
remain exact. No new size/exception allowances or weakened independent
admission were introduced by the test correction.

The completed SharedDowngrade correction retains the independent invariant:
the legal mutable HV original first verifies; the forged capsule identifies
HV/F by semantic names, flips exactly one local declaration's mutability and
requires HIR086. The two earlier source rejections each require exactly one
SEM202/SEM207 binding diagnostic with a source range. Remaining HIR086/MIR
agreement rows, HIR027 illegal alias retirement and MIR malformed-transfer/
mixed-store controls remain. Test headers accurately distinguish their phases.
The corrected capsule/source rows and both corrected corpus locations passed
in the raw focused records inspected below.

The final ladder's broad TRX is
`.buk/test-results/b7e675f2f8324363925b8955d407024b/k3nig_NULLPTRXDE_2026-10-05_18_50_00_net10.0.trx`.
It has 5722 executed, 5718 passed, four obsolete phase expectations failed,
zero skips/errors. The harness withheld a test receipt because tracked report
documentation changed during execution; the raw results are preserved and
source/test inputs stayed frozen. This review does **not** call that broad
invocation green or claim it received a harness receipt.

Only invalidated test evidence was replaced, as required by the supplied
contract. Inspected both focused TRXs:

- `.buk/test-results/a6e212bee16f45648ba58ed624b4690a/k3nig_NULLPTRXDE_2026-10-05_19_03_47_net10.0.trx`:
  50/50 passed, comprising all 49 corrected SharedDowngrade rows and the
  consumer-take corpus case; zero skips/errors.
- `.buk/test-results/493b8cf09588415dbfc9983b99ebe9c8/k3nig_NULLPTRXDE_2026-10-05_19_06_36_net10.0.trx`:
  the exact consumer-failure corpus case passed 1/1; zero skips/errors.

The writer reports receipts issued for these focused runs. The precise
effective coverage is 5722 original rows minus 48 superseded SharedDowngrade
rows minus two superseded corpus rows, plus 49 corrected SharedDowngrade rows
plus two corrected corpus rows: **5723 passing covered rows**, composed from
retained unchanged results and focused replacements. This is not a single
green broad invocation.

Independently inspected matrix store classifications: 2893 cases, initially
2788 ok, 54 unsupported, 49 known failures and two wrong-diagnostic expectation
rows. Both expectation rows were reexecuted in
`.buk/reviews/borrow-aliases-001/final-expectation-corrections/results.json`:
2/2 ok under the same candidate compiler with identical SEM207 semantic
outcomes. Reconciled store: 2790 ok, 54 unsupported, 49 visible known failures,
zero new wrong code/internal/tool error, false rejection or stale mark. Existing
known failures are retained limits, not claimed as feature success.

The combined baseline and final snapshot contain the same four source roots
and the same **3077 unique case IDs**, with no missing/added ID. The baseline
records include executed supplements for the supported Trap fixture and the
corrected branch-observable nested/generic fixtures; metadata identifies the
preserved base compiler rather than relabelling #48 evidence. Exact digests:

- Base compiler:
  `1bc0245ee904689162bde656493269b27ef33caa1b4bfd20be614f1eb6889dab`.
- Candidate compiler:
  `9098660ab4ff6e0d7e75f1659ea3f1e6f188e31cc0245cbb952ec0f4300423f3`.
- Combined-base snapshot:
  `f7a39dd32419e55cca85a8890c8e8aa8d42a43484e523998c1f836e5d4218ab2`.
- Candidate snapshot:
  `290d87b50925c5e06077ab28c43b41e9ab09b1ab69a751b37a5a2616668b6040`.

Independently compared every case record and every entry in `comparison.json`:
exactly 18 changed records, with the following complete dispositions.

| Change | Cases and disposition |
| --- | --- |
| 11 internal to accepted 42 | vt02b Look-holder Count; match-alias-defer; nested-both-arms-last-use; supported never-arm-result; published-generic; cleanup c03/u02/u03; small1 arm-change-mutview-field-return, arm-change-view-struct-token-let and arm-owned-mutspan-field-let. These forward supported loans without granting descriptor ownership. vt02b observes Count through shared authority, with no write; the remaining finite cells retain the reviewed actual mutation/readback and loan contracts. |
| 3 internal to SEM207 | mixed-result, store-join-alias and take-join-alias reject the explicitly unsupported mixed disposition or illegal borrowed ownership transfer at their source owner. |
| 2 internal to SEM202 | write-before-pending-defer rejects real live overlap; defer-let-wrap-token-field rejects immutable-holder write authority at its source owner. |
| 2 SEM202 to SEM207 | g4b2d consumer-failure-lent and consumer-take-lent now reject earlier borrowed retirement. Failure remains at matrix 9:140/corpus 10:140; Take moves from matrix 10:118/corpus 11:118 to the transferred operand at 10:125/11:125. Both remain invalid programs, and the corrected precise corpus assertions passed. |

There is no lost previously accepted behavior, new internal/tool error,
unexpected new runtime result or unexplained acceptance in this comparison.
Raw build reuse and format check passed in the final ladder. The final ladder's
overall FAIL and withheld broad test receipt remain visible in the evidence;
the four test-oracle failures are resolved through the focused records above.

Architecture, spec-alignment, strategic-maintainability and test-adequacy are
clear within this reviewed surface. AR1 is resolved. This conclusion is
independent of the other reviewers. Limits remain those stated by the slice:
Windows runtime evidence, source-available published-library/capsule coverage,
visible known failures, and excluded general reassignment/demand precision/
typed-Never admission. No execution was performed by this reviewer.
