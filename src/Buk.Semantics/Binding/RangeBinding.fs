// What this file is:
// RangeBinding owns authenticated range values, their integer methods and slice
// classification of neutral bracket contents.
// What it does:
// Identifies canonical Range/RangeInclusive/RangeIter applications, completes
// `start..end` / `start..=last` products, and names the compiler-known query,
// cursor and slice operations. Slice token classification stays here so index
// and generic brackets keep their existing owners.
// Why and how:
// A user type named Range is not the language interval. Endpoint evaluation and
// delayed integer inference remain in the body driver; this module only consumes
// already-bound values and authenticated shapes. Iterator Next mutates a cursor
// local through ordinary integer compare/add, never a second iterator protocol.

namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal RangeBinding =
    open BindingModel

    type RangeForm = RangeIdentity.RangeForm
    type RangeShape = RangeIdentity.RangeShape
    type IterShape = RangeIdentity.IterShape

    type SliceBounds =
        { Start: ExpressionSyntax option
          End: ExpressionSyntax option
          Inclusive: bool
          Range: TextRange }

    let tryShape = RangeIdentity.tryShape
    let tryIterShape = RangeIdentity.tryIterShape
    let endpointType = RangeIdentity.endpointType

    let rec private isRangeValueOrIteratorSyntax isRangeOrIteratorType tryType syntax =
        match syntax with
        | RangeExpression _ -> true
        | NameExpression _ -> tryType syntax |> Option.exists isRangeOrIteratorType
        | GroupedExpression(inner, _) -> isRangeValueOrIteratorSyntax isRangeOrIteratorType tryType inner
        | CallExpression(MemberExpression(receiver, Some methodName, _), arguments, _) ->
            match methodName.Text, arguments with
            | ("Iter" | "Rev"), []
            | "StepBy", [ _ ] -> isRangeValueOrIteratorSyntax isRangeOrIteratorType tryType receiver
            | _ -> false
        | syntax -> tryType syntax |> Option.exists isRangeOrIteratorType

    let rec isIteratorSyntax isRangeOrIteratorType tryType syntax =
        match syntax with
        | GroupedExpression(inner, _) -> isIteratorSyntax isRangeOrIteratorType tryType inner
        | CallExpression(MemberExpression(receiver, Some methodName, _), arguments, _) ->
            match methodName.Text, arguments with
            | ("Iter" | "Rev"), []
            | "StepBy", [ _ ] -> isRangeValueOrIteratorSyntax isRangeOrIteratorType tryType receiver
            | _ -> false
        | _ -> false

    let complete
        (builtins: BuiltinTypes)
        describe
        tree
        range
        (shape: RangeShape)
        (start: BoundExpression)
        (finish: BoundExpression)
        =
        if not (NumericBinding.isInteger builtins shape.Payload) then
            Error(diagnostic "SEM345" tree range "range endpoints must use an admitted integer type")
        elif start.Type <> shape.Payload || finish.Type <> shape.Payload then
            Error(diagnostic "SEM345" tree range "range endpoints must use the same admitted integer type")
        else
            ConstructionBinding.completeProduct
                describe
                tree
                range
                shape.Type
                [ shape.Start, start; shape.Bound, finish ]
                false

    let query range (operation: BoundUnaryOperator) resultType receiver =
        { Kind = BoundUnary(operation, receiver)
          Type = resultType
          Origin = range }

    let containsBool builtins range receiver value =
        { Kind = BoundBinary(receiver, BoundRangeContains, value)
          Type = builtins.Bool
          Origin = range }

    let stepBy range receiver stride =
        { Kind = BoundBinary(receiver, BoundRangeIterStepBy, stride)
          Type = receiver.Type
          Origin = range }

    type UnaryMethod =
        | RangeIsEmpty
        | RangeTryLength
        | RangeIter
        | RangeIterNext
        | RangeIterRev

    let tryUnaryMethod
        (authenticated: Map<AuthenticatedTypeIdentity, TypeId>)
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (tryDefinition: TypeId -> SemanticTypeDefinition option)
        typeId
        (name: string)
        =
        match tryShape authenticated applications tryDefinition typeId, name with
        | Some _, "IsEmpty" -> Some RangeIsEmpty
        | Some _, "TryLength" -> Some RangeTryLength
        | Some _, "Iter" -> Some RangeIter
        | Some _, "Rev" -> Some RangeIterRev
        | None, _ ->
            match tryIterShape authenticated applications tryDefinition typeId, name with
            | Some _, "Next" -> Some RangeIterNext
            | Some _, "Rev" -> Some RangeIterRev
            | _ -> None
        | _ -> None

    let tryContains
        (authenticated: Map<AuthenticatedTypeIdentity, TypeId>)
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (tryDefinition: TypeId -> SemanticTypeDefinition option)
        typeId
        (name: string)
        =
        match tryShape authenticated applications tryDefinition typeId, name with
        | Some shape, "Contains" -> Some shape.Payload
        | _ -> None

    let tryStepBy
        (authenticated: Map<AuthenticatedTypeIdentity, TypeId>)
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (tryDefinition: TypeId -> SemanticTypeDefinition option)
        typeId
        (name: string)
        =
        match name with
        | "StepBy" when
            (tryShape authenticated applications tryDefinition typeId).IsSome
            || (tryIterShape authenticated applications tryDefinition typeId).IsSome
            ->
            true
        | _ -> false

    let topLevelRangeOperator (tokens: Token list) : Token option =
        let mutable parentheses = 0
        let mutable brackets = 0
        let mutable braces = 0
        let mutable found: Token option = None

        for token in tokens do
            if found.IsNone then
                match token.Kind with
                | LeftParen -> parentheses <- parentheses + 1
                | RightParen -> parentheses <- max 0 (parentheses - 1)
                | LeftBracket -> brackets <- brackets + 1
                | RightBracket -> brackets <- max 0 (brackets - 1)
                | LeftBrace -> braces <- braces + 1
                | RightBrace -> braces <- max 0 (braces - 1)
                | DotDot
                | DotDotEqual when parentheses = 0 && brackets = 0 && braces = 0 -> found <- Some token
                | _ -> ()

        found

    let rec exclusiveSliceSource (syntax: ExpressionSyntax) =
        match syntax with
        | GroupedExpression(inner, _) -> exclusiveSliceSource inner
        | PassingExpression(Change, inner, _) -> Some inner
        | _ -> None

    let slice range exclusive source (bounds: BoundExpression) resultType =
        { Kind = BoundBinary(source, (if exclusive then BoundMutableSpanSlice else BoundSpanSlice), bounds)
          Type = resultType
          Origin = range }

    let partition range suffix source (bound: BoundExpression) resultType =
        { Kind = BoundBinary(source, (if suffix then BoundSpanSuffix else BoundSpanPrefix), bound)
          Type = resultType
          Origin = range }

    let classifyBracketItem (tree: SyntaxTree) (item: BracketItemSyntax) =
        match topLevelRangeOperator item.Tokens with
        | None -> PlaceBinding.indexSyntax tree item |> Result.map Choice1Of2
        | Some(operator: Token) ->
            let inclusive = operator.Kind = DotDotEqual

            let rec split (tokens: Token list) : Token list * Token list =
                match tokens with
                | token :: rest when token.Kind = operator.Kind && token.Range = operator.Range -> [], rest
                | token :: rest ->
                    let left, right = split rest
                    token :: left, right
                | [] -> [], []

            let leftTokens, rightTokens = split item.Tokens

            let parse side =
                if side |> List.isEmpty then
                    Ok None
                else
                    PlaceBinding.indexSyntax tree { item with Tokens = side } |> Result.map Some

            parse leftTokens
            |> Result.bind (fun start ->
                parse rightTokens
                |> Result.map (fun finish ->
                    Choice2Of2
                        { Start = start
                          End = finish
                          Inclusive = inclusive
                          Range = item.Range }))

    // A bracket expression with one range item builds a slice (a fresh view value),
    // not an element place.
    let isSliceSyntax (syntax: ExpressionSyntax) =
        match syntax with
        | BracketExpression(_, [ item ], _) -> (topLevelRangeOperator item.Tokens).IsSome
        | _ -> false
