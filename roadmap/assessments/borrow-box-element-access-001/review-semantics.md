# BORROW-BOX-ELEMENT-ACCESS-001 semantic review

Reviewer: independent GPT-6.1 Sol subagent `/root/review_semantics`. Verdict: **clear for the executed candidate within this slice's contract**. Confirmed blockers: none. Optional findings: none. No required slice evidence is missing. This review does not clear the six unchanged whole-snapshot internal outcomes or the existing unsupported/known-failure inventory.

Worktree: `F:/Buk-worktrees/borrow-box-element-access-001`. Base: `01708438570c44188594bab95bc748b27fd626f0`. Reviewed execution tree: `9f41014c333757d84b1cba795d87389cf7335406`; patch identity: `ed76c945137c0726784cc87adee0ad1c5d8dde71f2cbadc00515283eafd6e85a`; tracked-content digest: `635779cd6806732884890cee77be57cc90486b250d9f0217f1f4e6e89ef979a1`. Candidate compiler SHA256: `f2c6f3b7e7d39999447de82c2ab087ca022697b719e7acd1583733182215a6ad`; fresh base compiler: `b227c1681f8a4b9da7a0133faf6fb1b74d753f5661367a200dfe23d2829d1b03`.

I independently read the complete base-to-candidate diff, including all new files, and verified all 62 live changed paths against their reviewed tree objects. I read AGENTS.md/CONTEXT.md, the slice/manifest, both external Sol contracts, the relevant ledgers, canonical owners, BA1/BF-G10R2, and standards. All worktree operations were read-only; I ran no builds or tests. Necessary probes were queued through the writer. I did not read other reviewers' reports or infer clearance from them. The original candidate and its earlier broad run were superseded by production corrections and are not cleared here.

## Specification alignment

`language/arrays.md:149` owns checked element places; `language/borrowing.md:11,189` owns non-owning shared views and transitive dependencies; `language/ownership.md:54,84,165` owns statement-limited computed borrowing and MustDrop observation; `std/memory-storage.md:101` owns Box storage reclaim. BA1 retains payload backing after descriptor Copy and generic Take transfer. BF-G10R2 restricts owners contained inside Box payloads, not fixed arrays containing Box.

The implementation routes shared `View[Box[T]]` Get through the existing place read and Box.Get operation. HIR permits authenticated observation without permitting a non-Copy owner copy. MIR's existing observed-temporary materializer owns fresh Box receivers; borrowed elements do not create a second owner. Checked array places are recovered through existing origin facts for loan issuance. Fresh computed array roots now enter their existing statement scope. No write authority, ownership transfer, implicit semantic cleanup, or additional reclaim claim follows from Get. Copy Span results retain both payload-backing and Box-owner dependencies.

The generalized MustDrop observation guard follows field, checked index and ViewRead wrappers to the actual root. It rejects fresh MustDrop owners with SEM166 while accepting held borrowed element places. This repairs the temporary observation invariant without a separate Box exception. Direct Box fields still reject SEM150. Look/Change Box parameters, direct generic Box arguments, element Take, consuming Box iteration, nested Box payload admission, and new alias precision remain excluded.

## Every newly accepted input

Paths below are under `tests/borrow-matrix/box-element-access/`, except the explicitly named relation-completion case. Actual outcomes equal the contract expectations.

| Input | Before → after | Contract justification |
|---|---|---|
| `array-temporary-get.buk` | SEM039 → run 42 | A fresh non-Copy array lends its checked Box element for the same statement. The array stays owned once, then statement reclaim occurs; the temporary-array counter verifies timing. |
| `field-array-get.buk` | SEM039 → run 42 | A field containing an array supplies an ordinary checked element place. Shared Get is permitted; this does not admit a direct Box field. |
| `identity-payload.buk` | SEM039 → run 42 | Generic Take identity transfers the whole array under BA1. Get then observes its Box payload and copied Span retains backing. |
| `last-use-reuse.buk` | SEM039 → run 49 | The shared payload's last use ends before backing mutation. Existing NLL permits reuse; live-use siblings reject. |
| `mustdrop-element-get.buk` | SEM039 → run 42 | The helper's Look array supplies an existing borrowed MustDrop Box place. Get acquires no cleanup obligation. This seed proves helper admission only; its Main does not execute the helper. |
| `temporary-call-get.buk` | SEM105 → run 42 | An obligation-free computed Box lends within its statement, using existing materialization and exactly one statement reclaim. |
| `two-sources.buk` | two SEM039 → run 49 | Two branch-selected payloads preserve distinct 42/7 values and the union of possible backing dependencies. Both live-source negative siblings reject. |
| `tests/borrow-matrix/relation-completion/fixed-box-element-get.buk` | SEM039 → run 42 | The original PR51 obligation is the same whole-array generic transfer followed by shared checked-place Get. BA1 requires it to work without copying or taking the Box. |

## Every changed rejection

