# BP-R236: open-typed values in an allocation-backed template result (coordinator design, binding)

Supersedes the shape gates of BP-R196 (outer container), BP-R219 (container path) and BP-R227's
`callsUnselectedAssociatedRelation` trigger. Each was a shape list; the invariant is about provenance.

## Invariant
A published template result contract covers every open-typed path of the result, or the result is
undescribed and each application completes it (P3c/EL1). Never a contract that silently omits an
open-typed value's backing.

## Part 1: type gate (when open-typed values carry relations)
`openSourceTemplate` is true when BOTH hold:
- the result type, decomposed through generic definitions (`MirFacts.holdsOpenTemplateType`: application
  arguments, struct/tuple fields, enum payloads, inline arrays, container payloads), holds a BARE open type
  (a type parameter or an associated projection), and the result is not itself bare-open (P3c route);
- the result carries own facts by the catalog's BASE reading: `MirRelationCatalog.carriesRelations` on the
  result type evaluated WITHOUT `openSource` (no circularity).
Consequences: Collect (`List[I.Item]`) and `Pair[T] { Item: T; Buf: List[u8] }` are on; `Wrap[T] { Item: T }`
and `MapIterator[Self, F]` / Filter / MapError (no own facts) stay off, so their EL1 route and the SEM356
refinement are untouched. `ownsOpenTemplateType` becomes a special case of this gate (delete it if unused).

## Part 2: provenance check inside inference (replaces `callsUnselectedAssociatedRelation`)
With the gate on, every open-typed value that reaches a returned value must have relations the
template-level inference can name: a Take/Change/Look parameter or a field/payload of one, a call whose
template-level reading names its sources, a closure capture. If any open-typed value reaching the result has
an origin that yields NO relations at template level (an unselected associated relation such as `I.Next`, a
readingless callable invocation such as `make()`, an open application whose template-level reading is empty),
the result is undescribed (`Ok None`): fail closed to the applications.

## Fact to establish first (one build, record it here)
What template-level inference sees for `NextOf[I](change iterator)` and for `make()` inside Pair's body:
the EL1 reading (part 1 covers it) or nothing (part 2 defers it). Name, for each reviewer probe (pe, pt, pc,
pn), which part closes it.

## Regression matrix (by route, not by shape)
Routes {Take parameter, field of a Take/Change parameter struct, Change callable, helper template, direct
`I.Next`, nested generic, closure capture, Option/inline-array parameter unwrapped} x results {Pair, tuple
`(T, List[u8])`, enum case with both}: each escape located SEM351 in Production and shadow-assert; each
storage twin 42 native + oracle build. Unchanged: Wrap, the 7 BP-R191 Collect cases, Map/Filter/MapError
(Std.Kernel builds, no SEM356), the container-path corpus, the source-free forms. Std must build and the
Std-dependent corpus slices must run (part 1 may move Std contracts of allocation-backed templates holding a
type parameter: report every moved Std contract). Before FIXED: rev-closeout-b-2's r1-r3 probe sets in full.

## Rejected
Deferring every allocation-backed open-holding template (option a): it makes Collect undescribed and
regresses BP-R191. Narrowing either part without a message to the coordinator.

## BP-R236a (coordinator, after the Std fact)
Fact: Std.Kernel's MapIterator/FilterIterator/MapErrorIterator hold the transform callable, so
`carriesRelations` is true for them (callable-only: no relation or allocation-backed part), and part 1 as first
written made the open `Self` moved into `result.Source` a published relation (SEM356). Ruling: part 1's base
reading is RelationTypes ∪ AllocationBackedTypes; an exit type that is callable-only AND holds an open type is
undescribed (P3c/EL1). Every own-facts exit holding an open type is therefore inferred (parts 1+2) or deferred.

## Fact recorded (CLOSEOUT-B-W3, 2026-10-21 ~15:15)
Fallible calls (`NextOf[I](change iterator)`, `I.Next`, `make()` in a fallible body) reach template
inference as `MirInvokeSuccess` (often under `MirAwait`) of an invoke terminator, not as `MirCall`: part 2's
unnamed-open-origin hook must read `MirInvokeSuccess` (it does in the WIP 2a01eeed2). With BP-R236a Std.Kernel
builds with no SEM356. Open at W3's rotation: `BorrowExports.verifyResultContract` excuses a template's
undescribed result only for retention-only relations or the old callsUnselectedAssociatedRelation; it must use
the same predicate/outcome as inferFrom's deferral (one owner), or pe/pc/pt/pn fail closed as MIR062.

