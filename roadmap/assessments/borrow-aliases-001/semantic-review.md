# BORROW-ALIASES-001 semantic/specification review

Reviewer: GPT-6.1 Sol agent `/root/semantic_review`.
Base: `5eb4d89f9b1ebda4959ce70f5b201472cfc86b79`.
Initial staged review tree: `75f5b8c4be13f7a523e610597ccaefe73d99ccfc`.
Outcome: no confirmed in-scope semantic blocker in the inspected implementation.
Final clearance is pending the final comparison and matching execution evidence.
No clearance is inferred from either other reviewer.

This review independently covers `spec-alignment`,
`strategic-maintainability` and `test-adequacy` within borrowed alias/join
authority, capture/defer authority, returned loans and backing ownership.
Production/test files were read only. Commands were read-only Git diff/status,
PowerShell file/hash reads and rg searches. No build, compiler, test, publication
or main-checkout mutation was performed by this reviewer.

## Contracts and scope

Read AGENTS.md and CONTEXT.md; the supplied Sol PR contract and prompt; the
slice spec and manifest; BORROW-FIX-ROUND-001 hard rules; BA10, OD2b and BF-G4A;
language constitution, ownership, borrowing, control-patterns, callables, arrays
and source ergonomics; relevant capability/architecture rows; and #48's
BORROW-CLEANUP-001 semantic report and remaining-limit handoff.

BA10 makes untaken non-owning pattern access a loan: shared under let/Look,
exclusive under var/Change. It does not acquire descriptor ownership through an
alias. OD2b permits a directly held write token passed by Look to lend exclusive
referent access, while a token reached through a shared containing holder stays
downgraded. BF-G4A preserves ordinary complete-owner transfers, prohibits
borrowed descriptor transfer and keeps the whole-body mixed-store restriction.
Control-patterns requires CFG joins to preserve borrow, transfer and cleanup
facts. Borrowing's boundary contracts preserve returned backing and authority.
Callables' whole-root captures cannot escalate the enclosing authority.

## Spec-alignment

The source producer is `BodyBinding.borrowedBound`: existing borrowed parameters
and pattern locals remain borrowed; held write-token fields now carry that fact;
`borrowedJoinResults` records only uniform borrowed producing arms. The binder
collects each live arm after pattern binding, excludes non-returning values or
conditions and unreachable coverage arms, and `PatternBinding.joinBorrowing`
requires one borrowed/owned disposition across the complete producing set.
An owning sibling is therefore not silently converted to a loan. A mixed
borrowed/fresh-token join receives located SEM207 rather than gaining partial
mixed-state precision. Tuple destructuring keeps its established ownership rule.

HIR's canonical fixed point seeds untaken held-token pattern bindings even when
the holder itself owns its payload. Its frozen input applications recognize
View/MutView/MutableSpan identities when a materialized definition is absent.
Contextual Copy bounds still determine ordinary alias disposition. Projections,
whole-local stores and all-borrowed live match arms propagate borrowed locals;
the join is not inferred from one arm alone. `HirFacts.bodyExpressions` supplies
the ordinary inventory rather than a parallel expression walker. Authenticated
Never facts determine which HIR arms have no producing edge.

`MirLowering.transferOwnedLocal` now makes the ownership decision from the
source local rather than the destination spelling. A borrowed source stays a
non-retiring descriptor read wherever an implicit local handoff is lowered;
a true non-Copy owning source still retires. Match-arm stores therefore retain
loans through `resultLocal`, subsequent local aliases and return spills.

MIR admission remains independently derived from raw stores/projections in
`MirCleanupVerification.borrowedLocals`. Its held-token classifier and complete
owner/mixed-storage admission are unchanged. `MirFlowVerification` permits an
implicit outgoing read of a borrowed write-token local without retirement;
explicit retiring transfers still call `retireOwnedLocal` and reject MIR032.
Ordinary borrowed non-token owner results retain the retirement rejection.
The exception does not invent a result relation: `BorrowExports` still compares
inferred contracts, follows recovered origins/immutable initializers through
`backedByLocal`, rejects callee-local-backed returned values, and authenticates
each carried returned loan. The caller conflict neighbor checks that the
supported Change-holder result loan is still active through the caller's later
use of the returned MutView.

