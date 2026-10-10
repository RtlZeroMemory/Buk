// What this file is:
// The HirCallSummaries owner of HIR's four call summaries: infallibility, effect safety
// (pure/noalloc), non-blocking and exit safety (no_panic/no_trap).
// What it does:
// States each summary's local rule once, as a walker over one body that asks a callee
// predicate about every function it calls. Checks the binder's published claims with those
// walkers (Production), and, for the Paranoid and Shadow comparison only, re-solves every
// summary as the greatest fixed point the claims must agree with (PERF-VERIFY-001 T3.9, R11).
// Why and how:
// FunctionSummaries solves these summaries once and publishes them on every function
// (Infallible, Pure, NoAlloc, NonBlocking, NoPanic, NoTrap). A claim holds when the body's own
// operations satisfy the rule and every callee it relies on holds its claim too: the answer is
// the greatest fixed point over the claimed subgraph, resolved on demand one region at a time
// (an iterative walk that collects relied-on callees, then backward failure propagation), so
// each body is walked at most once per contract and no application is substituted. A claim
// that holds is a post-fixed point of the local rule and therefore contained in the solved
// fixed point; the claims route never accepts what the solver rejects. Applications answer
// with their template's body (the same statements and claims); imported functions, interface
// slots and callable contracts answer with their declared contracts, as the walkers read them.
// Queries are made where their answer can decide an outcome; the interface slot-ceiling queries
// of analyzeCalls' invalidInterfaceMetadata are evaluated eagerly, before the outcome chain, so
// an earlier rejection can make them irrelevant. A difference found there is still a real
// disagreement between a checked claim and its solved summary.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

/// How HIR verification admits call contracts (PERF-VERIFY-001 T3.9, ruling R11).
[<RequireQualifiedAccess>]
type HirContractCheck =
    /// Production: the binder's published claims are checked against each body and its callees' claims.
    | PublishedClaims
    /// Paranoid: claims are checked and every queried summary is re-solved; a difference is invariant HIR088.
    | ResolvedComparison
    /// Shadow: as ResolvedComparison, but each difference is returned as data with Production's outcome.
    | ResolvedReport

/// One queried call contract whose checked claim differs from the re-solved summary.
type HirContractDifference =
    {
        /// `module.name` of the function whose contract was queried.
        Function: string
        /// The function's source range in its module; none for a contract without a body.
        Origin: TextRange option
        /// The queried contract: infallible, pure, noalloc, nonblocking, no_panic, no_trap or exit.
        Contract: string
        /// The checked claim's answer.
        Claimed: bool
        /// The re-solved summary's answer.
        Solved: bool
    }

/// The leaf facts the four walkers read at interface slots, callables and primitive operations.
type internal HirCallLeaves =
    { FixedArrays: Map<TypeId, HirFixedArray>
      FunctionApplicationsById: Map<FunctionId, HirFunctionApplication>
      InterfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>
      TypeDefinitions: Map<TypeId, HirTypeDefinition> }

/// What a call target resolves to: a body with statements and claims, or a declared contract.
type internal HirCallTarget =
    /// A body or an application's template body; the key is `false, id` or `true, templateId`.
    | SummaryBody of key: (bool * FunctionId) * body: HirBody
    /// An imported function (directly or through an application's template), or nothing.
    | SummaryContract of imported: HirImportedFunction option

[<RequireQualifiedAccess>]
type internal HirCallContract =
    | Infallible
    | NoAlloc
    | Pure
    | NonBlocking
    | NoPanic
    | NoTrap

