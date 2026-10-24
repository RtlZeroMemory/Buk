// What this file is:
// ClosureBinding owns closure admission, normalized capture facts and thunk construction.
// What it does:
// Derives callable requirements, checks contextual modes and capture guards, rewrites capture locals/failures,
// constructs generated thunks and environment declarations, normalizes admitted callable result handoffs,
// identifies repeatable capture generation and admits named callback signatures/effects.
// One capture-demand walker and one capture rewriter serve closures and defers; a defer
// also hands its captures' transferred cleanup identities to its thunk.
// Why and how:
// The body driver retains eager capture traversal, Copy demands and body recursion.
// A shared name set preserves capture-before-parameter duplicate precedence;
// unknown captures do not enter it. Helpers never infer stronger authority.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ClosureBinding =
    open BindingModel

    // Refinement changes the consumer contract, never the declaration of a call.
    // Result joins and transparent ownership wrappers must carry that same
    // admitted handoff into their producing values and eventual storage.
    let rec refineValue admits expected (value: BoundExpression) =
        if value.Type = expected || admits expected value.Type then
            let refine = refineValue admits expected

            let refined kind =
                { value with
                    Kind = kind
                    Type = expected }

            match value.Kind with
            | BoundBlockValue(statements, tail) -> refined (BoundBlockValue(statements, refine tail))
            | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                refined (
                    BoundMatch(
                        subject,
                        subjectLocal,
                        arms |> List.map (fun arm -> { arm with Value = refine arm.Value }),
                        resultLocal
                    )
                )
            | BoundCatch(success, errorLocal, handler, resultLocal) ->
                refined (BoundCatch(refine success, errorLocal, refine handler, resultLocal))
            | BoundTransfer(retires, cleanup, nested) -> refined (BoundTransfer(retires, cleanup, refine nested))
            | BoundConstantParameter _
            | BoundAssociatedConstant _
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
            | BoundPass _
            | BoundCall _
            | BoundCallableCall _
            | BoundClosedThunk _
            | BoundBoxCreate _
            | BoundListReserve _
            | BoundListAdd _
            | BoundSmallListSet _
            | BoundInterfaceCall _
            | BoundOpaquePack _
            | BoundErasedPack _
            | BoundUnary _
            | BoundBinary _
            | BoundAtomicOperation _
            | BoundStructuredCallbackScope _
            | BoundMutableSpanGetDisjointMutChecked _
            | BoundProduct _
            | BoundFixedArray _
            | BoundFixedArrayRepeat _
            | BoundFloatOperation _
            | BoundIntegerNamed _
            | BoundField _
            | BoundSumCase _
            | BoundIs _
            | BoundFail _
            | BoundAttempt _
            | BoundTryResult _
            | BoundAwait _
            | BoundScratchAllocator _
            | BoundPanic
            | BoundTrap -> refined value.Kind

        else
            value

    // The driver allocates each ID and substitutes capture fields in source order.
    // Construction consumes those completed facts without registering or demanding types.
    let environmentDefinition origin steps typeId fields : SemanticTypeDefinition =
        { TypeId = typeId
          Name = GeneratedNames.environmentName steps
          Exported = false
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          Kind = StructType
          Representation = None
          MoveOnlyRoot = true
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          Fields = fields
          Cases = []
          FiniteScalar = None
          Origin = origin }

    let environmentHeader origin typeId name templateParameters : TypeHeader =
        { Syntax =
            { Attributes = []
              Visibility = None
              Sealed = false
              Kind = StructDeclaration
              Name = None
              GenericParameters = []
              Constraints = []
              Representation = None
              Fields = []
              Cases = []
              Constants = []
              Methods = []
              Range = origin }
          TypeId = typeId
          Name = name
          Parameters = templateParameters }

    let callableRequirements (contract: CallableContract) : CallbackRequirements =
        { Owner = "callable"
          Parameters = List.zip3 contract.ParameterModes contract.ParameterModes contract.ParameterTypes
          ResultType = Some contract.ResultType
          FailureType = contract.FailureType
          InferFailureType = false
          CloseEnvironment = true
          Repeatable = contract.Invocation <> Take
          AllowChangeCapture = contract.Invocation <> Look
          RequireNonBlocking = contract.NonBlocking
          RequiredEffects =
            Some
                { Domains = contract.Effects
                  Blocking = contract.Blocking }
          RequireSafe = contract.NoPanic || contract.NoTrap
          CallableContract = Some contract }

    let parameters
        (closureParameters: ClosureParameterSyntax list)
        (expectedParameters: (PassingMode * PassingMode * TypeId) list)
        =
        let bindings =
            if closureParameters.Length = expectedParameters.Length then
                List.zip closureParameters expectedParameters
                |> List.map (fun (parameter, (closureMode, parameterMode, parameterType)) ->
                    if parameter.Mode |> Option.forall ((=) closureMode) then
                        Some(parameter, parameterMode, parameterType)
                    else
                        None)
            else
                []

        bindings,
        closureParameters.Length = expectedParameters.Length
        && (bindings |> List.forall Option.isSome)

    // A source summary needs only this conservative fallthrough fact, not
    // bound ownership events. Diverging paths supply no arbitrary result.
    let rec terminalSyntax checkWork syntax =
        checkWork ()

        match syntax with
        | PanicExpression _
        | TrapExpression _
        | FailExpression _ -> true
        | UnsafeExpression(_, value, _)
        | PassingExpression(_, value, _)
        | LabeledExpression(_, value, _)
        | UnaryExpression(_, value, _)
        | GroupedExpression(value, _)
        | MemberExpression(value, _, _)
        | IsExpression(value, _, _, _)
        | TryExpression(value, _)
        | AwaitExpression(value, _) -> terminalSyntax checkWork value
        | BinaryExpression(left, (And | Or), _, _) -> terminalSyntax checkWork left
        | BinaryExpression(left, _, right, _) -> terminalSyntax checkWork left || terminalSyntax checkWork right
        | CallExpression(callee, values, _) ->
            terminalSyntax checkWork callee || List.exists (terminalSyntax checkWork) values
        | ProductExpression(_, fields, _) -> fields |> List.exists (snd >> terminalSyntax checkWork)
        | WithUpdateExpression(_, owner, fields, _) ->
            terminalSyntax checkWork owner
            || fields |> List.exists (snd >> terminalSyntax checkWork)
        | TupleExpression(values, _)
        | FixedArrayExpression(values, _) -> List.exists (terminalSyntax checkWork) values
        | FixedArrayRepeatExpression(value, _, _) -> terminalSyntax checkWork value
        | ArmBlockExpression(statements, tail, _) ->
            List.exists (statementSyntaxDiverges checkWork) statements
            || tail |> Option.exists (terminalSyntax checkWork)
        | MatchExpression(subject, arms, _) ->
            terminalSyntax checkWork subject
            || List.forall (fun (arm: MatchArmSyntax) -> terminalSyntax checkWork arm.Value) arms
        | CatchExpression(value, arms, _) ->
            terminalSyntax checkWork value
            && List.forall (fun (arm: MatchArmSyntax) -> terminalSyntax checkWork arm.Value) arms
        | _ -> false

    // A break of the current loop anywhere in the statement, including inside value
    // blocks of its operands; nested loops own their breaks.
    and hasBreakSyntax checkWork statement =
        checkWork ()

        match statement with
        | BreakStatement _ -> true
        | LoopStatement _
        | WhileStatement _
        | ForStatement _
        | AwaitForStatement _ -> false
        | _ -> SyntaxParts.statement statement |> List.exists (partHasBreakSyntax checkWork)

    and private partHasBreakSyntax checkWork part =
        match part with
        | SyntaxPart.Statement statement -> hasBreakSyntax checkWork statement
        | SyntaxPart.Expression expression ->
            SyntaxParts.expression expression |> List.exists (partHasBreakSyntax checkWork)

    and statementSyntaxDiverges checkWork statement =
        checkWork ()

        match statement with
        | ReturnStatement _
        | BreakStatement _
        | ContinueStatement _ -> true
        | DiscardStatement(value, _)
        | ExpressionStatement(value, _)
        | BindingStatement(_, _, _, value, _)
        | TupleBindingStatement(_, _, value, _)
        | AssignmentStatement(_, _, value, _) -> terminalSyntax checkWork value
        | FieldAssignmentStatement(target, _, value, _) ->
            terminalSyntax checkWork target || terminalSyntax checkWork value
        | IfStatement(_, yes, no, _, _) ->
            List.exists (statementSyntaxDiverges checkWork) yes
            && List.exists (statementSyntaxDiverges checkWork) no
        | LoopStatement(body, _)
        | WhileStatement(BooleanExpression(_, true), body, _) -> not (List.exists (hasBreakSyntax checkWork) body)
        | BlockStatement(body, _)
        | UnsafeStatement(_, body, _) -> List.exists (statementSyntaxDiverges checkWork) body
        | _ -> false

    // Discovery carries names, types and admitted scalar constants, never LocalIds or capture state.
    // A local initializer closes at its statement; later returns cannot solve it.
    // Nested closure bodies are visited only by their own contextual discovery.
    let resultEvidence
        checkWork
        discover
        bindLocal
        bindConstant
        maskPattern
        resolveAnnotation
        (definition: TypeId -> SemanticTypeDefinition option)
        unitType
        locals
        expected
        body
        =
        let witnesses = ResizeArray<TypeId>()
        let mutable incomplete = false
        let mutable resultExpected = expected

        let witness locals value =
            match discover locals resultExpected value with
            | Some typeId -> witnesses.Add typeId
            | None -> incomplete <- true

        // The statement lists of value blocks in an operand expression (closures are
        // their own result scope).
        let rec valueBlocks expression =
            match expression with
            | ArmBlockExpression(body, tail, _) -> body :: (tail |> Option.toList |> List.collect valueBlocks)
            | _ ->
                SyntaxParts.expression expression
                |> List.collect (function
                    | SyntaxPart.Expression nested -> valueBlocks nested
                    | SyntaxPart.Statement _ -> [])

        let rec statements locals values =
            let mutable scope = locals

            for statement in values do
                checkWork ()

                // A return inside a value block of this statement's operands is a result.
                for part in SyntaxParts.statement statement do
                    match part with
                    | SyntaxPart.Expression expression -> valueBlocks expression |> List.iter (statements scope)
                    | SyntaxPart.Statement _ -> ()

                match statement with
                | ReturnStatement(Some value, _) -> witness scope value
                | ReturnStatement(None, _) -> witnesses.Add unitType
                | BindingStatement(_, Some name, annotation, value, _) ->
                    let annotation = annotation |> Option.bind (resolveAnnotation scope)

                    scope <- bindLocal scope name (discover scope annotation value)
                | TupleBindingStatement(_, names, value, _) ->
                    match discover scope None value |> Option.bind definition with
                    | Some { Kind = TupleType types } when names.Length = types.Length ->
                        scope <-
                            List.zip names types
                            |> List.fold (fun scope (name, typeId) -> bindLocal scope name (Some typeId)) scope
                    | _ -> scope <- names |> List.fold (fun scope name -> bindLocal scope name None) scope
                | ConstantStatement constant -> scope <- bindConstant scope constant
                | IfStatement(_, yes, no, _, _) ->
                    statements scope yes
                    statements scope no
                | ForStatement(pattern, _, body, _, _)
                | AwaitForStatement(pattern, _, body, _, _) -> statements (maskPattern scope pattern) body
                | WhileStatement(_, body, _)
                | LoopStatement(body, _)
                | BlockStatement(body, _)
                | UnsafeStatement(_, body, _) -> statements scope body
                // Defer returns are not callback results. Other statements are
                // validated by ordinary binding and contribute no result equation.
                | _ -> ()

        let diverges = statementSyntaxDiverges checkWork

        let collect () =
            witnesses.Clear()
            incomplete <- false

            match body with
            | ClosureExpressionBody value -> witness locals value
            | ClosureBlockBody body ->
                statements locals body

                if witnesses.Count = 0 && not (List.exists diverges body) then
                    witnesses.Add unitType

        collect ()

        if incomplete then
            let anchors = witnesses |> Seq.distinct |> Seq.toList

            match resultExpected, anchors with
            | None, [ anchor ] ->
                resultExpected <- Some anchor
                collect ()
            | _ -> ()

        if incomplete then
            None
        else
            match witnesses |> Seq.distinct |> Seq.toList with
            | [ result ] -> Some result
            | _ -> None

    let capture
        tree
        owner
        repeatable
        allowedChangeCapture
        (locals: IReadOnlyDictionary<string, LocalBinding>)
        (seen: HashSet<string>)
        (capture: ClosureCaptureSyntax)
        =
        match locals.TryGetValue capture.Name.Text with
        | false, _ -> Error(diagnostic "SEM010" tree capture.Range $"unknown binding '{capture.Name.Text}'")
        | true, _ when not (seen.Add capture.Name.Text) ->
            Error(diagnostic "SEM011" tree capture.Range "duplicate closure capture")
        | true, binding when not binding.Available ->
            Error(diagnostic "SEM117" tree capture.Range $"binding '{capture.Name.Text}' was retired")
        | true, _ when capture.Mode = CaptureTake && repeatable ->
            Error(diagnostic "SEM227" tree capture.Range $"{owner} repeatable callback cannot take its environment")
        | true, _ when capture.Mode = CaptureChange && not allowedChangeCapture ->
            Error(diagnostic "SEM227" tree capture.Range $"{owner} func callable cannot change its environment")
        | true, binding when capture.Mode = CaptureChange && not binding.Mutable ->
            Error(diagnostic "SEM119" tree capture.Range "change capture requires a mutable binding")
        | true, binding -> Ok binding

    let copiedCapture tree (capture: ClosureCaptureSyntax) (binding: LocalBinding) isCopy =
        if not isCopy then
            Error(diagnostic "SEM227" tree capture.Range "copy capture requires a proven-Copy value")
        else
            Ok(capture, binding)

    let admitExplicitCapture tree bodyState isCopy (capture: ClosureCaptureSyntax) (binding: LocalBinding) =
        match capture.Mode with
        | CaptureCopy -> copiedCapture tree capture binding (isCopy binding.Type)
        | CaptureTake when not (isCopy binding.Type) ->
            BodyState.transferAuthority tree bodyState capture.Range binding
            |> Result.map (fun () -> capture, binding)
        | CaptureTake
        | CaptureLook
        | CaptureChange -> Ok(capture, binding)

    // An expression body's synthesized return has the same restoration obligation
    // as a block return. A diverging expression creates no synthesized exit.
    let expressionBody isNever (state: BodyBindingState) validateExit range (value: BoundExpression) =
        let statements = [ BoundExpressionStatement(value, range) ]
        let before = state.Errors.Count

        if not (BoundFlow.sequenceDivergesWithFacts isNever statements) then
            validateExit value.Origin

        if state.Errors.Count > before then
            Error state.Errors[before]
        else
            Ok(value.Type, statements)

    let captureMode =
        function
        | CaptureLook -> Look
        | CaptureChange -> Change
        | CaptureTake
        | CaptureCopy -> Take

    // Local registration precedes these emitted facts. Keep parameter, authority,
    // then argument publication, including the separate armed-cleanup lookups.
    let appendExplicitCapture
        (parameters: ResizeArray<BoundParameter>)
        (authorityFacts: ResizeArray<ClosureAuthorityFact>)
        (arguments: ResizeArray<BoundExpression>)
        armedUses
        closureRange
        index
        (capture: ClosureCaptureSyntax)
        (outerBinding: LocalBinding)
        localId
        mode
        =
        parameters.Add
            { LocalId = localId
              Name = capture.Name.Text
              Role = Ordinary
              Mode = mode
              Type = outerBinding.Type
              Origin = capture.Range }

        authorityFacts.Add
            { Closure = closureRange
              Role = ClosureCapture
              Name = capture.Name.Text
              Mode = mode
              NormalizedMode = mode
              Snapshot = capture.Mode = CaptureCopy
              Source = SourceAnnotation
              Witness = capture.Range
              Nested = false
              Retires = capture.Mode = CaptureTake
              TransfersCleanup = capture.Mode = CaptureTake && Map.containsKey outerBinding.Id armedUses }

        arguments.Add
            { Kind =
                BoundPass(
                    index,
                    mode,
                    capture.Mode = CaptureTake,
                    (if capture.Mode = CaptureTake then
                         Map.tryFind outerBinding.Id armedUses
                     else
                         None),
                    { Kind = BoundLocal outerBinding.Id
                      Type = outerBinding.Type
                      Origin = capture.Range }
                )
              Type = outerBinding.Type
              Origin = capture.Range }

    // One inferred capture demand on an outer local. Mode is the winning
    // Look < Change < Take authority; Witness/Nested belong to the first demand of
    // that winning mode. Changed records a Change demand independently of the
    // winning mode, so Change beside Take stays visible to admission. Cleanup is
    // the transferred cleanup identity; two different identities conflict.
    type CaptureDemand =
        {
            Mode: PassingMode
            Changed: bool
            Witness: TextRange
            /// The captured name where the first demand reads it (the place's root local), so a
            /// diagnostic about the capture names the binding, not the expression that demands
            /// it (DIAG-003 item 16); the witness when the demand has no such local.
            NameOrigin: TextRange
            Nested: bool
            Cleanup: CleanupId option
            CleanupConflict: bool
        }

    // A later demand of an already captured local: a stronger mode (Look < Change < Take)
    // raises the demand and takes its witness and nesting; cleanups that differ conflict.
    let private raiseDemand nested (previous: CaptureDemand) mode cleanup witness =
        let raised =
            match previous.Mode, mode with
            | Look, (Change | Take)
            | Change, Take -> true
            | _ -> false

        { Mode = (if raised then mode else previous.Mode)
          Changed = previous.Changed || mode = Change
          Witness = (if raised then witness else previous.Witness)
          NameOrigin = previous.NameOrigin
          Nested = (if raised then nested else previous.Nested)
          Cleanup = cleanup |> Option.orElse previous.Cleanup
          CleanupConflict =
            previous.CleanupConflict
            || (cleanup.IsSome && previous.Cleanup.IsSome && cleanup <> previous.Cleanup) }

    // The one capture-demand walker for closures and defers (BR-18, BR-93). A read
    // is Look; a write to a local, field or element place, `change` of such a
    // place, a mutating operator or an exclusive borrow (BoundFlow.changedReceiver)
    // is Change on the place root (BoundFlow.placeRoot), except that a field or element
    // write through a directly held write token (the caller's tokenRootedWrite) is Look
    // on the token (OD2b); a retiring transfer is
    // Take. Every operand is reached through BoundFlow.expressionChildren, so a
    // callable call, thunk, atomic, List mutator or `await` operand cannot hide a
    // capture. Calls of nested thunks mark their demands as nested evidence.
    // Demands keep first-insertion order, which admission diagnostics rely on.
    let captureDemands
        (exclusiveView: TypeId -> bool)
        (tokenRootedWrite: BoundExpression -> bool)
        (isOuter: LocalId -> bool)
        (nestedTargets: IReadOnlySet<FunctionId>)
        statements
        =
        let demands = Dictionary<LocalId, CaptureDemand>()
        let mutable nestedDemand = false

        let captureNamed nameOrigin local mode cleanup witness =
            if isOuter local then
                demands[local] <-
                    match demands.TryGetValue local with
                    | true, previous -> raiseDemand nestedDemand previous mode cleanup witness
                    | _ ->
                        { Mode = mode
                          Changed = (mode = Change)
                          Witness = witness
                          NameOrigin = nameOrigin |> Option.defaultValue witness
                          Nested = nestedDemand
                          Cleanup = cleanup
                          CleanupConflict = false }

        let capture local mode cleanup witness =
            captureNamed None local mode cleanup witness

        let captureRoot mode cleanup witness place =
            BoundFlow.placeRootNamed place
            |> Option.iter (fun (local, origin) -> captureNamed (Some origin) local mode cleanup witness)

        // A write to a field or element place. Through a directly held write token (the
        // place's root local is the token, as a BA10 field alias is) it writes the referent,
        // not the token: a Look of the token lends that authority (OD2b). Any other write
        // place changes its root.
        let captureWrite witness place =
            captureRoot (if tokenRootedWrite place then Look else Change) None witness place

        // Set and Replace write the referent of their token: a directly held token (the
        // receiver is the local itself) is captured by Look, which lends that authority
        // (language/callables.md, OD2b), as a field write through it is; a token reached
        // through a field follows captureWrite.
        let captureReferentWrite witness (receiver: BoundExpression) =
            let direct =
                BoundFlow.placeRoot receiver
                |> Option.filter (fun local -> receiver.Kind = BoundLocal local)

            if direct.IsSome then
                capture direct.Value Look None witness
            else
                captureWrite witness receiver

        let rec visit (expression: BoundExpression) =
            let origin = expression.Origin

            // A value block's statements are captured as statements (writes, defers).
            let children () =
                BoundFlow.expressionParts expression
                |> List.iter (function
                    | BoundPart.Expression value -> visit value
                    | BoundPart.Statement statement -> visitStatement statement)

            let nested () =
                let previous = nestedDemand
                nestedDemand <- true
                children ()
                nestedDemand <- previous

            match expression.Kind with
            | BoundLocal local -> capture local Look None origin
            | BoundTransfer(retires, cleanup, ({ Kind = BoundLocal local } as named)) ->
                captureNamed (Some named.Origin) local (if retires then Take else Look) cleanup origin
            | BoundPass(_, mode, retires, cleanup, ({ Kind = BoundLocal local } as named)) ->
                captureNamed
                    (Some named.Origin)
                    local
                    (if retires then Take
                     elif mode = Change then Change
                     else Look)
                    cleanup
                    origin
            | BoundPass(_, Change, _, cleanup, value) ->
                captureRoot Change cleanup origin value
                visit value
            | BoundTransfer(true, cleanup, value)
            | BoundPass(_, Take, true, cleanup, value) ->
                captureRoot Take cleanup origin value
                visit value
            // An element projection that yields a write token (`change a[i]`) lends
            // its array exclusively; the capture needs Change on the array's root.
            | BoundBinary(receiver, BoundFixedArrayIndex, _) when exclusiveView expression.Type ->
                captureRoot Change None origin receiver
                children ()
            | BoundCall(target, _, _, _) when nestedTargets.Contains target -> nested ()
            | BoundClosedThunk _ -> nested ()
            | BoundBinary(receiver, (BoundViewSet | BoundViewReplace), _) ->
                captureReferentWrite origin receiver
                children ()
            // No other form above changes a receiver (BoundFlow.changedReceiver).
            | _ ->
                BoundFlow.changedReceiver exclusiveView expression
                |> Option.iter (captureRoot Change None origin)

                children ()

        and visitStatement statement =
            match statement with
            | BoundAssignment(local, value, range) ->
                capture local Change None range
                visit value
            | BoundFieldAssignment(target, value, range) ->
                captureWrite range target
                visit target
                visit value
            | BoundLocalDeclaration(_, _, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> visit value
            | BoundIf(condition, whenTrue, whenFalse, _) ->
                visit condition
                List.iter visitStatement whenTrue
                List.iter visitStatement whenFalse
            | BoundWhile(condition, body, _) ->
                visit condition
                List.iter visitStatement body
            | BoundLoop(body, _)
            | BoundBlock(body, _)
            | BoundAwaitFor(body, _) -> List.iter visitStatement body
            | BoundDefer(_, _, captures, range) ->
                for local, mode, _, cleanup in captures do
                    capture local mode cleanup range
            | BoundBreak _
            | BoundContinue _ -> ()

        List.iter visitStatement statements
        demands :> IReadOnlyDictionary<LocalId, CaptureDemand>

    // Shared only by this owner's finite closure transformations; callers supply
    // semantic facts, never expression-binding or declaration callbacks.
    // `mapCleanup` rewrites the transferred cleanup identity of nested defer captures.
    let rec private mapCallbackStatements mapExpression mapLocal mapCleanup statements =
        let nested = mapCallbackStatements mapExpression mapLocal mapCleanup

        statements
        |> List.map (function
            | BoundLocalDeclaration(local, mutable', value, range) ->
                BoundLocalDeclaration(mapLocal local, mutable', mapExpression value, range)
            | BoundAssignment(local, value, range) -> BoundAssignment(mapLocal local, mapExpression value, range)
            | BoundFieldAssignment(target, value, range) ->
                BoundFieldAssignment(mapExpression target, mapExpression value, range)
            | BoundExpressionStatement(value, range) -> BoundExpressionStatement(mapExpression value, range)
            | BoundReturn(local, value, range) -> BoundReturn(mapLocal local, mapExpression value, range)
            | BoundIf(condition, whenTrue, whenFalse, range) ->
                BoundIf(mapExpression condition, nested whenTrue, nested whenFalse, range)
            | BoundWhile(condition, body, range) -> BoundWhile(mapExpression condition, nested body, range)
            | BoundLoop(body, range) -> BoundLoop(nested body, range)
            | BoundDefer(cleanup, target, captures, range) ->
                BoundDefer(
                    cleanup,
                    target,
                    captures
                    |> List.map (fun (local, mode, type', cleanup) -> mapLocal local, mode, type', mapCleanup cleanup),
                    range
                )
            | BoundUse(cleanup, local, target, value, range) ->
                BoundUse(cleanup, mapLocal local, target, mapExpression value, range)
            | BoundAwaitFor(body, range) -> BoundAwaitFor(nested body, range)
            | BoundBlock(body, range) -> BoundBlock(nested body, range)
            | BoundBreak range -> BoundBreak range
            | BoundContinue range -> BoundContinue range)

    // Remap exactly the captured and synthesized local positions of a closure or
    // defer body. Pattern payload identities and semantic type/function IDs are
    // retained. `mapCleanup` rewrites transferred cleanup identities: closures keep
    // them; a defer drops the outer identities its thunk parameters took over.
    // The match is exhaustive so a new expression form cannot keep an outer local.
    let rewriteCapturedLocals mapCleanup replacements statements =
        let local value =
            Map.tryFind value replacements |> Option.defaultValue value

        let rec rewrite (expression: BoundExpression) =
            let many values = values |> List.map rewrite

            let kind =
                match expression.Kind with
                | BoundBlockValue(statements, tail) ->
                    BoundBlockValue(mapCallbackStatements rewrite local mapCleanup statements, rewrite tail)
                | BoundLocal value -> BoundLocal(local value)
                | BoundTransfer(retires, cleanup, value) -> BoundTransfer(retires, mapCleanup cleanup, rewrite value)
                | BoundPass(index, mode, retires, cleanup, value) ->
                    BoundPass(index, mode, retires, mapCleanup cleanup, rewrite value)
                | BoundCall(target, failureType, failure, values) ->
                    BoundCall(target, failureType, failure, many values)
                | BoundCallableCall(callable, failureType, failure, values) ->
                    BoundCallableCall(rewrite callable, failureType, failure, many values)
                | BoundClosedThunk(target, captures, resultType, failureType) ->
                    BoundClosedThunk(
                        target,
                        captures |> List.map (fun (field, value) -> field, rewrite value),
                        resultType,
                        failureType
                    )
                | BoundBoxCreate(payload, failure, values) -> BoundBoxCreate(payload, failure, many values)
                | BoundListReserve(receiver, capacity, failure) ->
                    BoundListReserve(rewrite receiver, rewrite capacity, failure)
                | BoundListAdd(reserved, receiver, value, rejected, valueField, errorField, failure) ->
                    BoundListAdd(reserved, rewrite receiver, rewrite value, rejected, valueField, errorField, failure)
                | BoundSmallListSet(receiver, index, value, rejected, valueField, errorField, failure) ->
                    BoundSmallListSet(
                        rewrite receiver,
                        rewrite index,
                        rewrite value,
                        rejected,
                        valueField,
                        errorField,
                        failure
                    )
                | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, values, interfaceArguments) ->
                    BoundInterfaceCall(
                        subject,
                        interfaceId,
                        target,
                        failureType,
                        failure,
                        many values,
                        interfaceArguments
                    )
                | BoundOpaquePack(implementer, value) -> BoundOpaquePack(implementer, rewrite value)
                | BoundErasedPack(implementer, interfaceId, value) ->
                    BoundErasedPack(implementer, interfaceId, rewrite value)
                | BoundUnary(operation, value) -> BoundUnary(operation, rewrite value)
                | BoundBinary(left, operation, right) -> BoundBinary(rewrite left, operation, rewrite right)
                | BoundAtomicOperation(operation, plan, values) -> BoundAtomicOperation(operation, plan, many values)
                | BoundStructuredCallbackScope(target, values) -> BoundStructuredCallbackScope(target, many values)
                | BoundMutableSpanGetDisjointMutChecked(receiver, indices, resultType, okCase, errorCase, failure) ->
                    BoundMutableSpanGetDisjointMutChecked(
                        rewrite receiver,
                        rewrite indices,
                        resultType,
                        okCase,
                        errorCase,
                        failure
                    )
                | BoundFloatOperation(operation, values) -> BoundFloatOperation(operation, many values)
                | BoundIntegerNamed(operation, values) -> BoundIntegerNamed(operation, many values)
                | BoundProduct(typeId, fields) ->
                    BoundProduct(typeId, fields |> List.map (fun (field, value) -> field, rewrite value))
                | BoundFixedArray values -> BoundFixedArray(many values)
                | BoundFixedArrayRepeat(value, length) -> BoundFixedArrayRepeat(rewrite value, length)
                | BoundField(value, field) -> BoundField(rewrite value, field)
                | BoundSumCase(typeId, caseId, values) -> BoundSumCase(typeId, caseId, many values)
                | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                    BoundMatch(
                        rewrite subject,
                        local subjectLocal,
                        arms
                        |> List.map (fun arm ->
                            { arm with
                                Condition = arm.Condition |> Option.map rewrite
                                Value = rewrite arm.Value }),
                        local resultLocal
                    )
                | BoundIs(subject, subjectLocal, pattern, resultLocal, negated) ->
                    BoundIs(rewrite subject, local subjectLocal, pattern, local resultLocal, negated)
                | BoundFail(errorLocal, value, failureType, failure) ->
                    BoundFail(local errorLocal, rewrite value, failureType, failure)
                | BoundCatch(value, errorLocal, handler, resultLocal) ->
                    BoundCatch(rewrite value, local errorLocal, rewrite handler, local resultLocal)
                | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                    BoundAttempt(rewrite value, okCase, errorCase, local resultLocal, local errorLocal)
                | BoundTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                    BoundTryResult(
                        rewrite value,
                        okCase,
                        okField,
                        errorCase,
                        errorField,
                        local resultLocal,
                        failureType,
                        failure
                    )
                | BoundAwait(site, value) -> BoundAwait(site, rewrite value)
                // A scratch allocator names its own region-local buffer, never a capture.
                | BoundScratchAllocator _
                | BoundConstantParameter _
                | BoundAssociatedConstant _
                | BoundFloatConstant _
                | BoundInt32Constant _
                | BoundInt64Constant _
                | BoundUnsignedConstant _
                | BoundStringConstant _
                | BoundBooleanConstant _
                | BoundUnitConstant
                | BoundFunctionAddress _
                | BoundInterfaceMethodAddress _
                | BoundPanic
                | BoundTrap as leaf -> leaf

            { expression with Kind = kind }

        mapCallbackStatements rewrite local mapCleanup statements

    let capturedFailureTypes allocError statements =
        let failures = ResizeArray<TypeId>()

        mapCallbackStatements
            (fun value ->
                failures.AddRange((BoundFlow.capturedFailures allocError) value)
                value)
            id
            id
            statements
        |> ignore

        failures |> Seq.distinct |> Seq.toList

    // The ordinary boundary owner supplies each direct conversion into the
    // closure's normalized result. No independent conversion search runs here.
    // Catch operands, attempts and closed thunks retain their own boundaries.
    let propagateFailure allocError closureFailureType conversions statements =
        let rec propagateReturnedFailure (expression: BoundExpression) =
            let many values =
                values |> List.map propagateReturnedFailure

            let propagate source = Map.containsKey source conversions
            let disposition source = BoundPropagate conversions[source]

            let kind =
                match expression.Kind with
                | BoundCall(target, failure, Some BoundCapture, arguments) when failure |> Option.exists propagate ->
                    BoundCall(target, failure, failure |> Option.map disposition, many arguments)
                | BoundCall(target, failure, disposition, arguments) ->
                    BoundCall(target, failure, disposition, many arguments)
                | BoundCallableCall(callable, failure, Some BoundCapture, arguments) when
                    failure |> Option.exists propagate
                    ->
                    BoundCallableCall(
                        propagateReturnedFailure callable,
                        failure,
                        failure |> Option.map disposition,
                        many arguments
                    )
                | BoundCallableCall(callable, failure, disposition, arguments) ->
                    BoundCallableCall(propagateReturnedFailure callable, failure, disposition, many arguments)
                | BoundInterfaceCall(subject,
                                     interfaceId,
                                     target,
                                     failure,
                                     Some BoundCapture,
                                     arguments,
                                     interfaceArguments) when failure |> Option.exists propagate ->
                    BoundInterfaceCall(
                        subject,
                        interfaceId,
                        target,
                        failure,
                        failure |> Option.map disposition,
                        many arguments,
                        interfaceArguments
                    )
                | BoundInterfaceCall(subject, interfaceId, target, failure, disposition, arguments, interfaceArguments) ->
                    BoundInterfaceCall(
                        subject,
                        interfaceId,
                        target,
                        failure,
                        disposition,
                        many arguments,
                        interfaceArguments
                    )
                | BoundBoxCreate(payload, BoundCapture, arguments) when propagate allocError ->
                    BoundBoxCreate(payload, disposition allocError, many arguments)
                | BoundBoxCreate(payload, failure, arguments) -> BoundBoxCreate(payload, failure, many arguments)
                | BoundListReserve(receiver, additional, BoundCapture) when propagate allocError ->
                    BoundListReserve(
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure additional,
                        disposition allocError
                    )
                | BoundListReserve(receiver, additional, failure) ->
                    BoundListReserve(propagateReturnedFailure receiver, propagateReturnedFailure additional, failure)
                | BoundListAdd(reserved, receiver, added, rejected, ok, error, BoundCapture) when propagate rejected ->
                    BoundListAdd(
                        reserved,
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        disposition rejected
                    )
                | BoundListAdd(reserved, receiver, added, rejected, ok, error, failure) ->
                    BoundListAdd(
                        reserved,
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        failure
                    )
                | BoundSmallListSet(receiver, index, added, rejected, ok, error, BoundCapture) when propagate rejected ->
                    BoundSmallListSet(
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure index,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        disposition rejected
                    )
                | BoundSmallListSet(receiver, index, added, rejected, ok, error, failure) ->
                    BoundSmallListSet(
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure index,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        failure
                    )
                | BoundFail(local, value, failure, BoundCapture) when propagate failure ->
                    BoundFail(
                        local,
                        propagateReturnedFailure value,
                        closureFailureType |> Option.get,
                        disposition failure
                    )
                | BoundFail(local, value, failure, disposition) ->
                    BoundFail(local, propagateReturnedFailure value, failure, disposition)
                | BoundTryResult(value, ok, okField, error, errorField, local, failure, BoundCapture) when
                    propagate failure
                    ->
                    BoundTryResult(
                        propagateReturnedFailure value,
                        ok,
                        okField,
                        error,
                        errorField,
                        local,
                        failure,
                        disposition failure
                    )
                | BoundTryResult(value, ok, okField, error, errorField, local, failure, disposition) ->
                    BoundTryResult(
                        propagateReturnedFailure value,
                        ok,
                        okField,
                        error,
                        errorField,
                        local,
                        failure,
                        disposition
                    )
                | BoundTransfer(retires, cleanup, value) ->
                    BoundTransfer(retires, cleanup, propagateReturnedFailure value)
                | BoundPass(index, mode, retires, cleanup, value) ->
                    BoundPass(index, mode, retires, cleanup, propagateReturnedFailure value)
                | BoundOpaquePack(typeId, value) -> BoundOpaquePack(typeId, propagateReturnedFailure value)
                | BoundErasedPack(typeId, interfaceId, value) ->
                    BoundErasedPack(typeId, interfaceId, propagateReturnedFailure value)
                | BoundUnary(operation, value) -> BoundUnary(operation, propagateReturnedFailure value)
                | BoundBinary(left, operation, right) ->
                    BoundBinary(propagateReturnedFailure left, operation, propagateReturnedFailure right)
                | BoundAtomicOperation(operation, plan, arguments) ->
                    BoundAtomicOperation(operation, plan, many arguments)
                | BoundFloatOperation(operation, arguments) -> BoundFloatOperation(operation, many arguments)
                | BoundIntegerNamed(operation, arguments) -> BoundIntegerNamed(operation, many arguments)
                | BoundProduct(typeId, fields) ->
                    BoundProduct(
                        typeId,
                        fields |> List.map (fun (field, value) -> field, propagateReturnedFailure value)
                    )
                | BoundFixedArray values -> BoundFixedArray(many values)
                | BoundFixedArrayRepeat(value, count) -> BoundFixedArrayRepeat(propagateReturnedFailure value, count)
                | BoundField(value, field) -> BoundField(propagateReturnedFailure value, field)
                | BoundSumCase(typeId, caseId, arguments) -> BoundSumCase(typeId, caseId, many arguments)
                | BoundMatch(subject, local, arms, result) ->
                    BoundMatch(
                        propagateReturnedFailure subject,
                        local,
                        arms
                        |> List.map (fun arm ->
                            { arm with
                                Condition = arm.Condition |> Option.map propagateReturnedFailure
                                Value = propagateReturnedFailure arm.Value }),
                        result
                    )
                | BoundIs(subject, local, pattern, result, negated) ->
                    BoundIs(propagateReturnedFailure subject, local, pattern, result, negated)
                | BoundBlockValue(statements, tail) ->
                    BoundBlockValue(
                        mapCallbackStatements propagateReturnedFailure id id statements,
                        propagateReturnedFailure tail
                    )
                | BoundCatch(value, local, handler, result) ->
                    BoundCatch(value, local, propagateReturnedFailure handler, result)
                | BoundAwait(site, value) -> BoundAwait(site, propagateReturnedFailure value)
                | BoundAttempt _
                | BoundClosedThunk _ -> expression.Kind
                | other -> other

            { expression with Kind = kind }

        mapCallbackStatements propagateReturnedFailure id id statements

    // Build the function and inherited source header from already-bound closure
    // facts. The caller owns ID allocation and publishes them before allocating
    // a closed environment; unmodified outer-header fields stay inherited.
    let thunk
        (header: FunctionHeader)
        closureRange
        steps
        functionId
        bodyId
        (parameters: BoundParameter list)
        resultType
        closureFailureType
        statements
        (requiredEffects: EffectFacts option)
        requireNonBlocking
        (contract: CallableContract option)
        =
        // The callable type's ceilings are declared on the thunk, so the effect validation
        // reports a closure literal that exceeds them (SEM309) like a declared function.
        let ceiling select = contract |> Option.exists select

        let name = GeneratedNames.name steps

        let thunk =
            { FunctionId = functionId
              BodyId = bodyId
              Name = name
              Exported = false
              CExported = false
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = None
              ConformanceId = None
              HasReceiver = false
              IsCleanup = false
              Pure = false
              NoAlloc = ceiling _.NoAlloc
              NonBlocking =
                requiredEffects
                |> Option.map (fun facts -> facts.Blocking = BlockingPolicy.NonBlocking)
                |> Option.defaultValue requireNonBlocking
              Infallible = false
              NoPanic = false
              NoTrap = false
              Effects = requiredEffects |> Option.map _.Domains |> Option.defaultValue Set.empty
              Blocking =
                requiredEffects
                |> Option.map _.Blocking
                |> Option.defaultWith (fun () ->
                    if requireNonBlocking then
                        BlockingPolicy.NonBlocking
                    else
                        BlockingUnknown)
              ActualExecution = Direct
              PublishedExecution = Direct
              EntersRuntimeHost = false
              Relations = RelationDescriptor.independent
              AccessSummary = AccessSummary.independent
              Parameters = parameters
              TakeFailureDispositions = []
              TakeRetentions = []
              ResultType = resultType
              FailureType = closureFailureType
              Body =
                { ResultType = resultType
                  FailureType = closureFailureType
                  Parameters = parameters
                  Statements = statements }
              Origin = closureRange }

        let thunkHeader =
            { header with
                FunctionId = functionId
                BodyId = bodyId
                Name = name
                Exported = false
                OwnerTypeId = None
                ConformanceId = None
                GenerativeParameter = None
                HasReceiver = false
                IsCleanup = false
                ParameterNames = parameters |> List.map _.Name
                ParameterRoles = parameters |> List.map _.Role
                ParameterModes = parameters |> List.map _.Mode
                ParameterTypes = parameters |> List.map _.Type
                ResultType = resultType
                FailureType = closureFailureType
                NoPanic = header.NoPanic || ceiling _.NoPanic
                NoTrap = header.NoTrap || ceiling _.NoTrap
                DeclaredEffects =
                    { Domains = requiredEffects |> Option.map _.Domains |> Option.defaultValue Set.empty
                      DomainsSpecified = requiredEffects.IsSome
                      Blocking =
                        requiredEffects
                        |> Option.map _.Blocking
                        |> Option.orElseWith (fun () ->
                            if requireNonBlocking then
                                Some BlockingPolicy.NonBlocking
                            else
                                None) }
                ExecutionCeiling = Inferred }

        thunk, thunkHeader

    // Named callbacks retain their static signature/effect admission. A resolved
    // function without an expected result is not admitted by this existing road.
    let namedCallback
        tree
        range
        owner
        (expectedParameters: (PassingMode * PassingMode * TypeId) list)
        expectedResultType
        expectedFailureType
        requireNonBlocking
        (requiredEffects: EffectFacts option)
        requireSafe
        (target: FunctionHeader)
        =
        let effects = SignatureBinding.bindEffectNames target.Syntax.Effects

        let targetEffects =
            { Domains = target.DeclaredEffects.Domains
              Blocking = target.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown }

        match expectedResultType with
        | Some resultType when
            target.OwnerTypeId.IsNone
            && target.GenericParameters.IsEmpty
            && target.ParameterRoles = List.replicate expectedParameters.Length Ordinary
            && target.ParameterModes = (expectedParameters |> List.map (fun (mode, _, _) -> mode))
            && target.ParameterTypes = (expectedParameters |> List.map (fun (_, _, typeId) -> typeId))
            && target.ResultType = resultType
            && target.FailureType = expectedFailureType
            && (not requireNonBlocking || effects.Contains "nonblocking")
            && (requiredEffects
                |> Option.forall (fun required -> EffectFacts.within required targetEffects))
            && (not requireSafe || (effects.Contains "no_panic" && effects.Contains "no_trap"))
            ->
            Ok
                { Kind = BoundCall(target.FunctionId, None, None, [])
                  Type = resultType
                  Origin = range }
        | _ -> Error(diagnostic "SEM227" tree range $"{owner} callback has an invalid signature or effects")

    // Reject in demand insertion order before allocating inferred capture locals.
    // Pinned-list omissions precede repeatability and conflicting authority errors.
    let validateCaptureDemands
        tree
        closureRange
        owner
        explicitCaptures
        repeatable
        allowedChangeCapture
        (outerById: Map<LocalId, string * LocalBinding>)
        (demands: IReadOnlyDictionary<LocalId, CaptureDemand>)
        =
        match
            demands
            |> Seq.tryFind (fun pair ->
                explicitCaptures
                || (pair.Value.Mode = Take && (repeatable || pair.Value.Changed))
                || (pair.Value.Mode = Change && not allowedChangeCapture))
        with
        | Some pair ->
            let name, _ = outerById[pair.Key]

            Error(
                diagnostic
                    "SEM015"
                    tree
                    closureRange
                    (if explicitCaptures then
                         $"binding '{name}' is not in the explicit capture list"
                     else if pair.Value.Mode = Take then
                         if repeatable then
                             $"{owner} repeatable callback cannot take its environment"
                         else
                             $"binding '{name}' cannot require both Change and Take capture authority"
                     else
                         $"{owner} func callable cannot change its environment")
            )
        | None -> Ok()

    // Unlike explicit captures, inferred captures emit authority before parameter
    // and argument facts. Local allocation and Take-list registration precede this.
    let appendInferredCapture
        (parameters: ResizeArray<BoundParameter>)
        (authorityFacts: ResizeArray<ClosureAuthorityFact>)
        (arguments: ResizeArray<BoundExpression>)
        outerUses
        closureRange
        name
        (binding: LocalBinding)
        localId
        mode
        witness
        nameOrigin
        nested
        =
        authorityFacts.Add
            { Closure = closureRange
              Role = ClosureCapture
              Name = name
              Mode = mode
              NormalizedMode = mode
              Snapshot = false
              Source = BodyDemand
              Witness = witness
              Nested = nested
              Retires = mode = Take
              TransfersCleanup = mode = Take && Map.containsKey binding.Id outerUses }

        // The capture parameter is introduced at the captured name, as an explicit capture is
        // at its list entry, so a diagnostic about the captured place names the binding; the
        // argument that passes it carries the same name, so an enclosing closure's capture of
        // it does too (DIAG-003 item 16).
        parameters.Add
            { LocalId = localId
              Name = name
              Role = Ordinary
              Mode = mode
              Type = binding.Type
              Origin = nameOrigin }

        arguments.Add
            { Kind =
                BoundPass(
                    arguments.Count,
                    mode,
                    (mode = Take),
                    (if mode = Take then
                         Map.tryFind binding.Id outerUses
                     else
                         None),
                    { Kind = BoundLocal binding.Id
                      Type = binding.Type
                      Origin = nameOrigin }
                )
              Type = binding.Type
              Origin = closureRange }

    let appendParameterAuthority
        (authorityFacts: ResizeArray<ClosureAuthorityFact>)
        closureRange
        (expectedParameters: (PassingMode * PassingMode * TypeId) list)
        (closureParameterBindings: (ClosureParameterSyntax * PassingMode * TypeId) option list)
        =
        closureParameterBindings
        |> List.choose id
        |> List.iteri (fun index (parameter, mode, _) ->
            let sourceMode, _, _ = expectedParameters[index]

            authorityFacts.Add
                { Closure = closureRange
                  Role = ClosureParameter
                  Name = parameter.Name.Text
                  Mode = sourceMode
                  NormalizedMode = mode
                  Snapshot = false
                  Source =
                    if parameter.Mode.IsSome then
                        SourceAnnotation
                    else
                        ExpectedContract
                  Witness = parameter.Range
                  Nested = false
                  Retires = false
                  TransfersCleanup = false })

    // Result witnesses include every syntactic return. Only a fall-through body
    // without any witness gains Unit; a diverging body still needs a contract.
    let blockResult
        tree
        closureRange
        unitType
        expectedResultType
        (witnesses: ResizeArray<TypeId>)
        (errors: ResizeArray<Diagnostic>)
        statements
        =
        match expectedResultType with
        | Some resultType -> Some resultType
        | None ->
            if not (BoundFlow.sequenceDiverges statements) && witnesses.Count = 0 then
                witnesses.Add unitType

            match witnesses |> Seq.distinct |> Seq.toList with
            | [ resultType ] -> Some resultType
            | [] ->
                errors.Add(
                    diagnostic
                        "SEM227"
                        tree
                        closureRange
                        "block callback requires a result witness or an expected result contract"
                )

                None
            | _ ->
                errors.Add(diagnostic "SEM026" tree closureRange "callback return values have different types")

                None


    // An inferring callback's contract is the normalized set of its captured
    // failures (IT1/IT4, already requested by the caller); a contextual callback
    // without captures keeps its expected contract.
    let failureType inferFailureType expectedFailureType (captured: TypeId option) =
        if inferFailureType then
            captured
        else
            captured |> Option.orElse expectedFailureType

    let rec repeatableGeneration loopDepth (expression: BoundExpression) =
        match expression.Kind with
        | BoundBlockValue(statements, tail) ->
            List.exists (repeatableStatement loopDepth) statements
            || repeatableGeneration loopDepth tail
        | BoundClosedThunk(_, captures, _, _) -> loopDepth > 0 && not captures.IsEmpty
        | BoundTransfer(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundAttempt(value, _, _, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _)
        | BoundAwait(_, value) -> repeatableGeneration loopDepth value
        | BoundCatch(body, _, handler, _) ->
            repeatableGeneration loopDepth body || repeatableGeneration loopDepth handler
        | BoundMatch(_, _, arms, _) -> arms |> List.exists (_.Value >> repeatableGeneration loopDepth)
        | _ -> false

    and repeatableStatement loopDepth statement =
        match statement with
        | BoundWhile(condition, body, _) ->
            repeatableGeneration loopDepth condition
            || List.exists (repeatableStatement (loopDepth + 1)) body
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _) -> List.exists (repeatableStatement (loopDepth + 1)) body
        | BoundIf(condition, yes, no, _) ->
            repeatableGeneration loopDepth condition
            || List.exists (repeatableStatement loopDepth) (yes @ no)
        | BoundBlock(body, _) -> List.exists (repeatableStatement loopDepth) body
        | BoundLocalDeclaration _
        | BoundAssignment _
        | BoundExpressionStatement _
        | BoundReturn _
        | BoundUse _
        | BoundFieldAssignment _ ->
            BoundFlow.statementExpressions statement
            |> List.exists (repeatableGeneration loopDepth)
        | BoundBreak _
        | BoundContinue _
        | BoundDefer _ -> false

    // Capture binding and Copy queries have completed eagerly. Scan parameters
    // even when a capture failed, preserving the shared name-set transition;
    // the first capture error still takes precedence over a duplicate parameter.
    let finishCaptureAdmission
        tree
        (seen: HashSet<string>)
        (parameterBindings: (ClosureParameterSyntax * PassingMode * TypeId) option list)
        (captureBindings: Result<ClosureCaptureSyntax * LocalBinding, Diagnostic> list)
        =
        let duplicateParameter =
            parameterBindings
            |> List.choose id
            |> List.tryFind (fun (parameter, _, _) -> not (seen.Add parameter.Name.Text))

        match captureBindings |> List.tryFind Result.isError, duplicateParameter with
        | Some(Error problem), _ -> Error problem
        | _, Some(parameter, _, _) -> Error(diagnostic "SEM011" tree parameter.Range "duplicate closure binding")
        | _ ->
            Ok(
                captureBindings
                |> List.choose (function
                    | Ok value -> Some value
                    | Error _ -> None)
            )

    // Defer rejects lexical control transfer, including nested statement bodies.
    // Value blocks inside the actions' expressions are part of the action.
    let rec private deferTransfersControl statement =
        match statement with
        | ReturnStatement _
        | BreakStatement _
        | ContinueStatement _ -> true
        | _ -> SyntaxParts.statement statement |> List.exists partTransfersControl

    and private partTransfersControl part =
        match part with
        | SyntaxPart.Statement statement -> deferTransfersControl statement
        | SyntaxPart.Expression expression -> SyntaxParts.expression expression |> List.exists partTransfersControl

    // A defer's thunk takes over the outer cleanup identities of its captures;
    // statement-local identities inside the actions are retained.
    let rewriteDefer (demands: IReadOnlyDictionary<LocalId, CaptureDemand>) captureParameters boundActions =
        let outerCleanupIds = demands.Values |> Seq.choose _.Cleanup |> Set.ofSeq

        let transferredCleanup cleanup =
            cleanup
            |> Option.filter (fun cleanupId -> not (outerCleanupIds.Contains cleanupId))

        rewriteCapturedLocals transferredCleanup captureParameters boundActions

    // The driver allocated cleanup/function/body/local IDs and rewrote the actions.
    // Defer keeps its existing non-exported, non-cleanup thunk/header contracts;
    // this builder neither registers the thunk nor infers effects from its body.
    let deferThunk (header: FunctionHeader) (range: TextRange) steps unitType functionId bodyId parameters statements =
        let name = GeneratedNames.name steps

        let thunk =
            { FunctionId = functionId
              BodyId = bodyId
              Name = name
              Exported = false
              CExported = false
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = None
              ConformanceId = None
              HasReceiver = false
              IsCleanup = false
              Pure = false
              NoAlloc = true
              NonBlocking = false
              Infallible = false
              NoPanic = false
              NoTrap = false
              Effects = Set.empty
              Blocking = BlockingUnknown
              ActualExecution = Direct
              PublishedExecution = Direct
              EntersRuntimeHost = false
              Relations = RelationDescriptor.independent
              AccessSummary = AccessSummary.independent
              Parameters = parameters
              TakeFailureDispositions = []
              TakeRetentions = []
              ResultType = unitType
              FailureType = None
              Body =
                { ResultType = unitType
                  FailureType = None
                  Parameters = parameters
                  Statements = statements }
              Origin = range }

        let thunkHeader =
            { header with
                FunctionId = functionId
                BodyId = bodyId
                Name = name
                Exported = false
                OwnerTypeId = None
                ConformanceId = None
                HasReceiver = false
                IsCleanup = false
                ParameterNames = parameters |> List.map _.Name
                ParameterRoles = parameters |> List.map _.Role
                ParameterModes = parameters |> List.map _.Mode
                ParameterTypes = parameters |> List.map _.Type
                ResultType = unitType
                FailureType = None
                DeclaredEffects =
                    { Domains = Set.empty
                      DomainsSpecified = false
                      Blocking = None }
                ExecutionCeiling = Inferred }

        thunk, thunkHeader

    // Conflicts are observed before structural admission, but malformed action
    // shape takes diagnostic precedence. State restoration belongs to the driver.
    // An action dropped because it failed to bind (`actionsFailed`) already reported its
    // root diagnostic; the resulting shorter action list is its cascade, not an empty or
    // malformed defer, so only the spelled shape is judged then.
    let deferProblem
        tree
        range
        (actions: StatementSyntax list)
        (boundActions: BoundStatement list)
        (demands: IReadOnlyDictionary<LocalId, CaptureDemand>)
        actionsFailed
        =
        let conflicting =
            demands.Values
            |> Seq.tryFind (fun demand -> (demand.Mode = Take && demand.Changed) || demand.CleanupConflict)

        if
            actions.IsEmpty
            || (boundActions.Length <> actions.Length && not actionsFailed)
            || List.exists deferTransfersControl actions
        then
            Some(
                diagnostic
                    "SEM154"
                    tree
                    range
                    "defer requires a non-empty synchronous action without return, break, or continue"
            )
        elif conflicting.IsSome then
            Some(diagnostic "SEM154" tree range "one defer capture cannot require both Change and Take authority")
        else
            None
