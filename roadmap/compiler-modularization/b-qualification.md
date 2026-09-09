# Batch B integration evidence

This records R04-R07 implementation and focused evidence for compiler maintainers.
It is not independent review, terminal validation or publication clearance.
Batch A published as `a907fb78c3b71cf4ee3ee3fc7362f715e3b20109`; B builds on that
tree. C remains private staging. The three-batch policy and eight assemblies stay
unchanged.

## Implemented boundaries

- MIR facts, authority, relation inference, materialization, borrow analysis,
  value/flow/cleanup/contracts verification and lowering have their prescribed
  owners. Raw transforms compile before `MirAdmission.fsi/.fs`; only admission
  constructs `MirBody` and `VerifiedCodegenReady`. `Pipeline` preserves public
  transitions and renders admitted values. The old `MirCore` implementation is
  deleted. Initial generic MIR still witnesses trusted HIR lowering; full generic
  verification occurs at instantiation. Authority checks surround raw transitions.
- Projection's codec, canonical identities, type index, source preparation,
  declarations, generic body/closure, pure verification, bundle admission and
  rehydration are separate owners. The old four root files are deleted. Bundle
  admission alone constructs authenticated capsule and selected-definition handles.
  Raw inspection facts cannot authorize a replacement body. Rehydration takes the
  selected handle and recipient-owned ID allocators. Lazy archive loading and
  source-demand work counters retain their existing lifetime.
- Imported type/catalog, declaration and generic HIR interpretation now live in
  Semantics. Host request/package/native/numeric operations retain their public
  Service facade and ordinary pipeline. Imported contexts are threaded through
  the semantic owner; the host retains genuine capsule handles across collision
  checks. Linker and numeric-report hashing retain stream-based IO.

## Integration repairs

The saved drafts were integrated against actual source hashes, with displaced
source preserved in ignored staging. Batch A's generated-result retirement guard
was preserved in `MirLowering`; receiver binding was not changed.

Compiler feedback required explicit semantic record types in imported adapters,
existing borrow-fact aliases, a retirement-fact argument, and qualified references
to existing owners. No alternate binder, solver, verifier or source-free path was
introduced.

Making `GenericHirDto` private changed its generated accessor visibility. The
first projection run exposed omitted JSON fields as `BKI153` empty node kinds.
Explicit `JsonInclude` attributes preserve the existing wire properties while
keeping the DTO private. Existing authenticated/native consumers cover the repair.

## Executed focused evidence

- Full solution Release build passed without warnings or errors.
- The initial query/numeric/inventory selection passed 128 cases and failed the
  new projection compile-probe positive control. That selection used two filename
  class names incorrectly and does not establish MIR/projection category coverage.
- Corrected MIR/projection/inventory selection initially passed 305 and failed 54:
  53 shared the private DTO decode defect; one exposed the compile-probe source
  closure/type inference issue. Those failed reports remain preserved.
- After repair, nine admission/selection/closure cases passed. All six
  HIR/MIR/projection downstream and same-compilation probes run positive controls
  before checking individual hidden constructors. Projection's same-compilation
  control compiles its actual contract/codec/verification dependency closure.
- The corrected union `Category=MIR|Category=Projection|FullyQualifiedName~CompilerPrimitiveInventoryTests`
  then passed 359 cases, zero skips, in 1 minute 19 seconds. TRX directory:
  `.buk/test-results/49c5c8ec698a4a81a745f623a946b76f/`.
  This includes existing source-free/native cases and new selected-definition
  tests for wrong keys, unrelated authenticated capsules, copied raw body facts
  and distinct recipient function/local identities. The new fixture has no
  cleanup ordinal and does not claim cleanup-remapping coverage.
- Repository truth, harness-state fixtures and architecture checks passed during
  integration. An accidentally selected S1 route was stopped before its full-suite
  step; it is not a completed S1 or S3 result.

Whole-Batch-B independent reports, terminal semantic-core S3 and harness
publication are still required. These results do not qualify C or promote a
deferred language/Std capability.

## Independent-review repairs

The first three independent reports found no confirmed projection/import or host
behavior regression. MIR review required explicit controlled-exit state and
owner-specific rationales; host review required local lifetime/identity and
failure-classification explanations. Those findings are repaired in the candidate.
The flow simulator now receives exit-validation mode explicitly, and its separate
controlled-exit operation receives the post-instruction state and block. The
propagation, reachable-terminal and unreachable-shape passes keep their original
mode and error ordering; Trap retains its cleanup bypass.

Seventeen existing return/failure/Panic/Trap/reclamation checks passed with zero
skips after a clean Release build. TRX directory:
`.buk/test-results/6206de34e95440e0a58660d7cc6e9c43/`.
Targeted rereview and terminal publication qualification remain required.


## Published Batch B outcome

The dated implementation notes above were followed by three clear independent
rereviews and one matching semantic-core terminal S3. Batch B published
`e7132311cbb70f14993937644cd9f361a41e02ed`: 2065 full-suite, 161 HIR, 227 MIR and
30 LLVM cases passed with zero skips; native exit 42. The receipt binds base
`a907fb78c3b71cf4ee3ee3fc7362f715e3b20109` and content digest
`c0cc5bb8793b5ca3398f77eaba5f73cd427671d98e2a5f90214cd9a4c898f83d`.
[Batch C](c-qualification.md) is the final integration and qualification batch.
