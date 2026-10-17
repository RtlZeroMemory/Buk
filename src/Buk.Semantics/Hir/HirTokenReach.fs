// What this file is:
// HirTokenReach is the HIR adapter of the OD2b shared downgrade (TokenReach).
// What it does:
// Views a HIR body's parameters, `let`/`use` locals, stores, pattern bindings and
// expressions as TokenReach's holders, stores and steps, and finds the first use that
// needs write authority from a token whose reach is shared, an escape of a value that
// holds a caller-borrowed token included.
// Why and how:
// HIR verification runs before MIR, so on source HIR the user's SEM202 comes from MIR
// (BorrowTokenReach). HIR re-derives the flow-insensitive fact only on imported
// executable-capsule bodies, which the consumer's binder never saw: a capsule that writes
// through a downgraded token is an invalid imported fact (compiler/borrow-solver.md,
// "Verification firewall"; BORROW-OWNERS-003). A write that reads a local stored whole
// more than once needs reaching definitions, which HIR lacks: it is deferred to MIR by
// name (deferredToMir, decision BP-R163), and MIR's per-definition reach decides it.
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

    // A write token read in place out of a named field of a local (any depth), not out of
    // a tuple element.
    let private heldToken typeDefinitions (expression: HirExpression) =
        let rec heldPlace (value: HirExpression) =
            match value.Kind with
            | HirLocal _ -> true
            | HirField(receiver, _) -> heldPlace receiver
            | _ -> false

        match expression.Kind with
        | HirField(receiver, _) ->
            HirTypeDefinition.writeToken typeDefinitions expression.Type
            && heldPlace receiver
        | _ -> false

    let private step typeDefinitions isCopy (expression: HirExpression) : ReachStep<LocalId, HirExpression> =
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
        | HirTransfer(true, _, nested) -> ReachStep.RetiringTransfer nested
        | HirTransfer(false, _, nested)
        | HirPass(_, _, _, _, nested)
        | HirOpaquePack(_, nested)
        | HirErasedPack(_, _, nested)
        | HirMutableSpanGetDisjointMutChecked(nested, _, _, _, _, _)
        | HirTryResult(nested, _, _, _, _, _, _, _)
        | HirAttempt(nested, _, _, _, _) -> ReachStep.Through nested
        | HirMatch(_, _, arms, _) -> ReachStep.Join(arms |> List.map _.Value)
        | HirBlockValue(_, tail) -> ReachStep.Through tail
        | HirCatch(value, _, handler, _) -> ReachStep.Join [ value; handler ]
        | HirProduct _
        | HirFixedArray _
        | HirFixedArrayRepeat _
        | HirSumCase _ ->
            HirExpression.children expression
            |> List.filter (fun nested -> not (isCopy nested.Type))
            |> ReachStep.Join
        | HirConstantParameter _
        | HirAssociatedConstant _
        | HirFloatConstant _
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
        | HirFloatOperation _
        | HirIntegerNamed _
        | HirStructuredCallbackScope _
        | HirIs _
        | HirFail _
        | HirAwait _
        | HirScratchAllocator _
        | HirPanic
        | HirTrap -> ReachStep.Fresh

    // The statement lists of the outermost value blocks of an expression (and of
    // their tails); deeper blocks are reached from those statements.
    let rec private valueBlocks (expression: HirExpression) =
        match expression.Kind with
        | HirBlockValue(statements, tail) -> statements :: valueBlocks tail
        | _ ->
            HirExpression.parts expression
            |> List.collect (function
                | HirPart.Expression nested -> valueBlocks nested
                | HirPart.Statement _ -> [])

    // Every statement of a body, including the statements of value blocks.
    let rec private statementsOf statements =
        statements
        |> List.collect (fun statement ->
            statement
            :: (HirExpression.statementParts statement
                |> List.collect (function
                    | HirPart.Statement nested -> statementsOf [ nested ]
                    | HirPart.Expression expression -> valueBlocks expression |> List.collect statementsOf)))

    /// The TokenReach view of one HIR body.
    let body
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        isCopy
        consumesPattern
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
                if writeToken parameter.Type then
                    TokenHolder.UniqueHolder
                else
                    match parameter.Mode with
                    | Look -> TokenHolder.LookHolder
                    | Change -> TokenHolder.LentHolder
                    | Take -> TokenHolder.UniqueHolder)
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

        // Tuple bindings project each field into an adjacent declaration, then retire
        // the hidden tuple local. Reuse the ownership verifier's authentication of that
        // exact shape; a later transfer elsewhere in the body does not authorize an
        // earlier projected read.
        let rec tupleBindingStores statements =
            let rec scan preceding remaining =
                match remaining with
                | [] -> Set.empty
                | statement :: rest ->
                    let current =
                        match statement with
                        | HirExpressionStatement(value, _) when
                            HirTypes.tupleBindingRetirement typeDefinitions preceding value
                            ->
                            let fieldCount =
                                Map.tryFind value.Type typeDefinitions
                                |> Option.map (fun definition -> definition.Fields.Length)
                                |> Option.defaultValue 0

                            preceding
                            |> List.truncate fieldCount
                            |> List.choose (function
                                | HirLocalDeclaration(local, _, _, _) -> Some local
                                | _ -> None)
                            |> Set.ofList
                        | _ -> Set.empty

                    let nested =
                        let operandBlocks =
                            HirExpression.statementParts statement
                            |> List.collect (function
                                | HirPart.Expression expression -> valueBlocks expression
                                | HirPart.Statement _ -> [])
                            |> List.map tupleBindingStores
                            |> Set.unionMany

                        match statement with
                        | HirIf(_, yes, no, _) ->
                            Set.unionMany [ tupleBindingStores yes; tupleBindingStores no; operandBlocks ]
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirAwaitFor(body, _)
                        | HirBlock(body, _) -> Set.union (tupleBindingStores body) operandBlocks
                        | _ -> operandBlocks

                    Set.union current (Set.union nested (scan (statement :: preceding) rest))

            scan [] statements

        let tupleBindingLocals = tupleBindingStores hirBody.Statements

        let rec projectionRoot (value: HirExpression) =
            match step typeDefinitions isCopy value with
            | ReachStep.Local local -> Some local
            | ReachStep.Through receiver -> projectionRoot receiver
            | ReachStep.RetiringTransfer receiver -> projectionRoot receiver
            | ReachStep.Join _
            | ReachStep.SharedViewRead
            | ReachStep.Fresh -> None

        let explicitMove (value: HirExpression) =
            match value.Kind with
            | HirTransfer(true, _, { Kind = HirLocal _ }) -> true
            | _ -> false

        let statementStores =
            statements
            |> List.choose (function
                | HirLocalDeclaration(local, _, value, _) ->
                    Some
                        { Local = local
                          Value = value
                          Moves = explicitMove value || tupleBindingLocals.Contains local
                          Token = writeToken value.Type
                          Place = false }
                | HirAssignment(local, value, _)
                | HirUse(_, local, _, value, _) ->
                    Some
                        { Local = local
                          Value = value
                          Moves = explicitMove value
                          Token = writeToken value.Type
                          Place = false }
                | HirFieldAssignment(target, value, _) ->
                    projectionRoot target
                    |> Option.map (fun local ->
                        { Local = local
                          Value = value
                          Moves = explicitMove value
                          Token = writeToken value.Type
                          Place = true })
                | _ -> None)

        // A complete pattern of a directly held local can transfer its contents. A
        // projected subject needs its own explicit transfer; a later retirement of its
        // containing local cannot turn a field observation into ownership.
        let ownsSubject subject =
            match step typeDefinitions isCopy subject with
            | ReachStep.Local _ -> true
            | ReachStep.RetiringTransfer _ -> true
            | ReachStep.Through _
            | ReachStep.Join _
            | ReachStep.SharedViewRead
            | ReachStep.Fresh -> explicitMove subject

        let patternStores =
            expressions
            |> List.collect (fun expression ->
                match expression.Kind with
                | HirIs(subject, _, pattern, _, _) ->
                    let moves = ownsSubject subject && consumesPattern subject.Type pattern
                    HirFacts.patternLocals pattern |> List.map (fun local -> local, subject, moves)
                | HirMatch(subject, _, arms, _) ->
                    let moves =
                        ownsSubject subject
                        && (arms |> List.forall (fun arm -> consumesPattern subject.Type arm.Pattern))

                    arms
                    |> List.collect (fun arm ->
                        HirFacts.patternLocals arm.Pattern
                        |> List.map (fun local -> local, subject, moves))
                | _ -> [])
            |> List.map (fun (local, subject, moves) ->
                { Local = local
                  Value = subject
                  Moves = moves
                  Token = Map.tryFind local localTypes |> Option.exists writeToken
                  Place = false })

        { Holder =
            fun local ->
                match Map.tryFind local parameters with
                | Some holder -> holder
                | None ->
                    Map.tryFind local declared
                    |> Option.orElseWith (fun () -> Map.tryFind local patternHolders)
                    |> Option.defaultValue TokenHolder.UniqueHolder
          Stores =
            (statementStores @ patternStores)
            |> List.filter (fun store -> not (isCopy store.Value.Type))
          Step = step typeDefinitions isCopy
          // A write token read in place out of a named struct field of a local (MIR's
          // lendsHeldWriteToken without the whole-local read; tuple elements are
          // destructured, not lent).
          HeldToken = heldToken typeDefinitions }

    // The uses of a value that the downgrade decides (BorrowTokenReach's uses, at HIR): any
    // pass of a token and the exclusive MutableSpan operations need write authority; a
    // Take or Change pass is also an escape, of a token too (G4B2C).
    let private tokenUses typeDefinitions isCopy (expression: HirExpression) =
        let writeToken = HirTypeDefinition.writeToken typeDefinitions

        let rec containsToken (value: HirExpression) =
            mutView typeDefinitions value.Type
            || (HirExpression.children value |> List.exists containsToken)

        match expression.Kind with
        | HirPass(_, mode, _, _, passed) ->
            let write = writeToken passed.Type || mode = Change && containsToken passed

            // A value that leaves with its holder's authority (BorrowTokenReach's escapes,
            // at HIR): a Take or Change pass and a failure value. A result is a statement.
            let escape =
                match mode with
                | Take
                | Change -> not (isCopy passed.Type)
                | Look -> false

            [ if write then
                  TokenUse.Write passed
              if escape then
                  TokenUse.Escape passed ]
        | HirBinary(operand, (HirViewSet | HirViewReplace), _) -> [ TokenUse.Write operand ]
        | HirBinary(operand, HirFixedArrayIndex, _) when mutView typeDefinitions expression.Type ->
            [ TokenUse.Write operand ]
        | HirUnary(HirMutableSpanMut, operand)
        | HirBinary(operand, (HirMutableSpanSplitAt | HirMutableSpanGetDisjointMut | HirMutableSpanGetMutChecked), _)
        | HirMutableSpanGetDisjointMutChecked(operand, _, _, _, _, _) -> [ TokenUse.Write operand ]
        | HirBinary(operand, HirMutableSpanSlice, _) when writeToken expression.Type -> [ TokenUse.Write operand ]
        | HirFail(_, value, _, _) when not (isCopy value.Type) -> [ TokenUse.Fail value ]
        | _ -> []

    // The MutViews a field assignment writes through: every MutView its target path
    // reads (a field's receiver, or the target itself).
    let rec private storeTokens typeDefinitions (target: HirExpression) =
        let own =
            if mutView typeDefinitions target.Type then
                [ target ]
            else
                []

        match target.Kind with
        | HirField(receiver, _)
        | HirUnary(HirViewRead, receiver)
        | HirBinary(receiver, (HirFixedArrayIndex | HirFixedArrayGetChecked | HirFixedArrayGetMutChecked), _) ->
            own @ storeTokens typeDefinitions receiver
        | _ -> own

    /// The first use in a body that needs write authority from a downgraded token: the
    /// use's source range and the shared access the token was reached through.
    let firstSharedWrite (typeDefinitions: Map<TypeId, HirTypeDefinition>) isCopy consumesPattern (hirBody: HirBody) =
        let view = body typeDefinitions isCopy consumesPattern hirBody
        let facts = TokenReach.solve view

        // Deferred to MIR (decision BP-R163): a local stored whole more than once is read
        // through the definitions that reach each use, and HIR has no flow facts for them.
        // A write that reads such a local in place is skipped here by name, never decided
        // Direct: MIR's per-definition reach (BorrowTokenReach over the borrow solve's
        // reaching definitions) decides it on every checked instance of this body, imported
        // capsule templates included (BORROW-PRECISION-SURVIVORS-001). Every other write,
        // a copy of such a local into another local included, keeps the flow-insensitive
        // reach, which fails closed.
        let reassigned =
            view.Stores
            |> List.filter (fun store -> not store.Place)
            |> List.countBy _.Local
            |> List.filter (fun (_, count) -> count > 1)
            |> List.map fst
            |> Set.ofList

        let rec deferredToMir (value: HirExpression) =
            match view.Step value with
            | ReachStep.Local local -> reassigned.Contains local
            | ReachStep.Through inner
            | ReachStep.RetiringTransfer inner -> deferredToMir inner
            | ReachStep.Join values -> values |> List.exists deferredToMir
            | ReachStep.SharedViewRead
            | ReachStep.Fresh -> false

        let shared (use': HirExpression) (value: HirExpression) =
            if deferredToMir value then
                None
            else
                match TokenReach.reach view facts value with
                | TokenReach.Shared source -> Some(use'.Origin, source)
                | TokenReach.Direct -> None

        let located escape (use': HirExpression) (value: HirExpression) =
            escape view facts value |> Option.map (fun source -> use'.Origin, source)

        // A result leaves through the function's projected relation and a Take or Change
        // pass through the call's loans (BorrowIssue); a failure value hands the value on
        // with no relation back (handOff).
        let escaping = located TokenReach.escape
        let handingOff = located TokenReach.handOff

        // The local and field path of a named field chain.
        let rec fieldPath (value: HirExpression) =
            match value.Kind with
            | HirLocal local -> Some(local, [])
            | HirField(receiver, field) ->
                fieldPath receiver |> Option.map (fun (local, path) -> local, path @ [ field ])
            | _ -> None

        // The field chain a value reads in place, through its derivations.
        let rec readPath (value: HirExpression) =
            fieldPath value
            |> Option.orElseWith (fun () ->
                match step typeDefinitions isCopy value with
                | ReachStep.Through inner -> readPath inner
                | ReachStep.Local _
                | ReachStep.RetiringTransfer _
                | ReachStep.Join _
                | ReachStep.SharedViewRead
                | ReachStep.Fresh -> None)

        // A store into a Change parameter's own storage of a token the caller still owns
        // (F-B, BorrowTokenReach's lent store), unless it overwrites the place it reads.
        let lentStore (target: HirExpression) (value: HirExpression) =
            match fieldPath target with
            | Some(local, path) when not (isCopy value.Type) ->
                let overwrites =
                    readPath value
                    |> Option.exists (fun (source, sourcePath) ->
                        source = local
                        && List.length sourcePath >= List.length path
                        && List.take (List.length path) sourcePath = path)

                if overwrites then
                    None
                else
                    TokenReach.lentStore view facts local value
                    |> Option.map (fun source -> target.Origin, source)
            | Some _
            | None -> None

        // A field store through a downgraded MutView or into a Change parameter's own
        // storage, and a result that carries a caller-borrowed token out.
        let statementUses =
            statementsOf hirBody.Statements
            |> List.tryPick (function
                | HirFieldAssignment(target, value, _) ->
                    storeTokens typeDefinitions target
                    |> List.tryPick (fun token -> shared target token)
                    |> Option.orElseWith (fun () -> lentStore target value)
                | HirReturn(_, value, _) when not (isCopy value.Type) -> escaping value value
                | _ -> None)

        statementUses
        |> Option.orElseWith (fun () ->
            HirFacts.bodyExpressions hirBody
            |> List.tryPick (fun expression ->
                tokenUses typeDefinitions isCopy expression
                |> List.tryPick (function
                    | TokenUse.Write value -> shared expression value
                    | TokenUse.Escape value -> escaping expression value
                    | TokenUse.Fail value -> handingOff expression value)))
