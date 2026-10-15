# SCRATCH-CLAIM-CONTAINER-ESCAPE-001 record (C33)

Slice [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](../../slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md), split out
of [BORROW-CORE-001](../../slices/BORROW-CORE-001.md) T2.12 as the earliest landable fix (plan §8:
a demonstrated accepted-unsound reproduction). Branch `slice/scratch-claim-container-escape-001`,
base `ef13ad251` plus the Sprint 1 integration tip `4db75f56d` (merge `63c0cb476`). Coordinator
rulings BP-R16, BP-R19, BP-R21.

**Interim deviation (BP-R19).** Every build of this slice so far ran with `NuGetAudit=false` set for
that command only (the pinned runtime pack 10.0.11 fails restore on NU1902/NU1903 until
BUILD-RUNTIME-PATCH-001 lands). No such build is final evidence; the final evidence reruns after
BUILD-RUNTIME-PATCH-001 reaches this branch through main.

## The reproduction

Before the fix both probes were accepted. Sprint 1 T1.4 recorded original c3's ordinary run crashing
(`0xC0000005`) and c1's oracle run exiting 125 with the violation marker; this slice reproduced c3's
crash and c1's ordinary exit 42 on its own build. Accepting either breaks
`language/memory-allocation.md`: scratch storage cannot escape, including through retention into a
longer-lived container.

## The owner and the fix

Localization (hand probes, reproducible from the corpus cases below):
- a claim retained in the same body and stored into a List returned from the scratch block was
  already SEM351 (`g10-scratch-claim-direct-escape`, `g10b-retain-claim-escapes`);
- the same claim reached through a call (`source.One()`, whose inferred contract is a non-transfer
  `BackedBy(result, [self])`) was accepted: the scratch-backing recovery followed only transfers and
  undescribed results;
- c3 and c1 cross a helper with two Change inputs (`Step(change source, change items)`;
  Std.Kernel's `CollectStep[I](change iterator, change items)` for c1). No contract can state that
  flow (a Change input is never a retention source), and the callee did not reject it because a
  retained claim lends nothing of its source.

Under BA8 as ratified ("a value moved between two Change inputs is not retention and stays an escape
in the callee"), allocation backing is a dependency (ruling BP-R21). Two repairs of that one owner:
1. `BorrowRecovery` (`backedArguments`, `BorrowCalls.resultBackingSources`): the scratch-backing
   recovery follows a call result into each argument whose allocations it lives in (non-transfer
   `BackedBy` result sources); the borrow recovery is unchanged.
2. `BorrowForwarding.storesIncomingDependency` (was `storesIncomingCallable`): a value stored into a
   Change input that carries another Change input's allocation backing (a claim retained from it, an
   owner moved out of it) is a callee escape, SEM351 at the store, as a callable from another
   parameter already was.

The conformance half (ruling BP-R21 C) already holds under CONFREF1: a member keeping self's
allocation backing does not refine a slot stating `ItemRelation = .Independent` (SEM356, P6;
BKI202 for imports). `scratch-claim-container-independent-item` pins it on the c1 shape; an inferred
associated relation normalizes to the member's exact backing (CONFREF1), so the specialized
`CollectStep` sees it and repair 2 rejects the store.

## Verdict changes

Every flip below is the gate-4 exception of ruling BP-R21: the soundness reproduction (c3's crash,
c1's oracle catch) plus ratified BA8 and CONFREF1. Each flipped source stays as a SEM351
regression, located at the user's call (ruling BP-R24): a store inside a dependency's generic body
is reported at the call that instantiates it, with a note naming the body
(`Std.Kernel.CollectStep`). Proposed decision CB1 would restore each original shape.

| Case (before → after path) | Before | After | Unsafe twin | Census row |
| --- | --- | --- | --- | --- |
| C33 c1: `fail/memory-safety/scratch-claim-container-collect` | accepted; oracle 125 | SEM351 at the Collect call | (itself) | `claim/C33/c1` closed |
| C33 c3: `fail/memory-safety/scratch-claim-container-loop` | accepted; native crash | SEM351 at Step's store | (itself) | `claim/C33/c3` closed |
| `run/memory-safety/g10b-collect-shared-claim-valid` → `fail/memory-safety/g10b-collect-shared-claim-change-helper` | exit 42 | SEM351 at the Collect call | `scratch-claim-container-collect` | `residual/CB1/g10b-collect-shared-claim-change-helper` |
| `run/memory-safety/g10b-loop-shared-claim-valid` → `fail/memory-safety/g10b-loop-shared-claim-change-helper` | exit 42 | SEM351 at Step's store | `scratch-claim-container-loop` | `residual/CB1/g10b-loop-shared-claim-change-helper` |
| `run/memory-safety/g3c-default-collect-fail-path-closes` → `fail/memory-safety/g3c-default-collect-claim-change-helper` | exit 41 | SEM351 at the Collect call | `scratch-claim-container-collect` | `residual/CB1/g3c-default-collect-claim-change-helper` |
| `run/relations/confref-collect-forwarded-item-field` → `fail/relations/confref-collect-forwarded-item-field-change-helper` | exit 42 | SEM351 at the Collect call | `scratch-claim-container-collect` (same store, inferred relation) | `residual/CB1/confref-collect-forwarded-item-field-change-helper` |
| borrow-matrix mirrors `g10b/g10b-{collect,loop}-shared-claim-change-helper`, `g3c/default-collect-claim-change-helper` | accept | reject SEM351 | as above | as above |

Coverage kept: `run/memory-safety/collect-fail-path-closes-valid` (and its `g3c` mirror) drives the
same Collect → CollectIntoList → CollectStep path and Collect's discharge of a collected item on the
iterator's failure path (exit 41, natively and under the corpus oracle), with items that keep no
backing of the iterator (a raw counter pointer). It replaces the removed perf-parity rows; each
fixture's `#c33-replaced` note records the old and new values. ModeParity keeps the R69 case in its
rejected form. Coverage lost until CB1: an accepted Collect over a conformance that forwards its
member's relation (R69's run form).

## Infrastructure note

On this branch's base, the seven `run/recursive-storage/deep-*` corpus cases (1,000,000 allocations
each) time out after two minutes in the corpus runner, also when run alone. The corpus runner now
builds every run case under the poison-and-quarantine oracle (Sprint 1 integration); the same
program built without it runs in under five seconds. This slice changes no code generation; the
row belongs to Sprint 1's integration.

