# Review: BORROW-CLOSEOUT-002, qualification gate 3 evidence, batch 1 (FIELD-STORE-LOAN-001 false-rejection rows)

Reviewer: claude-opus-5-5 / buk-reviewer (rev-gates-1; the coordinator journal records this session as launched at xhigh)
Candidate: base=1aaf00252ab2cf50ad2eed31d209b4495a2eddb2 digest=4ee0fba7ddea17dde62a145c5abcb83db284933b6c22ae68d502f488ac25cb9d tree=cf5aba2e1b1cd22729b00ee50c8f3d0162982f03
Subject: `roadmap/assessments/borrow-closeout-002/gates/batch-1.md`, `gates/batch.py`, `gates/evidence/batch-1-executed.json`, the census rows it cites, and every case file it names.
Lenses: spec-alignment, strategic-maintainability, test-adequacy, correctness (soundness), architecture.
SHA-256 at the candidate:
- `development/fsharp-code-standards.md`: d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
- `development/buk-code-standards.md`: 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
- `development/slice-review-policy.md`: 0f14b843ca600dc07e26b2d52b18fcc7fd5d7c5699dadfe98bdb12b361f78995

Worktree: `F:/Buk-worktrees/rev-gates-1`, left in place with no tracked changes. No `bukc-host` of mine is running; PIDs 46224 and 37820 belong to c11-002 and rev-gates-2.

**Verdict: blocked.** One P1: an accepted unsound program, including a read of freed memory, inside the mechanism this batch argues is sound.

## Per-row verdicts

All 12 valid programs ran correctly, natively and in an oracle build. Every refutation below is of the safety argument, not of the valid programs.

| # | Row | Holder kind | Verdict | Reason |
|---|---|---|---|---|
| 1 | live-matrix `box-take/assign-field-valid` | `view struct V {A; N}` | **refute** | P1: one added helper call is accepted and gives the wrong value (exit 7); the use-after-free variant reads poisoned memory (oracle exit 221). Also P2-2. |
| 2 | live-matrix `g4b2b4/field-store-product-valid` | plain structs | **refute (record only)** | Behaviour is sound. Accept once its own twin `g4b2b4-field-store-product-holder-live` is attached and the argument is scoped (P2-2, P2-3). No re-review needed. |
| 3 | live-matrix `g4b2b4/field-store-token-valid` | plain structs | **refute (record only)** | Same as row 2, with twin `g4b2b4-field-store-token-holder-live` (P2-2, P2-3, P3-1). |
| 4 | rr19a `view-field-store-local-var` | plain `struct Holder {Last}` | **accept** | Twins genuine; 7 extra probes rejected at the unsafe step; both refs 42 native and oracle. Condition: P2-3 (scoped argument). |
| 5 | rr19b `view-field-store-fresh` | `view struct Holder {S}` | **refute** | P1: `iso-i-view1-helper` is accepted, exit 7 native and oracle. |
| 6 | corpus `box-take-assign-field-valid` | `view struct V {A; N}` | **refute** | P1, same as row 1. |
| 7 | corpus `carrier-change-rearranges-field` | `view struct Holder {Left; Right}` | **refute** | P1: `iso-j-carrier-helper` is accepted, exit 7. Also P2-2 (its own live twin is not attached) and P3-2. |
| 8 | corpus `g4b2b4-field-store-product-valid` | plain structs | **accept** | Condition: P2-3. |
| 9 | corpus `g4b2b4-field-store-token-valid` | plain structs | **accept** | Condition: P2-3; P3-1 fixes the argument's text. |
| 10 | BP-R53 `x-field-loop-view-SEM351` | plain `struct Holder {S: Span[i32]}` | **accept** | 89 confirmed (see below). The `owning-repair-PLACES` gap is answered by the landed arm at `BorrowForwarding.fs:2614-2621`, which is sound for plain holders. Condition: P2-3. |

Coupled pairs: 1 and 6, 2 and 8, 3 and 9 are the same programs. Rows 1, 5, 6 and 7 can be re-adjudicated once P1 is fixed and its regression is attached as a twin.

## Findings

### F1 [P1] A field store into a local `view struct` holder loses its loan when the holder is passed by Look to a call whose result reads that field (accepted unsound, including use after free)

