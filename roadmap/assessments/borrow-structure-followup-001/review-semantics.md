# Independent semantic-consistency review

Reviewer: GPT-6.1 Sol, `/root/structure_semantics`, xhigh. One review round,
including targeted correction of S1. Required lenses: `spec-alignment`,
`strategic-maintainability`, `test-adequacy`; additional assigned lenses:
`correctness`, `buk-source-ergonomics`.

Base: `31043166a1e78d624b212c4a3ba8056debcc6ca3`.
Executed candidate: `d4403bb23eef82faf5c6aa7b3a421a7ded1bcffd`.
Tree: `45b089fa8ecfc8e4f8dc79563e02d1827bf8fbfa`.
Tracked digest: `d1270d9ef3aaf296a1f7f3f78c656878e9ffe66fe32f16a20edda84f79084343`.
Patch: `e595464268be911a862277dafc9e8eeefeedbd211c4be7fe08728008598f35ec`.

**Verdict: pass for the finite BORROW-STRUCTURE-FOLLOWUP-001 surface.**
Remaining blockers: **none**. Optional notes: **none**. Whole qualification is
explicitly refused; no S3 or publication clearance is claimed.

## Review and required lenses

I independently read the complete base-to-candidate diff, AGENTS/CONTEXT,
assigned slice/manifest/reconciliation and prompt/contracts, relevant ledgers,
ownership/borrowing/arrays/source-ergonomics and MIR/borrow-solver contracts,
F#/Buk/Std standards and neutral review policy. I traced the relevant producers,
consumers and sibling paths, then checked only the targeted corrections and
completed evidence. I edited no tracked file and executed no build, compiler,
test, matrix or publication command. The writer executed the requested probes.

`spec-alignment`: CS-15 preserves exactly the view-membership predicate through
`BorrowRecovery.canCarryView`. Allocation-owner membership in `canCarryLoan`
and backing-only callable recovery remain distinct; scalar detachment keeps
its Copy/expression boundary. CS-18 retains broad summary/signature parameters
and narrow executable substitution parameters. Default-body production puts
Self, interface/associated slots and method parameters into ordinary function
templates; the direct, conformance, default-Self and method-generic controls
are nonempty and retain UnknownBorrow with no fabricated Take authority.

CS-19 retains MIR033's syntactic argument storage check and MIR066's checked
predecessor/affine/descriptor-origin context. A computed referent need not be
the argument value's storage. Erased packs and view reads already unwrap in
MIR033; nested passing outside a call independently fails MIR032. Existing
field/window/Copy boundaries and fixed-array overlap outcomes are preserved.

CS-26 delegates equivalent evaluated operands while preserving proof-first raw
reconstruction, raw-unary stopping, interface-panic recognition, work checks,
short-circuit behavior and callable retirement order. Provenance.collect keeps
its stored-pointer path domain. `containsLoad` was restored exactly to its base
provenance domain; transfer/fresh callable ownership is not forced into a wider
walk. Initializer plans name functions/control edges, already owned by MirFacts.
CS-28 checks the remaining shell independently while leaving payload transfers,
lowering timing, decomposition and availability authentication with their owners.

`strategic-maintainability`: The correction repairs access propagation at its
owner. No shim, intrinsic, parallel algorithm, semantic cache, weaker verifier
or widened gate allowance appears. Existing root/function/environment guards
continue to cover retained verification inputs. The new exhaustive structural
classifier identifies both representations of the same retirement marker.

`correctness`: S1 was confirmed at initial candidate
`3275b47be05c96ab1108b646ad0119d309542127`. Expected:
retiring an authenticated shell checks its own storage and preserves heap
backing owned by an extracted OwnedArray. Actual: the authenticated no-use
neighbor admitted, but a late use while that owner remained available failed
MIR061. Owner: `src/Buk.Mir/BorrowAccesses.fs:addStableOwnerAccesses`, reached from the new
`addInstructionAccesses` root MoveAccess. The final shared exact point/root
`isRetiredShellAccess` predicate excludes only this marker from stable-source
and iterator-backing expansion; the direct shell access remains. Payload,
ordinary owner/call/step/overwrite/reclaim/scope-end accesses remain. The exact
CodegenReady evaluated-transfer form has the same treatment, with placement,
complete-decomposition, availability and sealed-content checks unchanged.
The missing regression is now the retained heap/inline/no-use theory at both
phases. S1 is corrected; no further static blocker was found in this surface.

