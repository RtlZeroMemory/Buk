# Shared stable-reference catalog API (S5-R39/R41)

S5-R41 approves this API; it is not implemented reuse or qualification. MIR5 owns
`Buk.Semantics/Hir/HirIdentityCatalog.fs` after HirIdentityRewrite; FRONT consumes
the same owner. Phase reads, work, scheduling and admission stay with their owners.

```fsharp
type Refusal = MissingOwner | AmbiguousOwner | UnsupportedOwner | InvalidSource
type Catalog = private { (* snapshot-owned typed forward/reverse indexes *) }
type BodyScope = private { (* explicit function/body and body-local slots *) }
type ObservedReferences = private { (* only the product's actual typed refs *) }
type FieldReference = private { Owner: StableKey; CaseSlot: int option; Slot: int }
type CaseReference = private { Owner: StableKey; Slot: int }
type SemanticInputs =
    { Types: SemanticTypeCatalog.Catalog
      Functions: Map<FunctionId, FunctionKey>
      Interfaces: Map<InterfaceId, StableKey>
      Conformances: Map<ConformanceId, StableKey>
      Members: SemanticTypeDefinition list
      Bodies: (FunctionId * BodyId) list
      Coordinates: Map<FunctionId, BodyReuse.Coordinates> }
val prepareBound: BuiltinTypes -> BoundModule -> Catalog
val prepareHir: BuiltinTypes -> HirProgram -> Catalog
val ofSemantic: SemanticInputs -> Catalog
val typeReference: Catalog -> TypeId -> Result<StableKey, Refusal>
val resolveType: Catalog -> StableKey -> Result<TypeId, Refusal>
val functionReference: Catalog -> FunctionId -> Result<FunctionKey, Refusal>
val resolveFunction: Catalog -> FunctionKey -> Result<FunctionId, Refusal>
val fieldReference: Catalog -> FieldId -> Result<FieldReference, Refusal>
val resolveField: Catalog -> FieldReference -> Result<FieldId, Refusal>
val caseReference: Catalog -> CaseId -> Result<CaseReference, Refusal>
val resolveCase: Catalog -> CaseReference -> Result<CaseId, Refusal>
val interfaceReference: Catalog -> InterfaceId -> Result<StableKey, Refusal>
val resolveInterface: Catalog -> StableKey -> Result<InterfaceId, Refusal>
val conformanceReference: Catalog -> ConformanceId -> Result<StableKey, Refusal>
val resolveConformance: Catalog -> StableKey -> Result<ConformanceId, Refusal>
val bodyReference: Catalog -> BodyId -> Result<FunctionKey, Refusal>
val resolveBody: Catalog -> FunctionKey -> Result<BodyId, Refusal>
```

MIR's adapter supplies its existing prepared semantic catalog and existing
MirTypeKeys/FunctionKeys owners to `ofSemantic`; no materialization or MIR type
dependency moves down into Semantics. Bound and HIR adapters register their
existing structural facts in a private catalog and retain canonical parameter
keys, rather than recreate key strings. Type refusal needs the existing
SemanticTypeCatalog walker to expose expected missing/unsupported outcomes;
arbitrary invariant exceptions must not be swallowed.

Per-product capture uses IdentityMapping through BoundRewrite,
HirIdentityRewrite and MirIdentityRename. It ranks only observed references,
then stores opaque typed references alongside normalized raw data. Body/local/
cleanup scopes derive from explicit function ownership and that same traversal;
unrelated snapshot additions cannot change their ranks. Recommit resolves every
captured domain into the current scope before Query.current permits replay.
BodyReuse alone encodes/decodes ranges; missing descriptors refuse.

HirConformance currently lacks its admitted DeclarationKey/declaring module.
PrepareHir must refuse a demanded conformance with no explicit owner until the
coordinator authorizes any missing metadata transport. Existing nested parameter
keys already come from Binding.registerParameters and DeclarationCompletion.
Member references bind declared owner and actual member slot with phase-owned
read validation; missing, conflicting and structurally ambiguous claims refuse.