Location:
- The relaxation is the `[]` arm at `src/Buk.Mir/BorrowForwarding.fs:2614-2621` (`rejectEscapingStores`, local-holder field store).
- The loan is lost at the call result. My hypothesis, not established (`bukc explain borrow` printed no body facts): `BorrowIssue.issueCallResultLoans` (`BorrowIssue.fs:2650`) and its copied-descriptor and backing-leaf paths (`copiedDescriptor`/`copyReachingLoans` at 2381, `resultBackingLeaves` at 2563) do not carry the field-place loans that `collectLoans` issued for a Look `view struct` argument.
- Origin: no file in `src/Buk.Mir` changed between `3cf422e1c` (origin/main) and `1aaf00252`. The defect is therefore on main since PR85 (FIELD-STORE-LOAN-001 under BORROW-PRECISION-001 PLACES), not introduced by a CLOSEOUT-002 member. Before that mechanism landed, every such field store was SEM351, so all the programs below were rejected.

Expected vs actual. Sources: `language/borrowing.md` (loans end at the last reachable use; a write while a loan is live is rejected), FIELD-STORE-LOAN-001 §Mechanism 1 ("A later read of the field (or of the whole holder) inherits them"), and decision BA1. Expected SEM202 at the write; actual: accepted.

Minimal reproducer, `F:/Buk-worktrees/rev-gates-1/.buk/rev/probes3/iso-i-view1-helper.buk` (accepted; exit 7 natively and in the oracle build):
```buk
view struct Holder { S: Span[u8]; }
func GetS(h: Holder): Span[u8] { return h.S; }
...
    var h = Holder { S: b.AsSpan() };
    h.S = a.AsSpan();
    let s = GetS(h);
    a[0] = 7;
    return i32.From(Head(s));
```

Use-after-free witness on row 1's exact route, `F:/Buk-worktrees/rev-gates-1/.buk/rev/probes4/p-e-row1-box-uaf.buk`: `v.A = b.IntoInner()` (a Box holding a List view), then `let s = GetA(v)`, then 64 × `list.Add(7)`, then `Head(s)`. It is accepted. The native run exits 42 (stale memory not yet reused); the oracle run exits **221 = 0xDD**, the quarantine poison, so the program read freed memory. `iso-k-view-list-uaf.buk` (plain field store, no Box) gives the same 42 / 221.

| Shape (view struct unless noted) | Probe | Result |
|---|---|---|
| field store, then Look helper `GetA(v)` | iso-a, r1-box-helper-copy, iso-i, iso-j | **accepted, exit 7** |
| field store, then `self` method `v.Get()` | p-b2 | **accepted, exit 7** |
| field store, then identity `Same(v)`, read `g.A` | p-c2 | **accepted, exit 7** |
| field store, then `Rewrap(v)` building a new V | p-f | **accepted, exit 7** |
| field store, then a library helper (source-path and published-artifact) | probes5/sf-view-helper | **accepted, exit 7** in both modes |
| field store of a List view, helper copy, List reallocates | iso-k, p-e | **accepted, oracle 221** |
| plain struct, same helper, method, identity and generic routes | iso-d, iso-h, p-a, p-b, p-c, p-d | rejected SEM202 |
| view struct initialised with the view (no field store) | iso-b | rejected SEM202 |
| view struct whole reassignment | iso-f | rejected SEM202 |
| view struct whole copy `let g = v` | iso-m | rejected SEM202 |
| view struct after a Change call (`Shift`, library `SetA`) | iso-j2, r6-sourcefree | rejected SEM202 (the loan sits on the whole holder) |
| view struct, helper result returned from the frame | iso-n | rejected SEM351 |

Owner to fix: the FIELD-STORE-LOAN-001 mechanism (the PLACES owner inside CLOSEOUT-002). Either make the call-result backing of a Look view-typed argument read the argument local's field reaching stores (as `let g = v` already does), or fail closed with SEM351 for field stores into local view-struct holders until that works.

Records to add:
- open a gate-1 soundness row for this defect;
- add `iso-i` and `p-e` (oracle) as negatives that must stay rejected under FIELD-STORE-LOAN-001, together with the library/published-artifact form;
- attach them as unsafe twins to rows 1, 5, 6 and 7.

Missing regression: none of the 13 shared twins, nor any row-specific twin, routes the holder through a call result. Each one reads the field directly or copies the whole holder, and both of those paths work.

### F2 [P2-1] The executed evidence covers only the oracle run; the native run the ledger requires is not recorded

Location: `gates/evidence/batch-1-executed.json` (one result per case, anchor "oracle builds") and `batch.py:27` (the text claims "native 42 and oracle-build 42").