module internal HirCallSummaries =
    // Transitive infallibility, one of the cleanup-action conditions (BA4): no `fails`
    // contract, no `fail`, and every callee, callable, interface slot and nested cleanup action
    // infallible. The mirror of FunctionSummaries.infallibleCore.
    let infallibleWalk (callee: FunctionId -> bool) (body: HirBody) =
        let rec expressionSafe (expression: HirExpression) =
            let many values = values |> List.forall expressionSafe

            match expression.Kind with
            | HirBlockValue(statements, tail) -> List.forall statementSafe statements && expressionSafe tail
            | HirFail _ -> false
            | HirInterfaceCall(_, _, _, failure, _, arguments, _) -> many arguments && failure.IsNone
            | HirCall(target, _, _, arguments) -> many arguments && callee target
            | HirCallableCall(callable, failureType, _, arguments) ->
                failureType.IsNone && expressionSafe callable && many arguments
            | HirAtomicOperation(_, _, arguments)
            | HirFloatOperation(_, arguments)
            | HirIntegerNamed(_, arguments)
            | HirBoxCreate(_, _, arguments) -> many arguments
            | HirTransfer(_, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _)
            | HirUnary(_, nested) -> expressionSafe nested
            | HirBinary(left, _, right) -> expressionSafe left && expressionSafe right
            | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> expressionSafe value
            | HirSumCase(_, _, values) -> many values
            | HirMatch(subject, _, arms, _) ->
                expressionSafe subject
                && (arms
                    |> List.forall (fun arm ->
                        arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
            | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _)
            | HirAwait(_, value) -> expressionSafe value
            | _ -> true

        and statementSafe (statement: HirStatement) =
            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> expressionSafe value
            | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
            | HirIf(condition, yes, no, _) ->
                expressionSafe condition
                && List.forall statementSafe yes
                && List.forall statementSafe no
            | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> List.forall statementSafe nested
            | HirDefer(_, target, _, _) -> callee target
            | HirUse(_, _, target, value, _) ->
                expressionSafe value
                && (target |> CleanupTarget.functionId |> Option.forall callee)
            | _ -> true

        body.FailureType.IsNone && List.forall statementSafe body.Statements

    // Exit safety: no Panic (requireNoPanic) and/or no Trap (requireNoTrap) on any path. A
    // primitive operation's panic and trap come from the canonical PrimitiveEffect table (BA4);
    // the binder's Panic edges (MP1) and HIR046 read this rule through the published NoPanic.
    // The mirror of FunctionSummaries.bodyExitSafeCore.
    let exitSafeWalk (leaves: HirCallLeaves) requireNoPanic requireNoTrap (callee: FunctionId -> bool) (body: HirBody) =
        let primitiveSafe kind =
            match
                HirOperation.expressionEffect
                    (fun typeId ->
                        Map.tryFind typeId leaves.FixedArrays
                        |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                    kind
            with
            | Some effect ->
                (not requireNoPanic || not (PrimitiveEffect.mayPanic effect))
                && (not requireNoTrap || not (PrimitiveEffect.mayTrap effect))
            | None -> true

        let rec expressionSafe (expression: HirExpression) =
            let many values = values |> List.forall expressionSafe

            match expression.Kind with
            | HirBlockValue(statements, tail) -> List.forall statementSafe statements && expressionSafe tail
            | HirPanic -> not requireNoPanic
            | HirTrap -> not requireNoTrap
            | HirCall(target, _, _, arguments) -> many arguments && callee target
            | HirAtomicOperation(_, _, arguments)
            | HirFloatOperation(_, arguments)
            | HirIntegerNamed(_, arguments) -> many arguments
            | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                many arguments
                && (HirFacts.interfaceSlotMethod leaves.FunctionApplicationsById leaves.InterfaceMethods slot
                    |> Option.exists (fun (_, _, method') ->
                        (not requireNoPanic || method'.NoPanic) && (not requireNoTrap || method'.NoTrap)))
            | HirCallableCall(callable, _, _, arguments) ->
                many (callable :: arguments)
                && (Map.tryFind callable.Type leaves.TypeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirCallable contract ->
                            (not requireNoPanic || contract.NoPanic)
                            && (not requireNoTrap || contract.NoTrap)
                        | _ -> false))
            | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
            | HirScratchAllocator _ -> primitiveSafe expression.Kind
            | HirBoxCreate(_, _, arguments)
            | HirSumCase(_, _, arguments)
            | HirFixedArray arguments -> many arguments
            | HirListReserve(receiver, capacity, _) -> expressionSafe receiver && expressionSafe capacity
            | HirListAdd(_, receiver, value, _, _, _, _) ->
                primitiveSafe expression.Kind && expressionSafe receiver && expressionSafe value
            | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                expressionSafe receiver && expressionSafe index && expressionSafe value
            | HirTransfer(_, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _)
            | HirFail(_, nested, _, _)
            | HirAttempt(nested, _, _, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _)
            | HirAwait(_, nested) -> expressionSafe nested
            | HirUnary(_, nested) -> primitiveSafe expression.Kind && expressionSafe nested
            | HirBinary(left, _, right) -> primitiveSafe expression.Kind && expressionSafe left && expressionSafe right
            | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
            | HirFixedArrayRepeat(value, _) -> expressionSafe value
            | HirMatch(subject, _, arms, _) ->
                expressionSafe subject
                && (arms
                    |> List.forall (fun arm ->
                        arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
            | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
            | _ -> true

        and statementSafe =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> expressionSafe value
            | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
            | HirIf(condition, yes, no, _) ->
                expressionSafe condition
                && List.forall statementSafe yes
                && List.forall statementSafe no
            | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> List.forall statementSafe nested
            | HirDefer(_, target, _, _) -> callee target
            | HirUse(_, _, target, value, _) ->
                expressionSafe value
                && (target |> CleanupTarget.functionId |> Option.forall callee)
            | _ -> true

        List.forall statementSafe body.Statements

    // Non-blocking: no blocking operation, callee, slot, callable or cleanup action on any path.
    let nonBlockingWalk (leaves: HirCallLeaves) (callee: FunctionId -> bool) (body: HirBody) =
        let rec expressionSafe (expression: HirExpression) =
            let many values = values |> List.forall expressionSafe

            match expression.Kind with
            | HirBlockValue(statements, tail) -> List.forall statementSafe statements && expressionSafe tail
            | HirCall(target, _, _, arguments) -> many arguments && callee target
            | HirAtomicOperation _ -> false
            | HirFloatOperation(_, arguments)
            | HirIntegerNamed(_, arguments) -> many arguments
            | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                many arguments
                && (HirFacts.interfaceSlotMethod leaves.FunctionApplicationsById leaves.InterfaceMethods slot
                    |> Option.exists (fun (_, _, method') -> method'.NonBlocking))
            | HirCallableCall(callable, _, _, arguments) ->
                many (callable :: arguments)
                && (Map.tryFind callable.Type leaves.TypeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirCallable contract -> contract.NonBlocking
                        | _ -> false))
            | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
            | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                       _) -> false
            | HirUnary(HirRetainedCallbackFinish _, _) -> false
            | HirBoxCreate(_, _, arguments)
            | HirSumCase(_, _, arguments)
            | HirFixedArray arguments -> many arguments
            | HirListReserve(receiver, capacity, _) -> expressionSafe receiver && expressionSafe capacity
            | HirListAdd(_, receiver, value, _, _, _, _) -> expressionSafe receiver && expressionSafe value
            | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                expressionSafe receiver && expressionSafe index && expressionSafe value
            | HirTransfer(_, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _)
            | HirFail(_, nested, _, _)
            | HirAttempt(nested, _, _, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _)
            | HirAwait(_, nested)
            | HirFixedArrayRepeat(nested, _) -> expressionSafe nested
            | HirBinary(left, _, right)
            | HirCatch(left, _, right, _) -> expressionSafe left && expressionSafe right
            | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
            | HirMatch(subject, _, arms, _) ->
                expressionSafe subject
                && (arms
                    |> List.forall (fun arm ->
                        arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
            | _ -> true

        and statementSafe =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> expressionSafe value
            | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
            | HirIf(condition, yes, no, _) ->
                expressionSafe condition
                && List.forall statementSafe yes
                && List.forall statementSafe no
            | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> List.forall statementSafe nested
            | HirDefer(_, target, _, _) -> callee target
            | HirUse(_, _, target, value, _) ->
                expressionSafe value
                && (match target with
                    | StaticCleanupTarget target -> callee target
                    | CallableEnvironmentCleanupTarget _ -> false)
            | _ -> true

        List.forall statementSafe body.Statements

    // Effect safety: noalloc, and pure when requirePure. The mirror of FunctionSummaries.effectSafeCore.
    let effectSafeWalk (leaves: HirCallLeaves) requirePure (callee: FunctionId -> bool) (body: HirBody) =
        let rec expressionSafe (expression: HirExpression) =
            let many values = values |> List.forall expressionSafe

            match expression.Kind with
            | HirBlockValue(statements, tail) -> List.forall statementSafe statements && expressionSafe tail
            | HirBoxCreate _ -> false
            | HirCall(target, _, _, arguments) -> many arguments && callee target
            | HirAtomicOperation(_, _, arguments) -> many arguments && not requirePure
            | HirFloatOperation(_, arguments)
            | HirIntegerNamed(_, arguments) -> many arguments
            | HirCallableCall(callable, _, _, arguments) ->
                many (callable :: arguments)
                && not requirePure
                && (Map.tryFind callable.Type leaves.TypeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirCallable contract -> contract.NoAlloc
                        | _ -> false))
            | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
            | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                many arguments
                && (HirFacts.interfaceSlotMethod leaves.FunctionApplicationsById leaves.InterfaceMethods slot
                    |> Option.exists (fun (_, _, method') -> method'.NoAlloc && (not requirePure || method'.Pure)))
            | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                       nested) -> expressionSafe nested && not requirePure
            | HirTransfer(_, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _)
            | HirFail(_, nested, _, _)
            | HirAttempt(nested, _, _, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _) -> expressionSafe nested
            | HirBinary(left, _, right) -> expressionSafe left && expressionSafe right
            | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> expressionSafe value
            | HirSumCase(_, _, values) -> many values
            | HirMatch(subject, _, arms, _) ->
                expressionSafe subject
                && (arms
                    |> List.forall (fun arm ->
                        arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
            | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
            | _ -> true

        and statementSafe =
            function
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> expressionSafe value
            | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
            | HirIf(condition, yes, no, _) ->
                expressionSafe condition
                && List.forall statementSafe yes
                && List.forall statementSafe no
            | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> List.forall statementSafe nested
            | HirDefer(_, target, _, _) -> callee target
            | HirUse(_, _, target, value, _) ->
                expressionSafe value
                && (match target with
                    | StaticCleanupTarget target -> callee target
                    | CallableEnvironmentCleanupTarget _ -> not requirePure)
            | _ -> true

        List.forall statementSafe body.Statements

    let walk (leaves: HirCallLeaves) contract callee body =
        match contract with
        | HirCallContract.Infallible -> infallibleWalk callee body
        | HirCallContract.NoAlloc -> effectSafeWalk leaves false callee body
        | HirCallContract.Pure -> effectSafeWalk leaves true callee body
        | HirCallContract.NonBlocking -> nonBlockingWalk leaves callee body
        | HirCallContract.NoPanic -> exitSafeWalk leaves true false callee body
        | HirCallContract.NoTrap -> exitSafeWalk leaves false true callee body

    // The claim a body publishes (FunctionSummaries.finalizeFunction; capsule bodies take the
    // projected contract, the facts the importing binder reads).
    let bodyClaim contract (body: HirBody) =
        match contract with
        | HirCallContract.Infallible -> body.Infallible
        | HirCallContract.NoAlloc -> body.NoAlloc
        | HirCallContract.Pure -> body.Pure
        | HirCallContract.NonBlocking -> body.NonBlocking
        | HirCallContract.NoPanic -> body.NoPanic
        | HirCallContract.NoTrap -> body.NoTrap

    // An imported function's declared contract, as the walkers read it when a target has no body.
    let importedHolds contract (imported: HirImportedFunction option) =
        imported
        |> Option.exists (fun imported ->
            match contract with
            | HirCallContract.Infallible -> imported.FailureType.IsNone
            | HirCallContract.NoAlloc -> imported.NoAlloc
            | HirCallContract.Pure -> imported.NoAlloc && imported.Pure
            | HirCallContract.NonBlocking -> imported.NonBlocking
            | HirCallContract.NoPanic -> not imported.MayPanic
            | HirCallContract.NoTrap -> not imported.MayTrap)

    let contractIndex contract =
        match contract with
        | HirCallContract.Infallible -> 0
        | HirCallContract.NoAlloc -> 1
        | HirCallContract.Pure -> 2
        | HirCallContract.NonBlocking -> 3
        | HirCallContract.NoPanic -> 4
        | HirCallContract.NoTrap -> 5

    // A call target's summary body: the body itself, or an application's template body (the
    // statements and claims an application's effective body keeps; no substitution). A target
    // without one answers with its imported contract, exactly where effectiveBody had none.
    let target
        (bodiesById: Map<FunctionId, HirBody>)
        (applicationTemplates: Map<FunctionId, HirFunctionTemplate>)
        (functionApplicationsById: Map<FunctionId, HirFunctionApplication>)
        (importedFunctionsById: Map<FunctionId, HirImportedFunction>)
        functionId
        =
        match Map.tryFind functionId bodiesById with
        | Some body -> SummaryBody((false, functionId), body)
        | None ->
            let application = Map.tryFind functionId functionApplicationsById

            let template =
                application
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateFunctionId applicationTemplates
                    |> Option.filter (fun template -> template.Parameters.Length = application.Arguments.Length))

            match application, template with
            | Some application, Some template -> SummaryBody((true, application.TemplateFunctionId), template.Body)
            | _ ->
                let importedId =
                    application |> Option.map _.TemplateFunctionId |> Option.defaultValue functionId

                SummaryContract(Map.tryFind importedId importedFunctionsById)

    // A callee's published effect facts: its summary body's declared facts (an application's
    // are its template's), else the application's own, else the imported contract's.
    let functionEffectFacts
        (resolve: FunctionId -> HirCallTarget)
        (functionApplicationsById: Map<FunctionId, HirFunctionApplication>)
        functionId
        =
        match resolve functionId with
        | SummaryBody(_, body) ->
            { Domains = body.Effects
              Blocking = body.Blocking }
        | SummaryContract imported ->
            Map.tryFind functionId functionApplicationsById
            |> Option.map (fun application ->
                { Domains = application.Effects
                  Blocking = application.Blocking })
            |> Option.orElseWith (fun () ->
                imported
                |> Option.map (fun imported ->
                    { Domains = imported.Effects
                      Blocking = imported.Blocking }))
            |> Option.defaultValue EffectFacts.unknown

    // A body's actual effect facts from its own operations and its callees' published facts
    // (no fixed point: effects were already checked this way before T3.9).
    let bodyEffectFacts (resolve: FunctionId -> HirCallTarget) (leaves: HirCallLeaves) functionId =
        let functionEffectFacts =
            functionEffectFacts resolve leaves.FunctionApplicationsById

        match resolve functionId with
        | SummaryContract _ -> functionEffectFacts functionId
        | SummaryBody(_, body) ->
            let many values =
                values |> List.fold EffectFacts.join EffectFacts.none

            let thread blocking =
                { Domains = Set.singleton EffectDomain.Thread
                  Blocking = blocking }

            let rec expressionFacts (expression: HirExpression) =
                let nested values =
                    values |> List.map expressionFacts |> many

                match expression.Kind with
                | HirBlockValue(statements, tail) ->
                    many ((statements |> List.map statementFacts) @ [ expressionFacts tail ])
                | HirCall(target, _, _, arguments) -> EffectFacts.join (nested arguments) (functionEffectFacts target)
                | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                    let contract =
                        HirFacts.interfaceSlotMethod leaves.FunctionApplicationsById leaves.InterfaceMethods slot
                        |> Option.map (fun (_, _, method') ->
                            { Domains = method'.Effects
                              Blocking = method'.Blocking })
                        |> Option.defaultValue EffectFacts.unknown

                    EffectFacts.join (nested arguments) contract
                | HirCallableCall(callable, _, _, arguments) ->
                    let contract =
                        Map.tryFind callable.Type leaves.TypeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirCallable contract ->
                                Some
                                    { Domains = contract.Effects
                                      Blocking = contract.Blocking }
                            | _ -> None)
                        |> Option.defaultValue EffectFacts.unknown

                    EffectFacts.join (nested (callable :: arguments)) contract
                | HirBinary(storage, HirRetainedCallbackStart _, value) ->
                    EffectFacts.join (nested [ storage; value ]) (thread BlockingPolicy.NonBlocking)
                | HirUnary(HirRetainedCallbackFinish _, value) ->
                    EffectFacts.join (expressionFacts value) (thread BlockingPolicy.Blocking)
                | HirBinary(left, HirStructuredChildStart _, right) ->
                    EffectFacts.join (nested [ left; right ]) (thread BlockingPolicy.NonBlocking)
                | HirStructuredCallbackScope(_, arguments) ->
                    EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                | HirAtomicOperation(_, _, arguments) ->
                    EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                | HirFloatOperation(_, arguments)
                | HirIntegerNamed(_, arguments) -> nested arguments
                | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                           value) ->
                    EffectFacts.join
                        (expressionFacts value)
                        { Domains = Set.empty
                          Blocking = BlockingPolicy.Blocking }
                | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> nested
                | HirBoxCreate(_, _, arguments)
                | HirSumCase(_, _, arguments)
                | HirFixedArray arguments -> nested arguments
                | HirListReserve(receiver, capacity, _) -> nested [ receiver; capacity ]
                | HirListAdd(_, receiver, value, _, _, _, _) -> nested [ receiver; value ]
                | HirSmallListSet(receiver, index, value, _, _, _, _) -> nested [ receiver; index; value ]
                | HirTransfer(_, _, value)
                | HirOpaquePack(_, value)
                | HirErasedPack(_, _, value)
                | HirPass(_, _, _, _, value)
                | HirUnary(_, value)
                | HirField(value, _)
                | HirIs(value, _, _, _, _)
                | HirFail(_, value, _, _)
                | HirAttempt(value, _, _, _, _)
                | HirTryResult(value, _, _, _, _, _, _, _)
                | HirAwait(_, value)
                | HirFixedArrayRepeat(value, _) -> expressionFacts value
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> nested [ left; right ]
                | HirProduct(_, fields) -> fields |> List.map snd |> nested
                | HirMatch(subject, _, arms, _) ->
                    subject
                    :: (arms
                        |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                    |> nested
                | _ -> EffectFacts.none

            and statementFacts =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _) -> expressionFacts value
                | HirFieldAssignment(target, value, _) -> many [ expressionFacts target; expressionFacts value ]
                | HirIf(condition, yes, no, _) ->
                    many
                        [ expressionFacts condition
                          yes |> List.map statementFacts |> many
                          no |> List.map statementFacts |> many ]
                | HirWhile(condition, nested, _) ->
                    many [ expressionFacts condition; nested |> List.map statementFacts |> many ]
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> nested |> List.map statementFacts |> many
                | HirDefer(_, target, _, _) -> functionEffectFacts target
                | HirUse(_, _, target, value, _) ->
                    target
                    |> CleanupTarget.functionId
                    |> Option.map functionEffectFacts
                    |> Option.defaultValue
                        { Domains = Set.empty
                          Blocking = BlockingPolicy.Blocking }
                    |> EffectFacts.join (expressionFacts value)
                | _ -> EffectFacts.none

            body.Statements |> List.map statementFacts |> many

    // The call, defer and cleanup targets of one body, in the solver's dependency order.
    let summaryCalls statements =
        let calls = HashSet<FunctionId>()
        let order = ResizeArray<FunctionId>()

        let add target =
            if calls.Add target then
                order.Add target

        let expressions = Stack<HirExpression>()
        let pendingStatements = Stack<HirStatement>()
        let pushExpressions values = values |> List.iter expressions.Push

        let pushStatements values =
            values |> List.iter pendingStatements.Push

        pushStatements statements

        while pendingStatements.Count > 0 || expressions.Count > 0 do
            if expressions.Count = 0 then
                match pendingStatements.Pop() with
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _) -> expressions.Push value
                | HirFieldAssignment(target, value, _) -> pushExpressions [ target; value ]
                | HirIf(condition, yes, no, _) ->
                    expressions.Push condition
                    pushStatements yes
                    pushStatements no
                | HirWhile(condition, nested, _) ->
                    expressions.Push condition
                    pushStatements nested
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> pushStatements nested
                | HirDefer(_, target, _, _) -> add target
                | HirUse(_, _, target, value, _) ->
                    target |> CleanupTarget.functionId |> Option.iter add
                    expressions.Push value
                | _ -> ()
            else
                match expressions.Pop().Kind with
                | HirBlockValue(statements, tail) ->
                    pushStatements statements
                    expressions.Push tail
                | HirCall(target, _, _, arguments) ->
                    add target
                    pushExpressions arguments
                | HirInterfaceCall(_, _, _, _, _, arguments, _)
                | HirBoxCreate(_, _, arguments)
                | HirAtomicOperation(_, _, arguments)
                | HirFloatOperation(_, arguments)
                | HirIntegerNamed(_, arguments)
                | HirSumCase(_, _, arguments)
                | HirFixedArray arguments -> pushExpressions arguments
                | HirCallableCall(callable, _, _, arguments) ->
                    expressions.Push callable
                    pushExpressions arguments
                | HirClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> expressions.Push)
                | HirListReserve(left, right, _)
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> pushExpressions [ left; right ]
                | HirListAdd(_, receiver, value, _, _, _, _) -> pushExpressions [ receiver; value ]
                | HirSmallListSet(receiver, index, value, _, _, _, _) -> pushExpressions [ receiver; index; value ]
                | HirTransfer(_, _, value)
                | HirOpaquePack(_, value)
                | HirErasedPack(_, _, value)
                | HirPass(_, _, _, _, value)
                | HirUnary(_, value)
                | HirField(value, _)
                | HirIs(value, _, _, _, _)
                | HirFail(_, value, _, _)
                | HirAttempt(value, _, _, _, _)
                | HirTryResult(value, _, _, _, _, _, _, _)
                | HirAwait(_, value)
                | HirFixedArrayRepeat(value, _) -> expressions.Push value
                | HirProduct(_, fields) -> fields |> List.iter (snd >> expressions.Push)
                | HirMatch(subject, _, arms, _) ->
                    expressions.Push subject

                    for arm in arms do
                        arm.Condition |> Option.iter expressions.Push
                        expressions.Push arm.Value
                | _ -> ()

        List.ofSeq order

    // One region of claim answers. Phase 1 walks every claimed body reachable from the root
    // through relied-on callees whose answers are not known yet, recording the edges; a callee
    // with a false claim or a known false answer fails its caller's walk directly. Phase 2
    // propagates failures backwards along the recorded edges. The rest of the region holds
    // (the greatest fixed point over the claimed subgraph, cycles included).
    let resolveRegion
        (resolve: FunctionId -> HirCallTarget)
        (leaves: HirCallLeaves)
        (answers: Dictionary<bool * FunctionId, bool>)
        contract
        rootKey
        (rootBody: HirBody)
        =
        let region = Dictionary<bool * FunctionId, bool * ResizeArray<bool * FunctionId>>()
        let pending = Stack<(bool * FunctionId) * HirBody>()
        pending.Push((rootKey, rootBody))

        while pending.Count > 0 do
            let key, body = pending.Pop()

            if not (answers.ContainsKey key) && not (region.ContainsKey key) then
                if not (bodyClaim contract body) then
                    region[key] <- (false, ResizeArray())
                else
                    let relied = ResizeArray<(bool * FunctionId) * HirBody>()

                    let callee functionId =
                        match resolve functionId with
                        | SummaryContract imported -> importedHolds contract imported
                        | SummaryBody(calleeKey, calleeBody) ->
                            match answers.TryGetValue calleeKey with
                            | true, known -> known
                            | _ when not (bodyClaim contract calleeBody) -> false
                            | _ ->
                                relied.Add((calleeKey, calleeBody))
                                true

                    let local = walk leaves contract callee body
                    region[key] <- (local, ResizeArray(relied |> Seq.map fst))

                    for calleeKey, calleeBody in relied do
                        if not (answers.ContainsKey calleeKey) && not (region.ContainsKey calleeKey) then
                            pending.Push((calleeKey, calleeBody))

        let dependents = Dictionary<bool * FunctionId, ResizeArray<bool * FunctionId>>()
        let failed = HashSet<bool * FunctionId>()
        let queue = Queue<bool * FunctionId>()

        for KeyValue(key, (local, relied)) in region do
            if not local && failed.Add key then
                queue.Enqueue key

            for calleeKey in relied do
                if region.ContainsKey calleeKey then
                    match dependents.TryGetValue calleeKey with
                    | true, values -> values.Add key
                    | _ -> dependents[calleeKey] <- ResizeArray [ key ]

        while queue.Count > 0 do
            let key = queue.Dequeue()

            match dependents.TryGetValue key with
            | true, values ->
                for dependent in values do
                    if failed.Add dependent then
                        queue.Enqueue dependent
            | _ -> ()

        for key in region.Keys do
            answers[key] <- not (failed.Contains key)

    // The comparator's summary: today's greatest fixed point over every body and application,
    // seeded true and re-evaluated along reverse dependencies, with the same walkers.
    let solve
        (resolve: FunctionId -> HirCallTarget)
        (summaryFunctionIds: FunctionId list)
        (summaryDependents: IDictionary<FunctionId, ResizeArray<FunctionId>>)
        (walkBody: (FunctionId -> bool) -> HirBody -> bool)
        (leaf: HirImportedFunction option -> bool)
        =
        let cache = Dictionary<FunctionId, bool>()

        let rec value visiting functionId =
            match cache.TryGetValue functionId with
            | true, result -> result
            | _ -> core visiting functionId

        and core visiting functionId =
            if Set.contains functionId visiting then
                true
            else
                match resolve functionId with
                | SummaryContract imported -> leaf imported
                | SummaryBody(_, body) -> walkBody (value (Set.add functionId visiting)) body

        let pending = Queue<FunctionId>()
        let queued = HashSet<FunctionId>()

        for functionId in summaryFunctionIds do
            cache[functionId] <- true
            pending.Enqueue functionId
            queued.Add functionId |> ignore

        while pending.Count > 0 do
            let functionId = pending.Dequeue()
            queued.Remove functionId |> ignore
            let result = core Set.empty functionId

            if cache[functionId] <> result then
                cache[functionId] <- result

                match summaryDependents.TryGetValue functionId with
                | true, dependents ->
                    for dependent in dependents do
                        if queued.Add dependent then
                            pending.Enqueue dependent
                | _ -> ()

        value Set.empty

    let differenceOrder (difference: HirContractDifference) =
        difference.Origin |> Option.map (fun origin -> origin.Start, origin.Length),
        difference.Function,
        difference.Contract

/// The call summaries of one HIR verification: checked published claims, and in the comparison
/// modes the re-solved summaries every query is compared with (ruling R11). Request-scoped and
/// single-threaded: one instance per verification, holding unsynchronized memo dictionaries; it
/// must not be shared across parallel body verification.
type internal HirCallSummaryOracle
    (
        check: HirContractCheck,
        allBodies: HirBody list,
        applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
        bodiesById: Map<FunctionId, HirBody>,
        functionApplications: HirFunctionApplication list,
        importedFunctionsById: Map<FunctionId, HirImportedFunction>,
        leaves: HirCallLeaves
    ) =
    let resolve =
        HirCallSummaries.target bodiesById applicationTemplates leaves.FunctionApplicationsById importedFunctionsById

    let answers = Array.init 6 (fun _ -> Dictionary<bool * FunctionId, bool>())

    let holds contract functionId =
        match resolve functionId with
        | SummaryContract imported -> HirCallSummaries.importedHolds contract imported
        | SummaryBody(key, body) ->
            let answers = answers[HirCallSummaries.contractIndex contract]

            match answers.TryGetValue key with
            | true, known -> known
            | _ ->
                HirCallSummaries.resolveRegion resolve leaves answers contract key body
                answers[key]

    let comparing = check <> HirContractCheck.PublishedClaims

    let summaryGraph =
        lazy
            (let summaryFunctionIds =
                [ yield! allBodies |> List.map _.FunctionId
                  yield! functionApplications |> List.map _.FunctionId ]
                |> List.distinct

             let dependents =
                 summaryFunctionIds
                 |> List.map (fun functionId -> functionId, ResizeArray<FunctionId>())
                 |> dict

             for source in summaryFunctionIds do
                 match resolve source with
                 | SummaryBody(_, body) ->
                     for target in HirCallSummaries.summaryCalls body.Statements do
                         match resolve target with
                         | SummaryBody _ ->
                             match dependents.TryGetValue target with
                             | true, values -> values.Add source
                             | _ -> ()
                         | SummaryContract _ -> ()
                 | SummaryContract _ -> ()

             summaryFunctionIds, dependents)

    let solvers = Dictionary<string, FunctionId -> bool>()

    let solved name walkBody leaf functionId =
        let solver =
            match solvers.TryGetValue name with
            | true, solver -> solver
            | _ ->
                let summaryFunctionIds, dependents = summaryGraph.Value

                let solver =
                    HirCallSummaries.solve resolve summaryFunctionIds dependents walkBody leaf

                solvers[name] <- solver
                solver

        solver functionId

    let differences =
        Dictionary<string * TextRange option * string, HirContractDifference>()

    let compare name claimed (solve: unit -> bool) functionId =
        if comparing then
            let solvedAnswer = solve ()

            if solvedAnswer <> claimed then
                let functionName, origin =
                    match resolve functionId with
                    | SummaryBody(_, body) -> $"{body.ModuleName}.{body.Name}", Some body.Origin
                    | SummaryContract _ -> $"function#{FunctionId.value functionId}", None

                differences.TryAdd(
                    (functionName, origin, name),
                    { Function = functionName
                      Origin = origin
                      Contract = name
                      Claimed = claimed
                      Solved = solvedAnswer }
                )
                |> ignore

        claimed

    let solvedContract name contract functionId =
        solved name (HirCallSummaries.walk leaves contract) (HirCallSummaries.importedHolds contract) functionId

    /// Transitively infallible (the cleanup-action condition owned by `Infallible`).
    member _.Infallible functionId =
        compare
            "infallible"
            (holds HirCallContract.Infallible functionId)
            (fun () -> solvedContract "infallible" HirCallContract.Infallible functionId)
            functionId

    /// Noalloc, and pure when `requirePure`.
    member _.EffectSafe requirePure functionId =
        let contract, name =
            if requirePure then
                HirCallContract.Pure, "pure"
            else
                HirCallContract.NoAlloc, "noalloc"

        compare name (holds contract functionId) (fun () -> solvedContract name contract functionId) functionId

    member _.NonBlocking functionId =
        compare
            "nonblocking"
            (holds HirCallContract.NonBlocking functionId)
            (fun () -> solvedContract "nonblocking" HirCallContract.NonBlocking functionId)
            functionId

    /// No Panic when `requireNoPanic`, no Trap when `requireNoTrap`.
    member _.ExitSafe requireNoPanic requireNoTrap functionId =
        let name =
            match requireNoPanic, requireNoTrap with
            | true, false -> "no_panic"
            | false, true -> "no_trap"
            | _ -> "exit"

        let claimed =
            (not requireNoPanic || holds HirCallContract.NoPanic functionId)
            && (not requireNoTrap || holds HirCallContract.NoTrap functionId)

        compare
            name
            claimed
            (fun () ->
                solved
                    name
                    (fun callee body -> HirCallSummaries.exitSafeWalk leaves requireNoPanic requireNoTrap callee body)
                    (fun imported ->
                        imported
                        |> Option.exists (fun imported ->
                            (not requireNoPanic || not imported.MayPanic)
                            && (not requireNoTrap || not imported.MayTrap)))
                    functionId)
            functionId

    /// The cleanup-action predicate for `@cleanup` bodies, defer actions and discharge policies
    /// (BA4, the binder's FunctionSummaries.cleanupActionSafe): infallible, noalloc, no_panic, no_trap.
    member this.CleanupActionSafe functionId =
        this.Infallible functionId
        && this.EffectSafe false functionId
        && this.ExitSafe true true functionId

    /// A callee's published effect facts (no substitution).
    member _.FunctionEffectFacts functionId =
        HirCallSummaries.functionEffectFacts resolve leaves.FunctionApplicationsById functionId

    /// A body's actual effect facts from its operations and its callees' published facts.
    member _.BodyEffectFacts functionId =
        HirCallSummaries.bodyEffectFacts resolve leaves functionId

    /// The differences found by the comparison modes, in canonical order (source position,
    /// then the function's stable name, then the contract).
    member _.Differences =
        differences.Values |> Seq.sortBy HirCallSummaries.differenceOrder |> List.ofSeq
