# Finite supported-borrow-core requirement table — 6 October 2026

Base is PR59 `915bc76fc9dcd1ad78703fe5197178ee92ba55c2`, tree
`89f3773ef23506935a2666e1898ebd2663179a08`. Accepted design, current admission
and executed effects remain distinct. The original eight objectives below are
not replaced by a count of PRs. Referenced prerequisite assessments preserve
their exact compiler, inputs, composite runs and review identities.

| Requirement | Owning mechanism / merged commit | Exact evidence and disposition |
| --- | --- | --- |
| 1. Change replacement cancellation and borrowed-owner cleanup | reclaim selection / PatternBinding; PR48 `5eb4d89f9b1ebda4959ce70f5b201472cfc86b79` | `borrow-cleanup-001/README.md`: duplicate-free detector71 becomes42; tagged old/replacement/callee allocation identities released once. `RuntimeCancellationTests.Change replacement has one final caller owner on completion and cancellation` reused freshly below. Callee pending-Yield construction is MIR-only, not native cancellation evidence. |
| 2. Match-result aliases, cleanup aliases and immutable-holder defer | alias/transfer/capture owners; PR49 `14654d0b5e67caa56f877444ff30302c48983989` | `borrow-aliases-001/final-evidence.json`: 18 exact changes, 11 accepted42, no lost acceptance. 5,723 final covered scenarios is composite evidence after four corrected expectations, not one green invocation. OD2b direct-token/shared-holder distinction preserved. |
| 3. Typed callable, Scope outcome, MapError and Never handoff | CallableContract, semantic Never, Scope binding, LLVM rebuilding; PR50 `6bf9876e04b06ff6e129b183cb1d33b5995abfc1` | `borrow-typed-edges-001`: 14 intended changes over3,087; 5,899/5,900 plus corrected Never header1/1. Fresh native MapError composition below observes values, conversions and cleanup. Scope MustDrop capture and linkage are excluded facilities. |
| 4. Existing Copy shared-result relations and bounded census | MirRelationInference/SummaryScheduler/BorrowClassifier; PR51 `01708438570c44188594bab95bc748b27fd626f0` | `borrow-relation-completion-001/evidence.json`: RR14=42, RR15a old42/new1=>43; Box/List live backing and reclaim; source-deleted Get/Swap=85; changed semantic input fresh/retained relation-proof invalidation. 6,044/6,044 plus discriminator1/1. Failure-root/item precision/nested storage remain deferred. |
| Required Box-element split | checked payload place / materialization; PR52 `cb8b4891735f9141e6fdc45da104b3572bfddeb2` | `borrow-box-element-access-001`: actual array/field Get reads, both backing sources, mutation/drop negatives, once-only native release, source-deleted consumer; 248 focused,6,295 final passing. Nested Box storage is separate. |
| Required opaque-admission split | InferredBorrowOrigin/BorrowExports; PR53 `57c69dd8975c842788823fd19bf70d53260432e1` | `borrow-opaque-admission-001`: six internals become located Unsupported SEM410; no new/lost acceptance; reducible artifact consumer43. Irreducible mixed authority on one public path is still unsupported. |
| 5. Canonical matrix/genuine artifact evidence and finite generator forms | PR54 `844ff93f507c192d6fff60a7740bec57b486254d` | `borrow-evidence-001`: canonical v2 judge, enforced comparison and source removal/import authentication. Eight artifact paths,162 finite forms,12 named exclusions,5,550 passing focused batch. Raw whole32 disagreements correctly refused. No judge changes in qualification. |
| 6. Independent ownership admission / bounded classifiers | MirCleanupVerification, BorrowPlaces, canonical operands; PR55 `08b34f0064101f3393547bc4c1659326fc80aba9` | `borrow-owner-integrity-001`: copied-owner malformed MIR056 distinguished from availability MIR032; Result-to-Option carrier correction;5,863 passing batch. CS17/RR33/RR36 controls close their exact surfaces only. |
| 7. Located diagnostics / ce01 and i01 admission | source origins, conditional advice, BodyBinding; PR56 `31043166a1e78d624b212c4a3ba8056debcc6ca3` | `borrow-diagnostics-001/whole-dispositions.json`: ce01/i01 HIR027 to locatedSEM207, direct positive/negative neighbors; rr30b binding-retirementSEM117 retained. No repair is repeated here. |
| Required CS15/18/19/26/28 follow-up | shell access and canonical carrier/operand owners; PR57 `50b2396920a1473db36e40fa15c11174cfd71b37` | `borrow-structure-followup-001`: missing shell/inline accessMIR061, transferred heap valid; three missing reconstruction operandsMIR083 and proven neighbors; CS18/19 deliberate different domains.286 focused/6,333 final passing; all33 historical verdicts unchanged. |
| Required G6 use-construction prerequisite | BodyBinding use/return and HIR cleanup normalization; PR58 `1d20226dfbb4e2c145d0767c886f178c5ac16ac0` | `borrow-use-construction-001`: original nested/use-match valid42/142; active-use wildcard returnSEM120. Nine admissions; native once-only cleanup; source-deleted149;5,800 passing. Raw G6a oldSEM171 body/oracle retained. EOF-only merged inputs use `normalizedPublicationSha256` from `whitespace-carry-over.json`, not relabelled execution hashes. |
| Required G4B2B aggregate prerequisite | nested initializer boundary and fresh projection sibling reclaim; PR59 `915bc76fc9dcd1ad78703fe5197178ee92ba55c2` | `borrow-aggregate-edges-001`: q6 and semicolon-only q5 MIR027 becomeSEM202 for live consumption; legal product/sum42. h1 MIR046 becomes42 with actual token mutation and unused List reclaimed before next statement. Product/sum counters3normal/3failure frees,6alloc balance; distinct opaque allocator origins; artifact42.48 reviewed changes:8 internals→42,3→source refusal,37 unchangedSEM351 with source witnesses. Two g2c known failures remain. |
| 8. Canonical reconciliation and supported-core qualification | this slice | Original no-Std i18 repaired through canonical ValueLayout policy; valid/negative siblings and artifact consumer. Individual33 historical and68 debt dispositions; canonical semantics corrected; final full suite/store/triples/artifact/native effects and three reviews recorded in README/evidence. Strict harness returns on reviewed merge under BA5/BA7/BA18. |

