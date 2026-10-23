# Review: BORROW-CLOSEOUT-002-C6-001, ownership precision (member review)

**Verdict: blocked.** Three new P1s and one P2. The C6 slice admits programs that the base rejected, and those programs read stale values, bypass module privacy, or publish a false disposition fact.

- Reviewer: rev-c6-1, `claude-opus-5-5 (xhigh)`, buk-reviewer.
- Candidate: base=`3cf422e1c`, commit=`94781bf5e`, digest=`7e0384b0257abe2251307aee420c93d15a0a6d5326e235f74c2733d2699dc4ec`, tree=`8fd841847ff24759883bff566568f6d0465859c3`.
- Surface: C6, items A, B1, C and D, plus the NEW records and the classifier rewrite.
- Lenses: spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture.
- SHA-256 at the candidate:
  - `fsharp-code-standards.md` d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
  - `buk-code-standards.md` 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
  - `slice-review-policy.md` 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995
- Worktree, left in place: `F:/Buk-worktrees/rev-c6-1`.
- Scope checked: `git log --first-parent 3cf422e1c..94781bf5e` (19 commits); the design note, matrix and both C6 rationales; the new `ownership.md` sections; decision rows SPLIT1, LIST1 and CARRIER1; rulings CO-R11, CO-R22 and CO-R30.

## Per-rule verdicts

| Rule changed | Verdict | Evidence |
| --- | --- | --- |
| A, split by `let x = o.F;` (BodyBinding 12241) | **weakening** | F1, F2 |
| A, split by `o.F is P` (BodyBinding 4068) | **weakening** | F1 (a03c). Privacy is respected here: a12d gets SEM369 |
| A, HIR `aggregateBindingRetirement` admits structs (HirTypes) | not weakening | Matches MIR's gate (`cleanupSafe` and `ExactCleanupOwners` in MirCleanupVerification 943; MustDropRoot excluded) |
| A, SEM422 routing (`BodyState.retiredUse`) | not weakening | Changes the diagnostic only (P3 items below) |
| B1, carriers: hands-back call, aggregate `use`, named `let`, ChangeParam store (binder and HIR) | not weakening at binder and HIR | Twins b01–b09 are all SEM174 or SEM173. MIR gap in F4 |
| B1, `use` of a hands-back call whose argument is a carrier (FunctionSummaries 2069, HirCallContracts 682, MirCallContracts 800) | **weakening** | F3 |
| C, generic MustDrop-scope `List[T]` needs a visible `take` | tightening | c02/c03/c05 match the concrete twins. Unconstrained `T` is untouched (c01, 42) |
| D, open-application cleanup checked under the declaring function's constraints | not weakening | d01–d04 are SEM095 at the right site; a sibling method's `requires` does not leak |

## Findings

### F1 [P1] A reassigned split `var` owner still sends `o.<field>` to the old hidden local (wrong value; use after move accepted)
- **Location:** `src/Buk.Semantics/Binding/BodyBinding.fs:2425` (`splitTarget`). Entries are written at 4085 and 12323 and never removed; `splitTarget` never checks whether the owner is available again.
- **Expected** (ownership.md partial moves; CLOSEOUT-C6-SPLIT1): once the owner is reassigned, `o.Data` reads the new owner, and after a whole move of `o`, `o.Data` is SEM117/SEM422.
- **Actual:** the stale hidden local is read. Load-bearing program (a01):
  ```
  var o = NodeOf(1, 2);
  let next = o.Next;
  o = NodeOf(5, 6);
  return Count(o.Data) * 10 + Count(next) + Count(o.Next) - 16;
  ```
- **Results** (native and oracle agree in every case):

  | Probe | Expected | Candidate | Base `3cf422e1c` |
  | --- | --- | --- | --- |
  | a01 (read) | 42 | 2 | SEM124 |
  | a02 (`take o.Data`) | 42 | 2 | – |
  | a03c (`is` spelling) | 42 | 2 | – |
  | a03b (`EatN(take o)`, then `Count(o.Data)`) | SEM117 | accepted, reads the moved owner's old field | SEM124 + SEM117 |

  Reclaim stays balanced, so the oracle does not fire.
- **Owner to fix:** BodyBinding split state. Either send a field to its hidden local only while the owner local is retired (`not local.Available`), or clear `Splits[local.Id]` when the whole owner is restored by assignment.
- **Missing regressions:** var reassignment after a split in both spellings (run, 42), and a use after a whole re-move of a reassigned split owner (fail).

### F2 [P1] The `let` split bypasses representation privacy (SEM369)
- **Location:** BodyBinding 2467 (`splitPlan`/`splittable`) and 12241. The split reads every field definition and binds `BoundField(held, fieldId)` directly, so it never reaches the member-access check `ModuleScope.representationDiagnostic`.
- **Program:** module `Lib` declares a module-private `struct Hidden { A: List[u8]; B: List[u8]; }` and an exported `Make`. In `Main`:
  - `let a = o.A;` then `Eat(take o.B)` (a12e) is accepted, 42 native and oracle.
  - a12c (split then read) is also accepted, 42.
  - The control `Count(o.A)` (a12b) is SEM369, and so is the `is` spelling (a12d).
  - Base rejects a12e with SEM369.
