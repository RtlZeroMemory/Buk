# C6 B2: Take retention summaries (BORROW-CLOSEOUT-002-C6-001, CO-R63)

**Invariant.** For each Take parameter of each function, its retention summary over-approximates every place the body
can leave the taken value (or a value holding it) when it returns: its result, or storage reached from one of its
argument positions (the Take position included), on every exit, failure included; a call is the owner's disposition, or
a hands-back carrier, only through argument positions the summary excludes. It complements the same position's
TakeFailureDispositions (where the owner is at a failure edge of this body), never competing with it.
**What it states.** `TakeRetention = { HandsBack: bool; RetainedIn: int list }` per (function, Take position).
`HandsBack`: the value may reach the result. `RetainedIn`: positions whose storage may receive it (a `change` place, or
storage behind write authority reached from it). A call with no summary (inexact interface, callable, scope call) keeps
the type-based fallback: hands back iff the result can hold storage, retains in each write-capable argument.
**Who computes it (one owner).** `Binding/TakeRetention.fs`, run before the disposition walk over every non-Copy Take
parameter: a flow-insensitive may-flow, a least fixpoint over the call graph . Locals initialized or assigned from a
value mentioning the owner are tainted; a returned tainted value sets `HandsBack`; a tainted value stored into a place
rooted at parameter k, or through write authority derived from k, adds k; a tainted `take` argument to g at j follows
g's summary (`HandsBack` taints the call value; each m in g's `RetainedIn` adds argument m's root: a parameter adds its
position, a local is tainted, anything else is top). A whole new value of a write-capable parameter adds its position; a
primitive store (view or span `Set`) roots at its write-authority operand. Top (`HandsBack`, every write-capable
position): a tainted value captured by a closure, passed by `change`, stored through a view of unknown root, sent to a
task, or used by an unsafe or FFI operation. A Copy value or place holds no owner, so a Copy place passed by `change` is
no top, and top hands back only where the result or the failure payload is not Copy (CO-R105; Std's
`FinishFileFailure`). A lent or `change` argument does not move the owner; a stored value is not its own destination;
compiler and concurrency primitives publish no summary (callers keep the fallback; CO-R118).
**Readers (binder, HIR, MIR identical).** One predicate keyed by (callee, owner position) replaces the type-based gates.
With W = write-capable arguments at `RetainedIn` positions:
- not `HandsBack`, W empty or only parameter-reached: the callee's direct disposition (Committed/Discharged);
- `HandsBack`, W empty: a carrier (CLOSEOUT-C6-CARRIER1);
- `HandsBack`, W non-empty (parameter-reached included): SEM174, the holder is not one place (mixed twin);
- not `HandsBack`, a caller-local argument in W: SEM174 (B3, Keep3). Parameter-reached is read by the argument's
  referent root (CO-R125, closing CO-R64(b)'s precision row). **Provenance invariant: a write-capable argument is
  parameter-reached exactly when, on every path, all storage its write authority may write is storage of a parameter
  of the current function, where provenance is inherited only through derivations that preserve the referent and is
  lost at every other source.** The three readers compute it as a least fixpoint over immutable local definitions
  (`viewProvenanced`/`parameterViewLocals` in FunctionSummaries and HirCallContracts; whole definitions and
  checked-binary success values in MirCallContracts), with one operator table per IR
  (`BoundOperation`/`HirOperation`/`MirOperation` `unaryDerivesFromOperand`/`binaryDerivesFromReceiver`: the loan
  rows, without raw reconstructions or pointer escapes). An element read is not a derivation: write authority carried
  by a token element reaches that token's own referent, not the receiver's storage, so a token read out of a parameter
  span (or fixed array or list) stays caller-local (fail closed; precision row
  `residual/element-read-view-provenance`, NEW). A `var` or assigned local, a call result and an ambiguous
  join lose provenance (fail closed); a `change` argument keeps the place reading (its root local), since the callee
  may rewrite the place itself.
**Verifier.** HIR and MIR read the summary carried on the program (HirModel/MirFacts, beside TakeFailureDispositions);
HIR049 keeps re-deriving dispositions with it. MIR re-derives every local summary from MIR bodies (MirCallContracts) and
checks coverage: MIR057 "invalid take retention" only when MIR's may-flow is not covered by the binder's summary (a more
conservative binder summary is fine); a required row that is missing altogether is refused the same way (BKI253 on a
capsule template), since every non-Copy Take position of a non-primitive function publishes exactly one row. One
verifier, not a third producer (CO-R64).
**`.bki`.** Projected beside `TakeFailureDispositions` in the sprint's one format step (projection-22, CO-R98); a bundle
without the field is refused. Exactly one encoding per row is accepted: the decoder refuses a non-canonical retention
spelling as BKI154 (positions not increasing or repeated, a hands-back flag other than `0`/`1`, a number that is not its
canonical decimal spelling, e.g. a leading zero; a declaration row truncated before the field is an invalid declaration,
BKI113), so every accepted byte string is what the encoder emits for its value. At import, IndexVerify refuses a row set that is not exactly one row per non-Copy Take
position (none on a compiler or concurrency primitive) and any retaining position outside the parameter range; FFI
declarations carry their function's rows like the ordinary path, empty exactly when there is no such position. A
retaining position that cannot receive storage is not refused: the over-claim only adds receiver checks at call sites.
A capsule's summary is re-derived by MirTakeRetention (where type facts exist; C10b's relation-only CapsuleFactArm list
runs before them) and reported as BKI253 (CO-R119). Named limit: a well-formed summary of a source-free non-capsule
function is trusted, like BackedBy facts. End to end in tests: a re-signed capsule whose row is weakened or dropped is
BKI253 while its twin runs, and a bundle with a missing, extra, out-of-range or truncated row is refused at admission
(TakeRetentionImportTrustTests in tests/Buk.Tests/TrustBoundaryTests.fs; the decode cells are in TakeRetentionTests).
**Verification verdicts (WIP follow-ups).** A failure payload is not a hand-back: an imported fallible callee
that returns the owner only in its payload (Std `StringMap.Add`) made the binder (type fallback) and HIR (summary)
disagree (HIR049 on the retained-parameter twins). The producers set HandsBack only for the result and taint a
call's value through a payload its failure type can hold (`FailureHolds`); the walk reads payload flow through the
callee's disposition dependency. The binder's retention map carries the imported summaries, as its mirrors always
did, and MIR's derivation does not taint a view replace's result through its stored operand (29 false MIR057 on
token-replace corpus shapes). CO-R76 rides the same three derivations: a disposition is published only when a
failure edge follows it on its path (binder/HIR pending sets confirmed at edges; MIR keeps blocks that can reach a
`MirFail`); a body with no failure edge publishes where the owner ends.
**Re-admitted, with true facts (native, oracle).** bb1-u2, bb1-u3, hand-back-param-change, handed-back-owner (RetainedIn
= []): carrier, `Discharged(Close)`. bb1-u7, bb1-u8, hand-back-param-change-store (`Keep` stores the owner in `stash`,
returns a fresh Holder: HandsBack = false, RetainedIn = [0], parameter-reached): `Committed(Keep)`, replacing the base's
false `Discharged(Close)`. ChangeLocalConsume (`Count` retains nothing): `Committed(Count)`. ThunkIntoResultCallee
(`Run` returns fresh storage): the thunk's invocation, `Committed(Run)`. bb1-u1, bb1-u6 and hand-back-local-change
(RetainedIn = [] beside a caller-local argument): carrier, `Discharged(Close)` (CO-R106).
**Twins (rejected, or facts checked).** b11: `Committed(Keep)`, a facts test (no `Discharged(Close)`), owner reclaimed
exactly once through stash's owner (native, oracle); its caller-local-stash variant is SEM174. Mixed callee (`if c {
stash = take l; return fresh; } return Holder { L: take l };`): SEM174 beside a parameter-reached and a caller-local
argument. Owner-itself route (d01: the Take value holds a MutView, `Keep` stores its list through it): RetainedIn =
[own], `Committed(Keep)` if not handed back, else SEM174. Storing twins of u1/u6 (SEM174): u1-store, u1-store-closure
(top), u6-store, u6-store-helper (through the call graph). Recursion through a retaining callee, a closure or task
capture of the owner (top), a forged `.bki` summary refused at import, a forged local summary refused by MIR (MIR057).
**Item 2.** ClosureInvoke: REPAIR : `let g = [take l] || ...;` is a named carrier, and `g()` of a Take callable is a
consuming site whose disposition `invokedBy` resolves. Keep3: a correct rejection under BB1 (CO-R64): it retains the
owner in caller-local `arr`, which only the compiler reclaims. Generic `use` of a policy-discharged List (SEM165): item
2b after B2, with its own REPAIR-versus-NEW paragraph (CO-R64).
**Rulings.** CO-R64, CO-R105/106, CO-R118/119, CO-R125; decision row CLOSEOUT-C6-RETENTION1; ownership.md hand-back
section.