## BP-R236b (coordinator, after W4's storage-twin finding)
A Deferred exit publishes no facts, so its template body must not be checked against an empty stated set:
inferFrom returns one outcome (Described / Deferred / Undescribed) read by both export consumers
(verifyResultContract, authenticateReturn); a Deferred body is checked through its applications. At an
application of an allocation-backed Deferred result the caller applies the existing caller default (T2.12b /
G10B: backed by every backing-carrying argument, callerDefaultCovers' owner): caller-side backing only, so the
rule stays fail-closed. Escapes pe/pt/pc/pn are located SEM351 at Make (part 2 reads through MirAwait to the
invoke success and skips checked-primitive invokes such as GetDisjointMut).

## BP-R236e (coordinator, after the Std.Thread finding)
BP-R236a deferred every callable-only exit holding an open type; ThreadScope[E].Spawn's ScopedSpawn[E] holds E
only inside its work callable's failure type, so 36 Std.Thread scope cases failed (SEM358 at Spawn's return,
BackedBy(result, work) not restated by EL1). Narrowed: a callable-only exit holding an open type is Deferred only
when an inferred fact's source or target path is itself an open-typed value (MapIterator's Self -> result.Source);
facts from non-open parameters (Spawn's `work`) stay Described. Part 2 still applies first. An open-typed value
reachable through a callable's environment (a closure capturing a T) counts as an open-typed value.

## BP-R236f (coordinator, after the pattern-binding route)
A pattern-bound local (match/`is` binding, struct destructure, Option/Result payload, let-destructure) has the
scrutinee's place path as its origin; part 2 names it (field/payload of a parameter) or defers the exit; it is
never invisible to the provenance check. The route matrix includes field-destructure and Option-payload routes.

## BP-R236f as implemented, and BP-R236g (two ratified deviations), CLOSEOUT-B-W5 FIXED-4 c2694f939
BP-R236f (W5): with the gate on, a value whose type holds an open type at any depth carries what an application
substitutes there (openSource = gate and holdsOpen), so a Holder[T] or Option[T] parameter's field or payload keeps the
parameter's place path. The store recovery follows only catalog-carrying types and omitted the open part of a stored
aggregate; a stored value's open-typed parts are read from the historical reading (Item <- h.Inner, Item <- o.Some,
Take; MirRelationInference.openStoredParts), and an unreadable one leaves the exit Deferred. Main accepted these
escapes (oracle 125).
BP-R236g (a), part 2 scope, RATIFIED: a result that every return reads only as a nonempty set of Look/Change borrows of
input places stays Described even when an unnamed open value was read: that value lives in the input's storage, which
the caller holds through the result's borrow, and the input's own relations (retentions) state its backing
(FollowsViewedBacking at the caller). Once.GetOrInit's View[T] of self: a storage init runs 42 (= main); a scratch init
SEM329, a scratch span through Once SEM202+SEM329.
BP-R236g (b), unselected associated relation, RATIFIED: an exit whose reading depends on an interface slot applying an
associated relation no exact conformance selects (a default body returning self.Get() through Self.R; a non-open
result, so part 2 never fires) is Deferred at the ExitInference owner via BorrowCalls.callsUnselectedAssociatedRelation
(FORWARDED-LENDING-DEFAULT-ICE-001's trigger); verifyResultContract excuses it through resultDeferred and every
application checks it. Fail-closed direction. Std contract diff vs FINAL-INT e1490c3a6: one move, Std.Sync
Mutex/RwLock[X].Create application gains BackedBy(result.Created, value), BackedBy(result.NotCreated.Value, value)
(more facts; fail-closed).

## BP-R236h (coordinator, binding, 2026-10-22): the gate follows open-typed INPUTS, not only the result type
Defect (pre-existing on main; rev-final-s1 r1 F2, FINAL-FIX twin tw-b): `Build[T](value: T, ..): List[Resource]
requires T: Lend` writes `value` into `out` through the slot's stated `backed_by(out, self)` and returns `out`; from a
scratch region the list holds a Shared claim of temp (native 42, oracle 125). Facts (FINAL-FIX trace, ff-trace):
(1) template level: part 1's gate is off (the exit holds no open type), so inferFrom never names `value` (openSource
false) and the template publishes only BackedBy(result, storage), at every nesting depth (a4, a7); (2) the application
reads the slot's stated backed_by through the Look `self` as a view borrow (InferredBorrowOrigin.derive): inferred
SharedBorrow(result, value), never BackedBy(result, value); (3) BorrowExports.verifyResultContract skips the comparison
for a non-Explicit result that can carry no borrow; callers read the completed contract as exact. tw-a (a Views result
that can carry a view) runs the comparison and hits MIR062.
**Rule.** Part 1's gate is on for an exit that carries own facts (BP-R236a's base reading) when EITHER its type holds
a bare open type (as before) OR some parameter's type holds an open type at any depth (an open-typed input whose
backing may reach the result through a call, a slot's stated relation, a retention or a derived write). With the gate
on, part 2 runs unchanged: the exit is Described when template-level inference names every open-typed origin reaching
the result (a slot's stated relation names its sources: Build -> BackedBy(result, [value, storage])), else Deferred
(each application completes it; callers apply the caller default). Invariant (BP-R236): a published template result
contract covers every open-typed value that can reach the result, whether through the result's type or through the
template's inputs. Not a shape list: the trigger is "an open-typed input exists"; part 2's provenance check decides.
**Expected Std effect** (FINAL-FIX's upper-bound experiment over all 20 lib packages: only String.Format and
LineReader.ReadLine leave Described). Each moved Std contract gets an executed application probe: Format of a view of a
local returned from a function runs 42 native + oracle; io-lines, Weave/bsum/Rift (ReadLine users) unchanged.
**Not part of the fix (recorded for BORROW-CLOSEOUT-002 C2, defence in depth):** fact (2), a slot's stated backed_by
read as a borrow at the instance (should yield backing), and fact (3), the export check's skip for non-Explicit
allocation-backed results (should compare BackedBy extras). Under the rule both are masked for callers (a Deferred
application's callers apply the caller default; a Described template now names the sources); each gets a census row
with its probe so the residual is visible.
**Refused:** including the open input conservatively in every Described contract (it would pin String.Format results
to their arguments' referents); a type list of input shapes.
**Acceptance.** tw-b, a4, a7 scratch forms located SEM329 (Production + shadow-assert); their storage twins (-sv) run 42
native + oracle at depths 1-3; tw-a and a9 run or are located, no MIR062; Format/AppendFormat/WriteFormat probes and
BP-R262b's containment fix unchanged; Std contract diff vs f25c87075 with every moved contract named and probed;
BP-R233: rev-closeout-b-2's full R236 probe sets (p, p5, pq, pe/pt/pc/pn, oi/fx/dl, destructure routes) and the
rev-final-s1 p3 set.

## BP-R236i (coordinator, binding; corrects BP-R236h's premise)
FINAL-FIX-5 (WIP 5f6a7f02e) showed the gate alone does not close tw-b: with it, template Build[T] declares
SharedBorrow(result,[value]) + BackedBy(result,[storage]) (a stated backed_by on a Look `self` keeps AccessOrigin Look;
only Change sources go backing-only under CRS1), and the instance Build[Resource] then DROPS the borrow at BP-R236b's
filter (MirSummaryScheduler ~845, holdsBorrow: List[Resource] cannot hold a borrow), so Make still reads
BackedBy(result,[storage]). The gate does close tw-a/a9 (MIR062 gone; located rejections; valid twins 42).
**Rule.** At the instance filter, a result borrow on a path that cannot hold a borrow becomes BackedBy(target, sources),
united with any BackedBy on that target, instead of vanishing: a dependency the type cannot carry as a borrow is kept as
backing (fail-closed, symmetric to CRS1), at the one site where the type argument is known. Refused: reading Look-source
stated retentions as backing-only at template level (at T = StringView the instance would add a borrow the template
lacks: MIR062 again); deferring through access-only facts (needs part 2's call hook extended to open applications).
Acceptance as BP-R236h, plus the Std contract diff measured with every move probed.
