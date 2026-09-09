// What this file is:
// PatternBinding owns source-pattern shape admission and completed pattern facts.
// What it does:
// Validates scalar, tuple, product and case patterns against demanded definitions,
// admits binding locals and prepares ordered child patterns for the ordinary driver.
// Also prepares owner-pattern children and filters live payload/parameter exits.
// Why and how:
// Preparation has no declaration or body callback. The driver retains declaration
// demand and view-type interning at each recursive child, binds all siblings even
// after an error, then selects the first diagnostic. Product fields keep definition
// order; tuple children keep the element types supplied by their tuple definition.
// Owner checks retain cleanup demands even for leaves; the driver short-circuits
// Copy and child-completion queries in the original definition order.
namespace Buk.Semantics

open System
open System.Globalization
open Buk.Base
open Buk.SourceSyntax

type internal PreparedPattern =
    | ReadyPattern of BoundPattern
    | ProductChildren of TypeId * (FieldId * TypeId * PatternSyntax option) list
    | CaseChildren of TypeId * CaseId * (TypeId * PatternSyntax) list

[<RequireQualifiedAccess>]
module internal PatternBinding =
    open BindingModel

    let prepare
        (tree: SyntaxTree)
        (bodyState: BodyBindingState)
        (builtins: BuiltinTypes)
        subjectType
        patternSubjectType
        (definition: SemanticTypeDefinition option)
        allowBindings
        syntax
        =
        match syntax with
        | WildcardPattern _ -> Ok(ReadyPattern BoundWildcard)
        | BindingPattern token when allowBindings ->
            match BodyState.addLocal bodyState tree token.Text subjectType false token.Range with
            | Some local -> Ok(ReadyPattern(BoundBinding local))
            | None -> Error(diagnostic "SEM047" tree token.Range $"duplicate pattern binding '{token.Text}'")
        | BindingPattern token -> Error(diagnostic "SEM048" tree token.Range "'is' patterns cannot introduce bindings")
        | IntegerRangePattern(lower, Some upper, inclusive, range) when subjectType = builtins.I32 ->
            match
                Int32.TryParse(lower.Text, NumberStyles.None, CultureInfo.InvariantCulture),
                Int32.TryParse(upper.Text, NumberStyles.None, CultureInfo.InvariantCulture)
            with
            | (true, lower), (true, upper) when lower < upper || (inclusive && lower = upper) ->
                Ok(ReadyPattern(BoundInt32RangePattern(lower, upper, inclusive)))
            | (true, _), (true, _) -> Error(diagnostic "SEM074" tree range "integer pattern range is empty")
            | _ -> Error(diagnostic "SEM006" tree range "integer literal is outside i32 range")
        | IntegerRangePattern(lower, _, _, range) ->
            Error(
                diagnostic
                    "SEM049"
                    tree
                    (if subjectType = builtins.I32 then range else lower.Range)
                    "pattern range has the wrong type or missing bound"
            )
        | IntegerPattern token when subjectType = builtins.I32 ->
            match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, value -> Ok(ReadyPattern(BoundInt32Pattern value))
            | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
        | BooleanPattern(_, value) when subjectType = builtins.Bool -> Ok(ReadyPattern(BoundBooleanPattern value))
        | IntegerPattern token
        | BooleanPattern(token, _) -> Error(diagnostic "SEM049" tree token.Range "pattern literal has the wrong type")
        | TuplePattern(syntaxElements, range) ->
            match definition with
            | Some { Kind = TupleType elementTypes
                     Fields = fields } when elementTypes.Length = syntaxElements.Length ->
                Ok(
                    ProductChildren(
                        patternSubjectType,
                        List.zip3 fields elementTypes syntaxElements
                        |> List.map (fun (field, elementType, pattern) -> field.FieldId, elementType, Some pattern)
                    )
                )
            | Some { Kind = TupleType elementTypes } ->
                Error(
                    diagnostic
                        "SEM069"
                        tree
                        range
                        $"tuple pattern expects {elementTypes.Length} elements, found {syntaxElements.Length}"
                )
            | _ -> Error(diagnostic "SEM069" tree range "tuple pattern requires a tuple type")
        | ProductPattern(typeName, syntaxFields, hasRest, range) ->
            match definition with
            | None -> Error(diagnostic "SEM069" tree range "product pattern requires a product type")
            | Some definition when definition.Kind <> StructType && definition.Kind <> ViewStructType ->
                Error(diagnostic "SEM069" tree range "product pattern requires a product type")
            | Some definition when definition.Name <> typeName.Text ->
                Error(
                    diagnostic
                        "SEM070"
                        tree
                        typeName.Range
                        $"pattern type '{typeName.Text}' does not match '{definition.Name}'"
                )
            | Some definition ->
                let syntaxFields =
                    syntaxFields
                    |> List.choose (fun (name, pattern) -> name |> Option.map (fun name -> name, pattern))

                let duplicate =
                    syntaxFields
                    |> List.groupBy (fst >> _.Text)
                    |> List.tryFind (fun (_, values) -> values.Length > 1)

                match duplicate with
                | Some(name, values) ->
                    Error(diagnostic "SEM071" tree (values[1] |> fst).Range $"duplicate field '{name}'")
                | None ->
                    let byName =
                        syntaxFields
                        |> List.map (fun (name, pattern) -> name.Text, (name, pattern))
                        |> Map.ofList

                    match
                        byName
                        |> Map.toList
                        |> List.tryFind (fun (name, _) ->
                            definition.Fields |> List.exists (fun field -> field.Name = name) |> not)
                    with
                    | Some(name, (token, _)) ->
                        Error(diagnostic "SEM072" tree token.Range $"unknown field '{name}' on '{definition.Name}'")
                    | None ->
                        let missing =
                            definition.Fields
                            |> List.filter (fun field -> not (byName.ContainsKey field.Name))

                        if not hasRest && not missing.IsEmpty then
                            Error(
                                diagnostic
                                    "SEM073"
                                    tree
                                    range
                                    $"product pattern is missing field '{missing.Head.Name}' or '..'"
                            )
                        else
                            Ok(
                                ProductChildren(
                                    definition.TypeId,
                                    definition.Fields
                                    |> List.map (fun field ->
                                        field.FieldId, field.Type, Map.tryFind field.Name byName |> Option.map snd)
                                )
                            )
        | CasePattern(typeName, caseName, payload, range) ->
            match definition, caseName with
            | None, _ -> Error(diagnostic "SEM050" tree range "case pattern requires a sum type")
            | _, None -> Error(diagnostic "SEM051" tree range "case name is missing")
            | Some definition, Some caseName ->
                match typeName with
                | Some name when name.Text <> definition.Name ->
                    Error(
                        diagnostic
                            "SEM052"
                            tree
                            name.Range
                            $"pattern type '{name.Text}' does not match '{definition.Name}'"
                    )
                | _ ->
                    match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                    | None ->
                        Error(
                            diagnostic
                                "SEM053"
                                tree
                                caseName.Range
                                $"unknown case '{caseName.Text}' on '{definition.Name}'"
                        )
                    | Some case when case.Fields.Length <> payload.Length ->
                        Error(
                            diagnostic
                                "SEM054"
                                tree
                                range
                                $"case '{case.Name}' expects {case.Fields.Length} payload patterns, found {payload.Length}"
                        )
                    | Some case ->
                        Ok(
                            CaseChildren(
                                definition.TypeId,
                                case.CaseId,
                                List.zip case.Fields payload
                                |> List.map (fun (field, pattern) -> field.Type, pattern)
                            )
                        )

    let rec patternHasBinding pattern =
        match pattern with
        | BoundBinding _ -> true
        | BoundCasePattern(_, _, payload) -> payload |> List.exists patternHasBinding
        | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> patternHasBinding)
        | _ -> false

    let ownerCleanupSafe checkCleanup allowRootCleanup bodyIsCleanup ownerType subjectType hasCleanup =
        not checkCleanup
        || not hasCleanup
        || (allowRootCleanup && bodyIsCleanup && ownerType = Some subjectType)

    let ownerProduct cleanupSafe (definition: SemanticTypeDefinition option) fields =
        match definition with
        | Some definition when
            (definition.Kind = StructType
             || (match definition.Kind with
                 | TupleType _ -> true
                 | _ -> false))
            && not definition.Fields.IsEmpty
            && cleanupSafe
            ->
            let byField = fields |> Map.ofList

            if byField.Count <> fields.Length then
                None
            else
                Some(
                    definition.Fields
                    |> List.map (fun field -> field.Type, Map.tryFind field.FieldId byField)
                )
        | _ -> None

    let ownerCase cleanupSafe (definition: SemanticTypeDefinition option) caseId =
        match definition with
        | Some definition when definition.Kind = UnionType && cleanupSafe ->
            definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId)
        | _ -> None

    // Called only after the case's all-Copy query fails. The all-Copy fast path
    // intentionally does not require a matching payload count.
    let ownerCaseChildren (case: SemanticCase) (payload: BoundPattern list) =
        if payload.Length <> case.Fields.Length then
            None
        else
            Some(
                List.zip case.Fields payload
                |> List.map (fun (field, nested) -> field.Type, nested)
            )

    let pendingOwners (state: BodyBindingState) (candidates: Set<LocalId>) outgoing =
        state.Locals
        |> Seq.choose (fun (KeyValue(name, local)) ->
            if
                candidates.Contains local.Id
                && Some local.Id <> outgoing
                && local.Available
                && not (state.RepresentedPatternSubjects.Contains local.Id)
                && not (state.DeferredLocals.Contains local.Id)
                && not (state.ArmedUses.ContainsKey local.Id)
            then
                Some(name, local)
            else
                None)

    let ownerExitDiagnostic tree range name =
        diagnostic "SEM170" tree range $"MustDrop payload '{name}' is not consumed or transferred"

    let pendingParameter (state: BodyBindingState) (parameter: BoundParameter) =
        not (state.RepresentedPatternSubjects.Contains parameter.LocalId)
        && not (state.DeferredLocals.Contains parameter.LocalId)
        && (state.Locals.Values
            |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available))

    let parameterExitDiagnostic tree range hasFailure (parameter: BoundParameter) =
        diagnostic
            (if hasFailure then "SEM174" else "SEM170")
            tree
            range
            (if hasFailure then
                 $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, or Committed disposition on this failure edge"
             else
                 $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