The coordinator's proposed explicit disposable BUDGET tasks can adapt the
existing MIR owners without another phase route. A fresh private task captures
the typed result, ordered work, actual reads/diagnostics/counters and unpublished
catalog requests. Contract SCC inference already owns iterative fixed-point
passes; MirPhaseChain already owns own-SCC input versus completed-external
output and MIR089. Those roots normally complete from frozen wave rows rather
than recursively demand another phase. MirMaterialization already owns its
pending-application FIFO and reached-function queue: a suspended dependency
resumes that same worklist, and newly discovered requests merge canonically.
Interrupted prefixes publish nothing; complete dependencies keep their full
receipts, canonical resolution uses fresh factories, and Query alone commits
and decides capacity. This consumer trace is not a parallel implementation or
BUDGET clearance; final signatures and the reviewed merge remain prerequisites.

S5-R48 approves declaration-only optional observations in the SAME existing
HirIdentityRewrite.body and BoundRewrite function/body traversal, named
bodyWithDeclarations/functionWithDeclarations or an equivalent entry over their
single implementation. Existing ordinary entries have no observers or retention
preparation. Observe parameters, binding patterns, defining statements, explicit
implicit-result/failure/catch/match/try definitions and Use/Defer cleanup owners;
operands and assignments never declare. Stage a defining-ID mapping once;
undeclared/conflicting/ambiguous claims refuse. HirFacts.bodyLocals currently mixes
operands/assignments with definitions and must not supply these declared slots.
MIR uses its existing declared local/cleanup tables. No observer/walker source
was added in g5: S5-R47 rotates at the finished classification boundary.

Caller-side catalog preparation freezes all forward/reverse indexes before
workers. Use the existing LayerScope.Speculate owner around key preparation;
workers must never call a memo/Offer-producing semantic resolver. Refactor the
ONE SemanticTypeCatalog.stableTypeKey walker for typed expected owner refusal,
while ordinary entry points preserve original BND001/budget/cycle/invariants;
never catch arbitrary failures into cache misses. Preserve actual registered
parameter keys instead of guessing erased HirGenericParameter names. A demanded
HIR conformance without its admitted owner refuses until separately authorized
origin transport; no domain can silently vanish from a totality claim.

Per-product reference ranks are independent of unrelated snapshot additions.
Normalize actual range endpoint pairs only through BodyReuse, retain those typed
pairs in the product's complete intrinsic identity, and decode/round-trip every
endpoint in the current explicit scope before Query.current. Keying only the raw
ranked tree would discard the original reference/range meaning; complete observed
refs must remain bound. Source/environment/sharing coverage and opaque admission
still belong to each phase. S5-R40/R43 preserve single-use suspension descriptors,
parent-generation edges through child disposal, complete immutable receipt backing
and canonical fresh resolution; actual consumers wait for the reviewed BUDGET merge.
The g6 implementation adds R54 `referenceFingerprint: ObservedReferences -> ContentHash`
over the complete immutable typed reference projection, domain `buk.hir.references.v1`.
Declaration observations carry IdentityLocalDeclaration / IdentityCleanupDeclaration;
BodyScope local/cleanup inputs are explicit declared `(identity, role)` slots. Different
roles at the same ordinal cannot recommit one another. The normal Bound/HIR entries
still delegate to the single walker with None and keep identical mapping calls.
BodyReuse.coordinates owns the former guarded HirLowering source/generated/application
construction, used by both existing lowering and prepareBound. Catalog freezing privately
copies each shared coordinate table once and validates complete endpoint roundtrips.
Nineteen catalog facts plus the existing seven HIR-walker facts qualify typed domains,
complete actual bound/HIR shifted and generated/failure recommit, all declaration roles,
refusals, 20k depth, immutable readers and full reference-fingerprint collisions. The
owning run preserved543 passes and one exact inventory-admission failure, then the
corrected inventory/key/new-leaf requalification passed69/69. Final check passes (architecture33), as do fresh private strict Production numeric
5344379/distinct1019595. Consuming phase product/read/current/work/admission
integration remains open and is distinct from this shared-source qualification.
