// What this file is:
// TypeDefinitions owns nominal completion and completed generic representations.
// What it does:
// Prepares representations, obligation shapes, members, relation paths and final
// type checks and live representation/crossing, Copy and cleanup shapes; owns generative graph facts and
// nominal/materialized/containment caches, separating active and cached diagnostics.
// Why and how:
// The declaration driver resolves dependencies between begin and finish. It always
// releases the active marker in finally; only successful generic definitions enter
// the template index. Generated templates share that index at their existing phase.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal TypeDefinitions =
    open BindingModel

    type State =
        private
            { Templates: LayerMap<TypeId, SemanticTypeDefinition>
              Active: HashSet<TypeId>
              Results: Dictionary<TypeId, Result<SemanticTypeDefinition, Diagnostic list>> }

    let create scope (imports: SemanticTypeTemplate list) =
        { Templates =
            LayerMap(
                scope,
                Dictionary<TypeId, SemanticTypeDefinition>(
                    imports
                    |> Seq.map (fun template -> KeyValuePair(template.Definition.TypeId, template.Definition))
                )
            )
          Active = HashSet<TypeId>()
          Results = Dictionary<TypeId, Result<SemanticTypeDefinition, Diagnostic list>>() }

    /// The worker-private nominal-completion state (T5.2): the template store is its
    /// fork counterpart; the plain active set and completed results are copies.
    let fork (scope: LayerScope) (state: State) : State =
        { Templates = scope.Forked state.Templates
          Active = HashSet(state.Active)
          Results = Dictionary(state.Results) }

    // None admits one completion. Some returns an existing result or the same
    // cycle/depth diagnostic without caching a refusal at this demand boundary.
    let beginNominal state (tree: SyntaxTree) (header: TypeHeader) =
        match state.Results.TryGetValue header.TypeId with
        | true, result -> Some result
        | _ when state.Active.Contains header.TypeId ->
            Some(
                Error [ diagnostic "SEM325" tree header.Syntax.Range $"cyclic type completion through '{header.Name}'" ]
            )
        | _ when state.Active.Count >= 128 ->
            Some(
                Error [ diagnostic "SEM324" tree header.Syntax.Range "type completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add header.TypeId |> ignore
            None

    let isActive state typeId = state.Active.Contains typeId

    let finishNominal state (header: TypeHeader) result =
        state.Results.Add(header.TypeId, result)

        match result with
        | Ok definition when not header.Parameters.IsEmpty -> state.Templates.Add(header.TypeId, definition)
        | _ -> ()

        result

    let leaveNominal state typeId = state.Active.Remove typeId |> ignore

    let activeCount state = state.Active.Count

    // EL1 reconciliation (CALLABLE-IDENTITY-EL1-001): completed definitions follow the
    // representative maps of SemanticTypeCatalog.completeIdentities.
    let rewriteIdentities state maps =
        for key in Seq.toList state.Results.Keys do
            state.Results[key] <- state.Results[key] |> Result.map (SemanticIdentity.definition maps)

        for key in Seq.toList state.Templates.Keys do
            state.Templates[key] <- SemanticIdentity.definition maps state.Templates[key]

    let private definitionTypes (definition: SemanticTypeDefinition) =
        definition.TypeId :: (definition.Fields |> List.map _.Type)
        @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type))

    /// The type identities the completed definitions name, for the fail-closed check that
    /// no retired (merged-away) callable identity survives reconciliation.
    let namedTypes state =
        (state.Results.Values
         |> Seq.collect (function
             | Ok definition -> definitionTypes definition
             | Error _ -> []))
        |> Seq.append (state.Templates.Values |> Seq.collect definitionTypes)

    let tryCompleted state typeId =
        match state.Results.TryGetValue typeId with
        | true, Ok definition -> Some definition
        | _ -> None

    let tryResult state typeId =
        match state.Results.TryGetValue typeId with
        | true, result -> Some result
        | _ -> None

    let nominalFailed state typeId =
        match state.Results.TryGetValue typeId with
        | true, Error _ -> true
        | _ -> false

    let template state typeId = state.Templates[typeId]
    let tryTemplate state typeId = state.Templates.TryGetValue typeId
    let hasTemplate state typeId = state.Templates.ContainsKey typeId
    let registerTemplate state typeId definition = state.Templates[typeId] <- definition

    let templates state =
        state.Templates.Values :> seq<SemanticTypeDefinition>

    // A single nominal construction keeps diagnostics and member-name sets local.
    // The driver resolves each requested type before handing its result back; no
    // resolver is retained here and no unresolved member is published.
    type DefinitionDraft =
        private
            { Header: TypeHeader
              Tree: SyntaxTree
              Problems: ResizeArray<Diagnostic>
              Fields: ResizeArray<SemanticField>
              Cases: ResizeArray<SemanticCase>
              SeenFields: HashSet<string>
              SeenCases: HashSet<string>
              Representation: CRepresentation option
              mutable FiniteScalar: FiniteScalarFacts option
              CaseAdmissions: ResizeArray<CaseId * string * TextRange * ExpressionSyntax option> }

    type CaseDraft =
        private
            { CaseId: CaseId
              Name: string
              Origin: TextRange
              Discriminant: ExpressionSyntax option
              Fields: ResizeArray<SemanticField>
              mutable DiscriminantBits: uint64 option
              mutable FlagsRole: FiniteScalarCaseRole }

    // The driver evaluates only the first selected representation's packing
    // operand. An earlier supported representation retains existing precedence.
    let private packingAttribute (header: TypeHeader) =
        header.Syntax.Attributes
        |> List.tryPick (fun attribute ->
            match attribute.Text with
            | "repr(C)"
            | "repr(transparent)" -> Some None
            | text when
                text.StartsWith("repr(C,packed:", StringComparison.Ordinal)
                && text.EndsWith(')')
                ->
                Some(Some attribute)
            | _ -> None)
        |> Option.flatten

    // The attribute's compact display text selects its kind, never its value.
    // Recover authentic source tokens and validate the envelope before handing
    // the operand to the ordinary parser, retaining original diagnostic ranges.
    let packingExpression (tree: SyntaxTree) (header: TypeHeader) : Result<ExpressionSyntax, Diagnostic> option =
        packingAttribute header
        |> Option.map (fun attribute ->
            let tokens =
                tree.Lexemes
                |> Array.choose (function
                    | Token token when
                        token.Range.Start >= attribute.Range.Start
                        && TextRange.finish token.Range <= TextRange.finish attribute.Range
                        ->
                        Some token
                    | _ -> None)
                |> Array.toList

            match tokens with
            | name :: opening :: representation :: comma :: packing :: colon :: tail when
                name.Text = "repr"
                && name.Range.Start = attribute.Range.Start
                && opening.Kind = LeftParen
                && representation.Text = "C"
                && comma.Kind = Comma
                && packing.Text = "packed"
                && colon.Kind = Colon
                ->
                match List.rev tail with
                | closing :: reversedOperand when
                    closing.Kind = RightParen
                    && TextRange.finish closing.Range = TextRange.finish attribute.Range
                    ->
                    let parsed, expression =
                        Parser.parseExpressionTokens tree.FileId (List.rev reversedOperand)

                    match syntaxDiagnostics parsed with
                    | problem :: _ -> Error problem
                    | [] -> Ok expression
                | _ ->
                    Error(
                        diagnostic "SEM242" tree attribute.Range "C packing requires an ordinary constant expression"
                    )
            | _ -> Error(diagnostic "SEM242" tree attribute.Range "C packing requires authentic attribute tokens"))

    let prepareDefinition tree (header: TypeHeader) (packingValue: Result<uint64, Diagnostic> option) =
        let problems = ResizeArray<Diagnostic>()

        let representation =
            header.Syntax.Attributes
            |> List.tryPick (fun attribute ->
                match attribute.Text with
                | "repr(C)" -> Some CRepresentation
                | "repr(transparent)" -> Some TransparentRepresentation
                | text when
                    text.StartsWith("repr(C,packed:", StringComparison.Ordinal)
                    && text.EndsWith(')')
                    ->
                    match packingValue with
                    | Some(Ok packing) when
                        packing > 0UL
                        && packing <= uint64 Int32.MaxValue
                        && (packing &&& (packing - 1UL)) = 0UL
                        ->
                        Some(PackedCRepresentation(int packing))
                    | Some(Error problem) ->
                        problems.Add problem
                        None
                    | Some(Ok _) ->
                        problems.Add(
                            diagnostic
                                "SEM242"
                                tree
                                attribute.Range
                                "C packing must be a positive power of two within the admitted layout bound"
                        )

                        None
                    | None -> invalidOp "selected packing representation has no evaluated operand"
                | text when text.StartsWith("repr(", StringComparison.Ordinal) ->
                    problems.Add(diagnostic "SEM243" tree attribute.Range $"unsupported representation '{text}'")

                    None
                | _ -> None)

        match representation, header.Syntax.Kind with
        | Some CRepresentation, (StructDeclaration | UnionDeclaration) -> ()
        | Some(PackedCRepresentation _), (StructDeclaration | UnionDeclaration) -> ()
        | Some TransparentRepresentation, (StructDeclaration | OpaqueDeclaration) -> ()
        | Some _, _ ->
            problems.Add(
                diagnostic "SEM244" tree header.Syntax.Range "C representation is not valid for this declaration kind"
            )
        | None, _ -> ()

        if
            header.Syntax.Sealed
            && header.Syntax.Kind <> StructDeclaration
            && header.Syntax.Kind <> UnionDeclaration
        then
            problems.Add(
                diagnostic "SEM190" tree header.Syntax.Range "sealed is only valid on struct and union declarations"
            )

        if
            header.Syntax.Kind = OpaqueDeclaration
            && header.Syntax.Representation.IsSome
            && not header.Syntax.Fields.IsEmpty
        then
            problems.Add(
                diagnostic
                    "SEM262"
                    tree
                    header.Syntax.Range
                    "opaque declarations cannot combine a representation with inline fields"
            )

        if
            header.Syntax.Kind = UnionDeclaration
            && representation.IsSome
            && not (
                header.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "unsafe")
            )
        then
            problems.Add(diagnostic "SEM245" tree header.Syntax.Range "a raw C union must be declared unsafe")

        let draft =
            { Header = header
              Tree = tree
              Problems = problems
              Fields = ResizeArray<SemanticField>()
              Cases = ResizeArray<SemanticCase>()
              SeenFields = HashSet<string>(StringComparer.Ordinal)
              SeenCases = HashSet<string>(StringComparer.Ordinal)
              Representation = representation
              FiniteScalar = None
              CaseAdmissions = ResizeArray() }

        let opaqueType =
            if header.Syntax.Kind <> OpaqueDeclaration then
                None
            else
                match header.Syntax.Representation with
                | None when header.Syntax.Fields.IsEmpty ->
                    problems.Add(
                        diagnostic
                            "SEM177"
                            tree
                            header.Syntax.Range
                            "representationless opaque types require a compiler primitive owner"
                    )

                    None
                | None -> None
                | Some syntax when syntax.Boundary <> NamedTypeSyntax ->
                    problems.Add(diagnostic "SEM178" tree syntax.Range "opaque representation must be a named type")
                    None
                | Some syntax -> Some syntax

        draft, opaqueType

    let finishOpaque (draft: DefinitionDraft) (syntax: TypeSyntax) result context =
        match result with
        | Error problem ->
            draft.Problems.Add problem
            context
        | Ok type' ->
            let fieldId, next = SemanticContext.addField context

            draft.Fields.Add
                { FieldId = fieldId
                  Name = "Value"
                  Type = type'
                  Origin = syntax.Range }

            next

    // A missing name wins over a type error, but the driver has already performed
    // that type demand, including any allocations or cached failures it caused.
    let finishField (draft: DefinitionDraft) (field: FieldSyntax) result context =
        match field.Name, result with
        | None, _ ->
            draft.Problems.Add(diagnostic "SEM042" draft.Tree field.Range "field name is missing")
            context
        | _, Error problem ->
            draft.Problems.Add problem
            context
        | Some name, Ok _ when not (draft.SeenFields.Add name.Text) ->
            draft.Problems.Add(diagnostic "SEM043" draft.Tree name.Range $"duplicate field '{name.Text}'")
            context
        | Some name, Ok type' ->
            let fieldId, next = SemanticContext.addField context

            draft.Fields.Add
                { FieldId = fieldId
                  Name = name.Text
                  Type = type'
                  Origin = field.Range }

            next

    // Admit the case identity before asking for payload types. Non-union payloads
    // diagnose and return no demands, exactly as the original declaration walk.
    let prepareCase (draft: DefinitionDraft) (case: CaseSyntax) context =
        match case.Name with
        | None ->
            draft.Problems.Add(diagnostic "SEM045" draft.Tree case.Range "case name is missing")
            None, [], context
        | Some name when not (draft.SeenCases.Add name.Text) ->
            draft.Problems.Add(diagnostic "SEM046" draft.Tree name.Range $"duplicate case '{name.Text}'")
            None, [], context
        | Some name ->
            let caseId, next = SemanticContext.addCase context

            let pending =
                { CaseId = caseId
                  Name = name.Text
                  Origin = case.Range
                  Discriminant = case.Discriminant
                  Fields = ResizeArray<SemanticField>()
                  DiscriminantBits = None
                  FlagsRole = OrdinaryEnumCase }

            if draft.Header.Syntax.Kind <> UnionDeclaration && not case.Payload.IsEmpty then
                draft.Problems.Add(diagnostic "SEM068" draft.Tree case.Range "only union cases may carry payloads")

            let demands =
                if draft.Header.Syntax.Kind = UnionDeclaration then
                    case.Payload
                else
                    []

            Some pending, demands, next

    let finishPayload (draft: DefinitionDraft) (pending: CaseDraft) index (syntax: TypeSyntax) result context =
        match result with
        | Error problem ->
            draft.Problems.Add problem
            context
        | Ok type' ->
            let fieldId, next = SemanticContext.addField context

            pending.Fields.Add
                { FieldId = fieldId
                  Name = $"Item{index + 1}"
                  Type = type'
                  Origin = syntax.Range }

            next

    let finishCase (draft: DefinitionDraft) (pending: CaseDraft) =
        draft.CaseAdmissions.Add(pending.CaseId, pending.Name, pending.Origin, pending.Discriminant)

        draft.Cases.Add
            { CaseId = pending.CaseId
              Name = pending.Name
              Fields = pending.Fields |> Seq.toList
              DiscriminantBits = pending.DiscriminantBits
              FlagsRole = pending.FlagsRole
              Origin = pending.Origin }

    let admittedCases (draft: DefinitionDraft) = draft.CaseAdmissions |> Seq.toList

    let integerWidth (builtins: BuiltinTypes) typeId =
        IntegerConversion.admitted builtins typeId |> Option.map fst

    let isUnsignedInteger (builtins: BuiltinTypes) typeId =
        IntegerConversion.admitted builtins typeId
        |> Option.exists (fun (_, signed) -> not signed)

    let bitsOfInteger (builtins: BuiltinTypes) (value: BoundExpression) =
        match value.Kind, IntegerConversion.admitted builtins value.Type with
        | BoundInt32Constant number, Some(width, true) when value.Type = builtins.I32 ->
            Some(FiniteScalarAdmission.canonicalBits true width (uint64 (int64 number)))
        | BoundInt64Constant number, Some(width, true) when value.Type <> builtins.I32 ->
            Some(FiniteScalarAdmission.canonicalBits true width (uint64 number))
        | BoundUnsignedConstant number, Some(width, false) ->
            Some(FiniteScalarAdmission.canonicalBits false width number)
        | _ -> None

    let private signedLimit width =
        if width = 64 then
            int64 System.Int64.MinValue, int64 System.Int64.MaxValue
        else
            let max = (1L <<< (width - 1)) - 1L
            -max - 1L, max

    let private unsignedLimit width =
        if width = 64 then
            System.UInt64.MaxValue
        else
            (1UL <<< width) - 1UL

    let addProblem (draft: DefinitionDraft) problem = draft.Problems.Add problem

    let successorBits signed width bits =
        if signed then
            let _, maxValue = signedLimit width
            let shift = 64 - width
            let value = (int64 bits <<< shift) >>> shift

            if value = maxValue then
                Error "successor overflows the representation"
            else
                Ok(uint64 (value + 1L))
        else if bits = unsignedLimit width then
            Error "successor overflows the representation"
        else
            Ok(bits + 1UL)

    let completeFiniteScalar
        (draft: DefinitionDraft)
        (builtins: BuiltinTypes)
        (integerType: TypeId option)
        (assignments: (CaseId * uint64 * FiniteScalarCaseRole) list)
        =
        let assigned =
            assignments
            |> List.map (fun (caseId, bits, role) -> caseId, (bits, role))
            |> Map.ofList

        for index = 0 to draft.Cases.Count - 1 do
            let case = draft.Cases[index]

            match Map.tryFind case.CaseId assigned with
            | Some(bits, role) ->
                draft.Cases[index] <-
                    { case with
                        DiscriminantBits = Some bits
                        FlagsRole = role }
            | None -> ()

        match integerType, integerType |> Option.bind (integerWidth builtins) with
        | Some typeId, Some width ->
            let kind =
                match draft.Header.Syntax.Kind with
                | FlagsEnumDeclaration ->
                    assignments
                    |> List.choose (fun (_, bits, role) ->
                        match role with
                        | FlagsAtom -> Some bits
                        | _ -> None)
                    |> List.fold (|||) 0UL
                    |> FlagsDomain
                | _ -> RepresentedEnum

            draft.FiniteScalar <-
                Some
                    { IntegerType = typeId
                      Signed = not (isUnsignedInteger builtins typeId)
                      Width = width
                      Kind = kind }
        | _ -> draft.FiniteScalar <- None

    let isTagOnly (definition: SemanticTypeDefinition) =
        match definition.Kind with
        | EnumType
        | FlagsEnumType -> definition.Cases |> List.forall (fun case -> case.Fields.IsEmpty)
        | _ -> false

    let isFlags (definition: SemanticTypeDefinition) =
        match definition.Kind with
        | FlagsEnumType -> true
        | _ -> false

    let exactRepresentation (definition: SemanticTypeDefinition) integerType =
        match definition.FiniteScalar with
        | Some facts when facts.IntegerType = integerType -> true
        | _ -> false

    let admittedBits (definition: SemanticTypeDefinition) =
        definition.Cases
        |> List.choose (fun case ->
            match case.DiscriminantBits, case.FlagsRole, definition.Kind with
            | Some bits, FlagsAtom, FlagsEnumType -> Some bits
            | Some bits, OrdinaryEnumCase, EnumType -> Some bits
            | _ -> None)
        |> Set.ofList

    let containsAdmittedBits (definition: SemanticTypeDefinition) bits =
        match definition.Kind, definition.FiniteScalar with
        | FlagsEnumType, Some { Kind = FlagsDomain allBits } -> (bits &&& ~~~allBits) = 0UL
        | EnumType, Some _ -> admittedBits definition |> Set.contains bits
        | _ -> false

    let tableCases (definition: SemanticTypeDefinition) =
        match definition.Kind with
        | FlagsEnumType -> definition.Cases |> List.filter (fun case -> case.FlagsRole = FlagsAtom)
        | EnumType -> definition.Cases
        | _ -> []

    let finishDefinition (draft: DefinitionDraft) unitType =
        let header = draft.Header
        let representation = draft.Representation
        let fields = draft.Fields
        let cases = draft.Cases
        let problems = draft.Problems

        let definition =
            { TypeId = header.TypeId
              Name = header.Name
              Exported = Visibility.exported header.Syntax.Visibility
              Sealed = header.Syntax.Sealed
              InlineOpaque =
                header.Syntax.Kind = OpaqueDeclaration
                && header.Syntax.Representation.IsNone
                && not header.Syntax.Fields.IsEmpty
              ModuleOwned = true
              Representation = representation
              MoveOnlyRoot =
                header.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "move_only")
              MustDropRoot =
                header.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "must_drop")
              NoSendRoot =
                header.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "no_send")
              NoSuspendRoot =
                header.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "no_suspend")
              Kind =
                match header.Syntax.Kind with
                | StructDeclaration -> StructType
                | ViewStructDeclaration -> ViewStructType
                | EnumDeclaration -> EnumType
                | FlagsEnumDeclaration -> FlagsEnumType
                | UnionDeclaration -> UnionType
                | OpaqueDeclaration ->
                    if header.Syntax.Representation.IsSome then
                        match fields |> Seq.tryHead with
                        | Some field -> OpaqueType field.Type
                        | None -> OpaqueType unitType
                    else
                        OpaqueType unitType
              Fields = fields |> Seq.toList
              Cases = cases |> Seq.toList
              FiniteScalar = draft.FiniteScalar
              Origin = header.Syntax.Range }

        if problems.Count = 0 then
            Ok definition
        else
            Error(problems |> Seq.toList)

    // Containment shares a cumulative module budget. The driver publishes graph
    // results only when its completion demands produced no diagnostics.
    type ContainmentState =
        private
            { Results: Dictionary<TypeId * TypeId, bool>
              mutable Work: int64 }

    let createContainment () =
        { Results = Dictionary<TypeId * TypeId, bool>()
          Work = 0L }

    /// The worker-private containment state (T5.2): a copy of the canonical cache and
    /// cumulative work. A body consulting it already refuses replay at its owner, so a
    /// private product that read or extended it is never merged from this copy.
    let forkContainment (state: ContainmentState) : ContainmentState =
        { Results = Dictionary(state.Results)
          Work = state.Work }

    let tryContainment (state: ContainmentState) needle typeId =
        state.Results.TryGetValue((needle, typeId))

    let tickContainment (state: ContainmentState) =
        state.Work <- state.Work + 1L

        if state.Work > 1048576L then
            invalidOp "BND001 semantic type containment exceeds the admitted work budget"

    let cacheContainment (state: ContainmentState) needle typeId value =
        state.Results[(needle, typeId)] <- value

    // Materialized application representations are distinct from nominal templates;
    // one result is added only after the driver's existing field/case demands.
    type ApplicationState = private ApplicationState of LayerScope * LayerMap<TypeId, SemanticTypeDefinition>

    let createApplications (scope: LayerScope) =
        ApplicationState(scope, LayerMap<TypeId, SemanticTypeDefinition>(scope))

    /// The worker-private materialized-application store (T5.2).
    let forkApplications (scope: LayerScope) (ApplicationState(_, values)) =
        ApplicationState(scope, scope.Forked values)

    // A hit reads the application's shape and the entry that materialized its members, at the
    // read site, so a body that reaches materialized fields or cases another body created
    // records both touches in first-touch order (R67 i, R83).
    let private readMaterialized (scope: LayerScope) typeId =
        let shape = IdentityClaim.ofType typeId
        scope.Read shape
        scope.ReadDerived("materialization", [ shape ])

    let hasApplication (ApplicationState(scope, values)) typeId =
        let found = values.ContainsKey typeId

        if found then
            readMaterialized scope typeId

        found

    let tryApplication (ApplicationState(scope, values)) typeId =
        match values.TryGetValue typeId with
        | true, definition ->
            readMaterialized scope typeId
            true, definition
        | _ -> false, Unchecked.defaultof<_>

    let addApplication (ApplicationState(_, values)) (typeId, definition) = values.Add(typeId, definition)

    let rewriteApplicationIdentities (ApplicationState(_, values)) maps =
        for key in Seq.toList values.Keys do
            values[key] <- SemanticIdentity.definition maps values[key]

    let applicationNamedTypes (ApplicationState(_, values)) =
        values.Values |> Seq.collect definitionTypes

    let applications (ApplicationState(_, values)) =
        values.Values :> seq<SemanticTypeDefinition>

    let storedFields (definition: SemanticTypeDefinition) =
        definition.Fields @ (definition.Cases |> List.collect _.Fields)

    // Semantic children used by containment and declaration closure. Callable
    // result/failure and representation payload edges retain their original order.
    let children (definition: SemanticTypeDefinition) =
        match definition.Kind with
        | CallableType contract ->
            [ yield! contract.ParameterTypes
              yield contract.ResultType
              yield! contract.FailureType |> Option.toList ]
        | OpaqueType _ when definition.InlineOpaque -> storedFields definition |> List.map _.Type
        | OpaqueType payload
        | BoxType payload
        | ViewType payload
        | MutViewType payload
        | SpanType payload
        | MutableSpanType payload
        | ListType payload
        | OwnedArrayType payload
        | SharedType payload
        | WeakType payload
        | AtomicType payload
        | RawPointerType(_, payload) -> [ payload ]
        | SmallListType(payload, storage, _) -> [ payload; storage ]
        | CFunctionPointerType(_, parameters, result) -> result :: parameters
        | _ -> storedFields definition |> List.map _.Type

    // One representation table serves both materialization and body shape queries.
    // Callers establish SmallList storage first: materialization requires it, while
    // a speculative body query returns None when the admitted array is absent.
    let private builtinShape (arguments: TypeId list) (storage: SemanticFixedArray option) builtin =
        match builtin with
        | BuiltinBox -> "Box", BoxType arguments.Head
        | BuiltinView -> "View", ViewType arguments.Head
        | BuiltinMutView -> "MutView", MutViewType arguments.Head
        | BuiltinSpan -> "Span", SpanType arguments.Head
        | BuiltinMutableSpan -> "MutableSpan", MutableSpanType arguments.Head
        | BuiltinList -> "List", ListType arguments.Head
        | BuiltinOwnedArray -> "OwnedArray", OwnedArrayType arguments.Head
        | BuiltinShared -> "Shared", SharedType arguments.Head
        | BuiltinWeak -> "Weak", WeakType arguments.Head
        | BuiltinAtomic -> "Atomic", AtomicType arguments.Head
        | BuiltinPtr -> "Ptr", RawPointerType(ReadPointer, arguments.Head)
        | BuiltinMutPtr -> "MutPtr", RawPointerType(MutablePointer, arguments.Head)
        | BuiltinNullablePtr -> "NullablePtr", RawPointerType(NullableReadPointer, arguments.Head)
        | BuiltinNullableMutPtr -> "NullableMutPtr", RawPointerType(NullableMutablePointer, arguments.Head)
        | BuiltinOut -> "Out", RawPointerType(OutValue, arguments.Head)
        | BuiltinOutPtr -> "OutPtr", RawPointerType(OutPointer, arguments.Head)
        | BuiltinUninit -> "Uninit", RawPointerType(Uninitialized, arguments.Head)
        | BuiltinSmallListIterator -> "<SmallList.IntoIter>", SmallListIteratorType arguments.Head
        | BuiltinSmallList ->
            let storage = Option.get storage
            "SmallList", SmallListType(arguments[0], storage.TypeId, storage.Length)

    let private builtinMoveOnly kind =
        match OwnershipObligations.semanticRepresentation kind false with
        | BuiltinRepresentation(identity, _) -> OwnershipObligations.builtinMoveOnlyRoot identity
        | ErasedRepresentation
        | OpaqueRepresentation _
        | DeclaredRepresentation -> false

    let private builtinMustDrop kind =
        match OwnershipObligations.semanticRepresentation kind false with
        | BuiltinRepresentation(identity, _) -> OwnershipObligations.builtinMustDropRoot identity
        | ErasedRepresentation
        | OpaqueRepresentation _
        | DeclaredRepresentation -> false

    // Builtin representations require no declaration demand; their admitted
    // arguments already identify payload and (for SmallList) fixed storage.
    let completeBuiltinApplication
        state
        (fixedArrays: seq<SemanticFixedArray>)
        (application: TypeApplicationDraft)
        builtin
        =
        let storage =
            match builtin with
            | BuiltinSmallList ->
                fixedArrays
                |> Seq.find (fun array -> array.TypeId = application.Arguments[1])
                |> Some
            | _ -> None

        let name, kind = builtinShape application.Arguments storage builtin
        let (ApplicationState(scope, _)) = state
        // The completed definition is one keyed entry of the body that demands it (as a declared
        // materialization), so a later body's read records whether it was there.
        scope.Open(DerivedKey("materialization", [ IdentityClaim.ofType application.TypeId ]))

        addApplication
            state
            (application.TypeId,
             { TypeId = application.TypeId
               Name = name
               Exported = true
               Sealed = false
               InlineOpaque = false
               ModuleOwned = false
               Kind = kind
               Representation = None
               MoveOnlyRoot = builtinMoveOnly kind
               MustDropRoot = builtinMustDrop kind
               NoSendRoot = false
               NoSuspendRoot = false
               Fields = []
               Cases = []
               FiniteScalar = None
               Origin = SyntheticOrigin.range })

        scope.Close()

    let tryBuiltinApplicationShape
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (fixedArrays: seq<SemanticFixedArray>)
        typeId
        =
        match applications.TryGetValue typeId with
        | true, ({ Template = BuiltinTemplate builtin } as application) ->
            let storage =
                match builtin with
                | BuiltinSmallList ->
                    fixedArrays
                    |> Seq.tryFind (fun array -> array.TypeId = application.Arguments[1])
                | _ -> None

            if builtin = BuiltinSmallList && storage.IsNone then
                None
            else
                let _, kind = builtinShape application.Arguments storage builtin
                Some(kind, builtinMoveOnly kind)
        | _ -> None

    // A materialization preserves imported member identities when available.
    // Fresh IDs and mapping entries precede each dependent type substitution;
    // mappings publish before the final opaque-representation demand.
    type MaterializationDraft =
        private
            { Application: TypeApplicationDraft
              ImportedFields: Map<FieldId, FieldId>
              ImportedCases: Map<CaseId, CaseId>
              FieldMappings: ResizeArray<FieldId * FieldId>
              CaseMappings: ResizeArray<CaseId * CaseId> }

    let prepareMaterialization (parameters: SemanticGenericParameter list) (application: TypeApplicationDraft) =
        let substitution =
            List.zip parameters application.Arguments
            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
            |> Map.ofList

        let fieldMappings = ResizeArray<FieldId * FieldId>()
        let caseMappings = ResizeArray<CaseId * CaseId>()
        let importedFields = application.FieldIds |> Map.ofList
        let importedCases = application.CaseIds |> Map.ofList

        substitution,
        { Application = application
          ImportedFields = importedFields
          ImportedCases = importedCases
          FieldMappings = fieldMappings
          CaseMappings = caseMappings }

    let prepareMaterializedField draft (field: SemanticField) context =
        let fieldId, next =
            match Map.tryFind field.FieldId draft.ImportedFields with
            | Some fieldId -> fieldId, context
            | None -> SemanticContext.addField context

        draft.FieldMappings.Add(field.FieldId, fieldId)
        fieldId, next

    let prepareMaterializedCase draft (case: SemanticCase) context =
        let caseId, next =
            match Map.tryFind case.CaseId draft.ImportedCases with
            | Some caseId -> caseId, context
            | None -> SemanticContext.addCase context

        draft.CaseMappings.Add(case.CaseId, caseId)
        caseId, next

    let publishMaterializedMappings draft =
        draft.Application.FieldIds <- draft.FieldMappings |> Seq.toList
        draft.Application.CaseIds <- draft.CaseMappings |> Seq.toList

    type BoundaryPathStep =
        | AcceptedPath
        | RejectedPath
        | FieldPaths of (TypeId * string list) list

    // Case paths first try an explicitly named field, then the existing implicit
    // single-field payload. The driver evaluates candidates with short-circuiting:
    // substitution/completion for the fallback must not run after first success.
    let boundaryPathStep (definition: Result<SemanticTypeDefinition option, Diagnostic list>) name rest =
        match definition with
        | Ok(Some definition) when definition.Kind = StructType || definition.Kind = ViewStructType ->
            match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
            | Some field -> FieldPaths [ field.Type, rest ]
            | None -> RejectedPath
        | Ok(Some definition) when definition.Kind = UnionType || definition.Kind = EnumType ->
            match definition.Cases |> List.tryFind (fun case -> case.Name = name) with
            | None -> RejectedPath
            | Some case ->
                match rest, case.Fields with
                | [], _ -> AcceptedPath
                | fieldName :: fieldRest, fields ->
                    let named =
                        fields
                        |> List.tryFind (fun field -> field.Name = fieldName)
                        |> Option.map (fun field -> field.Type, fieldRest)
                        |> Option.toList

                    let implicitPayload =
                        match fields with
                        | [ field ] -> [ field.Type, rest ]
                        | _ -> []

                    FieldPaths(named @ implicitPayload)
        | _ -> RejectedPath


    // Obligation queries use synthetic shape facts without publishing definitions
    // or allocating IDs. Declaration demands stay in the driver. Zero-length
    // arrays have no payload obligation; nonempty arrays expose their element.
    type ObligationStep =
        | ObligationDefinition of SemanticTypeDefinition option
        | ObligationDeclaration of TypeId

    let private obligationDefinition typeId moveOnly kind : SemanticTypeDefinition =
        { TypeId = typeId
          Name = ""
          Exported = false
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          Kind = kind
          Representation = None
          MoveOnlyRoot = moveOnly
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          Fields = []
          Cases = []
          FiniteScalar = None
          Origin = SyntheticOrigin.range }

    let builtinObligation builtins typeId =
        match BuiltinTypes.tryIdentity builtins typeId with
        | None -> ObligationDeclaration typeId
        | Some identity ->
            match OwnershipObligations.builtinOwnership identity with
            | BuiltinOwnership.StorageOwner
            | BuiltinOwnership.SharedClaim -> ObligationDefinition None
            | BuiltinOwnership.CopyScalar
            | BuiltinOwnership.CopyView
            | BuiltinOwnership.WriteToken
            | BuiltinOwnership.MoveOnlyValue
            | BuiltinOwnership.ErasedInterface
            | BuiltinOwnership.InlineCollection
            | BuiltinOwnership.InlineIterator ->
                ObligationDefinition(Some(obligationDefinition typeId false StructType))

    let tryStructuralObligation catalog typeId =
        SemanticTypeCatalog.knownCallables catalog
        |> Seq.tryFind (fun definition -> definition.TypeId = typeId)
        |> Option.orElseWith (fun () ->
            SemanticTypeCatalog.knownTuples catalog
            |> Seq.tryFind (fun definition -> definition.TypeId = typeId))
        |> Option.orElseWith (fun () ->
            SemanticTypeCatalog.fixedArrays catalog
            |> Seq.tryFind (fun array -> array.TypeId = typeId)
            |> Option.map (fun array ->
                if ConstantExtent.isZero array.Length then
                    obligationDefinition typeId false StructType
                else
                    obligationDefinition typeId true (OpaqueType array.ElementTypeId)))

    // A builtin application's obligation definition carries its representation kind and
    // the ownership table's MoveOnly root (write tokens are MoveOnly, OD2b).
    let applicationObligation (builtins: BuiltinTypes) typeId (application: TypeApplicationDraft) =
        let definition kind =
            ObligationDefinition(Some(obligationDefinition typeId (builtinMoveOnly kind) kind))

        match application.Template with
        | BuiltinTemplate BuiltinSmallList ->
            definition (SmallListType(application.Arguments.Head, builtins.Unit, KnownExtent 0UL))
        | BuiltinTemplate(BuiltinBox | BuiltinList | BuiltinOwnedArray | BuiltinShared | BuiltinWeak as builtin) ->
            definition (builtinShape application.Arguments None builtin |> snd)
        // Views, tokens and pointers own no payload: a placeholder struct carries the
        // table's MoveOnly root, so declaration borrow classification is unchanged.
        | BuiltinTemplate(BuiltinView | BuiltinMutView | BuiltinSpan | BuiltinMutableSpan | BuiltinAtomic | BuiltinPtr | BuiltinMutPtr | BuiltinNullablePtr | BuiltinNullableMutPtr | BuiltinOut | BuiltinOutPtr | BuiltinUninit as builtin) ->
            let moveOnly =
                builtinShape application.Arguments None builtin |> snd |> builtinMoveOnly

            ObligationDefinition(Some(obligationDefinition typeId moveOnly StructType))
        | DeclaredTemplate template -> ObligationDeclaration template
        | _ -> ObligationDefinition None

    let storageProblems tree (builtins: BuiltinTypes) (definition: SemanticTypeDefinition) =
        let isOpaqueAllocatorImplementation =
            match definition.Kind with
            | OpaqueType representation -> representation = builtins.Allocator
            | _ -> false

        if
            not isOpaqueAllocatorImplementation
            && (storedFields definition
                |> List.exists (fun field -> field.Type = builtins.Allocator))
        then
            [ diagnostic "SEM148" tree definition.Origin "Allocator cannot be stored in a user type" ]
        else
            []

    // RS1: the type graph of recursive types. A storage edge is the payload of a separately
    // allocated owner (Box, List, OwnedArray). Every other containment is an inline edge:
    // fields, case payloads, tuple elements, a fixed array's or SmallList's element whatever
    // its extent (zero included, as the HIR/MIR value-cycle verifiers and the backend cleanup
    // graph count it) and an opaque representation. Claims, callables, erased owners, views
    // and pointers own nothing inline and have no edge.
    type RecursiveEdge =
        { Target: TypeId
          Storage: bool
          Member: string }

    let recursiveEdges
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (fixedArrays: Map<TypeId, SemanticFixedArray>)
        typeId
        =
        match Map.tryFind typeId definitionsById with
        | Some definition ->
            let storage =
                match definition.Kind with
                | BoxType _
                | ListType _
                | OwnedArrayType _ -> true
                | _ -> false

            OwnershipObligations.recursiveStorageMembers definition
            |> List.map (fun step ->
                { Target = step.Type
                  Storage = storage
                  Member = step.Member })
        | None ->
            match Map.tryFind typeId fixedArrays with
            | Some array ->
                [ { Target = array.ElementTypeId
                    Storage = false
                    Member = "element" } ]
            | None -> []

    // The facts the recursive-type classification reads; it completes, interns and
    // materializes nothing.
    type RecursiveTypeFacts =
        { Tree: SyntaxTree
          Builtins: BuiltinTypes
          Definitions: Map<TypeId, SemanticTypeDefinition>
          FixedArrays: Map<TypeId, SemanticFixedArray>
          Applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>
          // Every type template's parameters, local and imported: the application of a
          // template to its own parameters is that template's declaration in the graph.
          TemplateParameters: Map<TypeId, TypeId list>
          // The const parameter a constant argument names, when it is exactly one.
          ConstantParameter: TypeId -> TypeId option
          // The current package's nominal declarations and type templates, with their
          // names and declaration ranges.
          Declarations: (TypeId * string * TextRange) list
          LocalTypes: Set<TypeId>
          // Type parameters, parameter/associated applications and the applications GR1
          // refused: checked at their own applications, never roots here.
          IsUnbounded: TypeId -> bool
          HasCleanupTarget: TypeId -> bool
          // The source syntaxes that requested an application, inherited ones included.
          RequestSyntaxes: TypeId -> TextRange list
          // Function and conformance templates with MustDrop-permitted parameters (BF-G3):
          // their declaration ranges and those parameters.
          MustDropScopes: (TextRange * Set<TypeId>) list
          // Box construction sites in source bodies: the payload and the expression.
          BoxConstructions: (TypeId * TextRange) list
          // The values a frame holds at a suspension point (an `await`, or the implicit
          // await of each `await for` step), which a cancelled frame reclaims implicitly:
          // owned bindings still available there, the awaited call's arguments and the
          // operands evaluated before it. Each is its type, a label for the message (a
          // quoted binding name or a description) and the suspension.
          SuspensionHolds: (TypeId * string * TextRange) list
          Describe: TypeId -> string }

    // RS3: whether a type has a finite value, as a formula over other types.
    type private Inhabitation =
        | Inhabited
        | Uninhabited
        | AllOf of TypeId list
        | AnyOf of TypeId list list

    let private inhabitation (facts: RecursiveTypeFacts) redirect typeId =
        match Map.tryFind typeId facts.Definitions with
        | Some definition ->
            let fields (members: SemanticField list) =
                members |> List.map (fun field -> redirect field.Type)

            let isApplication = facts.Applications.ContainsKey typeId

            match definition.Kind with
            | BoxType payload
            | SharedType payload
            | WeakType payload -> AllOf [ redirect payload ]
            | ListType _
            | OwnedArrayType _
            | SmallListType _ -> Inhabited
            | UnionType
            | FailureSetType _ when definition.Cases.IsEmpty -> Uninhabited
            | _ when not isApplication && not (facts.LocalTypes.Contains typeId) -> Inhabited
            | UnionType
            | FailureSetType _ -> AnyOf(definition.Cases |> List.map (fun case -> fields case.Fields))
            | StructType
            | ViewStructType -> AllOf(fields definition.Fields)
            | TupleType elements -> AllOf(elements |> List.map redirect)
            | _ -> Inhabited
        | None ->
            match Map.tryFind typeId facts.FixedArrays with
            | Some array when ConstantExtent.isZero array.Length -> Inhabited
            | Some array -> AllOf [ redirect array.ElementTypeId ]
            | None -> Inhabited

    // RS3: one pass per dependency component, callees first, computes the least and the
    // greatest fixed point of inhabitation with the components it depends on already
    // final (their least fixed point). A member the two disagree on is uninhabited
    // because of its own cycle; a member uninhabited for an outside reason agrees.
    let private cycleUninhabited (facts: RecursiveTypeFacts) redirect (nodes: TypeId list) =
        let formulas = Dictionary<TypeId, Inhabitation>()

        for node in nodes do
            formulas[node] <- inhabitation facts redirect node

        let dependencies node =
            match formulas[node] with
            | AllOf values -> values
            | AnyOf cases -> List.concat cases
            | Inhabited
            | Uninhabited -> []

        let final = Dictionary<TypeId, bool>()
        let flagged = HashSet<TypeId>()

        let valueOf (current: Dictionary<TypeId, bool>) typeId =
            match current.TryGetValue typeId with
            | true, value -> value
            | _ ->
                match final.TryGetValue typeId with
                | true, value -> value
                | _ -> true

        let evaluate current node =
            match formulas[node] with
            | Inhabited -> true
            | Uninhabited -> false
            | AllOf values -> values |> List.forall (valueOf current)
            | AnyOf cases -> cases |> List.exists (List.forall (valueOf current))

        let solve (members: TypeId list) seed =
            let current = Dictionary<TypeId, bool>()

            for member' in members do
                current[member'] <- seed

            let mutable changed = true

            while changed do
                changed <- false

                for member' in members do
                    let value = evaluate current member'

                    if value <> current[member'] then
                        current[member'] <- value
                        changed <- true

            current

        for members in GraphComponents.components nodes dependencies do
            let least = solve members false
            let greatest = solve members true

            for member' in members do
                final[member'] <- least[member']

                if greatest[member'] && not least[member'] then
                    flagged.Add member' |> ignore

        flagged

    // RS1-RS3 and RS8 at the declarations of the current package and at the source
    // syntaxes that request applications. The type graph is split into its strongly
    // connected components; membership, not reach, decides (a type that only reaches a
    // recursive component follows the ordinary rules):
    // - a component with an inline-only cycle has no finite size: SEM044 at each member
    //   declaration;
    // - a component with a storage edge is storage-recursive: it must not reach an
    //   obligation root (SEM150 at the declaration whose own member introduces the root,
    //   or at each request syntax of an application whose substituted member does), and
    //   it must have a finite value (SEM417 once, at its first member declaration).
    // SEM044 suppresses SEM150 and SEM417 for its component. Reports are in source order.
    let recursiveTypeProblems (facts: RecursiveTypeFacts) =
        let declarations =
            facts.Declarations
            |> List.map (fun (typeId, name, range) -> typeId, (name, range))
            |> Map.ofList

        let isParameter (parameter: TypeId) (argument: TypeId) =
            argument = parameter || facts.ConstantParameter argument = Some parameter

        let redirect typeId =
            match facts.Applications.TryGetValue typeId with
            | true,
              { Template = DeclaredTemplate template
                Arguments = arguments } when facts.Definitions.ContainsKey template ->
                match Map.tryFind template facts.TemplateParameters with
                | Some parameters when
                    parameters.Length = arguments.Length
                    && List.forall2 isParameter parameters arguments
                    ->
                    template
                | _ -> typeId
            | _ -> typeId

        let edges typeId =
            recursiveEdges facts.Definitions facts.FixedArrays typeId
            |> List.map (fun edge ->
                { edge with
                    Target = redirect edge.Target })

        let nodes =
            Seq.append facts.Definitions.Keys facts.FixedArrays.Keys
            |> Seq.distinct
            |> Seq.sortBy TypeId.value
            |> Seq.toList

        let components =
            GraphComponents.components nodes (fun typeId -> edges typeId |> List.map _.Target |> List.distinct)

        let uninhabited = lazy (cycleUninhabited facts redirect nodes)
        let errors = ResizeArray<Diagnostic>()
        let reportedSyntaxes = HashSet<TextRange>()

        let declarationOrder (members: TypeId list) =
            members
            |> List.choose (fun typeId ->
                Map.tryFind typeId declarations
                |> Option.map (fun (name, range) -> typeId, name, range))
            |> List.sortBy (fun (_, _, range) -> range.Start)

        let describeRoot root =
            match root with
            | RecursiveObligationRoot.MustDrop -> "a cleanup obligation"
            | RecursiveObligationRoot.Claim -> "a Shared or Weak claim"
            | RecursiveObligationRoot.ErasedInterface -> "an erased interface owner"
            | RecursiveObligationRoot.Unproven -> "an obligation it cannot prove absent"

        let describePath (path: RecursiveObligationStep list) =
            match path with
            | [] -> ""
            | first :: _ ->
                let types =
                    path |> List.map (fun step -> facts.Describe step.Type) |> String.concat " -> "

                $" through {first.Member} ({types})"

        let obligationWith (permitted: Set<TypeId>) (members: Set<TypeId>) (starts: RecursiveObligationStep list) =
            OwnershipObligations.recursiveStorageObligation
                facts.IsUnbounded
                (fun typeId -> BuiltinTypes.tryIdentity facts.Builtins typeId |> Option.isSome)
                (fun typeId -> permitted.Contains typeId || facts.HasCleanupTarget typeId)
                (fun typeId -> members.Contains(redirect typeId))
                (fun typeId -> Map.tryFind typeId facts.Definitions)
                (fun typeId -> Map.tryFind typeId facts.FixedArrays |> Option.map _.ElementTypeId)
                facts.Builtins.Allocator
                starts

        let obligation = obligationWith Set.empty

        let ownMembers typeId =
            match Map.tryFind typeId facts.Definitions with
            | Some definition -> OwnershipObligations.recursiveStorageMembers definition
            | None ->
                match Map.tryFind typeId facts.FixedArrays with
                | Some array ->
                    [ ({ Member = "element"
                         Type = array.ElementTypeId }
                      : RecursiveObligationStep) ]
                | None -> []

        // The storage-recursive components (no inline-only cycle), by member.
        let storageComponent = Dictionary<TypeId, TypeId list>()
        // Declarations reported with SEM150, across every component: an application of one
        // lies in its own component, which may come first, so applications are judged after
        // every declaration (one report at the declaration, none at its applications).
        let reportedDeclarations = HashSet<TypeId>()
        let applicationMembers = ResizeArray<Set<TypeId> * TypeId * TypeApplicationDraft>()

        for members in components do
            let memberSet = Set.ofList members

            let recursive =
                members.Length > 1
                || (edges members.Head |> List.exists (fun edge -> edge.Target = members.Head))

            if recursive then
                let inlineEdges typeId =
                    edges typeId
                    |> List.filter (fun edge -> not edge.Storage && memberSet.Contains edge.Target)

                let inlineCycle =
                    GraphComponents.components members (fun typeId -> inlineEdges typeId |> List.map _.Target)
                    |> List.filter (fun cycle ->
                        cycle.Length > 1
                        || (inlineEdges cycle.Head |> List.exists (fun edge -> edge.Target = cycle.Head)))
                    |> List.collect id
                    |> Set.ofList

                let memberDeclarations = declarationOrder members

                if not inlineCycle.IsEmpty then
                    for typeId, name, range in memberDeclarations do
                        let through =
                            inlineEdges typeId
                            |> List.tryFind (fun edge -> inlineCycle.Contains edge.Target)
                            |> Option.map (fun edge -> $" through {edge.Member}")
                            |> Option.defaultValue ""

                        errors.Add(
                            diagnostic
                                "SEM044"
                                facts.Tree
                                range
                                $"type '{name}' has recursive value layout{through}; store the recursive member through Box, List or OwnedArray"
                        )
                else
                    for member' in members do
                        storageComponent[member'] <- members

                    for typeId, name, range in memberDeclarations do
                        match obligation memberSet (ownMembers typeId) with
                        | Some(root, path) ->
                            reportedDeclarations.Add typeId |> ignore

                            errors.Add(
                                diagnostic
                                    "SEM150"
                                    facts.Tree
                                    range
                                    $"type '{name}' owns storage recursively and carries {describeRoot root}{describePath path}; recursive storage must be obligation-free"
                            )
                        | None -> ()

                    for typeId in members do
                        match facts.Applications.TryGetValue typeId with
                        | true, application when not (declarations.ContainsKey typeId) ->
                            applicationMembers.Add(memberSet, typeId, application)
                        | _ -> ()

                    match memberDeclarations with
                    | (_, _, range) :: _ when members |> List.exists uninhabited.Value.Contains ->
                        let names =
                            memberDeclarations
                            |> List.map (fun (_, name, _) -> $"'{name}'")
                            |> String.concat ", "

                        errors.Add(
                            diagnostic
                                "SEM417"
                                facts.Tree
                                range
                                $"recursive type {names} has no finite value: every value would contain another through its own storage; make the recursion optional with Option[Box[...]] or a collection"
                        )
                    | _ -> ()

        // One report per request syntax: of the applications a syntax requested (directly or
        // through its demand chain), the first by displayed type is reported, never the first by
        // TypeId, which follows allocation order (decision DS1; the sort is stable).
        for memberSet, typeId, application in
            applicationMembers |> Seq.sortBy (fun (_, typeId, _) -> facts.Describe typeId) do
            let templateReported =
                match application.Template with
                | DeclaredTemplate template -> reportedDeclarations.Contains template
                | _ -> false

            if not templateReported then
                match obligation memberSet (ownMembers typeId) with
                | Some(root, path) ->
                    for syntax in facts.RequestSyntaxes typeId do
                        if reportedSyntaxes.Add syntax then
                            errors.Add(
                                diagnostic
                                    "SEM150"
                                    facts.Tree
                                    syntax
                                    $"type '{facts.Describe typeId}' owns storage recursively and carries {describeRoot root}{describePath path}; recursive storage must be obligation-free"
                            )
                | None -> ()

        // RS2's template rule: in a function or conformance template whose `T` may carry a
        // cleanup obligation, a collection payload, a Box construction and a value held
        // across a suspension point (whose frame a cancellation reclaims; amendment K42)
        // would reclaim implicitly, so a storage-recursive component they reach must stay
        // obligation-free with `T` counted as a root. Every other position (a local or
        // parameter of the recursive type, IntoInner, conformance heads, Look-only derived
        // methods) disposes explicitly under the existing MustDrop rules, and MP1 leaves no
        // implicit cleanup on a Panic edge.
        let scopeOf (syntax: TextRange) =
            facts.MustDropScopes
            |> List.filter (fun (range, _) ->
                range.Start <= syntax.Start
                && syntax.Start + syntax.Length <= range.Start + range.Length)
            |> List.sortBy (fun (range, _) -> range.Length)
            |> List.tryHead
            |> Option.map snd

        let reachedObligation (permitted: Set<TypeId>) payload =
            let visited = HashSet<TypeId>()
            let pending = Queue<TypeId>([ redirect payload ])
            let mutable found = None

            while found.IsNone && pending.Count > 0 do
                let current = pending.Dequeue()

                if visited.Add current then
                    match storageComponent.TryGetValue current with
                    | true, members ->
                        let memberSet = Set.ofList members

                        found <-
                            members
                            |> List.tryPick (fun member' -> obligationWith permitted memberSet (ownMembers member'))
                    | _ -> ()

                    for edge in edges current do
                        pending.Enqueue edge.Target

            found

        let templateReport (syntax: TextRange) (subject: string) payload =
            match scopeOf syntax with
            | Some permitted when not permitted.IsEmpty && not (reportedSyntaxes.Contains syntax) ->
                match reachedObligation permitted payload with
                | Some(root, path) ->
                    reportedSyntaxes.Add syntax |> ignore

                    errors.Add(
                        diagnostic
                            "SEM150"
                            facts.Tree
                            syntax
                            $"{subject} in a template whose type parameter may carry a cleanup obligation would reclaim recursive storage implicitly, and that storage carries {describeRoot root}{describePath path}; recursive storage must be obligation-free"
                    )
                | None -> ()
            | _ -> ()

        for KeyValue(typeId, application) in facts.Applications do
            match application.Template, application.Arguments with
            | BuiltinTemplate(BuiltinList | BuiltinOwnedArray | BuiltinSmallList), payload :: _ ->
                for syntax in application.Requests do
                    templateReport syntax $"collection '{facts.Describe typeId}'" payload
            | _ -> ()

        for payload, syntax in facts.BoxConstructions do
            templateReport syntax $"constructing 'Box[{facts.Describe payload}]'" payload

        // One report per suspension, located there, naming every value it holds whose
        // storage carries an obligation (amendment K42).
        for suspension, holds in facts.SuspensionHolds |> List.groupBy (fun (_, _, range) -> range) do
            match scopeOf suspension with
            | Some permitted when not permitted.IsEmpty ->
                let offending =
                    holds
                    |> List.distinctBy (fun (typeId, label, _) -> label, typeId)
                    |> List.choose (fun (typeId, label, _) ->
                        reachedObligation permitted typeId
                        |> Option.map (fun found -> $"{label} ({facts.Describe typeId})", found))

                match offending with
                | (_, (root, path)) :: _ ->
                    let held = offending |> List.map fst |> String.concat ", "

                    errors.Add(
                        diagnostic
                            "SEM150"
                            facts.Tree
                            suspension
                            $"holding {held} across this suspension in a template whose type parameter may carry a cleanup obligation would leave its recursive storage to the frame's implicit reclaim on cancellation, and that storage carries {describeRoot root}{describePath path}; recursive storage must be obligation-free"
                    )
                | [] -> ()
            | _ -> ()

        errors
        |> Seq.sortBy (fun problem -> problem.Range |> Option.map _.Start |> Option.defaultValue -1)
        |> Seq.toList

    // Const identities and array extents carry generic dependencies even when
    // they have no nominal application row. Both publication queries follow them.
    let private valueDependencies catalog typeId =
        let rec scalar term =
            match term.Expression with
            | ScalarValue _ -> []
            | ScalarParameter parameter -> [ parameter ]
            | ScalarAssociatedConstant selection -> selection.Subject :: selection.Arguments
            | ScalarUnary(_, value) -> scalar value
            | ScalarBinary(left, _, right) -> scalar left @ scalar right

        match SemanticTypeCatalog.tryConstantArgument catalog typeId with
        | Some argument -> scalar argument.Term
        | None ->
            match SemanticTypeCatalog.tryFixedArray catalog typeId with
            | Some array -> array.ElementTypeId :: ConstantExtent.dependencies array.Length
            | None -> []

    // Concrete queries reject constructor identities. Closed
    // function-argument queries inspect only supplied constructor slots.
    // Each query uses fresh path visitation and the live catalog/application facts;
    // the generic parameter set is the driver's existing declaration snapshot.
    let isConcrete
        (builtins: BuiltinTypes)
        typeCatalog
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (genericParameterIds: Set<TypeId>)
        typeId
        =
        let rec isConcrete visiting typeId =
            if
                genericParameterIds.Contains typeId
                || (SemanticTypeCatalog.tryConstructor typeCatalog typeId |> Option.isSome)
            then
                false
            elif Set.contains typeId visiting then
                true
            elif
                valueDependencies typeCatalog typeId
                |> List.exists (fun dependency -> not (isConcrete (Set.add typeId visiting) dependency))
            then
                false
            else
                match
                    SemanticTypeCatalog.knownTuples typeCatalog
                    |> Seq.tryFind (fun definition -> definition.TypeId = typeId),
                    SemanticTypeCatalog.knownCallables typeCatalog
                    |> Seq.tryFind (fun definition -> definition.TypeId = typeId)
                with
                | Some { Kind = TupleType elements }, _ ->
                    elements |> List.forall (isConcrete (Set.add typeId visiting))
                | _, Some { Kind = CallableType contract } ->
                    [ yield! contract.ParameterTypes
                      yield contract.ResultType
                      yield! contract.FailureType |> Option.toList ]
                    |> List.forall (isConcrete (Set.add typeId visiting))
                | _ ->
                    match applicationsById.TryGetValue typeId with
                    | false, _ -> true
                    | true, application ->
                        not (genericParameterIds.Contains(SemanticTypeCatalog.templateId builtins application.Template))
                        && (application.Arguments |> List.forall (isConcrete (Set.add typeId visiting)))

        isConcrete Set.empty typeId

    let isClosedGenericArgument
        (builtins: BuiltinTypes)
        typeCatalog
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (genericParameterIds: Set<TypeId>)
        typeId
        =
        let rec isClosedGenericArgument visiting typeId =
            if genericParameterIds.Contains typeId then
                false
            elif Set.contains typeId visiting then
                true
            elif
                valueDependencies typeCatalog typeId
                |> List.exists (fun dependency -> not (isClosedGenericArgument (Set.add typeId visiting) dependency))
            then
                false
            else
                match
                    SemanticTypeCatalog.knownTuples typeCatalog
                    |> Seq.tryFind (fun definition -> definition.TypeId = typeId),
                    SemanticTypeCatalog.knownCallables typeCatalog
                    |> Seq.tryFind (fun definition -> definition.TypeId = typeId)
                with
                | Some { Kind = TupleType elements }, _ ->
                    elements |> List.forall (isClosedGenericArgument (Set.add typeId visiting))
                | _, Some { Kind = CallableType contract } ->
                    [ yield! contract.ParameterTypes
                      yield contract.ResultType
                      yield! contract.FailureType |> Option.toList ]
                    |> List.forall (isClosedGenericArgument (Set.add typeId visiting))
                | _ ->
                    match
                        SemanticTypeCatalog.tryConstructor typeCatalog typeId, applicationsById.TryGetValue typeId
                    with
                    | Some constructor, _ ->
                        constructor.Arguments
                        |> List.choose id
                        |> List.forall (isClosedGenericArgument (Set.add typeId visiting))
                    | None, (true, application) ->
                        not (genericParameterIds.Contains(SemanticTypeCatalog.templateId builtins application.Template))
                        && (application.Arguments
                            |> List.forall (isClosedGenericArgument (Set.add typeId visiting)))
                    | _ -> true

        isClosedGenericArgument Set.empty typeId

    // Final scoped-result checks walk only stored fields in the supplied definition
    // snapshot. The stack and visited set belong to one query, including cycles.
    let containsScopedCallable (definitionsById: Map<TypeId, SemanticTypeDefinition>) typeId =
        let pending = Stack<TypeId>()
        let visited = HashSet<TypeId>()
        let mutable found = false
        pending.Push typeId

        while not found && pending.Count > 0 do
            let current = pending.Pop()

            if visited.Add current then
                match Map.tryFind current definitionsById with
                | Some { Kind = CallableType contract } when contract.Scoped -> found <- true
                | Some definition -> storedFields definition |> List.iter (fun field -> pending.Push field.Type)
                | None -> ()

        found

    let isScopedCarrier (definitionsById: Map<TypeId, SemanticTypeDefinition>) typeId =
        Map.tryFind typeId definitionsById
        |> Option.exists (fun definition ->
            definition.MoveOnlyRoot && definition.MustDropRoot && definition.NoSuspendRoot)

    // A bare Box or List value has no owner provenance on a failure channel (SEM153).
    // Function headers, interface methods and closure literals share this rule (A42);
    // storage held inside a failure aggregate is ordinary owned data.
    let storageFailureDiagnostic tree range storageName =
        diagnostic "SEM153" tree range $"{storageName} failure type requires owner provenance"

    let storageFailureName (kind: SemanticTypeKind) =
        match kind with
        | BoxType _ -> Some "Box"
        | ListType _ -> Some "List"
        | _ -> None

    // Signature storage checks use the completed definition snapshot.
    // Diagnostics are returned in
    // declaration order, with no normalization or declaration demand between them.
    let headerStorageProblems
        tree
        (builtins: BuiltinTypes)
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (header: FunctionHeader)
        =
        let errors = ResizeArray<Diagnostic>()

        if
            header.ResultType = builtins.Allocator
            || header.FailureType = Some builtins.Allocator
        then
            errors.Add(diagnostic "SEM148" tree header.Syntax.Range "Allocator cannot be returned or failed")

        header.FailureType
        |> Option.bind (fun failure -> Map.tryFind failure definitionsById)
        |> Option.bind (fun definition -> storageFailureName definition.Kind)
        |> Option.iter (storageFailureDiagnostic tree header.Syntax.Range >> errors.Add)

        if
            List.zip3 header.ParameterTypes header.ParameterRoles header.ParameterModes
            |> List.exists (fun (typeId, role, mode) ->
                typeId = builtins.Allocator && (role = UsingCapability || mode <> Look))
        then
            errors.Add(
                diagnostic
                    "SEM148"
                    tree
                    header.Syntax.Range
                    "Allocator cannot be a using capability and must use Look authority"
            )

        if
            List.zip header.ParameterTypes header.ParameterRoles
            |> List.exists (fun (typeId, role) ->
                role = StorageDestination
                && typeId <> builtins.Allocator
                && not (
                    header.Constraints
                    |> List.exists (fun constraint' ->
                        constraint'.Subject = typeId
                        && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                        && constraint'.Arguments.IsEmpty)
                ))
        then
            errors.Add(diagnostic "SEM148" tree header.Syntax.Range "StorageDestination requires an Allocator value")

        if (header.ParameterRoles |> List.filter ((=) StorageDestination) |> List.length) > 1 then
            errors.Add(
                diagnostic "SEM145" tree header.Syntax.Range "a function may declare at most one StorageDestination"
            )

        errors |> Seq.toList

    // Generative admission and later failure-disposition checks share this exact
    // snapshot and cumulative graph budget. Live declaration collections contribute
    // only while constructing it; no query rebuilds the graph or resets its work.
    type GenerativeFacts =
        private
            { Definitions: Map<TypeId, SemanticTypeDefinition>
              Containment: SemanticTypeGraph.Containment<TypeId> }

    let generativeFacts
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (callableTypes: seq<SemanticTypeDefinition>)
        (tupleTypes: seq<SemanticTypeDefinition>)
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (fixedArrays: seq<SemanticFixedArray>)
        =
        let generativeDefinitionsById =
            Seq.concat [ definitionsById.Values :> seq<_>; callableTypes; tupleTypes ]
            |> Seq.distinctBy _.TypeId
            |> Seq.map (fun definition -> definition.TypeId, definition)
            |> Map.ofSeq

        let fixedArraysById =
            fixedArrays |> Seq.map (fun array -> array.TypeId, array) |> Map.ofSeq

        let semanticTypeIds =
            [ yield! generativeDefinitionsById.Keys
              yield! applicationsById.Keys
              yield! fixedArraysById.Keys
              for definition in generativeDefinitionsById.Values do
                  yield! children definition
              for application in applicationsById.Values do
                  yield! application.Arguments
              for array in fixedArraysById.Values do
                  yield array.ElementTypeId ]
            |> Set.ofList

        let semanticChildren typeId =
            [ yield!
                  Map.tryFind typeId generativeDefinitionsById
                  |> Option.map children
                  |> Option.defaultValue []
              match applicationsById.TryGetValue typeId with
              | true, application -> yield! application.Arguments
              | false, _ -> ()
              match Map.tryFind typeId fixedArraysById with
              | Some array -> yield array.ElementTypeId
              | None -> () ]

        let containment = SemanticTypeGraph.containment semanticTypeIds semanticChildren

        { Definitions = generativeDefinitionsById
          Containment = containment }

    let tryGenerativeDefinition facts typeId = Map.tryFind typeId facts.Definitions

    let containsGenerativeType facts needle root =
        SemanticTypeGraph.contains facts.Containment needle root

    // Declaration disposition queries use their original completed-definition
    // snapshot and consult the live fixed-array sequence only on a definition miss.
    // OwnershipObligations owns the shapes, traversal, cycle handling and work bounds.
    let dispositionCopyShape
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (fixedArrays: seq<SemanticFixedArray>)
        typeId
        =
        match Map.tryFind typeId definitionsById with
        | Some definition -> Some(OwnershipObligations.semanticCopyShape definition)
        | None ->
            fixedArrays
            |> Seq.tryFind (fun array -> array.TypeId = typeId)
            |> Option.map (fun array -> OwnershipObligations.fixedArrayCopyShape array.Length array.ElementTypeId)

    /// The write-authority shape of a type (OwnershipObligations.carriesWriteAuthority).
    let writeAuthorityShape
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (fixedArrays: seq<SemanticFixedArray>)
        typeId
        =
        match Map.tryFind typeId definitionsById with
        | Some definition -> Some(OwnershipObligations.semanticWriteAuthorityShape definition)
        | None ->
            fixedArrays
            |> Seq.tryFind (fun array -> array.TypeId = typeId)
            |> Option.map (fun array -> OwnershipObligations.WriteAuthorityMembers [ array.ElementTypeId ])

    // Called after the driver's definition demand. Read live application/array
    // facts in the original order; no whole-graph snapshot or completion here.
    let completedChildren
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (fixedArrays: seq<SemanticFixedArray>)
        (definition: SemanticTypeDefinition option)
        current
        =
        [ yield! definition |> Option.map children |> Option.defaultValue []
          match applications.TryGetValue current with
          | true, application -> yield! application.Arguments
          | _ -> ()
          match fixedArrays |> Seq.tryFind (fun array -> array.TypeId = current) with
          | Some array -> yield array.ElementTypeId
          | None -> () ]

    // Nominal membership precedes the driver's erased-boundary lookup; structural
    // membership follows it. Keep those short-circuit phases separate because the
    // boundary store is owned by a later module and all these facts remain live.
    let hasNominalRepresentation
        (localTypeIds: Set<TypeId>)
        (importedDefinitions: Map<TypeId, SemanticTypeDefinition>)
        state
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        typeId
        =
        localTypeIds.Contains typeId
        || importedDefinitions.ContainsKey typeId
        || hasTemplate state typeId
        || (match applications.TryGetValue typeId with
            | true, { Template = DeclaredTemplate _ }
            | true, { Template = BuiltinTemplate _ } -> true
            | _ -> false)

    let hasStructuralRepresentation
        (foreignTypes: seq<SemanticTypeDefinition>)
        (callableTypes: seq<SemanticTypeDefinition>)
        (tupleTypes: seq<SemanticTypeDefinition>)
        typeId
        =
        Seq.concat [ foreignTypes; callableTypes; tupleTypes ]
        |> Seq.exists (fun definition -> definition.TypeId = typeId)

    // Concurrency owns crossing traversal and its state. These declaration facts
    // preserve the exact builtin set and fixed-array precedence after a successful
    // definition demand, including empty arrays and unknown nominal definitions.
    let crossingBuiltin (builtins: BuiltinTypes) typeId =
        IntegerConversion.isPrimitiveScalar builtins typeId
        || FloatOperation.isFloat builtins typeId
        || typeId = builtins.Bool
        || typeId = builtins.Unit
        || typeId = builtins.AllocError
        || (FfiBinding.tryScalar builtins typeId |> Option.isSome)

    let crossingShape (fixedArrays: seq<SemanticFixedArray>) typeId (definition: SemanticTypeDefinition option) =
        match fixedArrays |> Seq.tryFind (fun array -> array.TypeId = typeId), definition with
        | Some array, _ -> Some(CrossingPayload(false, false, array.ElementTypeId))
        | None, Some definition ->
            let noSend, noSuspend = definition.NoSendRoot, definition.NoSuspendRoot

            match definition.Kind with
            | BoxType payload
            | ListType payload
            | OwnedArrayType payload
            | SharedType payload
            | WeakType payload
            | AtomicType payload
            | SmallListType(payload, _, _) -> Some(CrossingPayload(noSend, noSuspend, payload))
            | ViewType payload
            | SpanType payload -> Some(CrossingSharePayload(noSend, noSuspend, payload))
            | MutViewType _
            | MutableSpanType _
            | RawPointerType _
            | CFunctionPointerType _ -> Some(CrossingNone(noSend, noSuspend))
            | OpaqueType representation when definition.Fields.IsEmpty && definition.Cases.IsEmpty ->
                Some(CrossingPayload(noSend, noSuspend, representation))
            | _ ->
                Some(
                    CrossingAggregate(
                        noSend,
                        noSuspend,
                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.map _.Type
                    )
                )
        | None, None -> None

    // Imported builtin representations prepare the original source application row.
    // First matching explicit concreteness wins, otherwise the existing true default;
    // the declaration index separately owns alias/index/list publication.
    let importedBuiltinApplication
        (importedTypeApplications: SemanticTypeApplication list)
        (definition: SemanticTypeDefinition)
        : TypeApplicationDraft option =
        let template, arguments =
            match definition.Kind with
            | BoxType argument -> Some(BuiltinTemplate BuiltinBox), [ argument ]
            | ViewType argument -> Some(BuiltinTemplate BuiltinView), [ argument ]
            | MutViewType argument -> Some(BuiltinTemplate BuiltinMutView), [ argument ]
            | SpanType argument -> Some(BuiltinTemplate BuiltinSpan), [ argument ]
            | MutableSpanType argument -> Some(BuiltinTemplate BuiltinMutableSpan), [ argument ]
            | ListType argument -> Some(BuiltinTemplate BuiltinList), [ argument ]
            | SmallListType(element, storage, _) -> Some(BuiltinTemplate BuiltinSmallList), [ element; storage ]
            | SmallListIteratorType representation -> Some(BuiltinTemplate BuiltinSmallListIterator), [ representation ]
            | OwnedArrayType argument -> Some(BuiltinTemplate BuiltinOwnedArray), [ argument ]
            | SharedType argument -> Some(BuiltinTemplate BuiltinShared), [ argument ]
            | WeakType argument -> Some(BuiltinTemplate BuiltinWeak), [ argument ]
            | AtomicType argument -> Some(BuiltinTemplate BuiltinAtomic), [ argument ]
            | RawPointerType(ReadPointer, argument) -> Some(BuiltinTemplate BuiltinPtr), [ argument ]
            | RawPointerType(MutablePointer, argument) -> Some(BuiltinTemplate BuiltinMutPtr), [ argument ]
            | RawPointerType(NullableReadPointer, argument) -> Some(BuiltinTemplate BuiltinNullablePtr), [ argument ]
            | RawPointerType(NullableMutablePointer, argument) ->
                Some(BuiltinTemplate BuiltinNullableMutPtr), [ argument ]
            | RawPointerType(OutValue, argument) -> Some(BuiltinTemplate BuiltinOut), [ argument ]
            | RawPointerType(OutPointer, argument) -> Some(BuiltinTemplate BuiltinOutPtr), [ argument ]
            | RawPointerType(Uninitialized, argument) -> Some(BuiltinTemplate BuiltinUninit), [ argument ]
            | _ -> None, []

        match template with
        | Some template ->
            let application =
                { TypeId = definition.TypeId
                  Template = template
                  Arguments = arguments
                  Imported = true
                  ImportedConcrete =
                    importedTypeApplications
                    |> List.tryFind (fun application -> application.TypeId = definition.TypeId)
                    |> Option.map _.Concrete
                    |> Option.orElse (Some true)
                  FieldIds = []
                  CaseIds = []
                  Requests = [] }

            Some application
        | None -> None

    // The body's closure environment classifier (CE4) first performs its ordinary definition
    // demand. Only a missing definition gets this empty builtin fallback; unlike
    // declaration obligation admission, this includes every builtin identity.
    let bodyBuiltinObligation builtins typeId =
        BuiltinTypes.tryIdentity builtins typeId
        |> Option.map (fun _ -> obligationDefinition typeId false StructType)

    // Generated closure environments and explicit scoped carriers have their own
    // ownership rules. Other durable owners reject stored scoped callables in
    // field-then-case-field order using the completed definition snapshot only.
    let scopedStorageProblems
        tree
        builtins
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (closureEnvironmentTemplates: Set<TypeId>)
        definitionsById
        (definition: SemanticTypeDefinition)
        =
        let closureEnvironment =
            match applicationsById.TryGetValue definition.TypeId with
            | true, application ->
                closureEnvironmentTemplates.Contains(SemanticTypeCatalog.templateId builtins application.Template)
            | _ -> false

        if
            not closureEnvironment
            && not (isScopedCarrier definitionsById definition.TypeId)
        then
            definition.Fields @ (definition.Cases |> List.collect _.Fields)
            |> List.filter (_.Type >> containsScopedCallable definitionsById)
            |> List.map (fun field ->
                diagnostic "SEM299" tree field.Origin "scoped callable cannot escape into durable storage")
        else
            []

    // Declaration-only scoped carriers are the existing result-boundary exception;
    // ordinary results still reject every scoped callable in their stored shape.
    let scopedResultProblem tree definitionsById (header: FunctionHeader) =
        if
            containsScopedCallable definitionsById header.ResultType
            && not (
                header.Syntax.DeclarationOnly
                && isScopedCarrier definitionsById header.ResultType
            )
        then
            Some(diagnostic "SEM299" tree header.Syntax.Range "scoped callable cannot escape through a function result")
        else
            None
