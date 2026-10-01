// What this file is:
// MirRelationInference owns boundary relation inference.
// What it does:
// Infers one body's result relations and retention from its MIR, against the contracts
// its caller supplies (the summary scheduler's P3 and the export check's P6).
// Why and how:
// Local origin propagation computes relation closure within one body; the summary
// scheduler (MirSummaryScheduler) owns the call-graph fixed point. The type-catalog facts inference reads (RelationInferenceCatalog) depend only on the type definitions, so a caller that verifies many functions against one catalog builds them once.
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
      AllocationBackedTypes: Set<TypeId>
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
          AllocationBackedTypes = allocationBackedTypes checkWork typeDefinitions fixedArrays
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

    // The local at the root of a place argument: a load, a pass of it, a field or an
    // element of it.
    let rec private rootLocal (value: MirValue) =
        match value.Kind with
        | MirLoadLocal local -> Some local
        | MirPass(_, _, _, _, nested)
        | MirField(nested, _)
        | MirBinary(nested, MirFixedArrayIndex, _) -> rootLocal nested
        | _ -> None

    // Retention flows (CARRIED-LOAN-CONTAINERS-001, BA8): the values a body stores into
    // a local other than by the local's whole stores, as (root local, stored value):
    // field stores, container mutators (MirFacts.mutatorRetention) and calls whose
    // contract retains an argument into another (RelationDescriptor.retentions).
    let private partialRetentionFlows
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        resolveCall
        (function': MirFunction)
        =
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

        // An element assignment lowers the element's address into a MutView local and
        // stores through it (MirLowering, field assignment): the store lands in the
        // array's root local, as HIR's element assignment named it.
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let elementRoots =
            [ for block in function'.Blocks do
                  for instruction in block.Instructions do
                      match instruction with
                      | MirStoreLocal(local, stored) ->
                          match MirFacts.checkedPredecessorValue blocks stored |> Option.defaultValue stored with
                          | { Kind = MirBinary(_, MirFixedArrayIndex, _) } as address when
                              (match Map.tryFind address.Type typeDefinitions with
                               | Some { Kind = MirMutView _ } -> true
                               | _ -> false)
                              ->
                              match rootLocal address with
                              | Some root -> yield local, root
                              | None -> ()
                          | _ -> ()
                      | _ -> () ]
            |> Map.ofList

        // A nested element's address derives from its enclosing element's address local.
        let rec elementRoot visited local =
            match Map.tryFind local elementRoots with
            | Some root when not (Set.contains root visited) -> elementRoot (Set.add local visited) root
            | _ -> local

        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  match instruction with
                  | MirStoreField(local, _, value) -> yield elementRoot Set.empty local, value
                  | _ -> ()

                  for value in MirInstruction.values instruction |> List.collect callValues do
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

    /// A body's retention (BA8), inferred for its contract: a Change parameter keeps
    /// the Take and Look inputs (not write tokens) whose values, or values derived from
    /// them, the body stores into its storage. A value moved between Change parameters
    /// is never a source, and a view of a parameter's own storage derives from no input:
    /// the loan check verifies every store against the contract (SEM351).
    /// `canHold` says whether a type's values can carry a borrow or a callable.
    let internal inferRetentions
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (canHold: TypeId -> bool)
        resolveCall
        (function': MirFunction)
        =
        let parameters =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                parameter.LocalId,
                ({ Root = BoundarySignature.indexRoot function'.HasReceiver index
                   Path = [] },
                 parameter))
            |> Map.ofList

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let wholeStores =
            [ for block in function'.Blocks do
                  for instruction in block.Instructions do
                      match instruction with
                      | MirSnapshotLocal(local, value)
                      | MirStoreLocal(local, value) -> yield local, value
                      | _ -> () ]

        let flows =
            wholeStores
            @ partialRetentionFlows builtins typeDefinitions resolveCall function'

        let mutable derived = Map.empty<LocalId, Set<BoundaryPlace>>

        let rec inputs (value: MirValue) =
            if not (canHold value.Type) then
                Set.empty
            else
                match value.Kind with
                | MirLoadLocal local ->
                    match Map.tryFind local parameters with
                    | Some(root, parameter) when
                        parameter.Mode = Take
                        || (parameter.Mode = Look
                            && not (MirParameterPassing.writeToken typeDefinitions parameter.Type))
                        ->
                        Set.singleton root
                    | Some _ -> Set.empty
                    | None -> Map.tryFind local derived |> Option.defaultValue Set.empty
                // A call's result derives from the arguments of the invoke it names.
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.map (fun block ->
                        MirTerminator.blockValues block.Terminator |> List.map inputs |> Set.unionMany)
                    |> Option.defaultValue Set.empty
                | _ -> MirValue.children value |> List.map inputs |> Set.unionMany

        let mutable changed = true

        while changed do
            changed <- false

            for local, value in flows do
                if not (Map.containsKey local parameters) then
                    let current = Map.tryFind local derived |> Option.defaultValue Set.empty
                    let next = Set.union current (inputs value)

                    if next <> current then
                        derived <- Map.add local next derived
                        changed <- true

        flows
        |> List.collect (fun (local, value) ->
            match Map.tryFind local parameters with
            | Some(root, parameter) when parameter.Mode = Change && canHold parameter.Type ->
                inputs value
                |> Set.remove root
                |> Set.toList
                |> List.map (fun source -> root, source)
            | _ -> [])
        |> List.groupBy fst
        |> List.map (fun (root, pairs) -> BackedBy(root, pairs |> List.map snd |> List.distinct |> List.sort))

    let private inferFrom
        (checkWork: unit -> unit)
        (catalog: RelationInferenceCatalog)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (mutableLocals: Set<LocalId>)
        resolveCall
        resolveOwnerBacking
        allowPartial
        (function': MirFunction)
        (blocks: Map<BlockId, MirBlock>)
        =
        let relationTypes = catalog.RelationTypes
        let viewTypes = catalog.ViewTypes

        let mayCarryRelation _ typeId =
            typeId = builtins.StringView
            || relationTypes.Contains typeId
            || catalog.AllocationBackedTypes.Contains typeId

        // A call whose contract describes no result fact leaves a result independent when
        // its type is allocation-backed but holds no view: only a body's inference states
        // that backing, and a template application, an interface slot or a callable type
        // that cannot state it reads as it did before allocation backing existed (its
        // callers' assumption is G10B's).
        let undescribedIndependent resultType =
            resultType <> builtins.StringView && not (relationTypes.Contains resultType)

        // Initialized storage owners have two independent contracts at one MIR
        // result: the initializer's callable contract and the constructor's
        // StorageDestination backing. Keep both in their own parameter spaces.
        let relationCall value =
            let calls = [ resolveCall value; resolveOwnerBacking value ] |> List.choose id

            match calls with
            | [] -> None
            | (signature, resultType, relations, arguments, isForeign) :: additional ->
                Some(signature, resultType, relations, arguments, isForeign, additional)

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

        let operationBacking (value: MirValue) =
            let value = checkedPredecessorValue blocks value |> Option.defaultValue value

            MirOperation.valueClassification typeDefinitions value
            |> Option.bind (fun usage ->
                usage.Classification.Backing
                |> Option.map (fun backing -> usage.Operand, backing))

        let operationBackingTarget target value =
            operationBacking value
            |> Option.map (fun (_, backing) ->
                let path =
                    match backing.ResultPath with
                    | DirectOperationResult -> []
                    | OptionPayloadOperationResult -> OptionSemanticRoles.payloadPath

                { target with
                    Path = target.Path @ path })
            |> Option.defaultValue target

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

        // A boundary path as a caller can name it: it stops at an owner (an opaque type),
        // as `place` stops at one, because an owner's storage is not a boundary path
        // (HirRelations' publicPath, moved).
        let rec publicPath typeId path =
            checkWork ()

            match path, Map.tryFind typeId typeDefinitions with
            | [], _ -> []
            | _, Some { Kind = MirOpaque _ } -> []
            | name :: rest, Some definition ->
                match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                | Some field -> name :: publicPath field.Type rest
                | None ->
                    match
                        definition.Cases
                        |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                    with
                    | Some case ->
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                            name :: fieldName :: publicPath case.Fields.Head.Type fieldRest
                        | _ -> name :: publicPath case.Fields.Head.Type rest
                    | None -> path
            | _ -> path

        // A source extended by a callee's boundary path. A source cut at an owner is the
        // whole owner, so a callee path below it is dropped: appending it would name a
        // path the owner lacks (Std.Sync GetOrInit read `self.Ready` through
        // `self.Value.State`), or, by a coincident name, a narrower one than was lent.
        let extendSource (source: BoundaryPlace) (path: string list) =
            if path.IsEmpty then
                source
            else
                let whole = source.Path @ path

                match BoundarySignature.item function'.HasReceiver source function'.Parameters with
                | Some parameter ->
                    { source with
                        Path = publicPath parameter.Type whole }
                | None -> { source with Path = whole }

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
                match operationBacking value with
                | Some _ -> BackingOrigin
                | None ->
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
                    | MirUnary(_, source) when operationBacking value |> Option.isSome ->
                        origin source
                        |> Option.bind (fun (boundary, mode) ->
                            originMode value mode |> Option.map (fun mode -> boundary, mode))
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
                            relationCall value |> Option.bind callOrigin
                        | _ -> None

        and callOrigin ((signature: BoundarySignature), _, relations, arguments, _, _) =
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
                    extendSource place boundary.Path, InferredBorrowOrigin.through kind mode)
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

        let partialFlows =
            partialRetentionFlows builtins typeDefinitions resolveCall function'

        // A `var` stored once stands for its value only while nothing writes it in place:
        // a Change pass or capture, a field or element store, or a call's retention into
        // it adds values its one store does not name (BA8). A parameter is never one: its
        // entry value has no store.
        let writtenInPlace =
            let rec changed (value: MirValue) =
                [ match value.Kind with
                  | MirPass(_, Change, _, _, nested) -> yield! rootLocal nested |> Option.toList
                  | _ -> ()
                  for child in MirValue.children value do
                      yield! changed child ]

            [ for block in function'.Blocks do
                  for instruction in block.Instructions do
                      match instruction with
                      | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                          for local, mode, _, _ in captures do
                              if mode = Change then
                                  yield local
                      | _ -> ()

                      yield! MirInstruction.values instruction |> List.collect changed

                  yield! MirTerminator.blockValues block.Terminator |> List.collect changed ]
            @ (partialFlows |> List.map fst)
            |> Set.ofList

        let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

        // A reassigned parameter holds its entry value or any value stored to it: its
        // one store never stands for it (localFlowFacts joins the entry value).
        let localFlows =
            (instructions
             |> List.choose MirInstruction.wholeDefinition
             |> List.filter (fun (local, _) -> writtenInPlace.Contains local || parameterLocals.Contains local))
            @ partialFlows
            |> List.groupBy fst
            |> List.map (fun (local, flows) -> local, List.map snd flows)
            |> Map.ofList

        let singleStore local =
            not (mutableLocals.Contains local)
            || (Map.tryFind local storeCounts = Some 1
                && not (parameterLocals.Contains local)
                && not (writtenInPlace.Contains local))

        let mutable changed = true

        while changed do
            checkWork ()
            changed <- false

            for instruction in instructions do
                checkWork ()

                match instruction with
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) when
                    Map.tryFind local storeCounts = Some 1
                    && not (parameterLocals.Contains local)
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

        let joinedMode (value: MirValue) mode =
            let derived =
                match operationBacking value with
                | Some _ -> BackingOrigin
                | None ->
                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirView _ }
                    | Some { Kind = MirSpan _ } -> AccessOrigin Look
                    | _ when copiedRawDescriptor value -> BackingOrigin
                    | _ -> mode

            InferredBorrowOrigin.derive derived mode

        let rec joinedOrigin (value: MirValue) =
            checkWork ()

            // As `origin` reads them: a view of a Take input's own storage has no origin
            // (BA1, InferredBorrowOrigin.deriveStorageView), so the return is left to the
            // loan check (SEM351); every other origin derives by `joinedMode`.
            let joinedModes origins =
                let storageView =
                    match value.Kind with
                    | MirUnary((MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirSmallListAsSpan | MirSmallListAsMutableSpan | MirOwnedArrayAsPointer | MirListIntoIter | MirSmallListIntoIter),
                               _) -> true
                    | _ -> false

                if storageView && origins |> List.exists (snd >> (=) (AccessOrigin Take)) then
                    None
                else
                    Some(origins |> List.map (fun (boundary, mode) -> boundary, joinedMode value mode))

            match place [] value with
            | Some source ->
                Map.tryFind source.Root joinedOrigins
                |> Option.bind (fun values ->
                    originProjectionNames source
                    |> Option.bind (fun path ->
                        values
                        |> List.map (fun (boundary, mode) ->
                            { boundary with
                                Path = boundary.Path @ path },
                            mode)
                        |> joinedModes))
            | None ->
                match checkedPredecessorValue blocks value with
                | Some checkedValue -> joinedOrigin checkedValue
                | None ->
                    match value.Kind with
                    | MirUnary(MirProcessArgument _, _) -> Some []
                    | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret), source) ->
                        joinedOrigin source
                    | MirUnary(_, source) when operationBacking value |> Option.isSome ->
                        joinedOrigin source |> Option.bind joinedModes
                    | MirBinary(source,
                                (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice | MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut | MirFixedArrayIndex | MirPointerOffset),
                                _)
                    | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> joinedOrigin source
                    | _ ->
                        match value with
                        | TransparentBorrow nested -> joinedOrigin nested |> Option.bind joinedModes
                        | _ -> joinedCallValueOrigin value

        and joinedCallValueOrigin (value: MirValue) =
            relationCall value
            |> Option.bind (fun (signature, resultType, relations, arguments, isForeign, additional) ->
                let calls = (signature, resultType, relations, arguments, isForeign) :: additional

                let carriesFacts ((signature: BoundarySignature), _, relations, _, _) =
                    not (InferredBorrowOrigin.resultOrigins signature relations).IsEmpty

                let calls = List.filter carriesFacts calls

                if calls.IsEmpty then
                    None
                else
                    calls
                    |> List.fold
                        (fun state call ->
                            state
                            |> Option.bind (fun accumulated ->
                                joinedCallOrigins call |> Option.map (fun origins -> accumulated @ origins)))
                        (Some []))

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
                    |> List.map (fun (source, mode) -> extendSource source boundary.Path, mode))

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
                | MirStoreLocal(local, value) when singleStore local ->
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
                    Some(target, (extendSource source (path |> List.skip nestedTarget.Path.Length), mode))
                else
                    Some(
                        { target with
                            Path = target.Path @ (nestedTarget.Path |> List.skip path.Length) },
                        (source, mode)
                    ))
            |> List.distinct
            |> List.sort

        // A changed local carries its whole stores and retained values even when it
        // is nested in a result or passed through a helper. Both readers share the
        // recursion guard: a cyclic or unknown flow remains unresolved, never Owned.
        let readingLocalFlows = HashSet<LocalId>()

        let localFlowFacts read core target (source: Place) =
            if not (readingLocalFlows.Add source.Root) then
                None
            else
                try
                    let root = { Root = ResultRoot; Path = [] }

                    let entry =
                        function'.Parameters
                        |> List.tryFind (fun parameter -> parameter.LocalId = source.Root)
                        |> Option.map (fun parameter ->
                            core
                                root
                                { Kind = MirLoadLocal parameter.LocalId
                                  Type = parameter.Type })
                        |> Option.defaultValue (Some [])

                    localFlows[source.Root]
                    |> List.map (read root)
                    |> List.fold (Option.map2 (@)) entry
                    |> Option.map (
                        List.map (fun (nested, origin) ->
                            { target with
                                Path = target.Path @ nested.Path },
                            origin)
                    )
                finally
                    readingLocalFlows.Remove source.Root |> ignore

        // A read of a whole local: the local itself, or a wrapper `place` looks through
        // that keeps its type, such as the move a MoveOnly local is returned and stored
        // through (MirTransfer). A view of the local's storage changes the type and reads
        // the local's own place instead.
        let rec readsWholeLocal root (value: MirValue) =
            value.Kind = MirLoadLocal root
            || (place [] value = Some { Root = root; Projections = [] }
                && match MirValue.children value with
                   | [ nested ] -> nested.Type = value.Type && readsWholeLocal root nested
                   | _ -> false)

        let rec facts target (value: MirValue) =
            checkWork ()

            match place [] value with
            | Some source when Set.contains source.Root unresolvedFactLocals -> None
            | Some source when readsWholeLocal source.Root value && Map.containsKey source.Root localFlows ->
                localFlowFacts facts factsCore target source
            | Some source ->
                match Map.tryFind source.Root localFacts with
                | Some values ->
                    originProjectionNames source
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> factsCore target value
            | None -> factsCore target value

        and factsCore target (value: MirValue) =
            checkWork ()

            match relationCall value with
            | Some(signature, _, relations, _, _, additional) when
                not (mayCarryRelation Set.empty value.Type)
                && (InferredBorrowOrigin.resultOrigins signature relations |> List.isEmpty)
                && (additional
                    |> List.forall (fun (signature, _, relations, _, _) ->
                        InferredBorrowOrigin.resultOrigins signature relations |> List.isEmpty))
                ->
                Some []
            | Some call -> callFacts target call
            | None ->
                match joinedOrigin value with
                | Some sources when mayCarryRelation Set.empty value.Type ->
                    let target = operationBackingTarget target value
                    Some(sources |> List.map (fun source -> target, source))
                | Some _ -> Some []
                | None ->
                    match operationBacking value with
                    | Some(source, backing) when backing.PreservePayloadDependencies ->
                        operationFacts target value source
                    | _ when not (mayCarryRelation Set.empty value.Type) || owned value -> Some []
                    | _ -> factsComposite target value

        and operationFacts target value source =
            facts { Root = ResultRoot; Path = [] } source
            |> Option.map (
                List.map (fun (nested, origin) ->
                    let result = operationBackingTarget target value

                    { result with
                        Path = result.Path @ nested.Path },
                    origin)
            )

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

        and callFacts target ((signature: BoundarySignature), resultType, relations, arguments, isForeign, additional) =
            checkWork ()

            let calls = (signature, resultType, relations, arguments, isForeign) :: additional

            let boundaryOrigins kind (signature: BoundarySignature) arguments boundary =
                let candidate =
                    BoundarySignature.item signature.HasReceiver boundary arguments
                    |> Option.orElseWith (fun () ->
                        match boundary.Root, boundary.Path, signature.HasReceiver with
                        | EnvironmentRoot, [], true -> List.tryHead arguments
                        | _ -> None)

                candidate
                |> Option.bind (fun argument ->
                    // A Take carries the supplied value's dependencies; a lending
                    // source names the argument itself, including allocator inputs.
                    let read = if kind = TransferOrigin then facts else sourceFacts

                    read { Root = ResultRoot; Path = [] } argument
                    |> Option.map (fun values ->
                        projectFacts { Root = ResultRoot; Path = [] } boundary.Path values
                        |> List.map snd))

            let resultRelations =
                calls
                |> List.collect (fun (signature, _, relations, arguments, _) ->
                    InferredBorrowOrigin.resultOrigins signature relations
                    |> List.map (fun (result, origin) -> signature, arguments, result, origin))

            if resultRelations.IsEmpty then
                if isForeign || undescribedIndependent resultType then
                    Some []
                else
                    None
            else
                resultRelations
                |> List.fold
                    (fun state (signature, arguments, result, origin) ->
                        state
                        |> Option.bind (fun accumulated ->
                            match origin with
                            | None -> Some accumulated
                            | Some(sources, kind) ->
                                sources
                                |> List.map (boundaryOrigins kind signature arguments)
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
            | Some source when readsWholeLocal source.Root value && Map.containsKey source.Root localFlows ->
                localFlowFacts sourceFacts sourceFactsCore target source
            | Some source ->
                match Map.tryFind source.Root sourceFactsByLocal with
                | Some values ->
                    originProjectionNames source
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> sourceFactsCore target value
            | None -> sourceFactsCore target value

        and sourceFactsCore target (value: MirValue) =
            checkWork ()

            match relationCall value with
            | Some call -> callFacts target call
            | None ->
                match joinedOrigin value with
                | Some sources ->
                    let target = operationBackingTarget target value
                    Some(sources |> List.map (fun source -> target, source))
                | None ->
                    match operationBacking value with
                    | Some(source, backing) when backing.PreservePayloadDependencies ->
                        operationFacts target value source
                    | _ when not (mayCarryRelation Set.empty value.Type) || owned value -> Some []
                    | _ -> sourceFactsComposite target value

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
                | MirStoreLocal(local, value) when singleStore local ->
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
                        singleStore local && (sourceFacts { Root = ResultRoot; Path = [] } value).IsNone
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
                | MirStoreLocal(local, value) when singleStore local ->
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
                        singleStore local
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
                     | MirReserveArgument _
                     | MirReleaseArgument _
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

            let resolved = returned |> List.map (facts result)

            if
                resolved |> List.forall Option.isNone
                || (not allowPartial && resolved |> List.exists Option.isNone)
            then
                None
            else
                // A result path as a caller can name it: it stops at an owner, however the
                // body built the value (through a local, a field store or a constructor), as
                // HIR's normalizePlace cut every target (publicPath).
                let inferredFacts =
                    resolved
                    |> List.choose id
                    |> List.collect id
                    |> List.map (fun (target, origin) ->
                        (if target.Root = ResultRoot then
                             { target with
                                 Path = publicPath function'.ResultType target.Path }
                         else
                             target),
                        origin)
                    |> List.distinct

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
                               | MirView _
                               | MirMutView _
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
            (fun _ -> None)
            allowPartial
            function'
            blocks

    // One function against a catalog it did not build: the catalog's facts are charged once
    // to the catalog, here nothing (checkWork is ignore, as in `infer`).
    let internal inferWithCatalogAndOwnerBacking
        (catalog: RelationInferenceCatalog)
        builtins
        typeDefinitions
        fixedArrays
        mutableLocals
        resolveCall
        resolveOwnerBacking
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
            resolveOwnerBacking
            allowPartial
            function'
            blocks

    let internal inferWithCatalog
        catalog
        builtins
        typeDefinitions
        fixedArrays
        mutableLocals
        resolveCall
        allowPartial
        function'
        =
        inferWithCatalogAndOwnerBacking
            catalog
            builtins
            typeDefinitions
            fixedArrays
            mutableLocals
            resolveCall
            (fun _ -> None)
            allowPartial
            function'

    let infer builtins typeDefinitions fixedArrays mutableLocals resolveCall allowPartial function' =
        inferWithWork ignore builtins typeDefinitions fixedArrays mutableLocals resolveCall allowPartial function'
