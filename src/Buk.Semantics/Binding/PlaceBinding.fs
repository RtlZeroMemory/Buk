// What this file is:
// PlaceBinding owns source-place classification and checked access admission.
// What it does:
// Classifies local/field roots, prepares whole-owner and view-field queries,
// parses ordinary index expressions and constructs checked typed accesses.
// Why and how:
// The driver evaluates receivers/indexes once and retains ordered declaration,
// Copy and view-identity demands. Prepared facts contain no callbacks. A whole
// field transfer checks other fields in definition order and stops at the first
// non-Copy field; no cached shape hides a declaration demand.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal PlaceBinding =
    open BindingModel

    let rec mutableSyntax (state: BodyBindingState) =
        function
        | NameExpression name when state.Locals.ContainsKey name.Text -> state.Locals[name.Text].Mutable
        | MemberExpression(receiver, Some _, _) -> mutableSyntax state receiver
        | BracketExpression(receiver, _, _) -> mutableSyntax state receiver
        | _ -> false

    let rec lookParameterRoot (state: BodyBindingState) =
        function
        | NameExpression root when state.Locals.ContainsKey root.Text ->
            state.LookParameters.Contains state.Locals[root.Text].Id
        | MemberExpression(receiver, Some _, _) -> lookParameterRoot state receiver
        | BracketExpression(receiver, _, _) -> lookParameterRoot state receiver
        | _ -> false

    let rec borrowedRoot (state: BodyBindingState) =
        function
        | NameExpression root when state.Locals.ContainsKey root.Text -> state.Locals[root.Text].Borrowed
        | MemberExpression(receiver, Some _, _) -> borrowedRoot state receiver
        | BracketExpression(receiver, _, _) -> borrowedRoot state receiver
        | _ -> false

    // A place rooted at a Change parameter: lent storage, which the body uses in place.
    let rec changeParameterRoot (state: BodyBindingState) =
        function
        | NameExpression root when state.Locals.ContainsKey root.Text ->
            let local = state.Locals[root.Text].Id

            state.BodyParameters
            |> List.exists (fun parameter -> parameter.LocalId = local && parameter.Mode = Change)
        | MemberExpression(receiver, Some _, _) -> changeParameterRoot state receiver
        | BracketExpression(receiver, _, _) -> changeParameterRoot state receiver
        | _ -> false

    let wholeOwnerCandidate (state: BodyBindingState) =
        function
        | MemberExpression(NameExpression root, Some field, _) ->
            match state.Locals.TryGetValue root.Text with
            | true, local -> Some(root, local, field.Text)
            | _ -> None
        | _ -> None

    let otherOwnerFields name (definition: SemanticTypeDefinition option) =
        definition
        |> Option.bind (fun definition ->
            definition.Fields
            |> List.tryFind (fun owned -> owned.Name = name)
            |> Option.map (fun owned ->
                definition.Fields
                |> List.filter (fun candidate -> candidate.FieldId <> owned.FieldId)))

    // Preserve the selective field/match/catch walk and its demand order. Yield
    // before descending a receiver so the caller can stop at its first view;
    // match subjects precede each arm's condition and result, and catch values
    // precede handlers. Other expression forms deliberately contribute nothing.
    let rec viewFieldReceiverTypes (expression: BoundExpression) =
        seq {
            match expression.Kind with
            | BoundField(receiver, _) ->
                yield receiver.Type
                yield! viewFieldReceiverTypes receiver
            | BoundMatch(subject, _, arms, _) ->
                yield! viewFieldReceiverTypes subject

                for arm in arms do
                    match arm.Condition with
                    | Some condition -> yield! viewFieldReceiverTypes condition
                    | None -> ()

                    yield! viewFieldReceiverTypes arm.Value
            | BoundCatch(value, _, handler, _) ->
                yield! viewFieldReceiverTypes value
                yield! viewFieldReceiverTypes handler
            | _ -> ()
        }

    let isView (definition: SemanticTypeDefinition option) =
        definition
        |> Option.exists (fun definition ->
            match definition.Kind with
            | ViewType _
            | MutViewType _ -> true
            | _ -> false)

    let copyViewPayload (definition: SemanticTypeDefinition option) =
        definition
        |> Option.bind (fun definition ->
            match definition.Kind with
            | ViewType payload -> Some payload
            | _ -> None)

    let readView (value: BoundExpression) payload =
        { Kind = BoundUnary(BoundViewRead, value)
          Type = payload
          Origin = value.Origin }

    // A Look operand that reads a Copy element of a fixed array rooted at a local, or a field
    // chain of one (`arr[i].L`, `arr[i].M[j].L`), as the element's place: each such index
    // reads through `View[element]`, the form `bindPlace false` gives the in-place
    // `arr[i].L.A.AsSpan()`. A lent Look argument then borrows the array's storage, as the
    // non-indexed `b.L` borrows `b` (ownership.md: no hidden copy backs a returned borrow);
    // an argument that is not lent still reads its value by ordinary Copy sequencing. The
    // caller reads a whole-element view back to its payload. Every other operand is None.
    // `lendsStorage` is a Copy element whose own storage can back a view (an aggregate); a
    // handle element (a view, span or pointer) is passed as a copy that lends the same storage.
    let rec lookElementPlace
        (isCopy: TypeId -> bool)
        (lendsStorage: TypeId -> bool)
        (isFixedArray: TypeId -> bool)
        (view: TypeId -> TypeId)
        (value: BoundExpression)
        =
        match value.Kind with
        | BoundField(receiver, field) when isCopy value.Type ->
            lookElementPlace isCopy lendsStorage isFixedArray view receiver
            |> Option.map (fun receiver ->
                { value with
                    Kind = BoundField(receiver, field) })
        | BoundBinary(receiver, BoundFixedArrayIndex, index) when
            lendsStorage value.Type
            && isFixedArray receiver.Type
            && (BoundFlow.placeRoot receiver).IsSome
            ->
            let receiver =
                lookElementPlace isCopy lendsStorage isFixedArray view receiver
                |> Option.defaultValue receiver

            Some
                { value with
                    Kind = BoundBinary(receiver, BoundFixedArrayIndex, index)
                    Type = view value.Type }
        | _ -> None

    // The local a place is rooted at through field steps. Every other form names no local.
    let rec fieldPlaceRoot (place: BoundExpression) =
        match place.Kind with
        | BoundLocal local -> Some local
        | BoundField(receiver, _) -> fieldPlaceRoot receiver
        | _ -> None

    // The local a view read reads through (`BoundViewRead` of a local or of a field step of
    // one), with the view it reads: the place form of a BA10 field alias's name use and of a
    // field step through the alias. Every other form reads no local's view.
    let viewReadOfLocal (value: BoundExpression) =
        match value.Kind with
        | BoundUnary(BoundViewRead, view) -> fieldPlaceRoot view |> Option.map (fun local -> local, view)
        | _ -> None

    // Each pass asks for receiver definitions lazily, outermost field first.
    // Assignment's shared-view and mutable-view passes intentionally stay separate:
    // their stop conditions and whether the second pass runs are different.
    let rec fieldReceivers (value: BoundExpression) =
        seq {
            match value.Kind with
            | BoundField(receiver, _) ->
                yield receiver
                yield! fieldReceivers receiver
            | BoundBinary(receiver, BoundFixedArrayIndex, _) ->
                yield receiver
                yield! fieldReceivers receiver
            | _ -> ()
        }

    // Keep the selected field and its receiver as the source-type fact for projected
    // views and stored write-token reborrows. The expression result type can be a
    // reborrowed view and therefore does not identify the field's declared type.
    let projectedField (expression: BoundExpression) =
        match expression.Kind with
        | BoundField(receiver, field) -> Some(receiver, field)
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundFloatConstant _
        | BoundInt32Constant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundTransfer _
        | BoundPass _
        | BoundCall _
        | BoundCallableCall _
        | BoundClosedThunk _
        | BoundBoxCreate _
        | BoundListReserve _
        | BoundListAdd _
        | BoundSmallListSet _
        | BoundInterfaceCall _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundUnary _
        | BoundBinary _
        | BoundAtomicOperation _
        | BoundStructuredCallbackScope _
        | BoundMutableSpanGetDisjointMutChecked _
        | BoundProduct _
        | BoundFixedArray _
        | BoundFixedArrayRepeat _
        | BoundFloatOperation _
        | BoundIntegerNamed _
        | BoundSumCase _
        | BoundMatch _
        | BoundBlockValue _
        | BoundIs _
        | BoundFail _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _
        | BoundAwait _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> None

    // The condition forms a pattern retirement looks at: an `is` test with its subject and
    // pattern, or the operands a logical operator combines. Every other form holds no
    // pattern test of its own.
    let conditionPattern (expression: BoundExpression) =
        match expression.Kind with
        | BoundIs(subject, _, pattern, _, negated) -> Choice1Of2(subject, pattern, negated)
        | BoundUnary(_, operand) -> Choice2Of2 [ operand ]
        | BoundBinary(left, _, right) -> Choice2Of2 [ left; right ]
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundFloatConstant _
        | BoundInt32Constant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundField _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundTransfer _
        | BoundPass _
        | BoundCall _
        | BoundCallableCall _
        | BoundClosedThunk _
        | BoundBoxCreate _
        | BoundListReserve _
        | BoundListAdd _
        | BoundSmallListSet _
        | BoundInterfaceCall _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundAtomicOperation _
        | BoundStructuredCallbackScope _
        | BoundMutableSpanGetDisjointMutChecked _
        | BoundProduct _
        | BoundFixedArray _
        | BoundFixedArrayRepeat _
        | BoundFloatOperation _
        | BoundIntegerNamed _
        | BoundSumCase _
        | BoundMatch _
        | BoundBlockValue _
        | BoundFail _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _
        | BoundAwait _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> Choice2Of2 []

    let mutableViewBoundary (definition: SemanticTypeDefinition option) =
        match definition |> Option.map _.Kind with
        | Some(MutViewType _) -> Some true
        | Some(ViewType _) -> Some false
        | _ -> None

    let sharedViewBoundary (definition: SemanticTypeDefinition option) =
        match definition |> Option.map _.Kind with
        | Some(ViewType _) -> true
        | _ -> false

    // A place rooted at an available BA10 exclusive alias (FieldAliases): the alias holds
    // its field loan's exclusive authority through a MutView, whatever its spelling.
    let rec private exclusiveAliasRoot (state: BodyBindingState) =
        function
        | NameExpression root when state.Locals.ContainsKey root.Text ->
            let local = state.Locals[root.Text]
            local.Available && state.FieldAliases.Contains local.Id
        | MemberExpression(receiver, Some _, _) -> exclusiveAliasRoot state receiver
        | BracketExpression(receiver, _, _) -> exclusiveAliasRoot state receiver
        | _ -> false

    // A general member receiver is mutable when its syntax roots in a mutable binding or
    // a BA10 exclusive alias and no field step on the way crosses a shared View (a View's
    // fields are read-only however the binding that holds the View is spelled).
    let mutableReceiver (state: BodyBindingState) tryDefinition receiverSyntax (receiver: BoundExpression) =
        (mutableSyntax state receiverSyntax || exclusiveAliasRoot state receiverSyntax)
        && not (
            receiver :: (fieldReceivers receiver |> Seq.toList)
            |> List.exists (fun owner -> tryDefinition owner.Type |> sharedViewBoundary)
        )

    let indexSyntax (tree: SyntaxTree) (item: BracketItemSyntax) =
        let parsed, expression = Parser.parseExpressionTokens tree.FileId item.Tokens

        match syntaxDiagnostics parsed with
        | problem :: _ -> Error problem
        | [] -> Ok expression

    // The checked element projection has one route. Only a fixed array supplies
    // a static extent; a span always checks its descriptor count at runtime.
    let indexReceiver tree range (array: SemanticFixedArray option) kind =
        match array, kind with
        | Some array, _ -> Ok(array.ElementTypeId, Some array)
        | None, Some(SpanType payload | MutableSpanType payload) -> Ok(payload, None)
        | _ -> Error(diagnostic "SEM079" tree range "bracket suffix is neither a generic application nor an index")

    let validateIndex
        tree
        (builtins: BuiltinTypes)
        indexRange
        (array: SemanticFixedArray option)
        (index: BoundExpression)
        =
        match index.Kind with
        | _ when index.Type <> builtins.USize ->
            Error(diagnostic "SEM218" tree indexRange "element index must have type usize")
        | BoundUnsignedConstant value when
            array
            |> Option.bind (fun array -> ConstantExtent.tryValue array.Length)
            |> Option.exists (fun length -> value >= length)
            ->
            Error(diagnostic "SEM219" tree indexRange "fixed-array index is out of bounds")
        | _ -> Ok()

    let index range resultType receiver index =
        { Kind = BoundBinary(receiver, BoundFixedArrayIndex, index)
          Type = resultType
          Origin = range }

    let field tree (name: Token) (definition: SemanticTypeDefinition option) =
        match
            definition
            |> Option.bind (fun definition -> definition.Fields |> List.tryFind (fun field -> field.Name = name.Text))
        with
        | Some field -> Ok field
        | None -> Error(diagnostic "SEM039" tree name.Range $"type has no field '{name.Text}'")

    let project range resultType receiver fieldId =
        { Kind = BoundField(receiver, fieldId)
          Type = resultType
          Origin = range }

    type FixedArrayUnaryContract =
        { Operation: BoundUnaryOperator
          ResultTemplate: BuiltinTypeTemplate option }

    // Fixed-array views use the checked physical place of their receiver, including
    // fields of indexed elements. Loan issue and call arguments share that owner.
    let tryFixedArrayUnary tree range mutableReceiver name =
        let ready operation resultTemplate =
            Some(
                Ok
                    { Operation = operation
                      ResultTemplate = resultTemplate }
            )

        match name with
        | "Count" -> ready BoundFixedArrayCount None
        | "AsSpan"
        | "Iter" -> ready BoundFixedArrayAsSpan (Some BuiltinSpan)
        | "AsMutableSpan"
        | "Mut" ->
            if mutableReceiver then
                ready BoundFixedArrayAsMutableSpan (Some BuiltinMutableSpan)
            else
                Some(Error(diagnostic "SEM202" tree range "mutable fixed-array access requires a mutable array"))
        | _ -> None

    type FixedArrayCheckedContract =
        { Operation: BoundBinaryOperator
          ViewTemplate: BuiltinTypeTemplate
          MissingOption: string }

    let tryFixedArrayChecked tree range mutableReceiver name =
        let ready operation template message =
            Some(
                Ok
                    { Operation = operation
                      ViewTemplate = template
                      MissingOption = message }
            )

        match name with
        | "GetChecked" -> ready BoundFixedArrayGetChecked BuiltinView "fixed-array GetChecked requires Option[T]"
        | "GetMutChecked" ->
            if mutableReceiver then
                ready BoundFixedArrayGetMutChecked BuiltinMutView "fixed-array GetMutChecked requires Option[T]"
            else
                Some(Error(diagnostic "SEM202" tree range "fixed-array GetMutChecked requires a mutable array"))
        | _ -> None

    // Local mutable admission wins over arity. Otherwise a non-single argument
    // list falls through to ordinary member resolution, without demanding views.
    // General receivers instead demand the result before their arity check.
    let tryLocalFixedArrayChecked tree range mutableReceiver name arguments =
        match tryFixedArrayChecked tree range mutableReceiver name, arguments with
        | Some(Error problem), _ -> Some(Error problem)
        | Some(Ok contract), [ index ] -> Some(Ok(index, contract))
        | _ -> None
