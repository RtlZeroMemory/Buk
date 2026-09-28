// What this file is:
// HirTokenReach is the HIR adapter of the OD2b shared downgrade (TokenReach).
// What it does:
// Views a HIR body's parameters, `let`/`use` locals, stores, pattern bindings and
// expressions as TokenReach's holders, stores and steps, and finds the first use that
// needs write authority from a token whose reach is shared.
// Why and how:
// HIR verification runs before MIR, so on source HIR the user's SEM202 comes from MIR
// (BorrowTokenReach). HIR re-derives the same fact only on imported executable-capsule
// bodies, which the consumer's binder never saw: a capsule that writes through a
// downgraded token is an invalid imported fact (compiler/borrow-solver.md,
// "Verification firewall"; BORROW-OWNERS-003).
namespace Buk.Semantics

open Buk.Base

[<RequireQualifiedAccess>]
module HirTokenReach =
    let private kindOf (typeDefinitions: Map<TypeId, HirTypeDefinition>) typeId =
        Map.tryFind typeId typeDefinitions |> Option.map _.Kind

    let private sharedView typeDefinitions typeId =
        match kindOf typeDefinitions typeId with
        | Some(HirView _ | HirSpan _) -> true
        | _ -> false

    let private mutView typeDefinitions typeId =
        match kindOf typeDefinitions typeId with
        | Some(HirMutView _) -> true
        | _ -> false

    let private binaryStep typeDefinitions (left: HirExpression) operation =
        match operation with
        | _ when sharedView typeDefinitions left.Type -> ReachStep.SharedViewRead
        | HirMutableSpanGetChecked -> ReachStep.SharedViewRead
        | _ -> ReachStep.Through left

    // An element of a fixed array is read through an element view of its own array;
    // that view is not shared access.
    let private elementView (value: HirExpression) =
        match value.Kind with
        | HirBinary(_, (HirFixedArrayIndex | HirFixedArrayGetChecked | HirFixedArrayGetMutChecked), _) -> true
        | _ -> false

    let private step typeDefinitions (expression: HirExpression) : ReachStep<LocalId, HirExpression> =
        match expression.Kind with
        | HirLocal local -> ReachStep.Local local
        | HirUnary(HirSharedGet, _) -> ReachStep.SharedViewRead
        | HirField(receiver, _)
        | HirUnary(_, receiver) ->
            if sharedView typeDefinitions receiver.Type && not (elementView receiver) then
                ReachStep.SharedViewRead
            else
                ReachStep.Through receiver
        | HirBinary(left, operation, _) -> binaryStep typeDefinitions left operation
        | HirTransfer(_, _, nested)
        | HirPass(_, _, _, _, nested)
        | HirOpaquePack(_, nested)
        | HirErasedPack(_, _, nested)
        | HirMutableSpanGetDisjointMutChecked(nested, _, _, _, _, _)
        | HirTryResult(nested, _, _, _, _, _, _, _)
        | HirAttempt(nested, _, _, _, _) -> ReachStep.Through nested
        | HirMatch(_, _, arms, _) -> ReachStep.Join(arms |> List.map _.Value)
        | HirCatch(value, _, handler, _) -> ReachStep.Join [ value; handler ]
        | HirConstantParameter _
        | HirAssociatedConstant _
        | HirInt32Constant _
        | HirInt64Constant _
        | HirUnsignedConstant _
        | HirStringConstant _
        | HirBooleanConstant _
        | HirUnitConstant
        | HirFunctionAddress _
        | HirInterfaceMethodAddress _
        | HirCall _
        | HirCallableCall _
        | HirClosedThunk _
        | HirBoxCreate _
        | HirListReserve _
        | HirListAdd _
        | HirSmallListSet _
        | HirInterfaceCall _
        | HirAtomicOperation _
        | HirIntegerNamed _
        | HirStructuredCallbackScope _
        | HirProduct _
        | HirFixedArray _
        | HirFixedArrayRepeat _
        | HirSumCase _
        | HirIs _
        | HirFail _
        | HirAwait _
        | HirScratchAllocator _
        | HirPanic
        | HirTrap -> ReachStep.Fresh

    let rec private statementsOf statements =
        statements
        |> List.collect (fun statement ->
            statement
            :: (match statement with
                | HirIf(_, yes, no, _) -> statementsOf yes @ statementsOf no
                | HirWhile(_, nested, _)
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> statementsOf nested
                | _ -> []))

    /// The TokenReach view of one HIR body.
    let body
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (hirBody: HirBody)
        : TokenReachBody<LocalId, HirExpression> =
        let writeToken = HirTypeDefinition.writeToken typeDefinitions
        let statements = statementsOf hirBody.Statements
        let expressions = HirFacts.bodyExpressions hirBody

        let localTypes =
            expressions
            |> List.choose (fun expression ->
                match expression.Kind with
                | HirLocal local -> Some(local, expression.Type)
                | _ -> None)
            |> Map.ofList

        // A pattern binding is an immutable holder, as a `let` is (D-5); a token binding
        // holds its own authority.
        let patternHolders =
            HirFacts.bodyPatternLocals hirBody
            |> List.map (fun local ->
                local,
                if Map.tryFind local localTypes |> Option.exists (writeToken >> not) then
                    TokenHolder.ImmutableHolder
                else
                    TokenHolder.UniqueHolder)
            |> Map.ofList

        let parameters =
            hirBody.Parameters
            |> List.map (fun parameter ->
                parameter.LocalId,
                if parameter.Mode = Look && not (writeToken parameter.Type) then
                    TokenHolder.LookHolder
                else
                    TokenHolder.UniqueHolder)
            |> Map.ofList

        let declared =
            statements
            |> List.choose (function
                | HirLocalDeclaration(local, mutable', value, _) ->
                    Some(
                        local,
                        if not mutable' && not (writeToken value.Type) then
                            TokenHolder.ImmutableHolder
                        else
                            TokenHolder.UniqueHolder
                    )
                | HirUse(_, local, _, value, _) ->
                    Some(
                        local,
                        if writeToken value.Type then
                            TokenHolder.UniqueHolder
                        else
                            TokenHolder.ImmutableHolder
                    )
                | _ -> None)
            |> Map.ofList

        // A local retired whole (a tuple binding decomposes it) gives its parts away: a
        // store read out of it is a move.
        let retired =
            statements
            |> List.choose (function
                | HirExpressionStatement({ Kind = HirTransfer(true, _, { Kind = HirLocal local }) }, _) -> Some local
                | _ -> None)
            |> Set.ofList

        let rec projectionRoot (value: HirExpression) =
            match value.Kind with
            | HirLocal local -> Some local
            | HirField(receiver, _)
            | HirTransfer(_, _, receiver) -> projectionRoot receiver
            | _ -> None

        let statementStores =
            statements
            |> List.choose (function
                | HirLocalDeclaration(local, _, value, _)
                | HirAssignment(local, value, _)
                | HirUse(_, local, _, value, _) ->
                    Some
                        { Local = local
                          Value = value
                          Moves = projectionRoot value |> Option.exists retired.Contains }
                | _ -> None)

        // A pattern binding moves its value out of the subject.
        let patternStores =
            expressions
            |> List.collect (fun expression ->
                match expression.Kind with
                | HirIs(subject, _, pattern, _, _) ->
                    HirFacts.patternLocals pattern |> List.map (fun local -> local, subject)
                | HirMatch(subject, _, arms, _) ->
                    arms
                    |> List.collect (fun arm ->
                        HirFacts.patternLocals arm.Pattern |> List.map (fun local -> local, subject))
                | _ -> [])
            |> List.map (fun (local, subject) ->
                { Local = local
                  Value = subject
                  Moves = true })

        { Holder =
            fun local ->
                match Map.tryFind local parameters with
                | Some holder -> holder
                | None ->
                    Map.tryFind local declared
                    |> Option.orElseWith (fun () -> Map.tryFind local patternHolders)
                    |> Option.defaultValue TokenHolder.UniqueHolder
          Stores = statementStores @ patternStores
          Step = step typeDefinitions }

    // A value that needs write authority from the token it reads (BorrowTokenReach's
    // uses, at HIR): any pass of a token, and the exclusive MutableSpan operations.
    let private writeUse typeDefinitions (expression: HirExpression) =
        let writeToken = HirTypeDefinition.writeToken typeDefinitions

        match expression.Kind with
        | HirPass(_, _, _, _, passed) when writeToken passed.Type -> Some passed
        | HirUnary(HirMutableSpanMut, operand)
        | HirBinary(operand, (HirMutableSpanSplitAt | HirMutableSpanGetDisjointMut | HirMutableSpanGetMutChecked), _)
        | HirMutableSpanGetDisjointMutChecked(operand, _, _, _, _, _) -> Some operand
        | HirBinary(operand, HirMutableSpanSlice, _) when writeToken expression.Type -> Some operand
        | _ -> None

    // The MutViews a field assignment writes through: every MutView its target path
    // reads (a field's receiver, or the target itself).
    let rec private storeTokens typeDefinitions (target: HirExpression) =
        let own =
            if mutView typeDefinitions target.Type then
                [ target ]
            else
                []

        match target.Kind with
        | HirField(receiver, _) -> own @ storeTokens typeDefinitions receiver
        | _ -> own

    /// The first use in a body that needs write authority from a downgraded token: the
    /// use's source range and the shared access the token was reached through.
    let firstSharedWrite (typeDefinitions: Map<TypeId, HirTypeDefinition>) (hirBody: HirBody) =
        let view = body typeDefinitions hirBody
        let facts = TokenReach.solve view

        let shared (use': HirExpression) (value: HirExpression) =
            match TokenReach.reach view facts value with
            | TokenReach.Shared source -> Some(use'.Origin, source)
            | TokenReach.Direct -> None

        let fieldStores =
            statementsOf hirBody.Statements
            |> List.tryPick (function
                | HirFieldAssignment(target, _, _) ->
                    storeTokens typeDefinitions target
                    |> List.tryPick (fun token -> shared target token)
                | _ -> None)

        fieldStores
        |> Option.orElseWith (fun () ->
            HirFacts.bodyExpressions hirBody
            |> List.tryPick (fun expression -> writeUse typeDefinitions expression |> Option.bind (shared expression)))