## Census rows (for the Sprint 1 census join)

| Row | Kind | Partition | Verdict | Mechanism | Owner | Std impact |
| --- | --- | --- | --- | --- | --- | --- |
| `claim/C33/c1`, `claim/C33/c3`, `claim/C33/read-through-control` | soundness | programme-owned | closed by executed SEM351 regressions | BA8 Change-to-Change allocation backing | this slice | none |
| `residual/CB1/g10b-collect-shared-claim-change-helper` | false-rejection | residual | NEW | a Change input as a retention source for allocation backing | owner decision CB1, then BORROW-PRECISION-001 or the Std rewrite | Collect over claim-retaining iterators is rejected |
| `residual/CB1/g10b-loop-shared-claim-change-helper` | false-rejection | residual | NEW | same | same | none (user helper) |
| `residual/CB1/g3c-default-collect-claim-change-helper` | false-rejection | residual | NEW | same | same | Collect over claim-retaining iterators |
| `residual/CB1/confref-collect-forwarded-item-field-change-helper` | false-rejection | residual | NEW | same | same | Collect over iterators whose ItemRelation forwards the receiver |
| `residual/CB1/claim-change-to-change-store` | false-rejection | residual | NEW | same (the rule's intended pin: ran 42 on `63c0cb476`, sound, now SEM351) | same | none (user helper) |
| `precision/v11-call-result-backing-loan` | false-rejection | programme-owned | REPAIR | caller-side backing loan of a non-transfer `BackedBy` source loans the source place, not its allocation backing: `return source.One()` with a local `source` (claim in outer storage) is SEM351 "outlives 'source'"; a Change-parameter `source` is accepted | BORROW-PRECISION-001 (CB1 narrowing) | none |
| `internal-error/v6-holder-mir062` | internal-error | programme-owned | REPAIR | MIR062 "relation contract of function was not produced" for a must_drop holder of a call result returned from scratch | TOTAL-VERIFY (TV-10) | none |
| `residual/token-allocator-or-look-claim-retained` | false-rejection | residual | NEW | a token referent that can hold allocation backing retains a scratch allocator, a scratch-backed Look argument, or another token's referent, read only, that the callee never stores (q4, q5, r4; pins `token-allocator-unstored`, `token-look-unstored`, `token-referent-unstored`; unsafe twins u4b, u5b, u1 ran oracle 125 on `6d694f7a4`); needs a callee store fact for token referents, which OD2b leaves unstatable | OD2b follow-up, BORROW-PRECISION-001 | none (user helpers) |
| `residual/token-referent-buffer-backing` | false-rejection | residual | NEW mechanism | another token's referent place retains its container's own buffer backing with its contents' (r3b: a span over a list allocated in `temp` whose elements live in outer storage; pin `token-buffer-unstored`, unsafe twin u1): a backing loan names the scratch region, not the allocation, so the split needs a per-allocation "own buffer only" backing fact issued from the producer's stated contract (ruling BP-R82; no special case for builtin constructors) | BORROW-PRECISION-001 (Sprint 4) | none (user helpers) |
| `diagnostic/scope-end-first-carrier-name` | wrong-diagnostic text | programme-owned | REPAIR | a scope-end conflict names the loan's first carrier (`BorrowSolve.addConflict`, `Seq.tryHead`), not the holder live at the witness use: u1 (`scratch-claim-container-token-two-token-swap`) names the inner list `xs` where the outer `ys` holds the owner; pre-existing | Sprint 3 BORROW-WITNESS-001 | none |

## Located diagnostics in dependency generics (ruling BP-R24)

Before, a rule broken inside a dependency's generic body (Std.Kernel's `CollectStep` reached from
`Iterator.Collect`) was reported with no span ("in a closure"): the applications a capsule body
demands for an already-existing key never inherited the consumer call that started the chain.
`ImportedGenericHir` now records each application's first demander (new or existing) and gives an
application without its own anchor the nearest anchored ancestor's call. `BorrowDiagnostics` names a
dependency template by its declaration key and `MirSourceDiagnostics` adds the note "the operation
is in the body of 'Std.Kernel.CollectStep', instantiated by this call".

## Control (iii)

`tests/fixtures/runtime-oracle/c1-read.buk` keeps c1's types and iterator but no longer escapes
safely (that is SEM351 now). Its claim leaves the scratch region only through the unsafe native
observer: `oracle_observe` keeps the claim's control address inside the region, and after the region
`oracle_report` reads the payload and performs the escaped claim's release (the strong-count
decrement normal cleanup does). Ordinary: exit 42, stdout `00000028`. Oracle: stdout `dddddddd`,
exit 125 with the violation marker (the quarantine sweep catches the write). A read-only escape is
outside T1.4's stated detection limits: a read alone shows the poison bytes but no marker (exit
`0xdddddddd + 2`), since the oracle detects writes to quarantined memory. `c1-safe.buk` (O22) uses an inline collect loop.

## Proposed decision

CB1 (development/decision-log.md): a Change input as a retention source for allocation backing only,
with the caller-side backing loan narrowed to allocation backing. Owner ratification required; not
implemented.

