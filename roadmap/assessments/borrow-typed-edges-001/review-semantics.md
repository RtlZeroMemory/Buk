# BORROW-TYPED-EDGES-001 semantic review

Final semantic/source disposition: CLEAR. All thirteen new acceptances and the proper SEM095 rejection are justified below. Read-only review; no compiler/build/test command was executed and no candidate file was edited.

## Specification alignment

Read the owner prompt/shared contract, AGENTS/CONTEXT, slice and fix-round rules, canonical callables/types/control-patterns/failure/async contracts and EL1/RE3/BF-G3/BF-G1C2 decisions. Callable satisfaction now has one owner in SemanticModel.CallableContract: modes/types, invocation, scope/escaping, failure/result, unsafe obligation, named ceilings, EffectFacts.within, execution/runtime entry, completed relations and access facts remain checked. argumentAdmits retains bidirectional Change-slot admission with the established scope exception. HIR/MIR independently apply it to local, field and MutView payload places. A one-shot producer is not made repeatable.

The four original callable acceptances are supported contract refinements: unmarked callable values can enter compatible scoped consumers, including selected local/call results, bounded-interface results and both catch outcomes. ClosureBinding.refineValue normalizes composite handoff values without changing declared callee signatures. HIR/MIR admit only the complete predicate; LLVM rebuilding receives semantic callable type identities.

Never matches use authenticated result type rather than function names or private bodies. Producing arms retain exact result checks; non-producing arms retain Never and lower to evaluation plus unreachable, creating no result store. Both arm orders and the borrowed MutableSpan neighbor agree with language/types.md and preserve #49 loan behavior.

Scope callbacks bind with the Scope application's concrete error context and infer only actual child failures. Existing HIR Scope admission still requires authenticated primitive/signature, exact thunk capture/result/failure metadata, Direct execution, mutable scope and Send outcomes. None is permitted for infallible work; a real failure remains the concrete Scope error. The ordinary Local struct requires no new generic Send semantics.

MapError retains Std's BF-G3 MustDrop permission and explicit item transfer. Never specialization removes the impossible failure edge and then entry-unreachable conversion chain. Reachable invoke success/failure type/provenance and dominance checks remain intact; MIR034 is not skipped or weakened.

## Strategic maintainability

Repairs stay with existing binding/refinement, semantic termination and materialization owners. The former binder/HIR/MIR callable predicate copies are replaced by the complete shared predicate. No Std rewrite, primitive, alternate conversion framework, layout-only admission or excluded design is introduced. The entry reachability walk uses existing MirTerminator.blockSuccessors and applies only after impossible failure-edge normalization.

## Test adequacy

Inspected strengthened fixtures and NativeCallableTests/MirVerifierTests additions. Callback result and native producer/invocation counters distinguish both selections and real recovery; MapError counters distinguish three owned items, exactly-one close, zero impossible conversions, one real conversion with payload 22, and empty completion. Scope tests distinguish Started/body/Completed from fallback values and exercise real Local failure 23 and exact child cleanup. Malformed callable result/field effect ceilings and bounded-interface retypes reject independently in HIR/MIR; field and MutView Change write-back include valid seeds and narrowed-writer mutations. Corpus retains typed-Never arm orders, direct trap, producing mismatch and borrowed-result neighbor. Actual artifact-only publication extends the established source-deleted helper with generic selection and missing-bound rejection.

Retained focused tests pass 156/156, review batch 229/229, and stricter Scope oracle 2/2. Final combined batch originally passed 5,899/5,900 with zero skipped: the sole failure was the stale SEM064 expectation in fail/match-join/never-call-arm-anchors-nothing.buk. A header-only correction retains the independent SEM130 catch rejection; its focused replacement passes 1/1. No production code changed after review. These are inspected writer-supplied execution records, not my own runs. Truth, format, locks (10 current), scalars and diff gates pass. Architecture passes under the supported semantic-generics-interfaces profile, including 46 self-test rejection cases; the earlier foundation profile-step invocation was unsupported and supplies no clearance.

## Blockers and optional suggestions

Confirmed blockers: none. Optional suggestions: none.

## Standards acknowledged

Applied development/fsharp-code-standards.md SHA256 8A359AA0729AD6FE008BE99343C5E3DCBCFCE82F7286A3BC9271EFF073CA722A to changed F# producer/consumer ownership, documentation and test assertions.
Applied development/buk-code-standards.md SHA256 2749EA2ECD4177902F1BC3CA181CBB3628EE6260DA23A1C8DEE7354F1DF8F205 to fixtures, explicit authority and failure/resource semantics.
Applied development/buk-stdlib-code-standards.md SHA256 C9830AEDE3BC56750C8E1D2B73B373439A10C67981360050170F1FA765FCDA30 and .agents/skills/buk-stdlib/SKILL.md to the inspected MapError contract. Production Std is unchanged; D5 introduces no new production numeric-policy surface. Ponytail skill applied to one-owner/minimal repair review.

