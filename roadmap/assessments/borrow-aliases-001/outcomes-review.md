# BORROW-ALIASES-001 independent outcomes review

Reviewer: tests and observable outcomes subagent. Base commit:
`5eb4d89f9b1ebda4959ce70f5b201472cfc86b79`; initially assigned staged tree:
`75f5b8c4be13f7a523e610597ccaefe73d99ccfc`.
Read-only inspection of production and tests; this report and reviewer scratch
are the only reviewer writes. No compiler, build or test execution was run by
this reviewer. Saved writer evidence was inspected independently.

Disposition: **BLOCKED on O1 assertions; terminal evidence audit pending.**
No production semantic defect is confirmed within this review surface.
Other reviewers' results are not used as clearance.

Latest disposition: **CLEAR**, as established by the final audit appended below.
The initial disposition and intervening findings remain historical records.

## Blocking finding

**O1, P2: nested and generic branch assertions can pass for the wrong arm, and
the second reborrow has no observed write.**
`tests/borrow-matrix/aliases/nested-both-arms-last-use.buk:18` returns
`actual + other - 7`; selected=7/unselected=42 still returns 42. Its
`W(h.Pair.Left)` has no subsequent observation and writes the same 42 already
present on the true branch. `aliases/published-generic/main.buk:13` and
`tests/corpus/run/borrow-aliases/generic-join.buk:19` likewise sum both arrays,
so selecting the wrong array still passes. The corpus nested twin has the same
oracle. These fixtures execute the repaired paths but do not establish their
claimed exact selected-arm and second-write outcomes.

The native heap theory independently checks selected=42 and unselected=7 on
both flags and is sound evidence for its direct-field path. It does not cover
the nested projection or generic published specialization paths. Under
`development/testing-strategy.md`'s assertions rule, each such claimed outcome
needs an observable assertion. Repair owner: the existing finite matrix/corpus
fixtures. Add explicit selected/unselected checks and a distinct second write
with readback; mirror the corpus twins. Queue only their focused executions and
refresh their preserved-base supplement provenance before the final comparison.

## Spec-alignment

Read the supplied exact prompt and Sol PR contract, AGENTS/CONTEXT, the slice
and manifest, BORROW-FIX-ROUND hard rules, #48 README/semantic review and its
remaining limits, BA10/OD2b/BF-G4A, language ownership/borrowing/control-patterns/
callables, relevant capability and architecture rows, source/greenfield/review
standards and corpus/matrix instructions.

The independent finite matrix is:

| Requirement | Inspected cases and oracle | Present status |
| --- | --- | --- |
| Six required aliases/results | The three small1 and three cleanup named fixtures plus corpus twins; actual W/item writes and return readback | repaired-seven executes each at 42 |
| Shared immutable wrapper defer | Existing defer-let-wrap-token-field and positioned corpus twin | SEM202 at 12:214 in saved seven; no HIR004 |
| Distinct alternatives/nested projection | nested-both-arms-last-use runs true/false over h.Pair.Left/Right | O1 assertion gap |
| Non-producing arm | never-arm-result uses supported trap beside borrowed field | boundaries-2 executes 42 |
| Loan ends, second reborrow | nested fixture observes alias then accesses holder again | admission shown; second write needs O1 readback |
| Still-live holder/alias overlap | overlapping-holder-use, alias/holder-write-live-closure | later W(s) or writer() makes loan liveness real; SEM202 |
| Returned loan caller conflict | returned-view-caller-conflict writes guard before later item read | SEM202 at holder write |
| No authority upgrade | immutable-join-downgrade and named wrapper | shared-holder access rejected SEM202 |
| No ownership escape | take-join-alias, store-join-alias | SEM207 at illegal transfer/aggregate value |
| Mixed owning/lent join restriction | mixed-result, borrowed h.S versus fresh b token | SEM207 at match |
| One live writer/direct Look write | existing defer-alias/func-closure-mutview-local-valid, defer-look-mutview-param-valid and scoped counterpart | final snapshot preservation audit pending |
| Two live writers | two-live-closures | later first()/second() pin liveness; two SEM202 diagnostics |
| Pending defer conflict | write-before-pending-defer | scope-end W(s) keeps pending capture live; SEM202 |
| Actual deferred mutation | match-alias-defer | nested scope exits before a[0] return; executes 42 |
| Generic and separate package | generic-join corpus; published-generic Lib.Pick capsule and consumer | boundaries-2 executes package at 42; O1 oracle gap |
| True owner and backing balance | RuntimeCancellation token join theory true/false | two native variants pass; tags 1/2/3 finally exactly once |
| Independent invalid HIR | BindingHir held token alias theory | valid seed lowers/admitted MIR; retiring alias mutation requires HIR027; 46/46 corrected class |
| Independent invalid MIR/#48 controls | MirVerifier borrowed-storage transfer/mixed-store theory, RuntimeCancellation and MirAsync controls | intended MIR032/MIR056 verified by existing assertions; final batch pending |

