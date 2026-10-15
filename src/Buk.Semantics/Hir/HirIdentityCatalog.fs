// What this file is:
// HirIdentityCatalog, the shared immutable semantic-reference boundary for retained products.
// What it does:
// Freezes existing stable owners, indexes typed members and body declarations, and translates
// raw values through the phase's existing IdentityMapping walker in both directions.
// Why and how:
// Caller preparation uses the semantic catalog's speculative key snapshot. Workers read only
// immutable maps. Each product ranks its own observed references (`capture`) and retains their
// complete meaning, including BodyReuse endpoint pairs. A body-independent read set shared by
// many bodies (MIR lowering's environment) is captured once (`captureShared`); `captureWithin`
// then gives each body exactly the ranks `capture` would give body and shared reads together
// when every catalog-domain reference of the body is a shared one (or the shared set names none
// in that domain), binding the shared part by fingerprint; otherwise it declines and the caller
// captures body and shared reads jointly. Missing or ambiguous owners refuse reuse; this module
// never constructs admission, decides query validity or records work.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

[<RequireQualifiedAccess>]
module HirIdentityCatalog =
    type Refusal =
        | MissingOwner
        | AmbiguousOwner
        | UnsupportedOwner
        | InvalidSource

    type FieldReference =
        private
            { Owner: StableKey
              CaseSlot: int option
              Slot: int }

    type CaseReference = private { Owner: StableKey; Slot: int }

    type private Index<'Id, 'Reference when 'Id: comparison and 'Reference: comparison> =
        { Forward: Map<'Id, Result<'Reference, Refusal>>
          Reverse: Map<'Reference, Result<'Id, Refusal>> }

    type Catalog =
        private
            { Types: Index<TypeId, StableKey>
              Functions: Index<FunctionId, FunctionKey>
              Fields: Index<FieldId, FieldReference>
              Cases: Index<CaseId, CaseReference>
              Interfaces: Index<InterfaceId, StableKey>
              Conformances: Index<ConformanceId, StableKey>
              Bodies: Index<BodyId, FunctionKey>
              Coordinates: Map<FunctionId, Result<BodyReuse.Coordinates, Refusal>> }

    type SemanticInputs =
        { Types: SemanticTypeCatalog.Catalog
          Functions: Map<FunctionId, FunctionKey>
          Interfaces: Map<InterfaceId, StableKey>
          Conformances: Map<ConformanceId, StableKey>
          Members: SemanticTypeDefinition list
          Bodies: (FunctionId * BodyId) list
          Coordinates: BodyReuse.SourceCoordinates }

    type LocalReference =
        private
            { Slot: int
              Declaration: IdentityLocalDeclaration }

    type CleanupReference =
        private
            { Slot: int
              Declaration: IdentityCleanupDeclaration }

    type BodyScope =
        private
            { Catalog: Catalog
              Owner: FunctionKey
              Locals: Index<LocalId, LocalReference>
              Cleanups: Index<CleanupId, CleanupReference>
              Coordinates: Result<BodyReuse.Coordinates, Refusal> }

    // These lists are the intrinsic identity alongside the normalized tree. Dense ranks
    // alone would discard which semantic references and source endpoints the tree meant.
    type ObservedReferences =
        private
            { Owner: FunctionKey
              Types: StableKey list
              Functions: FunctionKey list
              Fields: FieldReference list
              Cases: CaseReference list
              Interfaces: StableKey list
              Conformances: StableKey list
              Bodies: FunctionKey list
              Locals: LocalReference list
              Cleanups: CleanupReference list
              Ranges: (int * int) list }

    /// Complete product-local reference meaning, independent of current snapshot IDs.
    let referenceFingerprint (observed: ObservedReferences) : ContentHash =
        StructuralFingerprint.ofValue (
            "buk.hir.references.v1",
            observed.Owner,
            observed.Types,
            observed.Functions,
            observed.Fields,
            observed.Cases,
            observed.Interfaces,
            observed.Conformances,
            observed.Bodies,
            observed.Locals,
            observed.Cleanups,
            observed.Ranges
        )

    exception private Refused of Refusal

    let private required =
        function
        | Ok value -> value
        | Error refusal -> raise (Refused refusal)

    let private attempt action =
        try
            Ok(action ())
        with Refused refusal ->
            Error refusal

    let private index rows =
        let rows = Seq.toList rows
        let mutable forward = Map.empty

        for identity, reference in rows do
            match Map.tryFind identity forward with
            | None -> forward <- Map.add identity reference forward
            | Some previous when previous = reference -> ()
            | Some _ -> forward <- Map.add identity (Error AmbiguousOwner) forward

        let mutable reverse = Map.empty

        for identity, reference in rows do
            match reference with
            | Error _ -> ()
            | Ok reference when forward[identity] <> Ok reference ->
                reverse <- Map.add reference (Error AmbiguousOwner) reverse
            | Ok reference ->
                match Map.tryFind reference reverse with
                | None -> reverse <- Map.add reference (Ok identity) reverse
                | Some(Ok previous) when previous = identity -> ()
                | Some _ -> reverse <- Map.add reference (Error AmbiguousOwner) reverse

        { Forward =
            forward
            |> Map.map (fun _ value ->
                value
                |> Result.bind (fun reference -> reverse[reference] |> Result.map (fun _ -> reference)))
          Reverse = reverse }

    let private forward index identity =
        Map.tryFind identity index.Forward |> Option.defaultValue (Error MissingOwner)

    let private reverse index reference =
        Map.tryFind reference index.Reverse |> Option.defaultValue (Error MissingOwner)

    let typeReference (catalog: Catalog) identity = forward catalog.Types identity
    let resolveType (catalog: Catalog) reference = reverse catalog.Types reference
    let functionReference (catalog: Catalog) identity = forward catalog.Functions identity
    let resolveFunction (catalog: Catalog) reference = reverse catalog.Functions reference
    let fieldReference (catalog: Catalog) identity = forward catalog.Fields identity
    let resolveField (catalog: Catalog) reference = reverse catalog.Fields reference
    let caseReference (catalog: Catalog) identity = forward catalog.Cases identity
    let resolveCase (catalog: Catalog) reference = reverse catalog.Cases reference
    let interfaceReference (catalog: Catalog) identity = forward catalog.Interfaces identity
    let resolveInterface (catalog: Catalog) reference = reverse catalog.Interfaces reference
    let conformanceReference (catalog: Catalog) identity = forward catalog.Conformances identity
    let resolveConformance (catalog: Catalog) reference = reverse catalog.Conformances reference
    let bodyReference (catalog: Catalog) identity = forward catalog.Bodies identity
    let resolveBody (catalog: Catalog) reference = reverse catalog.Bodies reference

    let private ownerRefusal =
        function
        | SemanticTypeCatalog.MissingTypeOwner _
        | SemanticTypeCatalog.MissingInterfaceOwner _ -> MissingOwner
        | SemanticTypeCatalog.UnsupportedTypeOwner _ -> UnsupportedOwner

    let private freezeCoordinates (coordinates: BodyReuse.SourceCoordinates) =
        let frozen =
            attempt (fun () ->
                let source = coordinates.Spans

                if source.Starts.Length <> source.Ends.Length then
                    raise (Refused InvalidSource)

                let pairs = Array.zip source.Starts source.Ends

                if pairs |> Array.exists (fun (start, finish) -> start < 0 || finish < start) then
                    raise (Refused InvalidSource)

                if
                    pairs |> Array.sumBy (fun (start, finish) -> int64 finish - int64 start) > int64
                        System.Int32.MaxValue
                then
                    raise (Refused InvalidSource)

                let canonical = BodyReuse.spans pairs

                if canonical <> source then
                    raise (Refused InvalidSource)

                canonical)

        coordinates.Own
        |> Map.map (fun _ own ->
            frozen
            |> Result.bind (fun frozen ->
                if own |> Option.exists (BodyReuse.holds frozen >> not) then
                    Error InvalidSource
                else
                    Ok({ Spans = frozen; Own = own }: BodyReuse.Coordinates)))

    // Both schema adapters supply declared member positions to this one index constructor.
    let private freeze types functions interfaces conformances bodies coordinates members =
        let types = index (types |> Map.toSeq)
        let functions = index (functions |> Map.toSeq)
        let fields = ResizeArray<_>()
        let cases = ResizeArray<_>()

        for owner, ownerFields, ownerCases in members do
            let ownerKey = forward types owner

            for slot, field in List.indexed ownerFields do
                fields.Add(
                    field,
                    ownerKey
                    |> Result.map (fun key ->
                        { Owner = key
                          CaseSlot = None
                          Slot = slot })
                )

            for caseSlot, (caseId, caseFields) in List.indexed ownerCases do
                cases.Add(caseId, ownerKey |> Result.map (fun key -> { Owner = key; Slot = caseSlot }))

                for slot, field in List.indexed caseFields do
                    fields.Add(
                        field,
                        ownerKey
                        |> Result.map (fun key ->
                            { Owner = key
                              CaseSlot = Some caseSlot
                              Slot = slot })
                    )

        { Types = types
          Functions = functions
          Fields = index fields
          Cases = index cases
          Interfaces = index (interfaces |> Map.toSeq)
          Conformances = index (conformances |> Map.toSeq)
          Bodies =
            index (
                bodies
                |> Seq.map (fun (functionId, bodyId) -> bodyId, forward functions functionId)
            )
          Coordinates = freezeCoordinates coordinates }

    let private semanticMembers (members: SemanticTypeDefinition list) =
        members
        |> List.map (fun value ->
            value.TypeId,
            value.Fields |> List.map _.FieldId,
            value.Cases
            |> List.map (fun case -> case.CaseId, case.Fields |> List.map _.FieldId))

    let ofSemantic (inputs: SemanticInputs) =
        freeze
            (SemanticTypeCatalog.identitySnapshot inputs.Types
             |> Map.map (fun _ value -> value |> Result.mapError ownerRefusal))
            (inputs.Functions |> Map.map (fun _ value -> Ok value))
            (inputs.Interfaces |> Map.map (fun _ value -> Ok value))
            (inputs.Conformances |> Map.map (fun _ value -> Ok value))
            inputs.Bodies
            inputs.Coordinates
            (semanticMembers inputs.Members)

    let private withApplications (catalog: Catalog) applications =
        let applications = Seq.toList applications

        let functions =
            index (
                seq {
                    yield! Map.toSeq catalog.Functions.Forward

                    for identity, _, template, arguments in applications do
                        yield
                            identity,
                            attempt (fun () ->
                                let owner = functionReference catalog template |> required
                                FunctionKeys.instance owner (arguments |> List.map (typeReference catalog >> required)))
                }
            )

        let bodies =
            index (
                seq {
                    for KeyValue(identity, owner) in catalog.Bodies.Forward do
                        yield
                            identity,
                            owner
                            |> Result.bind (fun reference ->
                                reverse functions reference |> Result.map (fun _ -> reference))

                    for identity, body, _, _ in applications do
                        yield body, forward functions identity
                }
            )

        { catalog with
            Functions = functions
            Bodies = bodies }

    let private stable key =
        StableKey.create key |> Result.defaultWith invalidOp

    let private registerKeys builtins catalog types interfaces =
        for identity, _ in BuiltinTypeIdentity.all do
            SemanticTypeCatalog.registerStableTypeKey
                catalog
                (BuiltinTypes.id builtins identity)
                (stable (BuiltinTypeIdentity.stableKey identity))

        for KeyValue(identity, key) in types do
            SemanticTypeCatalog.registerStableTypeKey catalog identity (stable key)

        for KeyValue(identity, key) in interfaces do
            SemanticTypeCatalog.registerStableInterfaceKey catalog identity (stable key)

    let prepareBound builtins (bound: BoundModule) =
        let members = bound.Types @ (bound.TypeTemplates |> List.map _.Definition)

        let types =
            SemanticTypeCatalog.create members bound.FixedArrays bound.TypeConstructors

        let interfaces = FunctionKeys.programInterfaceKeys bound
        registerKeys builtins types (FunctionKeys.programTypeKeys bound) interfaces

        for application in bound.TypeApplications do
            SemanticTypeCatalog.registerApplication
                types
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        for argument in bound.ConstantArguments do
            SemanticTypeCatalog.registerConstantArgument types argument

        let functions = FunctionKeys.programFunctionKeys bound

        let conformances =
            bound.Conformances
            |> List.choose (fun value ->
                match value.DeclarationKey, Map.tryFind value.ConformanceId bound.Modules.Conformances with
                | Some key, _ -> Some(value.ConformanceId, stable key)
                | None, Some module' ->
                    Some(
                        value.ConformanceId,
                        FunctionKeys.conformanceKey types (fun _ -> bound.IdentityPackage + "/" + module') value
                        |> Result.defaultWith invalidOp
                    )
                | None, None -> None)
            |> Map.ofList

        let catalog =
            ofSemantic
                { Types = types
                  Functions = functions
                  Interfaces = interfaces |> Map.map (fun _ key -> stable key)
                  Conformances = conformances
                  Members = members
                  Bodies =
                    bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
                    |> List.map (fun value -> value.FunctionId, value.BodyId)
                  Coordinates = BodyReuse.coordinates bound }

        let catalog =
            { catalog with
                Conformances =
                    index (
                        bound.Conformances
                        |> Seq.map (fun value ->
                            value.ConformanceId,
                            Map.tryFind value.ConformanceId conformances
                            |> Option.map Ok
                            |> Option.defaultValue (Error UnsupportedOwner))
                    ) }

        withApplications
            catalog
            (bound.FunctionApplications
             |> Seq.map (fun value -> value.FunctionId, value.BodyId, value.TemplateFunctionId, value.Arguments))

    // Higher phases supply their already-prepared definitions; application members keep
    // those actual declared owner/slot facts without repeating materialization here.
    let prepareHirWithMembers builtins (hir: HirProgram) (preparedMembers: HirTypeDefinition list) =
        let types = SemanticTypeCatalog.create [] [] hir.TypeConstructors
        registerKeys builtins types hir.StableTypeKeys hir.StableInterfaceKeys

        for array in hir.FixedArrays do
            SemanticTypeCatalog.registerFixedArray
                types
                { TypeId = array.TypeId
                  ElementTypeId = array.ElementTypeId
                  Length = array.Length }

        for application in hir.TypeApplications do
            SemanticTypeCatalog.registerApplication
                types
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        for argument in hir.ConstantArguments do
            SemanticTypeCatalog.registerConstantArgument types argument

        let members = hir.Types @ (hir.TypeTemplates |> List.map _.Definition)

        for definition in members do
            match definition.Kind with
            | HirCallable contract -> SemanticTypeCatalog.registerCallableIdentity types definition.TypeId contract
            | HirTuple elements -> SemanticTypeCatalog.registerTupleIdentity types definition.TypeId elements
            | HirFailureSet members -> SemanticTypeCatalog.registerFailureSetIdentity types definition.TypeId members
            | HirCFunctionPointer(convention, parameters, result) ->
                SemanticTypeCatalog.registerForeignIdentity types definition.TypeId convention parameters result
            | _ -> ()
        // HIR deliberately erased parameter names, but carries their already-registered keys.
        // Conformances erased their admitted owner; no synthetic head may replace that origin.
        freeze
            (SemanticTypeCatalog.identitySnapshot types
             |> Map.map (fun _ value -> value |> Result.mapError ownerRefusal))
            (hir.StableFunctionKeys |> Map.map (fun _ value -> Ok value))
            (hir.StableInterfaceKeys |> Map.map (fun _ value -> Ok(stable value)))
            (hir.Conformances
             |> Seq.map (fun value -> value.ConformanceId, Error UnsupportedOwner)
             |> Map.ofSeq)
            (hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body)
             |> List.map (fun value -> value.FunctionId, value.BodyId))
            hir.SourceCoordinates
            (members @ preparedMembers
             |> List.map (fun value ->
                 value.TypeId,
                 value.Fields |> List.map _.FieldId,
                 value.Cases
                 |> List.map (fun case -> case.CaseId, case.Fields |> List.map _.FieldId)))

        |> fun catalog ->
            withApplications
                catalog
                (hir.FunctionApplications
                 |> Seq.map (fun value -> value.FunctionId, value.BodyId, value.TemplateFunctionId, value.Arguments))

    let prepareHir builtins hir = prepareHirWithMembers builtins hir []

    /// Declaration order is body-owned. References cannot add a slot, and duplicate claims
    /// refuse even when a first-reference numbering would have hidden the conflict.
    let bodyScope (catalog: Catalog) functionId bodyId locals cleanups =
        attempt (fun () ->
            let owner = functionReference catalog functionId |> required

            if bodyReference catalog bodyId |> required <> owner then
                raise (Refused AmbiguousOwner)

            let slots make values =
                let rows = values |> Seq.toList

                if (rows |> List.map fst |> Set.ofList).Count <> rows.Length then
                    raise (Refused AmbiguousOwner)

                rows
                |> List.mapi (fun slot (identity, role) -> identity, Ok(make slot role))
                |> index

            { Catalog = catalog
              Owner = owner
              Locals = slots (fun slot role -> ({ Slot = slot; Declaration = role }: LocalReference)) locals
              Cleanups = slots (fun slot role -> ({ Slot = slot; Declaration = role }: CleanupReference)) cleanups
              Coordinates =
                Map.tryFind functionId catalog.Coordinates
                |> Option.defaultValue (Error InvalidSource) })

    let private scopeWith (catalog: Catalog) functionId bodyId walk value =
        attempt (fun () ->
            let locals, cleanups =
                ResizeArray<LocalId * IdentityLocalDeclaration>(),
                ResizeArray<CleanupId * IdentityCleanupDeclaration>()

            let declarations =
                { Local = fun local role -> locals.Add(local, role)
                  Cleanup = fun cleanup role -> cleanups.Add(cleanup, role) }

            walk (Some declarations) BoundRewrite.identity value |> ignore
            bodyScope catalog functionId bodyId locals cleanups |> required)

    let boundScope (catalog: Catalog) (value: BoundFunction) =
        scopeWith catalog value.FunctionId value.BodyId BoundRewrite.functionWithDeclarations value

    let hirScope (catalog: Catalog) (value: HirBody) =
        scopeWith catalog value.FunctionId value.BodyId HirIdentityRewrite.bodyWithDeclarations value

    let private coordinates (scope: BodyScope) = scope.Coordinates |> required

    let rangeReference (scope: BodyScope) (range: TextRange) =
        attempt (fun () ->
            if
                range.Start < 0
                || range.Length < 0
                || int64 range.Start + int64 range.Length > int64 System.Int32.MaxValue
            then
                raise (Refused InvalidSource)

            let coordinate = coordinates scope

            let endpoint position =
                match BodyReuse.encode coordinate.Spans coordinate.Own position with
                | Some encoded when BodyReuse.decode coordinate.Spans coordinate.Own encoded = position -> encoded
                | _ -> raise (Refused InvalidSource)

            endpoint range.Start, endpoint (range.Start + range.Length))

    let resolveRange (scope: BodyScope) (start, finish) =
        attempt (fun () ->
            let coordinate = coordinates scope

            if (start >= 0 || finish >= 0) && coordinate.Own.IsNone then
                raise (Refused InvalidSource)

            let start' = BodyReuse.decode coordinate.Spans coordinate.Own start
            let finish' = BodyReuse.decode coordinate.Spans coordinate.Own finish

            if start' < 0 || finish' < start' then
                raise (Refused InvalidSource)

            let range = TextRange.create start' (finish' - start')

            if rangeReference scope range |> required <> (start, finish) then
                raise (Refused InvalidSource)

            range)

    // One observing walk: every raw identity the value names, with its stable reference.
    type private Observation =
        { Types: Dictionary<TypeId, StableKey>
          Functions: Dictionary<FunctionId, FunctionKey>
          Fields: Dictionary<FieldId, FieldReference>
          Cases: Dictionary<CaseId, CaseReference>
          Interfaces: Dictionary<InterfaceId, StableKey>
          Conformances: Dictionary<ConformanceId, StableKey>
          Bodies: Dictionary<BodyId, FunctionKey>
          Locals: Dictionary<LocalId, LocalReference>
          Cleanups: Dictionary<CleanupId, CleanupReference>
          Ranges: Dictionary<TextRange, int * int> }

    let private observe (catalog: Catalog) local cleanup range (walk: IdentityMapping -> 'T -> 'T) value =
        let observation =
            { Types = Dictionary()
              Functions = Dictionary()
              Fields = Dictionary()
              Cases = Dictionary()
              Interfaces = Dictionary()
              Conformances = Dictionary()
              Bodies = Dictionary()
              Locals = Dictionary()
              Cleanups = Dictionary()
              Ranges = Dictionary() }

        let record (table: Dictionary<_, _>) resolve identity =
            table[identity] <- resolve identity |> required
            identity

        walk
            { Type = record observation.Types (typeReference catalog)
              Function = record observation.Functions (functionReference catalog)
              Field = record observation.Fields (fieldReference catalog)
              Case = record observation.Cases (caseReference catalog)
              Interface = record observation.Interfaces (interfaceReference catalog)
              Conformance = record observation.Conformances (conformanceReference catalog)
              Body = record observation.Bodies (bodyReference catalog)
              Local = record observation.Locals local
              Cleanup = record observation.Cleanups cleanup
              Range = record observation.Ranges range }
            value
        |> ignore

        observation

    let private references (table: Dictionary<_, _>) = table.Values |> Set.ofSeq |> Set.toList

    // Dense product-local ranks in sorted stable-reference order.
    let private ranks references create =
        references
        |> List.mapi (fun slot reference -> reference, create (slot + 1))
        |> Map.ofList

    let private ranked (table: Dictionary<_, _>) ranks identity =
        match table.TryGetValue identity with
        | true, reference -> Map.find reference ranks
        | _ -> raise (Refused MissingOwner)

    let private rangeSlot slot = TextRange.create slot 0

    // The supplied phase walker enumerates all domains; the second call rewrites through
    // sorted product-local references. No snapshot-global or first-use IDs enter the value.
    let capture (scope: BodyScope) (walk: IdentityMapping -> 'T -> 'T) value =
        attempt (fun () ->
            let observation =
                observe scope.Catalog (forward scope.Locals) (forward scope.Cleanups) (rangeReference scope) walk value

            let observed =
                { Owner = scope.Owner
                  Types = references observation.Types
                  Functions = references observation.Functions
                  Fields = references observation.Fields
                  Cases = references observation.Cases
                  Interfaces = references observation.Interfaces
                  Conformances = references observation.Conformances
                  Bodies = references observation.Bodies
                  Locals = references observation.Locals
                  Cleanups = references observation.Cleanups
                  Ranges = references observation.Ranges }

            let normalized =
                { Type = ranked observation.Types (ranks observed.Types TypeId.create)
                  Function = ranked observation.Functions (ranks observed.Functions FunctionId.create)
                  Field = ranked observation.Fields (ranks observed.Fields FieldId.create)
                  Case = ranked observation.Cases (ranks observed.Cases CaseId.create)
                  Interface = ranked observation.Interfaces (ranks observed.Interfaces InterfaceId.create)
                  Conformance = ranked observation.Conformances (ranks observed.Conformances ConformanceId.create)
                  Body = ranked observation.Bodies (ranks observed.Bodies BodyId.create)
                  Local = ranked observation.Locals (ranks observed.Locals LocalId.create)
                  Cleanup = ranked observation.Cleanups (ranks observed.Cleanups CleanupId.create)
                  Range = ranked observation.Ranges (ranks observed.Ranges rangeSlot) }

            walk normalized value, observed)

    /// A body-independent read set (a phase's lowering environment) captured once per
    /// snapshot: its catalog-domain ranks and the fingerprint of its references and
    /// normalized value. It names no local, cleanup or source range.
    type SharedCapture =
        private
            { Catalog: Catalog
              Types: Map<StableKey, TypeId>
              Functions: Map<FunctionKey, FunctionId>
              Fields: Map<FieldReference, FieldId>
              Cases: Map<CaseReference, CaseId>
              Interfaces: Map<StableKey, InterfaceId>
              Conformances: Map<StableKey, ConformanceId>
              Bodies: Map<FunctionKey, BodyId>
              Fingerprint: ContentHash }

    let captureShared (catalog: Catalog) (walk: IdentityMapping -> 'T -> 'T) value =
        attempt (fun () ->
            let scoped _ = raise (Refused UnsupportedOwner)
            let observation = observe catalog scoped scoped scoped walk value
            let types = references observation.Types
            let functions = references observation.Functions
            let fields = references observation.Fields
            let cases = references observation.Cases
            let interfaces = references observation.Interfaces
            let conformances = references observation.Conformances
            let bodies = references observation.Bodies
            let typeRanks = ranks types TypeId.create
            let functionRanks = ranks functions FunctionId.create
            let fieldRanks = ranks fields FieldId.create
            let caseRanks = ranks cases CaseId.create
            let interfaceRanks = ranks interfaces InterfaceId.create
            let conformanceRanks = ranks conformances ConformanceId.create
            let bodyRanks = ranks bodies BodyId.create

            let normalized =
                walk
                    { Type = ranked observation.Types typeRanks
                      Function = ranked observation.Functions functionRanks
                      Field = ranked observation.Fields fieldRanks
                      Case = ranked observation.Cases caseRanks
                      Interface = ranked observation.Interfaces interfaceRanks
                      Conformance = ranked observation.Conformances conformanceRanks
                      Body = ranked observation.Bodies bodyRanks
                      Local = scoped
                      Cleanup = scoped
                      Range = scoped }
                    value

            { Catalog = catalog
              Types = typeRanks
              Functions = functionRanks
              Fields = fieldRanks
              Cases = caseRanks
              Interfaces = interfaceRanks
              Conformances = conformanceRanks
              Bodies = bodyRanks
              Fingerprint =
                StructuralFingerprint.ofValue (
                    "buk.hir.shared.v1",
                    types,
                    functions,
                    fields,
                    cases,
                    interfaces,
                    conformances,
                    bodies,
                    normalized
                ) })

    /// Captures a body-scoped value read together with `shared`, with the identity `capture`
    /// gives the pair. When every catalog-domain reference of the value is a shared reference,
    /// or the shared capture names none in that domain, the pair's dense ranks are the shared
    /// ranks (resp. the value's own), so the shared part keeps its normalized form and enters
    /// only through its fingerprint: it is walked and hashed once per snapshot, not once per
    /// body. Otherwise joint ranks would renumber the shared part; this returns None and the
    /// caller captures the pair with `capture`.
    let captureWithin (shared: SharedCapture) (scope: BodyScope) (walk: IdentityMapping -> 'T -> 'T) value =
        attempt (fun () ->
            if not (obj.ReferenceEquals(shared.Catalog, scope.Catalog)) then
                raise (Refused AmbiguousOwner)

            let observation =
                observe scope.Catalog (forward scope.Locals) (forward scope.Cleanups) (rangeReference scope) walk value

            let covered table (sharedRanks: Map<_, _>) =
                sharedRanks.IsEmpty || references table |> List.forall sharedRanks.ContainsKey

            // Own references enter the fingerprint only in a domain the shared capture lacks.
            let domain table (sharedRanks: Map<_, _>) create =
                if sharedRanks.IsEmpty then
                    let own = references table
                    Some own, ranks own create
                else
                    None, sharedRanks

            if
                covered observation.Types shared.Types
                && covered observation.Functions shared.Functions
                && covered observation.Fields shared.Fields
                && covered observation.Cases shared.Cases
                && covered observation.Interfaces shared.Interfaces
                && covered observation.Conformances shared.Conformances
                && covered observation.Bodies shared.Bodies
            then
                let types, typeRanks = domain observation.Types shared.Types TypeId.create

                let functions, functionRanks =
                    domain observation.Functions shared.Functions FunctionId.create

                let fields, fieldRanks = domain observation.Fields shared.Fields FieldId.create
                let cases, caseRanks = domain observation.Cases shared.Cases CaseId.create

                let interfaces, interfaceRanks =
                    domain observation.Interfaces shared.Interfaces InterfaceId.create

                let conformances, conformanceRanks =
                    domain observation.Conformances shared.Conformances ConformanceId.create

                let bodies, bodyRanks = domain observation.Bodies shared.Bodies BodyId.create
                let locals = references observation.Locals
                let cleanups = references observation.Cleanups
                let sourceRanges = references observation.Ranges

                let normalized =
                    walk
                        { Type = ranked observation.Types typeRanks
                          Function = ranked observation.Functions functionRanks
                          Field = ranked observation.Fields fieldRanks
                          Case = ranked observation.Cases caseRanks
                          Interface = ranked observation.Interfaces interfaceRanks
                          Conformance = ranked observation.Conformances conformanceRanks
                          Body = ranked observation.Bodies bodyRanks
                          Local = ranked observation.Locals (ranks locals LocalId.create)
                          Cleanup = ranked observation.Cleanups (ranks cleanups CleanupId.create)
                          Range = ranked observation.Ranges (ranks sourceRanges rangeSlot) }
                        value

                Some(
                    normalized,
                    StructuralFingerprint.ofValue (
                        "buk.hir.references.joint.v1",
                        shared.Fingerprint,
                        scope.Owner,
                        types,
                        functions,
                        fields,
                        cases,
                        interfaces,
                        conformances,
                        bodies,
                        locals,
                        cleanups,
                        sourceRanges
                    )
                )
            else
                None)

    /// Resolve the entire receipt before walking raw output. The owning Query.current calls
    /// this before replaying retained work; no partial resolution can authorize a hit.
    let recommit (scope: BodyScope) (walk: IdentityMapping -> 'T -> 'T) value (observed: ObservedReferences) =
        attempt (fun () ->
            if scope.Owner <> observed.Owner then
                raise (Refused AmbiguousOwner)

            let resolved refs resolve =
                refs |> List.map (resolve >> required) |> List.toArray

            let types = resolved observed.Types (resolveType scope.Catalog)
            let functions = resolved observed.Functions (resolveFunction scope.Catalog)
            let fields = resolved observed.Fields (resolveField scope.Catalog)
            let cases = resolved observed.Cases (resolveCase scope.Catalog)
            let interfaces = resolved observed.Interfaces (resolveInterface scope.Catalog)
            let conformances = resolved observed.Conformances (resolveConformance scope.Catalog)
            let bodies = resolved observed.Bodies (resolveBody scope.Catalog)
            let locals = resolved observed.Locals (reverse scope.Locals)
            let cleanups = resolved observed.Cleanups (reverse scope.Cleanups)
            let ranges = resolved observed.Ranges (resolveRange scope)

            let at (rows: _ array) raw identity =
                let slot = raw identity - 1

                if slot < 0 || slot >= rows.Length then
                    raise (Refused MissingOwner)

                rows[slot]

            let mapping =
                { Type = at types TypeId.value
                  Function = at functions FunctionId.value
                  Field = at fields FieldId.value
                  Case = at cases CaseId.value
                  Interface = at interfaces InterfaceId.value
                  Conformance = at conformances ConformanceId.value
                  Body = at bodies BodyId.value
                  Local = at locals LocalId.value
                  Cleanup = at cleanups CleanupId.value
                  Range =
                    fun range ->
                        if range.Length <> 0 then
                            raise (Refused InvalidSource)

                        at ranges (fun value -> value.Start) range }

            walk mapping value)
