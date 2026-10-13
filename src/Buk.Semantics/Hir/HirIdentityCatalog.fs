// What this file is:
// HirIdentityCatalog, the shared immutable semantic-reference boundary for retained products.
// What it does:
// Freezes existing stable owners, indexes typed members and body declarations, and translates
// raw values through the phase's existing IdentityMapping walker in both directions.
// Why and how:
// Caller preparation uses the semantic catalog's speculative key snapshot. Workers read only
// immutable maps. Each product ranks its own observed references and retains their complete
// meaning, including BodyReuse endpoint pairs. Missing or ambiguous owners refuse reuse;
// this module never constructs admission, decides query validity or records work.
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
          Coordinates: Map<FunctionId, BodyReuse.Coordinates> }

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

    let private freezeCoordinates coordinates =
        let tables =
            Dictionary<BodyReuse.Spans, Result<BodyReuse.Spans, Refusal>>(HashIdentity.Reference)

        let spans (source: BodyReuse.Spans) =
            match tables.TryGetValue source with
            | true, frozen -> frozen
            | _ ->
                let frozen =
                    attempt (fun () ->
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

                tables[source] <- frozen
                frozen

        coordinates
        |> Map.map (fun _ (value: BodyReuse.Coordinates) ->
            spans value.Spans
            |> Result.bind (fun frozen ->
                if value.Own |> Option.exists (BodyReuse.holds frozen >> not) then
                    Error InvalidSource
                else
                    Ok({ Spans = frozen; Own = value.Own }: BodyReuse.Coordinates)))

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

    // The supplied phase walker enumerates all domains; the second call rewrites through
    // sorted product-local references. No snapshot-global or first-use IDs enter the value.
    let capture (scope: BodyScope) (walk: IdentityMapping -> 'T -> 'T) value =
        attempt (fun () ->
            let types, functions =
                Dictionary<TypeId, StableKey>(), Dictionary<FunctionId, FunctionKey>()

            let fields, cases =
                Dictionary<FieldId, FieldReference>(), Dictionary<CaseId, CaseReference>()

            let interfaces, conformances =
                Dictionary<InterfaceId, StableKey>(), Dictionary<ConformanceId, StableKey>()

            let bodies = Dictionary<BodyId, FunctionKey>()

            let locals, cleanups =
                Dictionary<LocalId, LocalReference>(), Dictionary<CleanupId, CleanupReference>()

            let ranges = Dictionary<TextRange, int * int>()

            let observe (table: Dictionary<_, _>) resolve identity =
                table[identity] <- resolve identity |> required
                identity

            let catalog = scope.Catalog

            let observing =
                { Type = observe types (typeReference catalog)
                  Function = observe functions (functionReference catalog)
                  Field = observe fields (fieldReference catalog)
                  Case = observe cases (caseReference catalog)
                  Interface = observe interfaces (interfaceReference catalog)
                  Conformance = observe conformances (conformanceReference catalog)
                  Body = observe bodies (bodyReference catalog)
                  Local = observe locals (forward scope.Locals)
                  Cleanup = observe cleanups (forward scope.Cleanups)
                  Range = observe ranges (rangeReference scope) }

            walk observing value |> ignore
            let references (table: Dictionary<_, _>) = table.Values |> Set.ofSeq |> Set.toList

            let observed =
                { Owner = scope.Owner
                  Types = references types
                  Functions = references functions
                  Fields = references fields
                  Cases = references cases
                  Interfaces = references interfaces
                  Conformances = references conformances
                  Bodies = references bodies
                  Locals = references locals
                  Cleanups = references cleanups
                  Ranges = references ranges }

            let rank (table: Dictionary<_, _>) refs create =
                let ranks =
                    refs
                    |> List.mapi (fun slot reference -> reference, create (slot + 1))
                    |> Map.ofList

                fun identity ->
                    match table.TryGetValue identity with
                    | true, reference -> ranks[reference]
                    | _ -> raise (Refused MissingOwner)

            let normalized =
                { Type = rank types observed.Types TypeId.create
                  Function = rank functions observed.Functions FunctionId.create
                  Field = rank fields observed.Fields FieldId.create
                  Case = rank cases observed.Cases CaseId.create
                  Interface = rank interfaces observed.Interfaces InterfaceId.create
                  Conformance = rank conformances observed.Conformances ConformanceId.create
                  Body = rank bodies observed.Bodies BodyId.create
                  Local = rank locals observed.Locals LocalId.create
                  Cleanup = rank cleanups observed.Cleanups CleanupId.create
                  Range = rank ranges observed.Ranges (fun slot -> TextRange.create slot 0) }

            walk normalized value, observed)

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