PatternBinding/BodyBinding produce source borrowing; HirBorrowedFacts computes
the canonical fixed point from contextual types, patterns, stores and live join
arms; MirLowering keeps implicit lent handoffs non-retiring; independent MIR
flow/cleanup admission retains explicit-transfer and mixed-store rejection.
The tests exercise ordinary source and those independent phase boundaries.
Direct-token referent authority is distinct from descriptor transfer, and the
shared-holder negative never regains write through forwarding/capture.

The typed-Never admission finding is recorded separately with its reproducer;
the supported trap neighbor does not claim general Never-arm support. The
source-present published-library naming is accurate despite the harness's
`source-free` kind spelling. Artifact-only/source-hidden qualification is
explicitly excluded; no evidence here establishes it.

## Strategic-maintainability

The changed tests reuse corpus discovery, existing matrix tooling, the native
allocation fixture and existing independent IR admission. No test-specific
production intrinsic, alternate analysis or dependency is added. The production
diff routes aliases/results through the existing borrowed-fact owner and keeps
true ownership retirement separate. A narrow assertion repair is sufficient
for O1; no extra feature cross-product or broad rerun is needed.

F# standards apply to edited compiler/tests, and Buk standards to matrix/corpus
and embedded native Buk. Fixtures use ordinary name-first declarations and
visible Change/Take, without ownership wrappers or explicit relation workarounds.
Native unsafe FFI observes allocation effects; it does not supply a compiler
acceptance workaround. Std source/skill are not triggered because no lib/ or
public Std API is edited. Ponytail minimal-owner/reuse guidance was applied.

## Test-adequacy and evidence inspection

The heap theory's C oracle tags each independently owned allocation, tracks
every release, detects duplicate/unknown release and requires every tag exist
once. Run checks frees(1/2/3)=0 while the original arrays and true owned Storage
result live. Main checks frees(1/2/3)=1 after Run returns, rejects allocation
errors and duplicate frees, and requires cleanup_count=0. This establishes
primitive backing balance, not semantic cleanup; #48's separate Resource
controls establish registered cleanup. Both flags assert actual=42/other=7.
The control creates and returns a genuinely owned non-Copy Storage containing
OwnedArray; an alias cannot discharge its final obligation.

The new HIR malformed-state test starts from independently verified HIR that
also lowers and admits MIR. It makes the first real alias mutable, injects a
retiring transfer back into that alias, proves injection occurred and requires
HIR027. Existing MIR tests inject explicit borrowed retirement or a fresh owned
store into a borrowed alias and require MIR032 or MIR056 respectively. Failures
from unrelated parser errors or arbitrary exits do not satisfy these oracles.

Read saved base-seven/repaired-seven/boundaries-2 results. Base seven reproduce
six MIR032 and the wrapper HIR004. Repaired seven contain six native exits 42
and one located SEM202 at 12:214; their stale-known-failure classifications
predate removal of old marks and are **not terminal clearance**. Boundaries-2
has 14 ok, zero other classes. Corpus fail twins pin diagnostic multisets and
positions, including two distinct SEM202 expectations for two-live-closures;
matrix negative positions shift by the corpus header's added lines as expected.
Corpus's required exact multiset behavior still needs the final batch result.

Saved TRX 16f4236581524324b9607cd169136e3c is 109/111: both heap variants pass,
two HIR fixture assertions fail. Saved 708e82ee250a48f395dbf2a03ede85dd is 46/46
after the fixture correction. Earlier failed logs remain failed evidence, not
clearance. The native result is Windows evidence. The combined final filter
includes all ten named classes and RuntimeCancellation/MirAsync preservation
controls without separate duplicate class invocations.

## Baseline identity and pending terminal audit

Base compiler digest is
`1bc0245ee904689162bde656493269b27ef33caa1b4bfd20be614f1eb6889dab`.
Independently hashed all eight preserved compiler assemblies: every file equals
the base snapshot entry. Fresh base-snapshot has 3063 cases; supplement has 14;
the replacement trap/Never supplement has one. All three use that exact compiler
digest. Combined-base has 3077 unique IDs, retains every original 3063 record
unchanged, records supplement paths/engine identity and explicitly replaces the
superseded typed-Never case. Supplement sourceChanges=true records the checkout,
not a rebuilt base. Old #48 assembly identity is not relabelled.

