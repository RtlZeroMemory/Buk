// What this file is:
// TypeDefinitions owns nominal completion and completed generic representations.
// What it does:
// Prepares representations and ordered members; owns nominal, materialized and
// containment caches, separating unknown, active and cached diagnostic results.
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
            { Templates: Dictionary<TypeId, SemanticTypeDefinition>
              Active: HashSet<TypeId>
              Results: Dictionary<TypeId, Result<SemanticTypeDefinition, Diagnostic list>> }

    let create (imports: SemanticTypeTemplate list) =
        { Templates =
            Dictionary<TypeId, SemanticTypeDefinition>(
                imports
                |> Seq.map (fun template -> KeyValuePair(template.Definition.TypeId, template.Definition))
            )
          Active = HashSet<TypeId>()
          Results = Dictionary<TypeId, Result<SemanticTypeDefinition, Diagnostic list>>() }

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

    let finishNominal state (header: TypeHeader) result =
        state.Results.Add(header.TypeId, result)

        match result with
        | Ok definition when not header.Parameters.IsEmpty -> state.Templates.Add(header.TypeId, definition)
        | _ -> ()

        result

    let leaveNominal state typeId = state.Active.Remove typeId |> ignore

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
              Representation: CRepresentation option }

    type CaseDraft =
        private
            { CaseId: CaseId
              Name: string
              Origin: TextRange
              Fields: ResizeArray<SemanticField> }

    let prepareDefinition tree (header: TypeHeader) =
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
                    match Int32.TryParse(text.Substring(14, text.Length - 15)) with
                    | true, packing when packing > 0 && (packing &&& (packing - 1)) = 0 ->
                        Some(PackedCRepresentation packing)
                    | _ ->
                        problems.Add(
                            diagnostic "SEM242" tree attribute.Range "C packing must be a positive power of two"
                        )

                        None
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
            header.Syntax.Kind = UnionDeclaration
            && representation.IsSome
            && not (
                header.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "unsafe")
            )
        then
            problems.Add(diagnostic "SEM245" tree header.Syntax.Range "a raw C union must be declared unsafe")

        if header.Syntax.Kind = FlagsEnumDeclaration then
            problems.Add(
                diagnostic
                    "SEM067"
                    tree
                    header.Syntax.Range
                    "flags enum requires unsigned bit-value semantics not yet admitted"
            )

        let draft =
            { Header = header
              Tree = tree
              Problems = problems
              Fields = ResizeArray<SemanticField>()
              Cases = ResizeArray<SemanticCase>()
              SeenFields = HashSet<string>(StringComparer.Ordinal)
              SeenCases = HashSet<string>(StringComparer.Ordinal)
              Representation = representation }

        let opaqueType =
            if header.Syntax.Kind <> OpaqueDeclaration then
                None
            else
                match header.Syntax.Representation with
                | None ->
                    problems.Add(
                        diagnostic
                            "SEM177"
                            tree
                            header.Syntax.Range
                            "representationless opaque types require a compiler primitive owner"
                    )

                    None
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
                  Fields = ResizeArray<SemanticField>() }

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
        draft.Cases.Add
            { CaseId = pending.CaseId
              Name = pending.Name
              Fields = pending.Fields |> Seq.toList
              Origin = pending.Origin }

    let finishDefinition (draft: DefinitionDraft) unitType =
        let header = draft.Header
        let representation = draft.Representation
        let fields = draft.Fields
        let cases = draft.Cases
        let problems = draft.Problems

        let definition =
            { TypeId = header.TypeId
              Name = header.Name
              Exported = header.Syntax.ExportKeyword.IsSome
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
                    match fields |> Seq.tryHead with
                    | Some field -> OpaqueType field.Type
                    | None -> OpaqueType unitType
              Fields = fields |> Seq.toList
              Cases = cases |> Seq.toList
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
    type ApplicationState = private ApplicationState of Dictionary<TypeId, SemanticTypeDefinition>

    let createApplications () =
        ApplicationState(Dictionary<TypeId, SemanticTypeDefinition>())

    let hasApplication (ApplicationState values) typeId = values.ContainsKey typeId
    let tryApplication (ApplicationState values) typeId = values.TryGetValue typeId
    let addApplication (ApplicationState values) (typeId, definition) = values.Add(typeId, definition)

    let applications (ApplicationState values) =
        values.Values :> seq<SemanticTypeDefinition>

    // Semantic children used by containment and declaration closure. Callable
    // result/failure and representation payload edges retain their original order.
    let children (definition: SemanticTypeDefinition) =
        match definition.Kind with
        | CallableType contract ->
            [ yield! contract.ParameterTypes
              yield contract.ResultType
              yield! contract.FailureType |> Option.toList ]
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
        | _ ->
            definition.Fields @ (definition.Cases |> List.collect _.Fields)
            |> List.map _.Type
