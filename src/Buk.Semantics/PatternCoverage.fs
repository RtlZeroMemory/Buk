// What this file is:
// PatternCoverage, the one owner of match coverage: exhaustiveness and arm reachability.
// What it does:
// Decides whether a pattern still matches a value that earlier unconditioned arms miss
// (usefulness), over the full pattern tree: wildcards, Boolean and scalar-interval
// literals, cases with nested payloads, tuples and products. Exhaustiveness is the
// usefulness of a wildcard; a failed check names one uncovered pattern.
// Why and how:
// The binder (SEM062/SEM065) and the HIR verifier's scalar re-proof (HIR085) call this
// module, so the two phases share one algorithm; the verifier re-proves only scalar
// subjects today (HIR-MATCH-COVERAGE-001 extends it). The check is type-directed: each
// column's value space comes from a caller-supplied `space` function (the subject's
// definition, never the pattern's own claims), so a pattern of an unexpected kind only
// ever removes coverage. Scalar columns split their domain at the arms' interval
// boundaries, so every piece is either wholly inside or wholly outside each arm.
namespace Buk.Semantics

open Buk.Base

/// A pattern reduced to what coverage needs: bindings are wildcards and scalar bounds
/// are positions on the integer line. Product fields name their definition fields;
/// an omitted field is a wildcard.
type CoveragePattern =
    | CoverAny
    | CoverInterval of bigint * bigint
    | CoverBoolean of bool
    | CoverCase of CaseId * CoveragePattern list
    | CoverProduct of (FieldId * CoveragePattern) list

type CoverageCase =
    { CaseId: CaseId
      Name: string
      Payload: TypeId list }

type CoverageField =
    { FieldId: FieldId
      Name: string
      Type: TypeId }

/// The values of one pattern column. An open space has no finite constructor set
/// (flags, generic parameters, foreign opaque types): only a wildcard covers it.
type CoverageSpace =
    | ScalarSpace of isRune: bool * domain: (bigint * bigint) list
    | BooleanSpace
    | CaseSpace of CoverageCase list
    | ProductSpace of name: string * isTuple: bool * fields: CoverageField list
    | OpenSpace

/// The shape facts a phase supplies about one type definition; the space policy that
/// reads them lives in `PatternCoverage.space`, so the binder and the HIR verifier map
/// their own definitions into this view and never decide coverage spaces themselves.
type CoverageKind =
    | SumKind
    | FlagsKind
    | StructKind
    | TupleKind
    | OpaqueKind of visible: bool
    | ViewKind of payload: TypeId
    | OtherKind

type CoverageDefinition =
    { Name: string
      Kind: CoverageKind
      Fields: CoverageField list
      Cases: CoverageCase list }

