# BORROW-OWNER-INTEGRITY-001 evidence

Implemented in this PR: MIR independently rejects a raw or non-retiring named
allocation owner placed into an owning field or constructor with MIR056. Valid
transfers remain accepted; illegal retirement or reuse still receives MIR032.
The existing cleanup/flow owners enforce these separate obligations. Borrowed
write-token field assignments retain BF-G4A authority/retention checks, without
acquiring allocation reclaim authority.

Base: `844ff93f507c192d6fff60a7740bec57b486254d`. Executed worktree tree:
`0db7ba8c21aba0d123932d592344acbbc5385b9a`; tracked content digest:
`5caf12c3cec4097c62868fa7c15aa791c5160f4546783bc150235ea5c4228f74`.
All tracked files and new inputs stayed frozen during execution. These reports
and status links were written afterward; no documentation-only change caused a
runtime rerun. [evidence.json](evidence.json) records actual compiler, engine,
input, standard and receipt identities. Raw outputs remain under
`F:/Buk-worktrees/borrow-owner-integrity-001/.buk/reviews/borrow-owner-integrity-001/`.

## Ownership repair and observed boundaries

MirCleanupVerification shares its existing raw-owner constituent rule between
local and field stores and owning Product/Sum/FixedArray constituents. Consuming
Box/List/SmallList/fixed-array iterator conversions and constructor handoffs in
calls, returns and failures use that same rule. Await wrappers cannot hide a raw
owner. Canonical value traversal includes closure captures and callable operands
when checking transfer order. Cleanup-only operations keep their existing role;
semantic cleanup is not allocation reclaim.

Two producer corrections retain supported programs under the stronger check.
MirLowering.sequenceValue transfers new materialized constructor carriers using
transferOwnedLocal. HirTryResult extracts the active payload through existing
pattern binding and owner retirement; From conversion records retirement on its
MirPass, surviving primitive argument rewriting. No new ownership algorithm,
intrinsic, reference counting, cache fact, partial-move permission or public
failure relation is added.

The MIR pairs assert one exact mutation and its expected diagnostic. Coverage
includes raw/non-retiring/Await-hidden field owners, retired and borrowed source
locals, two independent owners, Copy fields, borrowed union aliases, constructor
returns/failures/call arguments, consuming conversions and borrowed
View[OwnedArray] reads. The latter still fails MIR056 when forged into an owning
field. Closure-capture ordering has a valid Copy neighbor: on the preserved base
the seed, Copy neighbor and transfer-before-call mutation all admit; on the
candidate only the mutation fails MIR056. Three positive controls cover
sequenced product, sum and fixed-array result carriers.

The native reconstruction program reads 20 through a live borrowed observer,
replaces the field with a distinct allocation holding 22, and returns their sum
42. It checks one backing release and zero semantic cleanups at replacement;
after scope exit it checks two allocations, two releases, one semantic cleanup
and zero invalid frees. Distinct buffers and release flags detect duplicate
release. Copy and move-only failure-conversion controls cover native
normal/catch/attempt/try paths.

## Final execution and comparison

| Scope/check | Actual result |
| --- | --- |
| Final combined corpus, borrow smoke, architecture/fact-producer and changed-owner batch | 5,863 passed, zero failed/skipped; final-batch-verified.log |
| Store, exact subset of the whole execution | 2,992: 2,894 ok, 57 unsupported, 41 known failures; zero unexpected classes |
| Strict existing-store comparison | 2,985 exact inputs, zero differences, passed |
| Strict six new source cases | Six exact base supplements, zero differences, passed |
| Strict generic try-result supplement | One reviewed change: base MIR032 internal error to accepted payload 42; passed |
| Published-artifact case | Source removed, published consumer reached, payload 42; strict exact comparison passed with zero differences |
| Whole store plus historical probes | 3,176: 3,040 ok, 60 unsupported, 41 known failures, 25 false rejections, seven wrong diagnostics, three internal errors |
| Historical observational comparison | 3,169 exact unchanged inputs, zero differences, passed |
| Strict historical whole qualification | Refused: 32 unchanged expectation/diagnostic disagreements; three unchanged internal outcomes retain explicit owners |
| Format, architecture, ten locks, scalar generation and repository truth | Passed; architecture self-test includes 46 rejection controls; truth checks structure and links |

