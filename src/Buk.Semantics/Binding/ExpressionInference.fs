// What this file is:
// ExpressionInference owns the current selected-function contextual type inference.
// What it does:
// Matches actual and expected callable, tuple and application shapes, combines
// explicit/prior/result evidence, and identifies still-open generic types.
// Why and how:
// This is the existing finite local algorithm, including unique constructor-slot
// selection and explicit-argument precedence. It reads the live source application
// index and shared catalog; only the catalog interns inferred constructor identities.
// The caller adopts the context cell in finally, including allocations preceding
// failure. There is no declaration/body callback or deferred whole-call solver.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax
open System.Collections.Generic

[<RequireQualifiedAccess>]
module internal ExpressionInference =
    open BindingModel

    let inferArguments
        catalog
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        builtins
        (context: SemanticContext ref)
        (tree: SyntaxTree)
        (template: FunctionHeader)
        explicitArguments
        priorInferred
        actualTypes
        expectedResult
        =
        let requestConstructor templateTypeId arguments =
            let typeId, next =
                SemanticTypeCatalog.requestConstructor catalog context.Value templateTypeId arguments

            context.Value <- next
            typeId

        let genericIds = template.GenericParameters |> List.map _.TypeId |> Set.ofList

        let tryCallable typeId =
            SemanticTypeCatalog.knownCallables catalog
            |> Seq.tryPick (fun definition ->
                if definition.TypeId = typeId then
                    match definition.Kind with
                    | CallableType contract -> Some contract
                    | _ -> None
                else
                    None)

        let tryTuple typeId =
            SemanticTypeCatalog.knownTuples catalog
            |> Seq.tryPick (fun definition ->
                if definition.TypeId = typeId then
                    match definition.Kind with
                    | TupleType elements -> Some elements
                    | _ -> None
                else
                    None)

        let rec infer visiting expected actual =
            if genericIds.Contains expected then
                [ expected, actual ]
            elif Set.contains expected visiting then
                []
            else
                match tryCallable expected, tryCallable actual, tryTuple expected, tryTuple actual with
                | _, _, Some expectedElements, Some actualElements when expectedElements.Length = actualElements.Length ->
                    List.zip expectedElements actualElements
                    |> List.collect (fun (nestedExpected, nestedActual) ->
                        infer (Set.add expected visiting) nestedExpected nestedActual)
                | Some expectedCallable, Some actualCallable, _, _ when
                    (match expectedCallable.Invocation, actualCallable.Invocation with
                     | Look, Look
                     | Change, (Look | Change)
                     | Take, _ -> true
                     | _ -> false)
                    && expectedCallable.ParameterModes = actualCallable.ParameterModes
                    && expectedCallable.ParameterTypes.Length = actualCallable.ParameterTypes.Length
                    && expectedCallable.FailureType.IsSome = actualCallable.FailureType.IsSome
                    ->
                    [ yield!
                          List.zip expectedCallable.ParameterTypes actualCallable.ParameterTypes
                          |> List.collect (fun (nestedExpected, nestedActual) ->
                              infer (Set.add expected visiting) nestedExpected nestedActual)
                      yield! infer (Set.add expected visiting) expectedCallable.ResultType actualCallable.ResultType
                      match expectedCallable.FailureType, actualCallable.FailureType with
                      | Some nestedExpected, Some nestedActual ->
                          yield! infer (Set.add expected visiting) nestedExpected nestedActual
                      | _ -> () ]
                | _ ->
                    match applications.TryGetValue expected, applications.TryGetValue actual with
                    | (true, ({ Template = ParameterTemplate parameter } as expectedApplication)),
                      (true, actualApplication) when
                        genericIds.Contains parameter.TypeId
                        && match parameter.Kind with
                           | ConstructorKind arity ->
                               arity = expectedApplication.Arguments.Length
                               && arity <= actualApplication.Arguments.Length
                           | _ -> false
                        ->
                        let rec compatible visiting expected actual =
                            expected = actual
                            || genericIds.Contains expected
                            || (not (Set.contains expected visiting)
                                && match applications.TryGetValue expected, applications.TryGetValue actual with
                                   | (true, expectedApplication), (true, actualApplication) ->
                                       (SemanticTypeCatalog.templateId builtins) expectedApplication.Template = (SemanticTypeCatalog.templateId
                                           builtins)
                                           actualApplication.Template
                                       && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                       && (List.zip expectedApplication.Arguments actualApplication.Arguments
                                           |> List.forall (fun (nestedExpected, nestedActual) ->
                                               compatible (Set.add expected visiting) nestedExpected nestedActual))
                                   | _ -> false)

                        let rec choose count start =
                            if count = 0 then
                                [ [] ]
                            else
                                [ for index in start .. actualApplication.Arguments.Length - count do
                                      for rest in choose (count - 1) (index + 1) do
                                          yield index :: rest ]

                        let candidates =
                            choose expectedApplication.Arguments.Length 0
                            |> List.filter (fun indexes ->
                                List.zip
                                    expectedApplication.Arguments
                                    (indexes |> List.map (fun index -> actualApplication.Arguments[index]))
                                |> List.forall (fun (nestedExpected, nestedActual) ->
                                    compatible Set.empty nestedExpected nestedActual))

                        match candidates with
                        | [ indexes ] ->
                            let openIndexes = indexes |> Set.ofList

                            let constructor =
                                requestConstructor
                                    ((SemanticTypeCatalog.templateId builtins) actualApplication.Template)
                                    (actualApplication.Arguments
                                     |> List.mapi (fun index argument ->
                                         if openIndexes.Contains index then None else Some argument))

                            (parameter.TypeId, constructor)
                            :: (List.zip
                                    expectedApplication.Arguments
                                    (indexes |> List.map (fun index -> actualApplication.Arguments[index]))
                                |> List.collect (fun (nestedExpected, nestedActual) ->
                                    infer (Set.add expected visiting) nestedExpected nestedActual))
                        | _ -> []
                    | (true, expectedApplication), (true, actualApplication) when
                        (SemanticTypeCatalog.templateId builtins) expectedApplication.Template = (SemanticTypeCatalog.templateId
                            builtins)
                            actualApplication.Template
                        && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                        ->
                        List.zip expectedApplication.Arguments actualApplication.Arguments
                        |> List.collect (fun (nestedExpected, nestedActual) ->
                            infer (Set.add expected visiting) nestedExpected nestedActual)
                    | _ -> []

        let explicit =
            List.zip template.GenericParameters explicitArguments
            |> List.choose (fun (parameter, argument) ->
                argument |> Option.map (fun argument -> parameter.TypeId, argument))

        let explicitlyBound = explicit |> List.map fst |> Set.ofList

        let prior =
            List.zip template.GenericParameters priorInferred
            |> List.choose (fun (parameter, argument) ->
                argument |> Option.map (fun argument -> parameter.TypeId, argument))

        let inferred =
            explicit
            @ ((prior
                @ (actualTypes
                   |> List.collect (fun (index, actual) -> infer Set.empty template.ParameterTypes[index] actual))
                @ (expectedResult
                   |> Option.map (infer Set.empty template.ResultType)
                   |> Option.defaultValue []))
               |> List.filter (fst >> explicitlyBound.Contains >> not))
            |> List.groupBy fst

        let conflict =
            inferred
            |> List.exists (snd >> List.map snd >> List.distinct >> List.length >> (<) 1)

        let arguments =
            template.GenericParameters
            |> List.map (fun parameter ->
                inferred
                |> List.tryFind (fst >> (=) parameter.TypeId)
                |> Option.bind (snd >> List.tryHead)
                |> Option.map snd)

        if conflict then
            Error(
                diagnostic
                    "SEM083"
                    tree
                    template.Syntax.Range
                    $"generic function '{template.Name}' requires type arguments"
            )
        else
            Ok arguments

    let containsInferenceType
        catalog
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        builtins
        (genericIds: Set<TypeId>)
        typeId
        =
        let tryCallable typeId =
            SemanticTypeCatalog.knownCallables catalog
            |> Seq.tryPick (fun definition ->
                if definition.TypeId = typeId then
                    match definition.Kind with
                    | CallableType contract -> Some contract
                    | _ -> None
                else
                    None)

        let tryTuple typeId =
            SemanticTypeCatalog.knownTuples catalog
            |> Seq.tryPick (fun definition ->
                if definition.TypeId = typeId then
                    match definition.Kind with
                    | TupleType elements -> Some elements
                    | _ -> None
                else
                    None)

        let rec contains visiting current =
            genericIds.Contains current
            || (not (Set.contains current visiting)
                && match tryCallable current with
                   | Some contract ->
                       [ yield! contract.ParameterTypes
                         yield contract.ResultType
                         yield! contract.FailureType |> Option.toList ]
                       |> List.exists (contains (Set.add current visiting))
                   | None ->
                       match tryTuple current with
                       | Some elements -> elements |> List.exists (contains (Set.add current visiting))
                       | None ->
                           match applications.TryGetValue current with
                           | true, application ->
                               genericIds.Contains((SemanticTypeCatalog.templateId builtins) application.Template)
                               || (application.Arguments |> List.exists (contains (Set.add current visiting)))
                           | _ -> false)

        contains Set.empty typeId

    let completeArguments tree (target: FunctionHeader) arguments =
        if arguments |> List.exists Option.isNone then
            Error(
                diagnostic "SEM083" tree target.Syntax.Range $"generic function '{target.Name}' requires type arguments"
            )
        else
            Ok(arguments |> List.choose id)

    // The caller allocates the domain only after this slot is admitted.
    let generativeSlot tree range (target: FunctionHeader) (explicitArguments: TypeId option list) =
        match target.GenerativeParameter with
        | None -> Ok None
        | Some parameter ->
            let index =
                target.GenericParameters
                |> List.map _.TypeId
                |> ScopedRuntimeDomain.tryMarkerIndex parameter
                |> Option.get

            if explicitArguments[index].IsSome then
                Error(
                    diagnostic
                        "SEM309"
                        tree
                        range
                        $"generative parameter '{target.GenericParameters[index].Name}' is compiler-created"
                )
            else
                Ok(Some index)

    let inferenceTypes (target: FunctionHeader) =
        target.GenericParameters
        |> List.choose (fun parameter ->
            if target.GenerativeParameter = Some parameter.TypeId then
                None
            else
                Some parameter.TypeId)
        |> Set.ofList

    let suppliedArguments (target: FunctionHeader) explicitArguments =
        List.zip target.GenericParameters explicitArguments
        |> List.choose (fun (parameter, argument) ->
            argument |> Option.map (fun argument -> parameter.TypeId, argument))

    let generativeDomain (target: FunctionHeader) explicitArguments =
        target.GenerativeParameter
        |> Option.bind (fun parameter ->
            target.GenericParameters
            |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
            |> Option.bind (fun index -> explicitArguments |> List.tryItem index)
            |> Option.flatten)

    // Last indexed pass wins, and absent slots retain the original target type.
    let actualArgumentTypes (target: FunctionHeader) (values: BoundExpression list) =
        values
        |> List.choose (fun value ->
            match value.Kind with
            | BoundPass(index, _, _, _, _) -> Some(index, value.Type)
            | _ -> None)
        |> Map.ofList
        |> fun byIndex ->
            [ 0 .. target.ParameterTypes.Length - 1 ]
            |> List.map (fun index -> Map.tryFind index byIndex |> Option.defaultValue target.ParameterTypes[index])