`tools/borrow-matrix.ps1` sets `BUK_RUNTIME_ORACLE=poison-quarantine-v1` on every case (around line 616), so a snapshot never produces a native run. My native builds (no oracle) of all 12 valid references:
- 11 exit 42;
- `bp-r53-x-field-read-first` exits 89.

Results are in `F:/Buk-worktrees/rev-gates-1/.buk/rev/native-results.txt`. Record a native leg in the batch evidence.

### F3 [P2-2] Rows 1, 2, 3 and 7 do not list the twin that matches their own shape; the argument claims the 13 shared twins pin "each … route of the same shape"

Location: census `unsafeTwinRefs` for these rows, and `batch.py:27-28`.

All 13 shared twins use a plain `struct Holder` with a direct `h.S = a.AsSpan()`. The negatives that FIELD-STORE-LOAN-001 §"Negatives that must stay rejected" names are attached only to the corpus duplicates (rows 6, 8, 9):
- row 1 needs `box-take/assign-field-write`;
- row 2 needs `g4b2b4-field-store-product-holder-live`;
- row 3 needs `g4b2b4-field-store-token-holder-live`;
- row 7 needs `carrier-change-rearranges-field-live`, which is in the spec table and rejected SEM202@17:5 but not in its twin list.

I reviewed all four here. Each is genuine and rejected at the unsafe step.

### F4 [P2-3] The shared safety argument (`FIELD_STORE` in `batch.py:19-28`) is false as written

Its general claim is that the solver keeps the loan on the holder place and checks every later write, with no restriction on the holder kind. F1 refutes that for view-struct holders. Rows 4, 8, 9 and 10 may only record an argument scoped to plain (non-view) struct holders, until F1 is fixed and its twin is attached.

### F5 [P3-1] Rows 3 and 9: the twin is labelled SEM202 but rejects with SEM117

`batch.py:49` says "Extra twin g4b2b4-field-store-token-holder-live (SEM202)". The executed result is SEM117@9:216, a use after move; column 216 is the `h.Span` inside the second `W(h.Span)`. SEM117 does not show that the loan follows the moved token. My `r3-token-read-source` does show it: SEM202@7:200, at `a[1] = 9`.

### F6 [P3-2] Row 7: the argument and the case file describe the mechanism differently

The argument says "the loan follows the moved field path". The valid case file's own comment says "`a`'s loan stays on the whole holder" (WC-15). The behaviour matches whole-holder (`iso-j2` and `r7-right-still-a` are both rejected), but those probes cannot tell the two readings apart. Align the text. The verdict does not depend on it.

## Checked with no finding

- **Re-execution matches the record.** My oracle snapshot reproduces 29 of the 29 recorded cases exactly (outcome, diagnostic, line:column). It also covers the three matrix copies: `box-take/assign-field-write` SEM202@14:5, product holder-live SEM202@7:212, token holder-live SEM117@7:216.
- **Twins are genuine.**
  - The SEM351 twins (returned, Change parameter, Change parameter field, nested field, capture, failure value, list parameter, through-token escape) are holder-outlives-source cases: dangling if accepted.
  - The SEM202 twins (branch, whole copy, loop, through-token live, the `assign-field-write` family) are stale-read wrong code: value divergence of the exit-7 kind, not memory corruption.
  - `field-store-mutable-view-read` and product holder-live break write-token exclusivity (MoveOnly tokens).
  - `bp-r53-x-field` is a real use after free at the reallocating Add.
