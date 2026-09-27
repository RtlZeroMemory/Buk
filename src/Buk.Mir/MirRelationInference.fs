// What this file is:
// MirRelationInference owns boundary relation inference.
// What it does:
// Infers body relations and runs the bounded reverse-dependent materialization worklist.
// Why and how:
// Local origin propagation and reverse-dependent function worklists compute relation closure. Existing node, edge and visit bounds constrain each invocation without a global solver cache. The type-catalog facts inference reads (RelationInferenceCatalog) depend only on the type definitions, so a caller that verifies many functions against one catalog builds them once.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


// The facts of one type-definition catalog that relation inference reads. They
// depend only on the catalog, so a caller that infers many functions against one
// catalog (a verification's BoundaryLoanProgram) builds them once; they are valid
// only for the catalog they were built from.
type internal RelationInferenceCatalog =
    { RelationTypes: Set<TypeId>
      ViewTypes: Set<TypeId>
      FieldNames: Map<FieldId, string>
      Cases: Map<CaseId, MirCaseDefinition> }

module internal MirRelationInference =
    open MirFacts

    let internal catalogWithWork
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        : RelationInferenceCatalog =
        { RelationTypes = borrowReachableTypes true checkWork builtins typeDefinitions fixedArrays
          ViewTypes = borrowReachableTypes false checkWork builtins typeDefinitions fixedArrays
          FieldNames =
            seq {
                for definition in Map.values typeDefinitions do
                    checkWork ()
                    yield! definition.Fields

                    for case in definition.Cases do
                        checkWork ()
                        yield! case.Fields
            }
            |> mapWithWork checkWork (fun field -> field.FieldId, field.Name)
          Cases =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition ->
                checkWork ()
                definition.Cases)
            |> mapWithWork checkWork (fun case -> case.CaseId, case) }

    let private inferFrom
        (checkWork: unit -> unit)
        (catalog: RelationInferenceCatalog)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (mutableLocals: Set<LocalId>)
        resolveCall
        allowPartial
        (function': MirFunction)
        (blocks: Map<BlockId, MirBlock>)
        =
        let relationTypes = catalog.RelationTypes
        let viewTypes = catalog.ViewTypes

        let mayCarryRelation _ typeId =
            typeId = builtins.StringView || relationTypes.Contains typeId

        let copiedRawDescriptor (value: MirValue) =
            let rec projected (value: MirValue) =
                match value.Kind with
                | MirField _ -> true
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> projected nested
                | _ -> false

            projected value
            && value.Type <> builtins.StringView
            && relationTypes.Contains value.Type
            && not (viewTypes.Contains value.Type)

        // Wrappers and compiler views whose result borrows exactly what their operand
        // borrows. A place looks through them; an origin follows their operand even
        // when the operand is a computed value, such as a checked slice.
        let (|TransparentBorrow|_|) (value: MirValue) =
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(MirViewRead, nested)
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirViewFromRaw _ | MirMutViewFromRaw _ | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirOwnedArrayAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       nested)
            | MirBinary(nested, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> Some nested
            | _ -> None

        let rec place projections (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      Projections = projections }
            | MirField(receiver, field) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirOpaque _ } -> place [] receiver
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> place projections receiver
                | _ -> place (FieldProjection field :: projections) receiver
            | MirCasePayload(receiver, caseId, field, _) ->
                place (CaseFieldProjection(caseId, field) :: projections) receiver
            | _ ->
                match value with
                | TransparentBorrow nested -> place projections nested
                | _ -> None

        let fieldNames = catalog.FieldNames
        let cases = catalog.Cases

        let rec boundaryType typeId path =
            checkWork ()

            match path, Map.tryFind typeId typeDefinitions with
            | [], _ -> Some typeId
            | name :: rest, Some definition ->
                match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                | Some field -> boundaryType field.Type rest
                | None ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                    |> Option.bind (fun case ->
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                            boundaryType case.Fields.Head.Type fieldRest
                        | _ -> boundaryType case.Fields.Head.Type rest)
            | _ -> None

        let opaqueResultTarget target =
            target.Root = ResultRoot
            && (boundaryType function'.ResultType target.Path
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirOpaque _ -> true
                    | _ -> false))

        let projectionNames projections =
            projections
            |> List.fold
                (fun names projection ->
                    names
                    |> Option.bind (fun values ->
                        match projection with
                        | FieldProjection field ->
                            Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                        | CaseFieldProjection(caseId, field) ->
                            Map.tryFind caseId cases
                            |> Option.bind (fun case ->
                                if case.Fields.Length = 1 then
                                    Some(values @ [ case.Name ])
                                else
                                    Map.tryFind field fieldNames
                                    |> Option.map (fun fieldName -> values @ [ case.Name; fieldName ]))
                        | IndexProjection _
                        | RangeProjection _
                        | AffineIndexProjection _
                        | AffineRangeProjection _ -> None))
                (Some [])

        let instructions = function'.Blocks |> instructionsWithWork checkWork |> Seq.toList

        // A local's value is known only when it is stored once.
        let storedValues =
            instructions
            |> List.choose (function
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) -> Some(local, value)
                | _ -> None)
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                match stores with
                | [ _, value ] -> Some(local, value)
                | _ -> None)
            |> Map.ofList

        let rec splitResult visiting (value: MirValue) =
            match value.Kind with
            | MirBinary(_, MirMutableSpanSplitAt, _) -> true
            | MirLoadLocal local when not (Set.contains local visiting) ->
                Map.tryFind local storedValues
                |> Option.exists (splitResult (Set.add local visiting))
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> splitResult visiting nested
            | MirInvokeSuccess _ -> checkedPredecessorValue blocks value |> Option.exists (splitResult visiting)
            | _ -> false

        // Each half of a split borrows the whole split operand, so selecting a half
        // adds no path to the operand's boundary place.
        let originProjectionNames source =
            match source.Projections with
            | FieldProjection _ :: rest when
                Map.tryFind source.Root storedValues |> Option.exists (splitResult Set.empty)
                ->
                projectionNames rest
            | _ -> projectionNames source.Projections

        // A directly held write token passed by Look lends exclusive authority over its
        // referent (OD2b), so views derived from it are exclusive (as in HirRelations).
        let writeTokens =
            MirParameterPassing.writeTokens typeDefinitions (function'.Parameters |> List.map _.Type)

        let mutable origins =
            Seq.zip function'.Parameters writeTokens
            |> Seq.indexed
            |> mapWithWork checkWork (fun (index, (parameter, writeToken)) ->
                let root = BoundarySignature.indexRoot function'.HasReceiver index

                let mode =
                    if parameter.Mode = Look && writeToken then
                        Change
                    else
                        parameter.Mode

                parameter.LocalId, ({ Root = root; Path = [] }, AccessOrigin mode))

        let snapshots = snapshotSources checkWork function'

        // A Take parameter's origin stays Take through views of what it carries and
        // through fields; a view of its own storage has no origin (BA1, the MIR loan
        // check reports that escape).
        let originMode (value: MirValue) mode =
            let derived =
                match value.Kind, Map.tryFind value.Type typeDefinitions with
                | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirSpanUtf8View | MirFixedArrayAsSpan | MirListAsSpan | MirSmallListAsSpan),
                           _),
                  _
                | _, Some { Kind = MirView _ }
                | _, Some { Kind = MirSpan _ } -> AccessOrigin Look
                | _ when copiedRawDescriptor value -> BackingOrigin
                | _ -> mode

            match value.Kind with
            | MirUnary((MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirSmallListAsSpan | MirSmallListAsMutableSpan | MirOwnedArrayAsPointer | MirListIntoIter | MirSmallListIntoIter),
                       _) -> InferredBorrowOrigin.deriveStorageView derived mode
            | _ -> Some(InferredBorrowOrigin.derive derived mode)

        let rec origin value =
            checkWork ()
            let value = snapshotSource checkWork snapshots Set.empty value

            match place [] value with
            | Some source ->
                Map.tryFind source.Root origins
                |> Option.bind (fun (boundary, mode) ->
                    originProjectionNames source
                    |> Option.bind (fun path ->
                        originMode value mode
                        |> Option.map (fun mode ->
                            { boundary with
                                Path = boundary.Path @ path },
                            mode)))
            | None ->
                match checkedPredecessorValue blocks value with
                | Some checkedValue -> origin checkedValue
                | None ->
                    match value.Kind with
                    | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source) -> origin source
                    | MirBinary(source,
                                (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice | MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut | MirFixedArrayIndex | MirPointerOffset),
                                _)
                    | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> origin source
                    | _ ->
                        match value, Map.tryFind value.Type typeDefinitions with
                        | TransparentBorrow nested, _ ->
                            origin nested
                            |> Option.bind (fun (boundary, mode) ->
                                originMode value mode |> Option.map (fun mode -> boundary, mode))
                        | _, Some definition when definition.Kind = MirViewStruct ->
                            resolveCall value |> Option.bind callOrigin
                        | _ -> None

        and callOrigin ((signature: BoundarySignature), _, relations, arguments, _) =
            checkWork ()
            let hasReceiver = signature.HasReceiver

            let source =
                InferredBorrowOrigin.resultOrigins signature relations
                |> List.choose (function
                    | { Path = [] }, Some([ source ], kind) -> Some(source, kind)
                    | _ -> None)

            match source with
            | [ boundary, kind ] ->
                let candidate =
                    BoundarySignature.item hasReceiver boundary arguments
                    |> Option.orElseWith (fun () ->
                        match boundary.Root, boundary.Path, hasReceiver with
                        | EnvironmentRoot, [], true -> List.tryHead arguments
                        | _ -> None)

                candidate
                |> Option.bind origin
                |> Option.map (fun (place, mode) ->
                    { place with
                        Path = place.Path @ boundary.Path },
                    InferredBorrowOrigin.through kind mode)
            | _ -> None

        let mutable ownedLocals = Set.empty

        let rec owned (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirScalarConstantRecipe _
            | MirConstantParameter _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant -> true
            | MirUnary((MirProcessArgumentCount _ | MirProcessArgument _), _) -> true
            | MirUnary((MirOutTake | MirAssumeInit), _) -> true
            | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount | MirFixedArrayCount | MirListCount | MirListCapacity | MirListIsEmpty),
                       _) -> true
            | MirLoadLocal local -> Set.contains local ownedLocals
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCasePayload(nested, _, _, _) -> owned nested
            | MirBinary(left, _, right) -> owned left && owned right
            | MirProduct(_, fields) -> fields |> List.forall (snd >> owned)
            | MirFixedArrayValue values -> values |> List.forall owned
            | MirFixedArrayRepeat(value, _) -> owned value
            | MirSumCase(_, _, values) -> values |> List.forall owned
            | _ -> false

        let storeCounts =
            instructions
            |> List.choose (function
                | MirSnapshotLocal(local, _)
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let stableCompilerBorrow (value: MirValue) =
            match value.Kind with
            | MirField(receiver, _) when splitResult Set.empty receiver -> true
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirViewFromRaw _ | MirMutViewFromRaw _ | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirOwnedArrayAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       _) -> true
            | MirBinary(_, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> true
            | _ -> false

        let mutable changed = true

        while changed do
            checkWork ()
            changed <- false

            for instruction in instructions do
                checkWork ()

                match instruction with
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) when
                    (not (mutableLocals.Contains local) || stableCompilerBorrow value)
                    && Map.tryFind local storeCounts = Some 1
                    && not (Map.containsKey local origins)
                    && not (Set.contains local ownedLocals)
                    ->
                    match origin value with
                    | Some source ->
                        origins <- Map.add local source origins
                        changed <- true
                    | None when not (mayCarryRelation Set.empty value.Type) ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None when owned value ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None -> ()
                | _ -> ()

        let mutable joinedOrigins = origins |> Map.map (fun _ source -> [ source ])
        let mutable joinedChanged = true
        let mutable inferenceDiverged = false

        let rec joinedOrigin (value: MirValue) =
            checkWork ()

            let joinedMode mode =
                let derived =
                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirView _ }
                    | Some { Kind = MirSpan _ } -> AccessOrigin Look
                    | _ when copiedRawDescriptor value -> BackingOrigin
                    | _ -> mode

                InferredBorrowOrigin.derive derived mode

            match place [] value with
            | Some source ->
                Map.tryFind source.Root joinedOrigins
                |> Option.bind (fun values ->
                    originProjectionNames source
                    |> Option.map (fun path ->
                        values
                        |> List.map (fun (boundary, mode) ->
                            { boundary with
                                Path = boundary.Path @ path },
                            joinedMode mode)))
            | None ->
                match checkedPredecessorValue blocks value with
                | Some checkedValue -> joinedOrigin checkedValue
                | None ->
                    match value.Kind with
                    | MirUnary(MirProcessArgument _, _) -> Some []
                    | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source) ->
                        joinedOrigin source
                    | MirBinary(source,
                                (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice | MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut | MirFixedArrayIndex | MirPointerOffset),
                                _)
                    | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> joinedOrigin source
                    | _ ->
                        match value with
                        | TransparentBorrow nested ->
                            joinedOrigin nested
                            |> Option.map (List.map (fun (boundary, mode) -> boundary, joinedMode mode))
                        | _ -> resolveCall value |> Option.bind joinedCallOrigins

        and joinedCallOrigins ((signature: BoundarySignature), _, relations, arguments, _) =
            checkWork ()
            let hasReceiver = signature.HasReceiver

            let boundaryOrigins boundary =
                let candidate =
                    BoundarySignature.item hasReceiver boundary arguments
                    |> Option.orElseWith (fun () ->
                        match boundary.Root, boundary.Path, hasReceiver with
                        | EnvironmentRoot, [], true -> List.tryHead arguments
                        | _ -> None)

                candidate
                |> Option.bind joinedOrigin
                |> Option.map (fun values ->
                    values
                    |> List.map (fun (source, mode) ->
                        { source with
                            Path = source.Path @ boundary.Path },
                        mode))

            let exact =
                InferredBorrowOrigin.resultOrigins signature relations
                |> List.filter (fun (target, _) -> target.Path.IsEmpty)

            if exact.IsEmpty then
                None
            else
                exact
                |> List.fold
                    (fun state (_, origin) ->
                        state
                        |> Option.bind (fun accumulated ->
                            match origin with
                            | None -> Some accumulated
                            | Some(sources, kind) ->
                                sources
                                |> List.map (fun source ->
                                    boundaryOrigins source
                                    |> Option.map (
                                        List.map (fun (place, original) ->
                                            place, InferredBorrowOrigin.through kind original)
                                    ))
                                |> List.fold (Option.map2 (@)) (Some accumulated)))
                    (Some [])
                |> Option.map (List.distinct >> List.sort)

        let mutable joinedPasses = 0

        while joinedChanged && joinedPasses <= instructions.Length do
            checkWork ()
            joinedPasses <- joinedPasses + 1
            joinedChanged <- false

            for instruction in instructions do
                checkWork ()

                match instruction with
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match joinedOrigin value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local joinedOrigins |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local joinedOrigins <> Some combined then
                            joinedOrigins <- Map.add local combined joinedOrigins
                            joinedChanged <- true
                    | None -> ()
                | _ -> ()

        if joinedChanged then
            inferenceDiverged <- true

        let mutable localFacts =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list>

        let mutable unresolvedFactLocals = Set.empty<LocalId>

        let mutable sourceFactsByLocal =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list>

        let mutable unresolvedSourceLocals = Set.empty<LocalId>

        let projectFacts
            (target: BoundaryPlace)
            (path: string list)
            (values: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list)
            =
            values
            |> List.choose (fun (nestedTarget, (source, mode)) ->
                let shared = min nestedTarget.Path.Length path.Length

                if List.take shared nestedTarget.Path <> List.take shared path then
                    None
                elif nestedTarget.Path.Length <= path.Length then
                    Some(
                        target,
                        ({ source with
                            Path = source.Path @ (path |> List.skip nestedTarget.Path.Length) },
                         mode)
                    )
                else
                    Some(
                        { target with
                            Path = target.Path @ (nestedTarget.Path |> List.skip path.Length) },
                        (source, mode)
                    ))
            |> List.distinct
            |> List.sort

        let rec facts target (value: MirValue) =
            checkWork ()

            match place [] value with
            | Some source when Set.contains source.Root unresolvedFactLocals -> None
            | Some source ->
                match Map.tryFind source.Root localFacts with
                | Some values ->
                    originProjectionNames source
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> factsCore target value
            | None -> factsCore target value

        and factsCore target (value: MirValue) =
            checkWork ()

            match resolveCall value with
            | _ when not (mayCarryRelation Set.empty value.Type) -> Some []
            | Some call -> callFacts target call
            | None ->
                match joinedOrigin value with
                | Some sources when mayCarryRelation Set.empty value.Type ->
                    Some(sources |> List.map (fun source -> target, source))
                | Some _ -> Some []
                | None when not (mayCarryRelation Set.empty value.Type) || owned value -> Some []
                | None -> factsComposite target value

        and factsComposite target (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirBinary(_, MirRetainedCallbackStart _, work) -> sourceFacts target work
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source)
            | MirBinary(source, MirPointerOffset, _) -> facts target source
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirErasedPack(_, _, nested) -> facts target nested
            | MirOpaquePack(_, nested) ->
                facts { Root = ResultRoot; Path = [] } nested
                |> Option.map (List.map (fun (_, source) -> target, source))
            | MirProduct(_, fields) ->
                fields
                |> List.fold
                    (fun state (field, nested) ->
                        state
                        |> Option.bind (fun accumulated ->
                            Map.tryFind field fieldNames
                            |> Option.bind (fun name ->
                                let target =
                                    if opaqueResultTarget target then
                                        target
                                    else
                                        { target with
                                            Path = target.Path @ [ name ] }

                                facts target nested |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                    (Some [])
            | MirFixedArrayValue values ->
                values
                |> List.fold (fun state nested -> Option.map2 (@) state (facts target nested)) (Some [])
            | MirFixedArrayRepeat(nested, _) -> facts target nested
            | MirSumCase(_, caseId, values) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    List.zip case.Fields values
                    |> List.fold
                        (fun state (field, value) ->
                            state
                            |> Option.bind (fun accumulated ->
                                facts
                                    { target with
                                        Path =
                                            target.Path
                                            @ (if case.Fields.Length = 1 then
                                                   [ case.Name ]
                                               else
                                                   [ case.Name; field.Name ]) }
                                    value
                                |> Option.map (fun nested -> accumulated @ nested)))
                        (Some []))
            | MirField(nested, field) ->
                Map.tryFind field fieldNames
                |> Option.bind (fun name ->
                    facts { Root = ResultRoot; Path = [] } nested
                    |> Option.map (projectFacts target [ name ]))
            | MirCasePayload(nested, caseId, field, _) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    let path =
                        if case.Fields.Length = 1 then
                            Some [ case.Name ]
                        else
                            Map.tryFind field fieldNames
                            |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                    path
                    |> Option.bind (fun path ->
                        facts { Root = ResultRoot; Path = [] } nested
                        |> Option.map (projectFacts target path)))
            | MirBinary(source, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice), _)
            | MirBinary(source, MirMutableSpanSplitAt, _)
            | MirBinary(source, MirMutableSpanGetDisjointMut, _)
            | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) ->
                joinedOrigin source |> Option.map (List.map (fun origin -> target, origin))
            | MirBinary(source, operation, _) when
                operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirListGetChecked
                ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ OptionSemanticRoles.payloadPath },
                        origin))
            | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ OptionSemanticRoles.payloadPath },
                        origin))
            | _ -> None

        and callFacts target ((signature: BoundarySignature), _, relations, arguments, isForeign) =
            checkWork ()
            let hasReceiver = signature.HasReceiver

            let boundaryOrigins boundary =
                let candidate =
                    BoundarySignature.item hasReceiver boundary arguments
                    |> Option.orElseWith (fun () ->
                        match boundary.Root, boundary.Path, hasReceiver with
                        | EnvironmentRoot, [], true -> List.tryHead arguments
                        | _ -> None)

                candidate
                |> Option.bind (fun argument ->
                    sourceFacts { Root = ResultRoot; Path = [] } argument
                    |> Option.map (fun values ->
                        projectFacts { Root = ResultRoot; Path = [] } boundary.Path values
                        |> List.map snd))

            let resultRelations = InferredBorrowOrigin.resultOrigins signature relations

            if resultRelations.IsEmpty then
                if isForeign then Some [] else None
            else
                resultRelations
                |> List.fold
                    (fun state (result, origin) ->
                        state
                        |> Option.bind (fun accumulated ->
                            match origin with
                            | None -> Some accumulated
                            | Some(sources, kind) ->
                                sources
                                |> List.map boundaryOrigins
                                |> List.fold
                                    (fun state mapped ->
                                        Option.map2
                                            (fun current values ->
                                                (values
                                                 |> List.map (fun (source, original) ->
                                                     { target with
                                                         Path = target.Path @ result.Path },
                                                     (source, InferredBorrowOrigin.through kind original)))
                                                @ current)
                                            state
                                            mapped)
                                    (Some accumulated)))
                    (Some [])

        and sourceFacts target (value: MirValue) =
            checkWork ()

            match place [] value with
            | Some source when Set.contains source.Root unresolvedSourceLocals -> None
            | Some source ->
                match Map.tryFind source.Root sourceFactsByLocal with
                | Some values ->
                    originProjectionNames source
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> sourceFactsCore target value
            | None -> sourceFactsCore target value

        and sourceFactsCore target (value: MirValue) =
            checkWork ()

            match resolveCall value with
            | Some call -> callFacts target call
            | None ->
                match joinedOrigin value with
                | Some sources -> Some(sources |> List.map (fun source -> target, source))
                | None when not (mayCarryRelation Set.empty value.Type) || owned value -> Some []
                | None -> sourceFactsComposite target value

        and sourceFactsComposite target (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirBinary(_, MirRetainedCallbackStart _, work) -> sourceFacts target work
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source)
            | MirBinary(source, MirPointerOffset, _) -> sourceFacts target source
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirErasedPack(_, _, nested) -> sourceFacts target nested
            | MirOpaquePack(_, nested) ->
                sourceFacts { Root = ResultRoot; Path = [] } nested
                |> Option.map (List.map (fun (_, source) -> target, source))
            | MirProduct(_, fields) ->
                fields
                |> List.fold
                    (fun state (field, nested) ->
                        state
                        |> Option.bind (fun accumulated ->
                            Map.tryFind field fieldNames
                            |> Option.bind (fun name ->
                                let target =
                                    if opaqueResultTarget target then
                                        target
                                    else
                                        { target with
                                            Path = target.Path @ [ name ] }

                                sourceFacts target nested
                                |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                    (Some [])
            | MirFixedArrayValue values ->
                values
                |> List.fold (fun state nested -> Option.map2 (@) state (sourceFacts target nested)) (Some [])
            | MirFixedArrayRepeat(nested, _) -> sourceFacts target nested
            | MirSumCase(_, caseId, values) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    List.zip case.Fields values
                    |> List.fold
                        (fun state (field, nested) ->
                            state
                            |> Option.bind (fun accumulated ->
                                sourceFacts
                                    { target with
                                        Path =
                                            target.Path
                                            @ (if case.Fields.Length = 1 then
                                                   [ case.Name ]
                                               else
                                                   [ case.Name; field.Name ]) }
                                    nested
                                |> Option.map (fun nestedFacts -> accumulated @ nestedFacts)))
                        (Some []))
            | MirField(nested, field) ->
                Map.tryFind field fieldNames
                |> Option.bind (fun name ->
                    sourceFacts { Root = ResultRoot; Path = [] } nested
                    |> Option.map (projectFacts target [ name ]))
            | MirCasePayload(nested, caseId, field, _) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    let path =
                        if case.Fields.Length = 1 then
                            Some [ case.Name ]
                        else
                            Map.tryFind field fieldNames
                            |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                    path
                    |> Option.bind (fun path ->
                        sourceFacts { Root = ResultRoot; Path = [] } nested
                        |> Option.map (projectFacts target path)))
            | MirBinary(source, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice), _)
            | MirBinary(source, MirMutableSpanSplitAt, _)
            | MirBinary(source, MirMutableSpanGetDisjointMut, _)
            | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) ->
                joinedOrigin source |> Option.map (List.map (fun origin -> target, origin))
            | MirBinary(source, operation, _) when
                operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirListGetChecked
                ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ OptionSemanticRoles.payloadPath },
                        origin))
            | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ OptionSemanticRoles.payloadPath },
                        origin))
            | _ -> None

        let mutable sourceFactsChanged = true
        let mutable sourceFactPasses = 0

        while sourceFactsChanged && sourceFactPasses <= instructions.Length do
            checkWork ()
            sourceFactPasses <- sourceFactPasses + 1
            sourceFactsChanged <- false

            for instruction in instructions do
                checkWork ()

                match instruction with
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match sourceFacts { Root = ResultRoot; Path = [] } value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local sourceFactsByLocal |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local sourceFactsByLocal <> Some combined then
                            sourceFactsByLocal <- Map.add local combined sourceFactsByLocal
                            sourceFactsChanged <- true
                    | None -> ()
                | _ -> ()

        if sourceFactsChanged then
            inferenceDiverged <- true

        let mutable sourcePoisonChanged = true

        while sourcePoisonChanged do
            checkWork ()

            let unresolved =
                instructions
                |> List.choose (function
                    | MirSnapshotLocal(local, value)
                    | MirStoreLocal(local, value) when
                        not (mutableLocals.Contains local)
                        && (sourceFacts { Root = ResultRoot; Path = [] } value).IsNone
                        ->
                        Some local
                    | _ -> None)
                |> Set.ofList
                |> Set.union unresolvedSourceLocals

            sourcePoisonChanged <- unresolved <> unresolvedSourceLocals
            unresolvedSourceLocals <- unresolved

        let mutable localFactsChanged = true
        let mutable localFactPasses = 0

        while localFactsChanged && localFactPasses <= instructions.Length do
            checkWork ()
            localFactPasses <- localFactPasses + 1
            localFactsChanged <- false

            for instruction in instructions do
                checkWork ()

                match instruction with
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match facts { Root = ResultRoot; Path = [] } value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local localFacts |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local localFacts <> Some combined then
                            localFacts <- Map.add local combined localFacts
                            localFactsChanged <- true
                    | None -> ()
                | _ -> ()

        if localFactsChanged then
            inferenceDiverged <- true

        let mutable factPoisonChanged = true

        while factPoisonChanged do
            checkWork ()

            let unresolved =
                instructions
                |> List.choose (function
                    | MirSnapshotLocal(local, value)
                    | MirStoreLocal(local, value) when
                        not (mutableLocals.Contains local)
                        && mayCarryRelation Set.empty value.Type
                        && (facts { Root = ResultRoot; Path = [] } value).IsNone
                        ->
                        Some local
                    | _ -> None)
                |> Set.ofList
                |> Set.union unresolvedFactLocals

            factPoisonChanged <- unresolved <> unresolvedFactLocals
            unresolvedFactLocals <- unresolved

        let rec changesArgument (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirPass(_, Change, _, _, _) -> true
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested) -> changesArgument nested
            | _ -> changesValue value

        and changesValue (value: MirValue) =
            checkWork ()
            let any values = values |> List.exists changesValue
            let anyArguments values = values |> List.exists changesArgument

            match value.Kind with
            | MirPass(_, Change, _, _, _) -> true
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _) -> anyArguments values
            | MirAtomicOperation(_, _, values) -> anyArguments values
            | MirIntegerNamed(_, values) -> any values
            | MirStructuredCallbackScope(_, values) -> anyArguments values
            | MirFixedArrayValue values
            | MirSumCase(_, _, values) -> any values
            | MirCallableCall(callable, values) -> changesValue callable || anyArguments values
            | MirClosedThunk(_, fields, _, _, _)
            | MirProduct(_, fields) -> fields |> List.exists (snd >> changesValue)
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _, _)
            | MirAwait nested
            | MirFixedArrayRepeat(nested, _) -> changesValue nested
            | MirBinary(left, _, right) -> changesValue left || changesValue right
            | MirScalarConstantRecipe _
            | MirConstantParameter _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant
            | MirLoadLocal _
            | MirFunctionAddress _
            | MirInterfaceMethodAddress _
            | MirScratchAllocator _
            | MirInvokeSuccess _
            | MirInvokeFailure _ -> false

        let changesTerminator =
            function
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirTryResult(value, _, _, _, _))
            | Some(MirBranch(value, _, _)) -> changesValue value
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> values |> List.exists changesArgument
            | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                changesValue callable || (values |> List.exists changesArgument)
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _))
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> changesArgument left || changesArgument right
            | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                |> List.exists changesArgument
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                changesArgument receiver || changesArgument index || changesArgument value
            | Some(MirCheckedRefCount(_, value, _, _, _)) -> changesArgument value
            | Some MirPanic
            | Some MirTrap
            | Some(MirGoto _)
            | Some MirUnreachable
            | None -> false

        let changes =
            function'.Blocks
            |> List.exists (fun block ->
                (block.Instructions
                 |> List.exists (function
                     | MirSnapshotLocal(local, value)
                     | MirStoreLocal(local, value) ->
                         // As in HIR: only a relation-carrying value stored again can
                         // replace a returned borrow's source; a scalar counter cannot.
                         (mutableLocals.Contains local
                          && mayCarryRelation Set.empty value.Type
                          && Map.tryFind local storeCounts |> Option.defaultValue 0 > 1)
                         || changesValue value
                     // A store of a value that cannot carry a borrow (a scalar
                     // element or field) cannot replace a returned borrow's source.
                     | MirStoreField(_, _, value) -> mayCarryRelation Set.empty value.Type || changesValue value
                     | MirEvaluate value -> changesValue value
                     | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                         captures |> List.exists (fun (_, mode, _, _) -> mode = Change)
                     | MirDeclareLocal _
                     | MirRegisterCleanup _
                     | MirRunCleanups _
                     | MirRetireLocal _
                     | MirStorageDead _
                     | MirStorageReclaim _
                     | MirCancellationSnapshot _
                     | MirSuspendPoint _ -> false))
                || changesTerminator block.Terminator)

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        let hasCanonicalDisjointOperation =
            function'.Blocks
            |> List.exists (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinaryFailure(_, MirMutableSpanGetDisjointMut, _, _, _, _, _, _, _, _, _)) -> true
                | _ -> false)

        let hasCanonicalDisjointRelation =
            RelationDescriptor.relations function'.Relations
            |> List.exists (function
                | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot _; Path = [] } ]) -> true
                | _ -> false)

        if
            inferenceDiverged
            || not (mayCarryRelation Set.empty function'.ResultType)
            || returned.IsEmpty
        then
            None
        else
            let result = { Root = ResultRoot; Path = [] }

            // Retention flows (CARRIED-LOAN-CONTAINERS-001): the values stored into a
            // local other than by its whole stores, through a field store, a container
            // mutator or a call whose contract retains an argument into it. A returned
            // local with such flows carries every value stored into it
            // (HirRelations.retentionFlows publishes the same summary).
            let rec rootLocal (value: MirValue) =
                match value.Kind with
                | MirLoadLocal local -> Some local
                | MirPass(_, _, _, _, nested)
                | MirField(nested, _) -> rootLocal nested
                | _ -> None

            let callFlows (signature: BoundarySignature, relations, arguments: MirValue list) =
                RelationDescriptor.retentions signature relations
                |> List.choose (fun (target, source) ->
                    Option.map2
                        (fun targetArgument sourceArgument ->
                            rootLocal targetArgument |> Option.map (fun local -> local, sourceArgument))
                        (BoundarySignature.item signature.HasReceiver target arguments)
                        (BoundarySignature.item signature.HasReceiver source arguments)
                    |> Option.flatten)

            let rec callValues (value: MirValue) =
                value :: (MirValue.children value |> List.collect callValues)

            let partialFlows =
                [ for block in function'.Blocks do
                      for instruction in block.Instructions do
                          match instruction with
                          | MirStoreField(local, _, value) -> yield local, value
                          | _ -> ()

                          for value in instructionValues instruction |> List.collect callValues do
                              match resolveCall value with
                              | Some(signature, _, relations, arguments, _) ->
                                  yield! callFlows (signature, relations, arguments)
                              | None -> ()

                      match MirFacts.mutatorRetention block.Terminator with
                      | Some call -> yield! callFlows call
                      | None ->
                          let success =
                              { Kind = MirInvokeSuccess block.Id
                                Type = builtins.Unit }

                          match block.Terminator with
                          | Some(MirInvoke _ | MirInvokeNoPanic _ | MirInvokePanic _ | MirInvokeFailurePanic _ | MirInterfaceInvoke _ | MirInterfaceInvokeNoPanic _ | MirInterfaceInvokePanic _ | MirInterfaceInvokeFailurePanic _ | MirCallableInvoke _) ->
                              match resolveCall success with
                              | Some(signature, _, relations, arguments, _) ->
                                  yield! callFlows (signature, relations, arguments)
                              | None -> ()
                          | _ -> () ]

            let retainedLocals = partialFlows |> List.map fst |> Set.ofList

            let rec returnedLocal (value: MirValue) =
                match value.Kind with
                | MirLoadLocal local when retainedLocals.Contains local -> Some local
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> returnedLocal nested
                | _ -> None

            let returnedFacts (value: MirValue) =
                match returnedLocal value with
                | Some local ->
                    let wholeStores =
                        instructions
                        |> List.choose (function
                            | MirSnapshotLocal(stored, value)
                            | MirStoreLocal(stored, value) when stored = local -> Some value
                            | _ -> None)

                    wholeStores @ (partialFlows |> List.filter (fst >> (=) local) |> List.map snd)
                    |> List.map (facts result)
                    |> List.fold (Option.map2 (@)) (Some [])
                | None -> facts result value

            let resolved = returned |> List.map returnedFacts

            if
                resolved |> List.forall Option.isNone
                || (not allowPartial && resolved |> List.exists Option.isNone)
            then
                None
            else
                let inferredFacts = resolved |> List.choose id |> List.collect id |> List.distinct

                let rec boundaryType typeId path =
                    checkWork ()

                    match path, Map.tryFind typeId typeDefinitions with
                    | [], _ -> Some typeId
                    | name :: rest, Some definition ->
                        match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                        | Some field -> boundaryType field.Type rest
                        | None ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                            |> Option.bind (fun case ->
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    boundaryType case.Fields.Head.Type fieldRest
                                | _ -> boundaryType case.Fields.Head.Type rest)
                    | _ -> None

                let rec addressBacked visiting typeId =
                    checkWork ()

                    typeId = builtins.StringView
                    || (not (Set.contains typeId visiting)
                        && match Map.tryFind typeId typeDefinitions with
                           | Some definition ->
                               match definition.Kind with
                               | MirSpan _
                               | MirMutableSpan _ -> true
                               | MirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer),
                                               _)
                               | MirOpaque _ -> true
                               | MirOwnedArray payload -> addressBacked (Set.add typeId visiting) payload
                               | _ -> false
                           | None ->
                               Map.tryFind typeId fixedArrays
                               |> Option.exists (fun array ->
                                   match Map.tryFind array.ElementTypeId typeDefinitions with
                                   | Some { Kind = MirMutView _ } -> true
                                   | _ -> addressBacked (Set.add typeId visiting) array.ElementTypeId))

                let targetIsAddressBacked target =
                    target.Root = ResultRoot
                    && (boundaryType function'.ResultType target.Path
                        |> Option.exists (addressBacked Set.empty))

                let exclusiveAdmitted =
                    InferredBorrowOrigin.exclusiveAdmitted
                        changes
                        ((function'.ConcurrencyPrimitive
                          |> Option.exists Concurrency.permitsChangedExclusiveReturn)
                         || (hasCanonicalDisjointOperation && hasCanonicalDisjointRelation))

                let inferred =
                    InferredBorrowOrigin.inferredRelations
                        exclusiveAdmitted
                        targetIsAddressBacked
                        (fun target ->
                            boundaryType function'.ResultType target.Path
                            |> Option.exists (mayCarryRelation Set.empty))
                        result
                        inferredFacts

                inferred

    let inferWithWork
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (mutableLocals: Set<LocalId>)
        resolveCall
        allowPartial
        (function': MirFunction)
        =
        checkWork ()

        let blocks =
            function'.Blocks |> mapWithWork checkWork (fun block -> block.Id, block)

        let catalog = catalogWithWork checkWork builtins typeDefinitions fixedArrays

        inferFrom
            checkWork
            catalog
            builtins
            typeDefinitions
            fixedArrays
            mutableLocals
            resolveCall
            allowPartial
            function'
            blocks

    // One function against a catalog it did not build: the catalog's facts are charged once
    // to the catalog, here nothing (checkWork is ignore, as in `infer`).
    let internal inferWithCatalog
        (catalog: RelationInferenceCatalog)
        builtins
        typeDefinitions
        fixedArrays
        mutableLocals
        resolveCall
        allowPartial
        (function': MirFunction)
        =
        let blocks = function'.Blocks |> mapWithWork ignore (fun block -> block.Id, block)

        inferFrom
            ignore
            catalog
            builtins
            typeDefinitions
            fixedArrays
            mutableLocals
            resolveCall
            allowPartial
            function'
            blocks

    let infer builtins typeDefinitions fixedArrays mutableLocals resolveCall allowPartial function' =
        inferWithWork ignore builtins typeDefinitions fixedArrays mutableLocals resolveCall allowPartial function'

    let internal inferMaterializedRelationsWithWork
        (checkWork: unit -> unit)
        builtins
        typeDefinitions
        (body: UncheckedMir)
        (materialized: MirFunction list)
        =
        let maxNodes = 16384
        let maxEdges = 65536
        let maxDequeues = 1048576
        let maxValueVisits = 1048576

        // A function whose relations state its result is pinned; retention alone does
        // not describe the result, so it leaves the result to be inferred again.
        let pinned =
            materialized
            |> List.choose (fun function' ->
                if
                    RelationDescriptor.relations function'.Relations
                    |> List.forall RelationDescriptor.isRetention
                then
                    None
                else
                    Some function'.FunctionId)
            |> Set.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, method')))
            |> Map.ofList

        let importedFunctions =
            body.ImportedFunctions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        if materialized.Length > maxNodes then
            Error "MIR062 materialized relation graph exceeds the bounded inference budget"
        else
            let current = Dictionary<FunctionId, MirFunction>()
            let materializedIds = HashSet<FunctionId>()

            materialized
            |> List.iter (fun function' ->
                current[function'.FunctionId] <- function'
                materializedIds.Add function'.FunctionId |> ignore)

            let dependents = Dictionary<FunctionId, ResizeArray<FunctionId>>()
            let mutable edgeCount = 0
            let mutable valueVisits = 0
            let mutable graphProblem = None

            let collectValue (targets: HashSet<FunctionId>) (root: MirValue) =
                let pending = Stack<MirValue>()
                pending.Push root

                while pending.Count > 0 && graphProblem.IsNone do
                    checkWork ()
                    let value = pending.Pop()
                    valueVisits <- valueVisits + 1

                    if valueVisits > maxValueVisits then
                        graphProblem <- Some "MIR062 materialized relation graph exceeds the bounded inference budget"
                    else
                        let push values = values |> List.iter pending.Push

                        match value.Kind with
                        | MirCall(target, arguments) ->
                            if materializedIds.Contains target then
                                targets.Add target |> ignore

                            push arguments
                        | MirInterfaceCall(_, _, _, arguments, _)
                        | MirAtomicOperation(_, _, arguments)
                        | MirIntegerNamed(_, arguments)
                        | MirFixedArrayValue arguments
                        | MirSumCase(_, _, arguments) -> push arguments
                        | MirCallableCall(callable, arguments) -> push (callable :: arguments)
                        | MirClosedThunk(_, captures, _, _, _)
                        | MirProduct(_, captures) -> captures |> List.map snd |> push
                        | MirTransfer(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirUnary(_, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _)
                        | MirAwait nested
                        | MirFixedArrayRepeat(nested, _) -> pending.Push nested
                        | MirBinary(left, _, right) -> push [ left; right ]
                        | _ -> ()

            let collectTerminator (targets: HashSet<FunctionId>) =
                function
                | Some(MirInvoke(target, arguments, _, _))
                | Some(MirInvokeNoPanic(target, arguments, _))
                | Some(MirInvokePanic(target, arguments, _, _))
                | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                    if materializedIds.Contains target then
                        targets.Add target |> ignore

                    arguments |> List.iter (collectValue targets)
                | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _))
                | Some(MirBoxCreate(_, _, arguments, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> arguments |> List.iter (collectValue targets)
                | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                    (callable :: arguments) |> List.iter (collectValue targets)
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirBranch(value, _, _))
                | Some(MirTryResult(value, _, _, _, _)) -> collectValue targets value
                | Some(MirListReserve(left, right, _, _))
                | Some(MirSystemListReserve(left, right, _, _))
                | Some(MirSmallListAdd(left, right, _, _))
                | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                    collectValue targets left
                    collectValue targets right
                | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                    [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                    |> List.iter (collectValue targets)
                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                    collectValue targets receiver
                    collectValue targets index
                    collectValue targets value
                | Some(MirCheckedRefCount(_, value, _, _, _)) -> collectValue targets value
                | _ -> ()

            materialized
            |> List.iter (fun function' ->
                if not (pinned.Contains function'.FunctionId) then
                    let targets = HashSet<FunctionId>()

                    function'.Blocks
                    |> List.iter (fun block ->
                        block.Instructions
                        |> List.iter (function
                            | MirSnapshotLocal(_, value)
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> collectValue targets value
                            | _ -> ())

                        collectTerminator targets block.Terminator)

                    edgeCount <- edgeCount + targets.Count

                    targets
                    |> Seq.iter (fun target ->
                        let values =
                            match dependents.TryGetValue target with
                            | true, values -> values
                            | _ ->
                                let values = ResizeArray<FunctionId>()
                                dependents[target] <- values
                                values

                        values.Add function'.FunctionId))

            match graphProblem with
            | Some problem -> Error problem
            | None when edgeCount > maxEdges ->
                Error "MIR062 materialized relation graph exceeds the bounded inference budget"
            | None ->
                let bodyFunctions =
                    body.Functions
                    |> mapWithWork checkWork (fun function' -> function'.FunctionId, function')

                let fixedArrays =
                    body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array)

                let callableRelations =
                    MirFacts.callableCallRelationsFor builtins typeDefinitions fixedArrays

                let inferOne (function': MirFunction) =
                    let blocks =
                        function'.Blocks |> mapWithWork checkWork (fun block -> block.Id, block)

                    let call target arguments =
                        match current.TryGetValue target with
                        | true, callee ->
                            Some(functionSignature callee, callee.ResultType, callee.Relations, arguments, false)
                        | _ ->
                            Map.tryFind target bodyFunctions
                            |> Option.map (fun callee ->
                                functionSignature callee, callee.ResultType, callee.Relations, arguments, false)
                            |> Option.orElseWith (fun () ->
                                Map.tryFind target importedFunctions
                                |> Option.map (fun callee ->
                                    importedSignature callee,
                                    callee.ResultType,
                                    callee.Relations,
                                    arguments,
                                    callee.Ffi.IsSome))

                    let interfaceCall interfaceId target arguments =
                        match Map.tryFind target interfaceMethods with
                        | Some(owner, method') when owner = interfaceId ->
                            Some(
                                interfaceMethodSignature method',
                                method'.ResultType,
                                method'.Relations,
                                arguments,
                                false
                            )
                        | _ -> None

                    // A call through a callable value reads its contract at the use (EL1);
                    // the callable is the receiver argument that backs its environment.
                    let callableCall (callable: MirValue) arguments =
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun (definition: MirTypeDefinition) ->
                            match definition.Kind with
                            | MirCallable contract ->
                                Some(
                                    callableReceiverSignature contract,
                                    contract.ResultType,
                                    callableRelations contract,
                                    callable :: arguments,
                                    false
                                )
                            | _ -> None)

                    let terminatorCall =
                        function
                        | Some(MirInvoke(target, arguments, _, _))
                        | Some(MirInvokeNoPanic(target, arguments, _))
                        | Some(MirInvokePanic(target, arguments, _, _))
                        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> call target arguments
                        | Some(MirInterfaceInvoke(_, interfaceId, target, arguments, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, interfaceId, target, arguments, _, _))
                        | Some(MirInterfaceInvokePanic(_, interfaceId, target, arguments, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, interfaceId, target, arguments, _, _, _, _)) ->
                            interfaceCall interfaceId target arguments
                        | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> callableCall callable arguments
                        | _ -> None

                    let resolveCall (value: MirValue) =
                        match value.Kind with
                        | MirCallableCall(callable, arguments) -> callableCall callable arguments
                        | MirCall(target, arguments) -> call target arguments
                        | MirInterfaceCall(_, interfaceId, target, arguments, _) ->
                            interfaceCall interfaceId target arguments
                        | MirInvokeSuccess predecessor ->
                            Map.tryFind predecessor blocks
                            |> Option.bind (fun block ->
                                terminatorCall block.Terminator
                                |> Option.orElseWith (fun () ->
                                    initializationDescriptor typeDefinitions block.Terminator
                                    |> Option.bind (fun (arrayType, target, captures, _) ->
                                        call target captures
                                        |> Option.map (fun (receiver, _, relations, arguments, _) ->
                                            receiver, arrayType, relations, arguments, false))))
                        | _ -> None

                    let mutableLocals =
                        function'.Blocks
                        |> instructionsWithWork checkWork
                        |> Seq.choose (function
                            | MirDeclareLocal(local, true, _) -> Some local
                            | _ -> None)
                        |> Set.ofSeq

                    inferWithWork
                        checkWork
                        builtins
                        typeDefinitions
                        fixedArrays
                        mutableLocals
                        resolveCall
                        true
                        function'
                    // The body's published retention (HIR's inference) stays beside the
                    // re-inferred result relations.
                    |> Option.bind (fun inferred ->
                        RelationDescriptor.relations function'.Relations
                        |> List.filter RelationDescriptor.isRetention
                        |> List.append inferred
                        |> RelationDescriptor.create
                        |> Result.toOption)
                    |> Option.map (fun relations -> { function' with Relations = relations })
                    |> Option.defaultValue function'

                let queue = Queue<FunctionId>()
                let queued = HashSet<FunctionId>()

                let enqueue functionId =
                    if not (pinned.Contains functionId) && queued.Add functionId then
                        queue.Enqueue functionId

                materialized |> List.iter (_.FunctionId >> enqueue)

                let mutable dequeues = 0

                while queue.Count > 0 && dequeues < maxDequeues do
                    checkWork ()
                    let functionId = queue.Dequeue()
                    queued.Remove functionId |> ignore
                    dequeues <- dequeues + 1
                    let function' = current[functionId]
                    let inferred = inferOne function'

                    if inferred.Relations <> function'.Relations then
                        current[functionId] <- inferred

                        match dependents.TryGetValue functionId with
                        | true, values -> values |> Seq.iter enqueue
                        | _ -> ()

                if queue.Count > 0 then
                    Error "MIR062 materialized relation inference did not converge within its bounded budget"
                else
                    materialized |> List.map (fun function' -> current[function'.FunctionId]) |> Ok

    let internal inferMaterializedRelations builtins types body materialized =
        inferMaterializedRelationsWithWork ignore builtins types body materialized
