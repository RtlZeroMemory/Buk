# BORROW-SOUNDNESS-INTEGRATION-001 integration record

Writers: SOUND-INT-1, then SOUND-INT-2 from BP-R89 (Claude Opus 5.5, medium effort), each the sole
writer of the integration worktree `slice/borrow-soundness-integration-001`, created at origin/main `62e65c837` (Sprint 1,
BORROW-BASELINE-001, BUILD-RUNTIME-PATCH-001 and the Std plan docs already landed). The
[specification](../../slices/BORROW-SOUNDNESS-INTEGRATION-001.md) names the members and the
acceptance. Each member was reviewed and settled at Tier C on its own branch; this record owns the
merge provenance, the conflict resolutions and the interaction evidence of the combined candidate.

## Member merges

Every member is merged with `git merge --no-ff`, in this order. Member branches stay frozen;
corrections belong to this branch.

| Order | Member | Settled head | Merge commit | Conflicts |
| --- | --- | --- | --- | --- |
| 1 | C33 SCRATCH-CLAIM-CONTAINER-ESCAPE-001 | `53b7f2695` | `a3ded82ab` | 2, docs only |
| 2 | C06 COINCIDENT-USE-LIVENESS-001 | `260794407` | `19d02df7f` | 1 file, 2 hunks (tests) |
| 3 | JOIN FALLIBLE-JOIN-DISPOSITION-001 | `5a3b9b371` | `70171d2d2` | none |
| 4 | LOOP LOOP-CALL-RESULT-ORIGINS-001 | `2d04bbcf2` | `745542c97` | none |

## Conflict resolutions

### C33 (merge `a3ded82ab`)

- `development/decision-log.md`: main appended the 2026-10-15 sections (GATE-CEIL1 and the Std plan
  rows through SR39); C33 appended its 2026-10-14 proposal section (CB1). Both are new trailing
  sections with no shared row. Result: main's sections, then C33's section, separated by a blank
  line. Neither side's text changed.
- `roadmap/assessments/borrow-baseline-oracle-001/README.md`: main added the "Detection limits"
  bullets (REV-BB-GATE final r1 F2) to the guarantees list; C33 added the dated section "control
  (iii) after the C33 fix". Result: main's bullets close the list, C33's section follows. Neither
  side's text changed.

### The CB1 id

The decision log has exactly one row with id CB1: C33's proposal row ("A Change input may be a
retention source for allocation backing only"). COMPILE-SCALE-001's CB1 ("Linear scaling") is a
criterion row in that slice's specification and its 2026-09-26 assessment, not a decision-log row.
The id still collides across documents. Coordinator ruling: keep CB1 unchanged in this bundle,
because renaming would churn diagnostic text, reviewed pins and census keys of a settled Tier C
member.

Open programme item: when the Change-input retention decision is ruled (Sprint 4, with BB1-BB3),
that slice gives it a fresh unique id and renames every occurrence in one change: the decision-log
row, the MirSourceDiagnostics and MirModel text, the corpus and borrow-matrix case names and the
census keys.

### C33 focused run on the merged tree

