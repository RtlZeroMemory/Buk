namespace Buk.Semantics

open Buk.Base

type LockOrderClassification =
    | DefiniteRecursion
    | ProvenCycle
    | PotentialDynamicIdentityCycle
    | UnknownLockOrder

type LockOrderFinding =
    { Classification: LockOrderClassification
      FunctionId: FunctionId
      Before: string option
      After: string option
      Origin: TextRange }

type LockOrderAnalysis =
    { Findings: LockOrderFinding list
      EdgeCount: int
      Summaries: Map<FunctionId, LockOrderSummary> }

[<RequireQualifiedAccess>]
module Concurrency =
    let permitsChangedExclusiveReturn =
        function
        | MutexAcquire
        | RwLockWriteAcquire -> true
        | _ -> false

    type private LockRoot =
        | ParameterLock of int
        | LocalLock of LocalId

    type private LockPlace = { Root: LockRoot; Path: string list }

    type private Edge =
        { Before: LockPlace
          After: LockPlace
          Origin: TextRange }

    let private renderPlace =
        function
        | { Root = ParameterLock index
            Path = path } -> $"parameter[{index}]" + (path |> List.map ((+) ".") |> String.concat "")
        | { Root = LocalLock local; Path = path } ->
            $"local#{LocalId.value local}"
            + (path |> List.map ((+) ".") |> String.concat "")

    let private primitiveAcquires =
        function
        | MutexAcquire
        | MutexScopedAcquire
        | RwLockReadAcquire
        | RwLockWriteAcquire
        | RwLockScopedReadAcquire
        | RwLockScopedWriteAcquire -> true
        | RuntimeHostRun
        | RuntimeScopeSpawn
        | LockGuardRelease
        | NativeThreadSpawn
        | NativeThreadJoin
        | NativeThreadScope
        | NativeThreadScopeSpawn -> false

    let private scopedAcquire =
        function
        | MutexScopedAcquire
        | RwLockScopedReadAcquire
        | RwLockScopedWriteAcquire -> true
        | _ -> false

    let analyze (bound: BoundModule) =
        let fieldNames =
            [ yield! bound.Types; yield! bound.TypeTemplates |> List.map _.Definition ]
            |> List.collect (fun type' ->
                (type'.Fields |> List.map (fun field -> field.FieldId, field.Name))
                @ (type'.Cases
                   |> List.collect (fun case' -> case'.Fields |> List.map (fun field -> field.FieldId, field.Name))))
            |> Map.ofList

        let primitiveDefinitions =
            [ yield!
                  bound.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  bound.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  bound.Functions
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  bound.FunctionTemplates
                  |> List.choose (fun template ->
                      template.Function.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> template.Function.FunctionId, primitive)) ]
            |> Map.ofList

        let primitives =
            [ yield! primitiveDefinitions |> Map.toList
              yield!
                  bound.FunctionApplications
                  |> List.choose (fun application ->
                      Map.tryFind application.TemplateFunctionId primitiveDefinitions
                      |> Option.map (fun primitive -> application.FunctionId, primitive)) ]
            |> Map.ofList


        let summaryDefinitions =
            bound.ImportedFunctions @ bound.ImportedFunctionTemplates
            |> List.map (fun function' -> function'.FunctionId, function'.LockOrder)
            |> Map.ofList

        let importedSummaries =
            [ yield! summaryDefinitions |> Map.toList
              yield!
                  bound.FunctionApplications
                  |> List.choose (fun application ->
                      Map.tryFind application.TemplateFunctionId summaryDefinitions
                      |> Option.map (fun summary -> application.FunctionId, summary)) ]
            |> Map.ofList

        let functions =
            bound.Functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let mutable localSummaries: Map<FunctionId, LockOrderSummary> = Map.empty
        let edges = ResizeArray<FunctionId * Edge>()
        let acquisitions = ResizeArray<FunctionId * LockPlace>()
        let unknown = ResizeArray<LockOrderFinding>()

        let analyzeFunction (function': BoundFunction) =
            let parameters =
                function'.Parameters
                |> List.indexed
                |> List.map (fun (index, parameter) -> parameter.LocalId, index)
                |> Map.ofList

            let rec place (value: BoundExpression) =
                match value.Kind with
                | BoundPass(_, _, _, _, nested)
                | BoundTransfer(_, _, nested) -> place nested
                | BoundField(receiver, field) ->
                    place receiver
                    |> Option.bind (fun (value: LockPlace) ->
                        Map.tryFind field fieldNames
                        |> Option.map (fun name ->
                            { value with
                                Path = value.Path @ [ name ] }))
                | BoundLocal local ->
                    Some
                        { Root =
                            Map.tryFind local parameters
                            |> Option.map ParameterLock
                            |> Option.defaultValue (LocalLock local)
                          Path = [] }
                | _ -> None

            let addAcquire (held: LockPlace list) (acquired: LockPlace) origin =
                acquisitions.Add(function'.FunctionId, acquired)

                for owner in held do
                    edges.Add(
                        function'.FunctionId,
                        { Before = owner
                          After = acquired
                          Origin = origin }
                    )

            let callPrimitive (value: BoundExpression) =
                match value.Kind with
                | BoundCall(target, _, _, arguments) ->
                    Map.tryFind target primitives
                    |> Option.bind (fun primitive ->
                        arguments
                        |> List.tryHead
                        |> Option.bind place
                        |> Option.map (fun lock -> primitive, lock))
                | _ -> None

            let instantiate arguments (boundary: BoundaryPlace) =
                match boundary.Root with
                | ParameterRoot index ->
                    arguments
                    |> List.tryItem index
                    |> Option.bind place
                    |> Option.map (fun value ->
                        { value with
                            Path = value.Path @ boundary.Path })
                | ReceiverRoot ->
                    arguments
                    |> List.tryHead
                    |> Option.bind place
                    |> Option.map (fun value ->
                        { value with
                            Path = value.Path @ boundary.Path })
                | ResultRoot -> None

            let summary target =
                Map.tryFind target localSummaries
                |> Option.orElseWith (fun () -> Map.tryFind target importedSummaries)

            let applySummary target arguments held origin =
                match summary target with
                | Some value ->
                    for acquired in value.Acquisitions |> List.choose (instantiate arguments) do
                        addAcquire held acquired origin

                    for edge in value.Edges do
                        match instantiate arguments edge.Before, instantiate arguments edge.After with
                        | Some before, Some after ->
                            edges.Add(
                                function'.FunctionId,
                                { Before = before
                                  After = after
                                  Origin = origin }
                            )
                        | _ -> ()

                    if value.Unknown then
                        unknown.Add
                            { Classification = UnknownLockOrder
                              FunctionId = function'.FunctionId
                              Before = held |> List.tryHead |> Option.map renderPlace
                              After = None
                              Origin = origin }

                    true
                | None -> false

            let callableTarget (value: BoundExpression) =
                match value.Kind with
                | BoundFunctionAddress target -> Some(target, [])
                | BoundClosedThunk(target, captures, _, _) -> Some(target, captures |> List.map snd)
                | _ -> None

            let rec expression held (value: BoundExpression) =
                let nested values = values |> List.iter (expression held)

                match value.Kind with
                | BoundCall(target, _, _, arguments) ->
                    nested arguments

                    match Map.tryFind target primitives, arguments |> List.tryHead |> Option.bind place with
                    | Some primitive, Some acquired when primitiveAcquires primitive ->
                        addAcquire held acquired value.Origin

                        if scopedAcquire primitive then
                            arguments
                            |> List.tryItem 1
                            |> Option.bind callableTarget
                            |> Option.iter (fun (target, captures) ->
                                applySummary target captures (held @ [ acquired ]) value.Origin |> ignore)
                    | None, _ ->
                        if
                            not (applySummary target arguments held value.Origin)
                            && not held.IsEmpty
                            && not (functions.ContainsKey target)
                        then
                            unknown.Add
                                { Classification = UnknownLockOrder
                                  FunctionId = function'.FunctionId
                                  Before = held |> List.tryHead |> Option.map renderPlace
                                  After = None
                                  Origin = value.Origin }
                    | _ -> ()
                | BoundCallableCall(callable, _, _, arguments) ->
                    expression held callable
                    nested arguments

                    let resolved =
                        callableTarget callable
                        |> Option.exists (fun (target, captures) ->
                            applySummary target (captures @ arguments) held value.Origin)

                    if not resolved && not held.IsEmpty then
                        unknown.Add
                            { Classification = UnknownLockOrder
                              FunctionId = function'.FunctionId
                              Before = held |> List.tryHead |> Option.map renderPlace
                              After = None
                              Origin = value.Origin }
                | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> nested
                | BoundBoxCreate(_, _, values)
                | BoundAtomicOperation(_, values)
                | BoundSumCase(_, _, values) -> nested values
                | BoundProduct(_, fields) -> fields |> List.map snd |> nested
                | BoundInterfaceCall(_, _, _, _, _, values, _)
                | BoundFixedArray values -> nested values
                | BoundListReserve(left, right, _)
                | BoundBinary(left, _, right)
                | BoundCatch(left, _, right, _) -> nested [ left; right ]
                | BoundListAdd(_, first, second, _, _, _, _) -> nested [ first; second ]
                | BoundSmallListSet(first, second, third, _, _, _, _) -> nested [ first; second; third ]
                | BoundOpaquePack(_, nested')
                | BoundErasedPack(_, _, nested')
                | BoundUnary(_, nested')
                | BoundField(nested', _)
                | BoundIs(nested', _, _, _)
                | BoundFail(_, nested', _, _)
                | BoundAttempt(nested', _, _, _, _)
                | BoundTryResult(nested', _, _, _, _, _, _, _)
                | BoundAwait(_, nested')
                | BoundFixedArrayRepeat(nested', _) -> expression held nested'
                | BoundMatch(subject, _, arms, _) ->
                    expression held subject

                    arms
                    |> List.iter (fun arm ->
                        arm.Condition |> Option.iter (expression held)
                        expression held arm.Value)
                | _ -> ()

            let guards = System.Collections.Generic.Dictionary<LocalId, LockPlace>()

            let rec statements (inherited: LockPlace list) (values: BoundStatement list) =
                let mutable held = inherited
                let scopedGuards = ResizeArray<LocalId>()

                for statement in values do
                    match statement with
                    | BoundUse(_, local, _, value, _) ->
                        expression held value

                        match callPrimitive value with
                        | Some(primitive, acquired) when primitiveAcquires primitive && not (scopedAcquire primitive) ->
                            guards[local] <- acquired
                            scopedGuards.Add local
                            held <- held @ [ acquired ]
                        | _ -> ()
                    | BoundExpressionStatement(value, _) ->
                        match value.Kind with
                        | BoundCall(target, _, _, arguments) when Map.tryFind target primitives = Some LockGuardRelease ->
                            match arguments |> List.tryHead |> Option.bind place with
                            | Some { Root = LocalLock guard; Path = [] } when guards.ContainsKey guard ->
                                held <- held |> List.filter ((<>) guards[guard])
                            | _ -> ()
                        | _ -> expression held value
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundAssignment(_, value, _)
                    | BoundReturn(_, value, _) -> expression held value
                    | BoundFieldAssignment(target, value, _) ->
                        expression held target
                        expression held value
                    | BoundIf(condition, yes, no, _) ->
                        expression held condition
                        let yesHeld = statements held yes
                        let noHeld = statements held no
                        held <- yesHeld @ noHeld |> List.distinct
                    | BoundWhile(condition, body, _) ->
                        expression held condition
                        held <- held @ statements held body |> List.distinct
                    | BoundLoop(body, _)
                    | BoundAwaitFor(body, _)
                    | BoundBlock(body, _) -> held <- statements held body
                    | BoundDefer _
                    | BoundBreak _
                    | BoundContinue _ -> ()

                for guard in scopedGuards do
                    held <- held |> List.filter ((<>) guards[guard])
                    guards.Remove guard |> ignore

                held

            statements [] function'.Body.Statements |> ignore

        let boundaryPlace (function': BoundFunction) (place: LockPlace) : BoundaryPlace option =
            match place with
            | { Root = ParameterLock index
                Path = path } ->
                Some(
                    { Root =
                        if function'.HasReceiver && index = 0 then
                            ReceiverRoot
                        else
                            ParameterRoot(index - if function'.HasReceiver then 1 else 0)
                      Path = path }
                    : BoundaryPlace
                )
            | _ -> None

        let summarize () =
            bound.Functions
            |> List.map (fun function' ->
                let functionEdges =
                    edges
                    |> Seq.choose (fun (functionId, edge) ->
                        if functionId = function'.FunctionId then
                            match boundaryPlace function' edge.Before, boundaryPlace function' edge.After with
                            | Some before, Some after -> Some({ Before = before; After = after }: LockOrderEdge)
                            | _ -> None
                        else
                            None)
                    |> Seq.toList

                let functionAcquisitions =
                    acquisitions
                    |> Seq.choose (fun (functionId, acquired) ->
                        if functionId = function'.FunctionId then
                            boundaryPlace function' acquired
                        else
                            None)
                    |> Seq.toList

                let functionUnknown =
                    unknown |> Seq.exists (fun finding -> finding.FunctionId = function'.FunctionId)

                function'.FunctionId, LockOrderSummary.create functionAcquisitions functionEdges functionUnknown)
            |> Map.ofList

        let mutable converged = false
        let mutable iteration = 0

        while not converged && iteration <= bound.Functions.Length do
            edges.Clear()
            acquisitions.Clear()
            unknown.Clear()
            bound.Functions |> List.iter analyzeFunction
            let next = summarize ()
            converged <- next = localSummaries
            localSummaries <- next
            iteration <- iteration + 1

        let findings = ResizeArray<LockOrderFinding>()

        for functionId, edge in edges do
            if edge.Before = edge.After then
                findings.Add
                    { Classification = DefiniteRecursion
                      FunctionId = functionId
                      Before = Some(renderPlace edge.Before)
                      After = Some(renderPlace edge.After)
                      Origin = edge.Origin }

        for functionId, functionEdges in edges |> Seq.groupBy fst do
            let edgeValues =
                functionEdges
                |> Seq.map snd
                |> Seq.distinctBy (fun edge -> edge.Before, edge.After)
                |> Seq.toList

            let reaches start target =
                let pending = System.Collections.Generic.Stack<LockPlace>()
                let visited = System.Collections.Generic.HashSet<LockPlace>()
                pending.Push start
                let mutable found = false

                while pending.Count > 0 && not found do
                    let current = pending.Pop()

                    if current = target then
                        found <- true
                    elif visited.Add current then
                        edgeValues
                        |> List.filter (fun edge -> edge.Before = current)
                        |> List.iter (fun edge -> pending.Push edge.After)

                found

            for edge in edgeValues do
                if edge.Before <> edge.After && reaches edge.After edge.Before then
                    let dynamic =
                        match edge.Before.Root, edge.After.Root with
                        | LocalLock _, LocalLock _ -> false
                        | _ -> true

                    findings.Add
                        { Classification =
                            if dynamic then
                                PotentialDynamicIdentityCycle
                            else
                                ProvenCycle
                          FunctionId = functionId
                          Before = Some(renderPlace edge.Before)
                          After = Some(renderPlace edge.After)
                          Origin = edge.Origin }

        { Findings = (findings |> Seq.toList) @ (unknown |> Seq.toList) |> List.distinct
          EdgeCount = edges.Count
          Summaries = localSummaries }