## Round 1 (rulings BP-R27, BP-R29, BP-R30, BP-R38)

The three Tier-C surfaces found further accepted scratch escapes (soundness surface) and
precision, anchor and test gaps (the other two). Each escape below was wrong code on the merged
base `c39a31f8e` (oracle exit 125, executed) and is now SEM351 (one SEM329), with a corpus case
and a borrow-matrix mirror.

- **F2, stated contracts.** `incomingDependencies` (was `storesIncomingDependency`) checks every
  allocation-backed incoming value against `retainedSource`, whatever the source's mode. A stated
  `backed_by(items, t)` no longer hides a Look input `s` stored into `items` (`stated-look`, with
  its inferred twin `inferred-look`).
- **F3, typed-failure payloads.** A contract states no fact of a failure payload. The backing
  recovery (`BorrowRecovery.failureBacking`) therefore follows an allocation-backed caught or
  propagated failure into every argument of its call that can carry backing. Relation inference
  reads the payload the same way (`MirRelationInference.failurePayloadCall`, a
  `BackedBy(result, arguments)` reading). Without the inference half a sound outer-storage twin
  was rejected at the export check. Pins: `failure-caught`, `failure-propagated`; valid
  `failure-outer-valid`.
- **F1, closures.** The owner was store recovery. A call's Change argument counted as a mutation
  of its root, but a container mutator terminator (List.AddReserved's checked insert, a small-list
  add or set) did not, so a closure's retention into a Change capture never reached its creator.
  `BorrowAffine.mutatorChangedRoots` (the receiver of `MirFacts.mutatorRetention`) now feeds the
  recovery's point changes. Carry, not reject: in the backing recovery the creator names an
  operation-backed leaf (a retained claim) by its followed operand, and a closure-built producer or
  a closure-body call result by what it carries. Pins: `closure-store` (g3),
  `closure-change-capture` (g5), `closure-iterator` (g), `closure-callable-param` (g4) and
  `closure-outer-holder` (SEM329). Valid: `closure-inside-valid` (g7), `closure-outer-storage-valid`,
  `closure-iterator-outer-valid`, `closure-call-retention-valid`.
- **F4.** SEM351 pins for d (`change-shared-helper`), f (`look-call-result`), h (`callable-pull`),
  j (`box-holder`), m2 (`interface-stated`) and p2 (`write-token`). The source-free n3 and n4 are
  matrix library cases `g10b/sf-scratch-claim-pull-result` and `g10b/sf-scratch-claim-generic-step`,
  ok in both `source-path` and `published-artifact` modes. F5's three internal errors (MIR032,
  ABI002, BKI201) are routed by the coordinator to the census and Sprint 2.
- **P1, the reason.** `MirSourceRule.AllocationBackingEscape` names the escape as what it is, not
  a borrowed value:
  - `IntoChangeInput`: "'Step' stores a value that keeps the allocation backing of Change input
    'source' into Change input 'items'". Advice: pass the source by look or take, or store the value
    in the caller (CB1 open); for a Look or Take source, state the retention.
  - `PastScratchRegion`: "a value in 'Run' keeps the allocation backing of scratch region 'temp'
    and leaves the region".
  The callee store, the scratch exit, the returned-boundary export (which prefers a scratch backing
  loan) and the failure-backing export report it. `BorrowDiagnosticTests` pins the messages, the
  advice and the dependency-body note.
- **P2.** `StableKey.declarationName` and `StableKey.memberName` own the template-name decode
  (methods; a type-application member by its owner type). A violation in a closure keeps
  "a closure" as its subject (pinned on `m8/g-generic-container-closure-downgrade`).
- **P3.** CB1 now says that the v11 rejection holds for a local `source` (a Change-parameter source
  is accepted) and names the current `*-change-helper` pins. `claim-change-to-change-store` is the
  rule's intended pin and a CB1 residual row (census table).
- **P4.** Accepted boundary pins: `claim-look-source-change-container-valid` (p01, a Look source
  retained into a Change container) and `claim-change-call-fresh-owner-valid` (p19).
- **A1.** `collect-fail-path-closes-valid` counts its discharges (`WrappingAdd`), so a double
  discharge exits 42. The t3-2, t3-fp1 and t4-5 rows were recaptured once (`#c33-round1`).
- **A2.** No test failed without the MirMaterialization anchor stamp (`Origin`), so it is removed.
  The HIR fallback (`ImportedGenericHir.anchoredOrigin`) carries the four located cases.
- **A3.** R69 is guarded by the corpus expectation `SEM351 @ 62:27` of
  `fail/relations/confref-collect-forwarded-item-field-change-helper` and by the location of
  `fail/memory-safety/scratch-claim-container-collect`. The ModeParity pin only keeps the two
  modes' rejections identical, and its comment now says so.
