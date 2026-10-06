# Supported borrow-core qualification — 6 October 2026

Implemented in this PR: the finite borrow fix round's supported-scope
qualification and the repair of
the legal no-Std StringView allocation internal. LLVM allocation sizing now
consumes `Codegen.ValueLayout.tryBuiltin` rather than a duplicate width table.
New OwnedArray and Box tests observe descriptor counts and distinct bytes;
live-backing mutation and escape still reject. No new primitive or admission
exception is introduced.

The final qualification results and exact identities are recorded in
[`evidence.json`](evidence.json). This is branch evidence; the independent
owner completion audit and merge establish whole closeout. Base is PR59
`915bc76fc9dcd1ad78703fe5197178ee92ba55c2`.

Three independent final reviews are clear within the declared supported scope;
their byte-identical reports and resolved findings are in the
[review index](reviews/README.md). Reports retain the identities they reviewed.
The final publication adds only these copies, this index and status wording;
each reviewer separately confirms that documentary delta against the published
tree in the retained exact-identity attestation. Execution identities do not
change, and no later runtime invocation or S3 receipt is implied.

## Executed qualification

Production compiler digest is
`319927f86a726c33defe4ffa6aec8d097c457792bef3691b3278871f57676934`
throughout the full suite and all final matrix execution. The one full suite
ran at `d4d9fe1a8e46cade5d573d85cdbb3f4c27d5624d`, tree
`187190fd62e7f8c93a95a0d6770c619355106ae6`. Whole/artifact/corrected scopes
retain their actual identities. Tooling correction `8de1eca44b57a8c1639d0dafa12d9cbf186f5f6d`,
tree `a3a74b34b39e17166cf1f474e891c0bcfb9a1053`, supplies the final generator
`bcdaf46239f22ddde76e27431c50c19b450e9f48a65f780de4192cbd6a7dcb1b`.
No production compiler code changed after the full suite. Final documentary
publication carry-over is recorded separately in
[`publication-carry-over.json`](publication-carry-over.json); execution hashes
are not relabelled as publication hashes.

| Scope | Actual result |
| --- | --- |
| One full-suite invocation | 7,570 executed: 7,566 passed, four failed, zero skipped; raw TRX/log retained |
| Exact architecture-pin, engine-directory and timeout-parity corrections | 40/40 passed, zero skipped |
| Generator boundary/determinism/triple-cell/finite-neighbor checks | 5/5 passed, zero skipped |
| Whole store plus three original probe directories and33 reconciled inputs | 3,288: 3,155 ok,60 unsupported,41 known,25 false rejections,7 wrong diagnostics; no unmarked internal/wrong-code/tool/missing/stale class |
| Original3,248 exact inputs against PR59 | One change: original i18 internal→42. Strict comparison correctly refuses the32 historical oracle disagreements |
| Original store3,064 exact inputs against PR59 | Strict pass; zero differences |
| New/corrected40 exact base supplements | Strict pass as39+1 exact scopes; five reviewed i18/layout repairs;35 unchanged outcomes |
| Planned triples/twins, seed1 | All6,060 ok:1,475 bases+4,585 twins; zero twin differences or unexpected classes |
| Triples exclusions | 1,255 unadmitted C×K×W cells and204 unavailable twins, each with a reason;12 newly excluded RR45 cells, prior midarg exclusion preserved |
| Genuine published artifacts | Nine: four consumer accepts (three43, new42), three consumer rejections, one producer rejection, one namedLNK006; strict exact comparison passes with one reviewed repair |
| Original S3 replay | 3,000 selected/completed, zero timeouts;2,954 ok,3 unsupported,41 known, one false rejection and one wrong diagnostic (RR45); remains a failed test |
| Retained admitted S3 subset | 2,998 exact unchanged records pass canonical oracle rejudgment; same snapshot on both sides, not a new S3 test or differential baseline |

Every original full-suite failure has a bounded disposition:

| Failure | Owning fact and correction |
| --- | --- |
| StructuralFingerprint sealed-root golden | PR56 added InstantiationOrigin=None to the complete generic root. Only that expected hash changed; four later hashes, complete-root/fresh/concurrent/forged-root checks remain. Focused class passed. |
| SyntheticOrigin exact producer count | PR56 added non-diagnostic SemanticInterfaceMethod metadata in ImportedDeclarations. Exact producer pin4→5 matches the merged owner; diagnostic filtering, zero-range guards and all other admissions remain. Focused class passed. |
| Fake-engine timeout parity | Loaded fixture's2-second infrastructure case timed out under the full run; the isolated exact parity test passed unchanged. Timeout limits, stop-after-timeouts and assertions were preserved; timing sensitivity remains a confidence boundary. |
| S3 metadata identity | Engine producer emitted a trailing separator while the capture used the parent directory. Producer now emits the actual loaded-assembly directory; strict consumer remains. A new independent directory test passes. The real replay then exposed the two pre-existing RR45 model disagreements below. |