- Selection under `BUK_VERIFY=shadow-assert` (C33's BP-R80 selection): PerfParity, RuntimeOracle,
  ModeParity, BorrowDiagnosticTests, FfiTests, FactProducerGateTests, MirVerifierTests and
  BorrowRelationTests. TRX `.buk/test-results/5a4a2000ccce4b91ad7c975fd763598b/…_18_40_19_net10.0.trx`:
  1,223 executed, 1,222 passed, 1 failed.
- The failure is the expected Sprint 1 pin: RuntimeOracleTests "BP-R32 confirmed soundness probes
  retain today's outcome", case `bp-r49-closure-token-scratch-escape`, expected `accepted`, got
  `rejected`. Sprint 1 pinned the BP-R49 closure-token escape as accepted (oracle violation) and
  wrote that the owning repair must flip it. C33 is that repair. Resolution: the case now asserts
  rejection with SEM351 in both instrumentation modes. The other C33 cohort pins already held.

### C06 (merge `19d02df7f`)

- `tests/Buk.Tests/BorrowRelationTests.fs`, hunk 1 (C05 raw dead-alias theory, the
  `killAtWrite = false` branch): main asserted the exact error list
  `[ConflictingLoans(p0, l1, l2); ConflictingAccess(p1, l1, WriteThrough)]`; C06 asserts each error
  with `Assert.Contains`. Result: C06's side. C06's solver change makes a use at a loan's own kill
  point keep the loan live, which can add errors to this raw input; the two conflicts the theory is
  about are still asserted.
- Same file, hunk 2 (C06 raw coincident theory): main's lines were Sprint 1's BP-R32 pin ("a loan
  whose only use is at its own kill point is live nowhere ... COINCIDENT-USE-LIVENESS-001 must change
  these lines"); C06 replaced them with the repaired expectation and added the theory "a loan used
  at its own kill point is live from its issue through that use" and its siblings. Result: C06's
  side; main's pin is exactly what the repair was required to change.
- `tests/fixtures/perf-parity/t3-7.json` and `t4-4.json` merged without conflict: C06's
  relations/4 and relations/89 hashes with their `#coincident-use-liveness` note, beside C33's
  rounds 1-2 rows.

### C06 focused run on the merged tree

- Selection under `BUK_VERIFY=shadow-assert`: BorrowRelationTests 152, DenseParityTests 9,
  BorrowBaselineProductionTests 32, RuntimeOracleTests 80 and the 14 `borrow-solver/` corpus cases.
  TRX `.buk/test-results/97839c210ad94650a5351906e82f0f65/…_18_51_05_net10.0.trx`: 287 executed,
  283 passed, 4 failed.
- The four failures are the Sprint 1 BP-R32 pins of the C06 cohort (`bp-r32-c06-coincident-uaf`,
  `bp-r44-c06-f1`, `-f6`, `-f8`): expected `accepted`, got `rejected` with SEM202 in both modes. C06
  is the owning repair. Resolution: those cases now assert SEM202 rejection in both modes.

### JOIN (merge `70171d2d2`)

No textual conflict. Focused run under `BUK_VERIFY=shadow-assert` (JOIN's round-3 selection without
the full corpus: MustDropUseTests, MirVerifierTests, MirBorrowTests, FactProducerGate,
CapsuleDispatch, HirCallSummary, GenericCopyBound, OwnershipDefinitionGate, MirLocalNumbering,
CompilerPrimitiveInventory, CorpusHeader, RuntimeOracleTests, and the corpus cases whose path names
`control/` or `memory-safety`). TRX `.buk/test-results/a9ab51368c704a7494cacefa3efcec88/…_18_57_19_net10.0.trx`:
2,942 executed, 2,934 passed, 8 failed.

- Seven failures are the Sprint 1 BP-R32 pins of the Join(a) cohort (`join-a-p-assign`, `-letty`,
  `-match`, `-nested`, `-struct`, `-tuple`, `-var`): Sprint 1 pinned the published
  `Committed(Eat)` and exit 42. JOIN is the owning repair: each Save is now SEM174 in both modes and
  publishes no disposition. Resolution: those cases assert SEM174 and no published facts.
  `join-a-p-let` (SEM149 first) and `bp-r61-mutview-retention` (the open BB1 row) still hold.
- One failure is an interaction between C33 and JOIN (below, BP-R85).

### Interaction C33 x JOIN: a write token inside a taken aggregate (BP-R85)

JOIN's new run pin `run/control/fallible-take-mutable-alias-open-row` (the BP-R61 R3-1 open row,
exit 42) is SEM351 on the merged tree at `Keep3` (`func Keep3(take vh: VH, take l: List[i32])
{ vh.V.Set(...) }`, `VH` a struct with a `MutView[Holder]` field): C33's callee rule fails closed
for a value from another parameter stored through a write token inside an aggregate argument. That
was the whole of C33's fail-closed scope: values from the same aggregate, or read through an input,
still escaped until BP-R89 to BP-R91 (next section).

C33's record says this shape is "not expressible today" ("a token inside an aggregate argument
(`take h: Slot` with a MutView field is SEM173 ...)"). That is wrong: origin/main accepts
`take vh: VH` when the owner argument is a local (SEM173 is only the call-result-argument form). The
C33 record sentence is corrected here, not in the member record (member branches stay frozen).

Executed on both compilers (base: origin/main `62e65c837` in the temporary worktree
`F:/Buk-worktrees/sound-int-base`; candidate: this branch), runner `.buk/int-s1/probe-run.sh`:

| Probe | origin/main | Candidate | Pinned as |
| --- | --- | --- | --- |
| i1: Keep3 shape, the list allocated in `scratch as temp`, stored into the outer `arr` | accepted; native 42; oracle exit `0xDDDDDDDE` (poison read: use-after-free) | SEM351 at Keep3 | `fail/memory-safety/scratch-claim-container-token-aggregate-scratch` |
| i2: the direct-token twin (`Keep(w, take l2)`) | accepted; native 42; oracle `0xDDDDDDDE` (use-after-free) | SEM329 at the scratch region | `fail/memory-safety/scratch-claim-container-token-direct-scratch` |
| i3: the Keep3 shape with an outer-allocated list (sound) | accepted; native 42; oracle 42, no violation | SEM351 at Keep3 (false rejection, fail-closed) | `fail/memory-safety/scratch-claim-container-token-aggregate-outer` |

Ruling BP-R85:
- The Keep3/SaveViewStruct shape leaves JOIN's run case and becomes
  `fail/control/fallible-take-mutable-alias-aggregate-token` (SEM351 at Keep3). The run case keeps
  the other three R3-1 shapes (Keep, Keep2, StashSp) and exit 42 (the SaveSpan fallback becomes 22
  so the sum stays 42).
- i1, i2 and i3 are pinned as above. All four new pins are mirrored in `tests/borrow-matrix/g10b`
  (borrow-matrix run 4/4 ok, `.buk/int-s1/matrix-bpr85b`); the corpus selection passed 39/39
  (TRX `a1818553…`).
- Census row `residual/token-inside-aggregate-callee-store`: C33 fails closed on a store, through a
  write token inside a taken aggregate, of a value from another parameter (the scope BP-R85 actually
  covered; BP-R89 to BP-R91 widen it to every source outside the token's own referent);
  re-admitting i3 needs a NEW mechanism (caller-side retention through aggregate token fields);
  owner BORROW-PRECISION-001; reproduced by i3, unsafe twin i1.
- The BP-R61 R3-1 open BB1 row keeps its other shapes and notes that the Keep3 shape is now covered
  by the C33 rejection plus the new residual.
- i1 and i2 are wrong code on origin/main fixed by the bundle (verdict-move table).

### Write tokens held inside an aggregate (BP-R89, BP-R90, BP-R91)

BP-R85 claimed that C33 fails closed on any write token inside a taken aggregate. That held only when
the stored value came from another parameter (i1, Keep3). The bundle final review found the gap
(rev-c33-sound F1, rev-sound-int F1), and SOUND-INT-2 found four more shapes of it. All are
pre-existing on origin/main:
- In the callee, `BorrowForwarding.incomingDependencies` skipped every source whose root is the
  target parameter (`source.Root <> target`). For a token inside an aggregate, that root is the
  aggregate, so a sibling field or another token's referent passed.
- A value the body derives by reading through an input (`source.GetChecked(0)`, then a claim) was
  checked only for a callable. The callee relied on the caller's retention into the token's
  referent, which exists only for a top-level token argument (`BorrowIssue.writeTokenRetentions`).
- In the other direction, the caller keeps only a top-level token's referent backing. So a value
  read through a token held inside an aggregate, and stored through a top-level token, had no
  retention either.

**Fix (one owner, fail closed, rulings BP-R89 and BP-R91).** `incomingDependencies` now takes the
written place.
- A store through a token held inside a non-token parameter (a Take struct or tuple) admits only a
  value read out of that token's own referent: a place under the shortest prefix of the written
  place that is typed as a write token. Any other source escapes (SEM351). That covers sources from
  the same aggregate or another parameter, and values the body read through any input. A closure
  capture pairing and a stated retention do not admit it, because neither reaches the caller's
  referent.
- For a store through a top-level token, an allocation-backed value read through a token held
  inside another, non-token parameter escapes as well (n5).
- The input a value was read through is also found through a local copy of an input view (a `Span`
  parameter copied to a local), using the recovery's entry origin at the read (n4).

No caller-side change and no new mechanism: the false rejections join
`residual/token-inside-aggregate-callee-store` (BORROW-PRECISION-001, NEW: caller-side retention
through aggregate token fields).

Executed on both compilers with `.buk/int-s2/probe-run.sh`. Exits are read through pwsh, because
Git Bash truncates 32-bit codes. Base is origin/main `62e65c837`; candidate is this fix.

| Probe | Shape | origin/main | Candidate | Pinned as (`fail/memory-safety/scratch-claim-container-token-…`) |
| --- | --- | --- | --- | --- |
| j1 | the list in a sibling field of the taken aggregate | accepted; native 42; oracle `0xDDDDDDDE` | SEM351 | `aggregate-self-field` |
| j2 | two tokens in one aggregate; W's holder stored through V | accepted; oracle `0xDDDDDDDE` | SEM351 | `aggregate-two-tokens` |
| x11 | a destructured taken tuple `(MutView[Holder], List[i32])` | accepted; oracle `0xDDDDDDDE` | SEM351 | `tuple-self-field` |
| x8 | x11 forwarded to a direct-token callee | accepted; oracle `0xDDDDDDDE` | SEM351 | `tuple-self-field-forward` |
| n1 | a claim read through a sibling token of the aggregate | accepted; oracle exit 125, violation | SEM351 | `aggregate-claim-sibling-token` |
| n3 | aggregate destination, a top-level MutableSpan source | accepted; oracle 125, violation | SEM351 | `aggregate-claim-token-input` |
| n4 | aggregate destination, a Span source | accepted; oracle 125, violation | SEM351 | `aggregate-claim-span-input` |
| n5 | top-level destination, the source token inside a taken aggregate | accepted; oracle 125, violation | SEM351 | `held-token-claim-source` |
| each `-outer` twin (storage outside the region) | sound | 42 native and oracle | SEM351 (false rejection, residual row) | `<name>-outer` |
| n2 | an aggregate token storing back a value from its own referent | 42 / 42 | 42 / 42 at BP-R91; moved by BP-R92 (below) | `run/memory-safety/…-aggregate-own-referent-valid` (now its allocation-free form) |

Every pin is mirrored in `tests/borrow-matrix/g10b`.

**Unchanged on the fix tree** (soundness regression set; base outcome in brackets):
- j3, j4: SEM329 [accepted, poison read]; their valid twins 42/42.
- j5: SEM351 [accepted, poison read].
- j6 and x1: SEM202 [SEM202].
- x2 to x7, x9, x10: SEM351 [accepted, poison read].
- i1: SEM351. i2: SEM329. i3: SEM351.
- t6, t17: SEM351 [MIR032]. t6b, t16: SEM351 [accepted, oracle 125].
- n6 (the top-level form of n4): SEM351 [accepted, oracle 125]; its twin 42/42.
- JOIN's run case `fallible-take-mutable-alias-open-row`: 42/42.
- The BP-R85 pins as pinned.

**BP-R38 against `5a8f076d5`.**
- Matrix store: `.buk/int-s2/snap-work`, 3,172 cases. The 3,154 cases in common with `.buk/int-s1/snap-cand` show 0 verdict moves and 0 text or position changes. The 18 new cases are the 17 new mirrors and the BP-R88 Collect mirror, and each runs `ok`.
- Reviewer probe store: `.buk/int-s2/rsnap-work`, 234 cases, 0 moves against `rsnap-cand` and `rsnap33-cand`.

So no case that exists before this fix moves.

Focused runs on the fix commit `15876e303` (temporary worktree `F:/Buk-worktrees/sound-int-2-work`,
kept for the owner's cleanup), counted from the TRX:
- shadow-assert: BorrowBaselineLedger, BorrowBaselineReplay, RuntimeOracle, BorrowRelationTests,
  BorrowRelationNativeTests, FfiTests, NativeConcurrencyTests, MirVerifierTests: 848/848, TRX
  `.buk/test-results/caf70f7f3f4247c9a49d9778ba1cb850/k3nig_NULLPTRXDE_2026-10-15_22_37_15_net10.0.trx`;
- shadow-assert: the whole corpus, 5,001/5,001, TRX
  `.buk/test-results/7352861db3d543e58536d91fc5a55185/k3nig_NULLPTRXDE_2026-10-15_22_49_16_net10.0.trx`;
- Production: the corpus with BorrowBaselineLedger, FfiTests, NativeConcurrencyTests and
  RuntimeOracle, 5,381/5,381, TRX
  `.buk/test-results/8cce0cc9a2da4dbebba4a5f25bd5a9a6/k3nig_NULLPTRXDE_2026-10-15_22_56_13_net10.0.trx`.

### Nested write tokens and the whole held-token family (BP-R92, anchors R2-1)

**What was still accepted.** The bundle final review round 2 (rev-c33-sound, F1) found z1 and z2, a
store through a token whose referent itself holds write tokens. In `view struct VW { B: MutView[Holder];
D: MutView[Holder] }`, a holder replaced out of `a.D` (its Box in scratch) is stored through `a.B`
into outer storage. Both are accepted on origin/main and on `792691a08`; z2 is also accepted
source-free in published-artifact mode. The oracle reads poison.

SOUND-INT-2 found two more members of the family, also wrong code on origin/main:
- z4: another input stored through `a.B`, a token inside a top-level token's referent;
- z6: a list allocated in the callee's allocator parameter, which the caller passes as the scratch
  allocator, stored through a token inside a taken aggregate.

**Fix (fail closed for the whole family, ruling BP-R92, same owner).**
`BorrowForwarding.tokenStore` classifies every store through a write token:
- `CallerRetained`: the only token on the written path is a top-level token parameter, and its
  referent can hold no write token. The caller retains its other arguments there (BP-R46 B).
- `HeldToken`: every other store, held inside an aggregate or reached through another token's
  referent. Its token is the **longest** token-typed prefix of the written place. The type walk
  `referentTypeAt` reads through view payloads, so `a.B` and `g.A.B` are typed.

A `HeldToken` store admits only a source under that same token, with no nested token on the
destination path or the source path. A nested token is any token whose referent type is in
`MirFacts.typesHoldingAny` over the write-token types and type parameters, or whose referent is
unknown. The store's allocator-parameter backing is a dependency too (z6). The caller's
`writeTokenRetentions` is unchanged.

**Every admission condition left in `incomingDependencies`, and why it is sound with held and
nested tokens:**
1. **A value that is neither callable nor allocation-backed is not a dependency.** It carries no
   allocation backing or capture loans. Its view loans are checked by `storesIncomingBorrow` and
   `storesCarriedLoan`, independently of token nesting. A held token's allocator argument is the one
   exception, and it is now a dependency (z6).
2. **Own referent (`HeldToken`).** A source under the longest token prefix of the written place,
   with no nested token on either path, stays in the same caller storage. That referent can hold no
   token, so it reaches no other storage.
3. **The same-root skip (`CallerRetained` and Change targets).** The source lies inside the one
   top-level token's referent, which holds no token. This is the same argument as condition 2.
4. **`capturedTogether` (`CallerRetained` and Change targets only).** The closure's creator retains
   its captures into each other (BP-R49) for a top-level token or a Change input. It is never
   consulted for a held or nested token.
5. **`retainedSource` (`CallerRetained` and Change targets only).** The caller enforces a stated or
   inferred retention into the target argument. For a top-level token that argument's carrier is
   its referent (`writeTokenRetentions`). It is never consulted for a held or nested token.
6. **The top-level-token filter (`not tokenReferent || tokenCallable || uncoveredSource`).** The
   caller retains each other argument into the referent, type-directed (BP-R46 B, BP-R74). A
   callable from a token escapes (BP-R75). A source read through a token held inside an aggregate,
   or through a nested token, escapes too, because the caller keeps only a top-level token's own
   referent backing.
7. **`tokenInput` (`CallerRetained`, values derived in the body).** A non-callable read through a
   top-level token with no held or nested token on its path is the caller's `ReferentBacking`
   retention (BP-R75). Every other read escapes (n5 and the nested source path).
8. **A derived value with no input found by `inputRead` (`HeldToken`).** It is the body's own value.
   Its allocation backing is either a local scratch region, checked by `storesLocalAllocation`, or a
   parameter allocator, which is a dependency under condition 1 since z6.

There is no Copy-type admission in `incomingDependencies`.

**Diagnostic (anchors R2-1).** A store through a write token reports its own kind,
`AllocationBackingEscape(ThroughWriteToken(holder, tokenPath, nested, sourceMode, holderMode))`.
The text names the token path and the holder's real mode. It gives no `backed_by` advice, because no
contract can name a token's referent:
- "'Keep4' stores a value that keeps the allocation backing of Take input 'vh' through write token
  'vh.V', which Take input 'vh' holds; the caller cannot retain into that token's referent";
- "'Mv' … of Look input 'a' through a write token inside the referent of write token 'a', Look
  input 'a'; …";
- "'Move' … of Take input 'ss' through write token 'slot', Look input 'slot'; …".

The advice is "pass each write token as its own parameter, or store the value in the caller".
BorrowDiagnosticTests pins all three texts and asserts that no note contains `backed_by`.
`IntoChangeInput` keeps only true Change-input targets. j2's first diagnostic moves from 17:144 to
17:108: its `Replace` of an allocator-backed holder through `vw.W` is now rejected first.

**Probes on both compilers** (base origin/main `62e65c837`; candidate this fix; exits read through
pwsh):

| Probe | origin/main | Candidate | Pinned as (`…-token-`) |
| --- | --- | --- | --- |
| z1 | accepted; oracle `0xDDDDDDDE` | SEM351 | `aggregate-nested-token` |
| z2 | accepted; oracle `0xDDDDDDDE` | SEM351 | `nested-token-referent`; source-free `g10b/sf-scratch-claim-nested-token` (producer SEM351 in both library modes) |
| z4 | accepted; oracle `0xDDDDDDDE` | SEM351 | `nested-token-other-input` |
| z6 | accepted; oracle `0xDDDDDDDE` | SEM351 | `aggregate-token-allocator` |
| each valid twin (outer storage) | 42 native and oracle | SEM351 (false rejection, residual row) | `<name>-outer`, and `sf-…-nested-token-valid` |
| z3 (`take VW` by value) | SEM125 | SEM351 | not pinned (reviewer probe) |
| z5 (a source token whose referent holds tokens) | SEM117 | SEM117 | not pinned (rejected earlier) |
| z7 (a top-level token, allocator parameter) | accepted; oracle `0xDDDDDDDE` | SEM329 (caller) | not pinned |
| k1 to k7 (tuple, Option, generic, nested, closure) | accepted, poison read (k3b SEM351) | SEM351, twins SEM351 | reviewer probes |

**BP-R91's own-referent run pin.** It moves: it allocated its replacement in the allocator
parameter, which is the z6 class. With a scratch allocator passed, it would leak scratch storage
into the outer array, so it is now a false rejection of that class. The run pin
`run/memory-safety/scratch-claim-container-token-aggregate-own-referent-valid` now holds the
allocation-free form, which replaces with an empty holder: 42 native and oracle on both compilers.

**BP-R38 against `792691a08`.** These ran on the temporary worktree's fix commit `f17949cfb`. The
base used the INT compiler (code `b3c64207d`).
- Matrix store: 3,182 cases on each side, all in common. The 10 verdict moves are all new BP-R92
  mirrors:
  - 5 unsafe z cases, including the source-free z2: accepted with a poison read, now SEM351.
  - 5 outer twins: 42, now SEM351. These are the residual row.
- The remaining changes are diagnostic only: 19 cases, all held-token pins of BP-R85 to BP-R91. 17
  change text only (the new ThroughWriteToken wording). The two j2 pins (`aggregate-two-tokens`
  and `-outer`) change position.
- No other case moves.
- Reviewer probe store: 234 cases, 0 verdict moves, 1 text change (`join/mutviewstruct`, the new
  wording).
- Source-free z2 in both library modes: `source-path` and `published-artifact`, both cases `ok`
  (producer SEM351, `// expect-stage: producer`).

**Focused runs on the fix commit**, counted from the TRX, with the filter: corpus,
BorrowBaselineLedger, BorrowBaselineReplay, RuntimeOracle, BorrowRelationTests,
BorrowRelationNativeTests, FfiTests, NativeConcurrencyTests, MirVerifierTests, BorrowDiagnosticTests
and FactProducerGateTests.
- **Shadow-assert:** 5,947 of 5,947 passed. TRX
  `.buk/test-results/bdbfd3dd02b44f68b6d38f669ebea517/k3nig_NULLPTRXDE_2026-10-16_09_21_14_net10.0.trx`.
- **Production:** 5,946 of 5,947 passed. TRX
  `.buk/test-results/a5c3604a020849ff957ec63d2344ae22/k3nig_NULLPTRXDE_2026-10-16_09_46_26_net10.0.trx`.
  - The one failure: "oracle scratch exits over a growing quarantine grow linearly", 169 ms then
    923 ms. The machine was loaded, and the run took 25 minutes instead of about 7. That test
    measures runtime-oracle timing, which this compiler change does not touch.
  - Rerun once by itself: RuntimeOracleTests 80 of 80. TRX
    `.buk/test-results/d5dbeeafb68b4ba490cfb273ce553f06/k3nig_NULLPTRXDE_2026-10-16_10_12_33_net10.0.trx`.
    Recorded as infrastructure.

### LOOP (merge `745542c97`)

No textual conflict (`compiler/borrow-solver.md` merged C06's and LOOP's sections automatically).
Focused run under `BUK_VERIFY=shadow-assert`: BorrowRelationNativeTests 76, BorrowRelationTests
152, DenseParityTests 9, RuntimeOracleTests 80, and the corpus `borrow-loop-call-result` (54) and
`borrow-solver` (14) cases. TRX `.buk/test-results/10e6ec0b819a415a82b0236155c76c42/…_19_07_21_net10.0.trx`:
385 executed, 382 passed, 3 failed: the Sprint 1 BP-R32 pins of the loop cohort
(`bp-r45-loop-call-result-f9`, `-f9b`, `-f9c`), now SEM202 in both modes. LOOP is the owning repair;
those cases assert SEM202. With that, every BP-R32 case except BP-R61 asserts its rejection.

## Sprint 1 pins and the census (BP-R77, BP-R86)

### Pins the repairs flip

Sprint 1 pinned each confirmed defect at its accepted outcome and said the owning repair must flip
the pin. On the merged tree:

| Pin | Sprint 1 | Now | Repair |
| --- | --- | --- | --- |
| RuntimeOracleTests BP-R32 theory, `bp-r49-closure-token-scratch-escape` | accepted, oracle violation | SEM351, both modes | C33 |
| same theory, `bp-r32-c06-coincident-uaf`, `bp-r44-c06-f1`/`f6`/`f8` | accepted, oracle poison | SEM202, both modes | C06 |
| same theory, `join-a-p-assign`/`letty`/`match`/`nested`/`struct`/`tuple`/`var` | accepted, published `Committed(Eat)`, exit 42 | SEM174, no published disposition | JOIN |
| same theory, `bp-r45-loop-call-result-f9`/`f9b`/`f9c` | accepted, oracle poison | SEM202, both modes | LOOP |
| BorrowBaselineLedgerTests "BP-R22 census probes", `bp-r22-holder-from-scratch-mir062` | internal error MIR062 | SEM351 (the language-required located rejection; BP-R66) | C33 |
| new theory BorrowBaselineLedgerTests "BP-R28 C33 cohort probes are rejected after the soundness bundle" (7 probes) | not pinned (gap `current-execution-in-ledger`) | SEM351 each | C33 |

`join-a-p-let` (SEM149 first) and `bp-r61-mutview-retention` (open BB1 row) keep their pins.

Two fault injections of "injected reconciliation faults are refused" used unrepaired rows:
- `c33-adjudicated-on-acceptance` used `claim/C33/c1`.
- `join-a-shrinkage` used `fallible-join/a/p-struct`.

Those rows now carry their reviewed repair. `join-a-shrinkage` removes it first and still proves that
shrinkage without a reviewed repair is refused.

With the repairs attached, nothing tied an `adjudicated` soundness row to a rejecting observation
(rev-sound-int F2, BP-R90). The ledger validator now adds that check: an `adjudicated` row that is
`sprintOneOpenSoundness` or of kind `soundness` must have every current observation `rejected`.
The one exception is the BP-R22 MIR062 row's expected `internal-error`. The message is
"soundness closure on an unrejected observation". `c33-adjudicated-on-acceptance` keeps C33's repair
attached and expects that message.

RuntimeOracleTests no longer asserts `Assert.Empty facts` for the repaired Join(a) cases (BP-R90 F6).
A rejected program publishes no facts at all, so that assertion proved nothing; the SEM174 rejection
in both modes is the check. The optional success-path Collect twin was not added: native success-path
discharge counting needs the claim-retaining Collect form, which is CB1's.

### Census script

[census-integration.py](census-integration.py), run once on the integrated tree against base
`62e65c837`; a second run changes nothing. It:
- re-pins the six drifted `sourceFiles` (the C33 spec, BorrowRelationNativeTests, ModeParityTests,
  `language/borrowing.md`, `compiler/borrow-solver.md`, BorrowRelationTests); each is in
  `git diff --name-only 62e65c837`;
- re-pins 14 test-method cases with method-body identity: 9 bodies identical (C04 T1a-c, C07,
  C09, the ModeParity and BorrowRelationNative methods), 5 changed by C06 (C05 T2/T2b/T2c, whose
  `killAtWrite=false` branch now asserts each conflict with `Contains`, and C06 coincident/after);
- re-projects the one changed file case (`tests/fixtures/runtime-oracle/c1-read.buk`, rewritten by
  C33) through `tools/borrow-matrix.ps1 census`; its two Sprint 1 observations, made on the old
  input, move to `historicalObservations`;
- adds 42 corpus cases (projected) and 14 rows: C33's table (`residual/CB1/*` x5,
  `precision/v11-call-result-backing-loan`, `residual/token-allocator-or-look-claim-retained`,
  `residual/token-referent-buffer-backing`, `diagnostic/scope-end-first-carrier-name`), BP-R85's
  `residual/token-inside-aggregate-callee-store`, and JOIN's BB1 class
  (`false-rejection/BB1/fallible-take-sound-false-rejections`,
  `false-rejection/BB1/fallible-take-use-handed-back-owner`), and the n9 and h27 rows (BP-R86). The
  cases are the member pins and the BP-R87/BP-R88 pins, the n9 and h27 probes, the C33 twins named
  below, and the 16 BP-R89 to BP-R91 pins. C33's `internal-error/v6-holder-mir062`
  is the existing row `integration-observation/BP-R22/holder-from-scratch-MIR062`, so it is
  adjudicated there instead of duplicated;
- gives the CB1 rows the unsafe twins of C33's record table: `scratch-claim-container-collect` (c1)
  for the Collect rows, `-loop` (c3) for the loop row, `-change-shared-helper` for
  `claim-change-to-change-store`. The two BB1 rows get JOIN's `join-a-p-assign` defect shape
  (BP-R90 F3);
- closes 18 soundness rows through `contractRepair` {slice, the copied member final-clear review in
  [member-reviews/](member-reviews/) and its SHA-256, the flipped pins}: `claim/C33/c1`, `c3`,
  `read-through-control`, the three BP-R28 C33 rows, BP-R49 closure-token, the eight
  `fallible-join/a/*` (`p-let` on its own argument: SEM149 then SEM174 before and after, no flip,
  so its repair lists no flipped pin, BP-R90 F4), BP-R32 C06, `member-observation/SOLVER/raw/C06-coincident` and BP-R45. Each keeps
  status `open` with the single gap `current-execution-in-ledger` (plus the Join rows' retained
  historical-pin gaps), as TOTAL-VERIFY's closures do: an `adjudicated` status needs a portable
  observation anchored to an executed compiler identity, which the final tree's S3 provides;
- notes on the BP-R61 row that its Keep3 shape is now covered by the C33 rejection and the new
  residual; the row stays open (BB1, Sprint 4).

Counts after the script: 581 rows, 355 cases, 417 applicable open rows; partitions programme-owned
138, residual 8, unassigned 435. (Before BP-R89 to BP-R91 and the twin cases: 581 rows, 336 cases.)

Member reviews copied (never moved): C33 `sound-r4`, `precision-r4` (final `53b7f2695`) and
`anchors-r2` (context; the anchors surface is rechecked at the bundle's final review); C06
`liveness-r2`, which cleared `4e315243c`, before the small follow-ups up to the settled head
`260794407`; JOIN `join-r4` (`5a3b9b371`); LOOP `loop-r2` (`2d04bbcf2`).

Ledger run after the script, under `BUK_VERIFY=shadow-assert` (BorrowBaselineLedgerTests, the Replay
classes, RuntimeOracleTests): TRX `.buk/test-results/f65fe60bc8744cc581659a0d2658329f/…_19_37_44_net10.0.trx`,
269 executed, 269 passed.

## Interactions and verdict moves against origin/main (BP-R38)

Both compilers executed every case: the base is origin/main `62e65c837`, built in the temporary
worktree `F:/Buk-worktrees/sound-int-base` (left in place for the owner's cleanup); the candidate is
this branch. Borrow-matrix runs execute every accepted case under
`BUK_RUNTIME_ORACLE=poison-quarantine-v1` (a run exit of 125 with the marker is a detected violation;
`0xDDDDDDxx` exits are poison reads).

### Borrow-matrix store snapshot

`tools/borrow-matrix.ps1 snapshot -Path tests/borrow-matrix` on both compilers (3,154 cases each,
all common; `.buk/int-s1/snap-base`, `.buk/int-s1/snap-cand`; comparison script
`.buk/int-s1/snapdiff.py`):
- 50 verdict moves, every one in a case file that is new on this branch (absent on origin/main):
  C33's `g10b` pins and the four BP-R85 mirrors. No case that exists on origin/main moved.
  - 48 move from accepted to rejected:
    - 36 C33 wrong-code pins: oracle exit 125 with the marker on origin/main;
    - 2 BP-R85 pins i1 and i2: poison reads (`0xDDDDDDDE`) on origin/main;
    - 10 sound programs that the members pin as rejected, each a documented residual:
      `claim-change-to-change-store`, `g10b-collect-…`, `g10b-loop-…` and
      `g3c/default-collect-claim-change-helper` (exit 41; `residual/CB1/*`), the four `-unstored`
      token pins (`residual/token-allocator-or-look-claim-retained`,
      `residual/token-referent-buffer-backing`), and BP-R85's `token-aggregate-outer` and
      `fallible-take-mutable-alias-aggregate-token` (`residual/token-inside-aggregate-callee-store`).
  - 2 move from rejected to accepted: `scratch-claim-container-closure-call-retention-valid` and
    `token-callable-frame-store-valid` (C33 precision gains, oracle exit 42, no violation).
- 35 cases change diagnostic text or related spans only (verdict, codes and positions equal except
  one related-span change in `g10b/token-callable-frame-store`). All come from C33 commits (the only
  member that touched `MirSourceDiagnostics`): the PastScratchRegion wording ("keeps the allocation
  backing of scratch region …", BP-R30 P1), the dependency-generic anchor (BP-R24), the closure
  subject (BP-R30 P2), the CONFREF1 refine text and the write-token authority text.

### Reviewer probe sets

The reviewers' probes, copied into `.buk/int-s1/rprobes` with a deps header (234 cases: C33 sound
and precision 73, C06 66, JOIN round 4 61, LOOP 34), snapshotted on both compilers
(`.buk/int-s1/rsnap*`):

| Set | Unchanged | Moved | Moves |
| --- | --- | --- | --- |
| C33 (sound, precision, source-free) | 47 | 26 | 19 accepted with oracle 125 -> SEM351 (wrong code fixed); 2 internal errors -> SEM351 (t6, t17); precision costs p06 (CB1), q4, q5, r4 (`residual/token-allocator-…`), r3b (`residual/token-referent-buffer-backing`), all documented |
| C06 | 52 | 14 | 12 accepted with poison reads -> SEM202 (f1, f2, f6, f8, f9, r2 f1/f2/f6/f8/f9/g1/g2); 2 rejected -> accepted (r2 m5, m6: the documented BP-R52 gains, oracle 42) |
| JOIN | 20 | 41 | 36 accepted -> SEM174 (the documented defect shapes and the BB1 sound rows); mutviewstruct -> SEM351 (BP-R85); mutviewparam -> SEM351 (see below); hold2, ifacedirect, ifacegeneric change code only (below) |
| LOOP | 17 | 17 | 14 accepted with poison reads (or 15 for p12) -> SEM202; q07, q08 rejected -> accepted (documented gains, oracle 42); p17-async code only (below) |

Unchanged internal errors on both compilers: ABI002 (`sf/n1`, `sf2/n1b`, census BP-R28 row, TV-11),
MIR032 (c2, q1, census BP-R28 MIR032 row), MIR061 (C06 m1, census BP-R44) and HIR027 (C06 r2 h27).

Findings outside the member records:
- JOIN probe `mutviewparam` (`Save(v, change out, take l)` storing `l` into `out` through a token):
  origin/main accepts it (42); the candidate rejects it with SEM351 (C33's BA8 rule: a callee that
  stores a Take input's allocation backing into a Change input must state it). With
  `[backed_by(out, l)]` stated, the candidate accepts it (native 42, oracle 42). This is C33's
  ratified contract requirement, not a residual.
- Code-only moves on probes rejected by both compilers: JOIN `hold2` SEM351 -> SEM174 and
  `ifacedirect`/`ifacegeneric` SEM356 -> SEM174 (JOIN's binder rule fires before the borrow stage;
  re-run without the mixed path, still SEM174 on the candidate and SEM351/SEM356 on the base), and
  LOOP `p17-async` SEM349 -> SEM202 (the loop-carried origin conflict is found first).
- C06 review probe h27 fails ConsumerVerification HIR027 on both compilers: a pre-existing,
  fail-closed internal error, now census row `internal-error/c06-review-h27-loop-pattern-binding-HIR027`
  (owner TOTAL-VERIFY), pinned in BorrowBaselineLedgerTests.

### Verdict-move table against origin/main (wrong code on main fixed by the bundle)

| Program | origin/main | Candidate | Fixed by |
| --- | --- | --- | --- |
| Sprint 1 BP-R28 probes (closure x4, stated-contract Look input, failure payload r1/r3) | accepted; oracle 125 with the marker (natively 42, 139 or 7) | SEM351 | C33 |
| `bp-r49-closure-token-scratch-escape` | accepted; native 103, oracle 125 | SEM351 | C33 |
| `bp-r22-holder-from-scratch-mir062` | internal error MIR062 | SEM351 | C33 |
| C33's 36 g10b wrong-code pins | accepted; oracle 125 | SEM351/SEM329 | C33 |
| i1 `scratch-claim-container-token-aggregate-scratch` (BP-R85) | accepted; native 42, oracle `0xDDDDDDDE` | SEM351 | C33 |
| i2 `scratch-claim-container-token-direct-scratch` (BP-R85) | accepted; native 42, oracle `0xDDDDDDDE` | SEM329 | C33 |
| `bp-r32-c06-coincident-uaf`, `bp-r44-c06-f1`/`f6`/`f8` and the C06 review shapes | accepted; oracle poison read | SEM202 | C06 |
| `join-a-*` (7) and the JOIN review shapes | accepted; false `Committed(Eat)` published | SEM174 | JOIN |
| `bp-r45-loop-call-result-f9`/`f9b`/`f9c` and the LOOP review shapes | accepted; oracle poison (f9c native 89) | SEM202 | LOOP |

Probe runner for the single programs: `.buk/int-s1/probe-run.sh` (results
`.buk/int-s1/s1probes.txt`).

## n9 triage (BP-R67)

`roadmap/assessments/era1-integration-001/std-rewrite-regressions/n9-list-token-for-take.buk` on the
merged tree: accepted, native exit 1, poison-quarantine oracle exit 1, no violation marker. The same
on origin/main. It is still wrong code (expected SEM202): the token written through `for x in take
xs` points into `a`, a stack array that died; the heap oracle does not track stack storage, so it
reports nothing. Not fixed here. It is census row `soundness/era1-n9-list-token-for-take`, owner
BORROW-CORE-001 TOTAL-MIR (AddReserved as a definition of element places, plus the for-take yield),
pinned at today's outcome by BorrowBaselineLedgerTests "soundness integration census probes retain
today's outcome", which TOTAL-MIR must flip.

## BP-R28 pin under Paranoid

BorrowBaselineLedgerTests "BP-R28 census probes retain today's internal failures" (with the new
BP-R28 cohort theory) under `BUK_VERIFY=paranoid`: 8/8 passed, TRX
`.buk/test-results/7f4333023ab14dafb9deba6facb111d4/…_20_36_40_net10.0.trx`. The Paranoid branch
expects `MIR019 invalid type definitions` for the n1 consumer, so every mode's expectation (Production,
shadow-assert, Paranoid) has now run once.

Ledger run with the n9 and h27 rows, shadow-assert: BorrowBaselineLedgerTests and the Replay classes,
TRX `.buk/test-results/f92b2b0485bf4f36a100e097f6546b17/…_20_33_14_net10.0.trx`, 190/190.

## Evidence claims

No status ledger (`status/*.json`) changes on this branch (`git diff 62e65c837 -- status/` is
empty), so the bundle claims no new evidence id or state and has no evidence-claims file.

## Pre-check 1 and BP-R87

The first full pre-check (`test -Affected -AllowFullSuite` under `BUK_VERIFY=shadow-assert`, through
heavy.ps1) on commit `04edd9f19` failed 3 of 11,604: TRX
`.buk/test-results/3e71e7c865f14215a172242bcc55f7b2/k3nig_NULLPTRXDE_2026-10-15_20_40_11_net10.0.trx`
(SHA-256 `df0a898f61749712…`), 11,601 passed. All three are NativeConcurrencyTests (categories
AdvancedConcurrency and Native, outside JOIN's own selections), each SEM174 from JOIN's total Join(a)
rule on a sound handed-back-owner shape, the BB1 class of BP-R51 (fail-closed, not wrong code):
- "Std Sync Mutex scopes mutable access over the native mutex": `use mutex = Keep(take incoming)`;
- "Std Sync RwLock scopes native shared and exclusive access": `use lock = Keep(take incoming)`;
- "Iterator Collect discharges each materialized resource": `use source = Resources.Create(take state)`
  (and the same with `FailingResources`) inside a fallible Take function.

Ruling BP-R87 (JOIN is not ejected):
- The tests migrate as BP-R51 did and keep their runtime coverage: the Mutex and RwLock are
  registered directly (`use mutex = take incoming`, `use lock = take incoming`); the Collect test
  constructs each Resources in the caller and passes it with `take source`.
- The original shapes are pinned in census row `false-rejection/BB1/fallible-take-use-handed-back-owner`:
  the existing RwLock pin `fail/control/fallible-take-use-handed-back-owner`, and the new
  `fail/control/fallible-take-use-handed-back-owner-mutex` and
  `fail/control/fallible-take-use-constructor-result-owner` (SEM174; origin/main accepts the latter,
  native 42, oracle 42). The fallible-take control pins have no g10b mirrors (JOIN's convention).
- The constructor-result form (`use x = T.Create(take owner)` inside a fallible Take function) is a
  common async and Std idiom. Sprint 4's BB1 must treat it as a priority shape; Std rewrite authors
  avoid it until then (std-rewrite-interface item 3).

### BP-R88: the migrated Collect test meets CB1

After the BP-R87 migration, NativeConcurrencyTests' Collect program (resources constructed in the
caller) fails at the borrow stage with SEM351: "'Std.Kernel.CollectStep' stores a value that keeps the
allocation backing of one Change input into another Change input". Each Resource that `Next` yields
retains a claim of the iterator's `Shared[State]`; this is C33's documented CB1 class (BA8 as
ratified; Std impact "Collect over claim-retaining iterators is rejected", BP-R21), a fail-closed
precision loss. On origin/main the same program is accepted and runs 42 under the poison-quarantine
oracle with no violation (borrow-matrix snapshot on both compilers, `.buk/int-s1/csnap-*`; the
success-only reduction behaves the same, so one SEM351 per program is the first-error report, not a
missed path).

Why pre-check 1 did not show it: JOIN's binder-stage SEM174 on the original constructor-result form
is reported before the borrow stage runs, so it masked the SEM351. C33's own selections never ran
NativeConcurrencyTests.

Ruling BP-R88 (C33 is not ejected):
- The program is pinned as `fail/memory-safety/collect-claim-retaining-resources-discharge` (SEM351)
  with a `g10b` mirror, on census row `residual/CB1/g10b-collect-shared-claim-change-helper`.
- The NativeConcurrencyTests case becomes "Iterator Collect over claim-retaining resources is
  rejected today (CB1)" and asserts that SEM351.

Remaining coverage of Collect's discharge:
- `run/memory-safety/collect-fail-path-closes-valid` (corpus, built under the poison-quarantine
  oracle): a real iterator fails after yielding one Resource, and the collected item is discharged
  exactly once on the failure path (C33 A1; its items hold a raw counter pointer, not a claim).
- IteratorTests "Collect materializes MustDrop items with an explicit policy": native success-path
  materialization of MustDrop items through a real iterator; it does not count discharges.
- The RuntimeOracle tests do not exercise Collect.

Not covered any more: native discharge counting of every collected resource on the success path,
the awaited (`await … Collect`) form, and items that hold a `Shared` claim. Sprint 4 CB1 intake:
restore the native Collect discharge test (the original NativeConcurrencyTests program, now the
pin above) when CB1 lands.

Reruns after BP-R87/BP-R88 (NativeConcurrencyTests, IteratorTests, BorrowBaselineLedgerTests, the
Replay classes, the corpus `control/` cases and the new Collect pin): Production (BUK_VERIFY unset)
299/299, TRX `.buk/test-results/c2ab89c18287451294560b674f978f01/…_21_22_10_net10.0.trx`;
shadow-assert 299/299, TRX `.buk/test-results/1d22802d1e6341d0b6c8bc4958421034/…_21_25_31_net10.0.trx`.
The g10b mirror runs ok (`.buk/int-s1/matrix-bpr88`).

## Pre-check 2

The second full pre-check (`test -Affected -AllowFullSuite` under `BUK_VERIFY=shadow-assert`,
through heavy.ps1) on commit `2317ccec2` passed: TRX
`.buk/test-results/dc7f960645a946f981c557f774c22e1b/k3nig_NULLPTRXDE_2026-10-15_21_30_13_net10.0.trx`
(SHA-256 `78f7c578d4f0bfe7…`), 11,609 executed, 11,609 passed, 0 skipped, 228 classes, counted from
the TRX (`.buk/int-s1/trxcount.py`): the 16 corpus shards 4,956, the four borrow-matrix sample shards,
BorrowBaselineLedgerTests 92, NativeConcurrencyTests 14 and every other class. After it, only this
record changed (docs), then `check`.

## Pre-checks 3 and 4 (after BP-R89 to BP-R91)

- Pre-check 3 (`8a80b32bb`, shadow-assert, through heavy.ps1) failed: 11,625 of 11,626 passed (TRX
  `.buk/test-results/9ee3abb5a86d4ea7ac6aedf641d84ee0/k3nig_NULLPTRXDE_2026-10-15_23_08_18_net10.0.trx`).
  The one failure was FactProducerGateTests "borrow functions stay within the size ceiling":
  `incomingDependencies` had grown past 150 lines. `b3c64207d` moves `destinationTokenPath` and
  `inputRead` out as module functions (a pure move, no allowlist entry). The focused shadow-assert run
  after it passed 396 of 396 (FactProducerGate, BorrowBaselineLedger, FfiTests, corpus
  `scratch-claim-container*`).
- Pre-check 4 (`b3c64207d`, `test -Affected -AllowFullSuite` under `BUK_VERIFY=shadow-assert`, through
  heavy.ps1) passed. TRX
  `.buk/test-results/858a3fbb122d4804ac432f0e6326fcf4/k3nig_NULLPTRXDE_2026-10-15_23_37_02_net10.0.trx`
  (SHA-256 `1d60a3b2d5c90157…`). Counted from the TRX: 11,626 executed, 11,626 passed, 0 skipped, in 228
  classes (`.buk/int-s2/precheck4-count.txt`).
- Every program still builds under the fail-closed rule. Std `grants` passes. `grants -Manifest`
  builds `dogfood/bsum`, `dogfood/Rift` and `dogfood/Weave`.
- After pre-check 4, only this record changed (docs), then `check`.

## Pre-checks 5 and 6 (after BP-R92 and R2-1)

- Pre-check 5 (`e67b30eb1`) failed with 11,636 of 11,637 passed. TRX
  `.buk/test-results/1634f26b931540169178be401f4cc488/k3nig_NULLPTRXDE_2026-10-16_11_16_01_net10.0.trx`.
  - The failure: CompilerCliTests "compiler assemblies embed no checkout path".
  - The cause: a guarded match in the new `referentTypeAt` and in the `ThroughWriteToken` choice
    left an fsc match-failure node that embeds the source path.
  - `eb25a9552` rewrites both matches without guards, with no change in behaviour. A focused
    shadow-assert run after it passed 153 of 153: the path test, FactProducerGate,
    BorrowDiagnosticTests and corpus `scratch-claim-container-token*`.
- Pre-check 6 (`eb25a9552`, `test -Affected -AllowFullSuite` under `BUK_VERIFY=shadow-assert`,
  through heavy.ps1) passed: 11,637 executed, 11,637 passed, 0 skipped, 228 classes, counted from the
  TRX. TRX
  `.buk/test-results/f065c3ed85284fefa0f40e4c0105a229/k3nig_NULLPTRXDE_2026-10-16_12_21_30_net10.0.trx`
  (SHA-256 `99880cc7632caf00…`). The machine was loaded, so the run took 58 minutes.
- Grants on `eb25a9552`: Std `grants` passes, and `grants -Manifest` builds bsum, Rift and Weave.
- After pre-check 6, only this record changed (docs), then `check`.

## S3 failure on `e910cea91` and the full suite (BP-R93)

S3 failed with 12,049 of 12,050 passed. The failing test was BackendTests "literal views cannot
mutate retained semantic and sealed native products", with a NullReferenceException in
`MirValueKind.GetHashCode`.
- **What the test does.** It forges `MirStringConstant(Unchecked.defaultof<ImmutableBytes>)`, a
  null payload that no producer builds. The value verifier rejects that payload with MIR006
  (MirValueVerification requires `ImmutableBytes.isValid`), and origin/main reported MIR006.
- **Why it crashed.** `MirFlowVerification.verifyFunction` derives the boundary loans before it
  verifies the function's values. C33's `flowAcyclic` walk memo (`BorrowRecovery.recoverValuesWith`)
  hashes `MirValue` structurally, and that threw on the null payload.
- **Which case of the ruling.** Case (a): the forged MIR is legitimately malformed, and admission
  must reject it, not crash.
- **The fix.** It is in the verifier: `verifyFunction` now first rejects, with MIR006, a function
  that contains a string constant without its payload. The check walks the canonical traversals
  before any pass hashes values. The new `MirValue.payloadPresent` is exhaustive over MirValueKind
  (BA3). No exception is caught, and the test is unchanged.
- **Limit of the fix.** The check's null-value arms (a missing value or kind) are not effective
  today. They run after eager bindings in `verifyFunction` that already read the values:
  `values`/`hasAwait` (`MirAsync.containsAwait` reads `Kind`), `validAsyncPhase` and
  `rawProvenance`. A null value would throw there before the guard is reached. Round-4 reviews
  rev-sound-int N1 and rev-c33-anchors Q2 found this. The repair is carried to
  BORROW-PRECISION-001 RELATIONS: order the check before those bindings, and have
  `MirValueVerification` reuse `MirValue.payloadPresent`.
- **Focused runs** (BackendTests, FactProducerGate, MirVerifierTests and the checkout-path test):
  288 of 288 in both modes.
- **Why the pre-checks missed it.** `test -Affected` narrowed to about 11,637 tests and never
  selected BackendTests.
- **The full suite.** `test -FullSuite` on `ffe430cce`, under `BUK_VERIFY=shadow-assert` through
  heavy.ps1, passed: 12,050 executed, 12,050 passed, 0 skipped, counted from the TRX.
  The TRX holds 272 test classes: distinct `className` values in its TestDefinitions, including
  BackendTests with 45 tests. The writer's counting script (`.buk/int-s1/trxcount.py`) grouped by
  the last dot-separated segment of each class name. That merges classes whose names share a final
  segment, so it printed 265. The class counts given above for pre-checks 2, 4 and 6 come from the
  same script. TRX
  `.buk/test-results/98d2a71513e64f59bbd1c12bb3738037/k3nig_NULLPTRXDE_2026-10-16_14_44_49_net10.0.trx`
  (SHA-256 `ea18ace6fdd7b989…`).
- After the full suite, only this record changed (docs), then `check`.