- **A4.** `ImportedGenericHir`'s duplicate lookups are folded. The Std-site note is text only: it
  names the body ('Std.Kernel.CollectStep') and has no span, which suits source-free consumers. The
  related note "this call instantiates the generic body" is kept although it repeats the primary
  range for a dependency body: `BorrowDiagnosticTests` ("artifact generic conflict is anchored in
  the consumer after source removal", BORROW-DIAGNOSTICS-001) pins it.
- **A5, known limit.** One shared application body reports only its first demander. Two modules
  making the same scratch-backed Collect escape over one iterator type get one SEM351, at the call
  in the module that sorts first; the other is reported once that one is fixed. The choice is
  deterministic (source module order, not scheduling).

Verdict changes of the round, each executed on both compilers (BP-R38):

| Case | `c39a31f8e` (merged base) | Round 1 | Note |
| --- | --- | --- | --- |
| the 15 new SEM351/SEM329 pins above | 8 wrong-code (oracle 125), 7 rejected | rejected | soundness; the 7 were already closed by the slice's two repairs, and F4 pins them |
| `run/memory-safety/scratch-claim-container-closure-call-retention-valid` | rejected, SEM351 (fail-closed: the creator could not name a closure-built producer) | accepted; exit 42 natively and under the oracle | precision gain: the closure stores, through a retaining call, a claim whose Shared lives in outer storage into an outer List. The claim's backing is that outer allocation, so nothing it holds dies with the scratch block |
| the other new valid twins and boundary pins | accepted | accepted | unchanged |

Diagnostic text moves, with no verdict change: every scratch-region escape that used the
borrowed-value template now reads `PastScratchRegion`, and the BA8 callee stores read
`IntoChangeInput`. The perf-parity rows that hash diagnostic text (t3-7, t4-11d, t4-5) were
recaptured with `#c33-round1`. Before that, a run with the old text restored (executed) showed
every one of them equal to its golden.

## Round 2: write tokens (rulings BP-R46, BP-R49)

Round 1's F2 removed the Change-only gate of the BA8 callee check. That rejected the sound generic
`SwapSlot[T](slot: MutView[T], take next: T)` of FfiTests: no contract can name a write token as a
retention target (OD2b), so every input stored through one became a callee escape. Restoring the
gate for token targets was not an option: `wt-take` (a scratch claim passed by Take to
`Put(slot, take r)` and stored through the token into an outer List) was then accepted and exited
125 under the oracle (executed). Ruling BP-R46 (B) makes the caller own the check, as BA1/BA8 do
for an unverifiable boundary:
- **Caller.** `BorrowIssue.callRetentions` gives every call one more retention per write-token
  argument (a MutView or MutableSpan, any mode): the token's referent keeps every other argument
  (Take, Look and Change) that can carry a loan, a callable or an allocator. The loans and
  allocation backing of each land on the token's viewed aliases (the caller's container), so a
  region-backed argument that leaves its region there is SEM351 at the caller
  (`PastScratchRegion`). Two bounds keep the rule from rejecting sound callers: a referent that can
  hold nothing (`MutableSpan[u8]`, Std.IO.Buffered `CopyPrefix`) keeps nothing, and an argument
  that holds a write token is no retention source (OD2b; `view-repointed-by-call` and
  `-by-closure` stay as they were). A token argument the body cannot name as a place keeps the
  dependency unseen and is rejected (MIR061, fail closed). The contract pairs of
  `BorrowCalls.retainingCalls` are unchanged; the token rule lives only where loans are issued.
- **Callee.** `BorrowForwarding.incomingDependencies` admits a store through a write-token
  parameter of an input's allocation backing or callable: the caller's retention carries both (a
  callable with its capture loans). What a token input leads to stays an escape (the caller
  retains no token), and so does a value backed by the callee's own region
  (`storesLocalAllocation`).
- **Closures (BP-R49).** A closure body admits a store between its captures as its creator's to
  check. With the callee admission above, a closure capturing a token and a scratch Shared that
  stores a claim through the token was accepted (oracle exit 125, executed); on `d99bbaf78` it was
  SEM351 (executed). `callRetentions` now treats each closure environment invoked at a point, or
  handed to a call there, like a call: a captured token's referent retains every other capture
  under the same bounds, and a closure body keeps a store of what another captured token leads to
  an escape.

Pins (corpus case and `g10b` mirror; each fail case is SEM351 at the caller unless noted, each
`-valid` twin runs 42 natively and under the corpus oracle):
`scratch-claim-container-token-{take,look,generic,nested,match-argument,callable-param,function-value}`,
`-token-callee-region` (SEM351 in the helper), `-token-closure` and `-token-closure-call`
(BP-R49), `token-callable-frame-store` (a frame-capturing closure stored through a token, SEM351 at
the caller), and the source-free pair `g10b/sf-scratch-claim-token-put{,-valid}` (imported `Put`
and generic `SwapG`), ok in `source-path` and `published-artifact` modes.
`scratch-claim-container-write-token` (p2) keeps SEM351, now at the caller (75:5) instead of the
store in Step. The FfiTests SwapSlot case passes unchanged.

Verdict changes of the round, each executed on both compilers (BP-R38; base `d99bbaf78` built in a
temporary worktree outside this one):

| Case | `d99bbaf78` | Round 2 | Note |
| --- | --- | --- | --- |
| FfiTests "generic Replace returns one old owner for cleanup from source and source-free" | SEM351 (the round-1 regression) | passes | the Std MutView token API (FN2) |
| the 11 new `-valid` token twins (corpus and `sf-scratch-claim-token-put-valid`) | SEM351 (false rejection) | accepted, exit 42 | precision restored by (B) |
| the 12 new token fail pins and `write-token` | SEM351 in the helper or the closure | SEM351 at the caller (`callee-region`: in the helper) | location only |

Census: no existing case (corpus, the borrow-matrix store run below, the borrow-matrix sample,
Std through grants, the dogfood programs) is newly rejected. The rule does newly reject three
classes of sound programs that no existing case covers (round-2 precision review, P2-1); round 3
below narrows it to the type-directed form and records what remains.
Not expressible today, so not pinned: a token inside an aggregate argument (`take h: Slot` with a
MutView field is SEM173, a Look holder SEM202) keeps the callee rejection (fail closed); a store of
a claim read from another token's referent needs `r.State.Retain()` through a View, an internal
error (HIR054 "invalid Copy read through View"); and `slot.Replace(Resource { ... })` with a
struct-literal argument is an internal error (HIR004 "malformed statement", also at `d1ef98941`).
Both are front-end and join census rows: HIR054 is `internal/SPAN-INDEX-VIEW-COPY-001`, fixed on
Sprint 2 TOTAL-VERIFY's branch by TV-1; HIR004 is TOTAL-VERIFY's TV-13
(`HirExpressionVerification.freshUseInitializer` with `HirViewReplace`). What HIR054 masked is a
round-3 finding (BP-R75, below).