Terminal completion is still pending: corrected O1 fixture outcomes and baseline
provenance; exact final compiler and source/test hashes; combined final TRX;
whole store classifications; candidate snapshot matching the complete combined
baseline; independent inspection of **every** changed record, diagnostic family,
new acceptance and comparison classification. No passing focused batch or known
failure mark can substitute for that audit. Later docs-only changes may preserve
runtime evidence only when the bound production/test hashes remain identical.

## Standards acknowledgement

SHA-256, paths relative to F:/Buk-worktrees/borrow-aliases-001:

| Read/applied standard | Hash |
| --- | --- |
| development/fsharp-code-standards.md | 8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a |
| development/buk-code-standards.md | 2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205 |
| development/testing-strategy.md | f391f06a65e96d1d76d15a1c20a7e39fd27a67dd854ee736857166abcf7f969f |
| development/greenfield-rules.md | 6599f3026ee326e7936ac809f80a6725ea1fcbd11c583e972820eb623e25129d |
| development/review-language-policy.md | 6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953 |
| tests/corpus/README.md | 16e87fe426fa938807a2a95150206e8cc0daece3cc63c008aa10c25d09804e9c |
| tests/borrow-matrix/README.md | 6cf1c7828a108b659166d39efe3a70e29ba572576ffc5715e017d4e846429fa5 |

The exact initially inspected production/test and contract hashes are retained
in reviewer scratch; final corrected hashes will supersede affected fixture rows
when rechecked. Optional improvements: none beyond the required O1 correction.

## O1 correction recheck

The original report above is preserved as the initial review record. The writer
corrected both nested twins, published-generic/main and generic-join corpus to
require actual=42 and other=7 before returning actual. Nested and native heap
fixtures now use W(s,value), write the distinct second value 11 through the
holder after the first alias's last use, and observe Head(holder.Left)=11.
Both flags execute. Main's combined arithmetic now combines only checked
success 42 or failure 1; wrong selected-arm values or an omitted second write
cannot produce expected 42. O1's **source/assertion correction is clear**.

The correction preserves loan sequencing: actual/other are scalar snapshots,
the first alias has no later use at the second write, and the holder readback
occurs afterward. Native final free/count checks are unchanged. The extracted
PatternBinding.borrowedValue/publishMatchResult preserves the inspected
classification/publication behavior; no new outcomes gap was found in its
immediate consequences.

Inspected corrected-runtime TRX
`.buk/test-results/6a0dfcc6ee4e4350b895170ad93fb9a3/`: 111/111, zero failures or
skips; both corrected native flag variants pass. Preserved-base
base-branch-supplement contains two MIR032 outcomes, compiler digest identical
to the recorded base. Its copied nested source, package main and library source
match current files exactly by SHA-256. This records failing-before evidence for
the exact corrected matrix inputs; old supplement records remain historical.

Corrected nested/package/corpus runtime outcomes and recomposed baseline still
await the authorized final batch/store and comparison. O1's execution
disposition and terminal clearance remain pending those results. No additional
confirmed blocker was found in this bounded recheck.

### O1 execution disposition

**O1 closed. Current disposition: no confirmed blocker; terminal audit pending.**
Independently read boundaries-3/results.json: all 14 cases are ok, including
corrected nested and published-generic actual exits 42. Compiler digest is
`9098660ab4ff6e0d7e75f1659ea3f1e6f188e31cc0245cbb952ec0f4300423f3`.
The mirrored corpus bodies contain the same corrected guards; their ordinary CI
results remain part of the impending final combined batch. The corrected native
theory's two flag variants are both in the 111/111 zero-skip TRX above.

Recomposed combined-base again has exactly 3077 unique records; independently
compared all original 3063 records and none changed. Supplement provenance
records the two revised branch IDs and exact preserved-base digest explicitly.
Revised nested/package source copies were checked byte-identical to current
inputs. Reviewed correction candidate tree is
`98c0502db20d0ec59e820dba7f537107e97934f4`; final content identity is bound by
verified-content.json and will be checked again with terminal evidence.

## Final independent audit

**CLEAR for tests and observable outcomes, spec-alignment,
strategic-maintainability and test-adequacy within this reviewed surface.**
O1 is closed; no unresolved confirmed blocker remains. Final corrected review
tree: `8987f815a47ab6a30ace163d7548bc2ffbca41a9`. The final production/test
content is bound by the 58 entries in verified-content.json: every current
SHA-256 independently matches. Later report/status/PR documentation does not
alter that reviewed production/test identity.