## Final exact acceptance comparison

Independently compared every complete case record in baseline-combined/snapshot.json and candidate-snapshot/snapshot.json. Both contain 3,087 cases; exactly 14 records differ and 3,073 are fully identical. Base compiler 673f4aa88a560ec458defd812fc3f74dda81af2df4d971d2e297a768bfd78e10; candidate compiler 7f57106bf2d66de505750e43f8d08f97511d3942364746fe039b5afaf037e507. No lost acceptance, extra ID or unrelated diagnostic/failure record changed.

All thirteen newly accepted programs execute 42 and are justified individually:
- g1c2/match-arm-local-coerced: callables.md admits the compatible scoped handoff; refineValue carries that handoff through both local-producing match arms.
- g1c2/match-arm-call-coerced: the same scoped refinement applies to produced callable values while each producer retains its declared signature.
- g1c2/iface-bounded-result-coerced: the bounded Maker result satisfies the complete callable contract, admitted independently by HIR/MIR rather than signature mutation.
- g1c2/catch-result-coerced: success and recovery callables share an admitted scoped consumer contract and coherent catch join storage.
- g1c2/runtime-scope-struct-failure: infallible child work has no live failure payload despite Scope[Local]; authenticated thunk and declared Scope outcome remain distinct and correct.
- g3c/maperror-handles: BF-G3 explicitly permits cleanup-carrying items; specialization removes the impossible Never failure conversion, retaining all owned item transfers.
- typed-edges/borrowed-never: types.md permits Never to join the surviving MutableSpan result without changing its borrowed authority/backing; writes remain loan tracked.
- typed-edges/never-first: a first arm with authenticated Never call produces no join value; the ordinary integer arm determines the live result.
- typed-edges/never-last: the same semantic Never rule applies independently of source order.
- typed-edges/catch-branches: both real producer success and recovery return callable values satisfying the scoped consumer; observed results 11 and 31 verify both paths.
- typed-edges/published-selection: the Maker bound and callable refinement survive public projection/generic instantiation; observed selected callbacks remain 11 and 31.
- typed-edges/select-local: compatible local callables selected in either branch normalize into the scoped consumer, with both observed results checked.
- typed-edges/select-produced: compatible returned callables selected in either branch preserve producer contracts and both observed results.

The fourteenth change, typed-edges/published-missing-bound, is internal while compiling the library -> SEM095 at the consumer Select(7,true): the repaired valid library now reaches the ordinary required Maker constraint rejection. This is proper rejection, not a lost valid acceptance.

## Supplementary exact native inputs

Read counter-comparison.json and each of its nine isolated candidate snapshots: all nine contain one accepted exit-42 case under the same candidate compiler 7f57106bf2d66de505750e43f8d08f97511d3942364746fe039b5afaf037e507. Eight are new acceptances, justified individually below.

- typed-callable-bounded: the Maker-bounded returned callable satisfies the existing scoped consumer contract; native producer/invocation counters establish both distinct callbacks execute once.
- typed-callable-catch: successful production and real error recovery both yield admitted callable values with coherent catch storage; error validation, callback results and counters distinguish the branches.
- typed-callable-local: scoped refinement of selected callable locals is permitted by callables.md; distinct results and invocation counters preserve exactly the selected execution.
- typed-callable-produced: scoped refinement of selected returned callables preserves producer signatures; native production and invocation counters exclude unselected work.
- typed-maperror-False-False: BF-G3 permits the three MustDrop items; Never means conversion is impossible, and exact creation/close counts plus zero conversion establish ownership preservation.
- typed-maperror-False-True: the same Never failure rule applies to an empty iterator; zero item creation/close and conversion counts establish no phantom payload or side effect.
- typed-scope-False: Scope[Local] supplies binding context while infallible work stores no failure payload; the stricter oracle accepts only Started/Completed, verifies result 42 and exact body/cleanup events.
- typed-scope-True: Work's actual Local failure belongs to the child Scope[Local], not Serve's ambient i32 failure; typed Join must deliver Failed(Local{Code:23}), with body and cleanup once. Base SEM137 and consequent SEM231 arose from the incorrect ambient work contract and do not represent a required direct From between independent parent/child failure domains.

The ninth input, typed-maperror-True-False, remains accepted exit42 on both base and candidate: one item is created/closed, one real failure conversion executes, and converted payload22 survives. It is the unchanged live-edge control, not a newly accepted program.
