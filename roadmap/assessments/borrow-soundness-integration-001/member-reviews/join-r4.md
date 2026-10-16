# Review r4 (final, delta only): FALLIBLE-JOIN-DISPOSITION-001 — ownership disposition soundness and precision

- **Reviewer:** claude-opus-5-5 (medium)/buk-reviewer (REV-JOIN, recheck round 4)
- **Candidate:** commit `5a3b9b371`, tree `e2cdf13a48d689f4a63a48d234d09ce06a726629` (verified with `git rev-parse`)
- **Delta:** `c598c076f..5a3b9b371` (9 paths)
- **Ruling:** BP-R61
- **Lenses:** spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture, buk-source-ergonomics
- **Standards (unchanged since r3):**
  - fsharp-code-standards.md `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d`
  - buk-code-standards.md `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23`
  - buk-stdlib-code-standards.md `af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b`

**Verdict: clear.** The mutable-alias class (R3-1) remains a known gap, recorded as an open contract class under BP-R61; it is not cleared by this verdict.

## The three checks

### (1) R3-3, the Copy exemption for `change` arguments: verified
- **Identical in all three derivations.** Each exempts a `change` argument whose type is disposition-Copy:
  - binder: `walk.Sites.Copy argument.Type`, with `Copy = resultCopy`, the `dispositionCopyUnder … copyBound` already used for hands-back;
  - HIR: `Copy = rowDispositionCopy`, the published-row Copy bound HIR049 already uses;
  - MIR: `retainedLocally` tests `dispositionCopy value.Type`.
  Each sits at the same point in the `change` test. The binder and HIR texts are line-identical.
- **It cannot exempt a type that could hold the owner.** Each row below runs on the candidate; probes are in `F:/Buk/.buk/product-workers/FALLIBLE-JOIN-DISPOSITION-001/reviewers/rev-join/r4/src/`.

  | Probe | What it passes | Result |
  | --- | --- | --- |
  | `copyspan` | local `change sp: MutableSpan[Holder]` | SEM174 |
  | `copyview` | local `change w: MutView[Holder]` | SEM174 |
  | `copystructview` | local `change vh: VH { V: MutView[Holder] }` | SEM174 |
  | `ownerholder` | local `change hh: Holder` | SEM174 |
  | `genericT` | `change y: T`, with T bounded `Copy` and with T unbounded | SEM174 (stays conservative) |

  Views and spans are therefore not disposition-Copy, and none of these is exempted.
- **The exemption admits the intended cases.** `copyint` (`var c = 0; CountI(change c, take l)`) is accepted with `Committed(Eat)|Committed(CountI)`, exit 42. `thunkchange` (an `i32` change argument beside a taken thunk) is now accepted with `Committed(Eat)|Committed(RunC)`, exit 42. That is sound: an `i32` cannot keep the thunk, and RunC invokes it.
- **Retention rejections still hold:** stash, thunkhold, methodrecv, idcall, usenoeat and smap are still SEM174.
- **No HIR049 or MIR057 on valid code.** Corpus, MustDropUseTests, CapsuleDispatch and FactProducerGate passed 5,081/5,081, TRX `.buk/test-results/16e6e84579214ae4b9695989e9a767dd`. That run includes the new twin CounterLocal and the open-row run case.

### (2) R3-2, honest scope of the HIR mirror: verified
- The HirCallContracts header now reads "contract analyses over verified HIR". Its Why/How states that the walk is a hand-maintained mirror of the binder's walk, that HIR049 checks lowering fidelity and forged dispositions rather than the rule, and that rule changes go into all three owners together.
- The `sites` comments in both files say the same thing.
- The record's round-4 section and the spec's "HIR verifier" bullet are reworded to match. They name MIR as the algorithmically separate derivation.
- No tracked reference to the generator remains: `git grep "gen_hir|generated HIR"` finds nothing on the candidate. The README's earlier "generated HIR copy" wording was replaced by "its HIR mirror".

### (3) R3-1, the mutable-alias open class: recorded honestly
- The spec has a "Not in scope (open contract class, BP-R61)" bullet. It names `MutView` and `MutableSpan` passed by look, by take, and inside a taken aggregate. It calls the class a false published disposition under compiler reclaim rather than wrong code, and names the owner (FALLIBLE-TAKE-RECLAIM-001 / BB1).
- The record has an "Open contract class" section with the four probe names and the routing of the census row.
- `run/control/fallible-take-mutable-alias-open-row.buk` is a plain run case (exit 42). Its header says it is not a known-failure mark and moves to fail/ with SEM174 when the class closes.
- I re-ran `mutview`: it still publishes `Committed(Eat)|Committed(Keep)` and exits 42, exactly as recorded.

## Findings
None new.

- **Round-3 dispositions:** R3-1 is accepted under BP-R61 as an open class, not cleared; R3-2 and R3-3 are fixed.
- **Earlier rounds:** N1–N5 were verified fixed in round 3. The spot re-runs listed under (1) confirm no regression.

## Evidence
- Worktree `F:/Buk-worktrees/rev-join-4` at `5a3b9b371`. `buk.ps1 build` ran with `NuGetAudit=false` for the build only (disclosed); exit 0.
- Probes: 15 executed (7 new and 8 re-runs), each with `authority grant`, `facts failure`, build and native run, using private caches.
- Heavy test run through `heavy.ps1`: 5,081/5,081.
- The worktree has been removed. The writer's worktree is clean (`git status --porcelain` shows 0 entries).

## Limitations
- I did not re-run the borrow-matrix sample, Std grants, numeric policy or the bsum, Rift and Weave builds for this delta. The delta changes only a test inside the existing call-site rule. The writer's round-3 runs covered those, and round 2 here re-proved grants.
- I did not probe foreign calls or `Shared` / interior-mutability retention. Both belong to the BB1 open class.

Final identity addendum: treeIdentity e2cdf13a48d689f4a63a48d234d09ce06a726629