### Executed evidence and reconciliation

Read the completed ladder-final tests/store/snapshot/compare/summary, the raw
TRX and both focused correction TRX files, final-expectation-corrections,
comparison.json and final-evidence.json. The broad invocation is **not** claimed
as a single green invocation: it executed 5722 tests, with 5718 passes, four
obsolete assertions and zero skips. The harness withheld a test receipt because
report documentation changed during execution; production/test inputs remained
frozen. That refusal remains explicit and is not represented as a receipt.

The four failures were two SharedDowngrade tests expecting source-invalid bodies
to reach HIR, and two corpus guardrails expecting SEM202 instead of the earlier
borrowed-transfer SEM207. Only affected test fixtures/expectations changed:
the two source-invalid bodies now assert a single located binding diagnostic;
a valid mutable-holder HIR seed is changed to immutable and marked as an imported
capsule, with exactly one injection and independent HIR086 rejection. The two
corpus headers pin SEM207 at 10:140 and 11:125. Their bodies are unchanged.

The first focused receipt/TRX is 50/50: 49 current SharedDowngrade rows and the
consumer-take corpus case. Independent inspection caught that the initial filter
did not execute consumer-failure; the additional 1/1 receipt/TRX explicitly
executes that exact CorpusTests0 case. Both corrections have zero skips. Thus
the final effective passing test population is **5723**, independently counted:
5722 original - 48 superseded SharedDowngrade rows - 2 obsolete corpus rows +
49 corrected SharedDowngrade rows + 2 corrected corpus rows. Equivalently,
5718 original passes - 46 superseded passing SharedDowngrade rows + 49 current
passing rows + 2 corrected corpus passes = 5723. This is reconciled coverage
across the preserved broad run and focused corrections.

All 21 new borrow-aliases corpus cases passed in the raw broad batch, including
positioned negative multisets and corrected nested/generic positive assertions.
Required class coverage was actually present: BindingHir 46, BlockClosure 38,
BorrowRelationNative 63, BorrowRelation 105, ClosureContext 53, MirAsync 28,
MirBorrow 41, MirVerifier 124, NativeCallable 63, RuntimeCancellation 12 and
SemanticClosure 45. SharedDowngrade's final 49 rows are the focused corrected
population. New valid-seed/malformed HIR tests, MIR032/MIR056 injections, both
native heap alias/true-owner variants and #48 normal/cancellation controls pass.
Direct-token closure/defer positives remain accepted and execute their stated
42/7 outcomes in the final store.

Raw store: 2893 cases, 2788 ok, two wrong-diagnostic expectation rows, 54
unsupported and 49 preserved known failures. The two corrected matrix headers
were reexecuted together: 2/2 ok, same compiler digest, and diagnostics/kind/exit
identical to the original whole-store observations. Only elapsed timing differs.
Reconciled store: **2790 ok, 54 unsupported, 49 known failures**, 2893 total;
zero wrong code, internal/tool error or stale mark. The raw expectation failures
remain preserved; this is not a claim that the original whole-store report was
all green. Build reuse and final format check passed.

### Every changed snapshot record

Independently compared the complete before/after objects, not just verdict IDs.
Exactly 3077 unique IDs match, with no new or missing record; source scopes,
selection and seed also match. Exactly 18 records differ. comparison.json has
all 18 unique records and its before/after objects match their source snapshots
exactly. No accepted program is lost, no accepted exit changes, and no new
internal/tool outcome appears. Candidate totals are 1191 accepted, 1875 rejected
and 11 preserved internal outcomes; preserved limitations are not called fixes.