- Both private fields leave as owned values. This is not a memory-safety problem, but it is a newly accepted program that breaks a language rule.
- **Fix:** `splittable` must require that the type's representation is visible in the current module (the SEM369 predicate).
- **Missing regression:** a two-module package `fail/partial-move/*private-representation*`.

### F3 [P1] Carriers widen the hands-back `use` rule to a false `Discharged` fact
- **Location:**
  - `FunctionSummaries.fs:2069` (`List.exists (carriesOwner walk) values && not (retainsLocally …)`)
  - `HirCallContracts.fs:682`
  - `MirCallContracts.fs:800`
  - `retainsLocally` at `FunctionSummaries.fs:1761/1764` exempts a parameter-reached `change` argument.
- **Program** (b11, `F:/Buk-worktrees/rev-c6-1/.buk/rev/probes7/b11-carrier-divert-into-change-param.buk`): `use h = Keep(change p, Wrap(take l));` where `Keep` stores the owner into `p` and returns a fresh `@must_drop Holder`.
- **Results:**
  - Base: SEM174.
  - Candidate: accepted, 42 native and oracle.
  - `bukc facts failure` prints `parameter[2]=Discharged(Close)`, but `Close` never sees `l`; `l` survives in the caller's `p`.
- **Why P1:** CO-R30 closed BP-R61 because "no false fact is published". That criterion applies here: the fact is merely assumed (ownership.md: "An incomplete or merely assumed disposition rejects").
- **Reach of the false fact:** the only consumer that reads it semantically is `BorrowForwarding.failureDispositionsDischarge`. Use's retention relation into `p` most likely covers it. I did not build a borrow exploit.
- **Same root, already on base:** the pinned `run/fallible-take-routes/bb1-u7`/`u8` publish the same false `Discharged(Close)`; base already accepts them.
- **bb1-u2/u3 versus u7/u8:** they look identical at the call site. u2 returns `Holder { L: take l }`; u7 diverts the owner. So the E2 verdict "sound (parameter-reached storage)" cannot be confirmed by inspection. These are B2's TakeConsumption carry in another form.
- **Fix:** a hands-back call beside any write-capable argument, parameter-reached included, is no `Discharged` disposition until a callee summary (B2) proves non-retention. Move bb1-u2/u3/u7/u8 to `fail/` or carry them NEW with records.
- **Missing regression:** b11 as a fail twin.

### F4 [P2] MIR does not see non-MustDrop carriers at failure edges; the B1 soundness claim is wrong
- **Location:** `MirFlowVerification.fs:2590–2603` (`unresolvedOwner`) and 1350 (`firstUnresolvedOwner`); `MirCallContracts.fs:991–1021`.
- **The record's claim:** `designs/c6-disposition-carriers.md`, "Soundness unchanged", says MIR flow "still rejects an owner available at a failure edge".
- **What the code does:**
  - MIR057 "owner escapes failure" checks only the Take parameter local, plus MustDrop locals, and only at Primitive/CodegenReady.
  - A non-MustDrop carrier (`struct Holder { L: List[i32] }`, used by every named-carrier run test) live at a failure edge is invisible to MIR flow.
  - MIR's disposition derivation is a flow-insensitive fold over all blocks.
  - So "a live carrier at a failure edge publishes nothing" is enforced only by the binder walk and its HIR port, which run the same algorithm.
- **Fix:** extend `FallibleTakeOwnerEscape` to `carrierLocals`, or correct the rationale and name binder and HIR as the only enforcers.
- **Missing:** a MIR verifier test with a forged carrier live across a failure edge.

### P3 (non-blocking)
- **SEM117 instead of SEM422 for a closure capture of a split owner.** The twin `fail/partial-move/closure-captures-split-owner` pins SEM117, while ownership.md says every whole use is SEM422.
- **Hidden name leaks into diagnostics.** a29 prints SEM117 "binding 'o%split0.Data' was retired".
- **Inconsistent spellings for remaining fields:**
  - `o.Data = x` after a split is SEM202 "assignment target is not a field place" (a04), although ownership.md says remaining fields can be "changed".
  - A second `let d = o.Data;` is SEM149, naming "the original local".
- **Generic and concrete still differ at `let b = a;`.** For a MustDrop-scope `List[T]` the generic form gets SEM149 where the concrete form gets SEM166 (c04).
- **The ClosureInvoke NEW verdict skips the existing `Invocations` path.** `invokedBy` already resolves through `(thunk, captureIndex)` dependencies (FunctionSummaries 1733). The record should argue why that is not a REPAIR.
- **The rewrite labelled "behaviour-preserving" is not literally so, and the mirrors drifted:**
  - The binder's `failsHere` gained `BoundMutableSpanGetDisjointMutChecked`, but HIR `failsHere` (`HirCallContracts.fs:261–273`) keeps `| _ -> false`.
  - MIR `carrierInitializers` widened to `wholeDefinition` (`MirStoreLocal`, `MirSnapshotLocal`).
  - No divergence showed up in my runs.