**A hang the slice had introduced.** Since `c61c268d1` the backing recovery follows every
non-transfer `BackedBy` source. FfiTests "initialized pointer arrays preserve original backing
after extraction" (alias-diamond and alias-depth: `let p2 = Choose(true, p1, p1)` chains) then
doubled its work at every link and never finished (bisected and executed: `ef13ad251` and
`63c0cb476` pass in 6 s, `c61c268d1` and `d99bbaf78` run past 4 min at full CPU). Round 1's heavy
filter did not select the test. The two copies of each link reach the same steps with different
`visiting` sets, so the origin recovery (the borrow recovery and the backing recovery share its
loop) now takes a step met again (same value, carrier, selection, point and fallback) once in a
body whose flow has no cycle, where `visiting` never cuts a path (`BorrowRecovery.flowAcyclic`).
In every body, cyclic ones included, a load already expanded for the same carrier, selection and
fallback is not expanded again (`Expanded` in `recoverLoadedLocal`). That is sound: the first
expansion pushed every reaching definition and mutation of the load, and a step that expansion
later cut by `visiting` is an ancestor on its path whose own expansion pushed all of its
definitions, so nothing reachable from the load is left out (the FR-14 revisit argument); only a
real expansion is recorded, so a load cut by `visiting` or a growth cycle is still expanded on a
later path. Round 3 confirmed it is needed: without it the cyclic form (FfiTests
`alias-diamond-loop`, added in round 3) ran 104 s and failed MIR061. The test passes again (15/15). Two t3-7 rows and their t4-5 decided
forms move by loan numbering only (`#c33-round2`: a match with two identical arms issued its
origin twice); admission, diagnostics, conflict kinds, points, places and work are equal (texts
compared on both compilers).

## Round 3: type-directed token retention (rulings BP-R74, BP-R75)

**BP-R74, BA8's reachable-storage law.** Round 2 retained every other argument into a token's
referent, whatever the referent could hold. So `q2` (`Fill2(slot: MutView[Resource], data:
Span[i32])`, then `buf[0] = 2` while `xs` is live) was SEM202, although a `Resource` has no field
that can hold a `Span[i32]` loan. `BorrowIssue.writeTokenRetentions`, the one owner of the rule,
now keeps per argument only what the referent's type can hold (`CallRetention.Keeps`):
- the argument's view loans (a callable's capture loans included) when the referent type can hold
  a view or a callable (`canCarryView`, `CallableTypes`);
- its allocation backing when the referent type can hold an allocation-backed owner, a callable
  or an Allocator (`AllocationBackedTypes`, `CallableTypes`, `MirFacts.typesHoldingAny {Allocator}`);
- everything when the referent type can hold a type parameter or an erased interface
  (`MirFacts.typesHoldingAny`, fail closed);
- nothing when it can hold neither. Round 2's `MutableSpan[u8]` skip is this case, and its
  token-holding-source skip is the next paragraph's rule; neither survives as a separate filter.

The classifiers are the catalog's own transitive sets (`MirRelationCatalog`). The one new helper,
`typesHoldingAny`, reuses `MirFacts.typesHolding`. `issueStoredLoans` issues a retention's view
loans and its scratch backing separately, and `forwardRetentions` forwards only the kept loans.
MIR061 for an unnamed token is unchanged.

**BP-R75, what HIR054 and HIR004 masked.** `wt-two-token-fn` (`Move(slot: MutView[Resource],
source: MutableSpan[Resource])` builds `Resource { State: r.State.Retain() }` from an element
read through `source.GetChecked(0)` and stores it through `slot`) stopped at HIR054 on this tree.
With TOTAL-VERIFY's TV-1 (`6a2e6038b`) it was accepted, oracle exit 125. Round 2's caller skipped
token-holding sources (OD2b), and its callee rule followed only entry origins, while the claim's
origin is a view read inside the callee. The caller now owns the check:
- Another token input keeps none of its own loans in the target referent. OD2b holds: a token is
  no retention source of view loans.
- The target referent does retain the allocation backing the other token's referent place carries
  (its container's and its contents'), whenever both referent types can hold backing (round 4) (`RetainedDependencies.ReferentBacking`,
  forwarded from the places that token views). A claim of one token's referent, or an owner moved
  out of it, stored through another token is therefore checked where both referents are known:
  BA8's caller-side check.
- The callee admits such a store. A callable that the other token leads to has capture loans that
  are not referent backing, so it stays a callee escape, also when it is read through the token
  (`incomingDependencies` `tokenInput`).
- The closure form (`wt-two-token-closure`) is covered by the same environment retention.

The siblings of these shapes were hunted on a trial tree: the HIR004 shape `use old =
slot.Replace(Resource { State: s.Retain() })` (TV-13) in a function, a closure, a loop and with
a Change source, the HIR054 shape through a helper `Claim`, iteration and a struct literal. Every
unsafe sibling is SEM351 at the caller, and every valid twin is accepted. One sibling,
`sib-nested-call` (the claim made in a helper `Claim(r)` from an element read through `source`),
needs neither TV-1 nor TV-13. It is accepted with oracle exit 125 on the INT base `6d694f7a4` and
on round 2's `2b50f778e`, and this round rejects it (SEM351, pinned as
`scratch-claim-container-token-claim-call`). It is wrong code on main that this slice fixes.

