# Shared stable-reference catalog proposal (S5-R39)

This is an API proposal, not implemented reuse or qualification. MIR5 owns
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