The final filter is [final-filter.txt](final-filter.txt). Tests ran through
`pwsh ./tools/buk.ps1 test -Filter (Get-Content <filter> -Raw).Trim()`; the build
and ReadyToRun image were reused when their identities matched. The authorized
v2 matrix runner ran one final whole scope with `run -WriteSnapshot`, then one
published-artifact case. Store/historical/new-case snapshots are exact record
subsets with parent snapshot hashes, not new executions. Strict comparisons
use exact `inputs.json` scopes and reviewed dispositions where needed. CLI base
supplements and in-process candidate engine identities remain distinct.

[comparison-whole-observational.json](comparison-whole-observational.json)
is the preserved observational pass.
[comparison-whole.json](comparison-whole.json) preserves the qualification
refusal. The unchanged 32 records retain their existing
[historical owners](../borrow-evidence-001/historical-probe-owners.json).
ce01/i01 HIR027 remain BORROW-DIAGNOSTICS-001/admission follow-up; i18/no-Std
CMP001 remains BORROW-QUALIFICATION-001. LNK006 remains CALLABLE-THUNK-LINK-001.
The single changed verdict, generic Result-to-Option, has an independent
semantic disposition: failure.md permits consuming Result into ordinary data;
the extracted array is explicitly taken into Read. No other source verdict
changed. No full suite, generated triples, S3 receipt or whole-core
qualification is claimed.

Intermediate failing runs are retained and are not final clearance. The first
combined batch had four corpus MIR056 regressions (5,856/5,860): three exposed
the sequenced-carrier producer gap; the fourth required the borrowed descriptor
assignment path to reach SEM202. The six exact source controls then passed,
followed by the complete 5,863-case pass. A new union test's syntax typo was
corrected and its three controls rerun. The initial try-result fixture stopped
at SEM151; only the corrected exact input and base supplement count. The
original rr39-base.log failed to compile its probe; rr39-base-verified.log is
the valid seed/mutation proof. The abandoned division-based closure mutation
failed unrelated MIR003 on base; only closure-call-order[-base].fsx/.log proves
the original ordering defect.

## Finite classifier and structural reconciliation

| Row | Current bounded result and remaining owner |
| --- | --- |
| RR-33 | BorrowRecovery.recoverAggregate now calls BorrowPlaces.elementProjection. Constants share the canonical projection; symbolic affine facts are used only for the current function. |
| RR-36 | BorrowPlaces unary handling reads total MirOperation.PreservesPlace. FromList remains an ownership/backing conversion and is not transparent. BorrowAccesses and BorrowTokenReach already share the exclusive-operation classifier; their responsibilities remain separate. |
| CS-15 | needsCarrierGuard now has one owner in BorrowPlaces, with BorrowIssue/BorrowForwarding adapters. Remaining carrier predicate domains are a bounded follow-up audit. |
| CS-17 | ArgumentAuthority.lent owns the neutral table; HIR/MIR provide their phase facts. HIR's byAddress=false remains its existing partial capsule check; no new public authority rule. |
| CS-18 | MirSummaryScheduler already reads canonical MirFacts.typeParameters. The narrower genericParameterTypes domain remains a concrete computed-Take audit; no false blanket closure. |
| CS-19 | mutablePlace and mutablePlaceOrScopedCallable already delegate to MirFacts. callAuthority.place remains the concrete domain audit. |
| CS-26 | Cleanup transfer-presence, retiring-transfer and may-exit traversal now use BorrowPlaces.values. Other named Flow/Provenance/Transforms/Materialization traversals remain open. |
| CS-28 | BorrowAccesses.addInstructionAccesses still has no MoveAccess for MirRetireLocal; retained as a concrete access-producer follow-up. |

[BORROW-STRUCTURE-FOLLOWUP-001](../../slices/BORROW-STRUCTURE-FOLLOWUP-001.md)
owns each remaining bounded audit. No unrelated CS item is closed. The
FactProducerGate allowlist records extracted ownership paths and the removed
duplicate traversal count; no allowance was widened. Existing immutable MIR
type/Copy facts and verification reuse boundaries are unchanged.

Three independent GPT-6.1 Sol xhigh reviewers cover
[semantics](review-semantics.md), [architecture](review-architecture.md), and
[tests/outcomes](review-testing.md). Each checks specification alignment,
strategic maintainability and test adequacy within its surface.
