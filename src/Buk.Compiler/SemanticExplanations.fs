// What this file is:
// SemanticExplanations is the presentation owner for semantic explanation reports.
// What it does:
// Renders supplied public contracts, selected bound operations and rejection witnesses as service facts.
// Why and how:
// Stable contract keys and snapshot-local locations identify observations; explicit unknown reasons
// keep missing private history distinct from proven semantics and verified repair candidates.
namespace Buk.Compiler

open System
open System.Text.Json
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics

module internal SemanticExplanations =
    let subjects =
        set [ "ownership"; "failure"; "storage"; "borrow"; "execution"; "api" ]

    let private execution =
        function
        | DirectContract -> "Direct"
        | SelectableContract -> "Selectable"
        | SuspendingContract -> "Suspending"

    let private disposition =
        function
        | ReturnedContract -> "Returned"
        | TransferredContract key -> "Transferred: " + StableKey.value key
        | DischargedContract key -> "Discharged: " + StableKey.value key
        | EnvironmentDischargedContract key -> "EnvironmentDischarged: " + StableKey.value key
        | CommittedContract key -> "Committed: " + StableKey.value key
        | InvokedContract key -> "Invoked: " + StableKey.value key
        | ReclaimedContract key -> "Reclaimed: " + StableKey.value key

    let targetStorageFootprint snapshot (unit: CodegenUnit) =
        let body = Pipeline.value unit.Mir

        let origins =
            body.FunctionOrigins
            |> List.map (fun value -> value.FunctionId, value.Origin)
            |> Map.ofList

        let layouts =
            unit.Layout.Types
            |> List.map (fun value -> value.TypeId, value.Size)
            |> Map.ofList

        let sizeOf typeId =
            Map.tryFind typeId layouts
            |> Option.orElseWith (fun () ->
                ValueLayout.tryBuiltin unit.Abi.Target unit.Builtins typeId
                |> Result.toOption
                |> Option.flatten
                |> Option.map fst)

        body.Functions
        |> List.map (fun (function': MirFunction) ->
            let locals =
                [ yield! function'.Parameters |> List.map (fun value -> value.LocalId, value.Type)
                  for block in function'.Blocks do
                      for instruction in block.Instructions do
                          match instruction with
                          | MirDeclareLocal(local, _, typeId) -> yield local, typeId
                          | _ -> () ]
                |> List.distinctBy fst

            let known, unknown = locals |> List.partition (snd >> sizeOf >> Option.isSome)

            let localBytes = known |> List.sumBy (snd >> sizeOf >> Option.defaultValue 0)

            let scratchBytes =
                function'.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | (MirInitializeLocal(_, { Kind = MirScratchAllocator(_, KnownExtent capacity) }) | MirStoreLocal(_,
                                                                                                                      { Kind = MirScratchAllocator(_,
                                                                                                                                                   KnownExtent capacity) })) ->
                        Some capacity
                    | _ -> None)
                |> List.sum

            let parameterBytes =
                function'.Parameters |> List.choose (_.Type >> sizeOf) |> List.sum

            let resultBytes = sizeOf function'.ResultType

            let identity = $"{snapshot}:target-storage:{FunctionId.value function'.FunctionId}"

            { SubjectIdentity = identity
              Name = $"target semantic storage for function#{FunctionId.value function'.FunctionId}"
              Truth =
                [ { Kind = "target-storage-footprint"
                    Subject = identity
                    Properties =
                      [ "target", unit.Abi.Target.Triple
                        "known-local-semantic-bytes", string localBytes
                        "lexical-scratch-usable-bytes", string scratchBytes
                        "abi-parameter-semantic-bytes", string parameterBytes
                        "abi-result-semantic-bytes", resultBytes |> Option.map string |> Option.defaultValue "unknown"
                        "unknown-local-types",
                        unknown
                        |> List.map (snd >> TypeId.value >> string)
                        |> String.concat ","
                        |> fun value -> if value = "" then "none" else value
                        "temporary-environments", "included when represented by a known local"
                        "loop-entry", "one reservation per lexical scratch local; reset and reused"
                        "recursive-call-depth", "unknown and excluded"
                        "foreign-frame-contribution", "unknown and excluded"
                        "machine-frame-bytes", "not claimed" ] } ]
              Cause = "The admitted target layout and codegen-ready MIR provide these semantic storage components."
              Witnesses =
                Map.tryFind function'.FunctionId origins
                |> Option.map (fun origin ->
                    [ { Role = "function"
                        File = None
                        Range = SemanticServices.semanticRange origin } ])
                |> Option.defaultValue []
              Consequence =
                "These values bound compiler-owned semantic storage in one activation; placement, optimizer padding, total call depth and final native frame size remain outside the claim."
              UnsupportedReason =
                Some
                    "Recursive depth, foreign implementation storage and final optimized machine-frame bytes are intentionally unknown." })

    // Callers supply verified contract facts. Presentation retains unavailable relation
    // summaries as unknown rather than inventing a private cause or source witness.
    let contracts
        subject
        snapshot
        fileIdentity
        hash
        (declarations: DeclarationContract list)
        (relations: RelationSummary list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        =
        let relationIndex =
            relations |> List.map (fun value -> value.Hash, value.Descriptor) |> Map.ofList

        let selected kind = subject = "api" || subject = kind
        let failureSets = Projection.failureSets declarations

        let explain (declaration: DeclarationContract) =
            let key = StableKey.value declaration.DeclarationKey

            let fact kind properties =
                { Kind = kind
                  Subject = key
                  Properties = properties }

            let truth =
                [ match declaration.Shape with
                  | FunctionDeclaration value ->
                      if subject = "api" then
                          yield
                              fact
                                  "signature"
                                  ([ "result", StableKey.value value.ResultType ]
                                   @ (value.Parameters
                                      |> List.mapi (fun index parameter ->
                                          $"parameter[{index}]",
                                          $"{parameter.Name}; {parameter.Role}; {parameter.Mode}; {StableKey.value parameter.TypeKey}")))

                      if selected "ownership" then
                          yield
                              fact
                                  "ownership"
                                  (value.Parameters
                                   |> List.mapi (fun index parameter ->
                                       $"parameter[{index}]", $"{parameter.Mode}; {StableKey.value parameter.TypeKey}"))

                      if selected "failure" then
                          yield
                              fact
                                  "failure"
                                  ([ yield
                                         "failure",
                                         value.FailureType |> Option.map StableKey.value |> Option.defaultValue "none"
                                     // A failure set also names its canonical members.
                                     match
                                         value.FailureType
                                         |> Option.bind (fun failure -> Map.tryFind failure failureSets)
                                     with
                                     | Some members ->
                                         yield
                                             "failure-members",
                                             members |> List.map StableKey.value |> String.concat " | "
                                     | None -> ()
                                     yield "controlled-panic", string value.MayPanic
                                     yield "fatal-trap", string value.MayTrap ]
                                   @ (value.TakeFailureDispositions
                                      |> List.map (fun (index, values) ->
                                          $"parameter[{index}]", values |> List.map disposition |> String.concat "; ")))

                      if selected "storage" then
                          yield
                              fact
                                  "storage"
                                  ([ "allocation-ceiling", if value.NoAlloc then "noalloc" else "may-allocate" ]
                                   @ (value.Parameters
                                      |> List.mapi (fun index parameter -> index, parameter)
                                      |> List.choose (fun (index, parameter) ->
                                          if parameter.Role = StorageDestination then
                                              Some($"parameter[{index}]", "StorageDestination")
                                          else
                                              None)))

                      if selected "execution" then
                          yield
                              fact
                                  "execution"
                                  [ "contract", execution value.Execution
                                    "actual", execution value.ActualExecution
                                    "blocking", string value.Effects.Blocking
                                    "effects", value.Effects.Domains |> List.map string |> String.concat ", " ]

                      if selected "borrow" then
                          yield
                              fact
                                  "access"
                                  (value.Accesses |> List.mapi (fun index access -> string index, string access))
                  | TypeDeclaration value when selected "ownership" ->
                      yield
                          fact
                              "ownership"
                              [ "move-only-root", string value.MoveOnlyRoot
                                "must-drop-root", string value.MustDropRoot
                                "no-suspend-root", string value.NoSuspendRoot
                                "no-send-root", string value.NoSendRoot ]
                  | _ -> ()
                  if selected "borrow" then
                      for relationHash in declaration.Relations do
                          match Map.tryFind relationHash relationIndex with
                          | Some descriptor ->
                              yield
                                  fact
                                      "borrow"
                                      (RelationDescriptor.relations descriptor
                                       |> List.mapi (fun index relation -> string index, string relation))
                          | None -> ()
                  if subject = "api" then
                      yield
                          fact
                              "api"
                              [ "declaration", key
                                "module", StableKey.value declaration.ModuleKey
                                "source-form", Projection.synthesizeDeclaration fixedArrays declarations declaration ] ]

            let missingRelation =
                declaration.Relations
                |> List.exists (fun key -> not (relationIndex.ContainsKey key))

            { SubjectIdentity = key
              Name = declaration.Name
              Truth = truth
              Cause = "verified public declaration contract"
              Witnesses = []
              Consequence = "Consumers must satisfy this normalized public contract."
              UnsupportedReason =
                if missingRelation && selected "borrow" then
                    Some "A referenced relation summary was not supplied."
                elif truth.IsEmpty then
                    Some "This declaration has no facts for the selected subject in the current explanation view."
                else
                    Some "The public contract does not retain the private operation that introduced an inferred fact." }

        let conformanceExplanations =
            if subject <> "api" && subject <> "borrow" then
                []
            else
                conformances
                |> List.sortBy _.ConformanceKey
                |> List.map (fun conformance ->
                    let key = StableKey.value conformance.ConformanceKey

                    let associated =
                        conformance.AssociatedItems
                        |> List.map (fun (name, value) ->
                            name,
                            match value with
                            | AssociatedTypeContract key -> StableKey.value key
                            | AssociatedConstructorContract(arity, key) -> $"arity {arity}: {StableKey.value key}"
                            | AssociatedConstContract value -> string value
                            | AssociatedRelationContract hash ->
                                Map.tryFind hash relationIndex
                                |> Option.map (
                                    RelationDescriptor.relations
                                    >> List.map RelationAtom.render
                                    >> String.concat "; "
                                )
                                |> Option.defaultValue ("unavailable relation: " + ContentHash.value hash))

                    { SubjectIdentity = key
                      Name =
                        "conformance "
                        + StableKey.value conformance.TargetTypeKey
                        + " to "
                        + StableKey.value conformance.InterfaceKey
                      Truth =
                        [ { Kind = "conformance"
                            Subject = key
                            Properties =
                              [ "target", StableKey.value conformance.TargetTypeKey
                                "interface", StableKey.value conformance.InterfaceKey ]
                              @ associated
                              @ (conformance.MemberBindings
                                 |> List.map (fun { Slot = slot; Target = implementation } ->
                                     StableKey.value slot, StableKey.value implementation)) } ]
                      Cause = "verified nominal conformance contract"
                      Witnesses = []
                      Consequence =
                        "Consumers use these selected members and associated facts without repeating implementation search."
                      UnsupportedReason =
                        Some "The public conformance does not retain private implementation source locations." })

        { SchemaVersion = 1
          Subject = subject
          SnapshotIdentity = snapshot
          FileIdentity = fileIdentity
          PublicContractHash = Some hash
          Explanations =
            (declarations |> List.sortBy _.DeclarationKey |> List.map explain)
            @ conformanceExplanations
          Diagnostics = []
          Repairs = []
          UnsupportedReason =
            Some
                "Private operation history is unavailable except for reported borrow and execution witnesses; repairs are limited to authenticated canonical candidates." }

    // Walk resolved bodies once in their stored order, charging each visited expression
    // and statement through the host callback. These observations are syntactic causes,
    // not a path-sensitive execution trace or permission to remove intentional pins.
    let sourceOperations checkWork subject snapshot (program: BoundModule) =
        let functions =
            program.Functions @ (program.FunctionTemplates |> List.map _.Function)

        let targets =
            [ yield!
                  functions
                  |> List.map (fun value -> value.FunctionId, (value.Name, value.Parameters |> List.map _.Role))
              yield!
                  program.ImportedFunctions
                  |> List.map (fun value -> value.FunctionId, (value.Name, value.ParameterRoles)) ]
            |> Map.ofList

        let targetName target =
            Map.tryFind target targets
            |> Option.map fst
            |> Option.defaultValue "selected callable"

        // A failure-set member is named by its declaration or its stable key, never by TypeId.
        let memberName typeId =
            BuiltinTypes.tryIdentity (SemanticContext.builtins program.Context) typeId
            |> Option.map BuiltinTypeIdentity.name
            |> Option.orElseWith (fun () ->
                program.Types
                |> List.tryFind (fun definition -> definition.TypeId = typeId)
                |> Option.map _.Name
                |> Option.filter (String.IsNullOrEmpty >> not))
            |> Option.orElseWith (fun () -> Map.tryFind typeId program.StableTypeKeys)
            |> Option.defaultValue "unnamed type"

        let results = ResizeArray<SemanticExplanationV1>()

        if subject = "api" then
            let builtins = SemanticContext.builtins program.Context

            let typeName typeId =
                BuiltinTypes.tryIdentity builtins typeId
                |> Option.map BuiltinTypeIdentity.name
                |> Option.orElseWith (fun () ->
                    program.Types
                    |> List.tryFind (fun definition -> definition.TypeId = typeId)
                    |> Option.map _.Name)
                |> Option.defaultValue $"snapshot type#{TypeId.value typeId}"

            for fact in program.ExpressionInferenceFacts do
                checkWork ()

                let identity =
                    $"{snapshot}:inference:{fact.Region.Start}:{fact.Region.Length}:{fact.SelectedName}"

                results.Add
                    { SubjectIdentity = identity
                      Name = $"selected expression {fact.SelectedName}"
                      Truth =
                        [ { Kind = "expression-inference"
                            Subject = identity
                            Properties = fact.Substitutions |> List.map (fun (name, typeId) -> name, typeName typeId) } ]
                      Cause =
                        "The selected declaration's structural equations combine argument, callback and expected-result evidence."
                      Witnesses =
                        fact.Evidence
                        |> List.map (fun (role, range) ->
                            { Role = role
                              File = None
                              Range = SemanticServices.semanticRange range })
                      Consequence =
                        "The solved contract is checked once in source evaluation order; explicit type and capture pins remain constraints."
                      UnsupportedReason =
                        Some
                            "Evidence locations belong to this source snapshot; public projection retains normalized identity rather than private inference history." }

        if subject = "ownership" || subject = "api" then
            // Repeated solver observations of the same closure/role/name share one report
            // entry; its supplied witness and normalized authority remain authoritative.
            let seen = Collections.Generic.HashSet<_>()

            for fact in program.ClosureAuthorityFacts do
                checkWork ()

                if seen.Add(fact.Closure, fact.Role, fact.Name) then
                    let role =
                        if fact.Role = ClosureCapture then
                            "capture"
                        else
                            "parameter"

                    let mode = if fact.Snapshot then "Copy" else string fact.Mode

                    let source, cause =
                        match fact.Source with
                        | BodyDemand when fact.Nested ->
                            "inferred", "The nested callback's normalized capture requires this authority."
                        | BodyDemand ->
                            "inferred", "The closure body requires this principal authority at the witnessed use."
                        | ExpectedContract ->
                            "contextual", "The expected callback contract supplies the omitted parameter authority."
                        | SourceAnnotation -> "explicit", "The source annotation pins this authority choice."

                    let identity =
                        $"{snapshot}:closure:{fact.Closure.Start}:{fact.Closure.Length}:{role}:{fact.Name}"

                    let properties =
                        [ "role", role
                          "name", fact.Name
                          "mode", mode
                          "normalized-mode", string fact.NormalizedMode
                          "source", source
                          "nested", string fact.Nested ]
                        @ (if fact.Role = ClosureCapture then
                               [ "source-retires", string fact.Retires
                                 "armed-cleanup-transfers", string fact.TransfersCleanup ]
                           else
                               [])

                    results.Add
                        { SubjectIdentity = identity
                          Name = $"closure {role} {fact.Name}"
                          Truth =
                            [ { Kind = "closure-authority"
                                Subject = identity
                                Properties = properties } ]
                          Cause = cause
                          Witnesses =
                            [ { Role = "closure"
                                File = None
                                Range = SemanticServices.semanticRange fact.Closure }
                              { Role =
                                  if fact.Source = ExpectedContract then
                                      "parameter"
                                  else
                                      "authority-use"
                                File = None
                                Range = SemanticServices.semanticRange fact.Witness } ]
                          Consequence =
                            if fact.Snapshot then
                                "The proven-Copy value is snapshotted at construction; its source binding remains available."
                            elif fact.Role = ClosureCapture && fact.Mode = Take then
                                "Construction transfers the capture with the recorded retirement and cleanup authority."
                            else
                                "The normalized authority remains subject to the existing ownership, backing and crossing checks."
                          UnsupportedReason =
                            Some
                                "This source fact does not authorize removing an intentional annotation or capture-set pin." }

        for function' in functions do
            let emit kind (operation: TextRange) suffix name properties witnesses cause consequence =
                let identity =
                    $"{snapshot}:{subject}:{function'.Origin.Start}:{operation.Start}:{operation.Length}:{kind}:{suffix}"

                results.Add
                    { SubjectIdentity = identity
                      Name = name
                      Truth =
                        [ { Kind = kind
                            Subject = identity
                            Properties = properties } ]
                      Cause = cause
                      Witnesses =
                        ("operation", operation) :: witnesses
                        |> List.map (fun (role, range) ->
                            { Role = role
                              File = None
                              Range = SemanticServices.semanticRange range })
                      Consequence = consequence
                      UnsupportedReason =
                        Some
                            "These are resolved source-operation facts, not a path-sensitive execution history; no repair is implied." }

            let failure origin mode =
                if subject = "failure" then
                    let action, conversion =
                        match mode with
                        | BoundCapture -> "captured", "none"
                        | BoundPropagate BoundFailureIdentity -> "propagated", "identity"
                        | BoundPropagate(BoundFailureFrom target) -> "propagated", targetName target
                        | BoundPropagate(BoundFailureSet(_, _, members)) ->
                            let describeMember (member', conversion) =
                                let conversion =
                                    conversion |> Option.map targetName |> Option.defaultValue "identity"

                                $"{memberName member'}:{conversion}"

                            "propagated", "members: " + (members |> List.map describeMember |> String.concat ", ")

                    emit
                        "failure-operation"
                        origin
                        ""
                        "typed failure continuation"
                        [ "continuation", action; "conversion", conversion ]
                        []
                        $"This operation's typed failure is {action} by its resolved continuation."
                        "The compiler-selected failure continuation applies if this operation fails."

            let call (expression: BoundExpression) name roles (arguments: BoundExpression list) =
                for argument in arguments do
                    match argument.Kind with
                    | BoundPass(index, mode, retires, cleanup, value) ->
                        if subject = "ownership" && mode = Take then
                            emit
                                "ownership-operation"
                                expression.Origin
                                (string index)
                                "Take call argument"
                                [ "callee", name
                                  "parameter", string index
                                  "mode", "Take"
                                  "source-retires", string retires
                                  "armed-cleanup-transfers", string cleanup.IsSome ]
                                [ "argument", argument.Origin ]
                                "The selected parameter takes this operand when evaluation reaches call entry."
                                "Earlier argument evaluation can exit before this transfer; the recorded retirement and cleanup transfer apply at call entry."

                        if subject = "storage" && List.tryItem index roles = Some StorageDestination then
                            let forwarded =
                                match value.Kind with
                                | BoundLocal local ->
                                    function'.Parameters
                                    |> List.tryFind (fun parameter ->
                                        parameter.LocalId = local && parameter.Role = StorageDestination)
                                | _ -> None

                            emit
                                "storage-operation"
                                expression.Origin
                                (string index)
                                "resolved storage destination"
                                [ "callee", name
                                  "parameter", string index
                                  "role", "StorageDestination"
                                  "source",
                                  if forwarded.IsSome then
                                      "enclosing StorageDestination"
                                  else
                                      "explicit allocator value" ]
                                ([ "argument", argument.Origin ]
                                 @ (forwarded
                                    |> Option.map (fun parameter -> [ "destination", parameter.Origin ])
                                    |> Option.defaultValue []))
                                "The resolved argument supplies this call's storage destination."
                                (if forwarded.IsSome then
                                     "Explicit and omitted forwarding normalize to this same destination; other allocator values are not implicit candidates."
                                 else
                                     "This explicitly supplied allocator selects the destination; it is not an implicit forwarding candidate.")
                    | _ -> ()

            let rec expression (value: BoundExpression) =
                checkWork ()

                match value.Kind with
                | BoundCall(target, _, continuation, arguments) ->
                    let name, roles =
                        Map.tryFind target targets |> Option.defaultValue ("selected callable", [])

                    call value name roles arguments
                    Option.iter (failure value.Origin) continuation
                | BoundCallableCall(_, _, continuation, _)
                | BoundInterfaceCall(_, _, _, _, continuation, _, _) -> Option.iter (failure value.Origin) continuation
                | BoundBoxCreate(_, continuation, arguments) ->
                    call value "storage construction" [ Ordinary; StorageDestination; Ordinary ] arguments
                    failure value.Origin continuation
                | BoundScratchAllocator(_, capacity) when subject = "storage" ->
                    let capacity =
                        match capacity with
                        | KnownExtent value -> string value
                        | DependentExtent parameter -> $"const#{TypeId.value parameter}"

                    emit
                        "scratch-storage"
                        value.Origin
                        ""
                        "bounded scratch destination"
                        [ "usable-capacity", capacity
                          "reservation", "compiler-owned inline storage"
                          "metadata", "separate from usable capacity"
                          "reclaim", "monotonic; does not replenish cursor"
                          "escape", "forbidden"
                          "suspension", "forbidden" ]
                        []
                        "The lexical scratch block resets one bounded compiler reservation on each entry."
                        "Alignment padding and allocation payloads consume the declared capacity; environmental stack exhaustion remains outside the semantic footprint guarantee."
                | BoundListReserve(_, _, continuation)
                | BoundListAdd(_, _, _, _, _, _, continuation)
                | BoundSmallListSet(_, _, _, _, _, _, continuation)
                | BoundMutableSpanGetDisjointMutChecked(_, _, _, _, _, continuation)
                | BoundFail(_, _, _, continuation)
                | BoundTryResult(_, _, _, _, _, _, _, continuation) -> failure value.Origin continuation
                | BoundPanic when subject = "api" || subject = "execution" ->
                    emit
                        "panic-operation"
                        value.Origin
                        ""
                        "controlled Panic operation"
                        [ "operation", "Panic" ]
                        []
                        "This source operation enters controlled Panic."
                        "The existing effect and cleanup owners determine its enclosing contract and cleanup continuation."
                | _ -> ()

                let children =
                    match value.Kind with
                    | BoundBlockValue(statements, tail) ->
                        List.iter statement statements
                        [ tail ]
                    | BoundCall(_, _, _, values)
                    | BoundInterfaceCall(_, _, _, _, _, values, _)
                    | BoundAtomicOperation(_, _, values)
                    | BoundFloatOperation(_, values)
                    | BoundIntegerNamed(_, values)
                    | BoundStructuredCallbackScope(_, values)
                    | BoundFixedArray values
                    | BoundSumCase(_, _, values) -> values
                    | BoundBoxCreate(_, _, values) ->
                        // The initializer is a callback descriptor, not an eager call.
                        values
                        |> List.collect (fun argument ->
                            match argument.Kind with
                            | BoundCall(_, _, _, captures) -> captures
                            | _ -> [ argument ])
                    | BoundCallableCall(callable, _, _, values) -> callable :: values
                    | BoundClosedThunk(_, captures, _, _) -> List.map snd captures
                    | BoundProduct(_, values) -> List.map snd values
                    | BoundMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) -> [ left; right ]
                    | BoundTransfer(_, _, value)
                    | BoundPass(_, _, _, _, value)
                    | BoundOpaquePack(_, value)
                    | BoundErasedPack(_, _, value)
                    | BoundUnary(_, value)
                    | BoundFixedArrayRepeat(value, _)
                    | BoundField(value, _)
                    | BoundIs(value, _, _, _, _)
                    | BoundFail(_, value, _, _)
                    | BoundAttempt(value, _, _, _, _)
                    | BoundTryResult(value, _, _, _, _, _, _, _)
                    | BoundAwait(_, value) -> [ value ]
                    | BoundBinary(left, _, right)
                    | BoundListReserve(left, right, _) -> [ left; right ]
                    | BoundListAdd(_, left, right, _, _, _, _) -> [ left; right ]
                    | BoundSmallListSet(first, second, third, _, _, _, _) -> [ first; second; third ]
                    | BoundCatch(value, _, handler, _) -> [ value; handler ]
                    | BoundMatch(value, _, arms, _) ->
                        value
                        :: (arms |> List.collect (fun arm -> Option.toList arm.Condition @ [ arm.Value ]))
                    | BoundAssociatedConstant _
                    | BoundConstantParameter _
                    | BoundFloatConstant _
                    | BoundInt32Constant _
                    | BoundInt64Constant _
                    | BoundUnsignedConstant _
                    | BoundStringConstant _
                    | BoundBooleanConstant _
                    | BoundUnitConstant
                    | BoundLocal _
                    | BoundFunctionAddress _
                    | BoundInterfaceMethodAddress _
                    | BoundScratchAllocator _
                    | BoundPanic
                    | BoundTrap -> []

                List.iter expression children

            and statement value =
                checkWork ()

                match value with
                | BoundLocalDeclaration(_, _, value, _)
                | BoundAssignment(_, value, _)
                | BoundExpressionStatement(value, _)
                | BoundReturn(_, value, _)
                | BoundUse(_, _, _, value, _) -> expression value
                | BoundFieldAssignment(place, value, _) ->
                    expression place
                    expression value
                | BoundIf(condition, yes, no, _) ->
                    expression condition
                    List.iter statement yes
                    List.iter statement no
                | BoundWhile(condition, body, _) ->
                    expression condition
                    List.iter statement body
                | BoundLoop(body, _)
                | BoundAwaitFor(body, _)
                | BoundBlock(body, _) -> List.iter statement body
                | BoundBreak _
                | BoundContinue _
                | BoundDefer _ -> ()

            List.iter statement function'.Body.Statements

        results |> Seq.distinct |> Seq.toList

    let renderJson (report: SemanticExplanationReportV1) =
        JsonSerializer.Serialize(
            report,
            JsonSerializerOptions(WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase)
        )

    let unsupported subject snapshot file reason : SemanticExplanationReportV1 =
        { SchemaVersion = 1
          Subject = subject
          SnapshotIdentity = snapshot
          FileIdentity = Some file
          PublicContractHash = None
          Explanations = []
          Diagnostics = []
          Repairs = []
          UnsupportedReason = Some reason }

    // `semantic` names each localized diagnostic's member file (SemanticServices.semanticDiagnosticIn).
    let rejected subject snapshot file (semantic: Diagnostic -> SemanticDiagnosticV1) (diagnostics: Diagnostic list) =
        let diagnostics = diagnostics |> Diagnostics.order |> List.map semantic

        { SchemaVersion = 1
          Subject = subject
          SnapshotIdentity = snapshot
          FileIdentity = Some file
          PublicContractHash = None
          Explanations =
            diagnostics
            |> List.map (fun diagnostic ->
                let identity =
                    snapshot
                    + ":"
                    + diagnostic.Id
                    + ":"
                    + (diagnostic.File |> Option.map (fun file -> file + ":") |> Option.defaultValue "")
                    + (diagnostic.Range
                       |> Option.map (fun range -> $"{range.Start}:{range.Length}")
                       |> Option.defaultValue "file")

                { SubjectIdentity = identity
                  Name = diagnostic.Id
                  Truth =
                    [ { Kind = "source-rejection"
                        Subject = identity
                        Properties =
                          [ "diagnostic", diagnostic.Id
                            "owner", diagnostic.Stage
                            "category", diagnostic.Category ] } ]
                  Cause = diagnostic.Message
                  Witnesses =
                    (diagnostic.Range
                     |> Option.map (fun range ->
                         { Role = "primary"
                           File = diagnostic.File
                           Range = range })
                     |> Option.toList)
                    @ (diagnostic.Related
                       |> List.map (fun related ->
                           { Role = "related"
                             File = diagnostic.File
                             Range =
                               { Start = related.Start
                                 Length = related.Length } }))
                  Consequence = "The source is rejected by the named compiler stage."
                  UnsupportedReason =
                    Some "The diagnostic owner did not supply a verified public contract or an equivalent repair." })
          Diagnostics = diagnostics
          Repairs = []
          UnsupportedReason =
            Some "Source rejection prevented a verified public contract; no repair equivalence was proven." }

    let renderHuman (report: SemanticExplanationReportV1) =
        [ yield $"{report.Subject}: snapshot {report.SnapshotIdentity}"
          yield! report.FileIdentity |> Option.map (fun file -> "file: " + file) |> Option.toList
          yield "locations: zero-based UTF-16 offsets, start:length"
          for explanation in report.Explanations do
              yield $"{explanation.Name} ({explanation.SubjectIdentity})"

              for fact in explanation.Truth do
                  for name, value in fact.Properties do
                      yield $"  {fact.Kind}.{name}: {value}"

              yield $"  cause: {explanation.Cause}"

              for witness in explanation.Witnesses do
                  let file =
                      witness.File |> Option.map (fun file -> file + ":") |> Option.defaultValue ""

                  yield $"  {witness.Role}: {file}{witness.Range.Start}:{witness.Range.Length}"

              yield $"  consequence: {explanation.Consequence}"

              yield!
                  explanation.UnsupportedReason
                  |> Option.map (fun reason -> $"  unknown: {reason}")
                  |> Option.toList
          for diagnostic in report.Diagnostics do
              yield $"{diagnostic.Id}: {diagnostic.Message}"

              let file =
                  diagnostic.File |> Option.map (fun file -> file + ":") |> Option.defaultValue ""

              yield!
                  diagnostic.Range
                  |> Option.map (fun range -> $"  primary: {file}{range.Start}:{range.Length}")
                  |> Option.toList

              for range in diagnostic.Related do
                  let label = if range.Label = "" then "" else ": " + range.Label
                  yield $"  related: {file}{range.Start}:{range.Length}{label}"

              for note in diagnostic.Notes do
                  yield "  note: " + note
          for repair in report.Repairs do
              for fix in repair.Fixes do
                  yield $"repair {fix.Id}: {fix.Message} at {fix.Range.Start}:{fix.Range.Length}"
                  yield "  replacement: " + JsonSerializer.Serialize(fix.Replacement)

                  yield
                      $"  preconditions: snapshot {repair.SnapshotIdentity}; file {repair.FileIdentity}; source {repair.SourceFingerprint}"

                  yield $"  expected public contract: unchanged {repair.ExpectedPublicContractHash}"
          yield!
              report.UnsupportedReason
              |> Option.map (fun reason -> $"unknown: {reason}")
              |> Option.toList ]
        |> String.concat Environment.NewLine
        |> fun text -> text + Environment.NewLine
