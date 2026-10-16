# Review: COINCIDENT-USE-LIVENESS-001: solver liveness soundness and completeness (recheck round 2)

**Verdict: clear.** My round-1 findings F1, F2 and F3 are all fixed. Two new P3 findings are optional to fix and do not block. None of my probes of the new disjoint-sibling rule produced an accepted program that misbehaves.

- Reviewer: claude-opus-5-5 (medium)/buk-reviewer (REV-LIVENESS)
- Candidate: base=5886b4a5c commit=4e315243c tree=c740442bcffd2989a3e77efa6e8942b7e1b0286a
- Delta reviewed: d1903344f..4e315243c
- Rulings applied: BP-R44, BP-R45, BP-R47
- Surface: solver liveness soundness and completeness, plus the new "Disjoint sibling authority" rule
- Lenses: spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture
- Standards (SHA256 at the candidate, unchanged since round 1):
  - fsharp-code-standards.md d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d
  - buk-code-standards.md 2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23
  - buk-stdlib-code-standards.md af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b

**Scope checked:**
- **Code and docs:** the changes to `BorrowAccesses.fs` (`usesBeforeKill`, `loanUses`) and `Relations.fs` (`disjointByCarrier`, read against `provenDisjointLoans`, `carriersByLoan` and how reservations are tracked in `kinds`/`live`); the new raw theories in `BorrowRelationTests`; the 7 new corpus cases; the "Coincident points" and "Disjoint sibling authority" sections of `borrow-solver.md`; the spec and record for round 2.
- **Producers of `DisjointLoans`:** `inheritAuthority`, `addReturnedDisjointLoans`, and `BorrowExports.authenticateReturn`, which rejects a forged `Disjoint` claim.

**How I ran things:**
- **Worktrees:** `rev-liveness-2` at 4e315243c and `rev-liveness-base` at 5886b4a5c, each built with `NuGetAudit=false` for the build command only (disclosed), plus `grants`. Both worktrees are removed.
- **Probes:** private `BUK_CACHE_DIR` and `BUK_CACHE_KEY_DIR`. Each probe was built with `bukc-host build --locked`, run natively, then rebuilt and run with `BUK_RUNTIME_ORACLE=poison-quarantine-v1`. Exit codes were read through pwsh.
- **Raw solver:** `dotnet fsi` against the candidate's `Buk.Mir.dll` (`raw.fsx`, `raw2.fsx`).
- **Tests:** through heavy.ps1, `test -Filter 'FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~DenseParity|FullyQualifiedName~BorrowBaselineProduction'` passed 188/188.
- **Probe sources:** kept under `F:/Buk/.buk/product-workers/coincident-use-liveness-001/reviewers/rev-liveness/r2/`.

## Status of round-1 findings

- **F1 (P1): fixed.**
  - **Change:** `usesBeforeKill` now keeps every value operand, minus places that were moved out at that point. It applies to every kill kind (`lifetimeKills`). Only the instruction's implicit use (the local a field store writes through, or a reclaim's backing) is treated as coming after the kill.
  - **Verified:**
    - The three round-1 use-after-free shapes are now rejected with SEM202 at the reallocating `list.Add`:
      - f1, field store, line 14:9;
      - f6, method reading `self.S`, line 17:9;
      - f8, copy carrier, line 18:9.
    - All three were accepted on the base.
    - New coincident-point shapes are rejected too:
      - g1, nested field `h.In.S = Either(.., h.In.S)`;
      - g2, sub-struct store `h.In = Wrap(.., h.In)`;
      - g3, whole-struct copy carrier `k = h; h = Wrap(.., k)`.
    - The round-1 controls keep their verdicts: f2, f8b, f3, f4, f10, i1, i2, ch1 and l4 are rejected, and c1 gives its two pre-existing diagnostics.
    - The twin runs natively and under the oracle, exit 42.
    - The new corpus cases behave as declared:
      - the 3 fail cases give SEM202;
      - the 3 valid twins exit 42 natively and under the oracle.
    - The 2 run cases that round 2 restores also exit 42 under both: `partition-next-items-across-trips` and `g4b2b2b-ownedarray-mut-loop-after-next`.
    - f9 is still accepted, with oracle 0xDDDDDDDD. Under BP-R45 it belongs to LOOP-CALL-RESULT-ORIGINS-001, so it is outside this review.