These ten transitions replace unavailable-Get refusals with the owning diagnostic; none is a new rejection of a previously accepted input.

| Input | Before → after | Expected/actual invariant |
|---|---|---|
| `array-temporary-outlives.buk:8` | SEM039 → SEM202 | Copied Span remains live after its computed array place expires; diagnostic includes borrow, expiry and later-use locations. |
| `backing-drop-live.buk:15` | SEM039 → SEM202 | Moving backing `a` conflicts with the live payload's transitive shared dependency. |
| `backing-write-live.buk:15` | SEM039 → SEM202 | Changing backing `a` conflicts with the same dependency. |
| `immutable-holder-no-write.buk:10` | SEM039 → SEM202 | Field assignment cannot cross Get's shared View. |
| `mustdrop-array-temporary-get.buk:7` | SEM039 → SEM166 | Fresh containing array carries the payload's MustDrop obligation and cannot be observed before binding/transfer. |
| `mustdrop-temporary-get.buk:8` | SEM105 → SEM166 | Fresh MustDrop Box has the same observation precondition. |
| `owner-drop-live.buk:15` | SEM039 → SEM202 | Moving the Box array owner conflicts with a live copied payload descriptor. |
| `temporary-outlives-statement.buk:8` | SEM105 → SEM354 | Explicit Copy Span outlives computed Box reclaim at statement end; later-use/reclaim witnesses are retained. |
| `two-sources-left-live.buk:14` | two SEM039 → SEM202 | Mutation of possible source `a` conflicts with the joined result dependency. |
| `two-sources-right-live.buk:14` | two SEM039 → SEM202 | Mutation of possible source `b` conflicts with the same join. |

## Strategic maintainability and test adequacy

I traced producers and consumers in BodyBinding, StorageBinding, HIR verification, BorrowIssue, MirLowering and unchanged backend pointer extraction. The correction uses the existing unary contract, checked-place recovery, observed-temporary materializer and cleanup scopes. It introduces no primitive, duplicated borrow algorithm, compatibility path, weakened verifier, or parallel lowering route. The root observation helper explicitly classifies bound expressions; shared authority remains checked by existing owners.

The 25-case finite matrix and exact corpus mirrors cover positive, negative and boundary neighbors: direct-field exclusion, checked bounds, element Take/IntoInner, shared writes, local GetMut control, backing/owner invalidation, both branch sources, last-use reuse, fresh/held MustDrop, and both temporary forms. Malformed HIR independently rejects copying a non-Copy owner and a mistyped receiver. The artifact-only test deletes producer source before consumer compilation, checks imported generic identity/payload read, then checks consumer backing mutation rejection. Native allocation oracles check referent/carrier liveness, no premature frees, statement-time temporary reclaim, final exactly-once releases, and zero duplicate/allocation errors. The held MustDrop admission-only seed is supplemented by an executed concrete Take Box observer transferring its payload through IntoInner into `use`; no implicit Box MustDrop cleanup claim is made.

Evidence inspected under `.buk/reviews/borrow-box-element-access-001/`: corrected focused matrix 25/25; corrected focused tests 248/248, zero skipped (including five allocation variants, malformed HIR, source-free artifact and FactProducerGate); final reviewed tests 6295/6295, zero skipped; whole store 2950 cases = 2851 ok / 56 unsupported / 43 known failures, with all error/stale classes zero. Failed PRJ011/PRJ010 counter setup attempts remain failures; only `base-counter-executed` (SEM039) and `candidate-counter-executed` (run 42) count as standalone counter comparison evidence.

I independently compared all full normalized records of `baseline-combined/snapshot.json` and `candidate-snapshot/snapshot.json`: the same 3134 IDs, exactly the 18 changes classified above, 3116 identical records, no lost acceptance, and no new internal/tool outcome. All six existing internal outcomes are unchanged: ce01, i01, i18, mixed-opaque-valid, mixed-opaque-write and closure-in-both-packages. This is slice clearance, not resolution of those existing failures.

## Standards applied

| Exact path | SHA256 | Application |
|---|---|---|
| `F:/Buk-worktrees/borrow-box-element-access-001/development/fsharp-code-standards.md` | `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a` | Reviewed edited F# ownership/dependency boundaries, maintainer headers, semantic ID ownership, explicit expression cases and unused-value discipline. |
| `F:/Buk-worktrees/borrow-box-element-access-001/development/buk-code-standards.md` | `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205` | Reviewed all new Buk fixtures, source ownership/transfer syntax and actual negative boundaries. Fixture values 42/7 are observation sentinels. |
| `F:/Buk-worktrees/borrow-box-element-access-001/development/buk-stdlib-code-standards.md` | `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30` | Read for scope. Std source/APIs are unedited; production Std numeric/publication changes are not applicable. |

Missing evidence requiring action: none for the bounded slice. Documentary changes after this execution identity require a final diff check; production or test changes require renewed applicable evidence.
