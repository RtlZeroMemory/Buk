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

    let passing syntax =
        match syntax with
        | PassingExpression(mode, operand, _) -> Some mode, operand
        | WithUpdateExpression(mode, _, _, _) -> Some mode, syntax
        | _ -> None, syntax

    let rec rootLocal syntax =
        match syntax with
        | NameExpression token -> Some token
        | MemberExpression(receiver, _, _) -> rootLocal receiver
        | BracketExpression(receiver, _, _) -> rootLocal receiver
        | _ -> None

    let rec localPlace syntax =
        match syntax with
        | NameExpression token -> Some(token, [])
        | MemberExpression(receiver, Some field, _) ->
            localPlace receiver
            |> Option.map (fun (root, path) -> root, path @ [ field.Text ])
        | BracketExpression(receiver, [ item ], _) ->
            let index =
                match item.Tokens with
                | [ token ] when token.Kind = Integer ->
                    match System.UInt64.TryParse token.Text with
                    | true, value -> $"[{value}]"
                    | _ -> "[]"
                | _ -> "[]"

            localPlace receiver |> Option.map (fun (root, path) -> root, path @ [ index ])
        | _ -> None

    let rec prefix left right =
        match left, right with
        | [], _ -> true
        | _, [] -> false
        | leftHead :: leftTail, rightHead :: rightTail when leftHead = rightHead || leftHead = "[]" || rightHead = "[]" ->
            prefix leftTail rightTail
        | _ -> false

    let overlaps left right = prefix left right || prefix right left

    let private mutableLocal (tree: SyntaxTree) (state: BodyBindingState) (token: Token) =
        match state.Locals.TryGetValue token.Text with
        | true, local when local.Available && local.Mutable -> Ok(ArgumentPass(Change, false))
        | true, local when not local.Available ->
            Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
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

    let authority (tree: SyntaxTree) (state: BodyBindingState) (name: Token) index expectedMode syntax =
        let suppliedMode, operand = passing syntax

        match expectedMode, suppliedMode with
        | Look, None -> Ok(ArgumentPass(Look, false))
        | Look, Some _ -> Error(diagnostic "SEM121" tree (expressionRange syntax) "Look argument has a passing marker")
        | Change, Some Change ->
            match operand with
            | ClosureExpression _ -> Ok(ArgumentScopedChange true)
            | NameExpression token -> mutableLocal tree state token
            // Only the selected indexed-place route defers authority. Its typed
            // binder checks mutable backing, including a returned MutView.
            | _ when indexedPlace operand -> Ok(ArgumentPass(Change, false))
            | MemberExpression _ ->
                match rootLocal operand with
                | Some token -> mutableLocal tree state token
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
            | BracketExpression _ ->
                Error(
                    diagnostic
                        "SEM124"
                        tree
                        (expressionRange operand)
                        "indexed elements cannot be taken out of their owner"
                )
            | NameExpression token when
                (match state.Locals.TryGetValue token.Text with
                 | true, local -> state.DeferredLocals.Contains local.Id
                 | _ -> false)
                ->
                Error(diagnostic "SEM155" tree token.Range $"binding '{token.Text}' is required by an active defer")
            | NameExpression token when
                (match state.Locals.TryGetValue token.Text with
                 | true, local -> local.Borrowed
                 | _ -> false)
                ->
                Error(diagnostic "SEM207" tree token.Range "borrowed pattern binding cannot be transferred")
            | NameExpression token when
                (match state.Locals.TryGetValue token.Text with
                 | true, local -> state.LookParameters.Contains local.Id
                 | _ -> false)
                ->
                Error(diagnostic "SEM207" tree token.Range "Look parameter ownership cannot be transferred")
            | MemberExpression _ -> Ok ArgumentFieldTake
            | _ ->
                Ok(
                    ArgumentPass(
                        Take,
                        (match operand with
                         | NameExpression _ -> true
                         | _ -> false)
                    )
                )
        | Take, None ->
            match operand with
            | MemberExpression _ when
                rootLocal operand
                |> Option.exists (fun token -> not (state.Locals.ContainsKey token.Text))
                ->
                // A qualified enum case/constant is a value, not a field transfer.
                // Ordinary expression binding still validates its semantic owner.
                Ok(ArgumentPass(Take, false))
            | MemberExpression _ ->
                Error(
                    diagnostic "SEM124" tree (expressionRange operand) "field transfer requires Phase 3 place analysis"
                )
            | NameExpression token ->
                match state.Locals.TryGetValue token.Text with
                | true, local when not local.Available ->
                    Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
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

    let fieldTake tree (state: BodyBindingState) operand (root: Token option) =
        match root with
        | Some token ->
            let local = state.Locals[token.Text]

            if state.DeferredLocals.Contains local.Id then
                Error(diagnostic "SEM155" tree token.Range $"binding '{token.Text}' is required by an active defer")
            elif not local.Available then
                Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
            elif local.Borrowed then
                Error(diagnostic "SEM207" tree token.Range "borrowed pattern binding cannot be transferred")
            else
                Ok(Take, true)
        | None ->
            Error(
                diagnostic
                    "SEM124"
                    tree
                    (expressionRange operand)
                    "field transfer requires consuming its single-field owner"
            )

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
    let retireExplicit (state: BodyBindingState) expectedMode syntax value =
        match expectedMode, passing syntax with
        | Take, (Some Take, operand) ->
            match rootLocal operand with
            | Some token ->
                let local = state.Locals[token.Text]
                local.Available <- false
                local.Retirements <- local.Retirements + 1
                state.ArmedUses <- Map.remove local.Id state.ArmedUses
            | _ -> ()
        | _ -> ()

        value
    // Access facts live for one selected call and accumulate only after each
    // argument binds successfully; implicit candidates observe that same state.
    type AccessState =
        private
            { Seen: Dictionary<string, ResizeArray<string list * PassingMode * bool * bool>> }

    let createAccesses () =
        { Seen = Dictionary(StringComparer.Ordinal) }

    // An earlier Change argument reserves its place until call entry (two-phase
    // reservation): a later shared Copy read of the place is compatible, because it
    // is evaluated into a copy before the reservation activates. A later write, move,
    // Change or non-Copy Look (which could alias the changed place) conflicts. A lent
    // Copy read keeps its place and is rejected by MIR's lent-argument check instead.
    let conflictAt (state: AccessState) mode retires copy (name: string) path =
        let sharedCopyRead = mode = Look && not retires && copy

        match state.Seen.TryGetValue name with
        | true, accesses ->
            accesses
            |> Seq.exists (fun (previousPath, previousMode, previousRetires, previousCopy) ->
                overlaps previousPath path
                && ((previousMode = Change && not sharedCopyRead)
                    || previousRetires
                    || ((mode = Change || retires) && not previousCopy)))
        | _ -> false

    let conflict (state: AccessState) mode retires copy operand =
        match localPlace operand with
        | Some(token, path) when conflictAt state mode retires copy token.Text path -> Some token
        | _ -> None

    let recordAccess (state: AccessState) (token: Token) path mode retires copy =
        let accesses =
            match state.Seen.TryGetValue token.Text with
            | true, accesses -> accesses
            | _ ->
                let accesses = ResizeArray()
                state.Seen[token.Text] <- accesses
                accesses

        accesses.Add(path, mode, retires, copy)

    let implicitCandidates (body: BodyBindingState) (state: AccessState) (typed: BoundParameter list) =
        typed
        |> List.filter (fun parameter ->
            body.Locals[parameter.Name].Available
            && (match state.Seen.TryGetValue parameter.Name with
                | true, accesses ->
                    accesses
                    |> Seq.exists (fun (_, mode, retires, _) -> mode = Change || retires)
                    |> not
                | _ -> true))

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
