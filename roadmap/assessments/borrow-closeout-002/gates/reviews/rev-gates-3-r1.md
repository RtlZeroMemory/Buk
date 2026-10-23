# Review: BORROW-CLOSEOUT-002 — qualification gate evidence, batch 3 (13 rows)

Reviewer: claude-opus-5-5/buk-reviewer (the addendum's CO-R2 asks for the header `claude-opus-5-5 (xhigh)`)
Candidate: base=f4344de2bf37b4a23768273dacbdea87fbc8fedc digest=b2369b23ed8aac613517fad2a2ab851d1b30e9923428e30fef610c73de5a41f2 tree=bd9f7bfce76ed579560336d60d3ba80b6baef84d
Subject: `slice/borrow-closeout-002-integration-001` at `f4344de2b` (gate batch 3)
Lenses: spec-alignment, strategic-maintainability, test-adequacy, correctness, soundness
Standards SHA-256 at the candidate:
- `development/fsharp-code-standards.md`: d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
- `development/buk-code-standards.md`: 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
- `development/slice-review-policy.md`: 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995

Worktree: `F:/Buk-worktrees/rev-gates-3`, detached at `f4344de2b`. I left it in place.

Scope checked:
- `gates/batch-3.md`, `gates/batch.py` and `gates/evidence/batch-3-executed.json`.
- The census rows (e.g. `census.json:63078`, `:63384`, `:93958`, `:94876`) and every case file of the 13 rows.
- The owning rules: `language/failure.md` (Panic is a controlled cleanup exit), `language/iteration.md` (ItemRelation), `language/ownership.md:173-193` (BB1 hand-back law), decision-log BB1 and NORETURN-CEIL1, BP-R148 (journal:1355), and the rev-residuals and rev-repairs clearances (journal:1633, 1817, 1856).
- Code: `MirSummaryScheduler.copyForwarded`/`resultBound`, `BorrowIssue.holdsNoView`/`resultSourceBacking`, `BorrowExports.returnedCallPaths`.

Verdict: **blocked** (three P2 record defects; no P1)

## Per-row verdicts

| # | Row | Verdict | Valid refs (native / oracle) | Listed twins | Extra unsafe variants (all rejected and located) | Finding |
|---|---|---|---|---|---|---|
| 1, 2 | g10b2-overwritten-in-block-valid (live-matrix-mark, qualification-residual) | BP-R148 reading confirmed; **refute the argument text** | nopanic 42/42, read-before 42/42; matrix case SEM351@11:81 | 2/2 SEM351@12:99 | u1 explicit panic, u2 overflow, u3 AddReserved, u4 generic panic, u5 bounds, u6 typed failure, u7 early return, u8 firing panic: all SEM351 at the retention. Also after-block-escapes (matrix @10:81, corpus @12:81). | F1 (P2) |
| 3–6 | rr15b-generic-iterator-pull, rr15d-generic-iterator-first-item (both partitions) | evidence accepted; **refute the argument text** | 4 refs, 42/42 each | 2/2 SEM202 | rr15b-pull-item-kept-across-write SEM202@31:5 (the closest neighbour, not listed); owned-cursor-grow SEM202@33:5; u1 SEM202@30:42; u2 SEM202@30:5; u3 SEM351@30:5; u4 SEM202@27:20; u5 SEM202@25:19; p6 SEM202@31:30 | F2 (P2), P3-1, P3-2 |
| 7 | plus-chain-view-recursion | accept | 4 refs, 42/42 | 4/4 located | r3-u1 view temporary held as an argument across `Bump(change c)` SEM202@11:141; r3-u2 SEM202@10:122; r3-u3 (generic) SEM202@11:142; r3-u5 SEM351@11:107; precision probe r3-p4 42/42 | P3-3 |
| 8 | BP-R22 owned-method-result-return | accept | 3 refs (sf in source-path) 42/42; sf published-artifact 42 under the oracle | 2/2 SEM351 (sf in both modes) | v11-u1 helper SEM351@35:9; u2 iterate SEM351@36:9; u3b payload List in temp SEM351@20:9; u4 generic SEM351@18:9; sf generic SEM351@12:9 in both modes; precision probe p5 42/42 | — |
| 9 | v11-call-result-backing-loan | accept (record nit) | 2 refs, 42/42 | 1/1 SEM329@36:5 | as row 8 | P3-4 |
| 10 | shared-retain-read-as-receiver-backed | accept | 2 refs, 42/42 | 1/1 SEM351@20:9 | sh-u1 `Get` view past the receiver SEM351@15:5; sh-u2 `Downgrade` from temp SEM351@11:9; sh-u3 direct `Retain` from temp SEM351@11:9; sh-u4 closure capturing a temp view SEM351@12:9 | P3-5 |
| 11 | BB1 fallible-take-use-handed-back-owner | **refute the twin set** | 3 refs, 42/42 | 1 listed (join-a-p-assign SEM174@10:19), but it is not a variant of these programs | hand-back-{fallible-callee,late,let,local-change}: SEM174 at 17:14+18:18, 16:64, 17:18, 17:18; u1 receiver on a caller-local SEM174@20:18; u5 closure SEM174@16:18; u6 write token SEM174@15:18; sf in both modes SEM174@9:18 | F3 (P2) |
| 12 | r4-wrap-outer-list-valid | accept | 4 refs, 42/42 | 13/13 located | r4-u1 List in storage whose elements view Wrap's own frame SEM351@8:168; u2 generic SEM351@8:140; u3 closure SEM351@8:164; u4 failure payload SEM351@8:150; sf in both modes SEM351@7:140 | — |
| 13 | never-returning mixed Change/Look ceiling | accept | 11 refs 42/42 (sf in source-path); F# theory 34/34 in both modes | 14/14 located | nr-u1 helper retention SEM202@13:5; nr-u2 failure payload of a callee local SEM351@5:141; nr-u3 scratch store SEM351@6:180; nr-u4 fail+trap body SEM202@12:5 | — |

## Findings

### F1 [severity: P2] The g10b2 safety argument states a false general rule and claims a panic edge the valid references do not have
Location: `roadmap/assessments/borrow-closeout-002/gates/batch.py:49-59` (G10B2), rendered at `batch-3.md:23` and `:38`. Census row `census.json:63078`: the matrix case is still listed under `caseRefs`.

Expected (source: BP-R148; `language/failure.md`, Panic is a controlled cleanup exit) vs actual:
- The first sentence says a scratch value "overwritten INSIDE the scratch block is dead before the region ends". The matrix case is exactly that shape, and it is a correct rejection.
- "(with and without a panic edge)" is wrong. Both valid references have no controlled exit between the retention and the overwrite. That is what BP-R148 rests on.

The executed mechanism:
- g10b2-p0b (`out = Id(take fresh)`, a call that cannot panic) is accepted: 42 natively and 42 in the oracle build.
- Every controlled exit between the retention and the overwrite is SEM351 at the retention (probes u1–u8 in the table).
- p0 (`MkT`, trap-only) is also rejected. That is conservative: `List.Create`/`Add` may carry Panic edges. It is not a finding.

I confirm BP-R148, with one addition: under a `Panicked` containment boundary the panic edge is a continuing path. The scratch-backed `outer` would then be read after the region ends, so the rejection is correct whether or not Panic reclaims plain locals.

Fix: replace the G10B2 text with: "A scratch-backed value retained into a Change place is admitted only when every path from the retention to the region end overwrites it, with no controlled exit (Panic, typed failure, return) in between; the census matrix case violates this (`out = Mk()` may Panic while `out` holds the temp List; BP-R148) and becomes an unsafe twin; the panic-free forms run 42 natively and in oracle builds." Then:
- move the matrix case from `caseRefs` to `unsafeTwinRefs`;
- add `g10b2-overwritten-after-block-escapes`;
- rerender the batch.

Owner to fix: CO-INT (batch.py and the census twin script).
Missing regression: pin u6 (typed failure) and u7 (early return). Only Panic is pinned today.

### F2 [severity: P2] The rr15 safety argument claims "the next pull is not a conflict"; execution shows it is
Location: `batch.py:61-66` (RR15), rendered at `batch-3.md:52`, `:66`, `:80`, `:94`.

Expected (source: the R1 headers of the cases; `MirSummaryScheduler.copyForwarded`, :694-703) vs actual: R1 reads the item as a *shared* borrow of the iterator. Reads of the cursor are allowed; any Change of the cursor conflicts, including the next Pull.

Reproduction: `.buk/rev/probes/rr15-p6-second-pull-while-item.buk` uses rr15b's own Cursor, whose items view `a`, not the cursor. A second `Pull(change c)` while `first` is live is SEM202@31:30: "'c' is changed here while 'first', which borrows from it, is still live". The listed twin rr15b-change-cursor-while-item shows the same thing. The accepted programs are sound, because the real reading is stricter than the argument. But recording this text would put a false claim into the census.

Fix: "Through a bound whose exact conformance lends nothing exclusively at its associated relations, a generic Pull/FirstItem reads its Change iterator input as lending the item shared, not exclusively: reads of the iterator stay legal while the item lives; every Change of it (including the next Pull) and every write to the item's source conflict (SEM202)."
Owner to fix: CO-INT (batch.py).

### F3 [severity: P2] The BB1 row's only twin is not a variant of its valid programs
Location: census `false-rejection/BB1/fallible-take-use-handed-back-owner` (`census.json:94876`) `unsafeTwinRefs`; `batch.py:156-161`; `batch-3.md:164-168`.

Expected (source: `language/ownership.md:184-189`; batch check (1)) vs actual: join-a-p-assign has no hand-back call and no `use` registration, so it tests a different rule. The rule's real boundaries are pinned by four existing corpus twins, which the valid case's own header names but the row does not list. I executed all four and each is a located SEM174:
- `tests/corpus/fail/control/fallible-take-use-hand-back-fallible-callee.buk` (SEM174@17:14 and @18:18)
- `tests/corpus/fail/control/fallible-take-use-hand-back-late.buk` (SEM174@16:64)
- `tests/corpus/fail/control/fallible-take-use-hand-back-let.buk` (SEM174@17:18)
- `tests/corpus/fail/control/fallible-take-use-hand-back-local-change.buk` (SEM174@17:18)

Fix: list these four as the row's twins (join-a-p-assign may stay as an extra) and rewrite the argument's twin sentence to match.
Owner to fix: CO-INT.
Missing regression: pin bb1-u1 (change receiver on a caller-local, SEM174@20:18) and bb1-u6 (write token over a caller-local, SEM174@15:18).

### P3s
- **P3-1 (rows 3–6, twin list):** the closest neighbour of rr15b, `tests/borrow-matrix/g2b2/rr15b-pull-item-kept-across-write.buk` (SEM202@31:5), is not listed. The four rows share one copied twin pair.
- **P3-2 (latent risk):** rr15-u1 is a stated `.StableShared` conformance whose `Next` reallocates its own List and yields a view of it. It is *admitted* at the conformance and rejected only at the caller (SEM202@30:42). That is sound today because of F2's shared-loan reading. It becomes a use-after-free if iteration.md's "a later Next does not invalidate" precision is ever implemented. Owner: conformance inference (the SEM356/358 site).
- **P3-3 (row 7):** pin r3-u1. It is the exact neighbour of `exactMaterialization`'s "beside an operand that does not hold it".
- **P3-4 (row 9):** the argument says the scratch twins are "source-path and source-free … SEM351", but row 9 lists only the SEM329 twin. Add v11-local-scratch and sf-v11-call-result-backing.
- **P3-5 (row 10):** add sh-u1, sh-u2 and sh-u3 as pins (the `Get` view, `Downgrade`, and a direct `Retain` from temp).
- **Non-blocking precision:** bb1-u4 (a nested `Keep(take Holder.Create(take l))`) is SEM174, a false rejection.

## Checked with no finding
- **Executed evidence reproduces.** All 75 recorded cases give the same result as `batch-3-executed.json` (oracle snapshot under shadow-assert). All 36 accepted runs carry poison-quarantine-v1 instrumentation, with 0 `BUK_RUNTIME_ORACLE_VIOLATION_V1`.
- **Native table (no oracle).** Every listed case built with `--native-link-evidence`; the CodegenIdentity of each lacks `|poison-quarantine-v1|`. All exit 42:
  - the 34 valid references (the sf ones in source-path mode);
  - 7 accepted probes: bb1-u2, bb1-u3, bb1-u7, bb1-u8, r3-p4, v11-p5, g10b2-p0b.

  Results are in `.buk/rev/native-results.txt` and `native-results-probes.txt`.
- **Hand-back through a parameter (row 11).** bb1-u2, u3, u7 and u8 pass the owner to a hand-back callee beside a Change *parameter* or receiver. They are accepted, including the worst case where the callee diverts the owner into that place and returns a fresh Holder. All give 42 natively and in the oracle build, and the diverted owner is read correctly afterwards. This is sound: the owner lands in a surviving place the caller owns (Transferred). The law's "caller-local" scope is respected: the caller-local, write-token and closure routes are SEM174. I make no claim about which disposition `Use` publishes; I have no `explain` output for it.
- **Row 13 xUnit theory.** `returned borrow does not authorize a separate parameter store`: 34/34 in production and 34/34 under shadow-assert. I counted the TRX by grep (`trx-summary` rejected the path argument). `shape: "failure", retain: False` passed in both modes. This closes `current-execution-in-ledger`.
- **Rows 8/9 `contract-repair-review-pending`.** rev-residuals-2 r4 and r5 are CLEAR (journal:1817, 1856). The callables P3 is fixed (`BorrowIssue.fs:2462-2477`: callables keep the conservative reading). Closeable.
- **`repair-in-progress` labels (rows 1–7)** are stale: REPAIRS landed, and the executed references confirm it.

## Lenses
- **spec-alignment:**
  - Panic and failure edges against `failure.md`.
  - StableShared against `iteration.md` (F2, P3-2).
  - The hand-back law against `ownership.md`.
  - NORETURN-CEIL1: fail exits keep their failure facts (nr-u2).
  - Allocation backing versus place loans for Retain, Downgrade and Get.
- **strategic-maintainability:** the fixes are confined to the batch.py texts and the census twin lists. No code was reviewed for change; these rows add no compiler delta.
- **test-adequacy:** every listed twin and its closest neighbour were executed. Missing pins: F1 (u6, u7), F3 (four twins plus u1/u6), P3-1, P3-3, P3-4, P3-5.

## Evidence
All runs went through `machine.ps1`, with private caches under the worktree's `.buk/`.
- `buk.ps1 build` and `buk.ps1 grants`: PASS.
- Oracle snapshots (shadow-assert):
  - 86 batch cases (75 recorded + 11 extra);
  - probes: 44 + 13 + 3 + 1 + 1 + 2 (including 3 sf in source-path);
  - published-artifact: 9 + 1 sf.
- Native table: 34 valid references + 7 accepted probes.
- xUnit: 34 + 34.
- No `bukc-host` of mine is left running. The two that were running belong to `borrow-closeout-002-fix-001` and `borrow-closeout-002-integration-001`.

Files:
- probes: `F:/Buk-worktrees/rev-gates-3/.buk/rev/probes/`
- consolidated results: `F:/Buk-worktrees/rev-gates-3/.buk/rev/evidence-summary2.txt`
- native tables: `F:/Buk-worktrees/rev-gates-3/.buk/rev/native-results.txt`, `F:/Buk-worktrees/rev-gates-3/.buk/rev/native-results-probes.txt`

## Limitations
- I did not run the published-artifact mode natively; the sf cases ran in both modes under the oracle only.
- I did not probe the cancellation exit.
- The two-Shared-field variant for v11 was dropped: it is not expressible (a field transfer out of a multi-field owner is SEM124). I replaced it with u3b (Shared in storage, payload List in temp), which is SEM351.
- I could not verify whether the ledger resolves the `test/tests/…` prefix on row 13's F# reference. The census uses that convention 50 times.