**The trial tree.** `F:/Buk-worktrees/c33fix3-trial` is round 2's `2b50f778e` plus this round's
`src` diff, plus two TOTAL-VERIFY changes staged there only, never committed here: TV-1 (cherry-pick of
`6a2e6038b`) and TV-13's `HirExpressionVerification` hunk of `9ddc93069`. Every row was executed:
under the T1.4 oracle (borrow-matrix), and each accepted case also natively without the oracle (exit 42).

| Probe | `2b50f778e` | this tree | trial tree |
| --- | --- | --- | --- |
| `wt-two-token-fn`, `wt-two-token-closure` (wt9) | HIR054 | HIR054 | SEM351 at the caller; twins exit 42 |
| `h1` Replace literal, two tokens | HIR054 | HIR054 | SEM351; twin 42 |
| `h2` Replace literal in a closure, `h3` in a loop, `h4` with a Change source | HIR004 | HIR004 | SEM351; twins 42 |
| `sib-iter`, `sib-literal` | HIR054 | HIR054 | SEM351; twins 42 |
| `sib-nested-call` | accepted, oracle 125 | SEM351 | SEM351; twin 42 |
| `wt-look` and the round-2 `wt-*` family | SEM351 | SEM351 | SEM351; twins 42 |
| q2 (view beside a `Resource` referent) | SEM202 | accepted 42 | accepted 42 |
| q1 (heap owner moved between two outer token referents) | SEM351 in the callee | accepted 42 | accepted 42 |
| u1 (q1's unsafe twin: the moved owner's Shared in `temp`) | SEM351 in Swap, 19:17 | SEM329 at the scratch block | SEM329 |
| u4b (q4's unsafe twin), u5b (q5's) | SEM329 | SEM329 | SEM329 |
| q4, q5 | SEM329 | SEM329 | SEM329 (census row below) |
| sound reviewer's skip-2 probes t6, t6b, t16, t17 | SEM351 | SEM351 (t6b and t16 now at the caller) | SEM351 |
| t18, t19 (SEM165), t9 (SEM169), t24 (SEM125), u2 (SEM105) | same | same | same: front-end or argument-authority rejections before borrow retention, identical on all three |
| `sib-generic-move` and its twin | SEM165 | SEM165 | SEM165: the probe is not expressible (`use` of a generic `T`) |

**u1 is SEM329, not SEM351.** The rule that rejects u1 is G10B2's drop-after-region: an owner
declared outside a scratch block that holds storage allocated in the region at the block's end is
SEM329 at the block, as in `g10b2-helper-store-outer-local-escapes`. u1's outer list is a local of
`Run`, not a returned value, so that is the rule that applies. When the same store reaches a
returned list (`wt-two-token-fn`), the verdict is SEM351. The verdict is deterministic and its
location (the scratch block) is right. The text names the wrong local: "'xs', which borrows from
it, is still live", where `ys` holds the owner. The solver adapter names a loan's first carrier
(`BorrowSolve.addConflict`, `Seq.tryHead`), and the retention forwarded the loan to `ys` later.
That naming predates this slice and is census row `diagnostic/scope-end-first-carrier-name`
(coordinator ruling).

Diagnostics (round-2 N2, N4, P2-1 message):
- A scratch backing that reached a returned owner through a token retention is
  `RetainedPastScratchRegion(token, call)`. It has the `PastScratchRegion` text, plus the related
  notes "'slot' is declared here" and "the value is retained through write token 'slot' here" at
  the storing call (`BorrowExports` matches the retention that issued the loan on the referent, or
  forwarded it there). The new `BorrowDiagnosticTests` fact pins this on
  `scratch-claim-container-token-claim-call`.
- `token-callee-region` reads `PastScratchRegion` and names the region 'mine'. It is pinned in
  "allocation-backing escapes name their inputs or region".
- N2 (a token target named "Change input"): since BP-R75, a store through a token parameter is
  never `IntoChangeInput`. The callee admits every input's allocation backing there, and what it
  rejects is a callable, which is a frame or borrowed-result escape. The caller reports the
  escape, so N2's text no longer arises. The rule kept its round-2 name, and a token-target variant
  would be dead code.

Verdict changes of the round, each executed on both compilers (BP-R38; base `2b50f778e` built in
`F:/Buk-worktrees/c33fix3-base`, INT base `6d694f7a4` in `F:/Buk-worktrees/c33fix3-int`):

| Case | INT `6d694f7a4` | `2b50f778e` | Round 3 | Note |
| --- | --- | --- | --- | --- |
| `run/memory-safety/scratch-claim-container-token-view-plain-referent-valid` (q2) | 42 | SEM202 | 42 (native and oracle) | precision restored (BP-R74) |
| `run/.../scratch-claim-container-token-two-token-move-valid` (q1) | 42 | SEM351 | 42 | precision restored (BP-R75 callee admission) |
| `run/.../scratch-claim-container-token-two-token-swap-valid` (u1 twin) | 42 | SEM351 | 42 | same |
| `fail/.../scratch-claim-container-token-two-token-swap` (u1) | oracle 125 | SEM351 in Swap (19:17 of the probe) | SEM329 at the scratch block | moved from the callee to the caller (BP-R75); G10B2 rule |
| `fail/.../scratch-claim-container-token-scratch-allocator` (u4b) | oracle 125 | SEM329 | SEM329 | unchanged |
| `fail/.../scratch-claim-container-token-look-claim` (u5b) | oracle 125 | SEM329 | SEM329 | unchanged |
| `fail/.../scratch-claim-container-token-{allocator,look}-unstored` (q4, q5) | 42 | SEM329 | SEM329 | sound, newly rejected against INT since round 2: census row `residual/token-allocator-or-look-claim-retained` |
| `fail/.../scratch-claim-container-token-claim-call` (sib-nested-call) | oracle 125 | oracle 125 | SEM351 | wrong code fixed (BP-R75) |
| their `-valid` twins | 42 | 42 | 42 | unchanged |
| sound t6b, t16 | — | SEM351 in the callee or closure | SEM351 at the caller | location only |