- **F2 (P3): fixed.** The parameter is now `lifetimeKills`. The `usesBeforeKill` comment and the spec's Scope bullet state the corrected premise.
- **F3 (P3): fixed.** `borrow-solver.md` now gives the order at a point as issues, then uses, then the kill, then the point's own accesses. The new raw theory `an issue at its own kill point precedes the kill` pins both cases. My raw probe agrees: with the issue at p2 nothing is live and there are no errors.

## New findings

### N1 [severity: minor, P3] A reservation that is only reserved, not active, can act as the disjoint authority

- **Location:** `src/Buk.Mir/Relations.fs:1184-1194` (`disjointByCarrier`).
- **Expected:** BORROW-CORE-001 T2.2 says a reservation authorizes a write only while it is active. The two-phase rule in `borrowing.md` admits writes only from activation.
- **Actual:**
  - The new rule only checks `live[authority]`, and for a reservation that set includes the reserved-but-not-active interval. It also checks `kinds` = `ExclusiveLoan`, which every reservation gets.
  - Raw reproduction ("reserved-only authority" in `raw2.fsx`): reservation l1 is reserved at p0 and activated at p2, carried by c. A write through c at p1 against exclusive l2, with the fact `DisjointLoans (l1, l2)`, gives `errors=[]`.
- **Impact:** No production producer emits a `DisjointLoans` fact that involves a reservation, so I could not produce this from a Buk program. It is defence in depth only.
- **Proposed fix:** require the authority to be an ordinary live loan, or an *active* reservation (`state authority point`). This could also be left to T2.2.

### N2 [severity: minor, P3] The raw theory does not pin two of the rule's conditions

- **Location:** `tests/Buk.Tests/BorrowRelationTests.fs`, theory `a write through a disjoint sibling authority …`.
- **Gap:** every loan in that theory sits on one place, and the write targets that same place. So deleting either of these conditions would leave the theory green:
  - the authority must be an `ExclusiveLoan`;
  - the authority's place must contain the written place (`contains authorityPlace access.Place`).
- **Evidence that the code itself handles both:** my raw probes behave correctly.
  - With a shared authority, the write conflicts with both loans.
  - With the authority on `a.f` and the write on `a.g`, the write conflicts with l2.
  - With the write on `a.f`, there are no errors.
- **Proposed fix:** add `shared-authority` and `authority-place-excludes-write` cases to the theory.

## Soundness questions

### (1) The wider uses-before-kill rule

**Answer:** it is sound.
- **Argument:**
  - The change can only add uses to the solver's input.
  - An added use can only extend a loan's liveness, so it can only turn an acceptance into a rejection.
  - The record shows that each acceptance this round restores comes from the separate disjoint rule (BP-R47), not from dropping a read.
- **Probes:** see F1 above. Every coincident read I built was rejected at the conflicting reallocation: stored local, field, nested field, sub-struct, method receiver, copy carrier and struct copy carrier.

### (2) The new "Disjoint sibling authority" rule

**Answer:** I found no false acceptance.

**Raw probes** (`raw2.fsx`):
- These cases still give `ConflictingAccess`:
  - no disjointness fact;
  - authority dead at the write;
  - authority killed at the write;
  - a carrier that holds neither loan;
  - a shared authority;
  - an authority whose place does not contain the written place;
  - a third overlapping loan that has no fact.
- A forged fact naming an unknown loan, or a loan paired with itself, gives `ContradictoryDisjointLoan` plus the conflict, so it discharges nothing.
- A plain `WriteAccess` is unaffected by the rule.
- An authority issued at the write point is live there and the write is suppressed. This matches the "issues come first" convention.

