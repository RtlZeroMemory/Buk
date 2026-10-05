// What this file is:
// The canonical HIR provenance collector for borrowed pattern bindings.
// What it does:
// Carries borrowed subject authority through field, index and view projections
// into pattern locals for every downstream verifier.
// Why and how:
// HIR owns the semantic shape; MIR consumes this one result instead of
// reimplementing the ownership walk against its lowered representation. HIR
// verification shares complete body products on first demand within its frozen
// invocation; raw callers still derive them with their own current catalogs.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type internal HirBorrowedLocals =
    { Pattern: Set<LocalId>
      Ownership: Set<LocalId> }

[<RequireQualifiedAccess>]
module HirBorrowedFacts =
    let borrowedPatternLocals
        (genericParameterTypes: Set<TypeId>)
        (copyBound: CopyBounds<TypeId>)
        (builtins: BuiltinTypes)
        (fixedArrays: Map<TypeId, HirFixedArray>)
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (body: HirBody)
        =
        let dispositionCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, copyBound)

        let isBorrowedType typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(HirView _)
            | Some(HirMutView _) -> true
            | _ -> not (dispositionCopy typeId)

        let isBorrowingView typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(HirView _)
            | Some(HirMutView _) -> true
            | _ -> false

        // A Look parameter of an unproven type parameter is borrowed like a non-Copy
        // value, and so is a local bound to one (GC4): `let y = x` is its alias. A
        // `requires T: Copy` bound proves the value Copy: a binding of it is a copy.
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
            | HirBinding(local, _) -> [ local ]
            | HirCasePattern(_, _, payload) -> payload |> List.collect patternLocals
            | HirProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
            | _ -> []

        let rec subjectRoot (candidate: HirExpression) =
            match candidate.Kind with
            | HirLocal local -> Some local
            | HirField(receiver, _) -> subjectRoot receiver
            | HirBinary(receiver, HirFixedArrayIndex, _) -> subjectRoot receiver
            | HirTransfer(false, _, nested)
            | HirPass(_, _, false, _, nested)
            | HirUnary(HirViewRead, nested) -> subjectRoot nested
            | _ -> None

        let rec expressionTree (expression: HirExpression) =
            expression :: (HirExpression.children expression |> List.collect expressionTree)

        let rec statementExpressions statements =
            statements
            |> List.collect (function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> [ value ]
                | HirFieldAssignment(target, value, _) -> [ target; value ]
                | HirIf(condition, yes, no, _) -> condition :: statementExpressions yes @ statementExpressions no
                | HirWhile(condition, nested, _) -> condition :: statementExpressions nested
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> statementExpressions nested
                | _ -> [])

        let rec stores statements =
            statements
            |> List.collect (function
                | HirLocalDeclaration(local, _, value, _)
                | HirAssignment(local, value, _) -> [ local, value ]
                | HirIf(_, yes, no, _) -> stores yes @ stores no
                | HirWhile(_, nested, _)
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> stores nested
                | _ -> [])

        let expressions =
            statementExpressions body.Statements |> List.collect expressionTree

        let localStores = stores body.Statements

        let mutable borrowed = Set.union direct changeRoots
        let mutable changed = true

        let add locals =
            let next = Set.union borrowed locals

            if next <> borrowed then
                borrowed <- next
                changed <- true

        while changed do
            changed <- false

            for expression in expressions do
                match expression.Kind with
                | HirIs(subject, _, pattern, _, _) when isBorrowingView subject.Type ->
                    add (patternLocals pattern |> Set.ofList)
                | HirMatch(subject, _, arms, _) when isBorrowingView subject.Type ->
                    arms |> List.collect (fun arm -> patternLocals arm.Pattern) |> Set.ofList |> add
                | HirIs(subject, _, pattern, _, _) when
                    isBorrowedType subject.Type
                    && subjectRoot subject
                       |> Option.exists (fun root -> borrowed.Contains root || changeRoots.Contains root)
                    ->
                    add (patternLocals pattern |> Set.ofList)
                | HirMatch(subject, _, arms, _) when
                    isBorrowedType subject.Type
                    && subjectRoot subject
                       |> Option.exists (fun root -> borrowed.Contains root || changeRoots.Contains root)
                    ->
                    arms |> List.collect (fun arm -> patternLocals arm.Pattern) |> Set.ofList |> add
                | _ -> ()

            for local, value in localStores do
                if
                    subjectRoot value
                    |> Option.exists (fun root -> borrowed.Contains root || changeRoots.Contains root)
                then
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

    let borrowedOwnershipLocals genericParameterTypes copyBound builtins fixedArrays typeDefinitions body =
        borrowedPatternLocals genericParameterTypes copyBound builtins fixedArrays typeDefinitions body
        |> fun borrowed -> ownershipLocals borrowed body

    // All five catalogs freeze before the sequential body checks. Exact body
    // references share the complete fixed point across expression, condition and
    // statement recursion. No body is walked before its first existing demand;
    // failed derivation publishes nothing. Copy retains each root's independent
    // graph limits, and ownership/unsafe/normalization state is never captured.
    // This closure belongs to the verifier invocation, not its accepted output.
    let internal createQueries genericParameterTypes copyBound builtins fixedArrays typeDefinitions =
        let products = Dictionary<HirBody, HirBorrowedLocals>(HashIdentity.Reference)

        fun body ->
            match products.TryGetValue body with
            | true, product -> product
            | _ ->
                let pattern =
                    borrowedPatternLocals genericParameterTypes copyBound builtins fixedArrays typeDefinitions body

                let product =
                    { Pattern = pattern
                      Ownership = ownershipLocals pattern body }

                products.Add(body, product)
                product
