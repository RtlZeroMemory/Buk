# BORROW-FOUNDATION-RESIDUALS-001: the carried rows, implemented on the foundation (serial S9, Std-pull after T)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | T reached (one owner per judgment; the catalog; the generator families) for Std-pull cards; R-1/R-2 may run at S9 head before any Std consumer names them; each card names its design note on the Stage-0 tree or a branch |
| Decisions | the rows each design names (CO-R9, CO-R158/NESTED-TOKEN-RETENTION1, CO-R31, CO-R30, BP-R261a/b, CO-R137, CO-R68); new rows are proposed per card |
| Status | serial step S9 of [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md); one card at a time; after T each card is pull-driven by a named Std consumer; R-1 and R-2 first (they close fail-closed refusals the Std rewrite will hit) |

## Goal

Implement every NEW-mechanism row BORROW-CLOSEOUT-002 carried, on the one-owner architecture and against the
generator's lattice, so that each lands with its cells, its twins and its seeded proof rather than as a shape rule
patched around two models. Every row's source is the [absorption ledger](../assessments/borrow-audit-2026-10/absorption-ledger.md).

## Rules for every card

Design note first (existing notes are listed; a missing one is written and ruled before code, CO-R155); the
invariant in one sentence; the generator family cells for the construct exist and are `unmodeled` before the
card and `accept`/`reject` after; a seeded proof (G-5a/G-5b) for the class; evidence E-A then E-B; a second P1 of the
class stops the card (QUESTION with data).

## Task cards

### R-1: callable environment facts (C5 (b)-(d); CO-R9)
| Field | Value |
| --- | --- |
| Member / owner role | RESIDUALS / writer |
| Depends on | PROVENANCE P-4 (the environment owner), CATALOG K-2, GENERATOR G-3 (the callable-contract family) |
| Size | L (land (b), (c), (d) separately) |
| Review tier / surface | C / callable contracts and `.bki` |
| Files and functions | P-4's environment owner; `BorrowIssue.callRetentions`/`writeTokenRetentions`/`contractKeeps` (a new top-level `carryIntoCaptures`, never inline: the C5 handoff), `BorrowForwarding.storesBorrowedResult`/`creatorNamesCapturedView`, `BorrowCalls.resultBorrowTargets`, `SignatureBinding` (admits `BackedBy(EnvironmentRoot)` on `func change` only), `Projection.relationSignatureMismatch` (validates callable facts by invocation mode), BKI223 at import, `MirSourceDiagnostics` SEM359/SEM357 texts, `language/callables.md`, `language/borrowing.md` FR1 item, `language/failure.md` lines 39-40 |

**Invariant.** A callable value's environment is an input of every invocation with the invocation's mode; every
fact a body establishes about it is stated or inferred like a function's facts about an input of that mode; a fact
the callable type does not state is never read as independence; the environment's facts resolve, where the closure
is created, onto what its captures hold.

**Design.** `designs/c5-callable-env-facts.md` (the Stage-0 tree) as ruled by CO-R9: (b) retention into the
environment on `func change` types with the creation-site carrier; (c) transfer out of a consumed `func take`
environment; (d) FR1 failure facts on callable types; (a) landed in CLOSEOUT-002. The C5 handoff (`handoff-c5-4.md`
on the C5 worktree) names the owning functions and the interim SEM311 pins (`env-retention-* k01-k11`) that flip.

**Acceptance cells.** FR-05 valid forms (`var f = |take s| l.AddReserved(take s)`; a type stating `[backed_by(self,
s)]`) run 42 native and oracle; their write-between twins SEM202; FR-06's stated spelling and the adopted local run
42, `a[0] = 7`-before-use twins SEM202, the readingless local stays SEM357; IE-40's user-level twin; the design's
twin list (every item) rejected; the G-3 callable-contract cells flip from `unmodeled` to their verdicts; both
library modes; a forged `.bki` atom per rule refused (BKI223). **Stop conditions.** (b)-(d) need a second `.bki`
format step beyond projection-22 (one step, CO-R98: QUESTION); the Std-routed IE-40 case needs Std signature
changes (carry that part to the rewrite, BP-R267, land the mechanism with the user-level twin).