- **Maintainability:** about 250 lines of carrier logic are triplicated across binder, HIR and MIR, and about 350 lines of split logic were added to the 13.6k-line `BodyBinding.fs`. The CO-R4 split is carried.

## Checked with no finding
- **A, split cases that behave correctly, native and oracle:**
  - Nested split (a13, 42); nested `is` split (a26, correct value).
  - Generic `Pair[T]` split (a20, 42).
  - Async split live across awaits, both spellings (a10, a11, 42).
  - Closure after a split reads the remaining field (a07, 42); defer after a split (a31, 42).
  - `loop` that always returns (a30, 42); panic after a split (a33, 101).
  - `or` condition (a37, 42).
- **A, unsafe forms correctly rejected:**
  - Span or Look closure live across a split: SEM202 borrow (a05, a06).
  - `while` or `loop` `is` on an outer owner: SEM123 (a34, a35).
  - `is … and cond`, then a whole use: SEM422 (a36, a39).
  - Whole `o.B` after `o.B.X` moved: SEM422 (a13b).
- **a32 is correct behaviour.** A split Take parameter of a fallible function is SEM174, because compiler reclaim is no disposition under BB1. The matrix's failure-edge cell uses a local owner, so there is no contradiction.
- **Shadowing is moot:** Buk rejects every shadowing with SEM011.
- **B1 forging attempts all rejected:**
  - Split or tuple projections out of a carrier: SEM174 (b01–b04; b04 is a conservative rejection).
  - Failing field inside a registered aggregate: SEM173 (b05).
  - Caller-local `change` keep: SEM174 (b06).
  - ClosureInvoke: SEM174 (b07).
  - Carrier live across an await: SEM174 (b09).
  - Carrier consumed before an await: 42 native and oracle (b10).
- **C:** Std builds (grants PASS); `dogfood/bsum` builds with the candidate compiler; no MustDrop-scope `List[T]` sites in `dogfood/`.
- **D:** a concrete `Cell[Plain]` without `Lend` is SEM095 (d01).
- **C6 run cells:** all 24 hit the expected exit natively and under the oracle (23 × 42; panic-edge 101).
- **Iterator.Collect capsule:** the six run cases affected by the capsule change behave identically natively and under the oracle.

## Evidence
- **Focused selections under `BUK_VERIFY=shadow-assert`:** 3178/3178 passed (trx-summary: tests=3178, Passed=3178). TRX: `F:\Buk-worktrees\rev-c6-1\.buk\test-results\aa01a44178c14bf39d7e1aa10f3af800\k3nig_NULLPTRXDE_2026-10-23_17_39_41_net10.0.trx`.

  | Selection | Passed |
  | --- | --- |
  | partial-move | 26 |
  | fallible-take | 44 |
  | generic-policy-list | 6 |
  | generic-cleanup | 6 |
  | control | 94 |
  | recursive-storage | 126 |
  | callable-env-drop | 120 |
  | memory-safety | 2336 |
  | g4b2b4 | 60 |
  | generics | 114 |
  | OwnershipPrecision | 2 |
  | MustDropUse | 187 |
  | FactProducerGate | 28 |
  | SharedDowngrade | 61 |

- **Probe runs** (shadow-assert compile, native run, `BUK_RUNTIME_ORACLE=poison-quarantine-v1` build and run): logs `F:/Buk-worktrees/rev-c6-1/.buk/rev/probes{,2..8}.log`; runner `F:/Buk-worktrees/rev-c6-1/.buk/rev/run_probes.py`.
- **Base comparison:** `F:/Buk-worktrees/rev-c6-1/.buk/rev/base_compile.py`, using the rev-c1-1-base binary at `3cf422e1c` read-only, with this worktree's unchanged `lib/`.

## Lenses
- **spec-alignment:** F1 and F2 contradict SPLIT1 and the SEM369 rule; F3 contradicts BB1's "merely assumed disposition rejects" and CO-R30's own criterion; F4 is an inaccurate rationale. C and D are aligned.
- **strategic-maintainability:** the split state lives in the binder and is never invalidated (F1); the carrier rule is copied three times and the copies have drifted (F4, P3).
- **test-adequacy:** the run cells fail on revert, but these cells are missing: var reassignment after a split in both spellings, a use after a whole re-move, a private-representation case, b11 as a fail twin, and a MIR test of a non-MustDrop carrier at a failure edge.

## Limitations
- I did not build a borrow-checker exploit of the false `Discharged` fact.
- Not run: the borrow-matrix sample, the parity and ImportFacts goldens (the CO-INT re-pin), and source-free variants of my new probes. The existing `OwnershipPrecisionTests` cover both library modes for the plain split.
