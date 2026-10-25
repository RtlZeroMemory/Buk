// What this file is:
// BorrowIssue owns loan issue: which loans each stored or retained value creates.
// What it does:
// Issues loans for compiler-known views, partitions, borrowing-call results, closure captures and carrier guards, write-token reborrows and call retentions; derives closure capture dependencies and whether a value carries an issued loan. Owns the caller-side WC-15 rule (changeAuthorityRoots, widenChangedRoots): after a call with Change authority over a root, every loan a part carried is carried by every loan-capable part; collectLoans applies it before the copied-descriptor fixpoint and returns the descriptor re-copy forwarding re-applies.
// Why and how:
// Each loan source form is issued once here (D3 module 6) and later stages read the collected loans. collectLoans reads one LoanIssueContext and dispatches each stored or retained value to one function per source form: held write-token reborrows, partitions, compiler-known views and borrowing call results (BORROW-SPLIT-002).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowIssue =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowAffine
    open BorrowRecovery

    // BA2: the capture dependencies a value carries. Every closure its evaluation
    // builds contributes each capture, the captured place with its mode; every place
    // it copies that can hold a callable contributes that place, whose closures' loans
    // the value carries again. Dependencies follow a closure through wrappers,
    // aggregates, sequencing temporaries, joins and calls whose result can hold a
    // callable. A value whose type cannot hold a callable ended every closure its
    // evaluation built, as a call consuming a closure and returning a scalar does.
    // A structured child start of a closure is not followed: its captures have one
    // owner, the structured reservation collectLoans issues at the start, which lasts
    // until the scope joins; the Work a NotStarted/Capacity result returns is a scoped
    // value of the scope body, so it cannot outlive that reservation. A `[copy x]`
    // capture (a non-retiring Take of a Copy value; any other Take capture stays a
    // move, fail-closed) is a snapshot: the closure holds a copy read when it is built, so it
    // borrows nothing of the place, but the copy carries the loans the value held.
    // A capturing closure literal of callable type holds its environment in the frame
    // that evaluates it (G12: native lowering allocates it there, and callables.md
    // admits no hidden allocation), so it also depends on that frame environment.
    type internal CaptureDependency =
        | CapturedPlace of Place * PassingMode
        | SnapshotPlace of Place
        | CopiedCallablePlace of Place
        | FrameEnvironment

    // Where a backing-only call result's backing recovers to (v11): a parameter, whose
    // backing loan the export check authenticates, or a local allocation-backed owner,
    // whose carried loans the result keeps instead of a loan of its place.
    type private BackingLeaf =
        | BackingParameter of Place
        | BackingLocal of Place

    // The place a frame environment loan names (G12). No instruction accesses it and
    // no parameter is rooted there, so its loan conflicts with nothing and no result
    // relation authenticates it: a carrier that outlives the frame escapes.
    let internal frameEnvironmentPlace: Place =
        { Root = LocalId.create -2
          Projections = [] }

    // The authority a closure holds over one captured place. A directly held write token
    // captured by Look lends exclusive authority over its referent (OD2b, callables.md):
    // the closure may write through it whenever it is called, so the capture is
    // exclusive, as a Look pass of a token to a callee is a write of it (BR-80).
    let internal captureAuthority typeDefinitions mode (passed: MirValue) =
        match mode with
        | Look when MirParameterPassing.writeToken typeDefinitions passed.Type -> Change
        | _ -> mode

    // A capturing closure literal of callable type depends on its frame environment (G12).
    // Capture-free literals and the structured-child and spawn work thunks (not of callable
    // type) have none.
    let private frameEnvironment (origins: BorrowOriginFacts) (closure: MirValue) (captures: _ list) =
        match Map.tryFind closure.Type origins.Boundary.Calls.Definitions with
        | Some { Kind = MirCallable _ } when not captures.IsEmpty -> [ Some closure, FrameEnvironment ]
        | _ -> []

    // The capture walk: each dependency with the closure literal that captures it.
    let private closureCaptureDependencies
        (context: BorrowRecoveryFacts)
        (origins: BorrowOriginFacts)
        at
        (root: MirValue)
        =
        let place = place origins.Boundary.Calls.Definitions
        let graph = graphFor context.Boundary context.Graphs context.Function
        // Sequencing temporaries are followed once each. A temporary reached again while
        // its own source is being walked is a cycle: malformed MIR, which fails closed.
        let followed = HashSet<LocalId>()
        let active = HashSet<LocalId>()

        // A closure-holding value reaches the root through the enclosing calls (their
        // result types in `results`) only when each result type can hold its callable
        // type; otherwise a call consumed it.
        let returnedThrough results held =
            results
            |> List.forall (fun result ->
                match Map.tryFind held origins.Boundary.Calls.Definitions with
                | Some { Kind = MirCallable _ } -> context.CanHoldCallable result held
                | _ -> true)

        let rec walk results at (value: MirValue) =
            let at = valueProducerPoint graph at value

            match value.Kind with
            | MirClosedThunk(_, captures, _, _, _) when returnedThrough results value.Type ->
                (frameEnvironment origins value captures
                 |> List.map (fun (closure, dependency) -> closure, at, dependency))
                @ (captures
                   |> List.collect (fun (_, capture) ->
                       match capture.Kind with
                       | MirPass(_, Take, false, _, passed) when context.Copy.Bound passed.Type ->
                           match place [] passed with
                           | Some source -> [ Some value, at, SnapshotPlace source ]
                           | None -> walk results at passed
                       | MirPass(_, mode, _, _, passed) ->
                           match place [] passed with
                           | Some source ->
                               [ Some value,
                                 at,
                                 CapturedPlace(source, captureAuthority origins.Boundary.Calls.Definitions mode passed) ]
                           | None -> walk results at passed
                       | _ -> walk results at capture))
            | MirClosedThunk _ -> []
            | MirBinary(_, MirStructuredChildStart _, { Kind = MirClosedThunk _ }) -> []
            | MirLoadLocal local when Map.containsKey local origins.Snapshots ->
                if active.Contains local then
                    RecoveryProblem.set context.Problem
                    <| Some "MIR061 cyclic argument sequencing temporary"

                    []
                elif followed.Add local then
                    active.Add local |> ignore

                    let dependencies =
                        walk results (Map.tryFind local origins.SnapshotPoints) origins.Snapshots[local]

                    active.Remove local |> ignore
                    dependencies
                else
                    []
            | _ when not (context.CallableTypes.Contains value.Type) -> []
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested) -> walk results at nested
            | MirInvokeSuccess predecessor ->
                // The call's operands, whatever its terminator form.
                Map.tryFind predecessor origins.Blocks
                |> Option.toList
                |> List.collect (fun block -> MirTerminator.blockValues block.Terminator)
                |> List.collect (walk (value.Type :: results) at)
            | MirCall _
            | MirCallableCall _
            | MirInterfaceCall _ -> MirValue.children value |> List.collect (walk (value.Type :: results) at)
            | _ ->
                match place [] value with
                | Some source when returnedThrough results value.Type -> [ None, at, CopiedCallablePlace source ]
                | Some _ -> []
                | None -> MirValue.children value |> List.collect (walk results at)

        walk [] at root

    // Copy and Take dependencies preserve the value at construction, even when a
    // later argument changes its source before the destination receives it.
    let internal captureDependenciesAt context origins at root =
        closureCaptureDependencies context origins at root
        |> List.map (fun (_, at, dependency) -> at, dependency)

    let internal captureDependencies context origins root =
        captureDependenciesAt context origins None root |> List.map snd

    // Whether values of a type hold a write token (BorrowRecovery.holdsBoundaryWriteToken).
    let internal holdsWriteToken (origins: BorrowOriginFacts) typeId =
        holdsBoundaryWriteToken origins.Boundary typeId

    // The view walks' results for one body: its token retentions, and the viewed steps
    // and aliases of each place, by whether the place's repoints are followed. Each walk
    // is a pure function of the body's origin facts (it reads their Boundary, Blocks,
    // Affine, Snapshots and Views), so the memo is attached to the origin facts value
    // itself: a copy with any field changed gets its own memo.
    type private ViewMemo =
        { mutable Retentions: (Place * MirValue) list option
          Steps: Dictionary<bool * Place, Place list>
          Aliases: Dictionary<bool * Place, Place list> }

    let private viewMemos =
        System.Runtime.CompilerServices.ConditionalWeakTable<BorrowOriginFacts, ViewMemo>()

    let private viewMemo (origins: BorrowOriginFacts) =
        viewMemos.GetValue(
            origins,
            fun _ ->
                { Retentions = None
                  Steps = Dictionary()
                  Aliases = Dictionary() }
        )

    // Every retention into a place whose stored value holds a write token: the target
    // argument's place and the stored token value (a Change pass that may replace the
    // token the place holds, BorrowCalls.retainingCalls' contract pairs).
    let private tokenRetentionsOf (origins: BorrowOriginFacts) =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let argumentPlace =
            retentionTargetPlace
                origins.Blocks
                (BorrowPlaces.argumentPlace
                    typeDefinitions
                    origins.Blocks
                    (affineValueFor origins.Blocks origins.Affine)
                    [])

        let retained (signature: BoundarySignature, pairs, _: AccessSummary option, arguments: MirValue list) =
            pairs
            |> List.choose (fun (target, source) ->
                match
                    BoundarySignature.item signature.HasReceiver target arguments
                    |> Option.bind argumentPlace,
                    BoundarySignature.item signature.HasReceiver source arguments
                with
                | Some place, Some value when holdsWriteToken origins value.Type -> Some(place, value)
                | _ -> None)

        [ for block in origins.Blocks.Values do
              for instruction in block.Instructions do
                  for call in
                      retainingCalls origins.Boundary (Some instruction) (MirInstruction.values instruction) None do
                      yield! retained call

              for call in
                  retainingCalls origins.Boundary None (MirTerminator.blockValues block.Terminator) block.Terminator do
                  yield! retained call

          yield!
              origins.Views.ClosureStores.Value
              |> List.filter (fun (_, value) -> holdsWriteToken origins value.Type) ]

    // Walked once per body's origin facts.
    let private tokenRetentions (origins: BorrowOriginFacts) =
        let memo = viewMemo origins

        match memo.Retentions with
        | Some retentions -> retentions
        | None ->
            let retentions = tokenRetentionsOf origins
            memo.Retentions <- Some retentions
            retentions

    // The captured values each closure invoked in a body stores into one of its Change
    // captures, with the invoking body's destination place (`[change v, take w] || { v
    // = w; }` rebinds v): BorrowRecovery.callbackStoredCaptures at every completion. An
    // origin the body cannot name is rejected where the destination is read.
    let internal closureTokenStores (recovery: BorrowRecoveryFacts) =
        let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function

        [ for point, after, _, _ in graph.FlowEntries do
              for completed in valueCompletions graph point after do
                  for destination, stored in
                      callbackStoredCaptures recovery graph (fun _ -> true) point (Some completed) do
                      match stored with
                      | Some(capture, _, _) -> yield destination, capture
                      | None -> () ]

    // Every path below a type that reaches a write token: a struct or tuple field, a case
    // payload, every element of a fixed array; a Box payload adds no projection (the view
    // walk's places keep Box payloads transparent). A type the path already passed ends
    // it: a recursive type's deeper tokens collapse onto the shallower place
    // (collapsedPlace).
    let private writeTokenPaths (origins: BorrowOriginFacts) typeId =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let rec paths visited typeId =
            if MirParameterPassing.writeToken typeDefinitions typeId then
                [ [] ]
            elif Set.contains typeId visited then
                []
            else
                let visited = Set.add typeId visited

                let below projection memberType =
                    paths visited memberType |> List.map (fun path -> projection :: path)

                match Map.tryFind typeId typeDefinitions, Map.tryFind typeId origins.Boundary.FixedArrays with
                | Some { Kind = MirBox payload }, _ -> paths visited payload
                | Some definition, _ ->
                    (definition.Fields
                     |> List.collect (fun field -> below (FieldProjection field.FieldId) field.Type))
                    @ (definition.Cases
                       |> List.collect (fun case ->
                           case.Fields
                           |> List.collect (fun field ->
                               below (CaseFieldProjection(case.CaseId, field.FieldId)) field.Type)))
                | None, Some array -> below (RangeProjection(0UL, System.UInt64.MaxValue)) array.ElementTypeId
                | None, None -> []

        paths Set.empty typeId

    // The argument a call's transfer contract backs a result path of `value` with, and the
    // path inside it that matches `projections` (the view walk's transfer step). A transfer
    // whose source is coarser than its result (a generic `take self` result backed by the
    // whole receiver, B1-R4) names no path inside the source: a token at `projections` of
    // the result may be any token the source part holds, so the walk continues into each.
    let private transferredViews (origins: BorrowOriginFacts) (value: MirValue) projections =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let payloadType typeId projections =
            payloadTypeAt typeDefinitions origins.Boundary.FixedArrays typeId projections
            |> Option.map (unboxedType typeDefinitions)

        resolvedCall origins value
        |> Option.map resultTransfers
        |> Option.defaultValue []
        |> List.collect (fun (target, source, argument) ->
            match
                appendProjections typeDefinitions value.Type target.Path [],
                appendProjections typeDefinitions argument.Type source.Path []
            with
            | Some resultPath, Some argumentPath when startsWith resultPath projections ->
                let sourceType = payloadType argument.Type argumentPath

                if payloadType value.Type resultPath = sourceType then
                    [ argumentPath @ List.skip resultPath.Length projections, argument ]
                elif
                    payloadType value.Type projections
                    |> Option.forall (writeTokenPaths origins >> List.isEmpty >> not)
                then
                    sourceType
                    |> Option.map (writeTokenPaths origins)
                    |> Option.defaultValue []
                    |> List.map (fun path -> argumentPath @ path, argument)
                else
                    []
            | _ -> [])

    // The field steps below a write token held in another token's referent (C78, CO-R66):
    // `place` names a value read through a view token held in a local by that token alone
    // (`mv.B` is `mv`), which is the token's own referent. A value that reaches a write token
    // held in that referent (`mv.B`, `m2.V.B`) names a different referent, so this place keeps
    // the steps through the held token, up to the deepest write token on the path, and the
    // view walk follows each token step to its referent (viewedStepsOf, referentStepsOf).
    // None for a value that crosses no held token.
    let internal heldTokenPlace (typeDefinitions: Map<TypeId, MirTypeDefinition>) fixedArrays (value: MirValue) =
        // A field read through a held write token keeps the steps up to the deepest write
        // token below that token's referent; any other view step is `place`'s.
        let keepStep (walk: PlaceProjection list -> MirValue -> Place option) (receiver: MirValue) field projections =
            let path = FieldProjection field :: projections

            let depth =
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirMutView payload } ->
                    [ path.Length .. -1 .. 1 ]
                    |> List.tryFind (fun length ->
                        typeAtPlace typeDefinitions fixedArrays payload (List.take length path)
                        |> Option.exists (MirParameterPassing.writeToken typeDefinitions))
                | _ -> None

            match depth with
            | Some depth ->
                walk [] receiver
                |> Option.map (fun outer ->
                    { outer with
                        Projections = outer.Projections @ List.take depth path })
            | None -> BorrowPlaces.throughTokenStep walk receiver field projections

        let kept =
            BorrowPlaces.placeWith (fun _ _ -> None) keepStep typeDefinitions [] value

        if kept = place typeDefinitions [] value then None else kept

    // The place a value of `viewed` stands for: a local, field, case payload or view read
    // that `place` resolves. A total match outside `viewed`, not a guarded or-pattern arm in it:
    // that arm compiled to a match-failure node embedding the checkout path (decision HS6).
    let private standingPlace typeDefinitions projections (value: MirValue) =
        match value.Kind with
        | MirLoadLocal _
        | MirField _
        | MirCasePayload _
        | MirUnary(MirViewRead, _) -> place typeDefinitions projections value
        | (MirConstantParameter _ | MirScalarConstantRecipe _ | MirInt32Constant _ | MirFloatConstant _ | MirInt64Constant _ | MirUnsignedConstant _ | MirStringConstant _ | MirBooleanConstant _ | MirUnitConstant | MirFunctionAddress _ | MirInterfaceMethodAddress _ | MirTransfer _ | MirPass _ | MirCall _ | MirCallableCall _ | MirClosedThunk _ | MirInterfaceCall _ | MirOpaquePack _ | MirErasedPack _ | MirUnary _ | MirBinary _ | MirAtomicOperation _ | MirIntegerNamed _ | MirFloatOperation _ | MirStructuredCallbackScope _ | MirProduct _ | MirFixedArrayValue _ | MirFixedArrayRepeat _ | MirSumCase _ | MirCaseTest _ | MirInvokeSuccess _ | MirInvokeFailure _ | MirScratchAllocator _) ->
            None
        | MirAwait _ -> MirAsync.unstrippedAwait value

    // What a write token at a path of a value views: the one place walk of FR1 B1 (and
    // its rechecks B1-R1, B1-R2). A value that names a place (a local; a field, element
    // or tuple projection; a case payload over any place) stands for that place below the
    // path, which viewedSteps resolves through the place's own definitions; a projection
    // of a value that names no place narrows that value's views. A constructed struct,
    // tuple, array or case value selects its field, element or payload. A Box's moved-out
    // payload (IntoInner, an operation that preserves its operand's payload dependencies,
    // BOX-TAKE-PAYLOAD-001) and a result its call's transfer contract backs (Box.Create's
    // payload) continue in the operand or argument at the matching path. A checked element
    // index or another exclusive compiler-known view of a place stands for that place (the
    // whole array, for an element), and a borrowing call's result for each argument place
    // its exclusive result relation names.
    let private valueViews (origins: BorrowOriginFacts) =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let placeOf value =
            place typeDefinitions [] value |> Option.toList

        // Whether a result path of `value` holds a write token (the result itself, or an
        // Option payload a pattern binds).
        let tokenAt (value: MirValue) path =
            appendProjections typeDefinitions value.Type path []
            |> Option.bind (typeAtPlace typeDefinitions origins.Boundary.FixedArrays value.Type)
            |> Option.exists (MirParameterPassing.writeToken typeDefinitions)

        // Every argument place a call's exclusive result relation names for a write
        // token of its result.
        let callSteps (value: MirValue) =
            match resolvedCall origins value with
            | Some(signature, _, relations, _, arguments) ->
                RelationDescriptor.lending signature relations
                |> RelationDescriptor.relations
                |> List.collect (function
                    | ExclusiveBorrow({ Root = ResultRoot; Path = path }, sources) when tokenAt value path ->
                        sources
                        |> List.collect (fun source ->
                            boundaryPlaces origins signature arguments source |> Option.defaultValue [])
                    | _ -> [])
            | None -> []

        let transferred = transferredViews origins

        // The operand an operation keeps the payload dependencies of (a Box's IntoInner).
        let payloadOperand (value: MirValue) =
            MirOperation.valueClassification typeDefinitions value
            |> Option.filter (fun usage ->
                usage.Classification.Backing
                |> Option.exists (fun backing ->
                    backing.PreservePayloadDependencies
                    && backing.ResultPath = DirectOperationResult))
            |> Option.map _.Operand

        // The parts of a constructed value a path selects, each with the rest of the path:
        // a struct or tuple field, an array element (every element for an index it cannot
        // name), a case payload. A whole constructed value is its own storage.
        let fieldParts projections (fields: (FieldId * MirValue) list) =
            match projections with
            | FieldProjection field :: rest ->
                fields
                |> List.filter (fst >> (=) field)
                |> List.map (fun (_, part) -> rest, part)
            | _ -> []

        let elementParts projections (elements: MirValue list) =
            match projections with
            | [] -> []
            | IndexProjection index :: rest ->
                List.tryItem index elements
                |> Option.toList
                |> List.map (fun part -> rest, part)
            | _ :: rest -> elements |> List.map (fun part -> rest, part)

        let payloadParts projections typeId caseId (values: MirValue list) =
            match projections with
            | CaseFieldProjection(case, field) :: rest when case = caseId ->
                Map.tryFind typeId typeDefinitions
                |> Option.bind (fun definition -> definition.Cases |> List.tryFind (_.CaseId >> (=) caseId))
                |> Option.bind (fun case -> case.Fields |> List.tryFindIndex (_.FieldId >> (=) field))
                |> Option.bind (fun index -> List.tryItem index values)
                |> Option.toList
                |> List.map (fun part -> rest, part)
            | _ -> []

        let rec viewed projections (value: MirValue) =
            let value =
                checkedPredecessorValue origins.Blocks value |> Option.defaultValue value

            let token = MirParameterPassing.writeToken typeDefinitions value.Type
            let parts = List.collect (fun (rest, part) -> viewed rest part)

            // A place stands for itself below the path; a whole place that is no write
            // token forms no view (a struct or tuple is its own storage).
            let placed = standingPlace typeDefinitions projections value

            match placed with
            | Some _ ->
                if projections.IsEmpty && not token then
                    []
                else
                    Option.toList placed
            | None ->
                match value.Kind with
                | MirProduct(_, fields) -> fieldParts projections fields |> parts
                | MirFixedArrayValue elements -> elementParts projections elements |> parts
                // Every element of a repeat literal is its one element.
                | MirFixedArrayRepeat(element, _) ->
                    match projections with
                    | [] -> []
                    | _ :: rest -> viewed rest element
                | MirSumCase(typeId, caseId, values) -> payloadParts projections typeId caseId values |> parts
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> viewed projections nested
                | MirField(receiver, field) -> viewed (FieldProjection field :: projections) receiver
                | MirCasePayload(receiver, caseId, field, _) ->
                    viewed (CaseFieldProjection(caseId, field) :: projections) receiver
                | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), _) ->
                    placeOf operand
                | MirInvokeSuccess predecessor ->
                    match Map.tryFind predecessor origins.Blocks |> Option.bind _.Terminator with
                    | Some(MirCheckedBinary(operand, MirFixedArrayIndex, _, _, _, _)) -> placeOf operand
                    | _ -> results projections value
                | MirCall _
                | MirInterfaceCall _
                | MirCallableCall _ -> results projections value
                // A consuming iterator holds its source's elements (a List's or SmallList's
                // IntoIter takes over the container), so its element places are the source's.
                | MirBinary(operand, MirFixedArrayIntoIter, _)
                | MirUnary((MirListIntoIter | MirSmallListIntoIter), operand) -> viewed projections operand
                | MirBinary(receiver, MirSmallListRemove, _)
                | MirUnary(MirListNext, receiver) -> consumed projections receiver
                | MirUnary _
                | MirBinary _ ->
                    match payloadOperand value, compilerKnownLoan typeDefinitions value with
                    | Some operand, _ -> viewed projections operand
                    | None, Some(operand, kinds, _) when List.contains ExclusiveLoan kinds -> placeOf operand
                    | None, Some _
                    | None, None -> []
                // Every other form forms no exclusive view of a place: the view local itself
                // is what a store into it writes.
                | (MirLoadLocal _ | MirConstantParameter _ | MirScalarConstantRecipe _ | MirInt32Constant _ | MirFloatConstant _ | MirInt64Constant _ | MirUnsignedConstant _ | MirStringConstant _ | MirBooleanConstant _ | MirUnitConstant | MirFunctionAddress _ | MirInterfaceMethodAddress _ | MirClosedThunk _ | MirOpaquePack _ | MirErasedPack _ | MirAtomicOperation _ | MirIntegerNamed _ | MirFloatOperation _ | MirStructuredCallbackScope _ | MirCaseTest _ | MirInvokeFailure _ | MirScratchAllocator _) ->
                    []
                | MirAwait _ -> MirAsync.unstrippedAwait value

        // An element a consuming iteration moves out of `receiver` (`for x in take` over a
        // fixed array removes the front element of its iterator, which holds that array's
        // elements; a SmallList's Remove, a List's Next) is an element of its source: its
        // Some payload stands for every element place, which carries what was stored there
        // (B1-R4).
        and consumed projections receiver =
            match projections with
            | CaseFieldProjection _ :: rest -> viewed (RangeProjection(0UL, System.UInt64.MaxValue) :: rest) receiver
            | _ -> []

        // A call result: its exclusive relation's argument places, and what the argument a
        // transfer backs the selected path with views.
        and results projections value =
            callSteps value
            @ (transferred value projections
               |> List.collect (fun (path, argument) -> viewed path argument))

        viewed

    // A place walk along a recursive storage type comes back to a type it already passed
    // (`cursor = node.Next` in a loop names one node deeper on every turn, B1-R2). The
    // cycle is collapsed (the walker rule of RS1 Step 5): the place one cycle shallower is
    // reached through the same definitions, so the walk ends and keeps what every deeper
    // node views.
    let private collapsedPlace (origins: BorrowOriginFacts) (target: Place) =
        let payloadType rootType projections =
            payloadTypeAt origins.Boundary.Calls.Definitions origins.Boundary.FixedArrays rootType projections

        let rec collapse rootType (projections: PlaceProjection list) =
            let types =
                [ 0 .. projections.Length ]
                |> List.map (fun length -> payloadType rootType (List.take length projections))

            let cycle =
                types
                |> List.indexed
                |> List.tryPick (fun (index, typeId) ->
                    typeId
                    |> Option.bind (fun typeId -> List.take index types |> List.tryFindIndex ((=) (Some typeId)))
                    |> Option.map (fun earlier -> earlier, index))

            match cycle with
            | Some(earlier, later) -> collapse rootType (List.take earlier projections @ List.skip later projections)
            | None -> projections

        match Map.tryFind target.Root origins.Views.LocalTypes with
        | Some rootType ->
            { target with
                Projections = collapse rootType target.Projections }
        | None -> target

    // The type of a place of this body.
    let private placeType (origins: BorrowOriginFacts) (place: Place) =
        Map.tryFind place.Root origins.Views.LocalTypes
        |> Option.bind (fun typeId ->
            typeAtPlace origins.Boundary.Calls.Definitions origins.Boundary.FixedArrays typeId place.Projections)

    // The length of a place's path up to its first write token, if it passes one.
    let private firstTokenLength (origins: BorrowOriginFacts) (target: Place) =
        [ 0 .. target.Projections.Length - 1 ]
        |> List.tryFind (fun length ->
            { target with
                Projections = List.take length target.Projections }
            |> placeType origins
            |> Option.exists (MirParameterPassing.writeToken origins.Boundary.Calls.Definitions))

    let private isElementStep projection =
        match projection with
        | IndexProjection _
        | RangeProjection _
        | AffineIndexProjection _
        | AffineRangeProjection _ -> true
        | FieldProjection _
        | CaseFieldProjection _ -> false

    // The path below a write token `token` split at the next write token inside its
    // referent (a MutView's payload, or a span's element after its element step): the held
    // steps up to that token, and the steps below it. No such token holds the whole path.
    let private heldSegment (origins: BorrowOriginFacts) (token: Place) (rest: PlaceProjection list) =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let referent =
            match
                placeType origins token
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions),
                rest
            with
            | Some { Kind = MirMutView payload }, _ -> Some(payload, 0)
            | Some { Kind = MirMutableSpan payload }, first :: _ when isElementStep first -> Some(payload, 1)
            | _ -> None

        let segment =
            referent
            |> Option.bind (fun (payload, skip) ->
                [ skip + 1 .. rest.Length ]
                |> List.tryFind (fun count ->
                    typeAtPlace
                        typeDefinitions
                        origins.Boundary.FixedArrays
                        payload
                        (List.take count rest |> List.skip skip)
                    |> Option.exists (MirParameterPassing.writeToken typeDefinitions)))
            |> Option.defaultValue rest.Length

        List.splitAt segment rest

    // The places one step of a token names for the held steps below the token: a view's
    // place names its payload, a span's names its elements through an element step, and a
    // storage place names the write-token paths whose field steps end with the held field
    // steps (every write-token path when none does: fail closed).
    let private referentStepPlaces
        (origins: BorrowOriginFacts)
        (held: PlaceProjection list)
        (below: PlaceProjection list)
        (step: Place)
        =
        let extend (path: PlaceProjection list) =
            { step with
                Projections = step.Projections @ path @ below }

        let element, fields =
            match held with
            | first :: fields when isElementStep first -> Some first, fields
            | fields -> None, fields

        let fieldSteps = List.filter (isElementStep >> not)

        match placeType origins step with
        | Some typeId ->
            match Map.tryFind typeId origins.Boundary.Calls.Definitions with
            | Some { Kind = MirMutView _ } -> [ extend fields ]
            | Some { Kind = MirMutableSpan _ } ->
                [ extend (
                      (element |> Option.defaultValue (RangeProjection(0UL, System.UInt64.MaxValue)))
                      :: fields
                  ) ]
            | _ ->
                let paths = writeTokenPaths origins typeId
                let wanted = fieldSteps held

                let matching =
                    paths
                    |> List.filter (fun path ->
                        let steps = fieldSteps path

                        steps.Length >= wanted.Length
                        && List.skip (steps.Length - wanted.Length) steps = wanted)

                (if matching.IsEmpty then paths else matching) |> List.map extend
        | None -> []

    // The places an exclusive view place writes through: one defined by a checked
    // element index or another exclusive compiler-known view of a place stands for that
    // place (the whole array, for an element), and one defined by a borrowing call's
    // result stands for each argument place the callee's exclusive result relation names
    // (the boundary facts its call-result loans use), so a retention or store into the
    // view lands on what it views. Every definition counts (FR1 B1): each whole
    // definition of the place's local and each field store of a prefix of its path,
    // followed through the projections below it (a token in a struct, tuple, array or
    // Option field stands for what that token views). A token place a Change pass,
    // capture or suspension may replace (AffineScope.Ineligible) may view anything a
    // write token of this body views.
    let rec private viewedStepsOf repoints (origins: BorrowOriginFacts) (target: Place) =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let viewed = valueViews origins

        let views = origins.Views

        // What the definitions of the place's local at a prefix of its path at least
        // `shortest` steps long view.
        let definedFrom shortest =
            Map.tryFind target.Root views.Definitions
            |> Option.defaultValue []
            |> List.collect (fun (path, value) ->
                if path.Length >= shortest && startsWith path target.Projections then
                    viewed (List.skip path.Length target.Projections) value
                else
                    [])

        // A token place a Change pass may replace views what each token value a call's
        // retention contract stores into it views (`Repoint(change v, take w)`).
        let repointed =
            if
                repoints
                && origins.Affine.Ineligible.Contains target.Root
                && Map.tryFind target.Root views.LocalTypes
                   |> Option.bind (fun typeId ->
                       typeAtPlace typeDefinitions origins.Boundary.FixedArrays typeId target.Projections)
                   |> Option.exists (MirParameterPassing.writeToken typeDefinitions)
            then
                tokenRetentions origins
                |> List.filter (fun (retained: Place, _) ->
                    retained.Root = target.Root
                    && (startsWith retained.Projections target.Projections
                        || startsWith target.Projections retained.Projections))
                |> List.collect (snd >> viewed [])
            else
                []

        let firstToken = firstTokenLength origins target

        let referentSteps =
            match firstToken with
            | Some length -> referentStepsOf repoints origins target length
            | None -> []

        // Below a write token the referent walk (referentSteps) names the places; a definition
        // of the token itself or above it only views the token's whole source (a call result
        // names its whole argument), so only field stores below the token stay. A walk that
        // names nothing keeps every definition (fail closed).
        let defined =
            match referentSteps, firstToken with
            | [], _
            | _, None -> definedFrom 0
            | _, Some length -> definedFrom (length + 1)

        defined @ repointed @ referentSteps
        |> List.map (collapsedPlace origins)
        |> List.filter ((<>) target)
        |> List.distinct

    // A place inside a write token's referent (a held token's place, heldTokenPlace) is
    // that place inside each place the token views: the steps below the first token on
    // the path (at `length`) are carried through each of the token's own steps
    // (referentStepPlaces).
    and private referentStepsOf repoints (origins: BorrowOriginFacts) (target: Place) length =
        let token =
            { target with
                Projections = List.take length target.Projections }

        let held, below = heldSegment origins token (List.skip length target.Projections)

        viewedSteps repoints origins token
        |> List.collect (referentStepPlaces origins held below)

    // Pure in (repoints, place) for one body's origin facts: memoized per origin facts.
    and private viewedSteps repoints (origins: BorrowOriginFacts) (target: Place) =
        let steps = (viewMemo origins).Steps

        match steps.TryGetValue((repoints, target)) with
        | true, found -> found
        | _ ->
            let found = viewedStepsOf repoints origins target
            steps[(repoints, target)] <- found
            found

    // The place a view local finally views: the chain of single steps from the local
    // itself. A local that views more than one place (a call whose exclusive result
    // names several arguments) stops at itself; its aliases (viewedAliases) carry all.
    let internal viewedPlace (origins: BorrowOriginFacts) (target: Place) =
        let rec follow visited (target: Place) =
            if Set.contains target.Root visited then
                target
            else
                match viewedSteps true origins target with
                | [ source ] -> follow (Set.add target.Root visited) source
                | _ -> target

        follow Set.empty target

    // Every place a payload write through an exclusive view local lands on: the view
    // local, each write-token local it was initialized from, and every place they view. The
    // write changes the referent every alias shares, so each alias carries what was
    // written (a store reaching one alias does not flow back to an earlier one). A
    // retention of a token value into a token place rebinds the place itself
    // (`Repoint(change v, take w)`), so it does not follow the place's own repoints
    // (`repoints` false): w's referent must not carry w's own loan.
    let internal viewedAliasesWith repoints (origins: BorrowOriginFacts) (target: Place) =
        let rec walk visited (pending: Place list) found =
            match pending with
            | [] -> List.rev found
            | target :: rest when Set.contains target visited -> walk visited rest found
            | target :: rest ->
                walk (Set.add target visited) (rest @ viewedSteps repoints origins target) (target :: found)

        let aliases = (viewMemo origins).Aliases

        match aliases.TryGetValue((repoints, target)) with
        | true, found -> found
        | _ ->
            let found = walk Set.empty [ target ] []
            aliases[(repoints, target)] <- found
            found

    let internal viewedAliases origins target = viewedAliasesWith true origins target

    // WC-15 at the caller (CO-R27): a call that receives a root with Change authority (a
    // Change argument or receiver, a mutator, a closure environment's Change capture passed to
    // a call, or a write token that views the root or a part of it) may return it holding any
    // value it held, in any of its parts (`Shift(change h)` may run `h.Left = h.Right`). A
    // directly invoked closure literal whose body makes no opaque change, defers no change and
    // passes no write token (BorrowRecovery.bodyChangesCaptures) is followed store by store
    // instead. No published
    // contract states a finer per-field result for a Change input, so every loan a part of
    // the root carries before the call is carried by every part of it that can hold the loan
    // from the call on. changeAuthorityRoots names the roots a point changes so; a token's
    // roots are the places it views.
    let internal changeAuthorityRoots (origins: BorrowOriginFacts) recovery (graph: BorrowStoreGraph) pointId =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let changed = opaqueChangedRootsAt recovery graph pointId
        let _, values = graph.Entries[pointId]
        let tokens = HashSet<Place>()

        let rec visit (value: MirValue) =
            match BorrowForms.passing value with
            | ValuePassing.PassedArgument(value = nested) ->
                if holdsWriteToken origins nested.Type then
                    place typeDefinitions [] nested |> Option.iter (tokens.Add >> ignore)
            | ValuePassing.NoPassingForm -> ()

            MirValue.children value |> List.iter visit

        values |> List.iter visit

        // A token passed to a call gives Change authority over what it views, not over the
        // holder it is read from.
        let viewed =
            tokens
            |> Seq.toList
            |> List.collect (fun token ->
                viewedAliases origins token
                |> List.filter (fun (viewed: Place) -> viewed.Root <> token.Root)
                |> List.map _.Root)

        changed @ viewed |> List.distinct

    /// The (point, roots) of every point of `entries` that changes a root with Change authority.
    let internal changeAuthorityPoints origins recovery (graph: BorrowStoreGraph) entries =
        entries
        |> List.choose (fun (point, _, _, _) ->
            match changeAuthorityRoots origins recovery graph point with
            | [] -> None
            | roots -> Some(point, roots))

    /// The one widening rule (changeAuthorityRoots): each loan, apart from carrier guards, that
    /// a part of a changed root carries where the change happens (`reaches`) is given every
    /// part of the root that can hold it (BorrowPlaces.storedViewPaths through elements and
    /// referents: a part that can hold no loan, such as an integer field, cannot receive it)
    /// as a carrier there (`record`). A raw pointer's loan goes only to parts that can hold a
    /// view. Returns whether a carrier was added;
    /// collection and forwarding both apply it.
    let internal widenChangedRoots
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        reaches
        record
        (points: (PointId * LocalId list) list)
        =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let mutable changed = false

        let parts canCarry root =
            Map.tryFind root state.LocalTypes
            |> Option.map (storedViewPaths canCarry typeDefinitions (Some origins.Boundary.FixedArrays) Set.empty)
            |> Option.defaultValue []
            |> List.map (fun path -> { Root = root; Projections = path })


        for pointId, roots in points do
            for root in roots do
                let loanParts = lazy (parts (canCarryLoan recovery Set.empty) root)
                let viewParts = lazy (parts (canCarryView recovery) root)

                for issue, carriers in state.Issues |> Seq.toList do
                    if
                        not (state.CarrierGuardIds.Contains issue.Loan)
                        && carriers
                           |> Seq.toList
                           |> List.exists (fun (carrier: Place) ->
                               carrier.Root = root
                               && not carrier.Projections.IsEmpty
                               && reaches issue carrier pointId)
                    then
                        let targets =
                            if state.RawPointerLoans.Contains issue.Loan then
                                viewParts.Value
                            else
                                loanParts.Value

                        // A part already covered by a shallower carrier needs nothing; every other
                        // part (the carrier itself included) is entered here, where the loan may
                        // have moved into it.
                        for target in targets do
                            if
                                not (
                                    carriers
                                    |> Seq.exists (fun carrier ->
                                        carries target carrier
                                        && carrier.Projections.Length < target.Projections.Length)
                                )
                                && record pointId issue carriers target
                            then
                                changed <- true

        changed

    // Where a write through a value reached through a write token held in another token's
    // referent lands (C78, census soundness/nested-token-store-lands-at-outer-referent).
    [<RequireQualifiedAccess>]
    type internal NestedLanding =
        // The value crosses no held write token: the place walk names its storage.
        | NotNested
        // The referent places of the innermost held token (each with its view aliases).
        | Lands of Place list
        // A held token whose referent this body cannot name: the write is not admitted.
        | Unresolved

    // A store through a write token lands at that token's referent, following every token
    // step to its referent (a referent of a referent). A value reached through a token held
    // in another token's referent (heldTokenPlace) lands at the places the view walk reaches
    // from that held token's place: the storage places (and parameter places) among them;
    // the walk's intermediate token locals are left out, since each one's storage is in the
    // walk too. A token parameter's held token stays the parameter's place, which the
    // boundary checks (BorrowForwarding.tokenStore). A walk that reaches no storage makes
    // the landing Unresolved (fail closed).
    let internal nestedLanding repoints (origins: BorrowOriginFacts) (parameters: Set<LocalId>) (value: MirValue) =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let fixedArrays = origins.Boundary.FixedArrays

        // The held-token places a value stands for: its own, or those of every whole
        // definition of the local it loads (a `let t = mv.B` copy, the receiver local a
        // view Set is lowered through).
        let rec heldPlaces visited (value: MirValue) =
            match heldTokenPlace typeDefinitions fixedArrays value, place typeDefinitions [] value with
            | Some held, _ -> [ held ]
            | None, Some { Root = local; Projections = [] } when not (Set.contains local visited) ->
                Map.tryFind local origins.Views.Definitions
                |> Option.defaultValue []
                |> List.collect (fun (path, definition) ->
                    if List.isEmpty path then
                        heldPlaces (Set.add local visited) definition
                    else
                        [])
            | None, _ -> []

        match
            heldPlaces Set.empty value
            |> List.filter (fun held -> not (parameters.Contains held.Root))
        with
        | [] -> NestedLanding.NotNested
        | held ->
            // A storage place of this body (typed, not a write token) or a parameter's place.
            let landing (target: Place) =
                parameters.Contains target.Root
                || Map.tryFind target.Root origins.Views.LocalTypes
                   |> Option.bind (fun typeId -> typeAtPlace typeDefinitions fixedArrays typeId target.Projections)
                   |> Option.exists (MirParameterPassing.writeToken typeDefinitions >> not)

            match
                held
                |> List.collect (viewedAliasesWith repoints origins)
                |> List.filter landing
                |> List.distinct
            with
            | [] -> NestedLanding.Unresolved
            | places -> NestedLanding.Lands places

    // Whether a call may write through its argument at `index` (writeTokenRetentions): its
    // applied access summary has a non-Look access of that parameter, or it has none.
    let private callWrites (signature: BoundarySignature) (summary: AccessSummary option) index =
        match summary with
        | None -> true
        | Some summary ->
            let root = BoundarySignature.indexRoot signature.HasReceiver index

            AccessSummary.accesses summary
            |> List.exists (fun access -> access.Target.Root = root && access.AccessKind <> AccessLook)

    // What a write token's referent can hold (view loans, allocation backing), for
    // writeTokenRetentions; None for a value that is not a token.
    let private tokenCapacity
        (recovery: BorrowRecoveryFacts)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (unknownHolders: Lazy<Set<TypeId>>)
        (allocatorHolders: Lazy<Set<TypeId>>)
        (token: MirValue)
        =
        match Map.tryFind token.Type definitions with
        | Some { Kind = MirMutView payload }
        | Some { Kind = MirMutableSpan payload } ->
            let unknown = unknownHolders.Value.Contains payload
            let callable = recovery.CallableTypes.Contains payload

            Some(
                unknown || callable || canCarryView recovery payload,
                unknown
                || callable
                || recovery.AllocationBackedTypes.Contains payload
                || allocatorHolders.Value.Contains payload
            )
        | Some _
        | None -> None

    // The types of an aggregate's parts beside the write tokens it holds: the leaves of its
    // struct, view struct and tuple fields, a token field left out (keptDependencies). A token
    // retains no loan of its own into a referent (OD2b), so an aggregate holding only tokens
    // keeps no allocation backing of its own.
    let private nonTokenParts (definitions: Map<TypeId, MirTypeDefinition>) typeId =
        let rec walk visited typeId =
            if Set.contains typeId visited || MirParameterPassing.writeToken definitions typeId then
                []
            else
                match Map.tryFind typeId definitions with
                | Some({ Kind = MirStruct | MirViewStruct | MirTuple _ } as definition) ->
                    definition.Fields
                    |> List.collect (fun field -> walk (Set.add typeId visited) field.Type)
                | _ -> [ typeId ]

        walk Set.empty typeId

    // What a token's referent keeps of a source value (writeTokenRetentions), by what the
    // referent can hold (`views`, `backing`) and `capacity` (tokenCapacity).
    let private keptDependencies
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (capacity: MirValue -> (bool * bool) option)
        (views, backing)
        (value: MirValue)
        =
        let allocationBacked (value: MirValue) =
            recovery.AllocationBackedTypes.Contains value.Type
            || recovery.CallableTypes.Contains value.Type
            || value.Type = recovery.Builtins.Allocator

        if holdsWriteToken origins value.Type then
            // The source token's own referent must be able to hold allocation backing
            // (ruling BP-R79), by the same capacity test; a holder of a token, whose
            // referent type this body does not read here, holds everything (fail closed).
            let sourceBacking = capacity value |> Option.map snd |> Option.defaultValue true

            // An aggregate that holds a token beside other parts (`Pair { T: t, L: l }`)
            // also keeps those parts' allocation backing: the callee may move them into
            // the referent (ruling BP-R176). A literal names no place for the referent
            // backing to be forwarded from, so the backing is kept from its value.
            let partsBacking =
                backing
                && (capacity value).IsNone
                && nonTokenParts origins.Boundary.Calls.Definitions value.Type
                   |> List.exists (fun typeId -> allocationBacked { value with Type = typeId })

            [ if backing && sourceBacking then
                  RetainedDependencies.ReferentBacking
              if partsBacking then
                  RetainedDependencies.AllocationBacking ]
        else
            let viewLoans =
                views
                && (canCarryView recovery value.Type || recovery.CallableTypes.Contains value.Type)

            let allocationBacking = backing && allocationBacked value

            match viewLoans, allocationBacking with
            | true, true -> [ RetainedDependencies.Everything ]
            | true, false -> [ RetainedDependencies.ViewLoans ]
            | false, true -> [ RetainedDependencies.AllocationBacking ]
            | false, false -> []

    // The write tokens an input holds at plain product paths (struct, view struct and tuple
    // fields), each as the value passed there: a literal's field operand, or the field of a
    // named input; a token whose referent can hold a token is left out. Its callee stores
    // through such a token of a Take input as through a top-level one
    // (BorrowForwarding.retainedHeldToken, census residual/token-inside-aggregate-callee-store),
    // so each is a writeTokenRetentions target, and a source token whose referent backing the
    // callee may move.
    let private plainHeldTokens (origins: BorrowOriginFacts) (unknownHolders: Lazy<Set<TypeId>>) (input: MirValue) =
        let definitions = origins.Boundary.Calls.Definitions

        let rec operand (value: MirValue) =
            match BorrowForms.parts value with
            | ValueParts.Wrapped nested -> operand nested
            | ValueParts.Product _
            | ValueParts.Captures _
            | ValueParts.NoParts -> value

        let rec walk (value: MirValue) =
            let value = operand value

            match Map.tryFind value.Type definitions with
            | Some { Kind = MirMutView payload }
            | Some { Kind = MirMutableSpan payload } ->
                if holdsWriteToken origins payload || unknownHolders.Value.Contains payload then
                    []
                else
                    [ value ]
            | Some({ Kind = MirStruct | MirViewStruct | MirTuple _ } as definition) when
                holdsWriteToken origins value.Type
                ->
                let fields =
                    match BorrowForms.parts value with
                    | ValueParts.Product fields -> fields
                    | ValueParts.Wrapped _
                    | ValueParts.Captures _
                    | ValueParts.NoParts -> []

                definition.Fields
                |> List.collect (fun field ->
                    walk (
                        fields
                        |> List.tryFind (fst >> (=) field.FieldId)
                        |> Option.map snd
                        |> Option.defaultValue
                            { Kind = MirField(value, field.FieldId)
                              Type = field.Type }
                    ))
            | _ -> []

        walk input

    // A write token's referent is caller storage no contract can name (OD2b). A call may
    // store any of its other arguments through a write-token argument, and a closure invoked
    // here, or handed to a call that may invoke it, any capture through a captured token
    // (its body admits a store between captures, ruling BP-R49), so the referent retains
    // each other input (ruling BP-R46 B, as BA1/BA8 treat an unverifiable boundary; the
    // callee admits such stores, BorrowForwarding.incomingDependencies). BA8's law keeps it
    // to the referent's reachable storage (ruling BP-R74): an input's view loans only when
    // the referent's type can hold a view or a callable, its allocation backing only when
    // it can hold an allocation-backed owner, a callable or an allocator. A referent whose
    // type can hold a type parameter or an erased interface can hold anything (fail
    // closed), and one that can hold neither keeps nothing (`MutableSpan[u8]`). Another
    // token input keeps no loan of its own there (OD2b); the allocation backing its
    // referent place carries (its container's and its contents'), which the callee may move
    // or claim through it, is retained when both referents can hold backing (rulings BP-R75,
    // BP-R79; a loan does not tell the container's own buffer from its contents, BP-R82). A token this body cannot name as a place
    // keeps that dependency unseen, so the call is rejected (fail closed).
    // A token the call cannot write through keeps nothing (`writes`, BORROW-CLOSEOUT-001
    // CLOSEOUT-C): the callee's applied access summary (BorrowCalls.appliedAccessSummary:
    // a body's inferred summary, or a stated ceiling its body or every implementation
    // refines) records every write, Take or invalidation through a Look token parameter
    // as a Change of it (OD2b), including a Look pass of it to any call or capture, so a
    // summary with no such access of the token's root proves no store reaches its
    // referent. The access check relies on the same fact (BorrowAccesses). A call without
    // a summary, and a closure's captured token, write it.
    let private writeTokenRetentions
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (unknownHolders: Lazy<Set<TypeId>>)
        (allocatorHolders: Lazy<Set<TypeId>>)
        argumentPlace
        (call: (BoundarySignature * AccessSummary option) option)
        point
        issuePoint
        (inputs: MirValue list)
        =
        let definitions = origins.Boundary.Calls.Definitions

        // A call's inputs are its parameters' arguments.
        let inputs =
            match call with
            | Some(signature, _) -> List.truncate signature.ParameterModes.Length inputs
            | None -> inputs

        // A closure's captures (no call) are all written.
        let writes index =
            call
            |> Option.forall (fun (signature, summary) -> callWrites signature summary index)

        // A closure body writes through a token a captured aggregate holds (`w.S[0] = v`)
        // as through a captured token (defect #11, CO-R92): each such token is a target.
        let heldInput index =
            match call with
            | Some(signature, _) -> List.tryItem index signature.ParameterModes = Some Take
            | None -> true

        let capacity = tokenCapacity recovery definitions unknownHolders allocatorHolders
        let keeps = keptDependencies origins recovery capacity

        let heldTokens index (input: MirValue) =
            if heldInput index && (capacity input).IsNone then
                plainHeldTokens origins unknownHolders input
            else
                []

        let held = inputs |> List.mapi heldTokens

        // What a target keeps of every input but itself: each input's dependencies (`keeps`)
        // and the referent backing of each token a Take input holds.
        let sourcesOf (capacity': bool * bool) (target: MirValue) =
            inputs
            |> List.indexed
            |> List.collect (fun (index, value) ->
                (if value = target then
                     []
                 else
                     keeps capacity' value |> List.map (fun kept -> value, kept))
                @ (held[index]
                   |> List.filter (fun token -> token <> target)
                   |> List.choose (fun token ->
                       keeps capacity' token
                       |> List.tryFind ((=) RetainedDependencies.ReferentBacking)
                       |> Option.map (fun kept -> token, kept))))

        let targets =
            [ for index, token in List.indexed inputs do
                  if writes index then
                      yield token
                      yield! held[index] ]

        // A closure body may store a view of a by-reference capture's own storage (a Look or
        // Change capture of an owner: an array, a collection, an aggregate) through a captured
        // token, as if inlined at the invocation (defect #11, CO-R70). `keeps` names only the
        // loans the capture carries, so a referent that can hold a view also keeps the
        // capture's storage, under the capture's authority (InputStorage). A call's callee
        // checks its own stores of an input's storage (BorrowForwarding.storesBorrowedResult).
        let storageModes =
            inputs
            |> List.map (fun (value: MirValue) ->
                if call.IsSome then
                    None
                else
                    match BorrowForms.passing value with
                    | ValuePassing.PassedArgument(mode = ((Look | Change) as mode)) when
                        not (BorrowCalls.borrowLeaf definitions value.Type)
                        && not (holdsWriteToken origins value.Type)
                        ->
                        Some mode
                    | ValuePassing.PassedArgument _
                    | ValuePassing.NoPassingForm -> None)

        [ for token in targets do
              match capacity token with
              | Some((views, _) as capacity') when capacity' <> (false, false) ->
                  let sources =
                      sourcesOf capacity' token
                      @ (if views then
                             List.zip inputs storageModes
                             |> List.choose (fun (value, mode) ->
                                 match mode with
                                 | Some mode when value <> token -> Some(value, RetainedDependencies.InputStorage mode)
                                 | _ -> None)
                         else
                             [])

                  let parameters = recovery.Function.Parameters |> List.map _.LocalId |> Set.ofList

                  let landing repoints =
                      nestedLanding repoints origins parameters token

                  match argumentPlace token, landing true with
                  | Some(targetPlace: Place), (NestedLanding.NotNested | NestedLanding.Lands _) ->
                      for value, kept in sources do
                          let repoints = not (holdsWriteToken origins value.Type)

                          // The token's own referent places, and those of a token held in
                          // another token's referent (nestedLanding).
                          let landed =
                              match landing repoints with
                              | NestedLanding.Lands places -> places
                              | NestedLanding.NotNested
                              | NestedLanding.Unresolved -> []

                          for alias in viewedAliasesWith repoints origins targetPlace @ landed |> List.distinct do
                              yield
                                  { Point = point
                                    IssuePoint = issuePoint
                                    Target = alias
                                    Value = value
                                    Keeps = kept
                                    WriteToken = Some targetPlace.Root }
                  | Some _, NestedLanding.Unresolved
                  | None, _ when not sources.IsEmpty ->
                      RecoveryProblem.setRule
                          recovery.Problem
                          (BorrowRecoveryFacts.violation
                              recovery
                              (BorrowedResultEscape BorrowEscapeWitness.unnamed)
                              (BorrowRecoveryFacts.locationOf recovery point))
                          "MIR061 a store through an unnamed write token is not admitted"
                  | Some _, NestedLanding.Unresolved
                  | None, _ -> ()
              | Some _
              | None -> () ]

    // A Change source is retained for its allocation backing only (CRS1): its storage,
    // views and captures are not kept.
    let private retentionKeeps signature source =
        if BoundarySignature.isBackingOnlyRetentionSource signature source then
            RetainedDependencies.AllocationBacking
        else
            RetainedDependencies.Everything

    // What a contract's retention keeps (retentionKeeps). A callable retained where it cannot
    // be held keeps only what invoking it returns: its known creation's captures (C5, CENV1),
    // not its frame environment. A creation that is not known keeps the callable's own loans,
    // its frame environment included (CO-R36).
    let private contractKeeps
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (signature: BoundarySignature)
        (arguments: MirValue list)
        target
        source
        (value: MirValue)
        =
        match retentionKeeps signature source with
        | RetainedDependencies.Everything when
            recovery.CallableTypes.Contains value.Type
            && BoundarySignature.item signature.HasReceiver target arguments
               |> Option.exists (fun (targetArgument: MirValue) ->
                   not (recovery.CanHoldCallable targetArgument.Type value.Type))
            && (closureEnvironmentCaptures
                    origins.Boundary.Calls.Definitions
                    origins.ImmutableLocals
                    origins.Initializers
                    value)
                .IsSome
            ->
            RetainedDependencies.EnvironmentCaptures
        | keeps -> keeps

    // A closure invoked at a point that stores a captured value into one of its Change
    // captures keeps that value's allocation backing in the destination, as a call's
    // retention does (BP-R160 (b)): a `take` capture left its local when the closure
    // was made, so the loans that local carries no longer reach the invocation.
    let private capturedStoreRetentions (recovery: BorrowRecoveryFacts) point issuePoint =
        let storeGraph = graphFor recovery.Boundary recovery.Graphs recovery.Function

        [ for destination, stored in callbackStoredCaptures recovery storeGraph (fun _ -> true) point (Some issuePoint) do
              match stored with
              | Some(capture, _, _) when
                  recovery.AllocationBackedTypes.Contains capture.Type
                  || recovery.CallableTypes.Contains capture.Type
                  ->
                  yield
                      { Point = point
                        IssuePoint = issuePoint
                        Target = destination
                        Value = capture
                        Keeps = RetainedDependencies.AllocationBacking
                        WriteToken = None }
              | Some _
              | None -> () ]

    // Every retention of one body's calls (CARRIED-LOAN-CONTAINERS-001): a target
    // argument whose type can hold a borrow or a callable keeps each source argument
    // that can hold one, or an allocator argument, whose scratch block's storage the
    // target then keeps (G10B2B: issueScratchBackingLoans issues it). A call's retention
    // pairs are BorrowCalls.retainingCalls'.
    // Where a write through `value` lands besides its own place (nestedLanding): the
    // referent places of a token held in another token's referent. A held token whose
    // referent this body cannot name is not admitted (MIR061, fail closed).
    let private landedPlaces (origins: BorrowOriginFacts) (recovery: BorrowRecoveryFacts) repoints point value =
        let parameters = recovery.Function.Parameters |> List.map _.LocalId |> Set.ofList

        match nestedLanding repoints origins parameters value with
        | NestedLanding.Lands places -> places
        | NestedLanding.NotNested -> []
        | NestedLanding.Unresolved ->
            RecoveryProblem.setRule
                recovery.Problem
                (BorrowRecoveryFacts.violation
                    recovery
                    (BorrowedResultEscape BorrowEscapeWitness.unnamed)
                    (BorrowRecoveryFacts.locationOf recovery point))
                "MIR061 a store through a write token held in an unnamed referent is not admitted"

            []

    // A call's retention-contract pairs (`target` keeps `source`). A retention through an
    // exclusive view local (`SetU(change slot, b.AsSpan())` with `slot` a MutView) writes
    // the referent every alias of that view shares, as a payload write does: each alias
    // carries the retained value, and so does each place a token held in another token's
    // referent lands at (landedPlaces).
    let private contractRetained
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        argumentPlace
        point
        issuePoint
        (signature: BoundarySignature, pairs, arguments: MirValue list)
        =
        let canHold typeId =
            canCarryLoan recovery Set.empty typeId || recovery.CallableTypes.Contains typeId

        pairs
        |> List.collect (fun (target, source) ->
            match
                boundaryPlace origins signature arguments target
                |> Option.orElseWith (fun () ->
                    BoundarySignature.item signature.HasReceiver target arguments
                    |> Option.bind argumentPlace),
                BoundarySignature.item signature.HasReceiver source arguments
            with
            | Some targetPlace, Some value when
                (canHold value.Type || value.Type = recovery.Builtins.Allocator)
                && (BoundarySignature.item signature.HasReceiver target arguments
                    |> Option.exists (fun argument -> canHold argument.Type))
                ->
                let argument = BoundarySignature.item signature.HasReceiver target arguments

                // A view whose referent can hold no borrow retains only by rebinding the
                // view itself (`slot = replacement`): its aliases and the place it views keep
                // nothing.
                let referentHolds =
                    argument
                    |> Option.bind (fun argument -> Map.tryFind argument.Type origins.Boundary.Calls.Definitions)
                    |> Option.forall (fun definition ->
                        match definition.Kind with
                        | MirMutView payload
                        | MirMutableSpan payload -> canHold payload
                        | _ -> true)

                let repoints = not (holdsWriteToken origins value.Type)
                let keeps = contractKeeps origins recovery signature arguments target source value

                let landed =
                    argument
                    |> Option.map (landedPlaces origins recovery repoints point)
                    |> Option.defaultValue []

                let aliases =
                    if referentHolds || not landed.IsEmpty then
                        viewedAliasesWith repoints origins targetPlace
                    else
                        [ targetPlace ]

                aliases @ landed
                |> List.distinct
                |> List.map (fun alias ->
                    { Point = point
                      IssuePoint = issuePoint
                      Target = alias
                      Value = value
                      Keeps = keeps
                      WriteToken = None })
            | _ -> [])

    let internal callRetentions (origins: BorrowOriginFacts) (recovery: BorrowRecoveryFacts) entries =
        let canHold typeId =
            canCarryLoan recovery Set.empty typeId || recovery.CallableTypes.Contains typeId

        let terminators =
            origins.Blocks
            |> Map.values
            |> Seq.map (fun block -> recovery.PointIds[(block.Id, block.Instructions.Length)], block)
            |> Map.ofSeq

        let graph = graphShapeFor recovery.Boundary recovery.Graphs recovery.Function

        // The place a Change argument names: its boundary place, or its argument place. A
        // place through a fixed-array element (`change hs[0].S`) names that element's
        // place, as an argument's own access does (BorrowPlaces.argumentPlace).
        let argumentPlace =
            retentionTargetPlace
                origins.Blocks
                (BorrowPlaces.argumentPlace
                    origins.Boundary.Calls.Definitions
                    origins.Blocks
                    (affineValueFor origins.Blocks origins.Affine)
                    [])

        let typeHolders roots =
            lazy (MirFacts.typesHoldingAny ignore origins.Boundary.Calls.Definitions origins.Boundary.FixedArrays roots)

        let tokenRetained =
            writeTokenRetentions
                origins
                recovery
                (typeHolders recovery.TypeParameters)
                (typeHolders (Set.singleton recovery.Builtins.Allocator))
                argumentPlace

        let environmentRetained point issuePoint =
            [ for _, captures in DenseMap.tryFind point graph.Environments |> Option.defaultValue [] do
                  yield! tokenRetained None point issuePoint captures ]

        let retained point issuePoint (signature: BoundarySignature, pairs, summary, arguments: MirValue list) =
            tokenRetained (Some(signature, summary)) point issuePoint arguments
            @ contractRetained origins recovery argumentPlace point issuePoint (signature, pairs, arguments)

        let payloadRetained point issuePoint roots =
            [ for receiver, incoming in roots |> List.collect MirOperation.payloadWrites do
                  if canHold incoming.Type then
                      let coarse =
                          place origins.Boundary.Calls.Definitions [] receiver
                          |> Option.map (viewedAliases origins)
                          |> Option.defaultValue []

                      for alias in coarse @ landedPlaces origins recovery true point receiver |> List.distinct do
                          yield
                              { Point = point
                                IssuePoint = issuePoint
                                Target = alias
                                Value = incoming
                                Keeps = RetainedDependencies.Everything
                                WriteToken = None } ]

        [ for pointId, afterPoint, instruction, roots in entries do
              match instruction, afterPoint with
              | Some instruction, Some issuePoint ->
                  match instruction with
                  | MirStoreField(local, [], incoming) when
                      canHold incoming.Type
                      && not (MirParameterPassing.writeToken origins.Boundary.Calls.Definitions incoming.Type)
                      ->
                      // A view Set is lowered through a receiver local (`mv.B.Set(x)`); a
                      // token held in another token's referent lands at that referent too.
                      let landed =
                          landedPlaces
                              origins
                              recovery
                              true
                              pointId
                              { Kind = MirLoadLocal local
                                Type = incoming.Type }

                      for alias in
                          viewedAliases origins { Root = local; Projections = [] } @ landed
                          |> List.distinct do
                          yield
                              { Point = pointId
                                IssuePoint = issuePoint
                                Target = alias
                                Value = incoming
                                Keeps = RetainedDependencies.Everything
                                WriteToken = None }
                  | MirDeclareLocal _
                  | MirInitializeLocal _
                  | MirStoreLocal _
                  | MirSnapshotLocal _
                  | MirStoreField _
                  | MirEvaluate _
                  | MirRegisterCleanup _
                  | MirRunCleanups _
                  | MirRetireLocal _
                  | MirStorageDead _
                  | MirReserveArgument _
                  | MirReleaseArgument _
                  | MirCancellationSnapshot _
                  | MirSuspendPoint _
                  | MirStorageReclaim _ -> ()

                  yield! payloadRetained pointId issuePoint roots
                  yield! environmentRetained pointId issuePoint

                  for call in retainingCalls origins.Boundary (Some instruction) roots None do
                      yield! retained pointId issuePoint call
              | _ ->
                  match Map.tryFind pointId terminators with
                  | Some block ->
                      for issuePoint in valueCompletions graph pointId None do
                          yield! payloadRetained pointId issuePoint roots
                          yield! environmentRetained pointId issuePoint
                          yield! capturedStoreRetentions recovery pointId issuePoint

                          for call in retainingCalls origins.Boundary None roots block.Terminator do
                              yield! retained pointId issuePoint call
                  | None -> () ]

    // One copied descriptor: a call result stored at `IssuePoint` into `Carrier` (through
    // `StoredIn`) that copies the descriptor `Source` the call read at `ReadPoint`.
    type private CopiedDescriptor =
        { StoredIn: LoanCarrier
          IssuePoint: PointId
          ReadPoint: PointId
          Source: Place
          Carrier: Place }

    /// One function's loan issue: the facts it reads and the issue-local records its
    /// source forms share (retained backings, authorities, partition ancestry, children
    /// and aliases, copied callables, copied descriptors).
    type private LoanIssueContext =
        { Origins: BorrowOriginFacts
          Recovery: BorrowRecoveryFacts
          State: BorrowCollectedLoans
          RetainedBackingByLocal: Dictionary<LocalId, BackingId>
          // Loans issued from one evaluated origin (its defining store and value), at
          // that store and at every store that recovers it through an alias. Each loan
          // records whether its store reached the origin through a load: structurally
          // equal origins evaluated in one store's own value are separate evaluations,
          // while every load of an earlier definition names that single evaluation.
          Authorities: Dictionary<PointId * MirValue, ResizeArray<LoanId * PointId * bool>>
          // A partition (SplitAtMut, GetDisjointMut, Next) splits each exclusive or
          // backing loan of its source into children and keeps that parent: a live
          // child keeps the source borrowed (BR-13). A child exercises its parent's
          // authority, so it is one authority with the parent and with the parent's
          // own partition ancestors, and it is disjoint from whatever the parent is
          // disjoint from. Each child is recorded with its path in the partition
          // result; a store that recovers the result through an alias issues it
          // again for its own carrier (BR-42).
          PartitionAncestors: Dictionary<LoanId, LoanId list>
          PartitionChildren: Dictionary<PointId * MirValue, ResizeArray<PlaceProjection list * LoanIssue>>
          PartitionAliases:
              ResizeArray<
                  PointId option * MirValue * PlaceProjection list * PlaceProjection list * Place * PointId * PointId
               >
          CopiedCallables: ResizeArray<PointId * PointId option * LoanCarrier * Place>
          // Every copied descriptor a borrowing call result takes from an argument place
          // (forwardCopiedDescriptor), the (issue point, carrier, place, kind, allocation
          // backing) of each loan already issued again for one, and the memoized reach of a
          // source loan's carrier at a descriptor's read (copyReachingLoans).
          CopiedDescriptors: ResizeArray<CopiedDescriptor>
          CopiedDescriptorLoans: HashSet<PointId * Place * Place * LoanKind * bool>
          CopiedDescriptorReach: Dictionary<LoanId * Place * PointId, bool>
          CanonicalDisjointSource: bool
          CanonicalDisjointRelation: bool }

    let private loanIssueContext
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (backingClaimByLocal: Dictionary<LocalId, SharedClaimId * BackingId * PointId>)
        : LoanIssueContext =
        let retainedBackingByLocal = Dictionary<LocalId, BackingId>()

        for KeyValue(local, (_, backing, _)) in backingClaimByLocal do
            retainedBackingByLocal[local] <- backing

        let canonicalDisjointSource =
            (recovery.CanonicalDisjointFunctionId = Some recovery.Function.FunctionId
             || RelationDescriptor.relations recovery.Function.Relations
                |> List.exists (function
                    | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot _; Path = [] } ]) ->
                        true
                    | _ -> false))
            && recovery.Function.Blocks
               |> List.exists (fun block ->
                   match block.Terminator with
                   | Some(MirCheckedBinaryFailure(_, MirMutableSpanGetDisjointMut, _, _, _, _, _, _, _, _, _)) -> true
                   | _ -> false)

        let canonicalDisjointRelation =
            RelationDescriptor.relations recovery.Function.Relations
            |> List.exists (function
                | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot _; Path = [] } ]) -> true
                | _ -> false)

        { Origins = origins
          Recovery = recovery
          State = state
          RetainedBackingByLocal = retainedBackingByLocal
          Authorities = Dictionary<PointId * MirValue, ResizeArray<LoanId * PointId * bool>>()
          PartitionAncestors = Dictionary<LoanId, LoanId list>()
          PartitionChildren = Dictionary<PointId * MirValue, ResizeArray<PlaceProjection list * LoanIssue>>()
          PartitionAliases =
            ResizeArray<
                PointId option * MirValue * PlaceProjection list * PlaceProjection list * Place * PointId * PointId
             >()
          CopiedCallables = ResizeArray<PointId * PointId option * LoanCarrier * Place>()
          CopiedDescriptors = ResizeArray<CopiedDescriptor>()
          CopiedDescriptorLoans = HashSet<PointId * Place * Place * LoanKind * bool>()
          CopiedDescriptorReach = Dictionary<LoanId * Place * PointId, bool>()
          CanonicalDisjointSource = canonicalDisjointSource
          CanonicalDisjointRelation = canonicalDisjointRelation }

    // The one reaching-definition recovery for a stored value. Compiler-known
    // views and borrowing call results are both recovered at this store,
    // through every borrow-capable local the value loads (aliases, transfers,
    // span narrowing and aggregate fields), so a loan forwarded into another
    // carrier is issued here and ends only when this store executes again.
    let private storedBorrowValues (context: LoanIssueContext) point (root: MirValue) =
        let recovery = context.Recovery
        let resolvedCall = resolvedCall context.Origins
        let graphFor = graphFor recovery.Boundary recovery.Graphs

        let borrowingCall value =
            resolvedCall value |> Option.exists borrowsResult

        recoverBorrowValues
            recovery
            borrowingCall
            (Set.singleton recovery.Function.FunctionId)
            (graphFor recovery.Function)
            (Some point)
            (Some point)
            root

    let private needsCarrierGuard (context: LoanIssueContext) local =
        BorrowPlaces.needsCarrierGuard
            context.Origins.Boundary.Calls.Definitions
            context.State.LocalTypes
            context.Recovery.MutableLocals
            local

    let private isRawPointerType (context: LoanIssueContext) typeId =
        match Map.tryFind typeId context.Origins.Boundary.Calls.Definitions with
        | Some { Kind = MirRawPointer _ } -> true
        | _ -> false

    let private carriesRawPointer (context: LoanIssueContext) (carrier: Place) =
        let recovery = context.Recovery
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let fixedArrays = context.Origins.Boundary.FixedArrays

        Map.tryFind carrier.Root context.State.LocalTypes
        |> Option.bind (fun typeId -> typeAtPlace typeDefinitions fixedArrays typeId carrier.Projections)
        |> Option.exists (fun typeId -> typeId = recovery.Builtins.StringView || recovery.BorrowTypes.Contains typeId)

    let private rejectTemporary (context: LoanIssueContext) pointId =
        let recovery = context.Recovery

        let location =
            recovery.PointIds
            |> Seq.tryPick (fun (KeyValue(location, candidate)) -> if candidate = pointId then Some location else None)

        RecoveryProblem.setRule
            recovery.Problem
            { Rule = BorrowedTemporaryResult
              FunctionId = recovery.Function.FunctionId
              Location = location
              SourceLocal = None }
            "MIR061 borrowed result outlives a computed argument"

    let private addAuthority (context: LoanIssueContext) storePoint recoveredOrigin (origin: MirValue) loan issuePoint =
        let authorities = context.Authorities

        let evaluatedAt, loaded =
            match recoveredOrigin with
            | DefinedAt point -> point, true
            | EntryOrigin -> storePoint, true
            | RootOrigin -> storePoint, false

        let key = evaluatedAt, origin

        match authorities.TryGetValue key with
        | true, loans -> loans.Add(loan, issuePoint, loaded)
        | _ -> authorities[key] <- ResizeArray [ loan, issuePoint, loaded ]

    // A span partition's children are also reborrows of the partitioned span
    // itself, like every compiler-known view of a view: while a half lives
    // the span cannot be read, written or partitioned again. Where the span
    // holds loans of its own, those children only guard access through the
    // span's current value (sourceGuards). A cursor's Next keeps its own
    // iterator as the remaining child instead.
    let private partitionParents (context: LoanIssueContext) reborrowsSource (source: Place) =
        let issues = context.State.Issues
        let partitionAncestors = context.PartitionAncestors

        let sourceParents guards =
            [ None, ExclusiveLoan, source, guards; None, BackingLoan, source, guards ]

        let upstream =
            issues
            |> Seq.choose (fun (issue, carriers) ->
                if
                    (issue.Kind = ExclusiveLoan || issue.Kind = BackingLoan)
                    && (carriers
                        |> Seq.exists (fun carrier -> carries carrier source || carries source carrier))
                then
                    Some(Some issue.Loan, issue.Kind, issue.Place)
                else
                    None)
            |> Seq.toList

        // A cursor's remaining child replaces its parent as the source's current
        // authority: a later partition splits the most refined loans only.
        let refined =
            upstream
            |> List.filter (fun (parent, _, _) ->
                upstream
                |> List.exists (fun (other, _, _) ->
                    match parent, other with
                    | Some parent, Some other ->
                        match partitionAncestors.TryGetValue other with
                        | true, ancestors -> List.contains parent ancestors
                        | _ -> false
                    | _ -> false)
                |> not)

        let refined =
            refined |> List.map (fun (parent, kind, place) -> parent, kind, place, false)

        if refined.IsEmpty then sourceParents false
        elif reborrowsSource then refined @ sourceParents true
        else refined

    let private inheritAuthority (context: LoanIssueContext) parent child =
        let state = context.State
        let disjointLoans = state.DisjointLoans
        let sharedLoanBackings = state.SharedLoanBackings
        let partitionAncestors = context.PartitionAncestors

        let ancestors =
            parent
            :: (match partitionAncestors.TryGetValue parent with
                | true, ancestors -> ancestors
                | _ -> [])

        partitionAncestors[child] <- ancestors

        for ancestor in ancestors do
            state.SameAuthorityLoans.Add(ancestor, child)

        for left, right in disjointLoans |> Seq.toList do
            if left = parent then
                disjointLoans.Add(child, right)
            elif right = parent then
                disjointLoans.Add(left, child)

        for loan, backing in sharedLoanBackings |> Seq.toList do
            if loan = parent then
                sharedLoanBackings.Add(child, backing)

    let private issuePartitionChild
        (context: LoanIssueContext)
        evaluation
        resultPath
        (parentLoan, kind, guard)
        source
        carrier
        issuePoint
        kill
        =
        let state = context.State
        let issues = state.Issues
        let loanKills = state.LoanKills
        let sourceGuards = state.SourceGuards
        let partitionChildren = context.PartitionChildren
        let inheritAuthority = inheritAuthority context
        let loan = LoanId.create state.NextLoan
        state.NextLoan <- state.NextLoan + 1

        if guard then
            sourceGuards.Add loan |> ignore

        let issue =
            { Loan = loan
              Place = source
              Kind = kind
              Point = issuePoint }

        issues.Add(issue, ResizeArray [ carrier ])
        kill |> Option.iter (fun point -> loanKills.Add(loan, point))
        parentLoan |> Option.iter (fun parent -> inheritAuthority parent loan)

        resultPath
        |> Option.iter (fun path ->
            match partitionChildren.TryGetValue evaluation with
            | true, children -> children.Add(path, issue)
            | _ -> partitionChildren[evaluation] <- ResizeArray [ path, issue ])

        loan

    let private addAffine left right =
        match left, right with
        | AffineConstant left, AffineConstant right when left <= System.UInt64.MaxValue - right ->
            Some(AffineConstant(left + right))
        | AffineConstant 0UL, value
        | value, AffineConstant 0UL -> Some value
        | AffineLocal local, AffineConstant offset
        | AffineConstant offset, AffineLocal local when offset <= uint64 System.Int64.MaxValue ->
            Some(AffineLocalPlusConstant(local, int64 offset))
        | AffineLocalPlusConstant(local, current), AffineConstant offset
        | AffineConstant offset, AffineLocalPlusConstant(local, current) when
            offset <= uint64 System.Int64.MaxValue
            && current <= System.Int64.MaxValue - int64 offset
            ->
            Some(AffineLocalPlusConstant(local, current + int64 offset))
        | _ -> None

    // The halves' places: the ranges an affine split point separates, or, for a
    // split point with no affine value, an unknown range of the parent each
    // (the halves stay disjoint through the partition's own pair).
    let private splitChildPlaces split (parent: Place) =
        let narrowed projections range =
            { parent with
                Projections = projections @ [ AffineRangeProjection range ] }

        match split, List.tryLast parent.Projections with
        | None, _ ->
            let unknown =
                { parent with
                    Projections = parent.Projections @ [ RangeProjection(0UL, System.UInt64.MaxValue) ] }

            Some(unknown, unknown)
        | Some split, Some(AffineRangeProjection outer) ->
            let enclosing = List.take (parent.Projections.Length - 1) parent.Projections

            addAffine outer.Start split
            |> Option.map (fun middle ->
                narrowed
                    enclosing
                    { Start = outer.Start
                      EndExclusive = middle },
                narrowed
                    enclosing
                    { Start = middle
                      EndExclusive = outer.EndExclusive })
        | Some split, _ ->
            Some(
                narrowed
                    parent.Projections
                    { Start = AffineConstant 0UL
                      EndExclusive = split },
                narrowed
                    parent.Projections
                    { Start = split
                      EndExclusive = AffineConstant System.UInt64.MaxValue }
            )

    let private partitionSplitAt
        (context: LoanIssueContext)
        pointId
        issuePoint
        (target: LoanCarrier)
        prefix
        selection
        (loanValue: MirValue)
        operand
        split
        =
        let origins = context.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let affineValue = affineValueFor origins.Blocks origins.Affine
        let recoveryProblem = context.Recovery.Problem
        let disjointLoans = context.State.DisjointLoans
        let partitionParents = partitionParents context
        let issuePartitionChild = issuePartitionChild context

        match place [] operand, Map.tryFind loanValue.Type typeDefinitions with
        | Some source,
          Some { Kind = MirTuple [ _; _ ]
                 Fields = [ left; right ] } ->
            for parentLoan, kind, parent, guard in partitionParents true source do
                match splitChildPlaces (affineValue split) parent with
                | Some(leftPlace, rightPlace) ->
                    let children =
                        [ for field, childPlace in [ left.FieldId, leftPlace; right.FieldId, rightPlace ] do
                              let path = [ FieldProjection field ]

                              match selectedCarrier prefix selection path with
                              | Some carrierPath ->
                                  yield
                                      issuePartitionChild
                                          (pointId, loanValue)
                                          (Some path)
                                          (parentLoan, kind, guard)
                                          childPlace
                                          (LoanCarrier.at target carrierPath)
                                          issuePoint
                                          (LoanCarrier.kill target)
                              | None -> () ]

                    match children with
                    | [ first; second ] when kind = ExclusiveLoan -> disjointLoans.Add(first, second)
                    | _ -> ()
                | None ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 SplitAtMut affine range exceeds the bounded proof domain"
        | _ ->
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 invalid MutableSpan.SplitAtMut source"

    let private partitionGetDisjointMut
        (context: LoanIssueContext)
        pointId
        issuePoint
        (target: LoanCarrier)
        prefix
        selection
        (loanValue: MirValue)
        operand
        =
        let origins = context.Origins
        let place = place origins.Boundary.Calls.Definitions
        let fixedArrays = origins.Boundary.FixedArrays
        let recoveryProblem = context.Recovery.Problem
        let disjointLoans = context.State.DisjointLoans
        let canonicalDisjointSource = context.CanonicalDisjointSource
        let canonicalDisjointRelation = context.CanonicalDisjointRelation
        let partitionParents = partitionParents context
        let issuePartitionChild = issuePartitionChild context

        match place [] operand, Map.tryFind loanValue.Type fixedArrays with
        | Some source, Some { Length = KnownExtent length } when length <= uint64 System.Int32.MaxValue ->
            if length > 0UL then
                for parentLoan, kind, parent, guard in partitionParents true source do
                    let children =
                        [ for index in 0UL .. length - 1UL do
                              let path = [ IndexProjection(int index) ]

                              match selectedCarrier prefix selection path with
                              | Some carrierPath ->
                                  yield
                                      issuePartitionChild
                                          (pointId, loanValue)
                                          (Some path)
                                          (parentLoan, kind, guard)
                                          parent
                                          (LoanCarrier.at target carrierPath)
                                          issuePoint
                                          (LoanCarrier.kill target)
                              | None ->
                                  RecoveryProblem.set recoveryProblem
                                  <| Some "MIR061 GetDisjointMut result carrier is not retained" ]

                    for leftIndex, leftChild in List.indexed children do
                        for rightChild in List.skip (leftIndex + 1) children do
                            disjointLoans.Add(leftChild, rightChild)
        | Some _, Some { Length = DependentExtent _ } when canonicalDisjointSource && canonicalDisjointRelation ->
            // ponytail: the canonical generic source helper carries the
            // boundary relation; per-element loans are materialized only
            // after const-K specialization.
            ()
        | Some _, Some _ ->
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 GetDisjointMut result exceeds the bounded proof domain"
        | _ ->
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 invalid MutableSpan.GetDisjointMut source"

    let private partitionNext
        (context: LoanIssueContext)
        pointId
        issuePoint
        (target: LoanCarrier)
        prefix
        selection
        (loanValue: MirValue)
        (operand: MirValue)
        =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let appendProjections = appendProjections typeDefinitions
        let recoveryProblem = context.Recovery.Problem
        let disjointLoans = context.State.DisjointLoans
        let partitionParents = partitionParents context
        let issuePartitionChild = issuePartitionChild context

        match place [] operand with
        | Some source ->
            let itemPath = appendProjections loanValue.Type OptionSemanticRoles.payloadPath []

            let itemCarrier =
                itemPath
                |> Option.bind (selectedCarrier prefix selection)
                |> Option.map (LoanCarrier.at target)

            let remainingCarrier =
                match operand.Kind with
                | MirLoadLocal remaining -> Some { Root = remaining; Projections = [] }
                | _ -> None

            match itemPath, itemCarrier, remainingCarrier with
            | Some itemPath, Some itemCarrier, Some remainingCarrier ->
                for parentLoan, kind, parent, guard in partitionParents false source do
                    let itemLoan =
                        issuePartitionChild
                            (pointId, loanValue)
                            (Some itemPath)
                            (parentLoan, kind, guard)
                            parent
                            itemCarrier
                            issuePoint
                            (LoanCarrier.kill target)

                    let remainingLoan =
                        issuePartitionChild
                            (pointId, loanValue)
                            None
                            (parentLoan, kind, guard)
                            parent
                            remainingCarrier
                            issuePoint
                            (Some pointId)

                    // MutableSpan.Mut is a partition cursor: Next publishes
                    // one item and retains only the unvisited complement.
                    // The siblings therefore carry separate exclusive
                    // authority and later Next calls cannot revisit the
                    // yielded item.
                    if kind = ExclusiveLoan then
                        disjointLoans.Add(itemLoan, remainingLoan)
            | _ ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 partition Next source is not a mutable local"
        | None ->
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 invalid MutableSpan partition source"

    // A store that recovers a partition result through an alias (a `var` or
    // destructured local, a field, a payload) carries the partition's children
    // again: its carrier holds the same exclusive halves (H-01, H-02).
    let private issuePartitionAliases (context: LoanIssueContext) =
        let state = context.State
        let issues = state.Issues
        let loanKills = state.LoanKills
        let sourceGuards = state.SourceGuards
        let recoveryProblem = context.Recovery.Problem
        let partitionChildren = context.PartitionChildren
        let inheritAuthority = inheritAuthority context
        // Every copy of one child holds that child's single authority.
        let copies = Dictionary<LoanId, ResizeArray<LoanId>>()

        for evaluation, loanValue, prefix, selection, target, issuePoint, pointId in context.PartitionAliases do
            match
                evaluation
                |> Option.bind (fun evaluation ->
                    match partitionChildren.TryGetValue((evaluation, loanValue)) with
                    | true, children -> Some(Seq.toList children)
                    | _ -> None)
            with
            | Some children ->
                for path, child in children do
                    let guard = sourceGuards.Contains child.Loan

                    // A store of the partitioned span itself replaces the value
                    // the guard protects; the copy it receives is only a half.
                    if not (guard && carries child.Place target) then
                        selectedCarrier prefix selection path
                        |> Option.iter (fun carrierPath ->
                            let loan = LoanId.create state.NextLoan
                            state.NextLoan <- state.NextLoan + 1

                            issues.Add(
                                { child with
                                    Loan = loan
                                    Point = issuePoint },
                                ResizeArray
                                    [ { target with
                                          Projections = target.Projections @ carrierPath } ]
                            )

                            loanKills.Add(loan, pointId)
                            inheritAuthority child.Loan loan

                            if guard then
                                sourceGuards.Add loan |> ignore

                            match copies.TryGetValue child.Loan with
                            | true, earlier ->
                                for copy in earlier do
                                    state.SameAuthorityLoans.Add(copy, loan)

                                earlier.Add loan
                            | _ -> copies[child.Loan] <- ResizeArray [ loan ])
            | None ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 partition result alias does not reach its partition"

    // Capture loans (BA2) for one carrier. A stored closure retains borrowed capture
    // places until its last use, wherever the stored value holds it: directly, in an
    // aggregate, or in a call result that can hold a callable. Feed those loans
    // through the same carrier/liveness solver as views; invocation does not grant
    // the parent a second exclusive authority. Take captures move the captured value
    // and issue no loan. A copied place that holds closures is a fresh carrier of each
    // of its capture loans, issued once every store has issued its own (below), so a
    // copy that precedes the store it copies in block order (a catch join's) still
    // receives them; the source's next store must not end the copy's loan.
    let private issueCaptureLoan (context: LoanIssueContext) literal issuePoint (target: LoanCarrier) source kind =
        let state = context.State
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let loanKills = state.LoanKills
        let loan = LoanId.create state.NextLoan
        state.NextLoan <- state.NextLoan + 1
        // This guards the captured place itself. Existing backing
        // relations are forwarded separately (forwardLoans).
        carrierGuardIds.Add loan |> ignore
        state.CaptureLoans.Add loan |> ignore

        if literal then
            state.LiteralCaptureLoans.Add loan |> ignore

        issues.Add(
            { Loan = loan
              Place = source
              Kind = kind
              Point = issuePoint },
            ResizeArray [ LoanCarrier.at target [] ]
        )

        LoanCarrier.kill target |> Option.iter (fun point -> loanKills.Add(loan, point))

    let private issueCaptureDependencies
        (context: LoanIssueContext)
        withFrameEnvironment
        readPoint
        issuePoint
        target
        value
        =
        let issueCaptureLoan = issueCaptureLoan context true
        let copiedCallables = context.CopiedCallables

        let loaned closure =
            closure |> Option.iter (context.State.LoanedClosures.Add >> ignore)

        for closure, at, dependency in
            closureCaptureDependencies context.Recovery context.Origins (Some readPoint) value do
            match dependency with
            | CapturedPlace(source, Look) ->
                loaned closure
                issueCaptureLoan issuePoint target source SharedLoan
            | CapturedPlace(source, Change) ->
                loaned closure
                issueCaptureLoan issuePoint target source ExclusiveLoan
            | FrameEnvironment when withFrameEnvironment ->
                issueCaptureLoan issuePoint target frameEnvironmentPlace SharedLoan
            | FrameEnvironment
            | CapturedPlace(_, Take)
            | SnapshotPlace _ -> ()
            | CopiedCallablePlace source -> copiedCallables.Add(issuePoint, at, target, source)

    let private issueCopiedCaptureLoans (context: LoanIssueContext) =
        let issues = context.State.Issues
        let carrierGuardIds = context.State.CarrierGuardIds
        let issueCaptureLoan = issueCaptureLoan context false
        let copied = HashSet<PointId * LoanCarrier * Place * LoanKind>()
        let mutable changed = true

        while changed do
            changed <- false

            for issuePoint, readPoint, target, source in context.CopiedCallables do
                for prior, carriers in issues |> Seq.toList do
                    if
                        carrierGuardIds.Contains prior.Loan
                        && (carriers
                            |> Seq.exists (fun carrier ->
                                Relations.placeOverlaps source carrier
                                && (readPoint
                                    |> Option.forall (
                                        carrierReaches context.Recovery context.State.CarrierOrigins prior carrier
                                    ))))
                        && copied.Add((issuePoint, target, prior.Place, prior.Kind))
                    then
                        issueCaptureLoan issuePoint target prior.Place prior.Kind
                        changed <- true

    // The exclusive reborrow of the held place a token component is read from, carried by
    // `storedIn` at `carrierPath`; the caller has established that the place holds tokens.
    let private issueTokenReborrow
        (context: LoanIssueContext)
        afterPoint
        (storedIn: LoanCarrier)
        carrierPath
        (loanValue: MirValue)
        =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let state = context.State
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let loanKills = state.LoanKills

        match afterPoint with
        | Some issuePoint ->
            place [] loanValue
            |> Option.iter (fun source ->
                let loan = LoanId.create state.NextLoan
                state.NextLoan <- state.NextLoan + 1
                carrierGuardIds.Add loan |> ignore
                state.HeldTokenLoans.Add loan |> ignore

                issues.Add(
                    { Loan = loan
                      Place = source
                      Kind = ExclusiveLoan
                      Point = issuePoint },
                    ResizeArray [ LoanCarrier.at storedIn carrierPath ]
                )

                LoanCarrier.kill storedIn
                |> Option.iter (fun point -> loanKills.Add(loan, point)))
        | None -> ()

    // A write token read out of a held field is a reborrow (OD2b): the
    // local exclusively borrows that field until its last use, so the
    // holder cannot reach the same token while the reborrow is live.
    let private issueHeldTokenReborrow (context: LoanIssueContext) afterPoint storedIn carrierPath loanValue =
        if lendsHeldWriteToken context.Origins.Boundary.Calls.Definitions true loanValue then
            issueTokenReborrow context afterPoint storedIn carrierPath loanValue

    let private resultRelationSources relation =
        match relation with
        | SharedBorrow({ Root = ResultRoot }, sources)
        | ExclusiveBorrow({ Root = ResultRoot }, sources)
        | BackedBy({ Root = ResultRoot }, sources) -> sources
        | SharedBorrow _
        | ExclusiveBorrow _
        | BackedBy _
        | Owned _
        | InvalidatedBy _
        | RetainedUntil _
        | GenerationBound _
        // FN2: the token does not flow into the result; its referent's prior payload
        // does, which the payload recovery follows (BorrowRecovery.priorPayloadArguments).
        | PriorBackedBy _
        | Disjoint _
        | NoSuspendWhileLive _
        | CrossingRequirement _
        // FR1: a failure fact's sources flow into the failure payload, never the result.
        | FailureRelation _ -> []

    // The arguments whose value flows into a call's result: the sources of every relation
    // whose target is the result, a transfer source included (BA1 issues no loan of a
    // moved argument, so its in-place reads would be lost). An unresolved call has none.
    let private resultArguments origins (call: MirValue) =
        match resolvedCall origins call with
        | Some(signature, _, relations, _, arguments) ->
            RelationDescriptor.relations relations
            |> List.collect resultRelationSources
            // Several result paths may name one evaluated argument. Its held
            // components are visited once, while distinct input operands and
            // distinct components within an aggregate keep their own evaluations.
            |> List.distinctBy _.Root
            |> List.choose (fun source -> BoundarySignature.item signature.HasReceiver source arguments)
        | None -> []

    // The held write tokens a value reads in place, at any depth, each with its carrier
    // path inside the value (G4B2B3): `Holder { Span: h.Span }`, a tuple `(h.Span, k)`, a
    // case `.Some(h.Span)` or an array literal lends each token as a whole-local store
    // would, the aggregate's component carrying the reborrow. A call's result carries,
    // whole, the tokens of the arguments that flow into it (`Keep(Holder { Span: h.Span })`,
    // nested calls included): the relation names the argument, not where the callee puts
    // the component, so no component path of the argument applies to the result.
    let rec private heldTokenComponents origins carrierPath (value: MirValue) =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let nested projection (child: MirValue) =
            let path = carrierPath @ [ projection ]

            if lendsHeldWriteToken typeDefinitions true child then
                [ path, child ]
            else
                heldTokenComponents origins path child

        let callResult () =
            resultArguments origins value
            |> List.collect (heldTokenComponents origins carrierPath)
            |> List.map (fun (_, token) -> carrierPath, token)

        match value.Kind with
        | MirPass(_, _, _, _, passed) -> heldTokenComponents origins carrierPath passed
        | MirCall _
        | MirCallableCall _
        | MirInterfaceCall _
        | MirStructuredCallbackScope _
        | MirInvokeSuccess _ -> callResult ()
        | MirProduct(_, fields) ->
            fields
            |> List.collect (fun (field, child) -> nested (FieldProjection field) child)
        | MirSumCase(typeId, caseId, children) ->
            Map.tryFind typeId typeDefinitions
            |> Option.bind (fun definition -> definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
            |> Option.map (fun case ->
                List.zip case.Fields children
                |> List.collect (fun (field, child) -> nested (CaseFieldProjection(caseId, field.FieldId)) child))
            |> Option.defaultValue []
        | MirFixedArrayValue children ->
            children
            |> List.indexed
            |> List.collect (fun (index, child) -> nested (IndexProjection index) child)
        // A pack or a transfer has its operand's layout: the operand's tokens are its own.
        | MirTransfer(_, _, operand)
        | MirOpaquePack(_, operand)
        | MirErasedPack(_, _, operand) -> heldTokenComponents origins carrierPath operand
        // A projection of a value formed here (`Keep(Holder { Span: h.Span }).Span`) carries,
        // whole, every token of that value: which component holds which is not known after
        // a call. A projection of a place read reaches no aggregate formed here.
        | MirField(receiver, _)
        | MirCasePayload(receiver, _, _, _) ->
            heldTokenComponents origins carrierPath receiver
            |> List.map (fun (_, token) -> carrierPath, token)
        // No aggregate formed here: a place read lends its own token (issueHeldTokenReborrow),
        // a closure through its capture loans, and a repeated element is Copy (SEM217).
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirClosedThunk _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirFixedArrayRepeat _
        | MirCaseTest _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> []
        | MirAwait _ -> MirAsync.unstrippedAwait value

    let private issueAggregateHeldTokenReborrows (context: LoanIssueContext) afterPoint storedIn carrierPath value =
        for path, component' in heldTokenComponents context.Origins carrierPath value do
            issueHeldTokenReborrow context afterPoint storedIn path component'

    // Whether a type stores a write token by declaration, at any depth: a token itself, a
    // field of a product or tuple, a case payload field or a fixed-array element.
    let rec private carriesToken
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        visiting
        typeId
        =
        let carries = carriesToken typeDefinitions fixedArrays (Set.add typeId visiting)

        let anyField (fields: MirFieldDefinition list) =
            fields |> List.exists (fun field -> carries field.Type)

        if Set.contains typeId visiting then
            false
        else
            match Map.tryFind typeId fixedArrays, Map.tryFind typeId typeDefinitions with
            | Some array, _ -> carries array.ElementTypeId
            | None, Some definition when definition.Kind.IsMirMutView || definition.Kind.IsMirMutableSpan -> true
            | None, Some definition ->
                anyField definition.Fields
                || definition.Cases |> List.exists (fun case -> anyField case.Fields)
            | None, None -> false

    // The write tokens a holder stores by declaration, at any depth, each as the place
    // read `holder.F...` with its carrier path. Every case's payload fields count: which
    // case the holder is in is not known here. A fixed array storing tokens is one
    // component: its whole place is reborrowed (its elements are not enumerated).
    let rec private declaredHeldTokens
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        fixedArrays
        carrierPath
        (holder: MirValue)
        =
        let carries = carriesToken typeDefinitions fixedArrays Set.empty

        let token typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition -> definition.Kind.IsMirMutView || definition.Kind.IsMirMutableSpan)

        let component' projection (child: MirValue) =
            let path = carrierPath @ [ projection ]

            if not (carries child.Type) then
                []
            elif token child.Type || Map.containsKey child.Type fixedArrays then
                [ path, child ]
            else
                declaredHeldTokens typeDefinitions fixedArrays path child

        match Map.tryFind holder.Type fixedArrays, Map.tryFind holder.Type typeDefinitions with
        | Some _, _ -> if carries holder.Type then [ carrierPath, holder ] else []
        | None, Some definition when
            definition.Kind.IsMirStruct
            || definition.Kind.IsMirViewStruct
            || definition.Kind.IsMirTuple
            ->
            definition.Fields
            |> List.collect (fun field ->
                component'
                    (FieldProjection field.FieldId)
                    { Kind = MirField(holder, field.FieldId)
                      Type = field.Type })
        | None, Some definition when definition.Kind.IsMirUnion ->
            definition.Cases
            |> List.collect (fun case ->
                case.Fields
                |> List.collect (fun field ->
                    component'
                        (CaseFieldProjection(case.CaseId, field.FieldId))
                        { Kind = MirCasePayload(holder, case.CaseId, field.FieldId, false)
                          Type = field.Type }))
        // A token holder itself is lent by its own read (issueHeldTokenReborrow); the
        // remaining kinds declare no field that `carriesToken` finds.
        | None, Some _
        | None, None -> []

    // A whole holder local read in place (`var s = h` of a Change-parameter holder: lowering
    // stores the load without a transfer, D-4) copies every token the holder stores, so each
    // is a reborrow of its field place exactly as `h.Span` read alone is (OD2b): the alias
    // carries the loans until its last use, and `W2(s.Span, h.Span)` cannot pass one token
    // twice. A moved holder is a transfer, not a place read; a token local lends itself
    // (issueHeldTokenReborrow); a Look parameter's tokens are a shared downgrade TokenReach
    // rejects, as for a field store.
    let private issueWholeHolderReborrows (context: LoanIssueContext) afterPoint storedIn (value: MirValue) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let lookRoot =
            place typeDefinitions [] value
            |> Option.exists (fun source ->
                context.Recovery.Function.Parameters
                |> List.exists (fun parameter -> parameter.Mode = Look && parameter.LocalId = source.Root))

        // The holder is a named place read in place: a local or a field path of one
        // (`var s = o.In`), never a transfer or a computed value.
        if heldPlace value && not lookRoot then
            for path, token in declaredHeldTokens typeDefinitions context.Origins.Boundary.FixedArrays [] value do
                issueTokenReborrow context afterPoint storedIn path token

    // A partition recovered through an alias is recorded for its alias issue; a
    // partition evaluated in this store issues its children. The result is whether
    // the value was a partition Next, whose item the compiler-known view does not
    // issue again.
    let private issuePartitionLoans
        (context: LoanIssueContext)
        pointId
        afterPoint
        (storedIn: LoanCarrier)
        (loanValue: MirValue, prefix, selection, origin)
        =
        let partitionAliases = context.PartitionAliases
        let partitionSplitAt = partitionSplitAt context
        let partitionGetDisjointMut = partitionGetDisjointMut context
        let partitionNext = partitionNext context
        let recovered = origin <> RootOrigin
        let mutable handledPartitionNext = false

        match loanValue.Kind, afterPoint with
        | (MirUnary(MirMutableSpanNext, _) | MirBinary(_, (MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut), _)),
          Some issuePoint when recovered ->
            let evaluation =
                match origin with
                | DefinedAt point -> Some point
                | RootOrigin
                | EntryOrigin -> None

            match storedIn with
            | StoredInto(target, _) ->
                partitionAliases.Add(evaluation, loanValue, prefix, selection, target, issuePoint, pointId)
            // A retained partition result loaded from a local reaches the
            // container through that local's carriers (forwardLoans).
            | RetainedInto _ -> ()

            handledPartitionNext <-
                match loanValue.Kind with
                | MirUnary(MirMutableSpanNext, _) -> true
                | _ -> false
        | _ when recovered -> ()
        | MirBinary(operand, MirMutableSpanSplitAt, split), Some issuePoint ->
            partitionSplitAt pointId issuePoint storedIn prefix selection loanValue operand split
        | MirBinary(operand, MirMutableSpanGetDisjointMut, _), Some issuePoint ->
            partitionGetDisjointMut pointId issuePoint storedIn prefix selection loanValue operand
        | MirUnary(MirMutableSpanNext, operand), Some issuePoint ->
            partitionNext pointId issuePoint storedIn prefix selection loanValue operand
            handledPartitionNext <- true
        | _ -> ()

        handledPartitionNext

    // Whether a compiler-known view's operand is static data, through nested views and
    // passes: a string literal or a code address, which needs no caller-owned place.
    let rec private staticViewOperand typeDefinitions (operand: MirValue) =
        MirValue.isStaticConstant operand
        || match operand.Kind with
           | MirPass(_, _, _, _, nested)
           | MirTransfer(_, _, nested) -> staticViewOperand typeDefinitions nested
           // Any other form is static only as a compiler-known view of static data.
           | MirConstantParameter _
           | MirScalarConstantRecipe _
           | MirFloatConstant _
           | MirInt32Constant _
           | MirInt64Constant _
           | MirUnsignedConstant _
           | MirStringConstant _
           | MirBooleanConstant _
           | MirUnitConstant
           | MirLoadLocal _
           | MirFunctionAddress _
           | MirInterfaceMethodAddress _
           | MirCall _
           | MirCallableCall _
           | MirClosedThunk _
           | MirInterfaceCall _
           | MirOpaquePack _
           | MirErasedPack _
           | MirUnary _
           | MirBinary _
           | MirAtomicOperation _
           | MirFloatOperation _
           | MirIntegerNamed _
           | MirStructuredCallbackScope _
           | MirProduct _
           | MirFixedArrayValue _
           | MirFixedArrayRepeat _
           | MirField _
           | MirSumCase _
           | MirCaseTest _
           | MirCasePayload _
           | MirInvokeSuccess _
           | MirInvokeFailure _
           | MirAwait _
           | MirScratchAllocator _ ->
               compilerKnownLoan typeDefinitions operand
               |> Option.exists (fun (nested, _, _) -> staticViewOperand typeDefinitions nested)

    // The loans of one recovered compiler-known view, for its selected carrier.
    let private issueCompilerKnownLoans
        (context: LoanIssueContext)
        pointId
        afterPoint
        (storedIn: LoanCarrier)
        handledPartitionNext
        (loanValue: MirValue, prefix, selection, origin)
        =
        let origins = context.Origins
        let recovery = context.Recovery
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let appendProjections = appendProjections typeDefinitions
        let compilerKnownLoan = compilerKnownLoan typeDefinitions
        let affineValue = affineValueFor origins.Blocks origins.Affine
        // An observed receiver can be a checked element, including through a field.
        // Resolve that physical place with the same authenticated facts as a call.
        let place = argumentPlace typeDefinitions origins.Blocks origins.Affine
        let state = context.State
        let issues = state.Issues
        let sharedLoanBackings = state.SharedLoanBackings
        let loanKills = state.LoanKills
        let retainedBackingByLocal = context.RetainedBackingByLocal
        let recoveryProblem = recovery.Problem

        match compilerKnownLoan loanValue, afterPoint with
        | Some(operand, kinds, targetPath), Some issuePoint when not handledPartitionNext ->
            let sourcePlace =
                compilerKnownOperandPlace typeDefinitions place affineValue operand
                |> Option.map (compilerKnownLoanSource affineValue loanValue)

            let rawPointer = isRawPointerType context loanValue.Type

            match
                sourcePlace,
                (appendProjections loanValue.Type targetPath []
                 |> Option.bind (selectedCarrier prefix selection)
                 |> Option.map (LoanCarrier.at storedIn))
            with
            | Some _, Some carrier when rawPointer && not (carriesRawPointer context carrier) -> ()
            // A view of static data (a string literal's bytes, BorrowCalls.staticBoundary's
            // rule) is backed by storage that outlives every local: it borrows no place.
            | None, _ when staticViewOperand typeDefinitions operand -> ()
            | Some source, Some carrier ->
                for kind in kinds do
                    let loan = LoanId.create state.NextLoan
                    state.NextLoan <- state.NextLoan + 1

                    issues.Add(
                        { Loan = loan
                          Place = source
                          Kind = kind
                          Point = issuePoint },
                        ResizeArray [ carrier ]
                    )

                    addAuthority context pointId origin loanValue loan issuePoint

                    if rawPointer then
                        state.RawPointerLoans.Add loan |> ignore

                    if
                        kind = BackingLoan
                        || match loanValue.Kind with
                           | MirUnary(MirSharedGet, _) -> true
                           | _ -> false
                    then
                        match retainedBackingByLocal.TryGetValue source.Root with
                        | true, backing ->
                            sharedLoanBackings.Add(loan, backing)

                            if kind = BackingLoan && not (recovery.MutableLocals.Contains carrier.Root) then
                                retainedBackingByLocal[carrier.Root] <- backing
                        | _ -> ()

                    LoanCarrier.kill storedIn
                    |> Option.iter (fun point -> loanKills.Add(loan, point))
            | _ ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 invalid compiler-known view source"
        | _ -> ()

    // A result that borrows a source keeps the source's carrier guards live with it: a
    // callable's captured backing, and a held-token reborrow the source carries (OD2b,
    // G4B2B3: in `var t = Holder { Span: h.Span }; var r = Ret(change t)` the result
    // reaches the token through the local, so the holder cannot write while it lives).
    let private retainCarriedLoans (context: LoanIssueContext) (source: Place) (carrier: Place) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let issues = context.State.Issues
        let carrierGuardIds = context.State.CarrierGuardIds
        let heldTokenLoans = context.State.HeldTokenLoans

        let callableSource =
            Map.tryFind source.Root context.State.LocalTypes
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirCallable _ -> true
                | _ -> false)

        for guard, guardCarriers in issues |> Seq.toList do
            let retained =
                if heldTokenLoans.Contains guard.Loan then
                    guardCarriers |> Seq.exists (Relations.placeOverlaps source)
                else
                    callableSource
                    && carrierGuardIds.Contains guard.Loan
                    && (guardCarriers |> Seq.exists (carries source))

            if retained && not (guardCarriers.Contains carrier) then
                guardCarriers.Add carrier

    // A returned Disjoint pair names two authenticated exclusive results.
    let private addReturnedDisjointLoans
        (context: LoanIssueContext)
        boundaryRelations
        (returnedExclusiveLoans: Dictionary<BoundaryPlace, LoanId list>)
        (unselectedTargets: HashSet<BoundaryPlace>)
        =
        let disjointLoans = context.State.DisjointLoans
        let recoveryProblem = context.Recovery.Problem

        for relation in boundaryRelations do
            match relation with
            | Disjoint(({ Root = ResultRoot } as left), ({ Root = ResultRoot } as right)) ->
                match returnedExclusiveLoans.TryGetValue left, returnedExclusiveLoans.TryGetValue right with
                | (true, leftLoans), (true, rightLoans) ->
                    for leftLoan in leftLoans do
                        for rightLoan in rightLoans do
                            disjointLoans.Add(leftLoan, rightLoan)
                | _ when unselectedTargets.Contains left || unselectedTargets.Contains right -> ()
                | _ ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 Disjoint targets must name authenticated exclusive results"
            | _ -> ()

    // A read-only Copy descriptor held by value (a Span, a string view, or a view struct
    // whose borrowed paths are all its descriptor fields) is copied, not borrowed in
    // place: copying a descriptor transfers its existing backing and carried loans
    // (borrowing.md). A call result that names such a source path with the same type
    // therefore carries the loans the source place carries, as `let w = h.B` does,
    // instead of a loan of the argument's own storage. A View of a slot, a pointer, and
    // a view struct that is itself the borrowed leaf keep the storage loan.
    let private copiedDescriptor (context: LoanIssueContext) kind (source: Place) (carrier: Place) =
        let recovery = context.Recovery
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let fixedArrays = context.Origins.Boundary.FixedArrays

        let placeType (place: Place) =
            Map.tryFind place.Root context.State.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeDefinitions fixedArrays typeId place.Projections)

        let classifier =
            MirParameterPassing.borrowClassifier
                recovery.Builtins.StringView
                (fun _ -> false)
                typeDefinitions
                fixedArrays

        let descriptor typeId =
            typeId = recovery.Builtins.StringView
            || match Map.tryFind typeId typeDefinitions with
               | Some { Kind = MirSpan _ } -> true
               | Some { Kind = MirViewStruct } ->
                   BodylessReading.borrowedPaths classifier.BorrowShape typeId
                   |> Option.exists (List.forall (fst >> List.isEmpty >> not))
               | _ -> false

        (kind = SharedLoan || kind = BackingLoan)
        && match placeType source, placeType carrier with
           | Some sourceType, Some carrierType when sourceType = carrierType ->
               descriptor sourceType
               && MirRelationCatalog.lendsShared
                   typeDefinitions
                   classifier
                   (concreteCopyQuery recovery.Builtins typeDefinitions fixedArrays)
                   sourceType
           | _ -> false

    // One loan of a copied descriptor's source issued again for its carrier at the
    // call's point, ended where the carrier's store executes again.
    let private issueCopiedDescriptorLoan (context: LoanIssueContext) (descriptor: CopiedDescriptor) guard =
        let state = context.State
        let loan = LoanId.create state.NextLoan
        state.NextLoan <- state.NextLoan + 1

        state.Issues.Add(
            { guard with
                Loan = loan
                Point = descriptor.IssuePoint },
            ResizeArray [ descriptor.Carrier ]
        )

        let allocationBacking = state.AllocationBackingLoans.Contains guard.Loan

        if allocationBacking then
            state.AllocationBackingLoans.Add loan |> ignore

        context.CopiedDescriptorLoans.Add(
            (descriptor.IssuePoint, descriptor.Carrier, guard.Place, guard.Kind, allocationBacking)
        )
        |> ignore

        LoanCarrier.kill descriptor.StoredIn
        |> Option.iter (fun point -> state.LoanKills.Add(loan, point))

    // Where a recovered call read its arguments: where it was evaluated (this store, or
    // the reaching definition it was recovered through), at its producing terminator for
    // a terminator call.
    let private callReadPoint (context: LoanIssueContext) storePoint recoveredOrigin (call: MirValue) =
        let evaluatedAt =
            match recoveredOrigin with
            | DefinedAt point -> point
            | EntryOrigin
            | RootOrigin -> storePoint

        let graph =
            graphFor context.Recovery.Boundary context.Recovery.Graphs context.Recovery.Function

        valueProducerPoint graph (Some evaluatedAt) call
        |> Option.defaultValue evaluatedAt

    // Whether a loan the source carries through `carrier` reaches the descriptor's read.
    // Memoized: during collection the carrier origins hold only the store facts, so the
    // answer is fixed for one (loan, carrier, read point).
    let private reachesCopiedRead
        (context: LoanIssueContext)
        (descriptor: CopiedDescriptor)
        (guard: LoanIssue)
        carrier
        =
        let key = guard.Loan, carrier, descriptor.ReadPoint

        match context.CopiedDescriptorReach.TryGetValue key with
        | true, reaches -> reaches
        | _ ->
            let reaches =
                carrierReaches context.Recovery context.State.CarrierOrigins guard carrier descriptor.ReadPoint

            context.CopiedDescriptorReach[key] <- reaches
            reaches

    // The one copy rule of a copied descriptor: every loan (not a carrier guard) whose
    // carrier overlaps the source and whose store reaches the call's read is issued again
    // for the result's carrier, once per (point, carrier, place, kind, allocation backing).
    // A loan whose store cannot reach the read (an overwritten earlier value of the source)
    // is not copied; carrierReaches answers true where it has no store facts. Returns
    // whether a loan was copied.
    let private copyReachingLoans (context: LoanIssueContext) (descriptor: CopiedDescriptor) =
        let state = context.State
        let mutable copied = false

        for guard, guardCarriers in state.Issues |> Seq.toList do
            if
                not (state.CarrierGuardIds.Contains guard.Loan)
                && not (
                    context.CopiedDescriptorLoans.Contains(
                        (descriptor.IssuePoint,
                         descriptor.Carrier,
                         guard.Place,
                         guard.Kind,
                         state.AllocationBackingLoans.Contains guard.Loan)
                    )
                )
                && guardCarriers
                   |> Seq.exists (fun carrier ->
                       Relations.placeOverlaps descriptor.Source carrier
                       && reachesCopiedRead context descriptor guard carrier)
            then
                issueCopiedDescriptorLoan context descriptor guard
                copied <- true

        copied

    // The carrier of a copied descriptor carries every loan the source place carries at
    // the call's read: each is issued again for the new carrier at the call's point, so a
    // later kill of the source's carrier (`v = Rest(v)`) does not end it. The rule is
    // copyReachingLoans. It runs here over the loans already issued, so the later source
    // forms of this collection (partitions, aliases, scratch checks) see the copies, and
    // issueCopiedDescriptorLoans completes it after collection.
    let private forwardCopiedDescriptor (context: LoanIssueContext) (descriptor: CopiedDescriptor) =
        context.CopiedDescriptors.Add descriptor
        copyReachingLoans context descriptor |> ignore

    // A changed root carries what its parts carried (changeAuthorityRoots) before a copied
    // descriptor of it reads them; each widened carrier is entered at the change point.
    // Forwarding applies the same rule to the carriers it adds. The reach memo assumed store
    // facts only, so it is cleared after the widening.
    let private widenCollectedChangeRoots (context: LoanIssueContext) entries =
        let recovery = context.Recovery
        let state = context.State

        let changeAuthority =
            changeAuthorityPoints
                context.Origins
                recovery
                (graphFor recovery.Boundary recovery.Graphs recovery.Function)
                entries

        let enter point (issue: LoanIssue) (carriers: ResizeArray<Place>) (target: Place) =
            let added = not (carriers.Contains target)

            if added then
                carriers.Add target

            let forwarded = state.CarrierOrigins.ForwardedAt

            let entered =
                match forwarded.TryGetValue((issue.Loan, target.Root)) with
                | true, points -> points.Add point
                | false, _ ->
                    forwarded.Add((issue.Loan, target.Root), HashSet [ point ])
                    true

            added || entered

        widenChangedRoots
            context.Origins
            recovery
            state
            (fun issue carrier at -> carrierReaches recovery state.CarrierOrigins issue carrier at)
            enter
            changeAuthority
        |> ignore

        context.CopiedDescriptorReach.Clear()

    // Copied descriptors also read the carriers forwarding adds (a directly invoked closure's
    // capture store, a forwarded store, a widened Change root): forwarding re-applies
    // copyReachingLoans in its fixpoint through this function. The reach memo is cleared
    // first, since forwarding adds the entered points it treated as fixed.
    let private recopyDescriptors (context: LoanIssueContext) () =
        context.CopiedDescriptorReach.Clear()
        let mutable changed = false

        for descriptor in context.CopiedDescriptors |> Seq.toList do
            if copyReachingLoans context descriptor then
                changed <- true

        changed

    // Issue order is entry order, so a loan a later store gives a copied descriptor's
    // source (the loop-carried `s = list.AsSpan()` read by `let v = Pass(s)` on the next
    // trip, LOOP-CALL-RESULT-ORIGINS-001) was not issued when forwardCopiedDescriptor ran.
    // After collection every descriptor applies copyReachingLoans again, to a fixpoint:
    // a copy for one descriptor can be the source loan of another (`Pass(Pass(s))`).
    let private issueCopiedDescriptorLoans (context: LoanIssueContext) =
        let mutable changed = context.CopiedDescriptors.Count > 0

        while changed do
            changed <- false

            for descriptor in context.CopiedDescriptors do
                if copyReachingLoans context descriptor then
                    changed <- true

    // The loans of one recovered borrowing call result, per result relation, for
    // the carrier its stored selection retains.
    // A call result stored into a carrier that needs a guard (needsCarrierGuard) keeps
    // the carrier itself borrowed while the result's loans live in it.
    let private issueResultCarrierGuard (context: LoanIssueContext) storedIn carrier point =
        let state = context.State

        if LoanCarrier.local storedIn |> Option.exists (needsCarrierGuard context) then
            let guard = LoanId.create state.NextLoan
            state.NextLoan <- state.NextLoan + 1
            state.CarrierGuardIds.Add guard |> ignore

            state.Issues.Add(
                { Loan = guard
                  Place = carrier
                  Kind = SharedLoan
                  Point = point },
                ResizeArray [ carrier ]
            )

            LoanCarrier.kill storedIn
            |> Option.iter (fun kill -> state.LoanKills.Add(guard, kill))

    // A claim retained from an owner (`state.Retain()`) keeps that owner's allocation
    // backing: the owner is the value whose place the backing walk reads.
    let private retainedOwner (value: MirValue) =
        match value.Kind with
        | MirUnary(MirSharedRetain, owner) -> owner
        | _ -> value

    // Whether a call result path holds no view (v11): its type cannot carry one. A callable
    // is excluded too (rev-residuals-1 P3-2): its environment may hold views, which only a
    // borrow relation describes, so it keeps the conservative reading.
    let private targetTypeAt (context: LoanIssueContext) targetType (target: BoundaryPlace) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        targetType
        |> Option.bind (fun targetType ->
            appendProjections typeDefinitions targetType target.Path []
            |> Option.bind (typeAtPlace typeDefinitions context.Origins.Boundary.FixedArrays targetType))

    let private holdsNoView (context: LoanIssueContext) targetType (target: BoundaryPlace) =
        targetTypeAt context targetType target
        |> Option.exists (fun typeId ->
            not (canCarryView context.Recovery typeId)
            && not (context.Recovery.CallableTypes.Contains typeId))

    // CRS1's required narrowing (precision/v11-call-result-backing-loan): a result path
    // that holds no view, backed by a non-transfer source that is a local of this body and
    // no allocator, lives in the source's allocations, not in its storage. Its backing
    // loans are the backing the source carries instead of a loan of the source place: each
    // loan a carrier of the source holds (the result's carrier holds it too), a backing
    // loan of each parameter the source's allocation backing recovers to, which the export
    // check authenticates as a loan of that parameter, and the carried backing of each local
    // allocation-backed owner it recovers to. A source whose backing does not recover to
    // these and issued call results keeps its place loan (None).
    let private resultSourceBacking
        (context: LoanIssueContext)
        pointId
        tokenFreeResult
        (argument: MirValue)
        (source: Place)
        =
        let recovery = context.Recovery
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let viewOfLoanFreeElements typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirView element)
            | Some(MirMutView element)
            | Some(MirSpan element)
            | Some(MirMutableSpan element) -> not (canCarryLoan recovery Set.empty element)
            | _ -> false

        let parameters = recovery.Function.Parameters |> List.map _.LocalId |> Set.ofList

        let takeParameters =
            recovery.Function.Parameters
            |> List.filter (fun parameter -> parameter.Mode = Take)
            |> List.map _.LocalId
            |> Set.ofList

        let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function

        if parameters.Contains source.Root then
            None
        else
            recoverAllocationBacking
                recovery
                (fun _ -> false)
                (Set.singleton recovery.Function.FunctionId)
                graph
                (Some pointId)
                (Some pointId)
                argument
            |> List.fold
                (fun found (value: MirValue, _, _, origin) ->
                    found
                    |> Option.bind (fun places ->
                        let leafValue = retainedOwner value

                        match place typeDefinitions [] leafValue with
                        // The source itself, the walk's root.
                        | Some leaf when leaf.Root = source.Root && origin = RootOrigin -> Some places
                        // A Take input's value transferred into the source: the body's
                        // contract states that transfer (BA1), which the export check
                        // compares with the inferred one.
                        | Some leaf when takeParameters.Contains leaf.Root -> Some places
                        | Some leaf when parameters.Contains leaf.Root ->
                            Some(BackingParameter { leaf with Projections = [] } :: places)
                        // A local allocation-backed owner of this body (a Shared the source
                        // retained a claim of): the result keeps the backing that local
                        // carries (its carriers' loans), not a loan of its place, which dies
                        // at its scope end while the claim does not.
                        | Some leaf when recovery.AllocationBackedTypes.Contains leafValue.Type ->
                            Some(BackingLocal { leaf with Projections = [] } :: places)
                        | _ when (resolvedCall context.Origins value).IsSome -> Some places
                        | _ when not (canCarryLoan recovery Set.empty value.Type) -> Some places
                        // A view the source holds whose elements carry no loan, for a result
                        // that holds no write token either (a zero-length token array holds no
                        // view yet is one): it keeps nothing of what that view borrows (CRS1's
                        // narrowing, BP-R245). A view of loan-carrying
                        // elements (a claim's backing the result may share) keeps the place loan.
                        | _ when tokenFreeResult && viewOfLoanFreeElements value.Type -> Some places
                        | _ -> None))
                (Some [])
            |> Option.map List.distinct

    // v11 (precision/v11-call-result-backing-loan): the backing leaves a backing loan of a
    // result path that holds no view recovers to from a source that is no storage
    // destination (resultSourceBacking), or None: the loan of the source place.
    let private resultBackingLeaves
        (context: LoanIssueContext)
        pointId
        (signature: BoundarySignature)
        arguments
        targetType
        isAllocationSource
        kind
        target
        sourceBoundary
        (source: Place)
        =
        if
            kind = BackingLoan
            && not (isAllocationSource sourceBoundary)
            && holdsNoView context targetType target
        then
            BoundarySignature.item signature.HasReceiver sourceBoundary arguments
            |> Option.bind (fun argument ->
                let tokenFreeResult =
                    targetTypeAt context targetType target
                    |> Option.exists (holdsWriteToken context.Origins >> not)

                resultSourceBacking context pointId tokenFreeResult argument source)
        else
            None

    // Every backing a carrier of `source` holds is held by `carrier` too: a result that holds
    // no view keeps the backing the source carries (CRS1's required narrowing, BP-R245), never
    // a view loan the source holds of a place that holds nothing backed (a shared or exclusive
    // loan of plain data). A view loan of a place that can hold a loan, a claim or a callable
    // stays: the result may share what that place keeps (a captured claim's scratch backing).
    let private retainSourceBacking (context: LoanIssueContext) (source: Place) carrier =
        let state = context.State
        let recovery = context.Recovery
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let plainData (place: Place) =
            Map.tryFind place.Root state.LocalTypes
            |> Option.bind (fun rootType ->
                typeAtPlace typeDefinitions context.Origins.Boundary.FixedArrays rootType place.Projections)
            |> Option.exists (fun typeId ->
                not (canCarryLoan recovery Set.empty typeId)
                && not (recovery.AllocationBackedTypes.Contains typeId)
                && not (recovery.CallableTypes.Contains typeId))

        let backing (issue: LoanIssue) =
            state.AllocationBackingLoans.Contains issue.Loan
            || (match issue.Kind with
                | SharedLoan
                | ExclusiveLoan -> not (plainData issue.Place)
                | BackingLoan
                | InvalidationLoan
                | NextChangeRetentionLoan
                | ResetInvalidationLoan
                | ResetRetentionLoan
                | GenerationBoundLoan
                | RewindInvalidationLoan
                | RewindRetentionLoan
                | ReleaseInvalidationLoan
                | ReleaseRetentionLoan -> true)

        for issue, carriers in state.Issues |> Seq.toList do
            if
                backing issue
                && carriers |> Seq.exists (carries source)
                && not (carriers.Contains carrier)
            then
                carriers.Add carrier

    // A v11 result's backing (resultSourceBacking): the source's carried loans, a backing
    // loan of each parameter leaf (an allocation backing loan for an allocator parameter)
    // and the carried loans of each local leaf.
    let private issueBackingLeaves (context: LoanIssueContext) issueAs (source: Place) carrier leaves =
        let isAllocator (leaf: Place) =
            context.Recovery.Function.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = leaf.Root
                && parameter.Type = context.Recovery.Builtins.Allocator)

        retainSourceBacking context source carrier

        for leaf in leaves do
            match leaf with
            | BackingParameter leaf -> issueAs (isAllocator leaf) leaf carrier
            | BackingLocal leaf -> retainSourceBacking context leaf carrier

    // BP-R202, CRS1: a value whose concrete type holds no view cannot point into any place, so
    // its only dependency on a call's argument is that argument's backing. An access atom of a
    // call's result contract (one generic over its payload, `List[T].Next` read at
    // `T = Box[i32]`) whose target holds no view is issued as that backing, and not at all beside
    // a BackedBy atom that already states it (None). Not a template's open type (BP-R195: it may
    // hold a view once substituted), nor a type that may hold a write token or a callable
    // (writeTokenHolderTypes fails closed), nor a contract with a Disjoint, whose exclusive loans
    // it pairs; those keep the atom's own kind. Only an inferred contract is read so (CO-R96): a
    // stated `borrows` is exact for direct callers (a published ceiling reserves the freedom to
    // add a view later, borrowing.md), and so is every contract whose state is unknown (callable,
    // interface and initializer readings). The same holds for failure-payload atoms (FR1 reads
    // them result-shaped through the same call).
    let private accessIssueKind (context: LoanIssueContext) inferred targetType relations kind target source =
        // BP-R227: open at any depth (`Wrap[T]`, `Option[L.Out]`), not only at the top.
        let openTemplateType =
            MirFacts.holdsOpenTemplateType
                context.Recovery.TypeParameters
                context.Recovery.Boundary.TypeApplications
                context.Origins.Boundary.Calls.Definitions
                context.Recovery.Boundary.FixedArrays

        let concreteNoView =
            holdsNoView context targetType target
            && targetTypeAt context targetType target
               |> Option.exists (fun typeId ->
                   not (openTemplateType typeId)
                   && not (context.Recovery.WriteTokenHolderTypes.Contains typeId))
            && not (
                relations
                |> List.exists (function
                    | Disjoint _ -> true
                    | _ -> false)
            )

        let backedBy =
            relations
            |> List.exists (function
                | BackedBy(backed, sources) -> backed = target && List.contains source sources
                | _ -> false)

        if not inferred || not concreteNoView then Some kind
        elif backedBy then None
        else Some BackingLoan

    // Whether the call that produced `recovered` (a direct call, or the invoke a result or a
    // failure payload comes from) has an inferred result contract (BorrowCallFacts.RelationsStated).
    let private inferredCallContract (context: LoanIssueContext) (recovered: MirValue) =
        let origins = context.Origins

        let invokeTarget predecessor =
            Map.tryFind predecessor origins.Blocks
            |> Option.bind _.Terminator
            |> Option.bind (fun terminator ->
                match BorrowForms.terminatorCall terminator with
                | ValueCall.DirectCall(target, _) -> Some target
                | _ -> None)

        let target =
            match BorrowForms.call recovered, BorrowForms.invokeFailure recovered with
            | ValueCall.DirectCall(target, _), _ -> Some target
            | ValueCall.InvokedCall predecessor, _
            | ValueCall.NotACall, Some predecessor -> invokeTarget predecessor
            | _ -> None

        target |> Option.exists (origins.Boundary.Calls.RelationsStated >> not)

    let private issueCallResultLoans
        (context: LoanIssueContext)
        pointId
        (afterPoint: PointId option)
        (storedIn: LoanCarrier)
        (recovered: MirValue, prefix, selection, origin)
        =
        let origins = context.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let appendProjections = appendProjections typeDefinitions
        let boundaryPlaces = boundaryPlaces origins
        let staticBoundary = staticBoundary origins
        let resolvedCall = resolvedCall origins
        let state = context.State
        let issues = state.Issues
        let loanKills = state.LoanKills
        let recoveryProblem = context.Recovery.Problem
        let parameterRoles = resolvedParameterRoles origins recovered

        match resolvedCall recovered with
        | Some(signature, resultType, relations, _, arguments) ->
            let isAllocationBackingSource sourceBoundary =
                BoundarySignature.argumentIndex signature sourceBoundary
                |> Option.bind (fun index -> parameterRoles |> Option.bind (List.tryItem index))
                |> Option.exists ((=) StorageDestination)

            let returnedExclusiveLoans = Dictionary<BoundaryPlace, LoanId list>()
            let unselectedTargets = HashSet<BoundaryPlace>()

            // An initialized array result carries its loans in every element.
            let initialized =
                match recovered.Kind with
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.bind (fun block -> initializationDescriptor typeDefinitions block.Terminator)
                    |> Option.isSome
                | _ -> false

            // The initializer's contract names paths of one element: they resolve in the
            // element type and are carried by every element of the array result.
            let targetType =
                match initialized, Map.tryFind resultType typeDefinitions with
                | true, Some { Kind = MirOwnedArray element } -> Some element
                | true, _ -> None
                | false, _ -> Some resultType

            // Some(None): the stored selection does not retain this target.
            let carrierFor (target: BoundaryPlace) =
                targetType
                |> Option.bind (fun targetType -> appendProjections targetType target.Path [])
                |> Option.map (fun path ->
                    let path =
                        if initialized then
                            RangeProjection(0UL, System.UInt64.MaxValue) :: path
                        else
                            path

                    selectedCarrier prefix selection path |> Option.map (LoanCarrier.at storedIn))

            // v11: the backing leaves of a backing-only result source (resultBackingLeaves).
            let backingLeaves =
                resultBackingLeaves context pointId signature arguments targetType isAllocationBackingSource

            let add kind target sourceBoundary =
                let issueAs allocation source carrier =
                    retainCarriedLoans context source carrier

                    let loan = LoanId.create state.NextLoan
                    state.NextLoan <- state.NextLoan + 1

                    issues.Add(
                        { Loan = loan
                          Place = source
                          Kind = kind
                          Point = afterPoint.Value },
                        ResizeArray [ carrier ]
                    )

                    if kind = BackingLoan && allocation then
                        state.AllocationBackingLoans.Add loan |> ignore

                    addAuthority context pointId origin recovered loan afterPoint.Value

                    if kind = ExclusiveLoan then
                        returnedExclusiveLoans[target] <-
                            loan
                            :: (match returnedExclusiveLoans.TryGetValue target with
                                | true, loans -> loans
                                | _ -> [])

                    LoanCarrier.kill storedIn
                    |> Option.iter (fun point -> loanKills.Add(loan, point))

                    issueResultCarrierGuard context storedIn carrier afterPoint.Value

                let issue = issueAs (kind = BackingLoan && isAllocationBackingSource sourceBoundary)

                match boundaryPlaces signature arguments sourceBoundary, carrierFor target with
                | _, Some None -> unselectedTargets.Add target |> ignore
                | Some sources, Some(Some carrier) when afterPoint.IsSome ->
                    sources
                    |> List.iter (fun source ->
                        if copiedDescriptor context kind source carrier then
                            forwardCopiedDescriptor
                                context
                                { StoredIn = storedIn
                                  IssuePoint = afterPoint.Value
                                  ReadPoint = callReadPoint context pointId origin recovered
                                  Source = source
                                  Carrier = carrier }
                        else
                            match backingLeaves kind target sourceBoundary source with
                            | Some leaves -> issueBackingLeaves context issueAs source carrier leaves
                            | None -> issue source carrier)
                | None, _ when staticBoundary signature arguments sourceBoundary -> ()
                | None, Some _ -> rejectTemporary context pointId
                | _ ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 invalid imported boundary place"

            // A transfer source issues no loan of its argument (BA1): the
            // supplied value's own loans reach this store through recovery.
            let boundaryRelations =
                RelationDescriptor.lending signature relations |> RelationDescriptor.relations

            let inferred = inferredCallContract context recovered

            let addAccess kind target source =
                accessIssueKind context inferred targetType boundaryRelations kind target source
                |> Option.iter (fun kind -> add kind target source)

            for relation in boundaryRelations do
                match relation with
                | SharedBorrow(({ Root = ResultRoot } as target), sources) ->
                    sources |> List.iter (addAccess SharedLoan target)
                | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) ->
                    sources |> List.iter (addAccess ExclusiveLoan target)
                | BackedBy(({ Root = ResultRoot } as target), sources) -> sources |> List.iter (add BackingLoan target)
                | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) ->
                    add InvalidationLoan target source
                | InvalidatedBy(({ Root = ResultRoot } as target), event) ->
                    add (invalidationLoanKind event) target (eventPlace event)
                | RetainedUntil(({ Root = ResultRoot } as target), event) ->
                    add (retentionLoanKind event) target (eventPlace event)
                | GenerationBound(({ Root = ResultRoot } as target), source) -> add GenerationBoundLoan target source
                | _ -> ()

            addReturnedDisjointLoans context boundaryRelations returnedExclusiveLoans unselectedTargets
        | _ -> ()

    // Incoming StorageDestination values have no local Scratch owner. The caller
    // instantiates the result relation with its concrete allocator value.
    let private scratchAllocatorOwners (context: LoanIssueContext) (at: PointId) (value: MirValue) =
        let recovery = context.Recovery

        let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function

        let scratchOwners =
            recovery.Function.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local, { Kind = MirScratchAllocator(owner, _) }) | MirStoreLocal(local,
                                                                                                       { Kind = MirScratchAllocator(owner,
                                                                                                                                    _) })) when
                    local = owner
                    ->
                    Some local
                | (MirInitializeLocal _ | MirStoreLocal _)
                | MirStoreField _
                | MirRegisterCleanup _
                | MirDeclareLocal _
                | MirSnapshotLocal _
                | MirEvaluate _
                | MirRunCleanups _
                | MirRetireLocal _
                | MirStorageDead _
                | MirReserveArgument _
                | MirReleaseArgument _
                | MirStorageReclaim _
                | MirCancellationSnapshot _
                | MirSuspendPoint _ -> None)
            |> Set.ofList

        let rec find (seen: Set<LocalId>) (value: MirValue) (at: PointId) =
            match value.Kind with
            | MirScratchAllocator(owner, _) -> Some [ owner ]
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested) -> find seen nested at
            | MirLoadLocal local -> findLocal seen local at
            | MirConstantParameter _
            | MirScalarConstantRecipe _
            | MirFloatConstant _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant
            | MirFunctionAddress _
            | MirInterfaceMethodAddress _
            | MirCall _
            | MirCallableCall _
            | MirClosedThunk _
            | MirInterfaceCall _
            | MirUnary _
            | MirBinary _
            | MirAtomicOperation _
            | MirFloatOperation _
            | MirIntegerNamed _
            | MirStructuredCallbackScope _
            | MirProduct _
            | MirFixedArrayValue _
            | MirFixedArrayRepeat _
            | MirField _
            | MirSumCase _
            | MirCaseTest _
            | MirCasePayload _
            | MirInvokeSuccess _
            | MirInvokeFailure _ -> Some []
            | MirAwait _ -> MirAsync.unstrippedAwait value

        and findLocal (seen: Set<LocalId>) local (at: PointId) =
            if Set.contains local seen then
                None
            // A scratch block's own allocator local names its block for the whole block:
            // no store or callable invocation changes which allocation it is (G10B2).
            elif scratchOwners.Contains local then
                Some [ local ]
            // A Look parameter is never rebound, not even by a callable call whose captures
            // the reaching-store walk cannot see: it is the caller's allocator, which no
            // scratch block of this body backs (G5B).
            elif
                recovery.Function.Parameters
                |> List.exists (fun parameter -> parameter.LocalId = local && parameter.Mode = Look)
            then
                Some []
            else
                let definitions, unknown, incoming, mutations, _ =
                    storesReaching recovery graph at local []

                if unknown || not mutations.IsEmpty then
                    None
                else
                    let incomingOwners =
                        if not incoming then
                            Some []
                        elif
                            recovery.Function.Parameters
                            |> List.exists (fun parameter -> parameter.LocalId = local)
                        then
                            Some []
                        else
                            None

                    definitions
                    |> List.fold
                        (fun owners (definitionPoint, initializer, path) ->
                            if path.IsEmpty then
                                Option.map2 (@) owners (find (Set.add local seen) initializer definitionPoint)
                            else
                                None)
                        incomingOwners
                    |> Option.map List.distinct

        find Set.empty value at

    let private scratchStorageCreationArguments (origins: BorrowOriginFacts) (value: MirValue) =
        match BorrowForms.call value with
        | ValueCall.InvokedCall predecessor ->
            Map.tryFind predecessor origins.Blocks
            |> Option.bind (fun block ->
                match block.Terminator with
                | Some(MirBoxCreate(_, _, arguments, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> Some arguments
                | Some(MirInvoke _)
                | Some(MirInvokeNoPanic _)
                | Some(MirInvokePanic _)
                | Some(MirInvokeFailurePanic _)
                | Some(MirInterfaceInvoke _)
                | Some(MirInterfaceInvokeNoPanic _)
                | Some(MirInterfaceInvokePanic _)
                | Some(MirInterfaceInvokeFailurePanic _)
                | Some(MirCallableInvoke _)
                | Some(MirCheckedBinary _)
                | Some(MirCheckedBinaryFailure _)
                | Some(MirCheckedRefCount _)
                | Some(MirListReserve _)
                | Some(MirSystemListReserve _)
                | Some(MirSmallListAdd _)
                | Some(MirSmallListSet _)
                | Some(MirTryResult _)
                | Some(MirReturn _)
                | Some(MirFail _)
                | Some MirPanic
                | Some MirTrap
                | Some(MirGoto _)
                | Some(MirBranch _)
                | Some MirUnreachable
                | None -> None)
        | ValueCall.DirectCall _
        | ValueCall.InterfaceCall _
        | ValueCall.CallableCall _
        | ValueCall.ScopeCall _
        | ValueCall.NotACall -> None

    let private scratchEvaluationPoint (context: LoanIssueContext) fallback (value: MirValue) =
        match BorrowForms.call value with
        | ValueCall.InvokedCall predecessor ->
            Map.tryFind predecessor context.Origins.Blocks
            |> Option.bind (fun block ->
                match context.Recovery.PointIds.TryGetValue((predecessor, block.Instructions.Length)) with
                | true, point -> Some point
                | _ -> None)
            |> Option.defaultValue fallback
        | ValueCall.DirectCall _
        | ValueCall.InterfaceCall _
        | ValueCall.CallableCall _
        | ValueCall.ScopeCall _
        | ValueCall.NotACall -> fallback

    let private scratchStorageResultPaths (context: LoanIssueContext) value call =
        let signature, resultType, relations, _, callArguments = call
        let directArguments = scratchStorageCreationArguments context.Origins value
        let arguments = directArguments |> Option.defaultValue callArguments
        let roles = resolvedParameterRoles context.Origins value

        match roles with
        | Some roles when roles.Length = arguments.Length ->
            let storageArguments =
                roles
                |> List.indexed
                |> List.choose (fun (index, role) ->
                    if role = StorageDestination then
                        List.tryItem index arguments
                    else
                        None)

            if storageArguments.IsEmpty then
                None
            else
                let isStorageSource source =
                    BoundarySignature.argumentIndex signature source
                    |> Option.bind (fun index -> List.tryItem index roles)
                    |> Option.exists ((=) StorageDestination)

                let directCreation = directArguments.IsSome
                let appendProjections = appendProjections context.Origins.Boundary.Calls.Definitions

                let paths =
                    RelationDescriptor.relations relations
                    |> List.choose (function
                        | Owned { Root = ResultRoot; Path = path } -> Some path
                        | (BackedBy({ Root = ResultRoot; Path = path }, sources) | SharedBorrow({ Root = ResultRoot
                                                                                                  Path = path },
                                                                                                sources) | ExclusiveBorrow({ Root = ResultRoot
                                                                                                                             Path = path },
                                                                                                                           sources)) when
                            directCreation || List.exists isStorageSource sources
                            ->
                            Some path
                        | _ -> None)
                    |> List.distinct
                    |> List.choose (fun path -> appendProjections resultType path [])

                if paths.IsEmpty && directArguments.IsSome then
                    // The exact owner-creation terminator initializes this result's
                    // storage, including OwnedArray's callback initializer. Its result
                    // path is backed by the destination even though the initializer
                    // call, which owns element payload loans, has a separate descriptor.
                    Some([ [] ], storageArguments)
                elif paths.IsEmpty then
                    None
                else
                    Some(paths, storageArguments)
        | _ -> None

    // The scratch allocator owners of this body that back a value at the exact
    // selected result paths of the storage-destination calls it was produced by,
    // recovered by the shared borrow-value owner: (carrier path, owner) pairs. An
    // unresolved backing source is a recovery problem (fail closed).
    let private scratchBackingOwners (context: LoanIssueContext) pointId (root: MirValue) =
        let recovery = context.Recovery
        let origins = context.Origins

        let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function

        // An allocator passed to an ordinary parameter has no relation that states
        // what the result keeps of it (only a StorageDestination's does), so a scratch
        // allocator there conservatively backs the whole result, when the result can
        // carry backing at all: a view or what can hold one, an allocation-backed owner
        // or a callable (canCarryLoan, as callRetentions reads it). A scalar result keeps nothing.
        let ordinaryAllocatorArguments (value: MirValue) (call: _ * _ * _ * _ * MirValue list) =
            let _, _, _, _, callArguments = call

            match resolvedParameterRoles origins value with
            | Some roles when
                roles.Length = callArguments.Length
                && (canCarryLoan recovery Set.empty value.Type
                    || recovery.CallableTypes.Contains value.Type)
                ->
                List.zip roles callArguments
                |> List.filter (fun (role, argument) ->
                    role <> StorageDestination && argument.Type = recovery.Builtins.Allocator)
                |> List.map snd
            | _ -> []

        let scratchCall value =
            resolvedCall origins value
            |> Option.exists (fun call ->
                (scratchStorageResultPaths context value call).IsSome
                || not (ordinaryAllocatorArguments value call).IsEmpty)

        let recovered, originSites =
            recoverAllocationBackingWithSites
                recovery
                scratchCall
                (Set.singleton recovery.Function.FunctionId)
                graph
                (Some pointId)
                (Some pointId)
                root

        // Beside each (carrier path, owner), the diagnostics-only write-token site
        // whose derived write contributed the backing (C9 bp-r211, first contributor).
        let found =
            ResizeArray<PlaceProjection list * LocalId * (PointId * LocalId) option>()

        let addFound carrierPath owner site =
            if
                not (
                    found
                    |> Seq.exists (fun (path, foundOwner, _) -> path = carrierPath && foundOwner = owner)
                )
            then
                found.Add(carrierPath, owner, site)

        let issueOwners carrierPath at argument site =
            match scratchAllocatorOwners context at argument with
            | None ->
                RecoveryProblem.set recovery.Problem
                <| Some "MIR061 scratch backing source is not resolved at this result"
            | Some owners ->
                for owner in owners do
                    addFound carrierPath owner site

        for entry in recovered do
            let value, prefix, selection, _ = entry

            let site =
                match originSites.TryGetValue entry with
                | true, site -> Some site
                | false, _ -> None

            match resolvedCall origins value with
            | Some call ->
                match scratchStorageResultPaths context value call with
                | Some(paths, storageArguments) ->
                    for path in paths do
                        match selectedCarrier prefix selection path with
                        | None -> ()
                        | Some carrierPath ->
                            let at = scratchEvaluationPoint context pointId value

                            for argument in storageArguments do
                                issueOwners carrierPath at argument site
                | None -> ()

                match selectedCarrier prefix selection [] with
                | Some carrierPath ->
                    let at = scratchEvaluationPoint context pointId value

                    for argument in ordinaryAllocatorArguments value call do
                        match scratchAllocatorOwners context at argument with
                        | Some owners ->
                            for owner in owners do
                                addFound carrierPath owner site
                        | None -> ()
                | None -> ()
            // An allocator the recovery reached (a closure's captured scratch
            // allocator, which an undescribed callable call may allocate its
            // result in) backs the carrier it was recovered for (G10B2). A captured
            // Look parameter is the caller's allocator: no scratch block of this body
            // backs it.
            | None when value.Type = recovery.Builtins.Allocator ->
                let lookParameter (source: Place) =
                    recovery.Function.Parameters
                    |> List.exists (fun parameter -> parameter.LocalId = source.Root && parameter.Mode = Look)

                if not (place origins.Boundary.Calls.Definitions [] value |> Option.exists lookParameter) then
                    issueOwners prefix pointId value site
            | None -> ()

        List.ofSeq found

    // A storage-destination result carries its allocator backing at the exact
    // selected result paths recovered by the shared borrow-value owner.
    let private issueScratchBackingLoans
        (context: LoanIssueContext)
        pointId
        (afterPoint: PointId option)
        (storedIn: LoanCarrier)
        (root: MirValue)
        =
        match afterPoint with
        | None -> ()
        | Some issuePoint ->
            for carrierPath, owner, site in scratchBackingOwners context pointId root do
                let loan = LoanId.create context.State.NextLoan
                context.State.NextLoan <- context.State.NextLoan + 1

                context.State.Issues.Add(
                    { Loan = loan
                      Place = { Root = owner; Projections = [] }
                      Kind = BackingLoan
                      Point = issuePoint },
                    ResizeArray [ LoanCarrier.at storedIn carrierPath ]
                )

                context.State.AllocationBackingLoans.Add loan |> ignore

                // Diagnostics only (C9 bp-r211): the loan keeps its contributing
                // write-token site so the escape can name the token and the call.
                site
                |> Option.iter (fun (point, token) ->
                    BorrowRecoveryFacts.locationOf context.Recovery point
                    |> Option.iter (fun location -> context.State.ScratchRetentionSites[loan] <- (token, location)))

                LoanCarrier.kill storedIn
                |> Option.iter (fun point -> context.State.LoanKills.Add(loan, point))

    // A value that leaves the body (a return or a failure) and is backed by a scratch
    // allocator of this body outlives that scratch region, whose block always ends
    // before the exit. A stored value carries a backing loan that the exports
    // authenticate; a call result returned directly has no carrier, so it is checked
    // here through the same recovery (AllocationBackingEscape PastScratchRegion, SEM351).
    let private rejectExitScratchBacking (context: LoanIssueContext) =
        let recovery = context.Recovery

        for block in recovery.Function.Blocks do
            match block.Terminator with
            | Some(MirReturn value)
            | Some(MirFail value) ->
                match recovery.PointIds.TryGetValue((block.Id, block.Instructions.Length)) with
                | true, point ->
                    match scratchBackingOwners context point value with
                    | (_, owner, _) :: _ ->
                        RecoveryProblem.setRule
                            recovery.Problem
                            { BorrowRecoveryFacts.violation
                                  recovery
                                  (AllocationBackingEscape PastScratchRegion)
                                  (Some(block.Id, block.Instructions.Length)) with
                                SourceLocal = Some owner }
                            "MIR061 a value backed by a scratch region of this body leaves the body"
                    | [] -> ()
                | _ -> ()
            | _ -> ()

    // A return, failure or Panic exit taken inside a scratch block ends that scratch region
    // before the owners declared outside the block are dropped (after it, by this frame's
    // cleanups or by a caller). An outer owner (or Change parameter) that still holds
    // storage allocated in the region would be dropped through the freed scratch allocator
    // (G10B2's drop-after-region rule, ruling A3), exactly as on the normal path at the
    // block's end (SEM329). Trap runs no cleanup, so it is no such exit.
    let private rejectExitScratchHolders (context: LoanIssueContext) =
        let recovery = context.Recovery
        let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function
        let scratchLocals = (MirFacts.functionStructures () recovery.Function).ScratchLocals

        let instructionAt point =
            match DenseMap.tryFind point graph.Entries with
            | Some(instruction, _) -> instruction
            | None -> None

        // Points reachable from the successors of `starts` without entering a point that
        // `blocks` names: one bounded worklist.
        let reachableAvoiding (starts: PointId seq) blocks =
            let seen = HashSet<PointId>()
            let pending = Queue<PointId>()
            let mutable work = 0

            for start in starts do
                for next in DenseMap.tryFind start graph.FlowSuccessors |> Option.defaultValue [] do
                    pending.Enqueue next

            while pending.Count > 0 do
                work <- work + 1

                if work > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recovery.Problem
                    <| Some "MIR061 scratch exit recovery exceeds the bounded work limit"

                    pending.Clear()
                else
                    let current = pending.Dequeue()

                    if not (blocks current) && seen.Add current then
                        for next in DenseMap.tryFind current graph.FlowSuccessors |> Option.defaultValue [] do
                            pending.Enqueue next

            seen

        let declarationPoints local =
            graph.Entries
            |> DenseMap.toSeq
            |> Seq.choose (fun (point, (instruction, _)) ->
                instruction
                |> Option.bind MirInstruction.declaration
                |> Option.filter (fun (declared, _, _) -> declared = local)
                |> Option.map (fun _ -> point))
            |> Seq.toList

        let exits =
            recovery.Function.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn _)
                | Some(MirFail _)
                | Some MirPanic ->
                    match recovery.PointIds.TryGetValue((block.Id, block.Instructions.Length)) with
                    | true, point -> Some(block, point)
                    | _ -> None
                // A trap ends the process without running drops; every other terminator
                // continues inside the function.
                | Some(MirInvoke _ | MirInvokeNoPanic _ | MirInvokePanic _ | MirInvokeFailurePanic _ | MirCallableInvoke _ | MirInterfaceInvokeNoPanic _ | MirInterfaceInvoke _ | MirInterfaceInvokePanic _ | MirInterfaceInvokeFailurePanic _ | MirBoxCreate _ | MirSystemBoxAllocate _ | MirListReserve _ | MirSystemListReserve _ | MirSmallListAdd _ | MirSmallListSet _ | MirCheckedBinary _ | MirCheckedBinaryFailure _ | MirCheckedRefCount _ | MirTryResult _ | MirTrap | MirGoto _ | MirBranch _ | MirUnreachable)
                | None -> None)

        if not exits.IsEmpty then
            for scratch in scratchLocals do
                let ends point =
                    instructionAt point |> Option.bind MirInstruction.storageEnd = Some scratch

                // The scratch region's extent: every point reachable from its declaration
                // before its lexical end.
                let region = reachableAvoiding (declarationPoints scratch) ends

                let insideRegion local =
                    declarationPoints local |> List.exists region.Contains

                let regionEnds = graph.Entries |> DenseMap.keys |> Seq.filter ends |> Seq.toList

                // Every (holder, held points) pair of the region's backing loans on holders
                // declared outside it: the holder keeps the stored value until it is wholly
                // replaced, moved away or its own storage ends.
                let holdings =
                    [ for issue, carriers in context.State.Issues do
                          if issue.Kind = BackingLoan && issue.Place.Root = scratch then
                              for carrier in carriers do
                                  let holder = carrier.Root

                                  if holder <> scratch && not (insideRegion holder) then
                                      let releases point =
                                          match instructionAt point with
                                          | Some instruction ->
                                              MirInstruction.wholeDefinition instruction
                                              |> Option.exists (fun (local, _) -> local = holder)
                                              || MirInstruction.retiredLocal instruction = Some holder
                                              || MirInstruction.storageEnd instruction = Some holder
                                          | None -> false

                                      yield holder, reachableAvoiding [ issue.Point ] releases ]

                // A holder that still holds the storage at the block's lexical end is the
                // normal path's scope-end conflict (SEM329 there); the exit rule adds only
                // the holders that every normal path releases in time.
                let normalEndHolders =
                    holdings
                    |> List.filter (fun (_, held) -> regionEnds |> List.exists held.Contains)
                    |> List.map fst
                    |> Set.ofList

                for holder, held in holdings do
                    if not (normalEndHolders.Contains holder) then
                        exits
                        |> List.tryFind (fun (_, point) -> region.Contains point && held.Contains point)
                        |> Option.iter (fun (block, _) ->
                            if recovery.Problem.Rule.IsNone then
                                RecoveryProblem.setRule
                                    recovery.Problem
                                    { BorrowRecoveryFacts.violation
                                          recovery
                                          ScratchRegionExitHolder
                                          (Some(block.Id, block.Instructions.Length)) with
                                        SourceLocal = Some holder }
                                    "MIR061 an owner holding scratch storage outlives its region on an exit")

    // The loans one value issues for the carrier it is stored into (LoanCarrier):
    // capture loans, held write-token reborrows, partitions, compiler-known views and
    // borrowing call results, recovered through every local the value loads.
    // With `withBacking` false, only what the value lends: no scratch backing loan.
    let private issueStoredLoansWith
        withBacking
        withFrameEnvironment
        (context: LoanIssueContext)
        pointId
        afterPoint
        movesDescriptor
        (storedIn: LoanCarrier)
        (value: MirValue)
        =
        let origins = context.Origins
        let place = place origins.Boundary.Calls.Definitions
        let unprovenIndexSources = context.State.UnprovenIndexSources

        let loanValue =
            checkedPredecessorValue origins.Blocks value |> Option.defaultValue value

        afterPoint
        |> Option.iter (fun issuePoint ->
            issueCaptureDependencies context withFrameEnvironment pointId issuePoint storedIn loanValue)

        if withBacking then
            issueScratchBackingLoans context pointId afterPoint storedIn value

        // The retirement verifier authenticates complete decomposition at this
        // exact store. Its descriptor moves; only held reads reborrow the shell.
        // Recovery below still carries the token's real loans and backing.
        if not movesDescriptor then
            issueHeldTokenReborrow context afterPoint storedIn [] loanValue
            issueAggregateHeldTokenReborrows context afterPoint storedIn [] loanValue
            issueWholeHolderReborrows context afterPoint storedIn loanValue

        match loanValue.Kind with
        | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
            match index.Kind, place [] operand with
            | MirUnsignedConstant _, _
            | _, None -> ()
            | _, Some source -> unprovenIndexSources.Add source
        | _ -> ()

        let recoveredValues = storedBorrowValues context pointId value

        for recoveredValue in recoveredValues do
            let handledPartitionNext =
                issuePartitionLoans context pointId afterPoint storedIn recoveredValue

            issueCompilerKnownLoans context pointId afterPoint storedIn handledPartitionNext recoveredValue

        for recoveredValue in recoveredValues do
            issueCallResultLoans context pointId afterPoint storedIn recoveredValue

    let private issueStoredLoans context pointId afterPoint movesDescriptor storedIn value =
        issueStoredLoansWith true true context pointId afterPoint movesDescriptor storedIn value

    let private issueStoredViewLoans context pointId afterPoint movesDescriptor storedIn value =
        issueStoredLoansWith false true context pointId afterPoint movesDescriptor storedIn value

    // A closure invoked here that stores a compiler-known view of one capture into a
    // Change capture (`chosen = (change right)[0..1]`) takes that view for the
    // destination as if this body had stored it (BorrowRecovery.callbackStoredViews):
    // the destination carries the view's loans from where the invocation completes on
    // (G2c). A later invocation need not store again, so the destination is a retained
    // carrier and no store of the invocation ends them.
    let private issueCallbackStoredViews (context: LoanIssueContext) pointId afterPoint =
        let recovery = context.Recovery
        let resolvedCall = resolvedCall context.Origins
        let graphFor = graphFor recovery.Boundary recovery.Graphs

        let borrowingCall value =
            resolvedCall value |> Option.exists borrowsResult

        let graph = graphFor recovery.Function

        for issuePoint in valueCompletions graph pointId afterPoint do
            let stores =
                callbackStoredViews recovery borrowingCall graph pointId (Some issuePoint)

            let typeDefinitions = context.Origins.Boundary.Calls.Definitions

            let destinations =
                stores
                |> List.map (fun (destination, _, _, _) -> destination.Root)
                |> Set.ofList

            let parameter local =
                recovery.Function.Parameters
                |> List.exists (fun parameter -> parameter.LocalId = local)

            let viewOfDestination view =
                compilerKnownLoan typeDefinitions view
                |> Option.bind (fun (operand, _, _) ->
                    compilerKnownOperandPlace
                        typeDefinitions
                        (argumentPlace typeDefinitions context.Origins.Blocks context.Origins.Affine)
                        (affineValueFor context.Origins.Blocks context.Origins.Affine)
                        operand)
                |> Option.exists (fun source -> destinations.Contains source.Root)

            for destination, view, prefix, selection in stores do
                // Escaping destinations still require an authentic source. A view of
                // another destination must first resolve the callback's prior stores.
                if parameter destination.Root || viewOfDestination view.Provenance then
                    RecoveryProblem.setRule
                        recovery.Problem
                        (BorrowRecoveryFacts.violation
                            recovery
                            (BorrowedResultEscape BorrowEscapeWitness.unnamed)
                            (BorrowRecoveryFacts.locationOf recovery pointId))
                        "MIR061 callback store of a captured view is not admitted"
                else
                    let firstLoan = context.State.Issues.Count

                    issueCompilerKnownLoans
                        context
                        pointId
                        (Some issuePoint)
                        (StoredInto(destination, None))
                        false
                        (view.View, prefix, selection, RootOrigin)

                    for index in firstLoan .. context.State.Issues.Count - 1 do
                        let issue, carriers = context.State.Issues[index]

                        if carriers |> Seq.exists (fun carrier -> carrier.Root = destination.Root) then
                            context.State.CarrierOrigins.EnteredEdges[(issue.Loan, destination.Root)] <-
                                HashSet [ pointId, issuePoint ]

    // A loan re-issued at an alias store and the loan its origin issued at the
    // defining store are one authority: they may coexist. So are the loans one
    // store issues for several carriers of one loaded origin (copies of a raw
    // pointer into two fields); only root evaluations within one store stay
    // apart.
    let private addAliasAuthorities (context: LoanIssueContext) =
        for loans in context.Authorities.Values do
            for left, leftPoint, leftLoaded in loans do
                for right, rightPoint, rightLoaded in loans do
                    if
                        LoanId.value left < LoanId.value right
                        && (leftPoint <> rightPoint || leftLoaded && rightLoaded)
                    then
                        context.State.SameAuthorityLoans.Add(left, right)

    // The owner behind each element-view temporary (G4B2C): lowering materializes the
    // target of `arr[i] = t` (or `arr[i].F = t`) as a MutView local defined by an
    // exclusive element operation, and a store through it lands in the indexed owner.
    let internal elementStoreOwners (origins: BorrowOriginFacts) entries =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        entries
        |> Seq.choose (fun (_, _, instruction, _) -> instruction |> Option.bind MirInstruction.wholeDefinition)
        |> Seq.choose (fun (local, value) ->
            let loanValue =
                checkedPredecessorValue origins.Blocks value |> Option.defaultValue value

            MirOperation.valueClassification typeDefinitions loanValue
            |> Option.filter (fun use' ->
                match use'.Classification.ExclusiveUse with
                | ExclusiveLoanUse -> true
                | ExclusivePartitionUse
                | ReceiverMutationUse
                | NoExclusiveUse -> false)
            |> Option.bind (fun use' ->
                argumentPlace typeDefinitions origins.Blocks origins.Affine [] loanValue
                |> Option.orElseWith (fun () ->
                    argumentPlace typeDefinitions origins.Blocks origins.Affine [] use'.Operand))
            |> Option.map (fun owner -> local, owner))
        |> Map.ofSeq

    let internal projectionStorePoints
        (program: BoundaryLoanProgram)
        functionId
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        =
        Map.tryFind functionId program.AggregateProjectionStores
        |> Option.defaultValue Set.empty
        |> Seq.map (fun location -> pointIds[location])
        |> Set.ofSeq

    let internal collectLoans
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (movingStores: Set<PointId>)
        entries
        (retentions: CallRetention list)
        (backingClaimByLocal: Dictionary<LocalId, SharedClaimId * BackingId * PointId>)
        =
        let lookParameters =
            recovery.Function.Parameters
            |> List.filter (fun parameter -> parameter.Mode = Look)
            |> List.map _.LocalId
            |> Set.ofList

        let storeOwners = elementStoreOwners origins entries

        // The places a field store into `target` lands on: the indexed owner of an
        // element-view temporary (G4B2C, at element precision), or every alias of what
        // the local views (viewedAliases: a token bound out of a checked element or a
        // borrowing call's exclusive result writes the place it views).
        let fieldStoreOwners target =
            match Map.tryFind target storeOwners with
            | Some owner -> [ owner ]
            | None -> viewedAliases origins { Root = target; Projections = [] }

        // Physical store facts precede copied-capture issuance. Copies read the
        // actual reaching occurrence; propagation adds its forwarding entries later.
        let storeAt =
            entries
            |> List.collect (fun (point, after, instruction, _) ->
                match after, instruction with
                | Some after, Some(MirSnapshotLocal(local, _))
                | Some after, Some((MirInitializeLocal(local, _) | MirStoreLocal(local, _))) ->
                    [ after, (point, local) ]
                | Some after, Some(MirStoreField(local, _, _)) ->
                    fieldStoreOwners local
                    |> List.map (fun owner -> after, (point, owner.Root))
                    |> List.distinct
                | _ -> [])
            |> List.append (
                retentions
                |> List.map (fun retention -> retention.IssuePoint, (retention.Point, retention.Target.Root))
            )
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd)

        state.CarrierOrigins <-
            { state.CarrierOrigins with
                StoreAt = storeAt }

        let context = loanIssueContext origins recovery state backingClaimByLocal

        for pointId, afterPoint, instruction, _ in entries do
            issueCallbackStoredViews context pointId afterPoint

            match instruction with
            | Some(MirSnapshotLocal(local, value))
            | Some((MirInitializeLocal(local, value) | MirStoreLocal(local, value))) ->
                issueStoredLoans
                    context
                    pointId
                    afterPoint
                    (movingStores.Contains pointId)
                    (StoredInto({ Root = local; Projections = [] }, Some pointId))
                    value
            // Field stores use the same source recovery and issue rules as whole
            // stores. Their carrier retains the destination path; scope and export
            // checks then authenticate how long it may keep each dependency.
            | Some(MirStoreField(target, path, value)) ->
                let loanValue =
                    checkedPredecessorValue origins.Blocks value |> Option.defaultValue value

                let lookSource =
                    place origins.Boundary.Calls.Definitions [] loanValue
                    |> Option.exists (fun source -> lookParameters.Contains source.Root)

                for owner in fieldStoreOwners target do
                    let carrierPath = owner.Projections @ (path |> List.map (snd >> FieldProjection))

                    issueStoredLoans
                        context
                        pointId
                        afterPoint
                        (movingStores.Contains pointId || lookSource)
                        (StoredInto(
                            { Root = owner.Root
                              Projections = carrierPath },
                            Some pointId
                        ))
                        value
            | _ -> ()

        // A retention issues what it keeps (RetainedDependencies): a token input's
        // referent backing is forwarded from the carriers of what it views
        // (BorrowForwarding.forwardRetentions), so it issues nothing of its own.
        for retention in retentions do
            let carrier = RetainedInto retention.Target

            match retention.Keeps with
            | RetainedDependencies.Everything ->
                issueStoredLoans context retention.Point (Some retention.IssuePoint) false carrier retention.Value
            | RetainedDependencies.ViewLoans ->
                issueStoredViewLoans context retention.Point (Some retention.IssuePoint) false carrier retention.Value
            | RetainedDependencies.AllocationBacking ->
                issueScratchBackingLoans context retention.Point (Some retention.IssuePoint) carrier retention.Value
            | RetainedDependencies.ReferentBacking -> ()
            // C5 (CENV1): the creation's capture loans, each under its capture's authority, and
            // the loans the captured places carry (forwardClosureSources); no frame environment.
            | RetainedDependencies.EnvironmentCaptures ->
                issueStoredLoansWith
                    true
                    false
                    context
                    retention.Point
                    (Some retention.IssuePoint)
                    false
                    carrier
                    retention.Value
            // C5 (defect #11): the input's own place, under the capture's authority.
            | RetainedDependencies.InputStorage mode ->
                match place context.Origins.Boundary.Calls.Definitions [] retention.Value, mode with
                | Some source, Look -> issueCaptureLoan context false retention.IssuePoint carrier source SharedLoan
                | Some source, Change ->
                    issueCaptureLoan context false retention.IssuePoint carrier source ExclusiveLoan
                | _ -> ()

        issueCopiedCaptureLoans context

        widenCollectedChangeRoots context entries

        issueCopiedDescriptorLoans context

        issuePartitionAliases context

        rejectExitScratchBacking context

        rejectExitScratchHolders context

        addAliasAuthorities context

        recopyDescriptors context


    let internal carriesImportedLoan
        (recovery: BorrowRecoveryFacts)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        value
        =
        let typeDefinitions = recovery.Boundary.Calls.Definitions

        let valuePlaces = valuePlaces typeDefinitions

        let rec detachedScalar (value: MirValue) =
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> detachedScalar nested
            // A completed call yielding a proven Copy value without borrowed
            // components carries no input loan into its consumer. Its input reads
            // remain transient argument facts, checked in evaluation order.
            | MirCall _
            | MirCallableCall _
            | MirInterfaceCall _
            | MirInvokeSuccess _
            | MirInvokeFailure _ when recovery.Copy.Concrete value.Type && not (canCarryView recovery value.Type) ->
                true
            | MirUnary(MirViewRead, _) when recovery.Copy.Concrete value.Type && not (canCarryView recovery value.Type) ->
                true
            | MirBinary _ when not (canCarryView recovery value.Type) -> true
            | _ -> false

        if detachedScalar value then
            false
        else
            let stored = valuePlaces value

            issues
            |> Seq.exists (fun (_, carriers) ->
                carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))
