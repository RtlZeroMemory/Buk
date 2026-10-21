// What this file is:
// The HirFacts read-only inventories.
// What it does:
// Collects body identities, closure fields, call targets and control-exit summaries.
// Why and how:
// Each traversal owns its temporary state and follows the existing child order; facts accept raw HIR without manufacturing proof.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

module internal HirFacts =
    let closureEnvironmentTypes fieldOwner (applicationTemplates: (TypeId * TypeId) list) (bodies: HirBody list) =
        let rec expression (value: HirExpression) =
            let nested = HirExpression.children value |> List.collect expression

            match value.Kind with
            | HirClosedThunk(_, (field, _) :: _, _, _) -> (fieldOwner field |> Option.toList) @ nested
            | _ -> nested

        let rec statements values =
            values
            |> List.collect (function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> expression value
                | HirFieldAssignment(target, value, _) -> expression target @ expression value
                | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
                | HirWhile(condition, body, _) -> expression condition @ statements body
                | HirAwaitFor(body, _)
                | HirLoop(body, _)
                | HirBlock(body, _) -> statements body
                | _ -> [])

        let owners = bodies |> List.collect (_.Statements >> statements) |> Set.ofList

        let environmentTemplates =
            applicationTemplates
            |> List.choose (fun (owner, template) -> if owners.Contains owner then Some template else None)
            |> Set.ofList

        applicationTemplates
        |> List.fold
            (fun known (owner, template) ->
                if environmentTemplates.Contains template then
                    Set.add owner known
                else
                    known)
            owners

    // Every type parameter a generic declaration of the program introduces: function and
    // type templates, conformances, and interfaces with their Self and method parameters.
    // Parameter identities are per declaration, so one set serves the whole program.
    let typeParameters (program: HirProgram) =
        Set.ofList
            [ for template in program.FunctionTemplates do
                  yield! template.Parameters |> List.map _.TypeId
              for template in program.TypeTemplates do
                  yield! template.Parameters |> List.map _.TypeId
              for conformance in program.Conformances do
                  yield! conformance.Parameters |> List.map _.TypeId
              for interface' in program.Interfaces do
                  yield interface'.SelfTypeId
                  yield! interface'.Parameters |> List.map _.TypeId

                  for method' in interface'.Methods do
                      yield! method'.Parameters |> List.map _.TypeId ]

    // The type parameters a `requires T: Copy` bound proves Copy (decision GC4), across the
    // program's function templates and conformances; parameter identities are per declaration.
    let copyBoundTypes (program: HirProgram) =
        Seq.append
            (program.FunctionTemplates
             |> Seq.collect _.Constraints
             |> Seq.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            (program.Conformances
             |> Seq.collect _.Constraints
             |> Seq.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
        |> GenericBounds.copyBoundsOf

    // Exits of the current loop; a nested loop owns its body's exits, while a while
    // condition belongs to the enclosing iteration (SE-W1).
    let rec containsBreakForCurrentLoop statement =
        match statement with
        | HirBreak _ -> true
        | HirContinue _
        | HirDefer _ -> false
        | HirWhile(condition, _, _) -> expressionContainsBreak condition
        | HirLoop _
        | HirAwaitFor _ -> false
        | HirIf _
        | HirBlock _
        | HirLocalDeclaration _
        | HirAssignment _
        | HirExpressionStatement _
        | HirReturn _
        | HirUse _
        | HirFieldAssignment _ -> HirExpression.statementParts statement |> List.exists partContainsBreak

    and private expressionContainsBreak expression =
        HirExpression.parts expression |> List.exists partContainsBreak

    and private partContainsBreak part =
        match part with
        | HirPart.Statement statement -> containsBreakForCurrentLoop statement
        | HirPart.Expression operand -> expressionContainsBreak operand

    let rec expressionStopsWithFacts isNever (expression: HirExpression) =
        if isNever expression.Type then
            true
        else
            match expression.Kind with
            | HirBlockValue(statements, tail) ->
                sequenceDivergesWithFacts isNever statements
                || expressionStopsWithFacts isNever tail
            | HirFail _
            | HirPanic
            | HirTrap -> true
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _)
            | HirIs(operand, _, _, _, _)
            | HirAwait(_, operand) -> expressionStopsWithFacts isNever operand
            | HirBinary(left, (HirAnd | HirOr), _) -> expressionStopsWithFacts isNever left
            | HirBinary(left, _, right) ->
                expressionStopsWithFacts isNever left || expressionStopsWithFacts isNever right
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments, _)
            | HirSumCase(_, _, arguments) -> arguments |> List.exists (expressionStopsWithFacts isNever)
            | HirCallableCall(callable, _, _, arguments) ->
                expressionStopsWithFacts isNever callable
                || (arguments |> List.exists (expressionStopsWithFacts isNever))
            | HirProduct(_, fields) -> fields |> List.exists (snd >> expressionStopsWithFacts isNever)
            | HirFixedArray values -> values |> List.exists (expressionStopsWithFacts isNever)
            | HirFixedArrayRepeat(value, _) -> expressionStopsWithFacts isNever value
            | HirMatch(subject, _, arms, _) ->
                expressionStopsWithFacts isNever subject
                || (arms |> List.forall (fun arm -> expressionStopsWithFacts isNever arm.Value))
            | HirCatch(value, _, handler, _) ->
                expressionStopsWithFacts isNever value
                && expressionStopsWithFacts isNever handler
            | HirAttempt _
            | HirTryResult _ -> false
            | _ -> false

    and statementDivergesWithFacts isNever statement =
        match statement with
        | HirReturn _
        | HirBreak _
        | HirContinue _ -> true
        | HirLocalDeclaration(_, _, value, _)
        | HirAssignment(_, value, _)
        | HirExpressionStatement(value, _) -> expressionStopsWithFacts isNever value
        | HirFieldAssignment(target, value, _) ->
            expressionStopsWithFacts isNever target
            || expressionStopsWithFacts isNever value
        | HirIf(_, whenTrue, whenFalse, _) ->
            sequenceDivergesWithFacts isNever whenTrue
            && sequenceDivergesWithFacts isNever whenFalse
        | HirWhile({ Kind = HirBooleanConstant true }, body, _)
        | HirLoop(body, _) when not (List.exists containsBreakForCurrentLoop body) -> true
        | HirAwaitFor(body, _)
        | HirBlock(body, _) -> sequenceDivergesWithFacts isNever body
        | _ -> false

    and sequenceDivergesWithFacts isNever statements =
        List.exists (statementDivergesWithFacts isNever) statements

    let expressionStops expression =
        expressionStopsWithFacts (fun _ -> false) expression

    let rec conditionCanReturnWithFacts isNever expected (value: HirExpression) =
        match value.Kind with
        | HirBooleanConstant actual -> actual = expected
        | HirUnary(HirNot, operand) -> conditionCanReturnWithFacts isNever (not expected) operand
        | HirBinary(left, HirAnd, right) ->
            if expected then
                conditionCanReturnWithFacts isNever true left
                && conditionCanReturnWithFacts isNever true right
            else
                conditionCanReturnWithFacts isNever false left
                || (conditionCanReturnWithFacts isNever true left
                    && conditionCanReturnWithFacts isNever false right)
        | HirBinary(left, HirOr, right) ->
            if expected then
                conditionCanReturnWithFacts isNever true left
                || (conditionCanReturnWithFacts isNever false left
                    && conditionCanReturnWithFacts isNever true right)
            else
                conditionCanReturnWithFacts isNever false left
                && conditionCanReturnWithFacts isNever false right
        | _ -> not (expressionStopsWithFacts isNever value)

    let conditionCanReturn expected value =
        conditionCanReturnWithFacts (fun _ -> false) expected value

    let rec patternLocals =
        function
        | HirBinding(local, _, _) -> [ local ]
        | HirCasePattern(_, _, payload) -> payload |> List.collect patternLocals
        | HirProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
        | HirAlternativePattern members -> members |> List.tryHead |> Option.map patternLocals |> Option.defaultValue []
        | _ -> []

    // Each non-wildcard node of a pattern as its subject type and path
    // (ExecutionBodyDependencies.PatternProjections); BoundFlow.patternProjectionPaths
    // walks the bound pattern the same way.
    let patternProjectionPaths subjectType pattern =
        let rec paths reversedSteps pattern =
            let here = [ subjectType, List.rev reversedSteps ]

            match pattern with
            | HirWildcard -> []
            | HirBinding _
            | HirScalarPattern _
            | HirBooleanPattern _ -> here
            | HirCasePattern(_, caseId, payload) ->
                here
                @ (payload
                   |> List.indexed
                   |> List.collect (fun (index, child) ->
                       paths (ExecutionPatternStep.CasePayload(caseId, index) :: reversedSteps) child))
            | HirProductPattern(_, fields) ->
                here
                @ (fields
                   |> List.collect (fun (fieldId, child) ->
                       paths (ExecutionPatternStep.ProductField fieldId :: reversedSteps) child))
            | HirAlternativePattern members -> members |> List.collect (paths reversedSteps)

        paths [] pattern

    let rec negatedPatternLocalsInExpression (expression: HirExpression) =
        let nested =
            HirExpression.children expression
            |> List.collect negatedPatternLocalsInExpression

        match expression.Kind with
        | HirIs(_, _, pattern, _, true) -> patternLocals pattern @ nested
        | _ -> nested

    let rec negatedPatternLocalsInStatements statements =
        statements
        |> List.collect (function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirReturn(_, value, _)
            | HirExpressionStatement(value, _) -> negatedPatternLocalsInExpression value
            | HirFieldAssignment(target, value, _) ->
                negatedPatternLocalsInExpression target @ negatedPatternLocalsInExpression value
            | HirIf(condition, yes, no, _) ->
                negatedPatternLocalsInExpression condition
                @ negatedPatternLocalsInStatements yes
                @ negatedPatternLocalsInStatements no
            | HirWhile(condition, body, _) ->
                negatedPatternLocalsInExpression condition
                @ negatedPatternLocalsInStatements body
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> negatedPatternLocalsInStatements body
            | HirUse(_, _, _, value, _) -> negatedPatternLocalsInExpression value
            | _ -> [])

    let statementDiverges statement =
        statementDivergesWithFacts (fun _ -> false) statement

    let sequenceDiverges statements =
        sequenceDivergesWithFacts (fun _ -> false) statements

    let bodyLocals (body: HirBody) =
        let rec pattern =
            function
            | HirBinding(local, _, _) -> [ local ]
            | HirCasePattern(_, _, values) -> values |> List.collect pattern
            | HirProductPattern(_, fields) -> fields |> List.collect (snd >> pattern)
            | HirAlternativePattern members -> members |> List.tryHead |> Option.map pattern |> Option.defaultValue []
            | _ -> []

        // Defining forms name their own locals; every operand, including argument
        // passes and transfers, is reached through the one structural child view.
        let rec expression (value: HirExpression) =
            let nested () =
                HirExpression.children value |> List.collect expression

            match value.Kind with
            | HirLocal local
            | HirScratchAllocator(local, _) -> [ local ]
            | HirBlockValue(body, tail) -> statements body @ expression tail
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                subjectLocal :: resultLocal :: expression subject
                @ (arms
                   |> List.collect (fun arm ->
                       pattern arm.Pattern
                       @ (arm.Condition |> Option.map expression |> Option.defaultValue [])
                       @ expression arm.Value))
            | HirIs(_, subjectLocal, valuePattern, resultLocal, _) ->
                subjectLocal :: resultLocal :: nested () @ pattern valuePattern
            | HirFail(local, _, _, _) -> local :: nested ()
            | HirCatch(_, local, _, resultLocal) -> local :: resultLocal :: nested ()
            | HirAttempt(_, _, _, payloadLocal, resultLocal) -> payloadLocal :: resultLocal :: nested ()
            | HirTryResult(_, _, _, _, _, payloadLocal, _, _) -> payloadLocal :: nested ()
            | _ -> nested ()

        and statements values =
            values
            |> List.collect (function
                | HirLocalDeclaration(local, _, value, _)
                | HirAssignment(local, value, _)
                | HirReturn(local, value, _) -> local :: expression value
                | HirFieldAssignment(target, value, _) -> expression target @ expression value
                | HirExpressionStatement(value, _) -> expression value
                | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
                | HirWhile(condition, nested, _) -> expression condition @ statements nested
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> statements nested
                | HirDefer(_, _, captures, _) -> captures |> List.map (fun (local, _, _, _) -> local)
                | HirUse(_, local, _, value, _) -> local :: expression value
                | _ -> [])

        (body.Parameters |> List.map _.LocalId) @ statements body.Statements
        |> List.distinct

    /// Every expression of a body's statements, each operand included.
    let bodyExpressions (body: HirBody) =
        let rec tree (expression: HirExpression) =
            expression :: (HirExpression.children expression |> List.collect tree)

        let rec statements values =
            values
            |> List.collect (function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> tree value
                | HirFieldAssignment(target, value, _) -> tree target @ tree value
                | HirIf(condition, yes, no, _) -> tree condition @ statements yes @ statements no
                | HirWhile(condition, nested, _) -> tree condition @ statements nested
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> statements nested
                | HirBreak _
                | HirContinue _
                | HirDefer _ -> [])

        statements body.Statements

    /// The locals a source pattern binds: each binding of an `is` or `match` pattern.
    let bodyPatternLocals (body: HirBody) =
        bodyExpressions body
        |> List.collect (fun expression ->
            match expression.Kind with
            | HirIs(_, _, pattern, _, _) -> patternLocals pattern
            | HirMatch(_, _, arms, _) -> arms |> List.collect (fun arm -> patternLocals arm.Pattern)
            | _ -> [])
        |> List.distinct

    /// Source bindings keep token ranges; generated bindings keep enclosing source ranges.
    /// Imported bindings retain the canonical origin for nodes without source.
    let bodyPatternOrigins (body: HirBody) =
        let rec bindings pattern =
            match pattern with
            | HirBinding(local, _, origin) -> [ local, origin ]
            | HirCasePattern(_, _, payload) -> payload |> List.collect bindings
            | HirProductPattern(_, fields) -> fields |> List.collect (snd >> bindings)
            | _ -> []

        bodyExpressions body
        |> List.collect (fun expression ->
            match expression.Kind with
            | HirIs(_, _, pattern, _, _) -> bindings pattern
            | HirMatch(_, _, arms, _) -> arms |> List.collect (fun arm -> bindings arm.Pattern)
            | _ -> [])
        |> List.distinct

    let bodyTypes (body: HirBody) =
        let rec expression (value: HirExpression) =
            let types =
                match value.Kind with
                | HirCall(_, failureType, _, _)
                | HirCallableCall(_, failureType, _, _) -> Option.toList failureType
                | HirInterfaceCall(subject, _, _, failureType, _, _, arguments) ->
                    subject :: Option.toList failureType @ arguments
                | HirInterfaceMethodAddress(subject, _, _, arguments) -> subject :: arguments
                | HirClosedThunk(_, _, resultType, failureType) -> resultType :: Option.toList failureType
                | HirBoxCreate(typeId, _, _)
                | HirSumCase(typeId, _, _)
                | HirOpaquePack(typeId, _)
                | HirErasedPack(typeId, _, _)
                | HirProduct(typeId, _)
                | HirListAdd(_, _, _, typeId, _, _, _)
                | HirSmallListSet(_, _, _, typeId, _, _, _)
                | HirFail(_, _, typeId, _)
                | HirTryResult(_, _, _, _, _, _, typeId, _) -> [ typeId ]
                | HirMatch(_, _, arms, _) -> arms |> List.choose _.Selection
                | _ -> []

            let conversions =
                match HirExpression.failureDisposition value with
                | Some(HirPropagate(HirFailureSetConversion(source, target, members))) ->
                    source :: target :: List.map fst members
                | _ -> []

            value.Type :: types
            @ conversions
            @ (HirExpression.parts value |> List.collect part)

        and statement value =
            let own =
                match value with
                | HirDefer(_, _, captures, _) -> captures |> List.map (fun (_, _, typeId, _) -> typeId)
                | _ -> []

            own @ (HirExpression.statementParts value |> List.collect part)

        and part =
            function
            | HirPart.Expression value -> expression value
            | HirPart.Statement value -> statement value

        let statements values = values |> List.collect statement

        [ yield! body.OwnerTypeId |> Option.toList
          yield! body.Parameters |> List.map _.Type
          yield body.ResultType
          yield! body.FailureType |> Option.toList
          yield! statements body.Statements ]
        |> List.distinct

    let bodyClosureFields (body: HirBody) =
        let rec expression (value: HirExpression) =
            let fields =
                match value.Kind with
                | HirClosedThunk(_, captures, _, _) -> captures |> List.map fst
                | _ -> []

            fields @ (HirExpression.children value |> List.collect expression)

        let rec statement =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> expression value
            | HirFieldAssignment(target, value, _) -> expression target @ expression value
            | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
            | HirWhile(condition, nested, _) -> expression condition @ statements nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> statements nested
            | _ -> []

        and statements values = values |> List.collect statement

        statements body.Statements |> List.distinct

    let bodyCallTargets (body: HirBody) =
        let rec expression (value: HirExpression) =
            let targets =
                match value.Kind with
                | HirFunctionAddress target
                | HirCall(target, _, _, _)
                | HirStructuredCallbackScope(target, _)
                | HirClosedThunk(target, _, _, _)
                | HirUnary(HirRetainedCallbackFinish target, _)
                | HirUnary(HirProcessArgumentCount target, _)
                | HirUnary(HirProcessArgument target, _)
                | HirBinary(_,
                            (HirRetainedCallbackStart target | HirScopeSpawn target | HirStructuredChildStart target),
                            _) -> [ target ]
                | _ -> []

            targets
            @ HirExpression.conversionTargets value
            @ (HirExpression.parts value |> List.collect part)

        // Defer and use cleanup targets anywhere, including inside value blocks.
        and statement value =
            let own =
                match value with
                | HirDefer(_, target, _, _) -> [ target ]
                | HirUse(_, _, target, _, _) -> target |> CleanupTarget.functionId |> Option.toList
                | _ -> []

            own @ (HirExpression.statementParts value |> List.collect part)

        and part =
            function
            | HirPart.Expression value -> expression value
            | HirPart.Statement value -> statement value

        body.Statements |> List.collect statement |> List.distinct

    let executionDependencies (body: HirBody) =
        let values = bodyExpressions body

        let calls =
            values
            |> List.choose (fun value ->
                match value.Kind with
                | HirCall(target, _, _, _) -> Some(ExecutionCall.Ordinary target)
                | HirInterfaceCall(subject, interfaceId, slot, _, _, _, arguments) ->
                    Some(ExecutionCall.Interface(subject, interfaceId, arguments, slot))
                | _ -> None)

        let addresses =
            values
            |> List.choose (fun value ->
                match value.Kind with
                // Failure conversions (direct From and set member plans) reach
                // Demands through bodyCallTargets' single conversion walker.
                | HirClosedThunk(target, _, _, _) -> Some(ExecutionCall.Ordinary target)
                | HirInterfaceMethodAddress(subject, interfaceId, slot, arguments) ->
                    Some(ExecutionCall.Interface(subject, interfaceId, arguments, slot))
                | _ -> None)

        let hostEntry = body.ConcurrencyPrimitive = Some RuntimeHostEntry

        { Calls = if hostEntry then [] else calls |> List.distinct
          Demands =
            calls @ addresses @ (bodyCallTargets body |> List.map ExecutionCall.Ordinary)
            |> List.distinct
          CallableTypes =
            if hostEntry then
                []
            else
                values
                |> List.choose (fun value ->
                    match value.Kind with
                    | HirCallableCall(callable, _, _, _) -> Some callable.Type
                    | _ -> None)
                |> List.distinct
          Types = bodyTypes body
          PatternProjections =
            values
            |> List.collect (fun value ->
                match value.Kind with
                | HirIs(subject, _, pattern, _, _) -> patternProjectionPaths subject.Type pattern
                | HirMatch(subject, _, arms, _) ->
                    arms
                    |> List.collect (fun arm -> patternProjectionPaths subject.Type arm.Pattern)
                | _ -> [])
            |> List.distinct
          Intrinsic =
            if hostEntry then
                Direct
            else
                body.CompilerPrimitive
                |> Option.map CompilerPrimitive.execution
                |> Option.defaultValue Direct
          EntersRuntimeHost = hostEntry }


    // Each direct call and closed thunk with its source range, for anchoring a demand
    // that a body starts.
    let bodyCallSites (body: HirBody) =
        let rec expression (value: HirExpression) =
            let own =
                match value.Kind with
                | HirCall(target, _, _, _)
                | HirClosedThunk(target, _, _, _) -> [ target, value.Origin ]
                | _ -> []

            own @ (HirExpression.children value |> List.collect expression)

        let rec statement =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> expression value
            | HirFieldAssignment(target, value, _) -> expression target @ expression value
            | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
            | HirWhile(condition, body, _) -> expression condition @ statements body
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> statements body
            | _ -> []

        and statements values = values |> List.collect statement

        statements body.Statements

    // Source-free generic demand includes direct policy addresses as well as calls.
    let bodyInterfaceCalls (body: HirBody) =
        let rec expression (value: HirExpression) =
            let calls =
                match value.Kind with
                | HirInterfaceMethodAddress(subject, interfaceId, slot, interfaceArguments)
                | HirInterfaceCall(subject, interfaceId, slot, _, _, _, interfaceArguments) ->
                    [ subject, interfaceId, interfaceArguments, slot ]
                | _ -> []

            calls @ (HirExpression.children value |> List.collect expression)

        let rec statement =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> expression value
            | HirFieldAssignment(target, value, _) -> expression target @ expression value
            | HirIf(condition, yes, no, _) -> expression condition @ statements yes @ statements no
            | HirWhile(condition, nested, _) -> expression condition @ statements nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> statements nested
            | _ -> []

        and statements values = values |> List.collect statement

        statements body.Statements |> List.distinct

    // A generic interface method is called through a specialized application
    // of its slot. The application is the same method: every exit, effect and
    // blocking fact of the call reads the slot's declared contract.
    let interfaceSlotMethod
        (functionApplications: Map<FunctionId, HirFunctionApplication>)
        (interfaceMethods: Map<FunctionId, 'Method>)
        slot
        =
        match Map.tryFind slot interfaceMethods with
        | Some method' -> Some method'
        | None ->
            Map.tryFind slot functionApplications
            |> Option.bind (fun application -> Map.tryFind application.TemplateFunctionId interfaceMethods)

    let exitFacts (program: HirProgram) =
        let typeDefinitions =
            program.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let applications =
            program.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
            |> Map.ofList

        let interfaceTargets =
            program.Conformances
            |> List.collect _.MethodBindings
            |> List.groupBy _.Slot
            |> List.map (fun (slot, targets) -> slot, targets |> List.map _.Target)
            |> Map.ofList

        let arrayLength typeId =
            program.FixedArrays
            |> List.tryFind (fun array -> array.TypeId = typeId)
            |> Option.bind (fun array -> ConstantExtent.tryValue array.Length)

        // A primitive operation's own panic and trap come from the canonical table (BA4).
        let primitiveFacts kind =
            match HirOperation.expressionEffect arrayLength kind with
            | Some effect -> PrimitiveEffect.mayPanic effect, PrimitiveEffect.mayTrap effect
            | None -> false, false

        let rec expressionFacts (expression: HirExpression) =
            let many values =
                values
                |> List.map expressionFacts
                |> List.fold
                    (fun (panic, trap, calls) (nextPanic, nextTrap, nextCalls) ->
                        panic || nextPanic, trap || nextTrap, calls @ nextCalls)
                    (false, false, [])

            match expression.Kind with
            | HirBlockValue(statements, tail) ->
                let firstPanic, firstTrap, firstCalls = sequenceFacts statements
                let tailPanic, tailTrap, tailCalls = expressionFacts tail
                firstPanic || tailPanic, firstTrap || tailTrap, firstCalls @ tailCalls
            | HirPanic -> true, false, []
            | HirScratchAllocator _ ->
                let panic, trap = primitiveFacts expression.Kind
                panic, trap, []
            | HirTrap -> false, true, []
            | HirListAdd(_, receiver, value, _, _, _, failure) ->
                let panic, trap, calls = many [ receiver; value ]
                let ownPanic, ownTrap = primitiveFacts expression.Kind

                let calls =
                    match failure with
                    | HirPropagate conversion -> HirFailureConversion.targets conversion @ calls
                    | _ -> calls

                panic || ownPanic, trap || ownTrap, calls
            | HirCall(target, _, failure, arguments) ->
                let panic, trap, calls = many arguments

                let targets =
                    match Map.tryFind target applications with
                    | Some template -> [ target; template ]
                    | None -> [ target ]

                let conversions =
                    match failure with
                    | Some(HirPropagate conversion) -> HirFailureConversion.targets conversion
                    | _ -> []

                panic, trap, targets @ conversions @ calls
            | HirInterfaceCall(_, _, slot, _, failure, arguments, _) ->
                let panic, trap, calls = many arguments

                let conversions =
                    match failure with
                    | Some(HirPropagate conversion) -> HirFailureConversion.targets conversion
                    | _ -> []

                // A generic method call names a specialized application of
                // the slot; the conformance bindings belong to the slot itself.
                let slot = Map.tryFind slot applications |> Option.defaultValue slot

                panic,
                trap,
                (Map.tryFind slot interfaceTargets |> Option.defaultValue [])
                @ conversions
                @ calls
            | HirCallableCall(callable, _, failure, arguments) ->
                let panic, trap, calls = many (callable :: arguments)

                let contract =
                    match Map.tryFind callable.Type typeDefinitions with
                    | Some { Kind = HirCallable contract } -> Some contract
                    | _ -> None

                let conversions =
                    match failure with
                    | Some(HirPropagate conversion) -> HirFailureConversion.targets conversion
                    | _ -> []

                panic || (contract |> Option.exists (fun value -> not value.NoPanic)),
                trap || (contract |> Option.exists (fun value -> not value.NoTrap)),
                conversions @ calls
            | HirUnary(_, value) ->
                let panic, trap, calls = expressionFacts value
                let ownPanic, ownTrap = primitiveFacts expression.Kind
                panic || ownPanic, trap || ownTrap, calls
            | HirTransfer(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirField(value, _)
            | HirIs(value, _, _, _, _)
            | HirAttempt(value, _, _, _, _)
            | HirAwait(_, value) -> expressionFacts value
            | HirFail(_, value, _, failure)
            | HirTryResult(value, _, _, _, _, _, _, failure) ->
                let panic, trap, calls = expressionFacts value

                match failure with
                | HirPropagate conversion -> panic, trap, HirFailureConversion.targets conversion @ calls
                | _ -> panic, trap, calls
            | HirBinary(left, _, right) ->
                let panic, trap, calls = many [ left; right ]
                let ownPanic, ownTrap = primitiveFacts expression.Kind
                panic || ownPanic, trap || ownTrap, calls
            | HirBoxCreate(_, _, values) -> many values
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> expressionFacts value
            | HirSumCase(_, _, values) -> many values
            | HirMatch(subject, _, arms, _) ->
                subject
                :: (arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                |> many
            | HirCatch(value, _, handler, _) -> many [ value; handler ]
            | _ -> false, false, []

        and statementFacts (statement: HirStatement) =
            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> expressionFacts value
            | HirFieldAssignment(target, value, _) ->
                let firstPanic, firstTrap, firstCalls = expressionFacts target
                let secondPanic, secondTrap, secondCalls = expressionFacts value
                firstPanic || secondPanic, firstTrap || secondTrap, firstCalls @ secondCalls
            | HirIf(condition, yes, no, _) ->
                sequenceFacts (HirExpressionStatement(condition, condition.Origin) :: yes @ no)
            | HirWhile(condition, body, _) ->
                sequenceFacts (HirExpressionStatement(condition, condition.Origin) :: body)
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> sequenceFacts body
            | HirUse(_, _, _, value, _) -> expressionFacts value
            | _ -> false, false, []

        and sequenceFacts (statements: HirStatement list) =
            statements
            |> List.map statementFacts
            |> List.fold
                (fun (panic, trap, calls) (nextPanic, nextTrap, nextCalls) ->
                    panic || nextPanic, trap || nextTrap, calls @ nextCalls)
                (false, false, [])

        let bodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let facts =
            bodies
            |> List.map (fun body -> body.FunctionId, sequenceFacts body.Statements)
            |> Map.ofList

        let close (seed: Set<FunctionId>) fact =
            let mutable functions = seed
            let mutable changed = true

            while changed do
                let aliases =
                    program.FunctionApplications
                    |> List.fold
                        (fun (state: Set<FunctionId>) application ->
                            if state.Contains application.TemplateFunctionId then
                                Set.add application.FunctionId state
                            elif state.Contains application.FunctionId then
                                Set.add application.TemplateFunctionId state
                            else
                                state)
                        functions

                let next =
                    facts
                    |> Map.fold
                        (fun state functionId value ->
                            let direct, calls = fact value

                            if direct || calls |> List.exists functions.Contains then
                                Set.add functionId state
                            else
                                state)
                        aliases

                changed <- next <> functions
                functions <- next

            functions

        let panic =
            program.ImportedFunctions
            |> List.choose (fun function' ->
                if function'.MayPanic then
                    Some function'.FunctionId
                else
                    None)
            |> Set.ofList
            |> fun seed -> close seed (fun (direct, _, calls) -> direct, calls)

        let trap =
            program.ImportedFunctions
            |> List.choose (fun function' ->
                if function'.MayTrap then
                    Some function'.FunctionId
                else
                    None)
            |> Set.ofList
            |> fun seed -> close seed (fun (_, direct, calls) -> direct, calls)

        panic, trap