Ordinary immutable-root field assignment now uses the same existing
`tokenRootedWrite` predicate supplied to `ClosureBinding.captureDemands`.
A directly held MutView/MutableSpan root writes its referent and can be Look
captured. A wrapper-rooted write demands Change on the containing root; let
cannot supply it. The named wrapper/defer case consequently reports located
SEM202 at source admission instead of generating malformed HIR004. Whole-root
capture policy and overlap by backing remain intact. Live closure/defer
neighbors reject alias and holder access while the captured loan remains live.

Backing and descriptor ownership remain separate. Borrowed aliases owe no final
reclaim, while the original OwnedArray/local/Take owners retain backing duties.
The existing #48 mixed-storage-store rejection prevents the whole-body borrowed
set from erasing a fresh owner's obligation. Change replacement backing remains
caller-owned; the RuntimeCancellation/MirAsync controls are required final
preservation evidence. No lowering or verification exemption for cleanup is
introduced in this diff.

## Strategic-maintainability

The repair stays at the existing binder/HIR/MIR owners. It introduces no new
primitive, public representation, duplicate loan solver, spelling workaround,
compatibility path, phase constructor or persistent cache. The HIR query cache
still belongs to one frozen verification invocation and keys exact body
references. MIR's independent classification remains separate from the producer
facts. The former destination-based handoff branch is removed; all implicit
local handoffs share the source-based helper. Existing capture classification
is reused for assignment rather than adding an authority special case.

F# standards apply to the edited compiler and F# test files: maintainer headers,
semantic IDs allocated by existing contexts, dependency ownership and comments
describing the lifetime/semantic purpose of the new facts. Buk source standards
apply to fixtures and embedded runtime programs: ordinary name-first source,
visible Change/Take and no relation/Clone workaround to evade admission.
Std standards were read and scoped: there is no changed Std source or public
Std API, so the Std numeric-constant rule does not apply to test oracle values.
Ponytail's root-owner/reuse rule was applied without weakening admission.

Standard SHA-256 acknowledgements:

| Standard | SHA-256 |
| --- | --- |
| development/fsharp-code-standards.md | `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a` |
| development/buk-code-standards.md | `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205` |
| development/buk-stdlib-code-standards.md | `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30` |
| development/review-language-policy.md | `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953` |

## Test-adequacy and inspected evidence

Read the six original positives and wrapper/defer negative; added matrix/corpus
neighbors; BindingHir's valid-lowering/forged-retirement theory; independent
MirVerifier transfer/mixed-store controls; existing SharedDowngrade and callable
loan coverage; and the tagged native backing oracle.

`base-seven` records six MIR032 failures and the wrapper's HIR004 on base digest
`1bc0245ee904689162bde656493269b27ef33caa1b4bfd20be614f1eb6889dab`.
`repaired-seven` records six actual exit-42 executions and located SEM202 for
the wrapper. Its seven `stale-known-failure` classifications are intermediate
evidence that the old marks no longer match; they are not a final green store.
The corresponding marks are removed in the reviewed sources.

`boundaries-2` records 14/14 ok on digest
`639d59acf14b8702411a8e818bf7f6edf8197b9c2a68edc8e8360f2526f34f22`.
The matrix covers both distinct alternatives/nested projections, trap arm,
last-use reborrow, holder overlap, immutable downgrade, Take/store escape, mixed
result rejection, returned-loan caller conflict, two live writers, alias/holder
write during live closure, write before pending defer and post-scope deferred
mutation. Negative fixtures retain later uses so liveness is observable.

The test-only delta after the initial staged tree strengthens the nested and
heap variants with a distinct second write of 11 and readback, and strengthens
the published generic consumer with selected=42/other=7 checks for both flags.
Those edits were inspected; their current runtime evidence must be rerun or
provided before final clearance. The published library source is available:
this is generic/capsule/package coverage, not source-hidden qualification.

