# HANDOFF BORROW-FIX-G4B2B5 (implementer 2, 2026-10-04)

Branch `slice/borrow-fix-g4b2b5`, rebased onto origin/main ba7db8da (G4B2B4 landed); WIP commits on top
(implementer 1's three, then implementer 2's). Base compiler: `F:\Buk-worktrees\coord-20261002\compiler-ba7db8da\bukc.exe`
(own copy: `F:\Buk-worktrees\borrow-fix-g4b2b5-scratch\base-main-ba7db8da`). Base snapshot named by the coordinator:
`F:\Buk-worktrees\coord-20261002\snap-ba7db8da\snapshot.json`.
Scratch: `F:\Buk-worktrees\borrow-fix-g4b2b5-scratch` (`probe.ps1`, `cases.ps1` for matrix headers,
`corpus-check.ps1` for corpus headers; probes i2a..i2f, i3a).

Implementer 1's state (BA10 exclusive field aliases, MIR061 slot loans, element-field retention, fresh call-result
components) is unchanged; see the commit messages of 65ce888b/c6ecea46/318150d8 (pre-rebase ids).

## Implementer 2: done

1. **WRONG CODE fixed (G4B2B4 review (a) F2).** `func F(change h: Holder) { var s = h; W2(s.Span, h.Span); }` was
   accepted (the callee saw one span twice; probe showed the aliasing at run time). Owner: `BorrowIssue` store loans.
   A whole holder local read in place (lowering stores the plain load for a borrowed/Change root, D-4) issued no loan
   because `lendsHeldWriteToken` only sees token-typed values. New `issueWholeHolderReborrows` +
   `declaredHeldTokens`: every token the holder's type declares, at any depth (struct fields, every union case's
   payload fields), is a held-token reborrow of that field place carried at the same path in the alias, exactly as
   `h.Span` read alone is (OD2b). Skipped for Look-parameter roots (shared downgrade, as for field stores) and for
   transfers (a moved holder is `MirTransfer`, not a place read). Base wrong code also fixed by it: alias live across a
   holder write (SEM202), nested holder, alias of alias, union holder.
2. **(b) F1 fixed: `TwoS(MkH(change b).Span, change b)` now SEM125.** Owner `BorrowArguments.createdFacts`:
   a non-Copy `MirField`/`MirCasePayload` of a value created in the argument keeps that value's created borrows
   (`createdOrdinary`), and a token field of an argument TEMPORARY in an aggregate component is followed to the
   temporary's value instead of lending the temporary's own place (`component'`). Covers field, nested field,
   aggregate, tuple, case payload, Look holder field. Copy fields stay free (`arg-result-copy-field-valid`).
3. **Corpus mirrors** written for every unmarked g4b2b5 matrix case, the g4b2b4 BA10/putview/fresh-span-array
   cases implementer 1 unmarked, and g4b x1/x2 (`tests/corpus/{run,fail}/borrow-fix-g4b2b5/`). The three g4b2b4
   invalid twins that passed through false SEM122/SEM351 now give SEM202: their corpus mirrors and matrix twins were
   narrowed to `SEM202` (review (c) F3 of G4B2B4).

   Restricted (after a BorrowRelationNativeTests SplitAtMut regression, MIR066 self-conflict): only a component of
   an ARGUMENT TEMPORARY holding a BORROWING USER CALL result is followed (`borrowingCallTemporary`); a named local's
   loans stay carried facts, a compiler-known view's payload (GetMutChecked in a match subject) stays its own lent use.

## BLOCKING for landing: 10 g4b regressions from implementer 1's BA10 work (NOT fixed)

`borrow-matrix run -Path tests/borrow-matrix/g4b` (scratch run2) — all OK on base ba7db8da, wrong now. They are
binder-level (BodyBinding BA10 `exclusiveFieldLoan`/`fieldAliasUse`), not from implementer 2's MIR changes:
- SEM105 "no constrained interface method" on compiler-known members of a BA10 alias with an OWNER payload
  (OwnedArray/List/fixed array): z1-var-field-is-asspan, z10-var-field-match-asspan, z14-fixed-array-field-is-count,
  z15-var-field-is-iter, z3-list-field-is-count-asspan (accept 42 expected), z8/z9 (SEM202 expected, now SEM105).
  The alias is a MutView read as the payload; method lookup on it does not see the payload's members.