The full borrow-matrix store was snapshotted on both compilers (`2b50f778e`: 3,135 cases;
this round: 3,147, the 12 new mirrors included) and compared. No verdict, code, position or class
moved across the 3,135 common cases, and all 12 new mirrors are ok. Fifteen cases change text only:
- 11 token cases gain the "retained through write token" related notes;
- `token-callee-region`, `g10-rr11b-scratch-helper-store-change-param`,
  `g10b-sf-helper-store-change-param` and `g10b2b-helper-own-scratch-retained-escapes` now read
  `PastScratchRegion`, naming the region, instead of the borrowed-value template. These are callee
  stores of the callee's own scratch backing (`BorrowForwarding` `localRegion`, round-2 sound N2
  and anchors N4).

**Census.** q4 and q5 stay rejected: they are the fail-closed cost of OD2b together with BP-R46 (B).
In q4, `Count(slot, in: temp)` is given a scratch allocator it never stores. In q5, `Peek(slot, r)`
is given a scratch-backed Look `Resource` it only reads. Neither stores anything, but their unsafe
twins u4b and u5b (a fresh owner allocated in `temp`, a claim of `r`, stored through `slot`) were
accepted with oracle exit 125 on the INT base. Telling the two apart needs a callee store fact for
token referents, which no contract can state today (OD2b). q1 is accepted now, so the planned row
`residual/token-to-token-move` is dropped. The precision review's P2-1 class (a view or Copy
argument beside a referent that cannot hold it) is resolved by BP-R74.

## Round 4: referent backing by type (rulings BP-R79, BP-R81, BP-R82)

**BP-R79, the source token's referent.** Round 3 retained another token's referent backing
whatever that referent's type was. r1 (`Look2(a: MutView[Resource], b: MutView[i32])`, with `b`
into a list allocated in `temp`) was therefore SEM329, although an `i32` referent can hold no
allocation backing. `keeps` (BorrowIssue `writeTokenRetentions`) now gives `ReferentBacking` only
when the source token's referent type can hold backing. It uses the same capacity test as the
target: `AllocationBackedTypes`, `CallableTypes`, the unknown holders (type parameters, erased
interfaces) and the Allocator holders. A holder of a token, whose referent this rule does not read,
counts as able to hold everything (fail closed). r1 is accepted and exits 42 natively and under the
oracle, pinned as `run/memory-safety/scratch-claim-container-token-int-referent-read-valid`.

**BP-R82, what stays.** r3b (the other token spans a list allocated in `temp`, whose elements'
Shared values live in outer storage) stays SEM329. A backing loan names the scratch region, not the
allocation. The list buffer's loan and an element's loan reach the token's viewed places alike
(executed trace: r3b's buffer loan is issued at the list's definition, u1's element loan at the
Shared's definition and forwarded into the list). Typing a loan by its first carrier would drop
real escapes: a coarse carrier, such as a wrapper or a call result backed whole by an ordinary
allocator argument, out of which an element is later moved; and a `Make(in: temp): List[T]`
whose elements are in the region too. So the record's wording is now exact: the referent place's
backing, its container's and its contents'. The precise split is a NEW mechanism (a per-allocation
"own buffer only" fact from the producer's stated contract), routed to BORROW-PRECISION-001 as
census row `residual/token-referent-buffer-backing`, pinned `token-buffer-unstored`. r4 (the same
shape with the elements in `temp`, only counted) joins `residual/token-allocator-or-look-claim-retained`
(P3-2), pinned `token-referent-unstored`. Both have u1 as their unsafe twin.

**BP-R81, MirVerifierTests.** "field storage verifies owner transfer independently of availability"
(mutation `borrowed`) expected MIR032 but got MIR061. Run alone, it failed under Production and
shadow-assert alike, on `2b50f778e` and on round 3, and passed on `6d694f7a4`. It had not been in
the slice's selections. The move came from round 1's BA8 callee rule: storing a Look OwnedArray into
a Change field is a callee escape (MIR061), a source violation the verifier reports before an
invariant (DS1). The test now stores into a local holder's field, so the BA8 rule has nothing to
reject and availability alone answers (MIR032). It also asserts that the full admission rejects
every forgery. The theory passes 5/5 in both modes.

Soundness on the trial tree (TV-1 and TV-13 staged, executed under the oracle; accepted twins also
native): wt9 in both forms, h1–h4, sib-iter, sib-literal, sib-nested-call, the round-2 `wt-*`
family, t6, t6b, t16 and t17 are SEM351. u1, u4b and u5b are SEM329, and every valid twin exits 42:
the same verdicts as round 3 (78 probes). r1, r1c and r1d are accepted. r3b and r4 are SEM329.

Verdict changes of the round, each executed on both compilers (BP-R38; round 3's `372d2d24d`
built in `F:/Buk-worktrees/c33fix3-r3`):

| Case | `372d2d24d` | Round 4 | Note |
| --- | --- | --- | --- |
| r1, `run/.../scratch-claim-container-token-int-referent-read-valid` | SEM329 | 42 (native and oracle) | precision restored (BP-R79) |
| r3b, `fail/.../scratch-claim-container-token-buffer-unstored` | SEM329 | SEM329 | unchanged; residual (BP-R82) |
| r4, `fail/.../scratch-claim-container-token-referent-unstored` | SEM329 | SEM329 | unchanged; residual (P3-2) |
| r1c, r1d (controls) | 42 | 42 | unchanged |

The full borrow-matrix store was snapshotted on this round and compared with round 3's snapshot
(same code as `372d2d24d`). Of the 3,147 common cases, none changed verdict, code, position, class
or text, and the 3 new mirrors are ok.

Recorded for the anchors review (REV-C33-SOUND r3, F-b, P3): x1/x1c is a call result derived from a
scratch-backed token referent and stored into the outer list. It is rejected at the right place,
71:5, but with the borrowed-value text "…outlives 'storage'" instead of `PastScratchRegion` naming
'temp'. The text move needs that path's scratch recognition (`BorrowExports`, the
`scratchBacking` selection over a call-result loan), which is not a one-line change, so it is not
made in this round.
These observations (71:5 and the accepted valid twin) come from the TOTAL-VERIFY TV-1 trial tree.
On this slice's own tree and on the soundness-integrated tree, which do not carry TV-1, x1, x1c
and x1b and their valid twins all stop before borrow checking at the infrastructure error
`ConsumerVerification "HIR054 invalid Copy read through View"` (identical at jobs 1, 2 and 8;
bundle anchors review, F-b and N5). The x1 pins and the region-name census row come with the TV-1
integration in Sprint 2.

## Evidence (interim builds, BP-R19)

All runs on this branch's worktree, `NuGetAudit=false` per command (the base predates the runtime
patch); none is final evidence.