The heap theory's oracle checks all three tagged owners remain live before
scope exit, one free each afterwards, zero duplicate/unknown frees and zero
semantic-cleanup calls. The third tag is a true owned non-Copy match result;
its backing duty survives beside the borrowed join. It does not claim registered
semantic cleanup from this oracle; #48 supplies separate controls. Actual
branch-specific mutations and second reborrow must execute in both variants.

## Required new-acceptance justifications

These are contract justifications for the intended repairs, not a substitute
for the final complete snapshot comparison. Every additional newly accepted
program discovered there must be individually reviewed before clearance.

| Case | Contract justification |
| --- | --- |
| small1/arm-change-mutview-field-return | Each producing arm lends the Change holder's MutView; the existing result relation extends that loan to the caller, which writes before reusing the holder after last use. |
| small1/arm-change-view-struct-token-let | Both arms lend the Change view-struct's MutableSpan; local forwarding preserves exclusive referent access without moving the descriptor. |
| small1/arm-owned-mutspan-field-let | Both arms reborrow an owned mutable holder's field; after the alias's last use the holder may lend again and retains its payload ownership. |
| cleanup/c03-var-holder-is-token-let-alias-look | BA10's var-held Option pattern binding is borrowed with exclusive access; its let alias lends the same token for the call. |
| cleanup/u02-take-holder-is-token-let-alias-look | Take owns the holder, but the untaken field pattern and local alias are loans; the caller's separately backed array is mutated without a second token owner. |
| cleanup/u03-var-holder-is-token-var-alias-look | A var alias permits local reassignment but acquires no descriptor ownership; it preserves the held-token pattern loan for the Look write. |
| aliases/nested-both-arms-last-use | Each nested field supplies its existing exclusive loan; the chosen backing mutates while the other remains 7, and the later distinct write is a new loan after last use. |
| aliases/never-arm-result | Trap produces no descriptor; the sole normal edge lends the mutable holder's token without creating a mixed owning arm. |
| aliases/match-alias-defer | The selected token stays borrowed and the defer's direct-token Look capture preserves exclusive referent access through scope exit; the later read observes that write. |
| aliases/published-generic | Both generic arms return an exclusive loan from Change h through the established boundary relation; package transport does not confer new ownership or authority. |

## Reviewed production hashes

The source production delta after the initial staged tree is empty at this
review checkpoint. Recheck these hashes after final execution.

| File | SHA-256 |
| --- | --- |
| src/Buk.Semantics/Hir/HirBorrowedFacts.fs | `208592f09d45a0a2feec1587874ddc7d74e214de06aba2f0dbff8d52b9d6abc6` |
| src/Buk.Semantics/Binding/BodyBinding.fs | `4d84d9cb0557f5b3c8e8e9643eb4e41e085373782e5de26b929f15542d5b6422` |
| src/Buk.Semantics/Binding/PatternBinding.fs | `a3781152de45afdba5946cd643ddc70854051f18c3b5cab944f686d8a1756294` |
| src/Buk.Semantics/Hir/HirVerification.fs | `bcc34a5bebe28d6fa3c36472933a1b2a39aba0c7243612a840954d0f319d43a7` |
| src/Buk.Mir/MirLowering.fs | `0f26be2179a4bf00828eb2812c81b5e39d0814527414b2ee65d7c69eafc9b387` |
| src/Buk.Mir/MirFlowVerification.fs | `2481357336865d047a3df2f19daab3868373c5f26e521f79f9e28a4bea6411db` |

## Blockers and limits

Confirmed in-scope blockers: none at this checkpoint. Final comparison,
classified changed verdicts, current test/native outcomes and candidate identity
remain required and unperformed by this reviewer. General typed-Never match
admission is separately recorded in unrelated-findings.md, with the supported
trap neighbor used here; no fix or broader guarantee is inferred. BA10 demand
precision, mixed reassignment precision, borrowed storage mutators, field-precise
capture and source-hidden harness qualification remain excluded.

## Narrow extraction recheck

Rechecked the formatted production delta from initial staged tree
`75f5b8c4be13f7a523e610597ccaefe73d99ccfc` after the architecture review's
oversized-binder finding. This is a correction recheck, not a restarted review.
No compiler/build/tests were executed by this reviewer.

