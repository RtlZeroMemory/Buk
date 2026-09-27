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

        // A closure's body may store any of its captures into a capture it holds by
        // Change (`[change chosen, right] || { chosen = right; }`), so each Change capture's
        // root local receives every other capture (RELATION-ICE-001).
        let captureFlows (captures: (LocalId option * PassingMode * MirValue) list) =
            [ for target, mode, _ in captures do
                  match target, mode with
                  | Some local, Change ->
                      for source, _, value in captures do
                          if source <> Some local then
                              yield local, value
                  | _ -> () ]

        let closureFlows (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(_, captures, _, _, _) ->
                captures
                |> List.map (fun (_, captured) ->
                    let mode =
                        match captured.Kind with
                        | MirPass(_, mode, _, _, _) -> mode
                        | _ -> Look

                    rootLocal captured, mode, captured)
                |> captureFlows
            | _ -> []

        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  match instruction with
                  | MirStoreField(local, _, value) -> yield elementRoot Set.empty local, value
                  | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                      yield!
                          captures
                          |> List.map (fun (local, mode, typeId, _) ->
                              Some local,
                              mode,
                              { Kind = MirLoadLocal local
                                Type = typeId })
                          |> captureFlows
                  | _ -> ()

                  for value in instructionValues instruction |> List.collect callValues do
                      yield! closureFlows value

                      match resolveCall value with
                      | Some(signature, _, relations, arguments, _) ->
                          yield! callFlows (signature, relations, arguments)
                      | None -> ()

              for value in terminatorValues block.Terminator |> List.collect callValues do
                  yield! closureFlows value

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
                    |> Option.map (fun block -> terminatorValues block.Terminator |> List.map inputs |> Set.unionMany)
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
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirViewFromRaw _ | MirMutViewFromRaw _ | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirOwnedArrayAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan | MirBoxGet | MirBoxGetMut | MirSharedGet),
                       nested)
            | MirBinary(nested, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> Some nested
            | _ -> None

        // Views of an input's own storage (an array, a list, an owned array, a box or a
        // shared owner), not of the referent of a view it carries.
        let (|StorageView|_|) =
            function
            | MirFixedArrayAsSpan
            | MirFixedArrayAsMutableSpan
            | MirListAsSpan
            | MirListAsMutableSpan
            | MirSmallListAsSpan
            | MirSmallListAsMutableSpan
            | MirOwnedArrayAsPointer
            | MirListIntoIter
            | MirSmallListIntoIter
            | MirBoxGet
            | MirBoxGetMut
            | MirSharedGet -> Some()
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
                match value.Kind, Map.tryFind value.Type typeDefinitions with
                | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirSpanUtf8View | MirFixedArrayAsSpan | MirListAsSpan | MirSmallListAsSpan),
                           _),
                  _
                | _, Some { Kind = MirView _ }
                | _, Some { Kind = MirSpan _ } -> AccessOrigin Look
                | _ when copiedRawDescriptor value -> BackingOrigin
                | _ -> mode

            match value.Kind with
            | MirUnary(StorageView, _) -> InferredBorrowOrigin.deriveStorageView derived mode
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

        // Every value a local can hold (RELATION-ICE-001): its whole stores, a parameter's
        // entry value (its origin, seeded below), and the values a body stores into it in
        // place (partialRetentionFlows: field and element stores, retention calls, closure
        // Change captures). A Change pass without retention adds none: a callee leaves in a
        // Change input only what it derives from that input or retains (BA8). Inference joins
        // them flow-insensitively, an upper bound over every path (RE1).
        let wholeStores =
            instructions
            |> List.choose (function
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) -> Some(local, value)
                | _ -> None)

        let partialFlows =
            partialRetentionFlows builtins typeDefinitions resolveCall function'

        let flowTargets = partialFlows |> List.map fst |> Set.ofList
        let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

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
                    // A local written in place holds its flows too, so its one store does
                    // not make it owned.
                    | None when owned value && not (flowTargets.Contains local) ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None -> ()
                | _ -> ()

        // A local's origins as whole-store aliases (a field read projects them) and, apart,
        // the origins of the values stored into it in place, which may land in any part of
        // it and so are never projected. A local one of whose values has no origin is
        // incomplete: its origins are not read, so a read of it falls back to its facts.
        let mutable joinedOrigins = origins |> Map.map (fun _ source -> [ source ])

        let mutable retainedOrigins =
            Map.empty<LocalId, (BoundaryPlace * InferredBorrowOrigin) list>

        let mutable incompleteOrigins = Set.empty<LocalId>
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

            // As `origin` reads them: a view of a Take input's own storage has no origin
            // (BA1, InferredBorrowOrigin.deriveStorageView), so the return is left to the
            // loan check (SEM351); every other origin derives by `joinedMode`.
            let joinedModes origins =
                let storageView =
                    match value.Kind with
                    | MirUnary(StorageView, _) -> true
                    | _ -> false

                if storageView && origins |> List.exists (snd >> (=) (AccessOrigin Take)) then
                    None
                else
                    Some(origins |> List.map (fun (boundary, mode) -> boundary, joinedMode mode))

            match place [] value with
            | Some source when incompleteOrigins.Contains source.Root -> None
            | Some source ->
                let retained = Map.tryFind source.Root retainedOrigins |> Option.defaultValue []

                Map.tryFind source.Root joinedOrigins
                |> Option.bind (fun values ->
                    originProjectionNames source
                    |> Option.bind (fun path ->
                        (values
                         |> List.map (fun (boundary, mode) ->
                             { boundary with
                                 Path = boundary.Path @ path },
                             mode))
                        @ retained
                        |> joinedModes))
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
                        | TransparentBorrow nested -> joinedOrigin nested |> Option.bind joinedModes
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
        let passLimit = instructions.Length + partialFlows.Length

        // Adds `values` to `local`'s entry of `table`; true when that changed it.
        let joinInto (table: Map<LocalId, 'fact list>) local (values: 'fact list) =
            let current = Map.tryFind local table

            let combined =
                values @ (current |> Option.defaultValue []) |> List.distinct |> List.sort

            if current <> Some combined then
                Some(Map.add local combined table)
            else
                None

        while joinedChanged && joinedPasses <= passLimit do
            checkWork ()
            joinedPasses <- joinedPasses + 1
            joinedChanged <- false

            for local, value in wholeStores do
                checkWork ()

                match joinedOrigin value |> Option.bind (joinInto joinedOrigins local) with
                | Some table ->
                    joinedOrigins <- table
                    joinedChanged <- true
                | None -> ()

            for local, value in partialFlows do
                checkWork ()

                match joinedOrigin value |> Option.bind (joinInto retainedOrigins local) with
                | Some table ->
                    retainedOrigins <- table
                    joinedChanged <- true
                | None -> ()

        if joinedChanged then
            inferenceDiverged <- true

        let mutable incompleteChanged = true

        while incompleteChanged do
            checkWork ()

            let incomplete =
                wholeStores @ partialFlows
                |> List.choose (fun (local, value) ->
                    if
                        mayCarryRelation Set.empty value.Type
                        && (joinedOrigin value).IsNone
                        && not (owned value)
                    then
                        Some local
                    else
                        None)
                |> Set.ofList
                |> Set.union incompleteOrigins

            incompleteChanged <- incomplete <> incompleteOrigins
            incompleteOrigins <- incomplete

        // A local's facts from its whole stores (targets relative to the local) and, apart,
        // the sources of the values stored into it in place, which reach any part of it. A
        // parameter has neither: its entry value has no store, so it is read through its
        // origins (joinedOrigin).
        let mutable localFacts =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list>

        let mutable retainedFacts =
            Map.empty<LocalId, (BoundaryPlace * InferredBorrowOrigin) list>

        let mutable unresolvedFactLocals = Set.empty<LocalId>

        let mutable sourceFactsByLocal =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list>

        let mutable retainedSourceFacts =
            Map.empty<LocalId, (BoundaryPlace * InferredBorrowOrigin) list>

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

        // A read of a local with stored facts: the whole-store facts projected to the read
        // path, and the in-place sources on the read's target whatever its path.
        let localRead target (source: Place) stored retained =
            match Map.tryFind source.Root stored, Map.tryFind source.Root retained with
            | None, None -> None
            | whole, inPlace ->
                originProjectionNames source
                |> Option.map (fun path ->
                    projectFacts target path (whole |> Option.defaultValue [])
                    @ (inPlace |> Option.defaultValue [] |> List.map (fun origin -> target, origin))
                    |> List.distinct
                    |> List.sort)
                |> Some

        let rec facts target (value: MirValue) =
            checkWork ()

            match place [] value with
            | Some source when Set.contains source.Root unresolvedFactLocals -> None
            | Some source ->
                localRead target source localFacts retainedFacts
                |> Option.defaultWith (fun () -> factsCore target value)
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
                | None ->
                    match checkedPredecessorValue blocks value with
                    | Some checkedValue -> facts target checkedValue
                    | None -> factsComposite target value

        and factsComposite target (value: MirValue) =
            checkWork ()

            // A view derived from its operand borrows what the operand borrows: its origins
            // when they are known, else the operand's facts (a local joined from a
            // constructor or a payload has facts but no origins).
            let derivedFrom source viewTarget =
                match joinedOrigin source with
                | Some sources -> Some(sources |> List.map (fun origin -> viewTarget, origin))
                | None ->
                    facts target source
                    |> Option.map (List.map (fun (_, origin) -> viewTarget, origin))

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
            | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> derivedFrom source target
            | MirBinary(source, operation, _) when
                operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirListGetChecked
                ->
                derivedFrom
                    source
                    { target with
                        Path = target.Path @ OptionSemanticRoles.payloadPath }
            | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                derivedFrom
                    source
                    { target with
                        Path = target.Path @ OptionSemanticRoles.payloadPath }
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
                localRead target source sourceFactsByLocal retainedSourceFacts
                |> Option.defaultWith (fun () -> sourceFactsCore target value)
            | None -> sourceFactsCore target value

        and sourceFactsCore target (value: MirValue) =
            checkWork ()

            match resolveCall value with
            | Some call -> callFacts target call
            | None ->
                match joinedOrigin value with
                | Some sources -> Some(sources |> List.map (fun source -> target, source))
                | None when not (mayCarryRelation Set.empty value.Type) || owned value -> Some []
                | None ->
                    match checkedPredecessorValue blocks value with
                    | Some checkedValue -> sourceFacts target checkedValue
                    | None -> sourceFactsComposite target value

        and sourceFactsComposite target (value: MirValue) =
            checkWork ()

            // A view derived from its operand borrows what the operand borrows: its origins
            // when they are known, else the operand's facts (a local joined from a
            // constructor or a payload has facts but no origins).
            let derivedFrom source viewTarget =
                match joinedOrigin source with
                | Some sources -> Some(sources |> List.map (fun origin -> viewTarget, origin))
                | None ->
                    sourceFacts target source
                    |> Option.map (List.map (fun (_, origin) -> viewTarget, origin))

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
            | MirBinary(source, (MirSpanFromRaw _ | MirMutableSpanFromRaw _), _) -> derivedFrom source target
            | MirBinary(source, operation, _) when
                operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirListGetChecked
                ->
                derivedFrom
                    source
                    { target with
                        Path = target.Path @ OptionSemanticRoles.payloadPath }
            | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                derivedFrom
                    source
                    { target with
                        Path = target.Path @ OptionSemanticRoles.payloadPath }
            | _ -> None

        let mutable sourceFactsChanged = true
        let mutable sourceFactPasses = 0

        let localStores =
            wholeStores |> List.filter (fst >> parameterLocals.Contains >> not)

        let localFlows =
            partialFlows |> List.filter (fst >> parameterLocals.Contains >> not)

        while sourceFactsChanged && sourceFactPasses <= passLimit do
            checkWork ()
            sourceFactPasses <- sourceFactPasses + 1
            sourceFactsChanged <- false

            for local, value in localStores do
                checkWork ()

                match
                    sourceFacts { Root = ResultRoot; Path = [] } value
                    |> Option.bind (joinInto sourceFactsByLocal local)
                with
                | Some table ->
                    sourceFactsByLocal <- table
                    sourceFactsChanged <- true
                | None -> ()

            for local, value in localFlows do
                checkWork ()

                match
                    sourceFacts { Root = ResultRoot; Path = [] } value
                    |> Option.bind (List.map snd >> joinInto retainedSourceFacts local)
                with
                | Some table ->
                    retainedSourceFacts <- table
                    sourceFactsChanged <- true
                | None -> ()

        if sourceFactsChanged then
            inferenceDiverged <- true

        let mutable sourcePoisonChanged = true

        while sourcePoisonChanged do
            checkWork ()

            let unresolved =
                localStores @ localFlows
                |> List.choose (fun (local, value) ->
                    if (sourceFacts { Root = ResultRoot; Path = [] } value).IsNone then
                        Some local
                    else
                        None)
                |> Set.ofList
                |> Set.union unresolvedSourceLocals

            sourcePoisonChanged <- unresolved <> unresolvedSourceLocals
            unresolvedSourceLocals <- unresolved

        let mutable localFactsChanged = true
        let mutable localFactPasses = 0

        while localFactsChanged && localFactPasses <= passLimit do
            checkWork ()
            localFactPasses <- localFactPasses + 1
            localFactsChanged <- false

            for local, value in localStores do
                checkWork ()

                match
                    facts { Root = ResultRoot; Path = [] } value
                    |> Option.bind (joinInto localFacts local)
                with
                | Some table ->
                    localFacts <- table
                    localFactsChanged <- true
                | None -> ()

            for local, value in localFlows do
                checkWork ()

                match
                    facts { Root = ResultRoot; Path = [] } value
                    |> Option.bind (List.map snd >> joinInto retainedFacts local)
                with
                | Some table ->
                    retainedFacts <- table
                    localFactsChanged <- true
                | None -> ()

        if localFactsChanged then
            inferenceDiverged <- true

        let mutable factPoisonChanged = true

        while factPoisonChanged do
            checkWork ()

            let unresolved =
                localStores @ localFlows
                |> List.choose (fun (local, value) ->
                    if
                        mayCarryRelation Set.empty value.Type
                        && (facts { Root = ResultRoot; Path = [] } value).IsNone
                    then
                        Some local
                    else
                        None)
                |> Set.ofList
                |> Set.union unresolvedFactLocals

            factPoisonChanged <- unresolved <> unresolvedFactLocals
            unresolvedFactLocals <- unresolved

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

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

                // Whether a value of the type holds an address, directly or in a field, an
                // element or a case payload: a borrow of such a path is backed too, so a
                // caller keeps the backing of what it forwards (a tuple of split halves, a
                // view struct returned whole; RELATION-ICE-001).
                let rec addressBacked visiting typeId =
                    checkWork ()

                    typeId = builtins.StringView
                    || (not (Set.contains typeId visiting)
                        && match Map.tryFind typeId typeDefinitions with
                           | Some definition ->
                               let visiting = Set.add typeId visiting

                               match definition.Kind with
                               | MirView _
                               | MirMutView _
                               | MirSpan _
                               | MirMutableSpan _ -> true
                               | MirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer),
                                               _)
                               | MirOpaque _ -> true
                               | MirOwnedArray payload -> addressBacked visiting payload
                               | MirStruct
                               | MirViewStruct
                               | MirTuple _
                               | MirUnion ->
                                   definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                   |> List.exists (_.Type >> addressBacked visiting)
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

                let inferred =
                    InferredBorrowOrigin.inferredRelations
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
        resolveCall
        allowPartial
        (function': MirFunction)
        =
        checkWork ()

        let blocks =
            function'.Blocks |> mapWithWork checkWork (fun block -> block.Id, block)

        let catalog = catalogWithWork checkWork builtins typeDefinitions fixedArrays

        inferFrom checkWork catalog builtins typeDefinitions fixedArrays resolveCall allowPartial function' blocks

    // One function against a catalog it did not build: the catalog's facts are charged once
    // to the catalog, here nothing (checkWork is ignore, as in `infer`).
    let internal inferWithCatalog
        (catalog: RelationInferenceCatalog)
        builtins
        typeDefinitions
        fixedArrays
        resolveCall
        allowPartial
        (function': MirFunction)
        =
        let blocks = function'.Blocks |> mapWithWork ignore (fun block -> block.Id, block)

        inferFrom ignore catalog builtins typeDefinitions fixedArrays resolveCall allowPartial function' blocks

    let infer builtins typeDefinitions fixedArrays resolveCall allowPartial function' =
        inferWithWork ignore builtins typeDefinitions fixedArrays resolveCall allowPartial function'
