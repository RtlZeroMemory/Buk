# C6 B1: disposition carriers for fallible Take owners

BORROW-CLOSEOUT-002 member C6, item B1 (census `false-rejection/BB1/fallible-take-sound-false-rejections`, rev-gates-3
probe `bb1-u4-generic-keep`; coordinator ruling CO-R11). Decided by the coordinator under the owner's delegation;
decision-log row CLOSEOUT-C6-CARRIER1.

## Problem

ownership.md requires one verified disposition of a fallible Take owner on every failure edge. The owner-flow walk
(FunctionSummaries.analyzeTake, mirrored by HirCallContracts for HIR049 and MirCallContracts for MIR057) recognised
only sites that take the owner itself: a consuming call argument, a payload, `use` of the bare owner, a discard.
Any value holding the owner (an aggregate, a hands-back call result, a named local) made the path incomplete, so
ten sound shapes were SEM174, among them `EatH(Wrap(take l))`, `fail R { H: Wrap(take l) }`,
`use h = Keep(take Holder.Create(take l))` and `let h = Holder { L: take l }; EatH(take h); return try F();`.

## Invariant

On every failure edge the owner's disposition is the disposition of the one place holding it at that edge: the
owner, or the value or immutable local it was moved into. A carrier is consumed by a recognised site exactly as the
owner would be; a carrier still live at a failure edge publishes nothing (the compiler's reclaim of a local is no
disposition, BB1).

## Rule

- Carrier values: an infallible callee with a direct disposition that may hand the owner back (its result can hold
  storage), beside no write-capable argument at all, parameter-reached included (CLOSEOUT-C6-HANDBACK1: the callee
  may divert the owner into it and hand back a fresh value); an aggregate literal holding
  the owner or a carrier as a field with no failure point among its fields. Chains nest.
- Sites: a carrier passed by `take` to a call is the owner at that position (consuming callee: Committed; a
  hands-back one in a payload: Returned); a carrier in a propagated failure payload is Returned; `use` of a carrier
  is Discharged by the registered cleanup; a return keeps it alive past the caller's failure edges.
- Named carriers: an immutable `let` initialized from the owner or a carrier value, with no failure point in the
  initializer. Branch, match-arm and loop joins keep a carrier live unless every path consumed it. A failure edge
  (a propagated failure, a propagating call, `try`, an await) with a live carrier makes the path incomplete. A
  `let` carrier cannot be changed, overwritten, retired in a loop or built across an exit (SEM122, SEM202, SEM123,
  SEM173), so it holds the owner until consumed.
- A store of the owner into a place reached through a parameter is a surviving site, as a parameter-reached
  insertion already was.

## Why this rule

- **Who enforces it (C6 review F4, CO-R50).** The binder's path walk and its HIR port (SEM174, HIR049) are the
  enforcers of carrier disposition at failure edges: a carrier live at a failure edge publishes nothing. MIR's flow
  check (MirFlowVerification, MIR057 "owner escapes failure") rejects the Take owner itself available at a failure
  exit, but at SemanticGeneric it does not re-derive carriers, and its disposition derivation is a flow-insensitive
  fold. MIR re-derivation of hands-back carriers at failure exits is carried NEW (C6 matrix row F4). The carrier
  rule only names which published disposition a sound program has. Every admitted shape runs 42 natively and under
  the poison-quarantine oracle on its success and failure paths.
- **One rule, three readers.** The binder, HIR and MIR read the same carriers. MIR also follows the lowered forms:
  a hands-back callee that may panic is an invoke terminator whose success value carries the owner, and compiler
  temporaries initialized from a carrier are carriers (MirCallContracts.carrierLocals).
- **True facts.** A carrier consumed by `EatH` publishes Committed(EatH): the owner is inside the consumed value.
  Facts that need more than the call site (a callee that never keeps a `change` argument, a thunk whose result is
  fresh storage, a capture environment invoked) are not guessed: ChangeLocalConsume, ThunkIntoResultCallee and
  ClosureInvoke stay SEM174 and carry NEW verdicts (TakeConsumption summary; capture-environment disposition).

## Evidence

`tests/corpus/run/fallible-take-routes/{hands-back-carrier, aggregate-use-and-parameter-store, named-carrier,
bb1-u4..}` (42 native and oracle), twins `tests/corpus/fail/fallible-take-routes/{hands-back-carrier-twins,
named-carrier-twins, bb1-u1, bb1-u2, bb1-u3, bb1-u5, bb1-u6, bb1-u7, bb1-u8, b11-carrier-divert-into-change-param}`
(SEM174; u2/u3/u7/u8 and b11 by HANDBACK1), `fail/control/fallible-take-use-{handed-back-owner,
hand-back-param-change,hand-back-param-change-store}` (SEM174, CO-R50), the thinned pin
`fail/control/fallible-take-sound-false-rejections`; C6 matrix rows B1, F3 and F4.