[<RequireQualifiedAccess>]
module PatternCoverage =
    let rec ofBound pattern =
        match pattern with
        | BoundWildcard
        | BoundBinding _ -> CoverAny
        | BoundScalarPattern(_, lower, upper) -> CoverInterval(ScalarPattern.key lower, ScalarPattern.key upper)
        | BoundBooleanPattern value -> CoverBoolean value
        | BoundCasePattern(_, caseId, payload) -> CoverCase(caseId, payload |> List.map ofBound)
        | BoundProductPattern(_, fields) ->
            CoverProduct(fields |> List.map (fun (fieldId, field) -> fieldId, ofBound field))

    /// The space of an integer or Rune type, and open for every other type. The HIR
    /// verifier's scalar re-proof (HIR085) uses exactly this space.
    let scalarSpace (builtins: BuiltinTypes) typeId =
        match ScalarPattern.shape builtins typeId with
        | Some _ -> ScalarSpace((typeId = builtins.Rune), ScalarPattern.domain builtins typeId)
        | None -> OpenSpace

    /// The one coverage-space policy. A view matches the cases and fields of its
    /// payload. Unions and enums are their cases (an empty one is uninhabited); flags
    /// values combine atoms, so their cases are not a partition and the space is open.
    /// Structs, tuples and an opaque type whose representation the matching code may
    /// see are products; everything else (generic parameters, foreign opaque types) is
    /// open.
    let rec space (builtins: BuiltinTypes) (definition: TypeId -> CoverageDefinition option) typeId =
        match scalarSpace builtins typeId with
        | OpenSpace when typeId = builtins.Bool -> BooleanSpace
        | OpenSpace ->
            match definition typeId with
            | Some { Kind = ViewKind payload } -> space builtins definition payload
            | Some { Kind = SumKind; Cases = cases } -> CaseSpace cases
            | Some({ Kind = TupleKind } as owner) -> ProductSpace(owner.Name, true, owner.Fields)
            | Some({ Kind = StructKind } as owner)
            | Some({ Kind = OpaqueKind true } as owner) -> ProductSpace(owner.Name, false, owner.Fields)
            | _ -> OpenSpace
        | scalar -> scalar

    /// The binder's view of its semantic definitions (`localOpaque` says which opaque
    /// types the matching module may destructure).
    let definitionSpace
        (builtins: BuiltinTypes)
        (definition: TypeId -> SemanticTypeDefinition option)
        (localOpaque: TypeId -> bool)
        =
        let view (owner: SemanticTypeDefinition) =
            { Name = owner.Name
              Kind =
                match owner.Kind with
                | ViewType payload
                | MutViewType payload -> ViewKind payload
                | FlagsEnumType -> FlagsKind
                | UnionType
                | EnumType -> SumKind
                | TupleType _ -> TupleKind
                | StructType
                | ViewStructType -> StructKind
                | OpaqueType _ -> OpaqueKind(localOpaque owner.TypeId)
                | _ -> OtherKind
              Fields =
                owner.Fields
                |> List.map (fun field ->
                    { FieldId = field.FieldId
                      Name = field.Name
                      Type = field.Type })
              Cases =
                owner.Cases
                |> List.map (fun case ->
                    { CaseId = case.CaseId
                      Name = case.Name
                      Payload = case.Fields |> List.map _.Type }) }

        space builtins (definition >> Option.map view)

    // One constructor of a column: a scalar piece, a Boolean, a case or the single
    // product constructor. Pieces come from splitting, so containment is all-or-nothing.
    type private Constructor =
        | Piece of bigint * bigint
        | Truth of bool
        | Case of CoverageCase
        | Product of name: string * isTuple: bool * fields: CoverageField list

    let private childTypes constructor =
        match constructor with
        | Piece _
        | Truth _ -> []
        | Case case -> case.Payload
        | Product(_, _, fields) -> fields |> List.map _.Type

    // The children a pattern contributes under a constructor, or None when the
    // pattern cannot match that constructor's values.
    let private children constructor pattern =
        match constructor, pattern with
        | _, CoverAny -> Some(childTypes constructor |> List.map (fun _ -> CoverAny))
        | Piece(first, last), CoverInterval(lower, upper) when lower <= first && last <= upper -> Some []
        | Truth value, CoverBoolean candidate when value = candidate -> Some []
        | Case case, CoverCase(caseId, payload) when caseId = case.CaseId && payload.Length = case.Payload.Length ->
            Some payload
        | Product(_, _, fields), CoverProduct named ->
            let named = Map.ofList named

            Some(
                fields
                |> List.map (fun field -> Map.tryFind field.FieldId named |> Option.defaultValue CoverAny)
            )
        | _ -> None

    let private scalarText isRune (value: bigint) =
        if not isRune then
            string value
        elif value >= 32I && value <= 126I && value <> 39I && value <> 92I then
            $"'{char (int value)}'"
        else
            $"'\\u{{{(int value):X}}}'"

    let private render isRune constructor (witness: string list) =
        match constructor with
        | Piece(first, last) when first = last -> scalarText isRune first
        | Piece(first, last) -> $"{scalarText isRune first}..={scalarText isRune last}"
        | Truth value -> if value then "true" else "false"
        | Case case when witness.IsEmpty -> $".{case.Name}"
        | Case case -> $""".{case.Name}({String.concat ", " witness})"""
        | Product(_, true, _) -> $"""({String.concat ", " witness})"""
        | Product(name, false, fields) ->
            let named =
                List.zip fields witness
                |> List.filter (fun (_, text) -> text <> "_")
                |> List.map (fun (field, text) -> $"{field.Name}: {text}")

            match named with
            | [] -> $"{name} {{ .. }}"
            | named when named.Length = fields.Length -> $"""{name} {{ {String.concat ", " named} }}"""
            | named -> $"""{name} {{ {String.concat ", " named}, .. }}"""

    // Splits the target intervals at every arm-interval boundary inside them. The
    // result is ascending and disjoint, and every arm interval either contains a piece
    // or misses it entirely.
    let private pieces (targets: (bigint * bigint) list) (intervals: (bigint * bigint) list) =
        let cuts =
            intervals
            |> List.collect (fun (lower, upper) -> [ lower; upper + 1I ])
            |> List.distinct
            |> List.sort

        targets
        |> List.collect (fun (first, last) ->
            let inside = cuts |> List.filter (fun cut -> cut > first && cut <= last)

            (first :: inside, inside |> List.map (fun cut -> cut - 1I) |> (fun ends -> ends @ [ last ]))
            ||> List.zip)

    // The first maximal sub-interval of a target that no interval covers, by one
    // ascending sweep. Used for the last column, where no piece needs recursion.
    let private firstGap (intervals: (bigint * bigint) list) (first: bigint, last: bigint) =
        let mutable next = first
        let mutable gap = None

        for lower, upper in intervals |> List.sortBy fst do
            if gap.IsNone && next <= last then
                if lower > next then
                    gap <- Some(next, min last (lower - 1I))
                elif upper >= next then
                    next <- upper + 1I

        match gap with
        | Some gap -> Some gap
        | None when next <= last -> Some(next, last)
        | None -> None

    // Usefulness (Maranget): Some witness row when some value matched by `vector`
    // escapes every row of the matrix, None otherwise. Rows and vector have one
    // pattern per column; `types` gives each column's type. The witness holds one
    // rendered pattern per column. Work grows with the product of the constructors
    // tried per column times the rows, so `checkWork` (charged per row visited) bounds
    // hostile inputs.
    let private useful checkWork (space: TypeId -> CoverageSpace) =
        // Whether a type has a value: a case whose payload is all inhabited, every field
        // of a product, any scalar, Boolean or open type. The answer is the least fixed
        // point over the types reachable from the one asked: every undecided reachable
        // type starts uninhabited and becomes inhabited once a value can be built from
        // types already known inhabited, so `union Loop { A(Loop) }` is uninhabited.
        // Each type's space is read once and every answer, positive or negative, is
        // final, so a type is decided at most once per coverage question and the work
        // is bounded by the reachable types times the rounds (charged to `checkWork`).
        let known = System.Collections.Generic.Dictionary<TypeId, bool>()

        let inhabited typeId =
            if not (known.ContainsKey typeId) then
                let spaces = System.Collections.Generic.Dictionary<TypeId, CoverageSpace>()
                let pending = System.Collections.Generic.Stack<TypeId>()
                pending.Push typeId

                while pending.Count > 0 do
                    let current = pending.Pop()

                    if not (known.ContainsKey current) && not (spaces.ContainsKey current) then
                        checkWork ()
                        let currentSpace = space current
                        spaces[current] <- currentSpace

                        match currentSpace with
                        | CaseSpace cases ->
                            for case in cases do
                                for payload in case.Payload do
                                    pending.Push payload
                        | ProductSpace(_, _, fields) ->
                            for field in fields do
                                pending.Push field.Type
                        | _ -> ()

                let built = System.Collections.Generic.HashSet<TypeId>()

                let has typeId =
                    match known.TryGetValue typeId with
                    | true, answer -> answer
                    | _ -> built.Contains typeId

                let mutable changed = true

                while changed do
                    changed <- false

                    for entry in spaces do
                        if not (built.Contains entry.Key) then
                            checkWork ()

                            let buildable =
                                match entry.Value with
                                | ScalarSpace(_, domain) -> not domain.IsEmpty
                                | BooleanSpace
                                | OpenSpace -> true
                                | CaseSpace cases -> cases |> List.exists (fun case -> case.Payload |> List.forall has)
                                | ProductSpace(_, _, fields) -> fields |> List.forall (fun field -> has field.Type)

                            if buildable then
                                built.Add entry.Key |> ignore
                                changed <- true

                for entry in spaces do
                    known[entry.Key] <- built.Contains entry.Key

            known[typeId]

        let rec go (types: TypeId list) (rows: CoveragePattern list list) (vector: CoveragePattern list) =
            // One unit per row a node visits, so the budget tracks the list work below.
            checkWork ()

            for _ in rows do
                checkWork ()

            match types, vector with
            | [], _
            | _, [] -> if rows.IsEmpty then Some [] else None
            | columnType :: restTypes, head :: tail ->
                let heads = rows |> List.map List.head

                let specialize isRune constructor =
                    let rows =
                        rows
                        |> List.choose (fun row ->
                            children constructor row.Head |> Option.map (fun inner -> inner @ row.Tail))

                    match children constructor head with
                    | None -> None
                    | Some inner ->
                        go (childTypes constructor @ restTypes) rows (inner @ tail)
                        |> Option.map (fun witness ->
                            let arity = (childTypes constructor).Length
                            render isRune constructor (List.take arity witness) :: List.skip arity witness)

                let defaultRows () =
                    rows
                    |> List.choose (fun row ->
                        match row.Head with
                        | CoverAny -> Some row.Tail
                        | _ -> None)

                if head = CoverAny && heads |> List.forall ((=) CoverAny) then
                    // An uninhabited column has no value to escape the rows; with no
                    // rows that is the only way a wildcard is not useful.
                    if rows.IsEmpty && not (inhabited columnType) then
                        None
                    else
                        go restTypes (rows |> List.map List.tail) tail
                        |> Option.map (fun witness -> "_" :: witness)
                else
                    match space columnType with
                    | ScalarSpace(isRune, domain) ->
                        let targets =
                            match head with
                            | CoverInterval(lower, upper) -> [ lower, upper ]
                            | CoverAny -> domain
                            | _ -> []

                        let intervals =
                            heads
                            |> List.choose (function
                                | CoverInterval(lower, upper) -> Some(lower, upper)
                                | _ -> None)

                        if restTypes.IsEmpty && tail.IsEmpty then
                            // Last column: a piece is useful exactly when no row covers it.
                            if heads |> List.contains CoverAny then
                                None
                            else
                                targets
                                |> List.tryPick (firstGap intervals)
                                |> Option.map (fun gap -> [ render isRune (Piece gap) [] ])
                        else
                            pieces targets intervals |> List.tryPick (Piece >> specialize isRune)
                    | BooleanSpace ->
                        match head with
                        | CoverBoolean value -> specialize false (Truth value)
                        | _ -> [ false; true ] |> List.tryPick (Truth >> specialize false)
                    | CaseSpace cases ->
                        match head with
                        | CoverCase(caseId, _) ->
                            cases
                            |> List.tryFind (fun case -> case.CaseId = caseId)
                            |> Option.bind (Case >> specialize false)
                        | _ -> cases |> List.tryPick (Case >> specialize false)
                    | ProductSpace(name, isTuple, fields) -> specialize false (Product(name, isTuple, fields))
                    | OpenSpace ->
                        // No finite constructor set: a wildcard is covered only by
                        // wildcard rows; any other pattern is compared structurally, so a
                        // repeated identical arm is still unreachable.
                        match head with
                        | CoverAny -> go restTypes (defaultRows ()) tail
                        | _ ->
                            let rows =
                                rows
                                |> List.choose (fun row ->
                                    if row.Head = CoverAny || row.Head = head then
                                        Some row.Tail
                                    else
                                        None)

                            go restTypes rows tail
                        |> Option.map (fun witness -> "_" :: witness)

        go

    /// One pattern of the subject type that no unconditioned row matches, rendered as
    /// source (`.Wrap(.B(_))`, `0..=9`), or None when the rows are exhaustive.
    let missing checkWork space subjectType (rows: CoveragePattern list) =
        useful checkWork space [ subjectType ] (rows |> List.map List.singleton) [ CoverAny ]
        |> Option.map List.head

    /// Whether a pattern matches some value that the earlier unconditioned rows do not;
    /// an arm whose pattern is not reachable is dead.
    let reachable checkWork space subjectType (rows: CoveragePattern list) pattern =
        (useful checkWork space [ subjectType ] (rows |> List.map List.singleton) [ pattern ]).IsSome
