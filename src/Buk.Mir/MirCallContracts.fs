// What this file is:
// MirCallContracts owns independently reconstructed MIR call summaries.
// What it does:
// Solves fallible-Take outcomes, cleanup/exit/effect contracts and panic signatures.
// Why and how:
// One invocation owns the seeded worklists and reverse dependencies. The result
// freezes only maps and sets; mutable solver state never escapes into admission.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirCallContracts =
    open MirFacts

    type private PanicEvent =
        | FunctionPanic of FunctionId
        | InterfacePanic of FunctionId

    let panicSummary
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (effectiveFunctions: MirFunction list)
        (imports: MirImportedFunction list)
        (applications: MirFunctionApplication list)
        (conformances: MirConformance list)
        =
        let arrayLength typeId =
            Map.tryFind typeId fixedArrays
            |> Option.bind (fun array -> ConstantExtent.tryValue array.Length)

        let directParents = Dictionary<FunctionId, ResizeArray<FunctionId>>()
        let interfaceParents = Dictionary<FunctionId, ResizeArray<FunctionId>>()
        let applicationsByTemplate = Dictionary<FunctionId, ResizeArray<FunctionId>>()
        let templatesByApplication = Dictionary<FunctionId, ResizeArray<FunctionId>>()
        let slotsByTarget = Dictionary<FunctionId, ResizeArray<FunctionId>>()

        let addEdge (edges: Dictionary<FunctionId, ResizeArray<FunctionId>>) source target =
            match edges.TryGetValue source with
            | true, targets -> targets.Add target
            | false, _ -> edges.Add(source, ResizeArray([ target ]))

        let visit (edges: Dictionary<FunctionId, ResizeArray<FunctionId>>) source action =
            match edges.TryGetValue source with
            | true, targets ->
                for target in targets do
                    action target
            | false, _ -> ()

        for application in applications do
            addEdge applicationsByTemplate application.TemplateFunctionId application.FunctionId
            addEdge templatesByApplication application.FunctionId application.TemplateFunctionId

        for conformance in conformances do
            for binding in conformance.MethodBindings do
                addEdge slotsByTarget binding.Target binding.Slot

        let panicFunctions = HashSet<FunctionId>()
        let panicInterfaces = HashSet<FunctionId>()
        let activatedTargets = HashSet<FunctionId>()
        let activatedBaseSlots = HashSet<FunctionId>()
        let pending = Queue<PanicEvent>()

        let markFunction functionId =
            if panicFunctions.Add functionId then
                pending.Enqueue(FunctionPanic functionId)

        let markInterface slot =
            if panicInterfaces.Add slot then
                pending.Enqueue(InterfacePanic slot)

        // Only an actual binding activates a base slot. Its immediate applications
        // share that classification; an application alone must not expand again.
        let activateBaseSlot slot =
            if activatedBaseSlots.Add slot then
                markInterface slot
                visit applicationsByTemplate slot markInterface

        // A panicking application witnesses its immediate template binding, but
        // never makes that template a panicking function or walks its parents.
        let activateTarget target =
            if activatedTargets.Add target then
                visit slotsByTarget target activateBaseSlot

        for function' in effectiveFunctions do
            // A published Panic exit is the function's ABI (A27), whatever its body proves.
            if
                function'.PublishedPanic
                || function'.Blocks
                   |> List.exists (fun block ->
                       (block.Instructions
                        |> List.exists (function
                            | (MirInitializeLocal(_, { Kind = MirScratchAllocator _ }) | MirStoreLocal(_,
                                                                                                       { Kind = MirScratchAllocator _ })) ->
                                true
                            | _ -> false))
                       || (match block.Terminator with
                           | Some MirPanic
                           | Some(MirCheckedBinary _) -> true
                           | Some(MirCheckedRefCount _) -> true
                           | _ -> blockHasCheckedIndex arrayLength block))
            then
                markFunction function'.FunctionId

            for block in function'.Blocks do
                match block.Terminator with
                | Some(MirInvoke(target, _, _, _))
                | Some(MirInvokePanic(target, _, _, _))
                | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> addEdge directParents target function'.FunctionId
                | Some(MirInterfaceInvoke(_, _, slot, _, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, slot, _, _, _))
                | Some(MirInterfaceInvokePanic(_, _, slot, _, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, slot, _, _, _, _, _)) ->
                    addEdge interfaceParents slot function'.FunctionId
                | Some(MirBoxCreate(_, _, _, _, _, initialization))
                | Some(MirSystemBoxAllocate(_, _, _, _, _, initialization)) ->
                    initialization
                    |> Option.iter (fun plan -> addEdge directParents plan.Initializer function'.FunctionId)
                | _ -> ()

        for imported in imports do
            if imported.MayPanic then
                markFunction imported.FunctionId

        while pending.Count > 0 do
            match pending.Dequeue() with
            | FunctionPanic functionId ->
                visit directParents functionId markFunction
                activateTarget functionId
                // This event matters even if the target was activated earlier by
                // another application: it now witnesses its own immediate parent.
                visit templatesByApplication functionId activateTarget
            | InterfacePanic slot -> visit interfaceParents slot markFunction

        Set.ofSeq panicFunctions, Set.ofSeq panicInterfaces

    let analyze (input: MirTypeFacts) =
        let builtins = input.Builtins
        let body = input.Body
        let expectedPhase = input.ExpectedPhase
        let typeDefinitions = input.Definitions
        let fixedArrays = input.FixedArrays
        let constructors = input.Constructors
        let typeApplications = input.TypeApplications
        let functionsById = input.Functions
        let importedFunctionsById = input.Imports
        let functionEffectApplicationsById = input.FunctionApplications
        let validTypes = input.ValidTypes
        let effectiveFunctions = input.EffectiveFunctions
        let signatures = input.Signatures

        let dispositionCopy = MirFacts.summaryDispositionCopy input

        // Whether a value of a type can carry write authority into storage it does not own
        // (OwnershipObligations.carriesWriteAuthority, the binder's FunctionSummaries twin).
        let writeAuthority =
            OwnershipObligations.carriesWriteAuthority (OwnershipObligations.isCopyScalar builtins) (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | Some definition -> Some(MirFacts.writeAuthorityShape definition)
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array -> OwnershipObligations.WriteAuthorityMembers [ array.ElementTypeId ]))

        let importedCleanup = MirFacts.importedCleanup builtins importedFunctionsById

        let functionRelations =
            (effectiveFunctions
             |> List.map (fun function' -> function'.FunctionId, function'.Relations))
            @ (body.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.Relations))
            @ (body.Interfaces
               |> List.collect _.Methods
               |> List.map (fun method' -> method'.FunctionId, method'.Relations))
            |> Map.ofList

        let functionAccessSummaries =
            (effectiveFunctions
             |> List.map (fun function' -> function'.FunctionId, function'.AccessSummary))
            @ (body.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.AccessSummary))
            @ (body.Interfaces
               |> List.collect _.Methods
               |> List.map (fun method' -> method'.FunctionId, method'.AccessSummary))
            |> Map.ofList

        let exactConformance subject interfaceId interfaceArguments =
            match
                selectExactConformance
                    constructors
                    typeApplications
                    typeDefinitions
                    fixedArrays
                    input.Conformances
                    subject
                    interfaceId
                    interfaceArguments
            with
            | ExactConformance(conformance, bindings) -> Some(conformance, bindings)
            | NoExactConformance
            | AmbiguousExactConformance -> None

        let dispositionInterfaceTarget subject interfaceId interfaceArguments slot =
            exactConformance subject interfaceId interfaceArguments
            |> Option.bind (fun (conformance, _) ->
                conformance.MethodBindings
                |> List.tryFind (_.Slot >> (=) slot)
                |> Option.map _.Target)

        let dispositionTakenLocal (value: MirValue) =
            match value.Kind with
            | MirPass(index, Take, true, _, { Kind = MirLoadLocal local }) -> Some(index, local)
            // A retiring `take` of a field of a local moves its single-field owner (SEM124), as
            // FunctionSummaries.takenStep reads it.
            | MirPass(index, Take, true, _, ({ Kind = MirField _ } as field)) ->
                MirValue.argumentWindowRoot field |> Option.map (fun local -> index, local)
            | _ -> None

        let dispositionFunction functionId =
            Map.tryFind functionId functionEffectApplicationsById
            |> Option.map _.TemplateFunctionId
            |> Option.defaultValue functionId

        // Whether a callee may hand a Take argument back: its declared result (of the template, for
        // an application) can hold storage. Such a call is not the owner's disposition (BB1: compiler
        // reclaim never justifies Committed), read as FunctionSummaries.analyzeTake and
        // HirCallContracts read it (FALLIBLE-JOIN-DISPOSITION-001).
        let takeHandsBack target =
            let semanticTarget = dispositionFunction target

            match Map.tryFind semanticTarget functionsById with
            | Some function' -> Some function'.ResultType
            | None -> Map.tryFind semanticTarget importedFunctionsById |> Option.map _.ResultType
            |> Option.forall (dispositionCopy >> not)

        // A callee's Take retention summary at a position, as the binder published it (C6 B2,
        // CLOSEOUT-C6-RETENTION1), on its function or its import.
        let takeRetentions target =
            let semanticTarget = dispositionFunction target

            match Map.tryFind semanticTarget functionsById with
            | Some function' -> function'.TakeRetentions
            | None ->
                Map.tryFind semanticTarget importedFunctionsById
                |> Option.map _.TakeRetentions
                |> Option.defaultValue []

        let takeRetention target position =
            takeRetentions target |> List.tryFind (fst >> (=) position) |> Option.map snd

        // Whether a callee may hand back the Take argument at a position: its summary, or the
        // type-based fallback without one.
        let takeHandsBackAt target position =
            match takeRetention target position with
            | Some summary -> summary.HandsBack
            | None -> takeHandsBack target

        // Whether a callee hands back every Take argument it takes (a Committed fact names a callee
        // that keeps one): with summaries, all of them hand back; otherwise the type-based fallback.
        let takeHandsBackAll target =
            match takeRetentions target with
            | [] -> takeHandsBack target
            | summaries -> summaries |> List.forall (fun (_, summary) -> summary.HandsBack)

        let directTakeDisposition target =
            let semanticTarget = dispositionFunction target

            match Map.tryFind semanticTarget functionsById with
            | Some function' when function'.FailureType.IsSome -> None
            | Some function' when function'.IsCleanup -> Some(Discharged target)
            | Some _ -> Some(Committed target)
            | None when
                Map.tryFind semanticTarget importedFunctionsById
                |> Option.exists (fun imported ->
                    imported.OwnerTypeId
                    |> Option.exists (fun owner -> importedCleanup owner semanticTarget))
                ->
                Some(Discharged target)
            | None when
                Map.tryFind semanticTarget importedFunctionsById
                |> Option.exists (fun imported -> not imported.IsCleanup && imported.FailureType.IsNone)
                ->
                Some(Committed target)
            | None -> None

        let invalidDispositionFailureType (function': MirFunction) =
            function'.FailureType
            |> Option.exists (fun typeId ->
                typeId = builtins.Allocator
                || (Map.tryFind typeId typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirBox _
                        | MirList _ -> true
                        | _ -> false)))

        let invocationDependencies =
            Dictionary<FunctionId * int, Set<(FunctionId * int) * (FunctionId * int)>>()

        let analyzeTakeDisposition (function': MirFunction) (parameter: MirParameter) =
            let parameterLocal = parameter.LocalId

            let key =
                function'.FunctionId,
                (function'.Parameters
                 |> List.findIndex (fun value -> value.LocalId = parameterLocal))

            let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

            // A call passing a Change argument the caller does not reach through a parameter may keep
            // a taken owner in that local storage (BA8 retention, read from the call site; BP-R58):
            // the call is not the owner's disposition, as FunctionSummaries.ownerArguments reads it. A
            // disposition-Copy Change argument cannot hold the owner (BP-R61).
            //
            // An argument of any mode that carries write authority (a MutView, MutableSpan or an
            // aggregate holding one) and is not rooted at a parameter may also keep it (BP-R61).
            // A taken thunk capturing the owner is how the owner reaches the callee, never a place
            // the callee keeps it in (FunctionSummaries.retainsLocally).
            let carriesParameter (value: MirValue) =
                match value.Kind with
                | MirPass(_, Take, _, _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    captures
                    |> List.exists (snd >> dispositionTakenLocal >> Option.exists (snd >> (=) parameterLocal))
                | MirPass _
                | MirLoadLocal _
                | MirErasedPack _
                | MirOpaquePack _
                | MirField _
                | MirCasePayload _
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
                | MirTransfer _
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
                | MirSumCase _
                | MirCaseTest _
                | MirInvokeSuccess _
                | MirInvokeFailure _
                | MirAwait _
                | MirScratchAllocator _ -> false

            // The arguments a callee may keep the owner taken at `positions` in: those at its
            // summaries' RetainedIn positions (C6 B2, FunctionSummaries.receivers), or every argument
            // when a position has no summary or the owner's position is unknown.
            let receivers target positions (values: MirValue list) =
                let retained = positions |> List.map (takeRetention target)

                match positions with
                | _ :: _ when List.forall Option.isSome retained ->
                    let kept =
                        retained
                        |> List.choose id
                        |> List.collect (fun summary -> summary.RetainedIn)
                        |> Set.ofList

                    values |> List.indexed |> List.filter (fst >> kept.Contains) |> List.map snd
                | _ -> values

            // Referent-root provenance (CO-R125, FunctionSummaries.viewProvenanced): the locals
            // whose write authority reaches only parameter storage - the parameters, and every
            // local that is never declared mutable, field-stored or otherwise rewritten and all
            // of whose whole definitions are provenanced, to a fixpoint. A definition is
            // provenanced through the derivations that preserve the referent (a pass or
            // transfer, a field or case payload, a primitive view derivation or the success
            // value of a checked one, an aggregate whose write-capable parts all carry it).
            let checkedDerivations =
                function'.Blocks
                |> List.choose (fun block ->
                    block.Terminator
                    |> Option.bind MirTerminator.checkedBinary
                    |> Option.map (fun operation -> block.Id, operation))
                |> Map.ofList

            let rec viewProvenanced (views: Set<LocalId>) (value: MirValue) =
                let provenanced = viewProvenanced views

                match MirOperation.derivationSources value with
                | Some sources -> not sources.IsEmpty && List.forall provenanced sources
                | None ->
                    match value.Kind with
                    | MirLoadLocal local -> views.Contains local
                    | MirPass(_, _, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _, _)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested) -> provenanced nested
                    | MirProduct(_, fields) ->
                        let parts = List.map snd fields

                        parts |> List.exists (fun part -> writeAuthority part.Type)
                        && parts
                           |> List.forall (fun part -> not (writeAuthority part.Type) || provenanced part)
                    | MirSumCase(_, _, values)
                    | MirFixedArrayValue values ->
                        values |> List.exists (fun part -> writeAuthority part.Type)
                        && values
                           |> List.forall (fun part -> not (writeAuthority part.Type) || provenanced part)
                    | MirFixedArrayRepeat(repeated, _) -> provenanced repeated
                    | MirInvokeSuccess predecessor ->
                        Map.tryFind predecessor checkedDerivations
                        |> Option.exists (fun (receiver, operation, _) ->
                            MirOperation.binaryDerivesFromReceiver operation && provenanced receiver)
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
                    | MirCaseTest _
                    | MirInvokeFailure _
                    | MirAwait _
                    | MirScratchAllocator _ -> false

            let parameterViews =
                let definitions =
                    function'.Blocks
                    |> List.collect (fun block -> block.Instructions |> List.choose MirInstruction.wholeDefinition)
                    |> List.groupBy fst
                    |> Map.ofList

                let poisoned =
                    function'.Blocks
                    |> List.collect (fun block ->
                        block.Instructions
                        |> List.collect (fun instruction ->
                            [ MirInstruction.declaration instruction
                              |> Option.bind (fun (local, isMutable, _) -> if isMutable then Some local else None)
                              MirInstruction.fieldStore instruction |> Option.map (fun (local, _, _) -> local) ]
                            |> List.choose id))
                    |> Set.ofList

                let mutable views = parameterLocals
                let mutable growing = true

                while growing do
                    growing <- false

                    for KeyValue(local, values) in definitions do
                        if
                            not (views.Contains local)
                            && not (poisoned.Contains local)
                            && values |> List.forall (snd >> viewProvenanced views)
                        then
                            views <- Set.add local views
                            growing <- true

                views

            // A write-capable argument is parameter-reached by its referent root (CO-R125): a
            // view held in an immutable caller local counts when its provenance reaches a
            // parameter. A `change` argument stays a place reading (its root local).
            let retainedLocally target positions (values: MirValue list) =
                receivers target positions values
                |> List.exists (fun value ->
                    match MirValue.changePassRoot value with
                    | Some root ->
                        not (dispositionCopy value.Type)
                        && not (root |> Option.exists parameterLocals.Contains)
                    | None ->
                        writeAuthority value.Type
                        && not (carriesParameter value)
                        && not (viewProvenanced parameterViews value))

            // An argument the callee may keep a taken argument in, wherever it is rooted
            // (CLOSEOUT-C6-HANDBACK1, FunctionSummaries.writeCapable): a callee that may hand the
            // owner back beside one is no disposition, since it may divert the owner there.
            let writeCapable target positions (values: MirValue list) =
                receivers target positions values
                |> List.exists (fun value ->
                    match MirValue.changePassRoot value with
                    | Some _ -> not (dispositionCopy value.Type)
                    | None -> writeAuthority value.Type && not (carriesParameter value))

            // The owner passed as a direct `take` argument at `index`: the callee's disposition, or its
            // published failure dispositions, unless it may hand the owner back or keep it locally. An
            // infallible callee that may hand the owner back inside a propagated failure payload: the
            // owner is consumed by it or travels in the payload (Returned), as
            // FunctionSummaries.consumedBy reads it (BORROW-CLOSEOUT-002 C6 B1).
            let takenBy inFailurePayload target values (dispositions, dependencies) index =
                if retainedLocally target [ index ] values then
                    dispositions, dependencies
                else
                    match directTakeDisposition target with
                    | Some disposition when not (takeHandsBackAt target index) ->
                        Set.add disposition dispositions, dependencies
                    | Some _ when inFailurePayload && not (writeCapable target [ index ] values) ->
                        Set.add Returned dispositions, dependencies
                    | Some _ -> dispositions, dependencies
                    | None -> dispositions, Set.add (target, index) dependencies

            // Compiler temporaries holding a hands-back carrier's value (filled below): the owner's
            // carrier as the binder's nested call value is.
            let carrierLocals = HashSet<LocalId>()

            let ownerLocal local =
                local = parameterLocal || carrierLocals.Contains local

            // Direct calls lowered as terminators (a callee that may panic, or a sequenced non-Copy
            // result, MirLowering): their success value is the call's value.
            let carrierTerminators =
                function'.Blocks
                |> List.choose (fun block ->
                    block.Terminator
                    |> Option.bind MirTerminator.directInvoke
                    |> Option.map (fun invoke -> block.Id, invoke))
                |> Map.ofList

            // A hands-back carrier (BORROW-CLOSEOUT-002 C6 B1, FunctionSummaries.handsBackCarrier):
            // the owner taken by an infallible callee that may hand it back, directly or through
            // another such call's result passed by `take`, beside no argument the callee may keep
            // it in. The site the call's value reaches is the owner's disposition site.
            // A carrier call: an infallible callee with a direct disposition that may hand the owner
            // back, beside no argument it may keep it in.
            let rec carrierCall target values =
                let positions = ownerPositions values

                List.exists (takeHandsBackAt target) positions
                && (directTakeDisposition target).IsSome
                && not (writeCapable target positions values)

            // The argument positions of a call that carry the owner (FunctionSummaries.ownerPositions).
            and ownerPositions (values: MirValue list) =
                values |> List.indexed |> List.filter (snd >> carriesOwner) |> List.map fst

            and handsBackCarrier (value: MirValue) =
                match BorrowForms.passing value with
                | ValuePassing.PassedArgument(_, mode, _, _, nested) -> mode = Take && handsBackCarrier nested
                | ValuePassing.NoPassingForm ->
                    match BorrowForms.parts value with
                    | ValueParts.Wrapped nested -> handsBackCarrier nested
                    | ValueParts.Product fields -> fields |> List.exists (snd >> carriesOwner)
                    | ValueParts.Captures _
                    | ValueParts.NoParts ->
                        match BorrowForms.call value with
                        | ValueCall.DirectCall(target, values) -> carrierCall target values
                        | ValueCall.InvokedCall predecessor ->
                            Map.tryFind predecessor carrierTerminators
                            |> Option.exists (fun (target, values) -> carrierCall target values)
                        | ValueCall.InterfaceCall _
                        | ValueCall.CallableCall _
                        | ValueCall.ScopeCall _
                        | ValueCall.NotACall -> false

            and carriesOwner (value: MirValue) =
                movesOwner value || handsBackCarrier value

            // A move of the owner or of a carrier local: a retiring `take` or a transfer.
            and movesOwner (value: MirValue) =
                (dispositionTakenLocal value |> Option.exists (snd >> ownerLocal))
                || (BorrowForms.movedLocal value |> Option.exists ownerLocal)

            // The values a carrier chain evaluates beside the owner (FunctionSummaries.carrierRest).
            let rec carrierRest (value: MirValue) =
                match BorrowForms.passing value with
                | ValuePassing.PassedArgument(_, _, _, _, nested) -> carrierRest nested
                | ValuePassing.NoPassingForm ->
                    match BorrowForms.parts value with
                    | ValueParts.Wrapped nested -> carrierRest nested
                    | ValueParts.Product fields -> carrierOperands (List.map snd fields)
                    | ValueParts.Captures _
                    | ValueParts.NoParts ->
                        match BorrowForms.call value with
                        | ValueCall.DirectCall(_, values) -> carrierOperands values
                        | ValueCall.InvokedCall _
                        | ValueCall.InterfaceCall _
                        | ValueCall.CallableCall _
                        | ValueCall.ScopeCall _
                        | ValueCall.NotACall -> []

            and carrierOperands (values: MirValue list) =
                values
                |> List.collect (fun argument ->
                    if movesOwner argument then []
                    elif handsBackCarrier argument then carrierRest argument
                    else [ argument ])

            // A call's arguments read as ordinary values: a carrier contributes only its rest.
            let argumentValues (values: MirValue list) =
                values
                |> List.collect (fun value ->
                    if handsBackCarrier value then
                        carrierRest value
                    else
                        [ value ])

            // The positions where a call takes the owner: directly, or as a hands-back carrier.
            let ownerPositions (values: MirValue list) =
                values
                |> List.choose (fun value ->
                    match dispositionTakenLocal value with
                    | Some(index, local) when ownerLocal local -> Some index
                    | Some _
                    | None ->
                        match BorrowForms.passing value with
                        | ValuePassing.PassedArgument(index, mode, _, _, _) when mode = Take && handsBackCarrier value ->
                            Some index
                        | ValuePassing.PassedArgument _
                        | ValuePassing.NoPassingForm -> None)

            // A carrier temporary: a local initialized from a carrier call's value (nested, or the
            // success value of its invoke terminator), so a later `take` of it or its transfer into
            // a failure payload reads as the binder's nested call does. The chain is acyclic, so a pass per carrier depth settles.
            let carrierInitializers =
                function'.Blocks
                |> List.collect (fun block -> block.Instructions |> List.choose MirInstruction.wholeDefinition)

            let mutable growing = true

            while growing do
                growing <- false

                for local, value in carrierInitializers do
                    let carrier = carriesOwner value

                    if carrier && carrierLocals.Add local then
                        growing <- true

            // A taken thunk capturing the owner: the callee's disposition when it invokes the thunk,
            // under the same hands-back and retention gates as a direct argument (takenBy).
            let captureInvocations target (values: MirValue list) =
                let mutable dispositions = Set.empty

                for value in values do
                    match value.Kind with
                    | MirPass(index, Take, _, _, { Kind = MirClosedThunk(thunk, captures, _, _, _) }) when
                        not (retainedLocally target [ index ] values)
                        ->
                        for _, capture in captures do
                            match dispositionTakenLocal capture with
                            | Some(captureIndex, local) when ownerLocal local ->
                                match directTakeDisposition target with
                                | Some disposition when not (takeHandsBackAt target index) ->
                                    dispositions <- Set.add disposition dispositions
                                | Some _ -> ()
                                | None ->
                                    let known =
                                        match invocationDependencies.TryGetValue key with
                                        | true, values -> values
                                        | _ -> Set.empty

                                    invocationDependencies[key] <-
                                        Set.add ((target, index), (thunk, captureIndex)) known
                            | _ -> ()
                    | _ -> ()

                dispositions

            let cleanupTargetsByOwner =
                [ effectiveFunctions
                  |> List.choose (fun cleanup ->
                      if cleanup.IsCleanup then
                          cleanup.OwnerTypeId |> Option.map (fun owner -> owner, cleanup.FunctionId)
                      else
                          None)
                  body.ImportedFunctions
                  |> List.choose (fun cleanup ->
                      if cleanup.IsCleanup then
                          cleanup.OwnerTypeId |> Option.map (fun owner -> owner, cleanup.FunctionId)
                      else
                          None) ]
                |> List.concat
                |> List.groupBy fst
                |> List.choose (fun (owner, candidates) ->
                    match candidates |> List.map snd |> List.distinct with
                    | [ target ] -> Some(owner, target)
                    | _ -> None)
                |> Map.ofList

            let cleanupDispositionsByLocal =
                let action =
                    function
                    | MirStaticCleanup(local, _, target) -> Some(local, Discharged target)
                    | MirIntrinsicCleanup(local, owner, _) ->
                        Map.tryFind owner cleanupTargetsByOwner
                        |> Option.map (fun target -> local, Discharged target)
                    | MirCallableCleanup(local, typeId) -> Some(local, EnvironmentDischarged typeId)
                    | MirDeferredThunk _
                    | MirStaticPlaceCleanup _
                    | MirIntrinsicPlaceCleanup _
                    | MirCallablePlaceCleanup _ -> None

                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.collect (function
                        | MirRegisterCleanup(_, cleanup) -> action cleanup |> Option.toList
                        | MirEvaluate { Kind = MirCall(target,
                                                       [ { Kind = MirPass(0,
                                                                          Take,
                                                                          true,
                                                                          _,
                                                                          { Kind = MirLoadLocal local }) } ]) } when
                            directTakeDisposition target = Some(Discharged target)
                            ->
                            [ local, Discharged target ]
                        // An expanded callable registration (MirTransforms: a retiring
                        // MirCallableDischarge) discharges the environment exactly as the
                        // registration did, so a `use`-bound Take callable keeps its
                        // EnvironmentDischarged disposition after expansion.
                        | MirEvaluate { Kind = MirUnary(MirCallableDischarge,
                                                        ({ Kind = MirTransfer(true, _, { Kind = MirLoadLocal local }) } as owner)) } when
                            (match Map.tryFind owner.Type typeDefinitions with
                             | Some { Kind = MirCallable contract } -> contract.Invocation = Take
                             | _ -> false)
                            ->
                            [ local, EnvironmentDischarged owner.Type ]
                        // An expanded intrinsic cleanup (MirTransforms) discharges exactly as
                        // its owner type's cleanup function does (WC-18).
                        | MirEvaluate { Kind = MirUnary(operation,
                                                        ({ Kind = MirLoadLocal local } | { Kind = MirTransfer(true,
                                                                                                              _,
                                                                                                              { Kind = MirLoadLocal local }) } as owner)) } when
                            MirFacts.validIntrinsicCleanup typeDefinitions owner.Type operation
                            ->
                            Map.tryFind owner.Type cleanupTargetsByOwner
                            |> Option.map (fun target -> local, Discharged target)
                            |> Option.toList
                        | MirSuspendPoint(_, _, _, _, cancellation, invokeCancellation) ->
                            cancellation.Actions
                            @ (invokeCancellation |> Option.toList |> List.collect _.Actions)
                            |> List.choose action
                        | _ -> []))
                |> Map.ofList

            let propagationTargets =
                function
                | Some(MirFail _)
                | Some MirPanic
                | Some MirTrap
                | Some MirUnreachable -> Some []
                | Some(MirGoto target)
                | Some(MirInvokeNoPanic(_, _, target))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, _, target, _)) -> Some [ target ]
                | Some(MirInvoke(_, _, success, failure))
                | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _)) -> Some [ success; failure ]
                | Some(MirBoxCreate(_, _, _, success, failure, _))
                | Some(MirSystemBoxAllocate(_, _, _, success, failure, _)) -> Some [ success; failure ]
                | Some(MirListReserve(_, _, success, failure))
                | Some(MirSystemListReserve(_, _, success, failure))
                | Some(MirSmallListAdd(_, _, success, failure))
                | Some(MirSmallListSet(_, _, _, success, failure))
                | Some(MirCheckedBinary(_, _, _, _, success, failure))
                | Some(MirCheckedBinaryFailure(_, _, _, _, _, _, _, success, failure, _, _))
                | Some(MirCheckedRefCount(_, _, _, success, failure))
                | Some(MirTryResult(_, _, success, _, failure))
                | Some(MirBranch(_, success, failure)) -> Some [ success; failure ]
                | Some(MirInvokePanic(_, _, success, _))
                | Some(MirInterfaceInvokePanic(_, _, _, _, success, _, _)) -> Some [ success ]
                | Some(MirInvokeFailurePanic(_, _, success, failure, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, _, _)) -> Some [ success; failure ]
                | Some(MirCallableInvoke(_, _, success, failure, _)) -> Some(success :: (failure |> Option.toList))
                | _ -> None

            let failurePropagatingBlocks =
                let parents = System.Collections.Generic.Dictionary<_, ResizeArray<_>>()
                let remaining = System.Collections.Generic.Dictionary<_, int>()
                let reached = System.Collections.Generic.HashSet<_>()
                let pending = System.Collections.Generic.Queue<_>()
                let mutable work = 0

                for block in function'.Blocks do
                    work <- work + 1

                    match propagationTargets block.Terminator with
                    | Some [] ->
                        if reached.Add block.Id then
                            pending.Enqueue block.Id
                    | Some targets ->
                        remaining[block.Id] <- targets.Length

                        for target in targets do
                            work <- work + 1

                            match parents.TryGetValue target with
                            | true, values -> values.Add block.Id
                            | false, _ -> parents[target] <- ResizeArray([ block.Id ])
                    | None -> ()

                while pending.Count > 0 do
                    work <- work + 1

                    if work > 1048576 then
                        invalidOp "BND001 MIR failure propagation exceeds the admitted work budget"

                    match parents.TryGetValue(pending.Dequeue()) with
                    | true, values ->
                        for parent in values do
                            work <- work + 1
                            remaining[parent] <- remaining[parent] - 1

                            if remaining[parent] = 0 && reached.Add parent then
                                pending.Enqueue parent
                    | false, _ -> ()

                if work > 1048576 then
                    invalidOp "BND001 MIR failure propagation exceeds the admitted work budget"

                reached

            let rec analyzeValue inFailurePayload (value: MirValue) =
                let many values =
                    values
                    |> List.map (analyzeValue inFailurePayload)
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)

                let call target values =
                    let dispositions, dependencies = many (argumentValues values)
                    let nested = Set.union dispositions (captureInvocations target values), dependencies

                    ownerPositions values
                    |> List.fold (fun state index -> takenBy inFailurePayload target values state index) nested

                match value.Kind with
                | MirTransfer(true, _, { Kind = MirLoadLocal local }) when ownerLocal local ->
                    if inFailurePayload then
                        Set.singleton Returned, Set.empty
                    else
                        Set.empty, Set.empty
                // The success value of an invoked carrier call in a propagated failure payload: the
                // owner travels in it (Returned); the terminator read the call's own arguments.
                | MirInvokeSuccess _ when inFailurePayload && handsBackCarrier value ->
                    Set.singleton Returned, Set.empty
                | MirCall(target, values) -> call target values
                | MirInterfaceCall(subject, interfaceId, slot, values, interfaceArguments) ->
                    dispositionInterfaceTarget subject interfaceId interfaceArguments slot
                    |> Option.map (fun target -> call target values)
                    |> Option.toList
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (many values)
                | MirStructuredCallbackScope(_, values) ->
                    let dispositions, dependencies = many values

                    values
                    |> List.indexed
                    |> List.choose (fun (index, value) ->
                        match value.Kind with
                        | MirPass(_, Take, true, _, { Kind = MirLoadLocal local })
                        | MirTransfer(true, _, { Kind = MirLoadLocal local }) -> Some(index, local)
                        | _ -> None)
                    |> List.filter (snd >> ownerLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match index with
                            | 1 -> Set.add (EnvironmentDischarged parameter.Type) dispositions, dependencies
                            | _ -> dispositions, dependencies)
                        (dispositions, dependencies)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _, _) -> analyzeValue inFailurePayload nested
                | MirBinary(left, _, right) -> many [ left; right ]
                | MirProduct(_, fields) -> fields |> List.map snd |> many
                | MirFixedArrayValue values -> many values
                | MirFixedArrayRepeat(value, _) -> analyzeValue inFailurePayload value
                | MirSumCase(_, _, values) -> many values
                | _ -> Set.empty, Set.empty

            // Whether a local's storage ends right after the instruction at `index` (only its own
            // whole reclaim between): the hidden local of an explicit `_ = owner;` discard, which
            // ends at its statement (Reclaimed, BB1, as FunctionSummaries and HirCallContracts read
            // the discard).
            // The reclaim of a discarded carrier (C6 B1) names the carrier's own type, and a later
            // phase may reclaim it field by field: every reclaim rooted at the local is its own.
            let endsAfter (instructions: MirInstruction list) index local =
                let ownReclaim =
                    function
                    | MirStorageReclaim reclaim -> reclaim.Root = local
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
                    | MirSuspendPoint _ -> false

                instructions
                |> List.skip (index + 1)
                |> List.skipWhile ownReclaim
                |> List.tryHead = Some(MirStorageDead local)

            // `use x = Keep(take owner)` (BB1 priority shape, BP-R87): an infallible callee that may
            // hand the owner back, whose result the `use` cleanup discharges on every later edge, as
            // FunctionSummaries.ownerUse reads it.
            let terminatorsByBlock =
                function'.Blocks
                |> List.map (fun block -> block.Id, block.Terminator)
                |> Map.ofList

            // The `use` registration of `local` when it discharges the owner.
            let registeredDischarge local =
                Map.tryFind local cleanupDispositionsByLocal
                |> Option.filter (function
                    | Discharged _ -> true
                    | Returned
                    | Transferred _
                    | EnvironmentDischarged _
                    | Committed _
                    | Invoked _
                    | Reclaimed _ -> false)

            // `use h = Holder { F: take owner, ... }` (BORROW-CLOSEOUT-002 C6 B1, UseCleanup): the
            // registered aggregate holds the owner as a direct field, as FunctionSummaries.ownerUse
            // reads it.
            let aggregateDischarge local (value: MirValue) =
                match BorrowForms.parts value with
                | ValueParts.Product fields when fields |> List.exists (snd >> movesOwner) -> registeredDischarge local
                | ValueParts.Product _
                | ValueParts.Wrapped _
                | ValueParts.Captures _
                | ValueParts.NoParts -> None

            let handBackDischarge local (value: MirValue) =
                let handsBackOwner target values =
                    let positions = ownerPositions values

                    List.exists (takeHandsBackAt target) positions
                    && (directTakeDisposition target).IsSome
                    && not (writeCapable target positions values)

                match BorrowForms.call value with
                | ValueCall.DirectCall(target, values) when handsBackOwner target values -> registeredDischarge local
                // A callee that may panic is a terminator whose success value the `use` registers
                // (MirLowering: MirInvokePanic, then MirInvokeSuccess); the binder reads the same call
                // (member review F2).
                | ValueCall.InvokedCall predecessor ->
                    match Map.tryFind predecessor terminatorsByBlock with
                    | Some(Some(MirInvokePanic(target, values, _, _)))
                    | Some(Some(MirInvokeNoPanic(target, values, _))) ->
                        if handsBackOwner target values then
                            registeredDischarge local
                        else
                            None
                    | Some(Some(MirReturn _))
                    | Some(Some(MirFail _))
                    | Some(Some(MirInvoke _))
                    | Some(Some(MirInvokeFailurePanic _))
                    | Some(Some(MirCallableInvoke _))
                    | Some(Some(MirInterfaceInvokeNoPanic _))
                    | Some(Some(MirInterfaceInvoke _))
                    | Some(Some(MirInterfaceInvokePanic _))
                    | Some(Some(MirInterfaceInvokeFailurePanic _))
                    | Some(Some(MirBoxCreate _))
                    | Some(Some(MirSystemBoxAllocate _))
                    | Some(Some(MirListReserve _))
                    | Some(Some(MirSystemListReserve _))
                    | Some(Some(MirSmallListAdd _))
                    | Some(Some(MirSmallListSet _))
                    | Some(Some(MirCheckedBinary _))
                    | Some(Some(MirCheckedBinaryFailure _))
                    | Some(Some(MirCheckedRefCount _))
                    | Some(Some(MirTryResult _))
                    | Some(Some(MirPanic))
                    | Some(Some(MirTrap))
                    | Some(Some(MirGoto _))
                    | Some(Some(MirBranch _))
                    | Some(Some(MirUnreachable))
                    | Some None
                    | None -> None
                | ValueCall.DirectCall _
                | ValueCall.InterfaceCall _
                | ValueCall.CallableCall _
                | ValueCall.ScopeCall _
                | ValueCall.NotACall -> None

            let ownerDischarge local value =
                aggregateDischarge local value
                |> Option.orElseWith (fun () -> handBackDischarge local value)

            let instruction failurePayloadLocal endsHere =
                function
                | MirInitializeLocal(local, value) when (ownerDischarge local value).IsSome ->
                    Set.singleton (ownerDischarge local value).Value, Set.empty
                | MirSnapshotLocal(local, value)
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                    match value.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal source }) when ownerLocal source ->
                        match Map.tryFind local cleanupDispositionsByLocal with
                        | Some disposition -> Set.singleton disposition, Set.empty
                        | None when endsHere local -> Set.singleton (Reclaimed parameter.Type), Set.empty
                        | None -> analyzeValue (failurePayloadLocal = Some local) value
                    | MirUnary(MirOwnedArrayFromList,
                               { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal source }) })
                    | MirUnary((MirBoxIntoInner | MirFailureSetCast),
                               { Kind = MirTransfer(true, _, { Kind = MirLoadLocal source }) }) when ownerLocal source ->
                        // Match the authenticated cleanup of the transferred payload.
                        // A destination without static cleanup still only transfers it.
                        let disposition =
                            match Map.tryFind local cleanupDispositionsByLocal with
                            | Some(Discharged _ as cleanup) -> cleanup
                            | Some(EnvironmentDischarged _)
                            | None -> Transferred value.Type
                            | Some _ -> Transferred value.Type

                        Set.singleton disposition, Set.empty
                    | _ -> analyzeValue (failurePayloadLocal = Some local) value
                | MirStoreField(_, _, value) -> analyzeValue false value
                | MirEvaluate value -> analyzeValue false value
                | MirRegisterCleanup(_, MirDeferredThunk(target, captures)) when
                    captures
                    |> List.exists (fun (local, mode, _, _) -> ownerLocal local && mode = Take)
                    ->
                    (directTakeDisposition target |> Option.toList |> Set.ofList), Set.empty
                | _ -> Set.empty, Set.empty

            let terminator =
                function
                | Some(MirReturn value) -> analyzeValue false value
                | Some(MirFail value) -> analyzeValue true value
                | Some(MirInvoke(target, values, _, _))
                | Some(MirInvokeNoPanic(target, values, _))
                | Some(MirInvokePanic(target, values, _, _))
                | Some(MirInvokeFailurePanic(target, values, _, _, _)) ->
                    let nested =
                        (captureInvocations target values, Set.empty)
                        :: (argumentValues values |> List.map (analyzeValue false))

                    ownerPositions values
                    |> List.fold
                        (fun state index -> takenBy false target values state index)
                        (nested
                         |> List.fold
                             (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                 Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                             (Set.empty, Set.empty))
                | Some(MirInterfaceInvoke(subject, interfaceId, slot, values, _, _, interfaceArguments))
                | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, slot, values, _, interfaceArguments))
                | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, values, _, _, interfaceArguments))
                | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, slot, values, _, _, _, interfaceArguments)) ->
                    dispositionInterfaceTarget subject interfaceId interfaceArguments slot
                    |> Option.map (fun target ->
                        let nested =
                            argumentValues values
                            |> List.map (analyzeValue false)
                            |> List.fold
                                (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                    Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                                (captureInvocations target values, Set.empty)

                        ownerPositions values
                        |> List.fold (fun state index -> takenBy false target values state index) nested)
                    |> Option.toList
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)
                | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                    let dispositions, dependencies =
                        callable :: values
                        |> List.map (analyzeValue false)
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)

                    match dispositionTakenLocal callable with
                    | Some(_, local) when ownerLocal local ->
                        Set.add (Invoked parameter.Type) dispositions, dependencies
                    | _ -> dispositions, dependencies
                | Some(MirBoxCreate(_, _, values, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) ->
                    values
                    |> List.choose dispositionTakenLocal
                    |> List.filter (snd >> ownerLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                        (Set.empty, Set.empty)
                | Some(MirListReserve(receiver, additional, _, _))
                | Some(MirSystemListReserve(receiver, additional, _, _)) ->
                    [ receiver; additional ]
                    |> List.map (analyzeValue false)
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)
                | Some(MirSmallListAdd(receiver, added, _, _)) ->
                    [ analyzeValue false receiver; analyzeValue true added ]
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)
                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                    [ analyzeValue false receiver
                      analyzeValue false index
                      analyzeValue true value ]
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _))
                | Some(MirCheckedRefCount(_, value, _, _, _)) -> analyzeValue false value
                // A checked operation's operands are evaluated before its own edges, so a
                // commit inside them (`try FA(v + Count(take l))`) is the owner's disposition
                // as the binder records it (FALLIBLE-TAKE-RECLAIM-001 join row d).
                | Some(MirCheckedBinary(left, _, right, _, _, _))
                | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, _, _)) ->
                    [ analyzeValue false left; analyzeValue false right ]
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)
                | _ -> Set.empty, Set.empty

            let unionPair (dispositions, dependencies) (nextDispositions, nextDependencies) =
                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies

            let perBlock =
                function'.Blocks
                |> List.map (fun block ->
                    let failurePayloadLocal =
                        match block.Terminator with
                        | Some(MirFail { Kind = MirLoadLocal local }) -> Some local
                        | _ -> None

                    let tryDisposition =
                        match block.Terminator with
                        | Some(MirTryResult({ Kind = MirLoadLocal resultLocal }, _, _, _, failure)) when
                            failurePropagatingBlocks.Contains failure
                            && (block.Instructions
                                |> Seq.exists (function
                                    | (MirInitializeLocal(local,
                                                          { Kind = MirTransfer(true, _, { Kind = MirLoadLocal source }) }) | MirStoreLocal(local,
                                                                                                                                           { Kind = MirTransfer(true,
                                                                                                                                                                _,
                                                                                                                                                                { Kind = MirLoadLocal source }) })) ->
                                        local = resultLocal && ownerLocal source
                                    | _ -> false))
                            ->
                            Set.singleton Returned, Set.empty
                        | _ -> Set.empty, Set.empty

                    (block.Instructions
                     |> List.mapi (fun index -> instruction failurePayloadLocal (endsAfter block.Instructions index)))
                    @ [ terminator block.Terminator; tryDisposition ]
                    |> List.fold unionPair (Set.empty, Set.empty))

            // Only a disposition in a block that can reach a failure exit is published (CO-R76):
            // the backward may-reach set of the `MirFail` blocks over the propagation targets. A
            // function with no failure exit publishes where the owner ends.
            let failExit terminator =
                match terminator with
                | MirFail _ -> true
                | MirReturn _
                | MirInvoke _
                | MirInvokeNoPanic _
                | MirInvokePanic _
                | MirInvokeFailurePanic _
                | MirCallableInvoke _
                | MirInterfaceInvokeNoPanic _
                | MirInterfaceInvoke _
                | MirInterfaceInvokePanic _
                | MirInterfaceInvokeFailurePanic _
                | MirBoxCreate _
                | MirSystemBoxAllocate _
                | MirListReserve _
                | MirSystemListReserve _
                | MirSmallListAdd _
                | MirSmallListSet _
                | MirCheckedBinary _
                | MirCheckedBinaryFailure _
                | MirCheckedRefCount _
                | MirTryResult _
                | MirPanic
                | MirTrap
                | MirGoto _
                | MirBranch _
                | MirUnreachable -> false

            let exits =
                function'.Blocks
                |> List.filter (fun block -> block.Terminator |> Option.exists failExit)
                |> List.map _.Id
                |> Set.ofList

            let reaching =
                if exits.IsEmpty then
                    function'.Blocks |> List.map _.Id |> Set.ofList
                else
                    let parents = System.Collections.Generic.Dictionary<_, ResizeArray<_>>()

                    for block in function'.Blocks do
                        for target in propagationTargets block.Terminator |> Option.defaultValue [] do
                            match parents.TryGetValue target with
                            | true, list -> list.Add block.Id
                            | _ ->
                                let list = ResizeArray<_>()
                                list.Add block.Id
                                parents[target] <- list

                    let reached = System.Collections.Generic.HashSet<_>(exits)
                    let pending = System.Collections.Generic.Queue<_>(exits)

                    while pending.Count > 0 do
                        let target = pending.Dequeue()

                        match parents.TryGetValue target with
                        | true, list ->
                            for parent in list do
                                if reached.Add parent then
                                    pending.Enqueue parent
                        | _ -> ()

                    Set.ofSeq reached

            List.zip function'.Blocks perBlock
            |> List.filter (fun (block, _) -> reaching.Contains block.Id)
            |> List.map snd
            |> List.fold unionPair (Set.empty, Set.empty)

        let requiredDispositionIndices (function': MirFunction) =
            function'.Parameters
            |> List.map (fun parameter -> parameter.Mode, parameter.Type)
            |> OwnershipObligations.takeFailureDispositionIndices
                dispositionCopy
                (function'.FailureType.IsSome && not (invalidDispositionFailureType function'))

        let takeDispositionAnalyses =
            effectiveFunctions
            |> List.collect (fun function' ->
                requiredDispositionIndices function'
                |> List.map (fun index ->
                    (function'.FunctionId, index), analyzeTakeDisposition function' function'.Parameters[index]))
            |> Map.ofList

        let dispositionOwnerTypes =
            effectiveFunctions
            |> List.collect (fun function' ->
                function'.Parameters
                |> List.mapi (fun index parameter -> (function'.FunctionId, index), parameter.Type))
            |> Map.ofList

        let initialTakeDispositions =
            body.ImportedFunctions
            |> List.collect (fun imported ->
                imported.TakeFailureDispositions
                |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
            |> List.fold (fun state (key, values) -> Map.add key values state) Map.empty

        let verifiedTakeDispositions =
            OwnershipObligations.resolveTakeFailureDispositions
                id
                directTakeDisposition
                (invocationDependencies
                 |> Seq.map (fun pair -> pair.Key, pair.Value)
                 |> Map.ofSeq)
                dispositionOwnerTypes
                initialTakeDispositions
                takeDispositionAnalyses

        let invalidTakeDispositions =
            let invalidImported =
                body.ImportedFunctions
                |> List.exists (fun import ->
                    let requiredIndices =
                        List.zip import.ParameterModes import.ParameterTypes
                        |> OwnershipObligations.takeFailureDispositionIndices dispositionCopy import.FailureType.IsSome

                    let invalid =
                        (import.TakeFailureDispositions |> List.map fst) <> requiredIndices
                        || (import.TakeFailureDispositions
                            |> List.exists (fun (index, values) ->
                                values.IsEmpty
                                || values <> (values |> List.distinct |> List.sort)
                                || (values
                                    |> List.exists (function
                                        | Returned -> false
                                        | Transferred typeId -> not (validTypes.Contains typeId)
                                        | Discharged target -> directTakeDisposition target <> Some(Discharged target)
                                        | EnvironmentDischarged typeId ->
                                            match Map.tryFind typeId typeDefinitions with
                                            | Some { Kind = MirCallable contract } ->
                                                typeId <> import.ParameterTypes[index] || contract.Invocation <> Take
                                            | _ -> true
                                        | Committed target ->
                                            directTakeDisposition target <> Some(Committed target)
                                            || takeHandsBackAll target
                                        | Invoked typeId ->
                                            match Map.tryFind typeId typeDefinitions with
                                            | Some { Kind = MirCallable contract } ->
                                                typeId <> import.ParameterTypes[index] || contract.Invocation <> Take
                                            | _ -> true
                                        | Reclaimed typeId ->
                                            typeId <> import.ParameterTypes[index]
                                            || not (validTypes.Contains typeId)
                                            || input.RequiresCleanup typeId))))

                    invalid)

            invalidImported
            || (effectiveFunctions
                |> List.exists (fun function' ->
                    let expected =
                        requiredDispositionIndices function'
                        |> List.map (fun index ->
                            let key = function'.FunctionId, index

                            let values =
                                match Map.tryFind key takeDispositionAnalyses with
                                | Some(_, dependencies) when
                                    dependencies
                                    |> Set.forall (fun dependency ->
                                        Map.tryFind dependency verifiedTakeDispositions
                                        |> Option.exists (Set.isEmpty >> not))
                                    ->
                                    Map.tryFind key verifiedTakeDispositions |> Option.defaultValue Set.empty
                                | _ -> Set.empty

                            index, values |> Set.toList)

                    if expected |> List.exists (snd >> List.isEmpty) then
                        true
                    elif expectedPhase = Primitive || expectedPhase = CodegenReady then
                        let requiredIndices = expected |> List.map fst

                        let invalid =
                            expected <> function'.TakeFailureDispositions
                            || (function'.TakeFailureDispositions |> List.map fst) <> requiredIndices
                            || (function'.TakeFailureDispositions
                                |> List.exists (fun (index, dispositions) ->
                                    index < 0
                                    || index >= function'.Parameters.Length
                                    || dispositions.IsEmpty
                                    || dispositions <> (dispositions |> List.distinct |> List.sort)
                                    || (dispositions
                                        |> List.exists (function
                                            | Returned -> false
                                            | Transferred typeId -> not (validTypes.Contains typeId)
                                            | Discharged target ->
                                                directTakeDisposition target <> Some(Discharged target)
                                            | EnvironmentDischarged typeId ->
                                                match Map.tryFind typeId typeDefinitions with
                                                | Some { Kind = MirCallable contract } ->
                                                    typeId <> function'.Parameters[index].Type
                                                    || contract.Invocation <> Take
                                                | _ -> true
                                            | Committed target ->
                                                directTakeDisposition target <> Some(Committed target)
                                                || takeHandsBackAll target
                                            | Invoked typeId ->
                                                match Map.tryFind typeId typeDefinitions with
                                                | Some { Kind = MirCallable contract } ->
                                                    typeId <> function'.Parameters[index].Type
                                                    || contract.Invocation <> Take
                                                | _ -> true
                                            | Reclaimed typeId ->
                                                typeId <> function'.Parameters[index].Type
                                                || not (validTypes.Contains typeId)
                                                || input.RequiresCleanup typeId))))

                        invalid
                    else
                        expected <> function'.TakeFailureDispositions))

        let summaryCalls (function': MirFunction) =
            let calls = System.Collections.Generic.HashSet<FunctionId>()
            let values = System.Collections.Generic.Stack<MirValue>()
            let pushValues nested = nested |> List.iter values.Push

            let pushValue (value: MirValue) =
                match value.Kind with
                | MirCall(target, arguments) ->
                    calls.Add target |> ignore
                    pushValues arguments
                | MirInterfaceCall(_, _, _, arguments, _)
                | MirAtomicOperation(_, _, arguments)
                | MirFloatOperation(_, arguments)
                | MirIntegerNamed(_, arguments)
                | MirFixedArrayValue arguments
                | MirSumCase(_, _, arguments) -> pushValues arguments
                | MirCallableCall(callable, arguments) -> pushValues (callable :: arguments)
                | MirClosedThunk(_, captures, _, _, _) -> captures |> List.iter (snd >> values.Push)
                | MirProduct(_, fields) -> fields |> List.iter (snd >> values.Push)
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _, _)
                | MirAwait nested
                | MirFixedArrayRepeat(nested, _) -> values.Push nested
                | MirBinary(left, _, right) -> pushValues [ left; right ]
                | _ -> ()

            let instruction =
                function
                | MirSnapshotLocal(_, value)
                | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                | MirStoreField(_, _, value)
                | MirEvaluate value -> values.Push value
                | MirRegisterCleanup(_, MirDeferredThunk(target, _))
                | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> calls.Add target |> ignore
                | _ -> ()

            let terminator =
                function
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirBranch(value, _, _))
                | Some(MirTryResult(value, _, _, _, _)) -> values.Push value
                | Some(MirInvoke(target, arguments, _, _))
                | Some(MirInvokeNoPanic(target, arguments, _))
                | Some(MirInvokePanic(target, arguments, _, _))
                | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                    calls.Add target |> ignore
                    pushValues arguments
                | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _))
                | Some(MirBoxCreate(_, _, arguments, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> pushValues arguments
                | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> pushValues (callable :: arguments)
                | Some(MirListReserve(left, right, _, _))
                | Some(MirSystemListReserve(left, right, _, _))
                | Some(MirSmallListAdd(left, right, _, _))
                | Some(MirCheckedBinary(left, _, right, _, _, _)) -> pushValues [ left; right ]
                | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                    pushValues ([ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList))
                | Some(MirSmallListSet(receiver, index, value, _, _)) -> pushValues [ receiver; index; value ]
                | Some(MirCheckedRefCount(_, value, _, _, _)) -> values.Push value
                | _ -> ()

            for block in function'.Blocks do
                block.Instructions |> List.iter instruction
                terminator block.Terminator

            while values.Count > 0 do
                pushValue (values.Pop())

            calls |> Seq.toList

        let summaryFunctionIds = functionsById |> Map.keys |> Seq.toList

        let summaryDependencies =
            summaryFunctionIds
            |> List.map (fun functionId ->
                functionId,
                summaryCalls functionsById[functionId]
                |> List.filter functionsById.ContainsKey
                |> List.distinct)
            |> Map.ofList

        let summaryDependents =
            summaryFunctionIds
            |> List.map (fun functionId -> functionId, ResizeArray<FunctionId>())
            |> dict

        for KeyValue(source, dependencies) in summaryDependencies do
            for dependency in dependencies do
                summaryDependents[dependency].Add source

        let cleanupFunctionSafeCache =
            System.Collections.Generic.Dictionary<FunctionId, bool>()

        let rec cleanupFunctionSafeCore visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match Map.tryFind functionId functionsById with
                | None ->
                    Map.tryFind functionId importedFunctionsById
                    |> Option.exists (fun imported -> imported.FailureType.IsNone)
                | Some function' when function'.FailureType.IsSome -> false
                | Some function' ->
                    let visiting = Set.add functionId visiting

                    let rec valueSafe (value: MirValue) =
                        let many values = values |> List.forall valueSafe

                        match value.Kind with
                        | MirCall(target, arguments) -> many arguments && cleanupFunctionSafe visiting target
                        | MirAtomicOperation(_, _, arguments) -> many arguments
                        | MirFloatOperation(_, arguments)
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall(_, _, _, arguments, _) -> many arguments
                        | MirCallableCall(callable, arguments) -> many (callable :: arguments)
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _) -> valueSafe nested
                        | MirUnary(_, nested) -> valueSafe nested
                        | MirBinary(left, _, right) -> valueSafe left && valueSafe right
                        | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                        | MirFixedArrayValue values -> many values
                        | MirFixedArrayRepeat(value, _) -> valueSafe value
                        | MirSumCase(_, _, values) -> many values
                        | _ -> true

                    let instructionSafe =
                        function
                        | MirSnapshotLocal(_, value)
                        | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> valueSafe value
                        | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> cleanupFunctionSafe visiting target
                        | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> cleanupFunctionSafe visiting target
                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> true
                        | MirRegisterCleanup(_, MirCallableCleanup _) -> true
                        | _ -> true

                    let terminatorSafe =
                        function
                        | Some(MirReturn value) -> valueSafe value
                        | Some(MirGoto _)
                        | Some MirUnreachable
                        | None -> true
                        | Some(MirBranch(condition, _, _)) -> valueSafe condition
                        | Some(MirInvokeNoPanic(target, arguments, _)) ->
                            List.forall valueSafe arguments && cleanupFunctionSafe visiting target
                        | _ -> false

                    function'.Blocks
                    |> List.forall (fun block ->
                        List.forall instructionSafe block.Instructions
                        && terminatorSafe block.Terminator)

        and cleanupFunctionSafe visiting functionId =
            match cleanupFunctionSafeCache.TryGetValue functionId with
            | true, result -> result
            | _ -> cleanupFunctionSafeCore visiting functionId

        let functionExitSafeCache =
            System.Collections.Generic.Dictionary<bool * bool * FunctionId, bool>()

        let rec functionExitSafeCore requireNoPanic requireNoTrap visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match Map.tryFind functionId functionsById with
                | None ->
                    Map.tryFind functionId importedFunctionsById
                    |> Option.exists (fun imported ->
                        (not requireNoPanic || not imported.MayPanic)
                        && (not requireNoTrap || not imported.MayTrap))
                | Some function' ->
                    let visiting = Set.add functionId visiting

                    let callableSafe typeId =
                        Map.tryFind typeId typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirCallable contract ->
                                (not requireNoPanic || contract.NoPanic)
                                && (not requireNoTrap || contract.NoTrap)
                            | _ -> false)

                    let interfaceSafe slot =
                        MirFacts.interfaceSlotMethod input.InterfaceSlots slot
                        |> Option.exists (fun method' ->
                            (not requireNoPanic || method'.NoPanic) && (not requireNoTrap || method'.NoTrap))

                    // A primitive operation's panic and trap come from the canonical table (BA4).
                    let primitiveSafe kind =
                        match
                            MirOperation.valueEffect
                                (fun typeId ->
                                    Map.tryFind typeId fixedArrays
                                    |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                                kind
                        with
                        | Some effect ->
                            (not requireNoPanic || not (PrimitiveEffect.mayPanic effect))
                            && (not requireNoTrap || not (PrimitiveEffect.mayTrap effect))
                        | None -> true

                    let rec valueSafe (value: MirValue) =
                        let many values = values |> List.forall valueSafe

                        match value.Kind with
                        | MirCall(target, arguments) ->
                            many arguments && functionExitSafe requireNoPanic requireNoTrap visiting target
                        | MirAtomicOperation(_, _, arguments) -> many arguments
                        | MirFloatOperation(_, arguments)
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall(_, _, slot, arguments, _) -> many arguments && interfaceSafe slot
                        | MirCallableCall(callable, arguments) ->
                            many (callable :: arguments) && callableSafe callable.Type
                        | MirUnary(_, nested) -> primitiveSafe value.Kind && valueSafe nested
                        | MirScratchAllocator _ -> primitiveSafe value.Kind
                        | MirAwait nested
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _)
                        | MirFixedArrayRepeat(nested, _) -> valueSafe nested
                        | MirBinary(left, _, right) -> primitiveSafe value.Kind && valueSafe left && valueSafe right
                        | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
                        | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                        | MirFixedArrayValue values
                        | MirSumCase(_, _, values) -> many values
                        | _ -> true

                    let instructionSafe =
                        function
                        | MirSnapshotLocal(_, value)
                        | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> valueSafe value
                        | MirRegisterCleanup(_, MirDeferredThunk(target, _))
                        | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                            functionExitSafe requireNoPanic requireNoTrap visiting target
                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> true
                        | MirRegisterCleanup(_, MirCallableCleanup _) -> true
                        | _ -> true

                    let terminatorSafe =
                        function
                        | Some MirPanic -> not requireNoPanic
                        | Some MirTrap -> not requireNoTrap
                        | Some(MirCheckedBinary _)
                        | Some(MirCheckedRefCount _) -> not requireNoPanic
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirTryResult(value, _, _, _, _))
                        | Some(MirBranch(value, _, _)) -> valueSafe value
                        | Some(MirInvoke(target, arguments, _, _))
                        | Some(MirInvokeNoPanic(target, arguments, _))
                        | Some(MirInvokePanic(target, arguments, _, _))
                        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                            List.forall valueSafe arguments
                            && functionExitSafe requireNoPanic requireNoTrap visiting target
                        | Some(MirInterfaceInvoke(_, _, slot, arguments, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, slot, arguments, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, slot, arguments, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, slot, arguments, _, _, _, _)) ->
                            List.forall valueSafe arguments && interfaceSafe slot
                        | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                            valueSafe callable
                            && List.forall valueSafe arguments
                            && callableSafe callable.Type
                        | Some(MirListReserve(receiver, additional, _, _))
                        | Some(MirSystemListReserve(receiver, additional, _, _))
                        | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                            valueSafe receiver && valueSafe additional
                        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                            valueSafe receiver && valueSafe index && valueSafe value
                        | Some(MirBoxCreate(_, _, arguments, _, _, _))
                        | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> List.forall valueSafe arguments
                        | _ -> true

                    function'.Blocks
                    |> List.forall (fun block ->
                        List.forall instructionSafe block.Instructions
                        && terminatorSafe block.Terminator)

        and functionExitSafe requireNoPanic requireNoTrap visiting functionId =
            let key = requireNoPanic, requireNoTrap, functionId

            match functionExitSafeCache.TryGetValue key with
            | true, result -> result
            | _ -> functionExitSafeCore requireNoPanic requireNoTrap visiting functionId

        let effectFunctionSafeCache =
            System.Collections.Generic.Dictionary<bool * FunctionId, bool>()

        let rec effectFunctionSafeCore requirePure visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match Map.tryFind functionId functionsById with
                | None ->
                    Map.tryFind functionId importedFunctionsById
                    |> Option.exists (fun imported -> imported.NoAlloc && (not requirePure || imported.Pure))
                | Some function' ->
                    let visiting = Set.add functionId visiting

                    let callableSafe typeId =
                        not requirePure
                        && (Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract -> contract.NoAlloc
                                | _ -> false))

                    let rec valueSafe (value: MirValue) =
                        let many values = values |> List.forall valueSafe

                        match value.Kind with
                        | MirCall(target, arguments) -> many arguments && effectFunctionSafe requirePure visiting target
                        | MirAtomicOperation(_, _, arguments) -> many arguments && not requirePure
                        | MirFloatOperation(_, arguments)
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall(_, _, slot, arguments, _) ->
                            many arguments
                            && (MirFacts.interfaceSlotMethod input.InterfaceSlots slot
                                |> Option.exists (fun method' -> method'.NoAlloc && (not requirePure || method'.Pure)))
                        | MirCallableCall(callable, arguments) ->
                            many (callable :: arguments) && callableSafe callable.Type
                        | MirClosedThunk(_, captures, _, _, _) -> captures |> List.forall (snd >> valueSafe)
                        | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease),
                                   nested) -> valueSafe nested && not requirePure
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirUnary(_, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _) -> valueSafe nested
                        | MirBinary(left, _, right) -> valueSafe left && valueSafe right
                        | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                        | MirFixedArrayValue values -> many values
                        | MirFixedArrayRepeat(value, _) -> valueSafe value
                        | MirSumCase(_, _, values) -> many values
                        | _ -> true

                    let instructionSafe =
                        function
                        | MirSnapshotLocal(_, value)
                        | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> valueSafe value
                        | MirRegisterCleanup(_, MirDeferredThunk(target, _)) ->
                            effectFunctionSafe requirePure visiting target
                        | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                            effectFunctionSafe requirePure visiting target
                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> not requirePure
                        | MirRegisterCleanup(_, MirCallableCleanup _) -> not requirePure
                        | _ -> true

                    let argumentsSafe values = List.forall valueSafe values

                    let terminatorSafe =
                        function
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirTryResult(value, _, _, _, _))
                        | Some(MirBranch(value, _, _)) -> valueSafe value
                        | Some(MirInvoke(target, values, _, _))
                        | Some(MirInvokeNoPanic(target, values, _))
                        | Some(MirInvokePanic(target, values, _, _))
                        | Some(MirInvokeFailurePanic(target, values, _, _, _)) ->
                            argumentsSafe values && effectFunctionSafe requirePure visiting target
                        | Some(MirInterfaceInvoke(_, _, slot, values, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, slot, values, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, slot, values, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, slot, values, _, _, _, _)) ->
                            argumentsSafe values
                            && (MirFacts.interfaceSlotMethod input.InterfaceSlots slot
                                |> Option.exists (fun method' -> method'.NoAlloc && (not requirePure || method'.Pure)))
                        | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                            valueSafe callable && argumentsSafe values && callableSafe callable.Type
                        | Some(MirBoxCreate _)
                        | Some(MirSystemBoxAllocate _)
                        | Some(MirListReserve _)
                        | Some(MirSystemListReserve _)
                        | Some(MirSmallListAdd _)
                        | Some(MirSmallListSet _) -> false
                        | _ -> true

                    function'.Blocks
                    |> List.forall (fun block ->
                        List.forall instructionSafe block.Instructions
                        && terminatorSafe block.Terminator)

        and effectFunctionSafe requirePure visiting functionId =
            let key = requirePure, functionId

            match effectFunctionSafeCache.TryGetValue key with
            | true, result -> result
            | _ -> effectFunctionSafeCore requirePure visiting functionId

        let functionNonBlockingCache =
            System.Collections.Generic.Dictionary<FunctionId, bool>()

        let rec functionNonBlockingCore visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match Map.tryFind functionId functionsById with
                | None -> Map.tryFind functionId importedFunctionsById |> Option.exists _.NonBlocking
                | Some function' ->
                    let visiting = Set.add functionId visiting

                    let rec valueSafe (value: MirValue) =
                        let many values = values |> List.forall valueSafe

                        match value.Kind with
                        | MirCall(target, arguments) -> many arguments && functionNonBlocking visiting target
                        | MirAtomicOperation _ -> false
                        | MirFloatOperation(_, arguments)
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall(_, _, slot, arguments, _) ->
                            many arguments
                            && (MirFacts.interfaceSlotMethod input.InterfaceSlots slot
                                |> Option.exists _.NonBlocking)
                        | MirCallableCall(callable, arguments) ->
                            many (callable :: arguments)
                            && (Map.tryFind callable.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirCallable contract -> contract.NonBlocking
                                    | _ -> false))
                        | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease),
                                   _) -> false
                        | MirUnary(MirRetainedCallbackFinish _, _) -> false
                        | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirUnary(_, nested)
                        | MirAwait nested
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _)
                        | MirFixedArrayRepeat(nested, _) -> valueSafe nested
                        | MirBinary(left, _, right) -> valueSafe left && valueSafe right
                        | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                        | MirFixedArrayValue values
                        | MirSumCase(_, _, values) -> many values
                        | _ -> true

                    let instructionSafe =
                        function
                        | MirSnapshotLocal(_, value)
                        | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> valueSafe value
                        | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> functionNonBlocking visiting target
                        | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> functionNonBlocking visiting target
                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> false
                        | MirRegisterCleanup(_, MirCallableCleanup _) -> false
                        | _ -> true

                    let interfaceSafe slot =
                        MirFacts.interfaceSlotMethod input.InterfaceSlots slot
                        |> Option.exists _.NonBlocking

                    let terminatorSafe =
                        function
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirTryResult(value, _, _, _, _))
                        | Some(MirBranch(value, _, _)) -> valueSafe value
                        | Some(MirInvoke(target, arguments, _, _))
                        | Some(MirInvokeNoPanic(target, arguments, _))
                        | Some(MirInvokePanic(target, arguments, _, _))
                        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                            List.forall valueSafe arguments && functionNonBlocking visiting target
                        | Some(MirInterfaceInvoke(_, _, slot, arguments, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, slot, arguments, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, slot, arguments, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, slot, arguments, _, _, _, _)) ->
                            List.forall valueSafe arguments && interfaceSafe slot
                        | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                            valueSafe callable
                            && List.forall valueSafe arguments
                            && (Map.tryFind callable.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirCallable contract -> contract.NonBlocking
                                    | _ -> false))
                        | Some(MirBoxCreate(_, _, arguments, _, _, _))
                        | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> List.forall valueSafe arguments
                        | Some(MirListReserve(receiver, additional, _, _))
                        | Some(MirSystemListReserve(receiver, additional, _, _))
                        | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                            valueSafe receiver && valueSafe additional
                        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                            valueSafe receiver && valueSafe index && valueSafe value
                        | Some(MirCheckedBinary(left, _, right, _, _, _)) -> valueSafe left && valueSafe right
                        | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                            [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                            |> List.forall valueSafe
                        | Some(MirCheckedRefCount(_, value, _, _, _)) -> valueSafe value
                        | Some(MirGoto _)
                        | Some MirPanic
                        | Some MirTrap
                        | Some MirUnreachable
                        | None -> true

                    function'.Blocks
                    |> List.forall (fun block ->
                        List.forall instructionSafe block.Instructions
                        && terminatorSafe block.Terminator)

        and functionNonBlocking visiting functionId =
            match functionNonBlockingCache.TryGetValue functionId with
            | true, result -> result
            | _ -> functionNonBlockingCore visiting functionId

        let solveBooleanSummary
            (cache: System.Collections.Generic.Dictionary<'Key, bool>)
            (key: FunctionId -> 'Key)
            (evaluate: FunctionId -> bool)
            =
            let pending = System.Collections.Generic.Queue<FunctionId>()
            let queued = System.Collections.Generic.HashSet<FunctionId>()

            for functionId in summaryFunctionIds do
                cache[key functionId] <- true
                pending.Enqueue functionId
                queued.Add functionId |> ignore

            while pending.Count > 0 do
                let functionId = pending.Dequeue()
                queued.Remove functionId |> ignore
                let cacheKey = key functionId
                let result = evaluate functionId

                if cache[cacheKey] <> result then
                    cache[cacheKey] <- result

                    for dependent in summaryDependents[functionId] do
                        if queued.Add dependent then
                            pending.Enqueue dependent

        solveBooleanSummary cleanupFunctionSafeCache id (cleanupFunctionSafeCore Set.empty)
        solveBooleanSummary functionNonBlockingCache id (functionNonBlockingCore Set.empty)

        for requireNoPanic, requireNoTrap in [ true, false; false, true; true, true ] do
            solveBooleanSummary
                functionExitSafeCache
                (fun functionId -> requireNoPanic, requireNoTrap, functionId)
                (functionExitSafeCore requireNoPanic requireNoTrap Set.empty)

        for requirePure in [ true; false ] do
            solveBooleanSummary
                effectFunctionSafeCache
                (fun functionId -> requirePure, functionId)
                (effectFunctionSafeCore requirePure Set.empty)

        let functionRoles =
            (effectiveFunctions
             |> List.map (fun function' -> function'.FunctionId, (function'.Parameters |> List.map _.Role)))
            @ (body.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.ParameterRoles))
            |> Map.ofList

        let functionDispositions =
            (effectiveFunctions
             |> List.map (fun function' -> function'.FunctionId, function'.TakeFailureDispositions))
            @ (body.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.TakeFailureDispositions))
            |> Map.ofList

        let panicFunctions, panicInterfaceMethods =
            panicSummary
                fixedArrays
                effectiveFunctions
                body.ImportedFunctions
                body.FunctionApplications
                body.Conformances

        let nonPanicSignatures =
            signatures
            |> Map.filter (fun functionId _ -> not (panicFunctions.Contains functionId))

        let freeze (values: Dictionary<'Key, bool>) =
            values |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

        // The one cleanup-action predicate (BA4, the binder's cleanupActionSafe): a cleanup
        // action is infallible (the cleanup walk), noalloc (the effect walk) and no_panic and
        // no_trap (the exit walk).
        let cleanupActionSafe =
            cleanupFunctionSafeCache
            |> Seq.map (fun pair ->
                let functionId = pair.Key

                let lookup (values: Dictionary<'Key, bool>) key =
                    match values.TryGetValue key with
                    | true, value -> value
                    | _ -> false

                functionId,
                pair.Value
                && lookup effectFunctionSafeCache (false, functionId)
                && lookup functionExitSafeCache (true, true, functionId))
            |> Map.ofSeq

        { CleanupSafe = cleanupActionSafe
          // A SmallList.Drain consumer is no_panic and no_trap: the exit walk's answer, as in
          // the binder's FunctionSummaries.drainSafe.
          DrainSafe =
            functionExitSafeCache
            |> Seq.choose (fun pair ->
                match pair.Key with
                | true, true, functionId -> Some(functionId, pair.Value)
                | _ -> None)
            |> Map.ofSeq
          ExitSafe = freeze functionExitSafeCache
          EffectSafe = freeze effectFunctionSafeCache
          NonBlocking = freeze functionNonBlockingCache
          InvalidTakeDispositions = invalidTakeDispositions
          // MIR re-derives each published Take retention summary from the body and checks the binder's
          // covers it (C6 B2, CO-R64), once, at SemanticGeneric.
          InvalidTakeRetentions =
            if expectedPhase <> SemanticGeneric then
                None
            else
                let inputs: MirTakeRetention.Inputs =
                    { Copy = dispositionCopy
                      WriteAuthority = writeAuthority
                      Summary = takeRetention
                      FailureHolds =
                        fun target ->
                            let semanticTarget = dispositionFunction target

                            match Map.tryFind semanticTarget functionsById with
                            | Some function' -> function'.FailureType |> Option.exists (dispositionCopy >> not)
                            | None ->
                                match Map.tryFind semanticTarget importedFunctionsById with
                                | Some imported -> imported.FailureType |> Option.exists (dispositionCopy >> not)
                                | None -> true }

                effectiveFunctions |> List.tryPick (MirTakeRetention.invalid inputs)
          FunctionRelations = functionRelations
          FunctionAccessSummaries = functionAccessSummaries
          FunctionRoles = functionRoles
          FunctionDispositions = functionDispositions
          PanicFunctions = panicFunctions
          PanicInterfaceMethods = panicInterfaceMethods
          NonPanicSignatures = nonPanicSignatures }

    let callableTargetSafe
        (input: MirTypeFacts)
        (facts: MirCallFacts)
        (contract: CallableContract)
        (target: FunctionId)
        =
        let functionsById = input.Functions
        let importedFunctionsById = input.Imports
        let expectedPhase = input.ExpectedPhase
        let effectFunctionSafe = effectFunctionSafe input facts
        let functionNonBlocking = functionNonBlocking input facts
        let functionExitSafe = functionExitSafe input facts
        let functionEffectFacts = functionEffectFacts input

        let execution =
            Map.tryFind target functionsById
            |> Option.map (fun function' ->
                if expectedPhase = SemanticGeneric then
                    function'.PublishedExecution
                else
                    function'.Execution)
            |> Option.orElseWith (fun () -> Map.tryFind target importedFunctionsById |> Option.map _.Execution)

        let unsafeCallerObligation =
            Map.tryFind target functionsById
            |> Option.map _.UnsafeCallerObligation
            |> Option.orElseWith (fun () ->
                Map.tryFind target importedFunctionsById |> Option.map _.UnsafeCallerObligation)

        let targetBoundaryFacts =
            match Map.tryFind target facts.FunctionRelations, Map.tryFind target facts.FunctionAccessSummaries with
            | Some actualRelations, Some actualAccess ->
                let hiddenCaptureCount =
                    Map.tryFind target functionsById
                    |> Option.map (fun function' -> function'.Parameters.Length - contract.ParameterTypes.Length)
                    |> Option.defaultValue 0

                if hiddenCaptureCount < 0 then
                    None
                else
                    RelationDescriptor.closureParametersAsEnvironment hiddenCaptureCount actualRelations
                    |> Result.toOption
                    |> Option.map (fun relations ->
                        relations, AccessSummary.closureParametersAsEnvironment hiddenCaptureCount actualAccess)
            | _ -> None

        unsafeCallerObligation = Some contract.UnsafeCallerObligation
        && (execution
            |> Option.exists (fun actual -> contract.Execution = Selectable || contract.Execution = actual))
        && (not contract.NoAlloc || effectFunctionSafe false Set.empty target)
        && (not contract.NonBlocking || functionNonBlocking Set.empty target)
        && EffectFacts.within
            { Domains = contract.Effects
              Blocking = contract.Blocking }
            (functionEffectFacts target)
        && (not contract.NoPanic || functionExitSafe true false Set.empty target)
        && (not contract.NoTrap || functionExitSafe false true Set.empty target)
        && (targetBoundaryFacts
            |> Option.exists (fun (actualRelations, _) ->
                CallableContract.admits
                    (MirParameterPassing.borrowClassifier
                        input.Builtins.StringView
                        (fun _ -> false)
                        input.Definitions
                        input.FixedArrays)
                    contract
                    actualRelations))
        && (targetBoundaryFacts
            |> Option.exists (fun (_, actualAccess) ->
                AccessSummary.accesses contract.AccessSummary |> List.isEmpty
                || AccessSummary.refines contract.AccessSummary actualAccess))