- a6-var-field-match-own: INFRASTRUCTURE HIR026 (Take pass of a HirViewRead of the alias; must be SEM019/SEM207 in the binder).
- n2-tuple-field-is: INTERNAL MIR056 (a tuple-field `is (t, k)` under a var holder).
- h1-let-local-let-rebind: SEM207 instead of SEM019 (wrong diagnostic; `let u = t` of an alias — matrix expects SEM019).
Likely right owner: limit BA10's exclusive MutView form to payloads that need write authority and route member lookup
and Take passes through the alias's payload; or narrow `exclusiveFieldLoan` until those consumers are handled.
These must be fixed (or the BA10 change narrowed) before the ladder: the whole g4b matrix dir must be rerun.

## Not done (recorded)

- **Item 4, loop `let s = h` with h reassigned before the back edge (SEM123):** not a small change.
  `BodyState.finishLoop` rejects every retirement of an outer binding in a loop body by counts; accepting a
  reinitialized one needs path-sensitive availability at the back edge (continue edges) and at break exits, which the
  binder does not track. Base already rejects `Own(take h); h = ...` in a loop the same way. Left for a binder slice.
- **Item 5, the four false SEM351 marks** (addreserved-owned-temporary-valid, addreserved-view-temporary-valid,
  field-store-token-valid, field-store-product-valid): not attempted (budget). Marks and reasons unchanged;
  implementer 1's plan above in git history (HANDOFF of 318150d8) still applies.
- **Newly rejected valid program:** `whole-alias-reassigned-valid` (`var s = h; s = Holder{other}; W2(s.Span, h.Span)`,
  base accepted 84 because no loan existed at all) is marked known-failure: a whole reassignment of a carrier does not
  end the loans its old value carried; the same false SEM125 exists on the base for `var s = h.Span; s = ...` and for
  `var s = a.AsMutableSpan(); s = b.AsMutableSpan()`. General solver limitation (kill only at the same store).
- `whole-alias-look-both` (`var s = h; G(s, h)`, both Look) is newly rejected SEM125 (base accepted): justified as the
  same rule as `var s = h.Span; G2(s, h.Span)` (already SEM125 on base): the alias holds an exclusive reborrow.

## Tests run (implementer 2)

- Build green. All new matrix cases by hand (`cases.ps1`): expected outcomes. Matrix g4b2b5+g4b2b4 before my
  edits: ok 90, known-failure 5.
- Corpus check (by hand, `corpus-check.ps1`) of every g4b2b4/g4br/g4b corpus mirror + all new mirrors: all ok after the
  three narrowings.
- Focused classes (BooleanTests, BindingHir, FactProducerGate, BorrowRelation, MirBorrow, OwnershipDefinitionGate,
  OwnershipAgreement, SharedDowngrade): 387/388 before the restriction; the one failure (BorrowRelationNativeTests
  SplitAtMut, MIR066) was mine and is fixed (probe gives 42); the classes were NOT rerun after the fix and the rebase
  onto fc9b7282 (G2c).
- Matrix g4b2b5+g4b2b4+g4b+g4br (run2, before the restriction): ok 283, known-failure 12, 10 g4b regressions above.
- NOT run: whole corpus, smoke set, architecture gate, store run, snapshot/compare, format. The lander runs the ladder.

## Guardrail list for the lander / review (a)

- Newly accepted (implementer 1): see the previous HANDOFF list (BA10 aliases, field-place MutViews, putview element
  targets, fresh-span components).
- Newly accepted (implementer 2): none.
- Newly rejected base wrong code (implementer 2): whole-alias-change-param-two-tokens, -root-between-alias-uses,
  -root-write-alias-read, -nested-holder, -of-alias, -of-alias-root, -union-holder; arg-result-field-change,
  -nested-field-change, -field-aggregate-change, -field-tuple-change, -field-case-change, -holder-field-look-change.
- Newly rejected valid / stricter: whole-alias-look-both (justified), whole-alias-reassigned-valid (marked).
