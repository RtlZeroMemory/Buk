// What this file is:
// TypeSyntaxBinding owns source type-token classification and local alias admission.
// What it does:
// Prepares finite token demands, assigns alias arguments and caches resolved aliases.
// Why and how:
// The declaration driver performs recursive type and constant demands. This owner
// retains no resolver; alias cycles use the existing ordered active-name chain and
// only successful aliases are cached. Source depth accounting stays at the demand.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal TypeSyntaxBinding =
    open BindingModel

    type State =
        private
            { Resolved: Dictionary<string, SemanticTypeAlias>
              Active: ResizeArray<string> }

    let create () =
        { Resolved = Dictionary<string, SemanticTypeAlias>(StringComparer.Ordinal)
          Active = ResizeArray<string>() }

    let beginAlias state tree (alias: TypeAliasHeader) =
        match state.Resolved.TryGetValue alias.Name with
        | true, value -> Some(Ok value)
        | _ when state.Active.Contains alias.Name ->
            let chain = (state.Active |> Seq.toList) @ [ alias.Name ] |> String.concat " -> "
            Some(Error(diagnostic "SEM292" tree alias.Syntax.Range $"recursive type alias normalization: {chain}"))
        | _ ->
            state.Active.Add alias.Name
            None

    let finishAlias state (alias: TypeAliasHeader) result =
        let resolved =
            result
            |> Result.map (fun target ->
                { Name = alias.Name
                  Exported = alias.Syntax.ExportKeyword.IsSome
                  Imported = false
                  Parameters = alias.Parameters
                  TargetTypeId = target })

        state.Active.RemoveAt(state.Active.Count - 1)

        resolved
        |> Result.map (fun value ->
            state.Resolved[value.Name] <- value
            value)

    let splitArguments (tokens: Token list) =
        let result = ResizeArray<Token list>()
        let current = ResizeArray<Token>()
        let mutable depth = 0

        for token in tokens do
            match token.Kind with
            | LeftBracket ->
                depth <- depth + 1
                current.Add token
            | RightBracket ->
                depth <- depth - 1
                current.Add token
            | Comma when depth = 0 ->
                result.Add(current |> Seq.toList)
                current.Clear()
            | _ -> current.Add token

        result.Add(current |> Seq.toList)
        result |> Seq.toList


    let collectAliasResults values =
        match
            values
            |> List.tryPick (function
                | Error problem -> Some problem
                | Ok _ -> None)
        with
        | Some problem -> Error problem
        | None -> Ok(values |> List.choose Result.toOption)

    let assignAliasArguments
        tree
        (name: Token)
        (parameters: SemanticGenericParameter list)
        (arguments: Token list list)
        =
        let assigned = Array.create parameters.Length None
        let mutable nextPosition = 0
        let mutable labeled = false
        let mutable problem = None

        for argument in arguments do
            match argument with
            | label :: colon :: value when label.Kind = Identifier && colon.Kind = Colon && not value.IsEmpty ->
                labeled <- true

                match parameters |> List.tryFindIndex (_.Name >> (=) label.Text) with
                | None ->
                    problem <-
                        Some(
                            diagnostic
                                "SEM287"
                                tree
                                label.Range
                                $"unknown generic parameter '{label.Text}' on type alias '{name.Text}'"
                        )
                | Some index when assigned[index].IsSome ->
                    problem <-
                        Some(
                            diagnostic
                                "SEM288"
                                tree
                                label.Range
                                $"generic parameter '{label.Text}' is supplied more than once"
                        )
                | Some index -> assigned[index] <- Some value
            | _ when labeled ->
                problem <-
                    Some(
                        diagnostic
                            "SEM289"
                            tree
                            name.Range
                            "positional generic arguments must precede labeled arguments"
                    )
            | _ when nextPosition < assigned.Length ->
                assigned[nextPosition] <- Some argument
                nextPosition <- nextPosition + 1
            | _ ->
                problem <-
                    Some(
                        diagnostic
                            "SEM076"
                            tree
                            name.Range
                            $"type alias '{name.Text}' expects {parameters.Length} arguments"
                    )

        if problem.IsNone && assigned |> Array.exists Option.isNone then
            problem <-
                Some(
                    diagnostic
                        "SEM290"
                        tree
                        name.Range
                        $"type alias '{name.Text}' is missing required generic arguments"
                )

        match problem with
        | Some problem -> Error problem
        | None -> Ok(assigned |> Array.toList |> List.choose id)

    type TokenDemand =
        | NamedTokens of Token * Token list list
        | FixedArrayTokens of Token list * Token list

    // Bracket classification preserves the first outer semicolon. The driver
    // parses/evaluates the extent before resolving the element type.
    let classifyTokens tree (tokens: Token list) =
        match tokens with
        | { Kind = LeftBracket } :: rest when not rest.IsEmpty && (List.last rest).Kind = RightBracket ->
            let inner = rest |> List.take (rest.Length - 1)
            let mutable depth = 0
            let mutable separator = None

            inner
            |> List.iteri (fun index token ->
                match token.Kind with
                | LeftBracket -> depth <- depth + 1
                | RightBracket -> depth <- depth - 1
                | Semicolon when depth = 0 && separator.IsNone -> separator <- Some index
                | _ -> ())

            match separator with
            | Some index when index > 0 && index + 1 < inner.Length ->
                Ok(FixedArrayTokens(inner |> List.take index, inner |> List.skip (index + 1)))
            | _ -> Error(diagnostic "SEM207" tree (tokens |> List.head).Range "fixed-array type must be '[T; N]'")
        | [ name ] when name.Kind = Identifier -> Ok(NamedTokens(name, []))
        | [ owner; dot; associated ] when owner.Kind = Identifier && dot.Kind = Dot && associated.Kind = Identifier ->
            Ok(
                NamedTokens(
                    { owner with
                        Text = $"{owner.Text}.{associated.Text}" },
                    []
                )
            )
        | name :: rest when
            name.Kind = Identifier
            && rest.Length >= 2
            && rest.Head.Kind = LeftBracket
            && rest[rest.Length - 1].Kind = RightBracket
            ->
            Ok(NamedTokens(name, rest.Tail |> List.take (rest.Length - 2) |> splitArguments))
        | _ ->
            let range =
                tokens
                |> List.tryHead
                |> Option.map _.Range
                |> Option.defaultValue (TextRange.create 0 0)

            Error(diagnostic "SEM078" tree range "generic argument must be a type")