### R-2: nested-token referent retention (C7 class D, C8 z1/z2/z4, vB2; CO-R158)
| Field | Value |
| --- | --- |
| Member / owner role | RESIDUALS / writer |
| Depends on | VIEWED-STORAGE V-2 (the chain walk is the one viewed-storage owner), PROVENANCE P-5 (EB separation for vB2) |
| Size | L |
| Review tier / surface | C / token referents and retention |
| Files and functions | `BorrowForwarding.retainedHeldToken`/`tokenStore`/`ownStoreRoot`/`retainedStores`/`heldDestination`, `BorrowIssue.plainHeldTokens`/`writeTokenRetentions`/`heldTokenPlacesOf` (on the one viewed-storage module), `language/borrowing.md` paragraph, the decision row NESTED-TOKEN-RETENTION1 |

**Invariant (P, BP-R236).** A store through a chain of write tokens reachable from an input is admitted exactly
when the one viewed-storage walk resolves every token step of the chain to caller-named storage, so the caller
retains the stored value's dependencies into the innermost token's referent at that referent's own place; any
step whose referent type is open or erased, or whose holder the body rebinds, stays fail-closed.

**Design.** `designs/c78-phase3.md` (C78 branch `23701a3e0`, PLANNED and ruled; stage A's code is reference, not
merged: it accepts `u-z1` mid-flight). Rebuilt on V-2: the callee's landing walk and the caller's target walk are
the same `viewedPlaces` call, so the design's "one walk, tested" requirement holds by construction. Change roots
admitted, Look holders excluded (SEM202 by contract), the rebinding guard over every strict prefix, the fail-exit
cells.

**Acceptance cells.** z1/z2/z4 outer forms run 42 (moved to `run/`), their non-outer unsafe twins rejected with
the same ids, class D's Look-holder form SEM202, vB2 42 and `u-vb2-outer-referent` rejected, `u-alias-rebind`
rejected, the two fail-exit cells, both library modes, native and oracle; the C78 p12 set (11/13 before) 13/13;
BP-R233: the `pall` set and `tests/borrow-matrix/closeout-c`; the escape family's nested-holder cells. **Stop.**
A second walk anywhere (the design's own stop); `u-z1` accepted at any intermediate commit (never push it).

### R-3: C2 phase 2 (template contracts)
Owner: writer. The DeferredOpen contract form (own facts plus deferred open paths completed per application;
CO-R31, stub BORROW-TEMPLATE-DEFERRED-PATHS-001: the one `.bki` format step this card states explicitly,
shared with X-1/X-6/R-1/R-5 per sprint §4, CO-R98), `precision/opaque-holder-mutview-take-slot-SEM351`, BP-R257e (retention target matched by path, not
per root), the BP-R236h defence rows (`residual/export-check-skips-non-explicit-backing`: the `verifyResultContract`
skip arms become MIR090-covered or closed; `residual/stated-retention-look-source-read-as-access`),
`residual/trusted-stub-trap-body-plain-reading` (BP-R269), the `lr`/`og2v` records (handoff-c2-6). **Design.**
`designs/open-template-provenance.md`, `designs/c2-confref-unstated.md` plus a new note for DeferredOpen (at most
60 lines, ruled). **Acceptance.** The source-free valid `Pair` twin (`false-rejection/source-free-undescribed-template-own-backing`)
runs 42 in both library modes; the `open-element-*`, `pe/pt/pc/pn`, `sf-open-element-*` twins rejected; the
forwarding-chain family's generic cells. **Size** L. **Stop.** A precompiled consumer that must be rejected until the
form exists stays rejected (never read as independence).

### R-4: ownership rows (C6)
Owner: writer, on VERIFIERS X-1's one take-retention owner. Keep3 (`false-rejection/keep3-aggregate-token-retention-sem174`,
CO-R30), BB2 partial move (`designs/ownership-partial-move-and-disposition.md` part A: the binder split with hidden
locals, no new HIR/MIR fact), BB1 ClosureInvoke and the remaining carrier shapes (part B on the MIR owner), the
generic policy-discharged `List[T]` classification (SEM164/SEM120/SEM095, BP-R261a/b: one rule across
disposition, `use` and visible take; fix SEM170's advice with it), the F4 carrier arm (CO-R50: fires on valid
programs; redesign or keep SEM174 fail-closed with a record), `residual/element-read-view-provenance`
(ELEMENT-READ-VIEW-PROVENANCE-001). **Acceptance.** Each row's valid cells 42 (native, oracle) with reclaim
counters, the design's twin lists rejected, `OwnershipAgreementTests`, both modes. **Size** L. **Review** C.

