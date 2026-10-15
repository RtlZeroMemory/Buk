# MIR5 shared identity catalog source checkpoint

This R39/R41/R48/R54 checkpoint supplies the shared source seam. It is not
implemented retained MIR reuse, phase read-slice proof, whole-member READY or
publication clearance. Original R23/R46 controlling hash failures remain.

The new HirIdentityCatalog uses the one SemanticTypeCatalog key walker, with
explicit expected owner refusals and unchanged ordinary BND001/budget/cycle
exceptions. identitySnapshot rejects active body recording and uses the existing
LayerScope.Speculate to discard key memo offers. Frozen indexes contain no
semantic context or mutable interner; workers never Offer or mutate Query.
Every demanded Type/Field/Case/Function/Body/Local/Cleanup/Interface/Conformance
reference resolves or refuses. Member references retain the stable declared
type owner and actual root/case/member slots. Conflicting reverse claims refuse.
HIR conformances without transported admitted origins explicitly refuse.

BodyScope uses explicit function/body ownership and declared local/cleanup
slots with typed definition roles. Optional observations run in the SAME bound
and HIR walkers; references/assignments do not declare, definition mappings
execute once, and ordinary mapping calls are unchanged. MIR's phase adapter
still needs its existing declared tables; no MIR schema or materialization
moved down into Semantics.

BodyReuse.coordinates owns the existing guarded source/generated/application
coordinate construction, removed from HirLowering and delegated there. No
coordinate algorithm was duplicated. Catalog preparation clones each shared
coordinate table once, validates canonical descriptors, and each product keeps
both encoded endpoints of every actual range. Recommit resolves ALL captured
references/ranges before the supplied phase walker runs; every endpoint is
decoded and round-tripped in the explicit current scope.

Capture ranks only the product's observed stable references. Opaque observed
references retain their complete meaning. referenceFingerprint uses the existing
StructuralFingerprint owner and marker buk.hir.references.v1 over stable owners,
member slots, body-scoped declaration roles and endpoint pairs. Consuming phases
must bind it with normalized raw values, complete actual read slices and output
facts, then run their existing current/work/admission owners. Rank-only hashing
is invalid. Actual MIR value sharing and total phase read slices remain open.

Executed evidence (all exact TRXs are in this worktree):

- 3f74f370025e4139a567b99b87c1ebfc:14/14 initial catalog facts.
- 59f03709205e48d297aadd037bb9de82:17/17 expanded catalog facts.
- c4307774c1b24c998bc65d4ad8acd07b:544 executed,543 passed,one exact
  semanticDecisionAdmissions census failure,zero skips. All catalog17/HIRwalk7,
  BindingHir71, Query92, bodyReplay13/bodyReuse23, MIR key6/typed5/local7/family20/
  work5, NativeOutput24/interface4, Callable7, Numeric143, FactProducer28 and
  architecture neighbors passed. The builtin observation admission was added
  with its exact source/rationale; no gate changed. Failure remains preserved.
- 0675bf09f4a248bbbc2fa3eca5e29aed:69/69,zero skips:catalog19,HirWalk7,
  inventory18,actual FunctionKeyParity20,MIRtyped5. The earlier nonexistent
  StdKeyParity filter established no evidence and is explicitly corrected.

Tests establish synthetic complete domain roundtrips and shifted-equal identity;
independent fresh complete BoundFunction/HirBody equality; ordinary HIR admission;
actual generic/closure/defer/pattern/failure/catch bodies; all16 definition roles
and Use/Defer roles; missing/ambiguous/undeclared/changed-role/missing-source
refusals; source backing isolation; ordinary invariant propagation; discarded
memo offers; 20,000-level mixed HIR capture/recommit;32 concurrent immutable
readers; type/callee/member-slot/source collisions with equal normalized ranks.
Compilation alone supplies no runtime, cleanup or MIR reuse claim. Fresh private grants and strict Production numeric policy also pass after the
current rebuild:39sources/zero violations/compliant, mirWork5344379 and distinct
1019595 exact (report mir5-g6-production-numeric.json,
SHA2568a5cd5456e99d40384af1142dc63005e539f4e957989eaa92bda7679759a57f2).
Physical MIR sharing, actual MIR retained reads/current/work/capacity/cutoff and
all remaining packet evidence remain open.

Failed format/build attempts (parse/type-inference/coordinate record annotation/
namespace role collision) remain in mir5-g6-format-01,build-01/02 and
catalog-focus-01/02 logs. They executed no qualifying tests. All roles now
require qualification, and every final compiler/test build has0warnings/errors.

Exact shared source regions for coordinator review/copy authorization:

- src/Buk.Semantics/Hir/HirIdentityCatalog.fs: entire new owner.
- src/Buk.Semantics/Types/SemanticTypeCatalog.fs: OwnerRefusal/private expected
  signal; registerForeignIdentity; the ONE stableTypeKeyWithParameters walker
  policy and wrappers/identitySnapshot, including existing conformance-call
  boolean forwarding. No other type interning/materialization region changed.
- src/Buk.Semantics/BoundRewrite.fs: IdentityDeclarations/typed roles and
  declaredLocal/declaredCleanup; the existing pattern/expression/arm/statement/
  parameter/function traversal observer threading and ordinary None wrappers.
- src/Buk.Semantics/Hir/HirIdentityRewrite.fs: the same body traversal's
  bodyWithDeclarations/definition observations and ordinary None wrapper.
- src/Buk.Semantics/Binding/BodyReuse.fs: coordinates from existing lowering.
- src/Buk.Semantics/Hir/HirLowering.fs: replace former coordinate construction
  with BodyReuse.coordinates delegation; no scheduling/admission change.
- Buk.Semantics.fsproj/compiler-architecture.json: single file registration;
  compiler-primitives.json: one exact existing builtin-key observation admission.
- tests: new HirIdentityCatalogTests plus one existing HIR walker role fact,
  compile registration and narrowing affinity. Decision/matrix/API/proof records.

No FunctionKeys algorithm, MirIdentityRename, Query, MIR family, materialization,
phase ladder, one-shot source guard, source golden or public semantics changed.

Final R56 check PASS: truth,format,verified Release reuse,architecture33
(TRX58568e3cc8a643feb50b198b91a95ed4),10locks,scalars,diff. Raw log
mir5-g6-final-check.log. Final compiler/test sources are unchanged by these
completed-result record edits; truth reruns before commit. No owned process
will remain at rotation. R56 assigns complete actual MIR products/read/current/
recommit/sharing/admission and then substitution/T5.3 to the successor.