- **Diagnostics land on the unsafe step.** Column 9:212 is `W(h.Span)`; 9:216 is the moved `h.Span`. `bp-r53-x-field` SEM202@20:9 is the reallocating `list.Add(7)` while `v` is live.
- **BP-R53 read-first 89 is what the program means.** The three iterations add 5 (`other[0]`), 42 and 42. `v` is consumed before every Add, and `h.S` is dead at every Add because its next access on every path is the overwrite. The result therefore does not depend on when the List reallocates. Native 89, oracle 89; a stale read would show poison instead of 42.
- **Extra unsafe variants per row (all rejected at the unsafe step).**
  - Row 1/6: `r1-box-list-realloc` SEM202@16:5; `r1-box-scoped-source` SEM202 ("'a' goes out of scope … 'v.A' still live"); `r1-holder-boxed-returned` SEM351.
  - Rows 2/8: `r2-product-read-source` SEM202@7:212; `r2-product-scoped-source` SEM202.
  - Rows 3/9: `r3-token-read-source` SEM202@7:200; `r3-token-returned` (take parameter) SEM351@12:5.
  - Row 4: `r4-change-helper-store` SEM202; `r4-scoped-source` SEM202; `r4-take-transfer-returned` (BA1 Take transfer) SEM351.
  - Row 5: `r5-generic-holder` SEM202; `r5-local-closure` SEM202@14:5; `r5-temporary-source` SEM354 (call-result temporary).
  - Row 7: `r7-right-still-a` SEM202; `r7-put-param` SEM202; `r7-shift-returned` SEM351.
  - Row 10: `r10-conditional-refresh` SEM202@20:9 (the join case); `r10-after-loop` SEM202@24:5; `r10-kept-copy` SEM202@21:9; `p-d-row10-passh` SEM202.
  - Source-free: `r6-sourcefree` SEM202 and `r6-sourcefree-valid` 42, in both source-path and published-artifact modes.
- **Inconclusive and excluded.** First-pass forms of `r4-iterate-write` were rejected for unrelated reasons (SEM105, a `view` keyword clash, then SEM205 numeric conversion). They are not counted as twin evidence.

## Lenses

- **spec-alignment:** checked against FIELD-STORE-LOAN-001 (§Mechanism, §Negatives, §Acceptance), `language/borrowing.md` (liveness, write tokens, BA1/BA8) and the gate-3 rule in the borrow final plan. The spec's mechanism ("a later read of … the whole holder inherits them") is violated for view-struct holders passed to calls (F1).
- **strategic-maintainability:** `batch.py` hard-codes one shared argument for nine heterogeneous rows (F4), puts row-specific twins only on the corpus duplicates (F3), and mislabels one diagnostic (F5). The renderer reads the census without writing it, which is correct. The fix belongs in the mechanism or the census, not in a shim.
- **test-adequacy:** neither the batch's twin set nor the corpus has any holder-through-call-result negative. That is the gap that let F1 through. Missing cells: view-struct holder × {Look helper, self receiver, identity, rewrap, library/source-free} × {stale write, reallocation}.

## Evidence (commands and counts)

All runs used `machine.ps1 -Class light` from the reviewer worktree, with private `BUK_CACHE_DIR`/`BUK_CACHE_KEY_DIR` and `BUK_VERIFY=shadow-assert`.
- **Build:** `pwsh ./tools/buk.ps1 build` then `grants`; PASS.
- **Oracle snapshots** (`tools/borrow-matrix.ps1 snapshot`, which always sets the oracle):
  - `F:/Buk-worktrees/rev-gates-1/.buk/rev/snap-oracle/snapshot.json`: 56 cases (33 batch, 23 probes).
  - `.buk/rev/snap-oracle2/snapshot.json`: 11.
  - `.buk/rev/snap-oracle3/snapshot.json`: 8.
  - `.buk/rev/snap-oracle4/snapshot.json`: 8.
  - `.buk/rev/snap-artifact/snapshot.json`: 2, published-artifact.
  - `.buk/rev/snap-sf5/snapshot.json` (published-artifact) and `.buk/rev/snap-sp5/snapshot.json` (source-path): 1 each.
- **Native runs** (`bukc-host build`, no oracle): 12 valid references in `F:/Buk-worktrees/rev-gates-1/.buk/rev/native-results.txt`; 6 unsound probes in `F:/Buk-worktrees/rev-gates-1/.buk/rev/native-results2.txt` (p-e 42, iso-k 42, the rest 7).
- **Attribution:** `git diff --stat 3cf422e1c..1aaf00252 -- src/Buk.Mir src/Buk.Semantics` shows only C11 binder files; no `src/Buk.Mir` change.
- No TRX: no xUnit suite was run, since this surface is case execution.
- Probe sources: `F:/Buk-worktrees/rev-gates-1/.buk/rev/probes/`, `probes2/`, `probes3/`, `probes4/`, `probes5/`.

## Limitations

- No base-compiler execution. The claim that F1 is on main since PR85 rests on the empty `src/Buk.Mir` diff and the spec's pre-fix SEM351 rule.
- The F1 owner location is a hypothesis; `bukc explain borrow` printed no body facts.
- The token rows (2/3/8/9) have no Look-helper route probe: a shared downgrade of a write token cannot leave a function, so there is nothing to return.
- I did not review `merge-census.py`, which is in the same commit but outside this surface.