**Why the production shapes I could think of hold up:**
- **Who writes through a carrier.** A `WriteThroughAccess` comes only from a field store through a local whose type is MutView (`BorrowAccesses.fs:1876-1926`).
- **MutView is move-only.** `let g = f0` gives SEM117, so a copy of the carrier cannot keep an old authority alive after the carrier is reassigned. A merge such as `p = first; if c { p = second }` (probe m4) is accepted and runs 42 under the oracle. A write through the second item meets only loans that are ancestors of its authority or the same authority, or siblings whose regions are disjoint.
- **No stale fact across a backedge.**
  - d1 rejects a split remainder kept across trips while its source is split again: SEM202, `w` read while `keep` is live.
  - m2 and m3 reject a cursor that is reset while an item from the previous trip is live: SEM202 on `v`.
- **Split halves (d2, m6) and generics (m5).** Writes through items of both halves, and through a later item while an earlier one is live, are accepted. Every one runs 42 under the oracle, and each write lands in the element it names.
- **Forged boundary facts.** `authenticateReturn` rejects a result that declares `Disjoint` unless the two results come from distinct exclusive loans that are either on non-overlapping places or carry an existing disjointness fact. The new rule trusts the same producers that the loan-against-loan check already trusted (FN7). It adds no new producer.

### (3) The pn2 precision gain (`run/borrow-solver/coincident-next-remainder`)

**Answer:** the gain is safe.
- **Base vs candidate:**
  - The base rejects it with SEM202 at 20:13 (`first.X = 7` while `it` is live).
  - The candidate accepts it, and it runs 42 natively and under the oracle.
- **The record's argument holds** (`inheritAuthority` carries the item-versus-remainder fact down to the later remainders and items):
  - `first` is element 0;
  - `second` and each later remainder lie in elements 1 and up.

**Two more base-rejected programs are now accepted:**
- m5, a generic function writing through items of a cursor;
- m6, two split halves, each walked by its own cursor.
- **Safety:** both run 42 natively and under the oracle, and both are sound for the same reason.
- **Record impact:** neither is in the corpus, so this does not contradict the record's "no other flip" claim, which is about the corpus, matrix and dogfood. They could be added as run cases.

## Checked with no finding

- **Liveness and witness changes from round 1** are unchanged and still correct. `use2-kill2` still gives `ConflictingAccess` with witness p2.
- **C07 reservations** are unchanged: a reservation used at its kill point is still `DeadLoanUse`.
- **Tests:** 188/188 passed across BorrowRelation, DenseParity and BorrowBaselineProduction. The TRX is under the removed worktree's `.buk/test-results/7790b96a…`.
- **Docs:** the "Disjoint sibling authority" text in `borrow-solver.md` matches the code. The coincident-point bullet lists the uses-before-kill operands and every kill kind.
- **Pre-existing problems I hit (base gives the same result):**
  - an infrastructure error, `ConsumerVerification "HIR027 loop body retires outer local"`, for `var kk = k` on a pattern binding inside a loop (probe h27);
  - the MIR061 ICE in m1 from round 1, already in the census.

## Lenses

- **spec-alignment:** The wider rule matches BP-R44. The disjoint rule matches BP-R47 and FN7, apart from N1, where a reserved-only reservation is not limited to its active interval as T2.2 requires. The F3 convention is stated and pinned.
- **strategic-maintainability:**
  - Both changes sit in the owning code: the use producer and the solver's access check.
  - The disjoint rule is written in the same style as the neighbouring `authorizedByCarrier` and is not a parallel path.
  - The comments are accurate.
- **test-adequacy:**
  - Fail cases with valid twins now cover field stores, methods and copy carriers.
  - The raw theories cover the main conditions of the new rule.
  - Gaps: the two conditions in N2, and the m5/m6 precision shapes, which are not in the corpus.

## Limitations

- **Source-free producer.** I did not build a two-package `.bki` producer with a `Disjoint` result. That trust boundary is the same one the loan-against-loan check already relied on.
- **Async/await** across a coincident kill was not probed, as in round 1.
- **No full corpus or matrix run.** For corpus-wide and matrix parity I relied on the record (4841/4841 and 4/4) plus my 15 corpus re-executions.
- **Not reproducible as a program:** N1 is shown only with raw solver input.

Final identity addendum: treeIdentity c740442bcffd2989a3e77efa6e8942b7e1b0286a