### R-5: C1 phase 2 (element backing as public semantics)
Owner: writer, on P-5's owner. EB(C) carrier separation (v70/vF2z, CO-R39's carried precision loss), token element
backing at the boundary as public semantics (CO-R68: decision row and `language/borrowing.md` text; a new atom
only if a twin needs `ElementBackedBy(result, input)`, then one format step), the derived-write capacity rows
(an N=50 refusal row; the capacity edge near ten closures capturing one token; the uncharged scan row),
`precision/is-bound-payload-reborrow-backing`, `precision/element-backing-container-upper-bound`'s remaining cells
(pv r01..r21 etc. as the C1 matrix records), and FIX-1's carried `precision/token-from-span-local-field-read-escape-SEM351`
(q14v, an element route). **Acceptance.** The C1 matrix's EB cells; the escape family's
move-out and region-end cells; no new atom without its forged-input refusal. **Size** M-L.

### R-6: C4 and C4b leftovers
Owner: writer. `precision/token-overwrite-derivation-after-overwrite` (CO-R137; BORROW-TOKEN-DERIVATION-001: a
derivation after a token overwrite transfers the view restrictions; today a named limit widened to copies),
`residual/budget-ceiling-mixed-change-look-drops-contract` (one ceiling rule: verify closed, pin),
`precision/fail-exit-moved-take-input-landing-order` (closed by construction per C4b: verify, pin),
`false-rejection/template-fixed-array-T-retention-not-inferred`, the SummaryProduction re-pin verdict if L-6
deferred it. **Size** M.

### R-7: diagnostics (C9)
Owner: writer (diagnostics, tier B unless a verdict moves). The IO-1 REPAIR gap (BA13 panic-free index operations
and SEM351/SEM358 rule-violation points as operand nodes of `MirOperandOrigins`), and the open diagnostic rows:
`sem351-heap-local-names-allocator-as-source`, `defer-reset-primary-span`, `g4b2b3-fail-change-param-aggregate-unlocated`,
`bp-r232-reborrow-escape-wording`, `bp-r255-replace-span-payload-escape-wording`, `backlog/DQ-14`, `d3-6-prj032-attribution-shape-2`,
`j-renderer-pins-removed`, `sf-default-body-application-unlocated`, `thread-scope-spawn-loan-origin-unnamed`,
`bp-r144-per-arm-forged-input-pins`, SEM100 names the unmet contract part (D-24), the `bounded-template`
wording if any. The `buk-source-ergonomics` lens applies; verdicts never change in this card. **Size** M.

### R-8a: C11 leftovers
Owner: writer (internal errors). Whatever L-7 carried: the Replace-exchange template-part MIR062 if unfinished, the
c1-f4 experiment's verdict, receiver ordering (CO-R162). **Size** M. **Review** C.

### R-8b: the trust rows
Owner: writer (projection and trust). `residual/bki253-extension-non-result-facts`'s forged `Disjoint` arm (C10b
carried it: MIR061 at the consumer today) and `residual/stable-shared-conformance-admits-reallocating-next`
(rev-gates-3 P3-2). **Size** M. **Review** C.

### R-8c: harness rows
Owner: writer (harness, tier A). BORROW-REPLAY-VERSIONED-001 (a library-versioned replay collection, BP-R234a) and
`integration-census-repin.py`'s Theory-id misread; the parity sample ceiling moved to Stage 0 (L-11 (i)). **Size** M.

### R-9: Std-scoped rows (BP-R267)
Owner: architect. `residual/std-runtime-scope-spawn-contract-revisit` (Std.Runtime Scope.Spawn's contract relies on
today's Runtime model) and IE-40's Std-routed census case are carried to the Std rewrite with a one-line record
each in the ledger and in STD-REWRITE-OWNERS-001's input list; the SB8 stand-in list in `lib/` is checked once
(no row of CLOSEOUT-002 cited one) and the result recorded. **Size** S.

## Done when

Every row of the absorption ledger's sections A and C that is a task of this member is closed with executed cells
(or re-argued as a residual the final reviewers accept, with its twins and its generator cells `unmodeled`-free);
no fail-closed refusal remains that a design note planned to lift.