## Local umbrella residues

| Original family | Exact current evidence / disposition | Remaining owner |
| --- | --- | --- |
| G4B2B1 transitive iterator backing / consumed elements | PR51 Into-helper reads the actual element and rejects live backing mutation. Existing static borrowed iterator composition reads16/26 and ends caller borrow. This does not close opaque associated ItemRelation. | Associated-item/opaque iterator completion; rr15b/d retainedSEM202. |
| G4B2B2 nested product/sum initializers | PR59 raw q6 and separately semicolon-modernized q5 exact controls; wrong syntaxSYN030 retained as raw history, body modernization alone reproducedMIR027 before repair. | Completed bounded boundary owner; opaque iterator facilities still separate. |
| G4B2B3 fresh projection / token reassignment | Finite census r05/c6 rejectSEM202, r03/f1SEM117, g09SEM207; p20/p24/j1/j2 execute42. PR59 own-noalloc open-slot derivative is locatedSEM309, not HIR051. | Mutable-view relation/precision remainder belongs to its explicit future owner; no new census. |
| G4B2B4 holder alias / sibling cleanup / closure admission | PR59 h1 actual-byte projection/reclaim, PR49 aliases, PR56 source admission; census j01/a4SEM125. | Remaining unsupported pattern/token precision under VIEW-TOKEN-EDGE-001; not a known in-scope internal. |
| G4B2B5/W05 whole-array alias | Current W05 negative and dead/heap neighbors retain safe loans; fixed whole-alias precision is still conservative. | BorrowTokenReach/PP-04 and borrowed-pattern precision. |
| G6A / G6C cleanup constructions | PR58 exact original three internals and native counters; PR48/49/50/59 runtime compositions/counters cover their named outcome families. | Remaining TG permutations in individual debt table; not claimed all possible cleanup paths. |
| G6B receiver/index/token APIs | f18 Range import and vt04 callback/Truncate corrected-source42 on both base and candidate. i13SEM124 and vw01–05 explicit fail-closed API/authority restrictions retained. | VIEW-WRITE-001, indexed-place and borrowed-pattern precision. |
| G8 classifier/ratchet | PR54 judge, PR55 authority/admission, PR57 five rows; current FactProducerGate scanner handles named/headless one-line arms, nesting paths and size spans. All historical allowlists retained. | 28CS/26TG individually reconciled in debt table; remaining structural debt is not a claim of total refactoring. |
| RR40 | BorrowCalls body-bearing empty access means no access; unavailable bodyless contracts use modes. Argument windows guard aliases independent of syntactic snapshot choice; ArgumentAuthority.lent shared; affine argument adapter supplies no facts. | Canonical borrow-solver/diagnostics corrected; f09 conservative carried scan remains FR08 precision work. |
| RR42 / BA15 | Latent Abandon check uses public completer with ready loan-carrying value; raw unpinned suspending frame remainsSEM349. | Genuine pending Operation containment is unavailable; future runtime must retain loans until terminal drain. No pending-Abandon runtime proof claimed. |

## Explicit feature boundary

Deferred: FR03/public failure-root relations; generic Send bounds; BA11/BA13;
associated-item, affine and borrowed-pattern precision; nested Box storage and
opaque iterator completion; stable escaping closure environments; Channel;
broader generic-interface/default/Self/opaque facilities. Their concrete probe
and owner records remain in historical/debt tables. CALLABLE-THUNK-LINK-001
owns the sole scheduled linkage exception LNK006. The orchestrator owns the
remaining live roadmap/status cleanup, inference anchors, linkage, review tiers
and subsequent MEMORY-SAFETY-003/features; none is started here.

The original RR45 and both generated `C=gcall,K=idfn` disagreements have one
queued durable owner:
[CALLABLE-RESULT-BACKING-001](../../slices/CALLABLE-RESULT-BACKING-001.md).
Its model exclusion does not implement the intended42/SEM202 behavior. The
live roadmap links this precision remainder without changing immediate order.
