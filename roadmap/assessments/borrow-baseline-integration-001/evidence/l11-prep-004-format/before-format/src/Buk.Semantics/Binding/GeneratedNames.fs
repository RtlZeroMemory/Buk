// What this file is:
// GeneratedNames, the origins and names of the closures and defers of one declaration body.
// What it does:
// Walks a declaration body's syntax once, in depth-first source order, numbering its closures
// and defers from zero per kind within their innermost enclosing closure, defer or declaration
// body, and names each from its last step (decision ID1).
// Why and how:
// Binding creates thunks after their bodies and binds some operands out of source order, so a
// creation counter would follow binding order. The walk reads the syntax alone: a body bound by
// itself, an inference round and a whole-package bind give one origin, and an edit outside the
// declaration never changes it. Closure bodies and defer actions are scopes of their own.
// Bracket items keep raw tokens that the binder parses later (an index operand); the walk parses
// each with the binder's parser and walks it in source position, so it sees every closure the
// binder binds. A closure or defer the walk missed is an error result, never an exception.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal GeneratedNames =
    /// The steps of every closure and defer of one body, by the closure expression's or defer
    /// statement's syntax range.
    type BodyOrigins =
        { Closures: IReadOnlyDictionary<TextRange, GeneratedStep list>
          Defers: IReadOnlyDictionary<TextRange, GeneratedStep list> }

    // One scope's counters: the closures and defers directly inside it so far.
    type private Scope =
        { Path: GeneratedStep list
          mutable Closures: int
          mutable Defers: int }

    let private scope path =
        { Path = path
          Closures = 0
          Defers = 0 }

    let rec private part file closures defers (current: Scope) value =
        match value with
        | SyntaxPart.Expression value -> expression file closures defers current value
        | SyntaxPart.Statement value -> statement file closures defers current value

    and private expression
        file
        (closures: Dictionary<TextRange, GeneratedStep list>)
        defers
        (current: Scope)
        (value: ExpressionSyntax)
        =
        match value with
        | BracketExpression(nested, items, _) ->
            expression file closures defers current nested

            for item in items do
                let _, parsed = Parser.parseExpressionTokens file item.Tokens
                expression file closures defers current parsed
        | ClosureExpression(_, _, body, range) ->
            let path = current.Path @ [ ClosureStep current.Closures ]
            current.Closures <- current.Closures + 1
            closures.Add(range, path)
            let inner = scope path

            match body with
            | ClosureExpressionBody value -> expression file closures defers inner value
            | ClosureBlockBody values -> values |> List.iter (statement file closures defers inner)
        | value -> SyntaxParts.expression value |> List.iter (part file closures defers current)

    and private statement
        file
        closures
        (defers: Dictionary<TextRange, GeneratedStep list>)
        (current: Scope)
        (value: StatementSyntax)
        =
        match value with
        | DeferStatement(actions, range) ->
            let path = current.Path @ [ DeferStep current.Defers ]
            current.Defers <- current.Defers + 1
            defers.Add(range, path)
            actions |> List.iter (statement file closures defers (scope path))
        | value -> SyntaxParts.statement value |> List.iter (part file closures defers current)

    let private collect walk =
        let closures = Dictionary<TextRange, GeneratedStep list>()
        let defers = Dictionary<TextRange, GeneratedStep list>()
        walk closures defers (scope [])

        { Closures = closures; Defers = defers }

    /// The origins of a function body's closures and defers.
    let ofBody file (statements: StatementSyntax list) =
        collect (fun closures defers root -> statements |> List.iter (statement file closures defers root))

    /// The origins of an initializer expression's closures and defers.
    let ofExpression file (value: ExpressionSyntax) =
        collect (fun closures defers root -> expression file closures defers root value)

    let private find kind (table: IReadOnlyDictionary<TextRange, GeneratedStep list>) range =
        match table.TryGetValue range with
        | true, steps -> Ok steps
        | false, _ -> Error $"compiler invariant: the {kind} at source offset {range.Start} has no generated origin"

    /// The steps of the closure expression at `range`, or the invariant problem when the walk
    /// did not see it.
    let closure (origins: BodyOrigins) range = find "closure" origins.Closures range

    /// The steps of the defer statement at `range`, or the invariant problem.
    let deferAt (origins: BodyOrigins) range = find "defer" origins.Defers range

    /// A generated function's name: `closure_<n>` or `defer_<n>` from its last step.
    let name steps = StableKey.generatedFunctionName steps

    /// A closure environment type's name.
    let environmentName steps =
        StableKey.generatedEnvironmentName steps