`BodyBinding.borrowedBound` is now a partial application of
`PatternBinding.borrowedValue` with the exact same mutable BodyBindingState,
isBorrowedType/isWriteToken/tryDefinition callbacks and invocation-local
borrowedJoinResults.Contains query. The moved classifier preserves every
previous case, test and evaluation order: parameters exclude Take; local
bindings require Borrowed plus the same type predicate; held fields exclude
tuple receivers and then fall through to recursive receiver provenance;
match results query the same join set; index/view/transfer/pass/opaque/erased
forwarders recurse with the same non-retiring conditions. The function reads
the state at each invocation; extraction does not freeze an earlier locals or
parameters snapshot.

`PatternBinding.publishMatchResult` receives the same completed armBorrowing,
unreachableArms, borrowedJoinResults, resultType, resultArms and successful
subject. It filters the same unreachable indices and performs joinBorrowing
before either local allocation. It allocates subjectLocal then resultLocal
through SemanticContext and threads each returned context in the original
order, records only a borrowed result, and constructs the same BoundMatch
with the same range/type/arms. Making joinBorrowing private removes unused
external ownership; it does not change admission. The old bodies and the
obsolete borrowedBound gate allowlist entry are deleted.

The compiler-architecture wording now accurately includes frozen application
and authenticated Never inputs of the HIR cache. No semantic policy change,
new authority or ownership path was found in this correction. Within this
delta, spec-alignment, strategic-maintainability and test-adequacy are clear;
matching final execution and comparison remain pending.

Corrected production SHA-256:

| File | SHA-256 |
| --- | --- |
| src/Buk.Semantics/Binding/BodyBinding.fs | `6e6f38f37fdee235c28f11549b3e09760e09b03b583c8fdd4a94a0657122cd34` |
| src/Buk.Semantics/Binding/PatternBinding.fs | `cc61d91be5fbcbe2ec940342d176e31cb02a461e5269e16a090bafb4ba69d4a5` |

The other four recorded production hashes remain the review reference and must
also be checked after the final run. The affected-tests session is the writer's
execution evidence, not this reviewer's execution.

## Final independent conclusion and evidence audit

Final corrected review tree: `8987f815a47ab6a30ace163d7548bc2ffbca41a9`.
Conclusion: **CLEAR within the assigned semantic/specification surface, with
zero unresolved confirmed in-scope blockers**. This supersedes the provisional
pending-evidence conclusion above, while preserving that review history.
Specification alignment, strategic maintainability and test adequacy were
independently reviewed; no clearance was borrowed from another reviewer.

The final production/test delta against that corrected tree is empty. All 58
entries of verified-content.json were independently rehashed and match. The six
production hashes recorded above (using the corrected BodyBinding and
PatternBinding hashes) match exactly. The changed final SharedDowngrade test
hash is `8b89c21b584bb5b9142ebeba3d769a8e897a81e89adbb986aa799de3a6e7f8d1`;
RuntimeCancellationTests is
`e16ae88213368f6ad8eaad31b279ef4ee1e51068061e56b2a7404dc85c1ec21f`.
The complete hash manifest's SHA-256 is
`63b55d818d21f0eda8c802aaedca2365af348cc6e648c9c3095c3353b4c36ffe`.

### Complete snapshot comparison

Independently compared every serialized record in combined-base.json against
ladder-final/snapshot/snapshot.json. Both have 3,077 matching IDs, with no new
or missing IDs. Exactly 18 records change: 11 internal-to-accepted, three
internal-to-SEM207, two internal-to-SEM202 and two SEM202-to-SEM207. There is no
lost acceptance, changed accepted exit, new internal result or new tool error.
Candidate totals: 1,191 accepted, 1,875 rejected and 11 preserved internal
outcomes. Preserved findings are not claimed repaired.