The composite above is not a single green full-suite invocation or an authentic
S3 receipt. All four original failures and both failed S3 records remain in
the evidence. No second full suite or replacement broad S3 run was performed.

## RR45 model boundary and future owner

The original S3 selected two `C=gcall,K=idfn` pairs:
`m-gcall-idfn-write-if-before-same.buk` (target42) and
`m-gcall-idfn-change-while-after-generic.buk` (targetSEM202). Both yieldSEM354
on the authentic copied PR59 compiler and the candidate. The result cannot
recover borrowed capture backing through `IdS(Call(lambda))`; this is the
existing RR45 precision limitation. Raw bodies/oracles, exact base/candidate
records and input/model/engine identities are preserved. The owner-approved
generator guard excludes this mechanism and all its twins; direct Call and
generic Take-identity neighbors stay admitted. It removes one pair family and
12 triple cells. No such row occurred in the original rotating100 sample;
the original S3 selected no twins. Prospective twins of the excluded cells
are outside coverage, with no claim that they were executed or repaired.

[`CALLABLE-RESULT-BACKING-001`](../../slices/CALLABLE-RESULT-BACKING-001.md)
is queued and linked from the live roadmap. It owns both generated cases and
the original RR45, including intended42/SEM202, borrowed versus owned/Copy
environment storage, real backing, source-free and fresh/reused controls.
Exclusion is not implementation. The immediate next-slice order is unchanged.

The [requirement table](requirements.md) covers the original eight objectives,
their required splits, G4B2B/G6/G8 and RR40/42. The
[individual historical reconciliation](historical-reconciliation.json) retains
all33 original bodies/oracles/PR54 and PR57 results beside corrected executable
inputs. [Debt reconciliation](debt-reconciliation.md) retains all68 CS/DOC/TG
rows individually. Historical reports are not rewritten or judged by a new
wrapper. A fail-closed limitation remains a limitation rather than a permanent
language ban.

[`residual-scope.json`](residual-scope.json) keeps every60 unsupported and41
known-failure record, including diagnostic/reason/owner. Historical malformed
probes and their corrected successors remain history. The33 individual
reconciliation rows name either an existing slice or a durable mechanism for
future work; structural/test labels in the68-row table are not invented
ratified slice IDs.

The raw store/probe comparison continues to expose obsolete-oracle and precision
disagreements. Strict qualification is claimed only for the declared supported
store, reviewed exact compiler changes, corrected executable scope and generated
admitted forms. Missing/skipped/twin/no-verdict classes and exclusions must be
reported explicitly; no counts are converted into a soundness percentage.

Three compositions provide complementary evidence. The borrowed-data
Filter/Map/Collect example uses explicit allocator storage, reads16/26, consumes
two items summing42 and then mutates caller input after the borrow ends; it has
no per-allocation native oracle. `NativeCallableTests.MapError preserves item
ownership and converts only a real failure` observes item values22,3/0, real
failure conversion once and per-ID semantic cleanup once. The runtime Change
replacement fixture observes reached body/control paths, resource cleanup once
and tagged allocation frees on success and cancellation; it does not prove
callee pending-Yield cancellation. PR59's aggregate tests separately assert
3normal/3failure frees against6 allocations.

The latent Abandon check is a ready, loan-carrying value Operation created by a
public completer. It contains no pending native work. BA15 remains the future
pending containment law: Abandon cannot release backing before terminal drain.
Raw unpinned suspending-frame views remain rejected. Stable escaping closure,
associated-item/failure-root, precision, nested storage, Channel and broader
generic facilities remain deferred. LNK006 is the explicit separately scheduled
CALLABLE-THUNK-LINK-001 exception.

Qualification runs under the final BA5/BA7/BA18 exception, with one full suite
and one independent three-reviewer round. It does not fabricate an S3 receipt
or rerun the full suite to package one. On merge of the completed reviewed
qualification, AGENTS/CONTEXT restore ordinary tiered review, `check`, authentic
S3 profiles/receipts and `land -Rebase`. The orchestrator's completion audit and
merge are required for whole closeout; this branch does not perform them.

The executed Windows supported domain can support further ordinary development
under restored gates after reviewed merge. Native observations, artifact-only
imports, negative backing cases and malformed-IR tests provide complementary
evidence; generated byte42 alone does not prove all memory/cleanup behavior.
No Linux or whole-type-system certification is claimed. Pending Abandon,
stable closure environments, failure/item relations and the other named
deferred facilities still require their own design/implementation evidence.
