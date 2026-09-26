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

        let dispositionCopy _ typeId =
            MirFacts.summaryDispositionCopy builtins typeDefinitions fixedArrays typeId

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
                    body.Conformances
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
            | _ -> None

        let dispositionFunction functionId =
            Map.tryFind functionId functionEffectApplicationsById
            |> Option.map _.TemplateFunctionId
            |> Option.defaultValue functionId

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

            let captureInvocations target (values: MirValue list) =
                let mutable dispositions = Set.empty

                for value in values do
                    match value.Kind with
                    | MirPass(index, Take, _, _, { Kind = MirClosedThunk(thunk, captures, _, _, _) }) ->
                        for _, capture in captures do
                            match dispositionTakenLocal capture with
                            | Some(captureIndex, local) when local = parameterLocal ->
                                match directTakeDisposition target with
                                | Some disposition -> dispositions <- Set.add disposition dispositions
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
                    let dispositions, dependencies = many values
                    let nested = Set.union dispositions (captureInvocations target values), dependencies

                    values
                    |> List.choose dispositionTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match directTakeDisposition target with
                            | Some disposition -> Set.add disposition dispositions, dependencies
                            | None -> dispositions, Set.add (target, index) dependencies)
                        nested

                match value.Kind with
                | MirTransfer(true, _, { Kind = MirLoadLocal local }) when local = parameterLocal ->
                    if inFailurePayload then
                        Set.singleton Returned, Set.empty
                    else
                        Set.empty, Set.empty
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
                    |> List.filter (snd >> (=) parameterLocal)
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

            let instruction failurePayloadLocal =
                function
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) ->
                    match value.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal source }) when source = parameterLocal ->
                        match Map.tryFind local cleanupDispositionsByLocal with
                        | Some disposition -> Set.singleton disposition, Set.empty
                        | None -> analyzeValue (failurePayloadLocal = Some local) value
                    | MirUnary(MirOwnedArrayFromList,
                               { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal source }) }) when
                        source = parameterLocal
                        ->
                        Set.singleton (Transferred value.Type), Set.empty
                    | _ -> analyzeValue (failurePayloadLocal = Some local) value
                | MirStoreField(_, _, value) -> analyzeValue false value
                | MirEvaluate value -> analyzeValue false value
                | MirRegisterCleanup(_, MirDeferredThunk(target, captures)) when
                    captures
                    |> List.exists (fun (local, mode, _, _) -> local = parameterLocal && mode = Take)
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
                        :: (values |> List.map (analyzeValue false))

                    values
                    |> List.choose dispositionTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match directTakeDisposition target with
                            | Some disposition -> Set.add disposition dispositions, dependencies
                            | None -> dispositions, Set.add (target, index) dependencies)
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
                            values
                            |> List.map (analyzeValue false)
                            |> List.fold
                                (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                    Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                                (captureInvocations target values, Set.empty)

                        values
                        |> List.choose dispositionTakenLocal
                        |> List.filter (snd >> (=) parameterLocal)
                        |> List.fold
                            (fun (dispositions, dependencies) (index, _) ->
                                match directTakeDisposition target with
                                | Some disposition -> Set.add disposition dispositions, dependencies
                                | None -> dispositions, Set.add (target, index) dependencies)
                            nested)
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
                    | Some(_, local) when local = parameterLocal ->
                        Set.add (Invoked parameter.Type) dispositions, dependencies
                    | _ -> dispositions, dependencies
                | Some(MirBoxCreate(_, _, values, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) ->
                    values
                    |> List.choose dispositionTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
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
                | Some(MirBranch(value, _, _)) -> analyzeValue false value
                | _ -> Set.empty, Set.empty

            function'.Blocks
            |> List.collect (fun block ->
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
                                | MirStoreLocal(local, { Kind = MirTransfer(true, _, { Kind = MirLoadLocal source }) }) ->
                                    local = resultLocal && source = parameterLocal
                                | _ -> false))
                        ->
                        Set.singleton Returned, Set.empty
                    | _ -> Set.empty, Set.empty

                (block.Instructions |> List.map (instruction failurePayloadLocal))
                @ [ terminator block.Terminator; tryDisposition ])
            |> List.fold
                (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                    Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                (Set.empty, Set.empty)

        let takeDispositionAnalyses =
            effectiveFunctions
            |> List.collect (fun function' ->
                function'.Parameters
                |> List.mapi (fun index parameter -> index, parameter)
                |> List.filter (fun (_, parameter) ->
                    function'.FailureType.IsSome
                    && not (invalidDispositionFailureType function')
                    && parameter.Mode = Take
                    && not (dispositionCopy Set.empty parameter.Type))
                |> List.map (fun (index, parameter) ->
                    (function'.FunctionId, index), analyzeTakeDisposition function' parameter))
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
                        if import.FailureType.IsSome then
                            List.zip import.ParameterModes import.ParameterTypes
                            |> List.indexed
                            |> List.choose (fun (index, (mode, typeId)) ->
                                if mode = Take && not (dispositionCopy Set.empty typeId) then
                                    Some index
                                else
                                    None)
                        else
                            []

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
                                        | Committed target -> directTakeDisposition target <> Some(Committed target)
                                        | Invoked typeId ->
                                            match Map.tryFind typeId typeDefinitions with
                                            | Some { Kind = MirCallable contract } ->
                                                typeId <> import.ParameterTypes[index] || contract.Invocation <> Take
                                            | _ -> true))))

                    invalid)

            invalidImported
            || (effectiveFunctions
                |> List.exists (fun function' ->
                    let expected =
                        function'.Parameters
                        |> List.mapi (fun index parameter -> index, parameter)
                        |> List.choose (fun (index, parameter) ->
                            if
                                function'.FailureType.IsSome
                                && not (invalidDispositionFailureType function')
                                && parameter.Mode = Take
                                && not (dispositionCopy Set.empty parameter.Type)
                            then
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

                                Some(index, values |> Set.toList)
                            else
                                None)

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
                                            | Invoked typeId ->
                                                match Map.tryFind typeId typeDefinitions with
                                                | Some { Kind = MirCallable contract } ->
                                                    typeId <> function'.Parameters[index].Type
                                                    || contract.Invocation <> Take
                                                | _ -> true))))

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
                | MirStoreLocal(_, value)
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
                    |> Option.exists (fun imported ->
                        imported.FailureType.IsNone
                        && imported.NoAlloc
                        && not imported.MayPanic
                        && not imported.MayTrap)
                | Some function' when function'.FailureType.IsSome -> false
                | Some function' ->
                    let visiting = Set.add functionId visiting

                    let rec valueSafe (value: MirValue) =
                        let many values = values |> List.forall valueSafe

                        match value.Kind with
                        | MirCall(target, arguments) -> many arguments && cleanupFunctionSafe visiting target
                        | MirAtomicOperation(_, _, arguments) -> many arguments
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall _ -> false
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _) -> valueSafe nested
                        | MirUnary(MirNegate, _) -> false
                        | MirUnary(_, nested) -> valueSafe nested
                        | MirBinary(left, operation, right) ->
                            valueSafe left
                            && valueSafe right
                            && (match operation with
                                | MirAdd
                                | MirSubtract
                                | MirMultiply
                                | MirDivide
                                | MirRemainder
                                | MirShiftLeft
                                | MirShiftRight
                                | MirListAddReserved
                                | MirRangeIterStepBy
                                | MirSpanPrefix
                                | MirSpanSuffix
                                | MirSpanSlice
                                | MirMutableSpanSlice -> false
                                | _ -> true)
                        | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                        | MirFixedArrayValue values -> many values
                        | MirFixedArrayRepeat(value, _) -> valueSafe value
                        | MirSumCase(_, _, values) -> many values
                        | _ -> true

                    let instructionSafe =
                        function
                        | MirSnapshotLocal(_, value)
                        | MirStoreLocal(_, value)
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

        let drainFunctionSafeCache =
            System.Collections.Generic.Dictionary<FunctionId, bool>()

        let rec drainFunctionSafeCore visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match Map.tryFind functionId functionsById with
                | None ->
                    Map.tryFind functionId importedFunctionsById
                    |> Option.exists (fun imported -> not imported.MayPanic && not imported.MayTrap)
                | Some function' ->
                    let visiting = Set.add functionId visiting

                    let rec valueSafe (value: MirValue) =
                        let many values = values |> List.forall valueSafe

                        match value.Kind with
                        | MirCall(target, arguments) -> many arguments && drainFunctionSafe visiting target
                        | MirAtomicOperation(_, _, arguments) -> many arguments
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall _ -> false
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _) -> valueSafe nested
                        | MirUnary(MirNegate, _) -> false
                        | MirUnary(_, nested) -> valueSafe nested
                        | MirBinary(left, operation, right) ->
                            valueSafe left
                            && valueSafe right
                            && operation <> MirAdd
                            && operation <> MirSubtract
                            && operation <> MirMultiply
                            && operation <> MirDivide
                            && operation <> MirRemainder
                            && operation <> MirShiftLeft
                            && operation <> MirShiftRight
                            && operation <> MirListAddReserved
                            && operation <> MirRangeIterStepBy
                            && operation <> MirSpanSlice
                            && operation <> MirMutableSpanSlice
                        | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                        | MirFixedArrayValue values -> many values
                        | MirFixedArrayRepeat(value, _) -> valueSafe value
                        | MirSumCase(_, _, values) -> many values
                        | _ -> true

                    let instructionSafe =
                        function
                        | MirSnapshotLocal(_, value)
                        | MirStoreLocal(_, value)
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> valueSafe value
                        | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> cleanupFunctionSafe visiting target
                        | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> cleanupFunctionSafe visiting target
                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> true
                        | MirRegisterCleanup(_, MirCallableCleanup _) -> true
                        | _ -> true

                    let terminatorSafe =
                        function
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirTryResult(value, _, _, _, _))
                        | Some(MirBranch(value, _, _)) -> valueSafe value
                        | Some(MirInvoke(target, arguments, _, _))
                        | Some(MirInvokeNoPanic(target, arguments, _)) ->
                            List.forall valueSafe arguments && drainFunctionSafe visiting target
                        | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                        | Some(MirBoxCreate(_, _, arguments, _, _, _))
                        | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) -> List.forall valueSafe arguments
                        | Some(MirListReserve(receiver, additional, _, _))
                        | Some(MirSystemListReserve(receiver, additional, _, _))
                        | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                            valueSafe receiver && valueSafe additional
                        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                            valueSafe receiver && valueSafe index && valueSafe value
                        | Some(MirGoto _)
                        | Some MirUnreachable
                        | None -> true
                        | _ -> false

                    function'.Blocks
                    |> List.forall (fun block ->
                        List.forall instructionSafe block.Instructions
                        && terminatorSafe block.Terminator)

        and drainFunctionSafe visiting functionId =
            match drainFunctionSafeCache.TryGetValue functionId with
            | true, result -> result
            | _ -> drainFunctionSafeCore visiting functionId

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
                        MirFacts.interfaceSlotMethod body slot
                        |> Option.exists (fun method' ->
                            (not requireNoPanic || method'.NoPanic) && (not requireNoTrap || method'.NoTrap))

                    let rec valueSafe (value: MirValue) =
                        let many values = values |> List.forall valueSafe

                        match value.Kind with
                        | MirCall(target, arguments) ->
                            many arguments && functionExitSafe requireNoPanic requireNoTrap visiting target
                        | MirAtomicOperation(_, _, arguments) -> many arguments
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall(_, _, slot, arguments, _) -> many arguments && interfaceSafe slot
                        | MirCallableCall(callable, arguments) ->
                            many (callable :: arguments) && callableSafe callable.Type
                        | MirUnary(MirNegate, nested) -> valueSafe nested && not requireNoPanic
                        | MirUnary(_, nested)
                        | MirAwait nested
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _)
                        | MirFixedArrayRepeat(nested, _) -> valueSafe nested
                        | MirBinary(left, operation, right) ->
                            valueSafe left
                            && valueSafe right
                            && (not requireNoPanic
                                || (operation <> MirAdd
                                    && operation <> MirSubtract
                                    && operation <> MirMultiply
                                    && operation <> MirDivide
                                    && operation <> MirRemainder
                                    && operation <> MirShiftLeft
                                    && operation <> MirShiftRight
                                    && operation <> MirListAddReserved
                                    && operation <> MirRangeIterStepBy
                                    && operation <> MirSpanPrefix
                                    && operation <> MirSpanSuffix
                                    && operation <> MirSpanSlice
                                    && operation <> MirMutableSpanSlice))
                        | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
                        | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                        | MirFixedArrayValue values
                        | MirSumCase(_, _, values) -> many values
                        | _ -> true

                    let instructionSafe =
                        function
                        | MirSnapshotLocal(_, value)
                        | MirStoreLocal(_, value)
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
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall(_, _, slot, arguments, _) ->
                            many arguments
                            && (MirFacts.interfaceSlotMethod body slot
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
                        | MirStoreLocal(_, value)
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
                            && (MirFacts.interfaceSlotMethod body slot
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
                        | MirIntegerNamed(_, arguments) -> many arguments
                        | MirInterfaceCall(_, _, slot, arguments, _) ->
                            many arguments
                            && (MirFacts.interfaceSlotMethod body slot |> Option.exists _.NonBlocking)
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
                        | MirStoreLocal(_, value)
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> valueSafe value
                        | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> functionNonBlocking visiting target
                        | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> functionNonBlocking visiting target
                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> false
                        | MirRegisterCleanup(_, MirCallableCleanup _) -> false
                        | _ -> true

                    let interfaceSafe slot =
                        MirFacts.interfaceSlotMethod body slot |> Option.exists _.NonBlocking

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
        solveBooleanSummary drainFunctionSafeCache id (drainFunctionSafeCore Set.empty)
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

        let mutable panicFunctions =
            Set.union
                (effectiveFunctions
                 |> List.choose (fun function' ->
                     if
                         function'.Blocks
                         |> List.exists (fun block ->
                             (block.Instructions
                              |> List.exists (function
                                  | MirStoreLocal(_, { Kind = MirScratchAllocator _ }) -> true
                                  | _ -> false))
                             || (match block.Terminator with
                                 | Some MirPanic
                                 | Some(MirCheckedBinary _) -> true
                                 | Some(MirCheckedRefCount _) -> true
                                 | _ -> blockHasCheckedIndex block))
                     then
                         Some function'.FunctionId
                     else
                         None)
                 |> Set.ofList)
                (body.ImportedFunctions
                 |> List.choose (fun function' ->
                     if function'.MayPanic then
                         Some function'.FunctionId
                     else
                         None)
                 |> Set.ofList)

        let mutable panicChanged = true

        // Instantiated keeps a generic conformance member's template id as the
        // binding target; its specialized applications are the executable
        // witnesses. A specialized application of a generic interface method
        // slot is the same method and shares the slot's classification.
        let applicationsByTemplate =
            body.FunctionApplications
            |> List.groupBy _.TemplateFunctionId
            |> List.map (fun (template, applications) -> template, applications |> List.map _.FunctionId)
            |> Map.ofList

        let panicSlots functions =
            let slots =
                body.Conformances
                |> List.collect _.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    if
                        Set.contains target functions
                        || (Map.tryFind target applicationsByTemplate
                            |> Option.exists (List.exists (fun application -> Set.contains application functions)))
                    then
                        Some slot
                    else
                        None)
                |> Set.ofList

            slots
            |> Seq.collect (fun slot -> Map.tryFind slot applicationsByTemplate |> Option.defaultValue [])
            |> Set.ofSeq
            |> Set.union slots

        while panicChanged do
            let slots = panicSlots panicFunctions

            let next =
                effectiveFunctions
                |> List.fold
                    (fun state function' ->
                        if
                            function'.Blocks
                            |> List.exists (fun block ->
                                match block.Terminator with
                                | Some(MirInvoke(target, _, _, _))
                                | Some(MirInvokePanic(target, _, _, _))
                                | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> panicFunctions.Contains target
                                | Some(MirInterfaceInvoke(_, _, slot, _, _, _, _))
                                | Some(MirInterfaceInvokeNoPanic(_, _, slot, _, _, _))
                                | Some(MirInterfaceInvokePanic(_, _, slot, _, _, _, _))
                                | Some(MirInterfaceInvokeFailurePanic(_, _, slot, _, _, _, _, _)) ->
                                    slots.Contains slot
                                | Some(MirBoxCreate(_, _, _, _, _, initialization))
                                | Some(MirSystemBoxAllocate(_, _, _, _, _, initialization)) ->
                                    initialization
                                    |> Option.exists (fun plan -> panicFunctions.Contains plan.Initializer)
                                | _ -> false)
                        then
                            Set.add function'.FunctionId state
                        else
                            state)
                    panicFunctions

            panicChanged <- next <> panicFunctions
            panicFunctions <- next

        let panicInterfaceMethods = panicSlots panicFunctions

        let nonPanicSignatures =
            signatures
            |> Map.filter (fun functionId _ -> not (panicFunctions.Contains functionId))

        let freeze (values: Dictionary<'Key, bool>) =
            values |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

        { CleanupSafe = freeze cleanupFunctionSafeCache
          DrainSafe = freeze drainFunctionSafeCache
          ExitSafe = freeze functionExitSafeCache
          EffectSafe = freeze effectFunctionSafeCache
          NonBlocking = freeze functionNonBlockingCache
          InvalidTakeDispositions = invalidTakeDispositions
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
                    (MirParameterPassing.borrowClassifier input.Builtins.StringView input.Definitions input.FixedArrays)
                    contract
                    actualRelations))
        && (targetBoundaryFacts
            |> Option.exists (fun (_, actualAccess) ->
                AccessSummary.accesses contract.AccessSummary |> List.isEmpty
                || AccessSummary.refines contract.AccessSummary actualAccess))