Base compiler digest:
`1bc0245ee904689162bde656493269b27ef33caa1b4bfd20be614f1eb6889dab`.
Candidate compiler digest:
`9098660ab4ff6e0d7e75f1659ea3f1e6f188e31cc0245cbb952ec0f4300423f3`.
The final store and snapshot use that same candidate digest. Baseline SHA-256:
`f7a39dd32419e55cca85a8890c8e8aa8d42a43484e523998c1f836e5d4218ab2`.
Candidate snapshot SHA-256:
`290d87b50925c5e06077ab28c43b41e9ab09b1ab69a751b37a5a2616668b6040`.
The copied comparison.json SHA-256 is
`0a5afcc7775575e8af971afa8f2c7854fa9c1cf27c9412c19b8a576241d533b1`.

Every newly accepted program was read and justified independently. All eleven
records executed at exit 42 on the final candidate:

| Newly accepted path | Final contract justification |
| --- | --- |
| roadmap/assessments/borrow-backlog-2026-09-probes/vt02b-match-select-look-field-token.buk | The Look holder lends a shared, downgraded descriptor through both match arms. Count is the established MutableSpanCount descriptor read; it does not pass the token to a writer, transfer it or return it. Only a scalar count leaves. BA10's shared classification is retained, without demand-sensitive authority precision. |
| tests/borrow-matrix/aliases/match-alias-defer.buk | A mutable holder lends its selected token; the direct-token defer capture keeps that referent loan live until actual deferred mutation, observed after scope exit. |
| tests/borrow-matrix/aliases/nested-both-arms-last-use.buk | Either nested held token lends without moving its holder. Both flags observe selected=42 and other=7; after the alias's last use, a new holder loan writes 11 and is read back. |
| tests/borrow-matrix/aliases/never-arm-result.buk | Trap has no normal result edge. The sole live arm lends the holder's token, so there is no competing owning descriptor. |
| tests/borrow-matrix/aliases/published-generic | Both instantiated generic arms return an exclusive loan from Change h under the existing relation contract. The separate source-available library consumer writes and checks selected=42/other=7 for both flags. Capsule/package transport creates no ownership or write authority. |
| tests/borrow-matrix/cleanup/c03-var-holder-is-token-let-alias-look.buk | The var-held Option pattern grants BA10's exclusive loan; the let alias forwards it to Look W without transferring the held descriptor. |
| tests/borrow-matrix/cleanup/u02-take-holder-is-token-let-alias-look.buk | Take owns h's payload; its untaken pattern binding and let alias are still loans. W mutates the independently backed caller array without creating another owner. |
| tests/borrow-matrix/cleanup/u03-var-holder-is-token-var-alias-look.buk | The var alias preserves the exclusive pattern loan. Mutability of its local binding does not confer descriptor ownership. |
| tests/borrow-matrix/small1/arm-change-mutview-field-return.buk | Each arm lends guard.Protected. The supported result relation preserves the caller loan until item's last use; only then may the caller write through guard again. |
| tests/borrow-matrix/small1/arm-change-view-struct-token-let.buk | Both arms lend the Change view-struct's MutableSpan. The let-bound join retains referent authority and backing without moving the caller's token. |
| tests/borrow-matrix/small1/arm-owned-mutspan-field-let.buk | Each arm lends the owned mutable holder's field. A subsequent holder Look write is legal after the alias's last use; payload ownership stays with h. |

The remaining seven changed verdicts are justified individually:

| Path | Transition and disposition |
| --- | --- |
| tests/borrow-matrix/aliases/mixed-result.buk | MIR032 internal to located SEM207 at 9:13. Borrowed and fresh-owned live arms have different dispositions; mixed-state precision remains excluded. |
| tests/borrow-matrix/aliases/store-join-alias.buk | MIR032 internal to located SEM207 at 9:31. Constructing an owning holder from the borrowed join alias would transfer descriptor ownership it never acquired. |
| tests/borrow-matrix/aliases/take-join-alias.buk | MIR032 internal to located SEM207 at 10:14. Explicit Take of the borrowed alias is invalid under BA10/BF-G4A. |
| tests/borrow-matrix/aliases/write-before-pending-defer.buk | MIR032 internal to located SEM202. The holder write overlaps the join alias whose pending defer executes later; preserving the loan exposes the source conflict. |
| tests/borrow-matrix/defer-alias/defer-let-wrap-token-field.buk | HIR004 internal to located SEM202 at 11:214. A wrapper-rooted write needs Change authority on the immutable holder; direct-token Look authority does not authorize it. |
| tests/borrow-matrix/g4b2d-guards/consumer-failure-lent.buk | SEM202 to SEM207 at the same 9:140 location. y is now correctly classified as a borrowed held-field alias, so failing with it is rejected as descriptor transfer before the downstream TokenReach authority escape. |
| tests/borrow-matrix/g4b2d-guards/consumer-take-lent.buk | SEM202 at 10:118 to SEM207 at 10:125. The source owner rejects the explicit borrowed-y transfer operand; the program remains rejected before the downstream shared-carrier authority check. |

### Execution reconciliation and receipt limit

Read ladder-final/tests.log and its raw TRX
`.buk/test-results/b7e675f2f8324363925b8955d407024b/k3nig_NULLPTRXDE_2026-10-05_18_50_00_net10.0.trx`.
The broad batch executed 5,722 tests: 5,718 passed, four obsolete fixture
expectations failed, zero skips. Both strengthened heap-oracle flag variants
passed, including live backing, distinct second mutation/readback, true owned
non-Copy join and exactly-once final free observations.

That batch has **no harness test receipt**: tracked report documentation changed
during execution and the harness explicitly withheld it. Production/test hashes
stayed frozen for that run. This report uses its retained raw per-test outcomes
with explicit focused reconciliation; it does not relabel the batch as green,
claim a terminal receipt or claim a fresh all-green broad run.

The corrected source-rejection fixtures now assert single located binding
SEM202/SEM207 diagnostics. The source-admitted HIR/MIR agreement rows remain,
and the added forged immutable HV capsule independently requires HIR086 after
flipping exactly one local's mutability. This preserves independent phase
admission rather than weakening it to accommodate earlier source rejection.
The two corpus changes update only diagnostic IDs/locations to the established
invalid borrowed-transfer owner; the programs and rejection contract remain.

Independently read both correction TRXs:

- `.buk/test-results/a6e212bee16f45648ba58ed624b4690a/k3nig_NULLPTRXDE_2026-10-05_19_03_47_net10.0.trx`: 50/50 passed, zero skips, comprising all 49 corrected SharedDowngrade rows and the exact Take corpus case. The forged immutable-holder HIR086 check passed.
- `.buk/test-results/493b8cf09588415dbfc9983b99ebe9c8/k3nig_NULLPTRXDE_2026-10-05_19_06_36_net10.0.trx`: the exact failure corpus case passed, 1/1, zero skips.

Replacing the 48 old SharedDowngrade rows and two old corpus expectations with
49 corrected rows and two corrected corpus results yields 5,723 effective
passing test cases from preserved and focused evidence. This is a reconciled
coverage count, not the result of one 5,723-test invocation. No production
behavior changed during those fixture corrections, so broad native/ownership
results are not invalidated by them.

The raw final store has 2,893 cases: 2,788 ok, two wrong-diagnostic oracle rows,
54 unsupported and 49 preserved known failures; zero wrong code, unmarked
internal/tool errors or stale marks. The two corrected matrix expectations
were reexecuted in final-expectation-corrections, 2/2 ok on the same compiler.
For each, independently compared its outcome object to the broad store after
removing only timing: they are identical. Thus the effective final store is
2,790 ok plus the same 54 unsupported/49 preserved known failures, with no
unresolved wrong-diagnostic row. No runtime result is fabricated or changed
by this reconciliation.

Final-evidence.json has SHA-256
`dbc379a015de0c479bc76ed110529b20ba66da108693428d1711f0166d0c0641` and accurately
records this composition and receipt limitation. Final format evidence reports
Fantomas source and test checks both exit zero. No extra execution was requested
or performed by this reviewer. The documented scope exclusions and Windows,
source-available package evidence limits remain explicit. Subsequent inert
report/status/README/PR documentation does not strengthen these claims.
