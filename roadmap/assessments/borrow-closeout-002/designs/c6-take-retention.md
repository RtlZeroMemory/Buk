# C6 B2: Take retention summaries (BORROW-CLOSEOUT-002-C6-001, CO-R63)

**Invariant.** For each Take parameter of each function, its retention summary over-approximates every place the
body can leave the taken value (or a value holding it) when it returns: its result, or storage reached from one of
its argument positions (the Take position included), on every exit, failure included; a call is the owner's
disposition, or a hands-back carrier, only through argument positions the summary excludes. It complements the same
position's TakeFailureDispositions (where the owner is at a failure edge of this body), never competing with it.

**What it states.** `TakeRetention = { HandsBack: bool; RetainedIn: int list }` per (function, Take position).
`HandsBack`: the value may reach the result. `RetainedIn`: positions whose storage may receive it (a `change` place,
a container reached through it, a place behind write authority reachable from it). A call with no summary
(interface without an exact target, callable, scope call) keeps today's type-based fallback: hands back iff the
result can hold storage, retains in every write-capable argument.
**Who computes it (one owner).** A new binder pass `Binding/TakeRetention.fs` (CO-R4), run by FunctionSummaries
before the disposition walk, over every bound function with a non-Copy Take parameter: a flow-insensitive may-flow,
a least fixpoint over the call graph (recursion converges soundly). Locals initialized or assigned from a value
mentioning the owner are tainted; a returned tainted value sets `HandsBack`; a tainted value stored into a place
rooted at parameter k, or through write authority derived from k, adds k; a tainted `take` argument to g at j
follows g's summary (`HandsBack` taints the call value; each m in g's `RetainedIn` adds argument m's root: a
parameter adds its position, a local is tainted, anything else is top). Top (`HandsBack`, every write-capable
position): a tainted value captured by a closure, passed by `change`, stored through a view of unknown root, sent
to a task, or used by an unsafe or FFI operation. Imported functions' summaries come from their `.bki`.
**Readers (binder, HIR, MIR identical).** One predicate keyed by (callee, owner position) replaces the
`retainsLocally`/`writeCapable` gates and the type-based `handsBack` in FunctionSummaries, HirCallContracts and
MirCallContracts. With W = write-capable arguments at `RetainedIn` positions:
- not `HandsBack`, W empty or only parameter-reached: the callee's direct disposition (Committed/Discharged);
- `HandsBack`, W empty: a carrier (CLOSEOUT-C6-CARRIER1);
- `HandsBack`, W non-empty (parameter-reached included): SEM174, the holder is not one place (mixed twin);
- not `HandsBack`, a caller-local argument in W: SEM174 (B3, Keep3).
An argument is classified by its referent root: a caller-local token or view whose referent is parameter-reached
storage counts as parameter-reached; an unknown referent root counts as caller-local (SEM174, fail closed).
HIR and MIR read the summary carried on the program (HirModel/MirFacts, beside TakeFailureDispositions); HIR049
keeps re-deriving dispositions with it. MIR re-derives every local summary from MIR bodies (MirCallContracts) and
checks coverage: MIR057 "invalid take retention" only when MIR's may-flow is not covered by the binder's summary (a
more conservative binder summary is fine). One verifier, not a third producer (CO-R64).
**`.bki`.** Projected beside `TakeFailureDispositions` (ProjectionEncoding/Declarations, ImportedDeclarations,
SourceFreeDependencies, SemanticIdentity) in CO-INT's one format step (CO-R17). The importer refuses a malformed
summary (position out of range; a `RetainedIn` position that cannot receive storage: not `change` non-Copy and no
write authority, the Take position only with its own write authority; a missing summary). A capsule's summary is
re-derived by the one capsule cross-check (BKI253, MirSummaryScheduler). Named limit: a well-formed summary on a
source-free non-capsule function is trusted as the producer's claim, like BackedBy facts.
**Re-admitted, with true facts.** bb1-u2, bb1-u3, hand-back-param-change, handed-back-owner (RetainedIn = []):
carrier, `Discharged(Close)`. bb1-u7, bb1-u8, hand-back-param-change-store (`Keep` stores the owner in `stash`,
returns a fresh Holder: HandsBack = false, RetainedIn = [0], parameter-reached): `Committed(Keep)`, replacing the
base's false `Discharged(Close)`. ChangeLocalConsume (`Count` retains nothing): `Committed(Count)`.
ThunkIntoResultCallee (`Run` returns fresh storage): the thunk's invocation dependency (`Committed(Eat)`).
**Twins (rejected, or facts checked).** b11: `Committed(Keep)`, a facts test (no `Discharged(Close)`), owner
reclaimed exactly once through stash's owner (native, oracle); its caller-local-stash variant is SEM174. Mixed callee (`if c { stash = take l; return fresh; } return Holder { L: take l
};`): SEM174 beside a parameter-reached and a caller-local argument. Owner-itself route (d01: the Take value holds
a MutView, `Keep` stores its list through it): RetainedIn = [own], `Committed(Keep)` if not handed back, SEM174 if
also handed back. Recursion through a retaining callee; a closure or task capture of the owner (top); a forged
`.bki` summary refused at import; a forged local summary refused by MIR. Re-admitted cases run native and oracle.
**Item 2.** ClosureInvoke: REPAIR (answering rev-c6-1 P3): `let g = [take l] || ...;` is a named carrier, and `g()`
of a Take callable is a consuming site whose disposition the existing Invocations path (`invokedBy`) resolves.
Keep3: a correct rejection under BB1 (CO-R64, closed): it retains the owner in caller-local `arr`, a holder the
compiler reclaims at the failure edge, and BB1's "compiler reclaim is no disposition" rejects that. Generic `use` of a policy-discharged List (SEM165): stays NEW
(instantiation-dependent cleanup registration), unrelated to B2. Item 3 builds on MIR's site classification after B2.
**Rulings.** CO-R64: (a) MIR checks coverage; (b) u7/u8 `Committed(Keep)` with referent-root classification;
(c) b11 admitted. Pins first (CO-R5); decision row CLOSEOUT-C6-RETENTION1; ownership.md hand-back section.