| Changed record | Independent outcome/contract classification |
| --- | --- |
| backlog vt02b-match-select-look-field-token | Internal to accepted 42: the borrowed join forwards a shared holder token; Count observes descriptor length, not write authority or ownership. The array length supplies the observed 42. This does not establish demand-sensitive BA10 payload precision. |
| aliases/match-alias-defer | Internal to accepted 42: lent match result survives until scope-end deferred W; the later array read observes the actual deferred mutation. |
| aliases/nested-both-arms-last-use | Internal to accepted 42: both flags, nested projection, selected 42/unselected 7 and distinct second write 11 are asserted. |
| aliases/never-arm-result | Internal to accepted 42: supported trap arm contributes no live descriptor; the producing arm lends the field token. |
| aliases/published-generic | Internal to accepted 42: generic Change holder result relation retains the loan; both package-consumer alternatives assert selected and unselected values. Library source remains available. |
| cleanup/c03-var-holder-is-token-let-alias-look | Internal to accepted 42: var-holder untaken token binding and let alias lend referent access without acquiring descriptor ownership. |
| cleanup/u02-take-holder-is-token-let-alias-look | Internal to accepted 42: Take owns the holder payload, while its untaken field pattern/alias remains lent. |
| cleanup/u03-var-holder-is-token-var-alias-look | Internal to accepted 42: var alias does not transfer descriptor ownership; W mutates the actual array. |
| small1/arm-change-mutview-field-return | Internal to accepted 42: Change-holder lent result is returned under the existing relation contract, then caller writes/reads it before holder reuse. Caller-conflict neighbor remains rejected. |
| small1/arm-change-view-struct-token-let | Internal to accepted 42: Change view-struct field token selected into a local remains borrowed. |
| small1/arm-owned-mutspan-field-let | Internal to accepted 42: local owned holder's projected token is lent; holder remains usable after the alias's last use. |
| aliases/mixed-result | Internal to SEM207 at 9:13: borrowed h.S and fresh owned token cannot share one unsupported mixed-disposition result. |
| aliases/store-join-alias | Internal to SEM207 at 9:31: lent result cannot enter an owning aggregate. |
| aliases/take-join-alias | Internal to SEM207 at 10:14: explicit Take cannot retire the borrowed descriptor. |
| aliases/write-before-pending-defer | Internal to SEM202 at 9:7: pending deferred use keeps s's loan live when h is written. |
| defer-alias/defer-let-wrap-token-field | HIR004 to SEM202 at 11:214: immutable containing root offers shared authority; source assignment is rejected before malformed capture HIR. Corpus position is 12:214. |
| g4b2d-guards/consumer-failure-lent | SEM202 to SEM207 at unchanged 9:140: failure attempts to transfer an already borrowed field alias; descriptor ownership fails at the source transfer owner. |
| g4b2d-guards/consumer-take-lent | SEM202 at 10:118 to SEM207 at 10:125: the diagnostic now names the Take operand that attempts borrowed ownership transfer. The program remains rejected. |

The SEM207 families are invalid descriptor transfer/mixed result restrictions;
SEM202 families are referent authority/liveness conflicts. Earlier source
diagnostics strengthen phase location without weakening independent admission.
No changed record is an unsupported new acceptance or concealed known failure.

### Exact final identities

Base commit remains `5eb4d89f9b1ebda4959ce70f5b201472cfc86b79`.
Preserved base assembly digest:
`1bc0245ee904689162bde656493269b27ef33caa1b4bfd20be614f1eb6889dab`.
Candidate assembly digest:
`9098660ab4ff6e0d7e75f1659ea3f1e6f188e31cc0245cbb952ec0f4300423f3`.
All eight current candidate DLLs independently match snapshot entries; all eight
preserved base DLLs match their original snapshot entries. Exact-input supplements
retain the original engine metadata and base digest; original 3063 records are
unchanged in the composed 3077-record baseline.

| Evidence | SHA-256 |
| --- | --- |
| combined-base.json | f7a39dd32419e55cca85a8890c8e8aa8d42a43484e523998c1f836e5d4218ab2 |
| ladder-final/snapshot/snapshot.json | 290d87b50925c5e06077ab28c43b41e9ab09b1ab69a751b37a5a2616668b6040 |
| verified-content.json | 63b55d818d21f0eda8c802aaedca2365af348cc6e648c9c3095c3353b4c36ffe |
| comparison.json | 0a5afcc7775575e8af971afa8f2c7854fa9c1cf27c9412c19b8a576241d533b1 |
| final-evidence.json | dbc379a015de0c479bc76ed110529b20ba66da108693428d1711f0166d0c0641 |
| broad TRX b7e675f2f8324363925b8955d407024b | 95b2c6b47944c715c44a9c54652175b727f230098798e9af0207df6adc94060a |
| correction TRX a6e212bee16f45648ba58ed624b4690a | 1b23e83f16ab8fb6268a73c6cf1ec911b14b5be85c29a9cf19638bc7f4bea65f |
| correction TRX 493b8cf09588415dbfc9983b99ebe9c8 | f5777d8001f4a0147732a6bcbea5abcdaa59cf69f69ecbae925c6728b8a77f01 |

The assigned review surface is complete. Limits remain explicit: Windows native
evidence, source-present published library/capsule consumer, preserved existing
unsupported/known/internal outcomes, and the slice exclusions. No full-suite or
artifact-only qualification is inferred. No further broad execution was requested
or performed by this reviewer.
