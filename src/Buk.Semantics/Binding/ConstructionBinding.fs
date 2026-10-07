// What this file is:
// ConstructionBinding owns admitted aggregate shapes and bound payload completion.
// What it does:
// Validates known sum/product fields and builds aggregate expressions from values
// already evaluated by the ordinary body driver.
// Why and how:
// Preparation precedes child evaluation and preserves duplicate/unknown/missing
// diagnostic order. Completion receives transfer-order evidence only after all
// children bind, before payload type checks. Declaration and identity demands
// stay in the driver; this owner neither evaluates syntax nor requests callbacks.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ConstructionBinding =
    open BindingModel

    // Callers have already evaluated every sibling. Collecting here must not
    // short-circuit child binding or replace its first-error selection.
    let collectValues (bound: Result<BoundExpression, Diagnostic> list) =
        match
            bound
            |> List.tryPick (function
                | Error problem -> Some problem
                | Ok _ -> None)
        with
        | Some problem -> Error problem
        | None -> Ok(bound |> List.choose Result.toOption)

    let collectFields (bound: (SemanticField * Result<BoundExpression, Diagnostic>) list) =
        match
            bound
            |> List.tryPick (fun (_, value) ->
                match value with
                | Error problem -> Some problem
                | Ok _ -> None)
        with
        | Some problem -> Error problem
        | None ->
            Ok(
                bound
                |> List.choose (fun (field, value) ->
                    value |> Result.toOption |> Option.map (fun value -> field, value))
            )

    let private transferProblem tree range =
        diagnostic "SEM173" tree range "owning aggregate transfer must follow every operation that can exit"

    let completeCase describe tree range typeId (case: SemanticCase) (values: BoundExpression list) transferBeforeExit =
        if transferBeforeExit then
            Error(transferProblem tree range)
        else
            match
                List.zip case.Fields values
                |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
            with
            | Some(field, value) ->
                Error(
                    diagnostic
                        "SEM058"
                        tree
                        range
                        $"payload '{field.Name}' has the wrong type: {TypeDisplay.mismatch describe field.Type value.Type}"
                )
            | None ->
                Ok
                    { Kind = BoundSumCase(typeId, case.CaseId, values)
                      Type = typeId
                      Origin = range }

    let completeProduct describe tree range typeId (values: (SemanticField * BoundExpression) list) transferBeforeExit =
        if transferBeforeExit then
            Error(transferProblem tree range)
        else
            match values |> List.tryFind (fun (field, value) -> field.Type <> value.Type) with
            | Some(field, value) ->
                Error(
                    diagnostic
                        "SEM037"
                        tree
                        range
                        $"field '{field.Name}' has the wrong type: {TypeDisplay.mismatch describe field.Type value.Type}"
                )
            | None ->
                Ok
                    { Kind = BoundProduct(typeId, values |> List.map (fun (field, value) -> field.FieldId, value))
                      Type = typeId
                      Origin = range }

    let completeArray tree range typeId values transferBeforeExit =
        if transferBeforeExit then
            Error(transferProblem tree range)
        else
            Ok
                { Kind = BoundFixedArray values
                  Type = typeId
                  Origin = range }

    let private extentText =
        function
        | KnownExtent length -> string length
        | DependentExtent _ -> "a dependent constant"

    let literalTarget tree range hasExpected (array: SemanticFixedArray option) count =
        match array with
        | Some array when KnownExtent(uint64 count) <> array.Length ->
            Error(
                diagnostic
                    "SEM391"
                    tree
                    range
                    $"fixed-array literal expects {extentText array.Length} elements, found {count}"
            )
        | Some array -> Ok(Some array)
        | None when hasExpected ->
            Error(diagnostic "SEM392" tree range "fixed-array literal requires a fixed-array expected type")
        | None when count = 0 ->
            Error(diagnostic "SEM213" tree range "empty fixed-array literal requires an expected type")
        | None -> Ok None

    let inferredArrayElement tree range (value: BoundExpression) copy =
        if copy then
            Ok value
        else
            Error(
                diagnostic
                    "SEM214"
                    tree
                    range
                    "inferred fixed-array literal requires Copy elements or an explicit array type"
            )

    let repeatTarget tree range hasExpected (array: SemanticFixedArray option) length =
        match array with
        | Some array when array.Length <> length ->
            Error(
                diagnostic
                    "SEM216"
                    tree
                    range
                    $"fixed-array repeat length {extentText length} does not match expected length {extentText array.Length}"
            )
        | Some array -> Ok(Some array)
        | None when hasExpected ->
            Error(diagnostic "SEM393" tree range "fixed-array repeat requires a fixed-array expected type")
        | None -> Ok None

    let repeatElement tree range (value: BoundExpression) copy =
        if copy then
            Ok value
        else
            Error(diagnostic "SEM217" tree range "fixed-array repeat requires a Copy element")

    let repeat range typeId length value =
        { Kind = BoundFixedArrayRepeat(value, length)
          Type = typeId
          Origin = range }

    let tupleElements count (definition: SemanticTypeDefinition option) =
        definition
        |> Option.bind (fun definition ->
            match definition.Kind with
            | TupleType elements when elements.Length = count -> Some elements
            | _ -> None)

    let admitTuple
        tree
        (builtins: BuiltinTypes)
        range
        (values: BoundExpression list)
        (definition: SemanticTypeDefinition option)
        =
        match definition with
        | None -> Error(diagnostic "SEM311" tree range "tuple type identity is unavailable")
        | Some _ when List.contains builtins.Allocator (values |> List.map _.Type) ->
            Error(diagnostic "SEM148" tree range "Allocator cannot be stored in a tuple")
        | Some definition -> Ok definition

    let completeTuple tree range typeId (definition: SemanticTypeDefinition) values transferBeforeExit =
        if transferBeforeExit then
            Error(diagnostic "SEM173" tree range "owning tuple transfer must follow every operation that can exit")
        else
            Ok
                { Kind = BoundProduct(typeId, List.zip (definition.Fields |> List.map _.FieldId) values)
                  Type = typeId
                  Origin = range }

    let prepareCase tree range (definition: SemanticTypeDefinition) (caseName: Token) argumentCount =
        match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
        | None ->
            Error(diagnostic "SEM056" tree caseName.Range $"unknown case '{caseName.Text}' on '{definition.Name}'")
        | Some case when case.Fields.Length <> argumentCount ->
            Error(
                diagnostic
                    "SEM057"
                    tree
                    range
                    $"case '{case.Name}' expects {case.Fields.Length} arguments, found {argumentCount}"
            )
        | Some case -> Ok case

    let emptyCase tree range (definition: SemanticTypeDefinition option) (caseName: Token) =
        match definition with
        | None -> Error(diagnostic "SEM055" tree range "case selection requires a sum type")
        | Some definition ->
            match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
            | Some case when case.Fields.IsEmpty ->
                Ok
                    { Kind = BoundSumCase(definition.TypeId, case.CaseId, [])
                      Type = definition.TypeId
                      Origin = range }
            | Some case -> Error(diagnostic "SEM060" tree range $"case '{case.Name}' requires payload arguments")
            | None ->
                Error(diagnostic "SEM056" tree caseName.Range $"unknown case '{caseName.Text}' on '{definition.Name}'")

    let prepareProduct
        tree
        range
        (fields: (Token option * ExpressionSyntax) list)
        (definition: SemanticTypeDefinition option)
        opaqueLocal
        =
        match definition with
        | None -> Error(diagnostic "SEM033" tree range "type is not constructible")
        | Some definition when
            not opaqueLocal
            && (match definition.Kind with
                | OpaqueType _ -> true
                | _ -> false)
            ->
            Error(diagnostic "SEM176" tree range "opaque representation is module-owned")
        | Some definition when not opaqueLocal && definition.Sealed ->
            Error(diagnostic "SEM190" tree range "sealed aggregate construction is module-owned")
        | Some definition when
            (match definition.Kind with
             | ViewType _
             | MutViewType _
             | SpanType _
             | MutableSpanType _
             | ListType _ -> true
             | _ -> false)
            ->
            Error(diagnostic "SEM204" tree range "compiler-known view construction requires an authenticated place")
        | Some definition when not definition.Cases.IsEmpty ->
            Error(diagnostic "SEM059" tree range $"sum case construction requires '{definition.Name}.Case'")
        | Some definition ->
            let supplied =
                fields
                |> List.choose (fun (name, value) -> name |> Option.map (fun name -> name.Text, (name, value)))

            let duplicate =
                supplied
                |> List.groupBy fst
                |> List.tryFind (fun (_, values) -> values.Length > 1)

            match duplicate with
            | Some(name, values) ->
                let token, _ = values[1] |> snd
                Error(diagnostic "SEM034" tree token.Range $"duplicate field '{name}'")
            | None ->
                let byName = supplied |> Map.ofList

                let unknown =
                    byName
                    |> Map.toList
                    |> List.tryFind (fun (name, _) ->
                        definition.Fields |> List.exists (fun field -> field.Name = name) |> not)

                match unknown with
                | Some(name, (token, _)) ->
                    Error(diagnostic "SEM035" tree token.Range $"unknown field '{name}' on '{definition.Name}'")
                | None ->
                    let missing =
                        definition.Fields
                        |> List.tryFind (fun field -> not (byName.ContainsKey field.Name))

                    match missing with
                    | Some field ->
                        Error(diagnostic "SEM036" tree range $"missing field '{field.Name}' on '{definition.Name}'")
                    | None ->
                        // Field identity selects storage; source order selects
                        // evaluation and authority transitions independently.
                        let declared =
                            definition.Fields |> List.map (fun field -> field.Name, field) |> Map.ofList

                        Ok(definition, supplied |> List.map (fun (name, (_, value)) -> declared[name], value))

    // `take p with { ... }` of a non-Copy owned local has two shapes (BA14). The carrier
    // shape applies when some field is unchanged, at most one unchanged field is non-Copy
    // and every replaced field is Copy: the replacements are evaluated first, in source
    // order (`rank`), then the
    // unchanged Copy fields are read, and last one unchanged field (the carrier) is moved
    // out of `p`, which consumes `p` as a whole and carries its `use` disarm (the
    // single-field-owner move that HIR and MIR admit). Every other with-update is the
    // destructure-and-rebuild `match` it abbreviates (rebuildWithUpdate).
    let carriesWithUpdate
        (isCopy: TypeId -> bool)
        (replaced: SemanticField -> bool)
        (values: (SemanticField * BoundExpression) list)
        =
        let updated, unchanged = values |> List.partition (fst >> replaced)

        not unchanged.IsEmpty
        && (unchanged
            |> List.filter (fun (field, _) -> not (isCopy field.Type))
            |> List.length)
           <= 1
        && (updated |> List.forall (fun (field, _) -> isCopy field.Type))

    let completeWithUpdate
        range
        (isCopy: TypeId -> bool)
        (source: BoundExpression)
        (transferred: BoundExpression)
        (replaced: SemanticField -> bool)
        (rank: SemanticField -> int)
        (values: (SemanticField * BoundExpression) list)
        =
        let updated, unchanged = values |> List.partition (fst >> replaced)
        let updated = updated |> List.sortBy (fst >> rank)
        let moved = unchanged |> List.filter (fun (field, _) -> not (isCopy field.Type))

        let disarm =
            match transferred.Kind with
            | BoundTransfer(_, disarm, _) -> disarm
            | _ -> None

        let carry (field: SemanticField, fieldValue: BoundExpression) =
            field,
            { fieldValue with
                Kind = BoundTransfer(true, disarm, fieldValue) }

        let carrier = moved |> List.tryHead |> Option.defaultValue (List.last unchanged)

        let copied =
            unchanged
            |> List.filter (fun (field, _) -> field.FieldId <> (fst carrier).FieldId)

        { Kind =
            BoundProduct(
                source.Type,
                updated @ copied @ [ carry carrier ]
                |> List.map (fun (field, value) -> field.FieldId, value)
            )
          Type = source.Type
          Origin = range }

    // The rebuild shape of `take p with { ... }`: several non-Copy fields move, a non-Copy
    // field is replaced, or every field is replaced. Replacements run in source order
    // (`rank`). Those before the first non-Copy one are bound by single-arm matches while
    // `p` is still whole (they may read `p`; an exit there leaves `p` to its ordinary
    // cleanup). Then the transferred `p` is destructured by one complete product pattern,
    // and the arm's product evaluates the remaining (late) replacements, in source order,
    // before it moves the bindings; the caller rejects a late replacement that reads `p`
    // (SEM118) or a late transfer followed by an exit (SEM173).
    // A replaced non-Copy field of `p` stays bound in the arm and is disposed of at its
    // end, as an assignment would dispose of it (the caller admits only a value that can
    // be retired implicitly, never a MustDrop one); a replaced Copy field is a wildcard.
    // Returns the destructuring pattern (the caller admits it as a complete, cleanup-safe
    // owner pattern, as a `match` would), the late replacements, and the completion over
    // the transferred source.
    let rebuildWithUpdate
        range
        (isCopy: TypeId -> bool)
        (newLocal: unit -> LocalId)
        (ownerType: TypeId)
        (replaced: SemanticField -> bool)
        (rank: SemanticField -> int)
        (values: (SemanticField * BoundExpression) list)
        =
        let expression typeId kind =
            { Kind = kind
              Type = typeId
              Origin = range }

        let singleArm (subject: BoundExpression) pattern (value: BoundExpression) =
            let subjectLocal = newLocal ()
            let resultLocal = newLocal ()

            let arm =
                { Pattern = pattern
                  Condition = None
                  Value = value
                  Origin = subject.Origin }

            { Kind = BoundMatch(subject, subjectLocal, [ arm ], resultLocal)
              Type = value.Type
              Origin = subject.Origin }

        // A storage-owner temporary cannot be a match subject (HIR), so the replacements
        // from the first non-Copy one on are evaluated in the product, in source order.
        let ordered = values |> List.filter (fst >> replaced) |> List.sortBy (fst >> rank)
        let early = ordered |> List.takeWhile (fun (field, _) -> isCopy field.Type)
        let late = ordered |> List.skip early.Length

        let bound =
            early |> List.map (fun (field, value) -> field.FieldId, (value, newLocal ()))

        let sourceBindings =
            values |> List.map (fun (field, _) -> field.FieldId, newLocal ()) |> Map.ofList

        let read (field: SemanticField) =
            let local =
                bound
                |> List.tryFind (fst >> (=) field.FieldId)
                |> Option.map (snd >> snd)
                |> Option.defaultValue sourceBindings[field.FieldId]

            let loaded = expression field.Type (BoundLocal local)

            if isCopy field.Type then
                loaded
            else
                expression field.Type (BoundTransfer(true, None, loaded))

        let pattern =
            BoundProductPattern(
                ownerType,
                values
                |> List.map (fun (field, _) ->
                    field.FieldId,
                    if replaced field && isCopy field.Type then
                        BoundWildcard
                    else
                        BoundBinding(sourceBindings[field.FieldId], false, Buk.SourceSyntax.SyntheticOrigin.range))
            )

        let complete (transferred: BoundExpression) =
            let lateFields = late |> List.map (fun (field, value) -> field.FieldId, value)

            let readFields =
                values
                |> List.filter (fun (field, _) ->
                    not (late |> List.exists (fun (other, _) -> other.FieldId = field.FieldId)))
                |> List.map (fun (field, _) -> field.FieldId, read field)

            List.foldBack
                (fun (_, (value, local)) inner ->
                    singleArm value (BoundBinding(local, false, Buk.SourceSyntax.SyntheticOrigin.range)) inner)
                bound
                (singleArm transferred pattern (expression ownerType (BoundProduct(ownerType, lateFields @ readFields))))

        pattern, late |> List.map snd, complete

    // Tuple destructuring uses completed nominal fields, with at least two names.
    // A mutable-span split yields mutable element bindings even through let.
    let tupleBindingShape
        tree
        range
        kind
        nameCount
        (value: BoundExpression)
        (definition: SemanticTypeDefinition option)
        =
        match definition with
        | Some { Kind = TupleType elements
                 Fields = fields } when nameCount >= 2 && nameCount = elements.Length && fields.Length = elements.Length ->
            let mutableElements =
                kind = Mutable
                || (match value.Kind with
                    | BoundBinary(_, (BoundMutableSpanSplitAt | BoundMutableSpanGetDisjointMut), _) -> true
                    | _ -> false)

            Ok(elements, fields, mutableElements)
        | Some { Kind = TupleType elements } ->
            Error(diagnostic "SEM069" tree range $"tuple binding expects {elements.Length} names, found {nameCount}")
        | _ -> Error(diagnostic "SEM069" tree range "tuple binding requires a tuple value")

    // Local declarations were allocated before the driver's Copy query. An owned
    // non-Copy aggregate is retired once after its fields have become the new
    // bindings; a Copy or borrowed one (`kept`) is only read.
    let completeTupleBinding range kept (tupleValue: BoundExpression) declarations =
        let declarations =
            if kept then
                declarations
            else
                declarations
                @ [ BoundExpressionStatement(
                        { Kind = BoundTransfer(true, None, tupleValue)
                          Type = tupleValue.Type
                          Origin = range },
                        range
                    ) ]

        BoundBlock(declarations, range)
