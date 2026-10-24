// What this file is:
// ConcurrencyBinding owns source primitive contracts and bound primitive completion.
// What it does:
// Constructs declaration-only process-argument and retained/structured callback
// expressions from admitted headers and allocated parameters; selects Thread
// outcomes, prepares retained capture/argument/storage admission, checks Send facts,
// supplies callback requirements and completes retained/runtime/structured spawn and join contracts.
// Why and how:
// Declaration admission owns authentication. The body driver allocates parameter
// and return identities around this finite constructor; local/Take operands retain
// their original order. This owner does not bind bodies or solve concurrency facts.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ConcurrencyBinding =
    open BindingModel

    let scopedCallback failureType : CallbackRequirements =
        { Owner = "Scope.Spawn"
          Parameters = []
          ResultType = None
          FailureType = failureType
          InferFailureType = false
          CloseEnvironment = true
          Repeatable = false
          AllowChangeCapture = true
          RequireNonBlocking = false
          RequiredEffects = None
          RequireSafe = false
          CallableContract = None }

    // Runtime work borrows the Scope error context for binding, but only a
    // real failure belongs to the thunk's contract. Ambient caller failure
    // is unrelated to the child's stored outcome.
    let runtimeCallback
        (applications: System.Collections.Generic.IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        scopeType
        =
        match applications.TryGetValue scopeType with
        | true, application when application.Arguments.Length = 1 ->
            { scopedCallback (Some application.Arguments.Head) with
                InferFailureType = true }
        | _ -> invalidOp "authenticated Runtime Scope lacks its error application"

    let retainedCallback failureType : CallbackRequirements =
        { scopedCallback failureType with
            Owner = "Thread.Spawn"
            InferFailureType = true }

    let primitiveExpression
        tree
        (builtins: BuiltinTypes)
        (header: FunctionHeader)
        (parameters: BoundParameter list)
        selectedDischarge
        =
        let local (parameter: BoundParameter) =
            { Kind = BoundLocal parameter.LocalId
              Type = parameter.Type
              Origin = parameter.Origin }

        let transfer (parameter: BoundParameter) =
            { Kind = BoundTransfer(true, None, local parameter)
              Type = parameter.Type
              Origin = parameter.Origin }

        match header.CompilerPrimitive, header.ConcurrencyPrimitive, parameters with
        | Some ProcessArgumentCount, None, [] ->
            Ok
                { Kind =
                    BoundUnary(
                        BoundProcessArgumentCount header.FunctionId,
                        { Kind = BoundUnitConstant
                          Type = builtins.Unit
                          Origin = header.Syntax.Range }
                    )
                  Type = header.ResultType
                  Origin = header.Syntax.Range }
        | Some ProcessArgument, None, [ index ] ->
            Ok
                { Kind = BoundUnary(BoundProcessArgument header.FunctionId, local index)
                  Type = header.ResultType
                  Origin = header.Syntax.Range }
        | None, Some RetainedCallbackStart, [ work; storage ] ->
            Ok
                { Kind = BoundBinary(local storage, BoundRetainedCallbackStart header.FunctionId, transfer work)
                  Type = header.ResultType
                  Origin = header.Syntax.Range }
        | None, Some RetainedCallbackFinish, [ handle ] ->
            Ok
                { Kind = BoundUnary(BoundRetainedCallbackFinish header.FunctionId, transfer handle)
                  Type = header.ResultType
                  Origin = header.Syntax.Range }
        | None, Some StructuredCallbackScope, [ capacity; body; _; storage ] ->
            selectedDischarge
            |> Option.map (fun discharge ->
                { Kind =
                    BoundStructuredCallbackScope(
                        header.FunctionId,
                        [ local capacity; transfer body; discharge; local storage ]
                    )
                  Type = header.ResultType
                  Origin = header.Syntax.Range })
            |> Option.map Ok
            |> Option.defaultWith (fun () ->
                Error(diagnostic "SEM306" tree header.Syntax.Range "structured scope requires selected Discharge"))
        | None, Some StructuredChildStart, [ scope; work ] ->
            Ok
                { Kind = BoundBinary(local scope, BoundStructuredChildStart header.FunctionId, transfer work)
                  Type = header.ResultType
                  Origin = header.Syntax.Range }
        | _ -> Error(diagnostic "SEM306" tree header.Syntax.Range "invalid declaration-only primitive")

    let retainedOutcome tree range (outcomes: TypeId list) =
        match List.distinct outcomes with
        | [ outcome ] -> Ok outcome
        | _ -> Error(diagnostic "SEM039" tree range "missing authenticated Thread outcome surface")

    let requireSend tree range description facts =
        if Set.contains SendRequired facts then
            Ok()
        else
            Error(diagnostic "SEM297" tree range $"{description} does not prove Send")

    let retainedArguments tree range arguments =
        match arguments with
        | [ work; LabeledExpression(label, storage, _) ] when label.Text = "in" -> Ok(work, storage)
        | _ ->
            Error(
                diagnostic "SEM018" tree range "Thread.Spawn requires work and one explicit 'in:' storage destination"
            )

    let retainedStorage tree range (storage: BoundExpression) isAllocator =
        if isAllocator then
            Ok storage
        else
            Error(diagnostic "SEM019" tree range "Thread.Spawn storage destination is not an Allocator")

    type RetainedCapture =
        | NotOwnedCapture
        | OwnedCapture of TypeId
        | CaptureNeedsCopy of TypeId

    // This preparation never asks for Copy or crossing facts. Retiring Take is
    // already owned; nonretiring Take needs Copy only when no cleanup is attached.
    let retainedCapture (capture: BoundExpression) =
        match capture.Kind with
        | BoundPass(_, Take, true, _, passed) -> OwnedCapture passed.Type
        | BoundPass(_, Take, false, None, passed) -> CaptureNeedsCopy passed.Type
        | _ -> NotOwnedCapture

    let retainedFinish range (target: FunctionHeader) receiver =
        { Kind = BoundUnary(BoundRetainedCallbackFinish target.FunctionId, receiver)
          Type = target.ResultType
          Origin = range }

    let runtimeSpawn tree range receiver work (target: FunctionHeader option) =
        match target with
        | Some target when target.ConcurrencyPrimitive = Some RuntimeScopeSpawn ->
            Ok
                { Kind = BoundBinary(receiver, BoundScopeSpawn target.FunctionId, work)
                  Type = target.ResultType
                  Origin = range }
        | Some _
        | None -> Error(diagnostic "SEM039" tree range "missing trusted Scope.Spawn surface")

    let retainedStart tree range storage (work: BoundExpression) (target: FunctionHeader) =
        match target.ParameterTypes with
        | callableType :: _ ->
            Ok
                { Kind =
                    BoundBinary(
                        storage,
                        BoundRetainedCallbackStart target.FunctionId,
                        { work with Type = callableType }
                    )
                  Type = target.ResultType
                  Origin = range }
        | _ -> Error(diagnostic "SEM306" tree range "Thread.Spawn lacks its callable parameter")

    // Check shape and receiver identity before demanding the expected work
    // definition; a malformed signature must not trigger that demand. The work
    // literal is bound against the expected contract's failure type (RR-25), never
    // the spawning function's own: a helper without `fails` still spawns
    // `ThreadScope[E]` work that fails E.
    let structuredCallback
        tree
        range
        receiverType
        (definitionOf: TypeId -> SemanticTypeDefinition option)
        (target: FunctionHeader)
        =
        let differs () =
            Error(diagnostic "SEM039" tree range "structured Scope.Spawn work contract differs")

        match target.ParameterTypes with
        | [ scopeType; expectedWork ] when scopeType = receiverType ->
            match definitionOf expectedWork with
            | Some { Kind = CallableType contract } when contract.ParameterTypes = [] ->
                Ok(scopedCallback contract.FailureType, expectedWork)
            | Some _
            | None -> differs ()
        | _ -> differs ()

    let structuredSpawn
        tree
        range
        receiver
        (work: BoundExpression)
        resultType
        failureType
        expectedWork
        (definition: SemanticTypeDefinition option)
        (target: FunctionHeader)
        =
        match definition with
        | Some { Kind = CallableType contract } when
            contract.ParameterTypes = []
            && contract.ResultType = resultType
            && contract.FailureType = failureType
            ->
            Ok
                { Kind =
                    BoundBinary(
                        receiver,
                        BoundStructuredChildStart target.FunctionId,
                        { work with Type = expectedWork }
                    )
                  Type = target.ResultType
                  Origin = range }
        | _ -> Error(diagnostic "SEM039" tree range "structured Scope.Spawn work contract differs")

    // Ordinary for binding has completed. Mark its protocol Next call at the
    // generated loop condition; descend through wrapping blocks, not loop bodies,
    // so nested iteration retains its own independently bound await behavior.
    let awaitFor range (fixes: LayerList<CanonicalFixCandidate>) statement =
        let markNext (expression: BoundExpression) =
            match expression.Kind with
            | BoundIs(next, pattern, patternLocalIds, bindings, negated) ->
                let target =
                    match next.Kind with
                    | BoundCall(target, _, _, _)
                    | BoundInterfaceCall(_, _, target, _, _, _, _) -> Some target
                    | _ -> None

                match target with
                | Some target ->
                    { expression with
                        Kind =
                            BoundIs(
                                { Kind = BoundAwait(AwaitForProtocol target, next)
                                  Type = next.Type
                                  Origin = next.Origin },
                                pattern,
                                patternLocalIds,
                                bindings,
                                negated
                            ) }
                | _ ->
                    // Builtin range/span iteration has a Direct primitive Next;
                    // no callable protocol site is introduced by its lowering.
                    Execution.redundantAwaitFix range |> Option.iter fixes.Add
                    expression
            | _ -> expression

        let rec markLoop (statement: BoundStatement) =
            match statement with
            | BoundWhile(condition, body, origin) -> BoundWhile(markNext condition, body, origin)
            | BoundBlock(statements, origin) -> BoundBlock(List.map markLoop statements, origin)
            | statement -> statement

        BoundAwaitFor([ markLoop statement ], range)

    // Complete an authenticated declaration-only primitive body. Parameters are
    // allocated in source order before admission; a return local is allocated
    // only after primitive admission succeeds. No ordinary body binding occurs.
    let bindPrimitiveBody
        (tree: SyntaxTree)
        (initialContext: SemanticContext)
        (header: FunctionHeader)
        selectedDischarge
        =
        let mutable context = initialContext

        let origins =
            (header.Syntax.Receiver
             |> Option.map (fun _ -> [ header.Syntax.Range ])
             |> Option.defaultValue [])
            @ (header.Syntax.Parameters |> List.map _.Range)

        let parameters =
            List.zip
                (List.zip
                    (List.zip3 header.ParameterNames header.ParameterRoles header.ParameterModes)
                    header.ParameterTypes)
                origins
            |> List.map (fun (((name, role, mode), typeId), origin) ->
                let localId, next = SemanticContext.addLocal context
                context <- next

                { LocalId = localId
                  Name = name
                  Role = role
                  Mode = mode
                  Type = typeId
                  Origin = origin })

        let primitive =
            primitiveExpression tree (SemanticContext.builtins context) header parameters selectedDischarge

        primitive
        |> Result.map (fun primitive ->
            let returnLocal, next = SemanticContext.addLocal context
            context <- next

            let statements = [ BoundReturn(returnLocal, primitive, header.Syntax.Range) ]

            { FunctionId = header.FunctionId
              BodyId = header.BodyId
              Name = header.Name
              Exported = header.Exported
              CExported = header.CExported
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = header.ConcurrencyPrimitive
              RuntimeLinkRole = header.RuntimeLinkRole
              CompilerPrimitive = header.CompilerPrimitive
              OwnerTypeId = header.OwnerTypeId
              ConformanceId = header.ConformanceId
              HasReceiver = header.HasReceiver
              IsCleanup = header.IsCleanup
              Pure = header.Pure
              NoAlloc = header.NoAlloc
              NonBlocking = header.NonBlocking
              Infallible = false
              NoPanic = false
              NoTrap = false
              Effects = header.DeclaredEffects.Domains
              Blocking = header.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown
              ActualExecution = Direct
              PublishedExecution = Direct
              EntersRuntimeHost = false
              Relations = header.Relations
              AccessSummary = header.AccessSummary
              Parameters = parameters
              TakeFailureDispositions = []
              TakeRetentions = []
              ResultType = header.ResultType
              FailureType = header.FailureType
              Body =
                { ResultType = header.ResultType
                  FailureType = header.FailureType
                  Parameters = parameters
                  Statements = statements }
              Origin = header.Syntax.Range },
            [],
            context)
        |> Result.mapError List.singleton