`buk-source-ergonomics`: Added source uses ordinary declarations, arrays,
nominal generic/conformance behavior, principal borrowing inference and visible
transfer/mutation. Scoped capture states its nonescaping contract. Unsafe raw
reconstruction has an explicit proof boundary and safe-function SEM397 neighbor.
No production Std/Runtime API, allocator or cleanup idiom changes. SEM118 and
source retirement timing remain unchanged; the source live payload loan is SEM202.

## Test adequacy and actual evidence

`test-adequacy`: I checked the final fourteen MIR controls, nine source/corpus
pairs, existing malformed product/sum decomposition and post-retirement controls,
ArgumentAuthority, Copy-bound, collection/iterator, provenance and reuse coverage.
All paths below are relative to
`F:/Buk-worktrees/borrow-structure-followup-001/.buk/reviews/borrow-structure-followup-001/`.

`base-shell-authenticated.log` has eight passing controls and four expected
before-regression failures. The exact-base payload supplement accepts the heap
and both dead neighbors; it admits the inline late use despite expected MIR061.
Final `final-owner-focused.log` passes **286/286**. Final combined batch passes
**6333/6333**, **0 skipped**, on the frozen candidate. Build and format evidence
pass. Invalid early source/fixture attempts are retained and not clearance.

| Direct-MIR cell | Exact base | Final candidate |
| --- | --- | --- |
| Live capture of actual empty shell | admits | rejects MIR061 |
| Live span of actual inline payload after retirement | admits | rejects MIR061 |
| Live heap span while extracted owner remains live | admits | admits; S1's intermediate MIR061 rejection corrected |
| Dead shell/heap/inline neighbors | admit | admit |
| Missing reconstruction proof in callable receiver, argument or structured operand | admits in independent Provenance owner | rejects MIR083 |
| Plain/checked binary/refcount missing-proof controls and proven neighbors | existing rejection/acceptance | retained |

The payload mutation changes exactly one authenticated shell. At CodegenReady,
positive/dead mutations pass fresh verification and reach the exact final
MIR064 sealed-content guard; the API deliberately refuses publishing changed
raw bodies. Inline late use fails MIR061 before that guard. These are not claims
of whole-body admission. The pre-fix CodegenReady log hides its actual diagnostic;
only failure to reach the expected guard is attributed to that log.

All nine final assigned source outcomes equal their exact-input baselines:

| Source | Base and final outcome |
| --- | --- |
| array-disjoint | accepted, execute 42 |
| array-overlap | rejected SEM125 |
| array-unknown | rejected SEM125 |
| callable-reconstruction | accepted, execute 42 |
| conformance-take | accepted, execute 42 |
| consume-pair | accepted, execute 42 |
| empty-shell | accepted, execute 42 |
| live-pair-loan | rejected SEM202 |
| unproven-reconstruction | rejected SEM397 |

| Strict comparison | Cases | Actual result |
| --- | ---: | --- |
| final-store/comparison.json | 3034 | passed=true, 0 differences, 0 problems |
| final-assigned/comparison.json | 9 | passed=true, 0 differences, 0 problems |
| final-artifact/comparison.json | 1 | passed=true, 0 differences, 0 problems |
| final-whole/comparison.json | 3218 | passed=false, 0 differences, 33 qualification-class problems |

The genuine published-artifact consumer reached its import with producer sources
unavailable and retained expected SEM202. Whole actual counts are 3084 ok,
25 false-rejection, 7 wrong-diagnostic, 1 internal-error, 60 unsupported and
41 known-failure. `final-stage-exits.json` records whole run/comparison exit 1;
all other stages exit 0. The 33 qualification problems are the unchanged
historical 32 plus i18/no-Std CMP001. No oracle or disposition hides them.
Baseline composition preserves the original 3216 run, exact-input supplements
and historical outcomes; the final whole comparison has zero verdict differences.

## Standards and scope boundary

- Buk source standards SHA256: `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205` — applied to source ergonomics and controls.
- Buk Std standards SHA256: `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30` — read/applied within scope; no production Std/API change.
- F# standards SHA256: `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a` — applied to compiler/test ownership, stopping domains and canonical repair.

Historical qualification problems retain BORROW-QUALIFICATION-001 ownership;
LNK006 retains CALLABLE-THUNK-LINK-001 ownership. New failure relations, Send,
affine/item precision, nested storage, View-write APIs and stable escaping
closures remain excluded. This review claims the finite change and executed
comparisons only: no full suite, generated triples, S3 or whole-core qualification.
