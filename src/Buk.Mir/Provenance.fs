// What this file is:
// Provenance verifies raw-pointer reconstruction facts within one MIR function.
// What it does:
// Tracks backing, extent, access, initialization and alignment through stores and CFG joins.
// Why and how:
// Only identical incoming provenance facts survive a join; lost-place evidence
// unions there. Reconstruction uses derived facts or explicit unsafe proof classes,
// and still needs live backing. Each verifyFunction call owns fresh work state.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

type private ProvenanceId = private ProvenanceId of int

// ProvenanceId wraps this verifier invocation's fact identity, not a SemanticContext
// ID. The owning verifyFunction table allocates it once for each observed MIR value.
[<RequireQualifiedAccess>]
module private ProvenanceId =
    let create value = ProvenanceId value

type private RawProvenanceFact =
    { Identity: ProvenanceId
      PointerKind: CPointerKind
      Pointee: TypeId
      Extent: MirValue option
      Backing: Place option
      Initialized: bool
      Aligned: bool }

type private ProvenanceState =
    { Facts: Map<Place, RawProvenanceFact>
      Live: Set<LocalId>
      Lost: Set<Place> }

// Provenance carries reconstruction evidence across reachable MIR blocks and
// rejects missing proof at its use. Per-function fact interning keeps equality
// stable when a block is revisited; it does not authenticate an FFI contract.
module internal Provenance =
    let verifyFunction
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (importedFunctions: Map<FunctionId, MirImportedFunction>)
        (exactConversionFunctions: Set<FunctionId>)
        (function': MirFunction)
        =
        let mutable nextIdentity = 0
        let identities = Dictionary<MirValue, ProvenanceId>()

        let identity (source: MirValue) =
            match identities.TryGetValue source with
            | true, value -> value
            | _ ->
                let value = ProvenanceId.create nextIdentity
                nextIdentity <- nextIdentity + 1
                identities.Add(source, value)
                value

        let pointerKind (typeId: TypeId) =
            Map.tryFind typeId typeDefinitions
            |> Option.bind (fun definition ->
                match definition.Kind with
                | MirRawPointer(kind, payload) -> Some(kind, payload)
                | _ -> None)
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId typeApplications
                |> Option.bind (fun application ->
                    match application.TemplateTypeId, application.Arguments with
                    | template, [ payload ] when template = builtins.Ptr -> Some(ReadPointer, payload)
                    | template, [ payload ] when template = builtins.MutPtr -> Some(MutablePointer, payload)
                    | _ -> None))

        let spanCount (source: MirValue) : MirValue =
            let operation =
                match Map.tryFind source.Type typeDefinitions, Map.tryFind source.Type typeApplications with
                | Some { Kind = MirMutableSpan _ }, _ -> MirMutableSpanCount
                | Some { Kind = MirOwnedArray _ }, _ -> MirListCount
                | _, Some application when application.TemplateTypeId = builtins.MutableSpan -> MirMutableSpanCount
                | _, Some application when application.TemplateTypeId = builtins.OwnedArray -> MirListCount
                | _ -> MirSpanCount

            { Kind = MirUnary(operation, source)
              Type = builtins.USize }

        let alignmentCompatible source target =
            let byteAligned typeId =
                typeId = builtins.U8
                || typeId = builtins.CChar
                || typeId = builtins.CSChar
                || typeId = builtins.CUChar

            source = target || byteAligned target

        let rawPath (value: MirValue) =
            let rec loop projections (candidate: MirValue) =
                match candidate.Kind with
                | MirLoadLocal local ->
                    Some
                        { Root = local
                          Projections = projections }
                | MirField(receiver, field) -> loop (FieldProjection field :: projections) receiver
                | MirCasePayload(receiver, caseId, field, _) ->
                    loop (CaseFieldProjection(caseId, field) :: projections) receiver
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> loop projections nested
                | _ -> None

            loop [] value

        let successors (terminator: MirTerminator option) =
            match terminator with
            | Some(MirInvoke(_, _, success, failure))
            | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _)) -> [ success; failure ]
            | Some(MirBoxCreate(_, _, _, success, failure, initialization))
            | Some(MirSystemBoxAllocate(_, _, _, success, failure, initialization)) ->
                MirInitializationPlan.successors success failure initialization
            | Some(MirListReserve(_, _, success, failure))
            | Some(MirSystemListReserve(_, _, success, failure))
            | Some(MirSmallListAdd(_, _, success, failure))
            | Some(MirSmallListSet(_, _, _, success, failure))
            | Some(MirCheckedBinary(_, _, _, _, success, failure))
            | Some(MirCheckedBinaryFailure(_, _, _, _, _, _, _, success, failure, _, _))
            | Some(MirCheckedRefCount(_, _, _, success, failure))
            | Some(MirTryResult(_, _, success, _, failure)) -> [ success; failure ]
            | Some(MirInvokePanic(_, _, success, panic))
            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, _)) -> [ success; panic ]
            | Some(MirInvokeFailurePanic(_, _, success, failure, panic))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, _)) ->
                [ success; failure; panic ]
            | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                success :: (Option.toList failure @ Option.toList panic)
            | Some(MirInvokeNoPanic(_, _, success))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, _))
            | Some(MirGoto success) -> [ success ]
            | Some(MirBranch(_, yes, no)) -> [ yes; no ]
            | _ -> []

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let entry = function'.Blocks.Head.Id

        let incoming = Dictionary<BlockId, ProvenanceState>()

        let queue = Queue<BlockId>()

        incoming.Add(
            entry,
            { Facts = Map.empty
              Live = function'.Parameters |> List.map _.LocalId |> Set.ofList
              Lost = Set.empty }
        )

        queue.Enqueue entry
        let mutable error = None

        // A fact is usable after a join only when every seen predecessor agrees
        // on the complete record. Live owners intersect, while Lost unions so a
        // branch that destroyed provenance cannot be repaired by another branch.
        let merge target state =
            match blocks.ContainsKey target, incoming.TryGetValue target with
            | false, _ -> ()
            | true, (true, known) ->
                let shared =
                    { Facts =
                        known.Facts
                        |> Map.filter (fun place fact -> Map.tryFind place state.Facts = Some fact)
                      Live = Set.intersect known.Live state.Live
                      Lost = Set.union known.Lost state.Lost }

                if shared <> known then
                    incoming[target] <- shared
                    queue.Enqueue target
            | true, _ ->
                incoming.Add(target, state)
                queue.Enqueue target

        while queue.Count > 0 && error.IsNone do
            let blockId = queue.Dequeue()
            let block = blocks[blockId]
            let mutable state = incoming[blockId]

            let extentCovers (available: MirValue option) (required: MirValue) =
                match available, required.Kind with
                | _, MirUnsignedConstant 0UL -> true
                | Some available, _ when available = required -> true
                | Some { Kind = MirUnsignedConstant count }, MirUnsignedConstant required -> required <= count
                | _ -> false

            // Transfers preserve provenance. Reinterpretation only preserves
            // alignment for the same pointee or a byte-aligned target; an unknown
            // offset discards extent. Imported result provenance may narrow an
            // existing backing fact but cannot supply missing mutable access.
            let rec factFor (value: MirValue) =
                let derived kind payload (extent: MirValue option) (source: MirValue) =
                    rawPath source
                    |> Option.map (fun backing ->
                        { Identity = identity source
                          PointerKind = kind
                          Pointee = payload
                          Extent = extent
                          Backing = Some backing
                          Initialized = true
                          Aligned = true })

                match value.Kind with
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested) -> factFor nested
                | MirLoadLocal _
                | MirField _
                | MirCasePayload _ -> rawPath value |> Option.bind (fun place -> Map.tryFind place state.Facts)
                | MirUnary((MirSpanAsPointer | MirMutableSpanAsPointer | MirOwnedArrayAsPointer as operation), source) ->
                    match pointerKind value.Type with
                    | Some(kind, payload) ->
                        let extent =
                            match operation with
                            | MirSpanAsPointer
                            | MirMutableSpanAsPointer
                            | MirOwnedArrayAsPointer -> Some(spanCount source)
                            | _ -> None

                        derived kind payload extent source
                    | _ -> None
                | MirUnary(MirPointerReinterpret, source) ->
                    match factFor source, pointerKind value.Type with
                    | Some fact, Some(kind, payload) ->
                        Some
                            { fact with
                                PointerKind = kind
                                Pointee = payload
                                Aligned = fact.Aligned && alignmentCompatible fact.Pointee payload }
                    | _ -> None
                | MirBinary(source, MirPointerOffset, offset) ->
                    match factFor source with
                    | Some fact ->
                        let remaining =
                            match fact.Extent, offset.Kind with
                            | value, MirUnsignedConstant 0UL -> value
                            | Some { Kind = MirUnsignedConstant count }, MirUnsignedConstant skipped when
                                skipped <= count
                                ->
                                Some
                                    { Kind = MirUnsignedConstant(count - skipped)
                                      Type = builtins.USize }
                            | _ -> None

                        Some { fact with Extent = remaining }
                    | None -> None
                | MirCall(target, arguments) ->
                    match Map.tryFind target importedFunctions, pointerKind value.Type with
                    | Some imported, Some(kind, payload) ->
                        imported.Ffi
                        |> Option.bind _.ResultProvenance
                        |> Option.bind (fun proof ->
                            match
                                List.tryItem proof.BackingParameter arguments,
                                List.tryItem proof.LengthParameter arguments
                            with
                            | Some backing, Some length ->
                                let rec extentValue (value: MirValue) =
                                    match value.Kind with
                                    | MirPass(_, _, _, _, nested)
                                    | MirTransfer(_, _, nested)
                                    | MirUnary(MirIntegerConvert ExactIntegerConversion, nested) -> extentValue nested
                                    | MirCall(target, [ nested ]) when
                                        exactConversionFunctions.Contains target
                                        && nested.Type = builtins.USize
                                        && value.Type = builtins.CSize
                                        ->
                                        extentValue nested
                                    | _ -> value

                                let extent = extentValue length

                                factFor backing
                                |> Option.bind (fun fact ->
                                    if
                                        extentCovers fact.Extent extent
                                        && (kind <> MutablePointer || fact.PointerKind = MutablePointer)
                                    then
                                        Some
                                            { fact with
                                                PointerKind = kind
                                                Pointee = payload
                                                Extent = Some extent
                                                Aligned = fact.Aligned && alignmentCompatible fact.Pointee payload }
                                    else
                                        None)
                            | _ -> None)
                    | _ -> None
                | _ -> None

            // Explicit proof classes require an unsafe caller obligation and a
            // nonempty reason. A previously lost place cannot regain provenance
            // by assertion; live backing, access and remaining proof classes are
            // checked separately in diagnostic precedence order.
            let validateReconstruction (value: MirValue) =
                let asserted proof (evidence: UnsafeReconstructionEvidence) =
                    function'.UnsafeCallerObligation
                    && evidence.Reason.Trim().Length > 0
                    && evidence.AssertedProofClasses.Contains proof

                let assertedFact
                    (evidence: UnsafeReconstructionEvidence)
                    (pointer: MirValue)
                    (requiredExtent: MirValue)
                    =
                    match pointerKind pointer.Type, rawPath pointer with
                    | Some(kind, payload), Some backing when
                        asserted ProvenanceProof evidence && not (state.Lost.Contains backing)
                        ->
                        Some
                            { Identity = identity pointer
                              PointerKind = kind
                              Pointee = payload
                              Extent =
                                if asserted ExtentProof evidence then
                                    Some requiredExtent
                                else
                                    None
                              Backing = Some backing
                              Initialized = asserted InitializationProof evidence
                              Aligned = asserted AlignmentProof evidence }
                    | _ -> None

                let rec validate (candidate: MirValue) =
                    let validateMany (values: MirValue list) = values |> List.tryPick validate

                    match candidate.Kind with
                    | MirUnary((MirViewFromRaw evidence | MirMutViewFromRaw evidence as operation), pointer) ->
                        let requiredExtent =
                            { Kind = MirUnsignedConstant 1UL
                              Type = builtins.USize }

                        let fact =
                            factFor pointer
                            |> Option.orElseWith (fun () -> assertedFact evidence pointer requiredExtent)

                        match fact with
                        | None -> Some "MIR083 raw reconstruction is missing provenance"
                        | Some fact when
                            fact.Backing
                            |> Option.forall (fun backing -> not (state.Live.Contains backing.Root))
                            ->
                            Some "MIR083 raw reconstruction is missing backing"
                        | Some fact when not fact.Initialized && not (asserted InitializationProof evidence) ->
                            Some "MIR083 raw reconstruction is missing initialization"
                        | Some fact when not fact.Aligned && not (asserted AlignmentProof evidence) ->
                            Some "MIR083 raw reconstruction is missing alignment"
                        | Some fact when
                            (match operation with
                             | MirMutViewFromRaw _ -> true
                             | _ -> false)
                            && fact.PointerKind <> MutablePointer
                            ->
                            Some "MIR083 raw reconstruction is missing change access"
                        | Some fact when
                            not (extentCovers fact.Extent requiredExtent)
                            && not (asserted ExtentProof evidence)
                            ->
                            Some "MIR083 raw reconstruction is missing extent"
                        | _ -> None
                    | MirBinary(pointer, (MirSpanFromRaw evidence | MirMutableSpanFromRaw evidence as operation), count) ->
                        let fact =
                            factFor pointer
                            |> Option.orElseWith (fun () -> assertedFact evidence pointer count)

                        match fact with
                        | None -> Some "MIR083 raw reconstruction is missing provenance"
                        | Some fact when
                            fact.Backing
                            |> Option.forall (fun backing -> not (state.Live.Contains backing.Root))
                            ->
                            Some "MIR083 raw reconstruction is missing backing"
                        | Some fact when not fact.Initialized && not (asserted InitializationProof evidence) ->
                            Some "MIR083 raw reconstruction is missing initialization"
                        | Some fact when not fact.Aligned && not (asserted AlignmentProof evidence) ->
                            Some "MIR083 raw reconstruction is missing alignment"
                        | Some fact when
                            (match operation with
                             | MirMutableSpanFromRaw _ -> true
                             | _ -> false)
                            && fact.PointerKind <> MutablePointer
                            ->
                            Some "MIR083 raw reconstruction is missing change access"
                        | Some fact when not (extentCovers fact.Extent count) && not (asserted ExtentProof evidence) ->
                            Some "MIR083 raw reconstruction is missing extent"
                        | _ -> validateMany [ pointer; count ]
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values, _)
                    | MirSumCase(_, _, values)
                    | MirAtomicOperation(_, _, values)
                    | MirIntegerNamed(_, values)
                    | MirFixedArrayValue values -> validateMany values
                    | MirClosedThunk(_, captures, _, _, _)
                    | MirProduct(_, captures) -> captures |> List.map snd |> validateMany
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirUnary(_, nested)
                    | MirAwait nested
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _, _) -> validate nested
                    | MirBinary(left, _, right) -> validateMany [ left; right ]
                    | MirFixedArrayRepeat(nested, _) -> validate nested
                    | _ -> None

                validate value

            let removeRoot local =
                state.Facts |> Map.filter (fun place _ -> place.Root <> local)

            let rec startsWith (prefix: PlaceProjection list) (values: PlaceProjection list) =
                match prefix, values with
                | [], _ -> true
                | expected :: remaining, actual :: tail when expected = actual -> startsWith remaining tail
                | _ -> false

            // Overwriting a place invalidates both its stored pointer facts and
            // facts whose backing lies under that place. Other fields survive.
            let invalidateOverwrite
                (local: LocalId)
                (projections: PlaceProjection list)
                (facts: Map<Place, RawProvenanceFact>)
                =
                facts
                |> Map.filter (fun place fact ->
                    let overwritten (place': Place) =
                        place'.Root = local && startsWith projections place'.Projections

                    not (overwritten place) && (fact.Backing |> Option.exists overwritten |> not))

            // Collect product/case pointer facts under temporary projection keys.
            // The sentinel root is replaced by the real destination before any
            // collected fact enters state; it is not an allocated semantic local.
            let rec collect path (value: MirValue) collected =
                match pointerKind value.Type, factFor value with
                | Some _, Some fact ->
                    Map.add
                        { Root = LocalId.create -1
                          Projections = path }
                        fact
                        collected
                | _ ->
                    match value.Kind with
                    | MirProduct(_, fields) ->
                        fields
                        |> List.fold
                            (fun state (field, nested) -> collect (path @ [ FieldProjection field ]) nested state)
                            collected
                    | MirSumCase(typeId, caseId, values) ->
                        match Map.tryFind typeId typeDefinitions with
                        | Some definition ->
                            match definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId) with
                            | Some case ->
                                List.zip case.Fields values
                                |> List.fold
                                    (fun state (field, nested) ->
                                        collect (path @ [ CaseFieldProjection(caseId, field.FieldId) ]) nested state)
                                    collected
                            | None -> collected
                        | None -> collected
                    | _ -> collected

            for instruction in block.Instructions do
                if error.IsNone then
                    match instruction with
                    | MirSnapshotLocal(local, value)
                    | MirStoreLocal(local, value) ->
                        error <- validateReconstruction value

                        let localPlace = { Root = local; Projections = [] }

                        let losesProvenance =
                            pointerKind value.Type |> Option.isSome && factFor value |> Option.isNone

                        state <-
                            { state with
                                Facts = invalidateOverwrite local [] state.Facts
                                Lost =
                                    state.Lost
                                    |> Set.filter (fun place -> place.Root <> local)
                                    |> fun lost -> if losesProvenance then Set.add localPlace lost else lost }

                        let facts =
                            collect [] value Map.empty
                            |> Map.fold
                                (fun facts place fact -> Map.add { place with Root = local } fact facts)
                                state.Facts

                        state <- { state with Facts = facts }
                    | MirStoreField(_, [], value) ->
                        // The verifier admits an empty path only as a MutView
                        // payload store. Preserve the descriptor's address facts.
                        error <- validateReconstruction value
                    | MirStoreField(local, path, value) ->
                        error <- validateReconstruction value

                        let projections = path |> List.map (snd >> FieldProjection)

                        state <-
                            { state with
                                Facts = invalidateOverwrite local projections state.Facts
                                Lost =
                                    state.Lost
                                    |> Set.filter (fun place ->
                                        place.Root <> local || not (startsWith projections place.Projections)) }

                        let facts =
                            collect [] value Map.empty
                            |> Map.fold
                                (fun facts place fact ->
                                    Map.add
                                        { Root = local
                                          Projections = projections @ place.Projections }
                                        fact
                                        facts)
                                state.Facts

                        state <- { state with Facts = facts }
                    | MirEvaluate value -> error <- validateReconstruction value
                    | MirDeclareLocal(local, _, _) ->
                        state <-
                            { state with
                                Live = Set.add local state.Live }
                    | MirRetireLocal(local, _)
                    | MirStorageReclaim { Root = local; FieldPath = [] } ->
                        state <-
                            { Facts = removeRoot local
                              Live = Set.remove local state.Live
                              Lost = state.Lost |> Set.filter (fun place -> place.Root <> local) }
                    | MirStorageReclaim _ -> ()
                    | _ -> ()

            if error.IsNone then
                let terminatorValues =
                    match block.Terminator with
                    | Some(MirReturn value)
                    | Some(MirFail value)
                    | Some(MirTryResult(value, _, _, _, _))
                    | Some(MirBranch(value, _, _)) -> [ value ]
                    | Some(MirInvoke(_, values, _, _))
                    | Some(MirInvokeNoPanic(_, values, _))
                    | Some(MirInvokePanic(_, values, _, _))
                    | Some(MirInvokeFailurePanic(_, values, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                    | Some(MirBoxCreate(_, _, values, _, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> values
                    | Some(MirCallableInvoke(callable, values, _, _, _)) -> callable :: values
                    | Some(MirListReserve(left, right, _, _))
                    | Some(MirSystemListReserve(left, right, _, _))
                    | Some(MirSmallListAdd(left, right, _, _))
                    | Some(MirCheckedBinary(left, _, right, _, _, _)) -> [ left; right ]
                    | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                        [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                    | Some(MirCheckedRefCount(_, value, _, _, _)) -> [ value ]
                    | Some(MirSmallListSet(first, second, third, _, _)) -> [ first; second; third ]
                    | _ -> []

                error <- terminatorValues |> List.tryPick validateReconstruction

            if error.IsNone then
                successors block.Terminator |> List.iter (fun target -> merge target state)

        error |> Option.map Error |> Option.defaultValue (Ok())