Round 4, code candidate `660541788`:
- Heavy run under Production: the round-3 selection plus MirVerifierTests. TRX
  `.buk/test-results/0d53f209ed3848b6987cf0a5703f6bd1/k3nig_NULLPTRXDE_2026-10-15_16_12_40_net10.0.trx`
  (SHA-256 `8e5d60de…`), 6,191 executed, 6,191 passed: corpus 4,871, FfiTests 194,
  MirVerifierTests 214, BorrowDiagnosticTests 59, FactProducerGateTests 28, RuntimeOracle 63,
  ModeParity 57, the sample shards and every PerfParity class.
- BP-R80 selection under `BUK_VERIFY=shadow-assert`: PerfParity, RuntimeOracle, ModeParity,
  BorrowDiagnosticTests, FfiTests, FactProducerGateTests, MirVerifierTests and BorrowRelationTests.
  TRX `.buk/test-results/47dc085ea8c84882a1660b4026d7a730/k3nig_NULLPTRXDE_2026-10-15_16_47_10_net10.0.trx`,
  1,206 executed, 1,206 passed, 0 failed.
- Borrow-matrix store against round 3 (above): `.buk/c33fix/snap-cand4` against `.buk/c33fix/snap-cand3`.
- Trial tree: 78 probes, as listed in "Round 4".
- `check` passes.

Round 3, code candidate `f76f90dbd`:
- Heavy run, the round-2 selection with FactProducerGateTests: TRX
  `.buk/test-results/37ae10e7c9b54159b21e9e56b57ca03e/k3nig_NULLPTRXDE_2026-10-15_14_13_33_net10.0.trx`
  (SHA-256 `748aef13…`), 6,000 executed, 6,000 passed. That includes 16 corpus shards (4,868),
  FfiTests 194 (with `alias-diamond-loop`), BorrowDiagnosticTests 59, FactProducerGateTests 28,
  RuntimeOracle 63, ModeParity 57, the four borrow-matrix sample shards and every PerfParity class.
  No perf-parity golden moved.
- FfiTests alone: the pointer-array theory 16/16 in 7 s (alias-diamond 0.9 s, alias-depth 2.4 s).
  Without `Expanded`, `alias-diamond-loop` ran 104 s and failed MIR061.
- Borrow-matrix store snapshot comparison against `2b50f778e` (above): `.buk/c33fix/snap-cand3`
  against `F:/Buk-worktrees/c33fix3-base/.buk/snap-base`.
- Probe runs on three trees (`2b50f778e`, `6d694f7a4`, the trial tree), with each accepted
  twin built natively and run (exit 42).
- Std grants pass; `grants -Manifest` builds bsum, Rift and Weave.
- `pwsh ./tools/buk.ps1 check` passes.

Round 2, code candidate `306f402db`:
- Heavy run (corpus, borrow-matrix sample, BorrowMatrix, PerfParity, `Slice=architecture`,
  RuntimeOracle, ModeParity, MemorySafety, BorrowDiagnosticTests, FfiTests,
  FactProducerGateTests): TRX
  `.buk/test-results/80dffba4fd5443e5b2a33fecd23a219b/k3nig_NULLPTRXDE_2026-10-15_09_08_42_net10.0.trx`,
  5,985 executed, 5,985 passed. The FfiTests pointer-array theory and the seven
  `run/recursive-storage/deep-*` oracle cases are among them.
- The round-2 selection at `ed973fe28` (before the gate refactor, no behavior change; it lacked
  FactProducerGateTests, which failed 2 of 28 at that code, TRX `dab6a365…`, before `306f402db`
  fixed them): 5,957 executed, 5,955 passed; `WorkerEmissionTests` (jobs 8) and the oracle cons-list
  linearity timing failed under machine load and passed on rerun (8/8), recorded as
  infrastructure.
- Parity rows after `#c33-round2`: DenseParity and MirRenumbering Dense 11/11 (also in the heavy run).
- Borrow matrix `g10b`, `g3c`, `m7`, `g10`, `m8`: 312/312 ok at `ed973fe28` code (`.buk/c33fix/m5`);
  the source-free token pair also in `published-artifact` mode: 2/2.
- Base `d99bbaf78` (temporary worktree): the new pins as tabled above; the FfiTests pointer-array
  hang bisected on `ef13ad251`, `63c0cb476`, `c61c268d1` and `d99bbaf78`.
- Std grants pass; `grants -Manifest` builds bsum, Rift and Weave (at `306f402db`).
- `pwsh ./tools/buk.ps1 check` passes.
