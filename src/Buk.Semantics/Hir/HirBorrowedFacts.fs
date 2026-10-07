// What this file is:
// The canonical HIR provenance collector for borrowed bindings and result joins.
// What it does:
// Carries borrowed subject authority through projections into pattern locals,
// aliases and match-result locals for downstream verifiers.
// Why and how:
// HIR owns the semantic shape; MIR consumes this result instead of duplicating
// its ownership walk. Queries share complete products only within a frozen
// verification invocation; raw callers derive them from their current catalogs.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type internal HirBorrowedLocals =
    { Pattern: Set<LocalId>
      Ownership: Set<LocalId> }

[<RequireQualifiedAccess>]
module HirBorrowedFacts =
    // Lowering may retain builtin applications without materialized definitions.
    let private kindOf
        (builtins: BuiltinTypes)
        (definitions: Map<TypeId, HirTypeDefinition>)
        (applications: Map<TypeId, HirTypeApplication>)
        typeId
        =
        match Map.tryFind typeId definitions with
        | Some definition -> Some definition.Kind
        | None ->
            Map.tryFind typeId applications
            |> Option.bind (fun application ->
                application.Arguments
                |> List.tryHead
                |> Option.bind (fun payload ->
                    if application.TemplateTypeId = builtins.View then
                        Some(HirView payload)
                    elif application.TemplateTypeId = builtins.MutView then
                        Some(HirMutView payload)
                    elif application.TemplateTypeId = builtins.MutableSpan then
                        Some(HirMutableSpan payload)
                    else
                        None))

    // One classification supplies root provenance, held-field lending and local
    // read types. Tuple fields keep their ordinary destructuring transfer.
    let rec private subjectOrigin kindOf (candidate: HirExpression) =
        match candidate.Kind with
        | HirLocal local -> Some local, false, Some(local, candidate.Type)
        | HirField(receiver, _) ->
            let root, _, _ = subjectOrigin kindOf receiver

            let held =
                match kindOf receiver.Type with
                | Some(HirTuple _) -> false
                | _ -> root.IsSome

            root, held, None
        | HirBinary(receiver, HirFixedArrayIndex, _)
        | HirUnary(HirViewRead, receiver) ->
            let root, _, _ = subjectOrigin kindOf receiver
            root, false, None
        | HirTransfer(false, _, nested)
        | HirPass(_, _, false, _, nested) ->
            let root, held, _ = subjectOrigin kindOf nested
            root, held, None
        | HirMatch(_, _, _, resultLocal) -> Some resultLocal, false, None
        | HirBlockValue(_, tail) -> subjectOrigin kindOf tail
        | _ -> None, false, None

    let rec private stores statements =
        statements
        |> List.collect (function
            | HirLocalDeclaration(local, _, value, _)
            | HirAssignment(local, value, _) -> (local, value) :: expressionStores value
            | HirIf(condition, yes, no, _) -> expressionStores condition @ stores yes @ stores no
            | HirWhile(condition, nested, _) -> expressionStores condition @ stores nested
            | HirLoop(nested, _)
            | HirAwaitFor(nested, _)
            | HirBlock(nested, _) -> stores nested
            | statement -> HirExpression.statementRoots statement |> List.collect expressionStores)

    and private expressionStores expression =
        HirExpression.parts expression
        |> List.collect (function
            | HirPart.Statement statement -> stores [ statement ]
            | HirPart.Expression operand -> expressionStores operand)

    /// A block yields its tail's provenance; aliases in its statements are
    /// established by the body's borrowed-local fixed point before this query.
    let valueIsBorrowed builtins definitions applications (borrowed: Set<LocalId>) (value: HirExpression) =
        let kindOf = kindOf builtins definitions applications
        let root, held, _ = subjectOrigin kindOf value

        let writeToken =
            match kindOf value.Type with
            | Some(HirMutView _ | HirMutableSpan _) -> true
            | _ -> false

        (held && writeToken) || (root |> Option.exists borrowed.Contains)

    let borrowedPatternLocals
        (genericParameterTypes: Set<TypeId>)
        (copyBound: CopyBounds<TypeId>)
        (builtins: BuiltinTypes)
        (fixedArrays: Map<TypeId, HirFixedArray>)
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (applications: Map<TypeId, HirTypeApplication>)
        (isNever: TypeId -> bool)
        (body: HirBody)
        =
        let dispositionCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, copyBound)

        let kindOf = kindOf builtins typeDefinitions applications
        let subjectOrigin = subjectOrigin kindOf

        let subjectRoot value =
            let root, _, _ = subjectOrigin value in root

        let isBorrowedType typeId =
            match kindOf typeId with
            | Some(HirView _ | HirMutView _) -> true
            | _ -> not (dispositionCopy typeId)

        let isBorrowingView typeId =
            match kindOf typeId with
            | Some(HirView _ | HirMutView _) -> true
            | _ -> false

        let writeToken typeId =
            match kindOf typeId with
            | Some(HirMutView _ | HirMutableSpan _) -> true
            | _ -> false

        // An unproven Look type parameter is borrowed (GC4). A contextual Copy
        // bound proves its aliases copies; Change type parameters keep GC4's rule.
        let direct =
            body.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Look && isBorrowedType parameter.Type then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        let changeRoots =
            body.Parameters
            |> List.choose (fun parameter ->
                if
                    parameter.Mode = Change
                    && isBorrowedType parameter.Type
                    && not (genericParameterTypes.Contains parameter.Type)
                then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        let rec patternLocals pattern =
            match pattern with
            | HirBinding(local, _, _) -> [ local ]
            | HirCasePattern(_, _, payload) -> payload |> List.collect patternLocals
            | HirProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
            | HirAlternativePattern members ->
                members |> List.tryHead |> Option.map patternLocals |> Option.defaultValue []
            | _ -> []

        let expressions = HirFacts.bodyExpressions body

        let localTypes =
            expressions
            |> List.choose (fun expression -> let _, _, local = subjectOrigin expression in local)
            |> Map.ofList

        let localStores = stores body.Statements
        let mutable borrowed = Set.union direct changeRoots
        let mutable changed = true

        // A held field token is lent even from an owned holder. A whole-token
        // local read does not establish a loan: a fresh token owner still moves.
        let borrowedValue value =
            valueIsBorrowed builtins typeDefinitions applications borrowed value

        let heldTokenBindings (subject: HirExpression) pattern =
            let rec untaken pattern =
                match pattern with
                | HirBinding(local, false, _) ->
                    if Map.tryFind local localTypes |> Option.exists writeToken then
                        [ local ]
                    else
                        []
                | HirCasePattern(_, _, payload) -> List.collect untaken payload
                | HirProductPattern(_, fields) -> List.collect (snd >> untaken) fields
                | HirAlternativePattern members ->
                    members |> List.tryHead |> Option.map untaken |> Option.defaultValue []
                | _ -> []

            let _, held, _ = subjectOrigin subject
            if held then untaken pattern |> Set.ofList else Set.empty

        let subjectBindings (subject: HirExpression) pattern =
            let allBorrowed =
                isBorrowingView subject.Type
                || (isBorrowedType subject.Type
                    && subjectRoot subject |> Option.exists borrowed.Contains)

            if allBorrowed then
                patternLocals pattern |> Set.ofList
            else
                heldTokenBindings subject pattern

        let add locals =
            let next = Set.union borrowed locals

            if next <> borrowed then
                borrowed <- next
                changed <- true

        while changed do
            changed <- false

            for expression in expressions do
                match expression.Kind with
                | HirIs(subject, _, pattern, _, _) -> add (subjectBindings subject pattern)
                | HirMatch(subject, _, arms, resultLocal) ->
                    arms
                    |> List.map (fun arm -> subjectBindings subject arm.Pattern)
                    |> Set.unionMany
                    |> add
                    // Non-returning arms yield no descriptor. Every live arm
                    // must be lent; an owning sibling must retain its obligation.
                    let live =
                        arms
                        |> List.filter (fun arm ->
                            not (HirFacts.expressionStopsWithFacts isNever arm.Value)
                            && not (arm.Condition |> Option.exists (HirFacts.expressionStopsWithFacts isNever)))

                    if
                        not live.IsEmpty
                        && List.forall (fun (arm: HirMatchArm) -> borrowedValue arm.Value) live
                    then
                        add (Set.singleton resultLocal)
                | _ -> ()

            for local, value in localStores do
                if borrowedValue value then
                    add (Set.singleton local)

        borrowed

    let private ownershipLocals borrowed (body: HirBody) =
        let changeRoots =
            body.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Change then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList

        Set.difference borrowed changeRoots

    let borrowedOwnershipLocals
        genericParameterTypes
        copyBound
        builtins
        fixedArrays
        typeDefinitions
        applications
        isNever
        body
        =
        borrowedPatternLocals
            genericParameterTypes
            copyBound
            builtins
            fixedArrays
            typeDefinitions
            applications
            isNever
            body
        |> fun borrowed -> ownershipLocals borrowed body

    // All catalogs and the authenticated Never query freeze before body checks. Exact body
    // references share the complete fixed point across expression, condition and
    // statement recursion. No body is walked before its first existing demand;
    // failed derivation publishes nothing. Copy retains each root's independent
    // graph limits, and ownership/unsafe/normalization state is never captured.
    // This closure belongs to the verifier invocation, not its accepted output.
    let internal createQueries
        genericParameterTypes
        copyBound
        builtins
        fixedArrays
        typeDefinitions
        applications
        isNever
        =
        let products = Dictionary<HirBody, HirBorrowedLocals>(HashIdentity.Reference)

        fun body ->
            match products.TryGetValue body with
            | true, product -> product
            | _ ->
                let pattern =
                    borrowedPatternLocals
                        genericParameterTypes
                        copyBound
                        builtins
                        fixedArrays
                        typeDefinitions
                        applications
                        isNever
                        body

                let product =
                    { Pattern = pattern
                      Ownership = ownershipLocals pattern body }

                products.Add(body, product)
                product
