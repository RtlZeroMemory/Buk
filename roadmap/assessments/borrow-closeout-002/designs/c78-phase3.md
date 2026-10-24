# C78 phase 3: nested-token referent retention (C7 class D + C8 z1/z2/z4 + vB2) — PLANNED

Status: design only (order c78-3-001 part 2). This relaxes today's fail-closed rejections, so it is a NEW mechanism, not a REPAIR: implementation waits for a coordinator ruling on this note (CO-R155). Rows: `residual/joins-class-d-retention-into-token-referent` (C7-D), `residual/token-inside-aggregate-callee-store` remaining refs z1/z2/z4 (C8, U3), vB2 (CO-R63). Designs joined: joins-d-b0.md, token-residuals.md.

## Invariant P (BP-R236: provenance, not a shape list)

A store through a chain of write tokens reachable from an input is admitted exactly when the landing walk (invariant S, landed in S1) resolves every token step of the chain to caller-named storage, so the caller retains the stored value's dependencies into the innermost token's referent at that referent's own place; any step whose referent type is open or erased, or whose holder the body rebinds, stays fail-closed.

Admission is keyed on resolution by the one walk (`heldTokenPlace` + `referentStepsOf` + `nestedLanding`), never on an enumeration of holder shapes (struct field, span element, view payload are all just steps).

## Today (why the valid programs reject)

- Callee: `BorrowForwarding.tokenStore` returns `HeldToken` (fail closed: only the token's own referent   admitted) whenever `throughNestedToken` holds; `retainedHeldToken` admits only a single token at a plain   product path of a Take parameter. In the callee `a.B.Set(..)` the store place is `a` (`placeWith` drops   the view step).
- Caller: `BorrowIssue.writeTokenRetentions` targets are written token arguments plus `plainHeldTokens`   of Take inputs (single-level only); sources are other inputs' `keptDependencies` plus those held tokens'   `ReferentBacking`. No retention reaches a nested token's referent, so SEM351 at the call.

## Callee changes (BorrowForwarding.fs)

- `retainedHeldToken` (~1227): generalize from one plain token prefix to a token chain: every token prefix   of the destination is typed by `tokenPrefixes`, each intermediate referent type is known (payload in   `holders`, not open/erased), and the kept-step place comes from `BorrowIssue.heldTokenPlace` (~357,   keeps the view step) instead of the dropping walk. `throughNestedToken` (~1210) stops being a blanket   disqualifier and becomes the per-step known-referent test above.
- `tokenStore` (~1343): a destination whose chain satisfies the generalized `retainedHeldToken` is   `CallerRetained` (the caller check below is then the only gate), exactly as a top-level token today.
- `ownStoreRoot` (~1318): the "own referent needs no retention" test compares against the innermost   token prefix of the chain, not the single prefix.
- Root modes: today Take only. vB2's holder is `change p: P`, so the chain root must also admit Change;   Look stays excluded (class D through a Look holder is SEM202 by contract, closed). **Ruling asked.**

## Caller changes (BorrowIssue.fs)

- `plainHeldTokens` (~1004) becomes a chain walk: descend product fields as today, and also into a token's   referent (MutView payload; MutableSpan payload after its element step) when that payload holds tokens,   yielding each nested token value. Unknown/open payload (`unknownHolders`) yields nothing (fail closed).
- `writeTokenRetentions` (~1072): targets gain those nested tokens of written Take/Change inputs; each   target's place is resolved through the argument's held place by `nestedLanding` (~855) /   `referentStepsOf` (~770) — `Lands places` gives the retention targets, `Unresolved holder` stays the   located SEM351 of CO-R111. Sources (`sourcesOf`) need no new shape: the extended `held[]` lists make   sibling nested tokens contribute `ReferentBacking` as plain held tokens do today. Capacity per target   stays `tokenCapacity` on the nested token's own type (BP-R74/75/79 unchanged).

## Rebinding guard (callee, fail closed)

Extend `retainedHeldToken.rebound` from the one prefix to every strict prefix of the chain: a store at or above any prefix, a Change pass (or copy, S1 let-copy forms) of a strict prefix through a token, or a closure capture of the holder root disqualifies the chain. Probe: `.buk/c78/p1/u-alias-rebind.buk`.

## Acceptance cells (expected verdicts; modes: Production + shadow-assert, native + oracle)

| Cell | Today | After | Modes |
| --- | --- | --- | --- |
| z1/z2/z4 `fail/memory-safety/scratch-claim-container-token-{aggregate-nested-token,nested-token-referent,nested-token-other-input}-outer.buk` | SEM351 | accept, exit as pinned on move to `run/` | both library modes |
| Unsafe twins `…-{aggregate-nested-token,nested-token-referent,nested-token-other-input}.buk` (non-outer) | reject | reject (same ids) | both library modes |
| Class D (same programs, census C7-D); Look-holder form | SEM351 / SEM202 | as z-rows / SEM202 unchanged | both library modes |
| vB2 `.buk/c78/p3/v-vb2{,-outer-referent}.buk` -> required run pin (CO-R63) | SEM351 @ Swap | accept 42 | both library modes where it has a library form |
| vB2 unsafe twin `.buk/c78/p3/u-vb2-outer-referent.buk`; `u-alias-rebind` | reject | reject SEM351/SEM329/SEM202 | both library modes |

## Evidence plan (CO-R5, BP-R233)

Regression-first: the z/vB2 cells above fail today with SEM351. Then: BP-R233 sets rerun — pall probe set (native + oracle) and `tests/borrow-matrix/closeout-c` in both library modes — plus the cross product {top-level, plain-held, nested target} x {other-input, sibling-token-backing, holder-part source} x {rebound, not rebound}; focused pins once under `BUK_VERIFY=shadow-assert`; ONE corpus shadow run; the borrow-matrix sample (heavy) before READY, since many verdicts can move. Oracle builds (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`) for every runtime claim. Implementation lands with the decision-log row and `language/` update BP-R236 requires.

## Risks

- Wrong code if callee admission and caller retention ever resolve different places: both must call the   same landing walk (S); any second walk is a stop condition (QUESTION).
- S2-class SemanticGeneric/CodegenReady divergence on newly admitted stores: shadow-assert pins are the   check; a later-only rejection is a defect, not a pin update.
- Verdict churn beyond these rows (the mechanism is provenance-wide): bounded by the matrix sample;   unlisted flips get dispositions before READY, accepted->rejected on a sound program stops the row.
- Open/erased referents and copy-rebinding are the two fail-open hazards; both keep today's rejection.
