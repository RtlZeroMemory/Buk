// What this file is:
// ArgumentBinding owns selected-call argument layout and source authority checks.
// What it does:
// Maps labels/roles in source order, checks local passing permissions, constructs
// bound passes and records successful access/retirement facts for one call.
// Why and how:
// The ordinary driver performs declaration demands and evaluates each argument
// once. This owner returns finite scoped-callable, Copy and field-owner demands
// before binding. Retirement happens only after successful value/type admission;
// earlier diagnostic and lookup order remains visible in the driver.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

type internal ArgumentLayout =
    { Slots: ExpressionSyntax option array
      Ordered: (int * ExpressionSyntax) list }

type internal ArgumentAuthority =
    | ArgumentPass of PassingMode * bool
    | ArgumentScopedChange of markerSupplied: bool
    | ArgumentCopyName of Token * TypeId
    | ArgumentFieldTake
    // An unmarked Take argument naming a field of a local: a copy when the field is Copy.
    | ArgumentCopyField
    // `take` of a bracket expression: a slice is a fresh view value; an element is not.
    | ArgumentIndexedTake

[<RequireQualifiedAccess>]
module internal ArgumentBinding =
    open BindingModel

    let layout
        (tree: SyntaxTree)
        range
        (name: Token)
        (parameterNames: string list)
        (parameterRoles: ParameterRole list)
        (parameterModes: PassingMode list)
        (parameterTypes: TypeId list)
        arguments
        =
        let slots = Array.create parameterTypes.Length None
        let resolved = ResizeArray<int * ExpressionSyntax>()
        let mutable positional = 0
        let mutable labeled = false
        let mutable argumentProblem: Diagnostic option = None

        let setSlot index value labelRange =
            if slots[index].IsSome then
                argumentProblem <- Some(diagnostic "SEM142" tree labelRange "duplicate call argument")
            else
                slots[index] <- Some value
                resolved.Add(index, value)

        for argument in arguments do
            if argumentProblem.IsNone then
                match argument with
                | LabeledExpression(label, value, _) ->
                    labeled <- true

                    let matchesLabel index =
                        if label.Text = "in" then
                            parameterRoles[index] = StorageDestination
                        elif label.Text = "into" then
                            parameterModes[index] = Change
                        else
                            parameterNames[index] = label.Text
                            && parameterRoles[index] <> StorageDestination

                    let candidates =
                        [ 0 .. parameterTypes.Length - 1 ]
                        |> List.filter (fun index -> slots[index].IsNone && matchesLabel index)

                    match candidates with
                    | [ index ] -> setSlot index value label.Range
                    | [] ->
                        argumentProblem <-
                            Some(diagnostic "SEM141" tree label.Range $"unknown argument label '{label.Text}:'")
                    | _ ->
                        argumentProblem <-
                            Some(diagnostic "SEM143" tree label.Range $"ambiguous argument label '{label.Text}:'")
                | value when labeled ->
                    argumentProblem <-
                        Some(diagnostic "SEM141" tree (expressionRange value) "positional argument follows a label")
                | value ->
                    while positional < slots.Length
                          && (slots[positional].IsSome || parameterRoles[positional] <> Ordinary) do
                        positional <- positional + 1

                    if positional = slots.Length then
                        argumentProblem <- Some(diagnostic "SEM018" tree range $"too many arguments to '{name.Text}'")
                    else
                        setSlot positional value (expressionRange value)
                        positional <- positional + 1

        match argumentProblem with
        | Some problem -> Error problem
        | None when
            slots
            |> Array.mapi (fun index value -> value.IsNone && parameterRoles[index] = Ordinary)
            |> Array.exists id
            ->
            Error(
                diagnostic
                    "SEM018"
                    tree
                    range
                    $"function '{name.Text}' expects {parameterTypes.Length} arguments, found {resolved.Count}"
            )
        | None ->
            Ok
                { Slots = slots
                  Ordered = resolved |> Seq.toList }

    // The passing marker and the operand it applies to, with grouping removed from
    // the operand's place spine (BindingModel.ungroupPlace). A marker is recognized
    // only unparenthesized: `(take t)` stays a grouped marker, not a transfer.
    let passing syntax =
        match syntax with
        | PassingExpression(mode, operand, _) -> Some mode, ungroupPlace operand
        | WithUpdateExpression(mode, _, _, _) -> Some mode, syntax
        | _ -> None, ungroupPlace syntax

    let rec rootLocal syntax =
        match syntax with
        | NameExpression token -> Some token
        | MemberExpression(receiver, _, _) -> rootLocal receiver
        | BracketExpression(receiver, _, _) -> rootLocal receiver
        | _ -> None

    let private mutableLocal (tree: SyntaxTree) (state: BodyBindingState) (token: Token) allowImmutableReferent =
        match state.Locals.TryGetValue token.Text with
        | true, local when local.Available && (local.Mutable || allowImmutableReferent) ->
            Ok(ArgumentPass(Change, false))
        | true, local when not local.Available -> Error(BodyState.retiredUse state tree token)
        | true, _ -> Error(diagnostic "SEM122" tree token.Range $"change requires mutable binding '{token.Text}'")
        | _ when BodyState.isPoisoned state token.Text -> Error(BodyState.poisonedUse state tree token.Range token.Text)
        | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")

    let private mutableRequired tree operand =
        diagnostic "SEM122" tree (expressionRange operand) "change requires a mutable local binding"

    let rec private indexedPlace syntax =
        match syntax with
        | BracketExpression _ -> true
        | MemberExpression(receiver, _, _) -> indexedPlace receiver
        | _ -> false

    let authority
        (tree: SyntaxTree)
        (state: BodyBindingState)
        (name: Token)
        index
        expectedMode
        mutableViewBoundary
        syntax
        =
        let suppliedMode, operand = passing syntax

        match expectedMode, suppliedMode with
        | Look, None -> Ok(ArgumentPass(Look, false))
        | Look, Some _ -> Error(diagnostic "SEM121" tree (expressionRange syntax) "Look argument has a passing marker")
        | Change, Some Change ->
            match operand with
            | ClosureExpression _ -> Ok(ArgumentScopedChange true)
            | NameExpression token -> mutableLocal tree state token (mutableViewBoundary = Some true)
            // Only the selected indexed-place route defers authority. Its typed
            // binder checks mutable backing, including a returned MutView.
            | _ when indexedPlace operand -> Ok(ArgumentPass(Change, false))
            | MemberExpression _ ->
                match rootLocal operand with
                | Some token -> mutableLocal tree state token (mutableViewBoundary = Some true)
                | None -> Error(mutableRequired tree operand)
            | _ -> Error(mutableRequired tree operand)
        | Change, None -> Ok(ArgumentScopedChange false)
        | Change, _ ->
            Error(
                diagnostic
                    "SEM119"
                    tree
                    (expressionRange syntax)
                    $"argument {index + 1} to '{name.Text}' requires 'change'"
            )
        | Take, Some Change -> Error(diagnostic "SEM121" tree (expressionRange syntax) "Take argument uses 'change'")
        | Take, Some Take ->
            match operand with
            | BracketExpression _ -> Ok ArgumentIndexedTake
            | NameExpression token when state.Locals.ContainsKey token.Text ->
                let local = state.Locals[token.Text]

                if state.DeferredLocals.Contains local.Id then
                    Error(diagnostic "SEM155" tree token.Range $"binding '{token.Text}' is required by an active defer")
                else
                    BodyState.transferAuthority tree state token.Range local
                    |> Result.map (fun () -> ArgumentPass(Take, true))
            | MemberExpression _ -> Ok ArgumentFieldTake
            // A name that is no binding (a function, a constant) is a fresh value: `take`
            // passes it without retiring anything (it was the CMP001 KeyNotFound of c20p).
            | _ -> Ok(ArgumentPass(Take, false))
        | Take, None ->
            match operand with
            | MemberExpression _ when
                rootLocal operand
                |> Option.exists (fun token -> not (state.Locals.ContainsKey token.Text))
                ->
                // A qualified enum case/constant is a value, not a field transfer.
                // Ordinary expression binding still validates its semantic owner.
                Ok(ArgumentPass(Take, false))
            // An unmarked field of a local is a copy when its type is Copy; the
            // driver decides from the bound field type (copiedField).
            | MemberExpression _ -> Ok ArgumentCopyField
            | NameExpression token ->
                match state.Locals.TryGetValue token.Text with
                | true, local when not local.Available -> Error(BodyState.retiredUse state tree token)
                | true, local -> Ok(ArgumentCopyName(token, local.Type))
                | _ -> Ok(ArgumentPass(Take, false))
            | _ -> Ok(ArgumentPass(Take, false))
        | _, Some Look -> Error(diagnostic "SEM121" tree (expressionRange syntax) "invalid Look marker")

    let scopedChange tree (name: Token) index syntax markerSupplied scoped =
        // Expected authority constructs a fresh lambda's environment. It never
        // grants Change to an existing callable merely because its type is scoped.
        let freshLambda =
            match passing syntax |> snd with
            | ClosureExpression _ -> true
            | _ -> false

        if scoped && freshLambda then
            Ok(Change, false)
        elif markerSupplied then
            Error(mutableRequired tree (passing syntax |> snd))
        else
            Error(
                diagnostic
                    "SEM119"
                    tree
                    (expressionRange syntax)
                    $"argument {index + 1} to '{name.Text}' requires 'change'"
            )

    let copiedName tree (token: Token) copy =
        if copy then
            Ok(Take, false)
        else
            Error(diagnostic "SEM120" tree token.Range $"Take argument '{token.Text}' requires explicit 'take'")

    // An unmarked field argument passes a copy; a non-Copy field would be a field
    // transfer, which needs `take` and its single-field owner.
    let copiedField tree operand (value: BoundExpression) copy =
        if copy then
            Ok value
        else
            Error(diagnostic "SEM124" tree (expressionRange operand) "field transfer requires Phase 3 place analysis")

    // `take x[a..b]` passes the fresh view the slice builds; `take x[i]` would move an
    // element out of its owner.
    let indexedTake tree operand slice =
        if slice then
            Ok(Take, false)
        else
            Error(
                diagnostic "SEM124" tree (expressionRange operand) "indexed elements cannot be taken out of their owner"
            )

    let fieldTake tree (state: BodyBindingState) (root: Token option) =
        match root with
        | Some token ->
            let local = state.Locals[token.Text]

            if state.DeferredLocals.Contains local.Id then
                Error(diagnostic "SEM155" tree token.Range $"binding '{token.Text}' is required by an active defer")
            elif not local.Available then
                Error(BodyState.retiredUse state tree token)
            else
                BodyState.transferAuthority tree state token.Range local
                |> Result.map (fun () -> Take, true)
        // The driver binds a computed receiver once, then proves a fresh owner
        // before admitting the pass. A stored multi-field owner still fails there.
        | None -> Ok(Take, false)

    let pass (state: BodyBindingState) index mode retires syntax (value: BoundExpression) =
        let disarm =
            if retires then
                passing syntax
                |> snd
                |> rootLocal
                |> Option.bind (fun token ->
                    match state.Locals.TryGetValue token.Text with
                    | true, local -> Map.tryFind local.Id state.ArmedUses
                    | _ -> None)
            else
                None

        { Kind = BoundPass(index, mode, retires, disarm, value)
          Type = value.Type
          Origin = expressionRange syntax }

    // Preserve explicit Take's post-success transition, including a Copy local.
    // The pass captures its cleanup ID before this disarms the caller's use.
    // The retirement is recorded at its argument while the call's later arguments bind: a
    // later use of the binding is that call's conflicting authority (SEM125).
    let retireExplicit (state: BodyBindingState) expectedMode syntax value =
        match expectedMode, passing syntax with
        | Take, (Some Take, operand) ->
            let local =
                rootLocal operand
                |> Option.bind (fun token ->
                    match state.Locals.TryGetValue token.Text with
                    | true, local -> Some local
                    | _ -> None)

            match local with
            | Some local ->
                local.Available <- false
                local.Retirements <- local.Retirements + 1
                state.ArmedUses <- Map.remove local.Id state.ArmedUses
                state.ArgumentRetirements <- Map.add local.Id (expressionRange syntax) state.ArgumentRetirements
            | _ -> ()
        | _ -> ()

        value
    // The bindings one selected call already passes by Change or by a retiring Take
    // (through any field or element): implicit-argument selection cannot pass them
    // again. The state lives for one call and grows only after each argument binds.
    // Conflicting call authority itself is MIR's (ArgumentAuthority, SEM125).
    type ImplicitSelectionState =
        private { Unavailable: HashSet<string> }

    let createImplicitSelection () =
        { Unavailable = HashSet(StringComparer.Ordinal) }

    let recordPass (state: ImplicitSelectionState) mode retires operand =
        match rootLocal operand with
        | Some token when mode = Change || retires -> state.Unavailable.Add token.Text |> ignore
        | _ -> ()

    let implicitCandidates (body: BodyBindingState) (state: ImplicitSelectionState) (typed: BoundParameter list) =
        typed
        |> List.filter (fun parameter ->
            body.Locals[parameter.Name].Available
            && not (state.Unavailable.Contains parameter.Name))

    let selectImplicit tree range role name (typed: BoundParameter list) (candidates: BoundParameter list) defaultNoop =
        let missingMessage =
            if role = StorageDestination then
                $"missing StorageDestination argument 'in: {name}'"
            else
                $"missing lexical using argument '{name}'"

        let unavailableMessage =
            if role = StorageDestination then
                $"forwarded StorageDestination '{name}' is not passable"
            else
                $"lexical using argument '{name}' is not passable"

        let ambiguousMessage =
            if role = StorageDestination then
                $"ambiguous StorageDestination forwarding for '{name}'"
            else
                $"ambiguous lexical using argument '{name}'"

        match typed, candidates with
        | [], _ when defaultNoop -> Ok None
        | [], _ -> Error(diagnostic "SEM144" tree range missingMessage)
        | _, [] -> Error(diagnostic "SEM147" tree range unavailableMessage)
        | _, [ candidate ] -> Ok(Some candidate)
        | _ -> Error(diagnostic "SEM145" tree range ambiguousMessage)

    let defaultNoopPass (builtins: BuiltinTypes) range index mode =
        { Kind =
            BoundPass(
                index,
                mode,
                false,
                None,
                { Kind = BoundUnitConstant
                  Type = builtins.Unit
                  Origin = range }
            )
          Type = builtins.Unit
          Origin = range }

    // Storage syntax admits Take or an unmarked operand. Preserve the original
    // diagnostic for other markers and malformed operands before any type demand
    // or value binding. Call-argument authority follows its separate passing rules.
    let storageTransferOperand tree syntax =
        let explicitTake, operand =
            match passing syntax with
            | Some Take, operand -> true, operand
            | Some _, _ -> false, InvalidExpression(expressionRange syntax)
            | None, operand -> false, operand

        match operand with
        | InvalidExpression range -> Error(diagnostic "SEM121" tree range "storage transfer cannot use 'change'")
        | _ -> Ok(explicitTake, operand)
