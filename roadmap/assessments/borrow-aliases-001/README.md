# BORROW-ALIASES-001 evidence

Implemented in this PR; owner review and merge remain pending. Base:
`5eb4d89f9b1ebda4959ce70f5b201472cfc86b79`. No main push, merge or next slice.

## Owning repair

HIR's canonical collector reads authenticated builtin application identities
when lowering has no materialized token definition. It seeds untaken held
write tokens from owned holders and forwards loans through aliases and every
live arm of a borrowed match result. Non-returning arms yield no descriptor.
The invocation-local query freezes applications and Never facts with its
existing catalogs; ordinary expression inventory uses HirFacts.

PatternBinding preserves source borrowed disposition and rejects mixed owning
and borrowed joins with SEM207. BodyBinding uses tokenRootedWrite for immutable
root assignment: a direct token may write its referent, while shared access to
an immutable containing value stays downgraded. The named wrapper/defer now
receives source SEM202 before malformed capture HIR.

MIR lowering keeps implicit loan handoffs non-retiring and continues retiring
owners. Independent MIR admission forwards borrowed write-token results through
existing relation checks; actual illegal retirement still reaches MIR032.
MirCleanupVerification and its MIR056 mixed owning-store rule remain unchanged.
No primitive, alternate borrow analysis, weakened verifier or widened allowance
was added. Every affected previously oversized function shrinks.

## Executed outcomes

| Contract | Observation/evidence |
| --- | --- |
| Six named aliases/joins/returned-view positives | All execute actual mutation/readback at 42 in final store; cases in manifest |
| Immutable-wrapper defer | Located SEM202@11:214 in matrix, @12:214 in corpus; no HIR004 |
| Both distinct nested alternatives and last-use reborrow | Selected value 42, other 7, distinct second write 11 read back; both flags |
| Diverging sibling | Supported trap arm contributes no live result; execute 42 |
| Overlap, immutable downgrade, Take/store escape, mixed join | Source SEM202 or SEM207 as declared; later uses keep conflicts live |
| Returned-view caller conflict | SEM202 before later item read |
| Live writers and defer | Two conflicting closures and live alias/holder writes rejected; pending-defer overlap rejected; accepted defer mutates backing after scope exit |
| Generic published library/capsule, source available | Both alternatives select and mutate the right backing at 42; separate consumer |
| Ordinary CI | All 21 new corpus cases pass, including generic single-package twin |
| Heap backing and true owned non-Copy result | Both native flags: selected 42 / other 7 / second 11; frees=0 while owners live, each of 3 tags freed once afterwards, no duplicate or unknown frees |
| Semantic cleanup | New heap oracle requires count 0; existing #48 Resource controls independently prove registered cleanup |
| Independent admission | Valid HIR/MIR aliases; injected borrowed retirement HIR027; forged immutable-holder field write HIR086; existing MIR032/MIR056 malformed controls pass |
| Direct token Look writes and legal live writer | Existing SharedDowngrade, NativeCallable and defer siblings remain green |

## Bounded final verification

One [combined filter](final-filter.txt) executed the whole 3525-case corpus and
2197 other tests, including every requested changed-owner and preservation
class. The raw 5722-test batch passed 5718 with four obsolete phase expectations:
two SharedDowngrade rows and two existing corpus guardrails now reject earlier
at their source owner. Production and other tests remained frozen.

The harness withheld that batch's test receipt because review reports changed
during execution. Its raw TRX is preserved; it is not represented as a green
invocation or an issued receipt. After stopping report writes, the affected
SharedDowngrade class and exact corpus cases were corrected and executed:
50/50 (49 SharedDowngrade plus consumer-take) and 1/1 (consumer-failure), zero
skips, both with harness test evidence. The new forged-HIR test preserves the
independent immutable-holder admission check.

Retained unchanged passing rows plus these focused replacements establish
5723 effective passing scenarios: 5722 - 48 old SharedDowngrade rows - 2 corpus
failures + 49 corrected SharedDowngrade rows + 2 corrected corpus rows. This is
a reconciled result, not a claim of another combined invocation. No full suite
or generated triples were run.

| Check | Final disposition |
| --- | --- |
| Release build | Passed, zero warnings/errors; compiler unchanged by expectation corrections |
| Named owner classes | BindingHir46, MirVerifier124, MirAsync28, RuntimeCancellation12, FactProducerGate28, SemanticClosure45, ClosureContext53, BlockClosure38, NativeCallable63 all passed; SharedDowngrade corrected49/49 |
| Matrix store | 2893 cases: reconciled 2790 ok, 54 unsupported, 49 preserved known failures; zero wrong code, unexpected internal/tool failures or stale marks |
| Diagnostic oracle corrections | Raw store's only 2 mismatches reexecuted 2/2 ok; semantic outcomes exactly match the original store |
| Snapshot/comparison | 3077 matched base IDs, 18 changed records, no lost acceptance/new internal/tool error |
| Format | Passed before review and after correction; final format -Check |
| Structure/diff | truth, locks, scalars and diff checks recorded after final documentation |

The [18 records](comparison.json) are independently judged by all three reviews:
11 internal failures become supported acceptances executing 42 (including the
historical vt02b Look-holder Count-only probe); three become SEM207 for mixed
joins or borrowed Take/store, two become SEM202 for authority/liveness, and two
SEM202 guardrails become earlier SEM207 ownership rejection. The snapshot has
1191 accepted, 1875 rejected and 11 preserved internal outcomes. Every new
acceptance is individually justified in the semantic report.

## Exact evidence identity

| Identity | Value |
| --- | --- |
| Base compiler assembly digest | 1bc0245ee904689162bde656493269b27ef33caa1b4bfd20be614f1eb6889dab |
| Candidate compiler assembly digest | 9098660ab4ff6e0d7e75f1659ea3f1e6f188e31cc0245cbb952ec0f4300423f3 |
| Final corrected reviewed tree | 8987f815a47ab6a30ace163d7548bc2ffbca41a9 |
| Combined base snapshot SHA256 | f7a39dd32419e55cca85a8890c8e8aa8d42a43484e523998c1f836e5d4218ab2 |
| Candidate snapshot SHA256 | 290d87b50925c5e06077ab28c43b41e9ab09b1ab69a751b37a5a2616668b6040 |

The base was built once and copied before edits. Its fresh snapshot 3063 and
copied-base supplement 14 share identical assembly hashes. The replacement
Never (1 case) and strengthened branch (2 cases) supplements replace their superseded records
explicitly, retaining original metadata and all original 3063 records.
Supplement sourceChanges: true describes the checkout, not a rebuilt base.
#48's reviewed/merged trees both equal 30b8408094d28c8e4a43b5f2291d01f85ba30773,
but its historical assembly digest differs, so its snapshot was not relabelled.

[Verified content](verified-content.json) binds every changed production/test
file. [Final evidence](final-evidence.json) preserves counts, exact snapshot
hashes, raw batch limitation, focused receipts and reconciliation. The final
snapshot predates only two oracle-header edits (SEM202→SEM207, equal length);
bodies and positions are identical and the two actual outputs were reexecuted
and compared exactly. Production hashes are unchanged. Subsequent review/status
and report additions are documentation only.

Raw evidence remains under
`F:/Buk-worktrees/borrow-aliases-001/.buk/reviews/borrow-aliases-001/` and
`.buk/test-results/`. Broad TRX: b7e675f2f8324363925b8955d407024b;
focused TRX: a6e212bee16f45648ba58ed624b4690a and 493b8cf09588415dbfc9983b99ebe9c8.

## Independent reviews

Three GPT-6.1 Sol reviewers independently covered spec-alignment,
strategic-maintainability and test-adequacy within their assigned surfaces:
[semantics](semantic-review.md), [architecture](architecture-review.md),
[outcomes](outcomes-review.md). Architecture AR1 (oversized binder growth) and
outcomes O1 (symmetric branch assertions/second-write observation) were fixed
and rechecked. Final audits found no unresolved confirmed blocker and inspected
all 18 changes independently. Computed harness tier is B; the owner-required
three-reviewer C workflow was applied.

## Remaining limits

All native evidence is Windows evidence. The separate published library/capsule
consumer has library source available; artifact-only/source-hidden harness
qualification remains BORROW-EVIDENCE-001. The slice's BA10, reassignment,
precision, callable/failure-edge and other exclusions remain. The unrelated
typed-Never admission issue is recorded once with reproducer, owner and P3 in
[unrelated findings](unrelated-findings.md). General semantic choices were not
changed; this repairs consistency under BA10, OD2b and BF-G4A.
