// What this file is:
// RangeIdentity owns authenticated Range, RangeInclusive and RangeIter shapes.
// What it does:
// Resolves those Kernel applications and their integer payloads from the
// authenticated catalog, then exposes the Start payload used by delayed
// endpoint inference.
// Why and how:
// Expression inference cannot call RangeBinding (later compile item). Both
// owners share this shape fact so a field named Start is not the language
// interval. Construction and compiler-known methods stay in RangeBinding.

namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

[<RequireQualifiedAccess>]
module internal RangeIdentity =
    open BindingModel

    type RangeForm =
        | HalfOpen
        | Inclusive

    type RangeShape =
        { Form: RangeForm
          Type: TypeId
          Payload: TypeId
          Start: SemanticField
          Bound: SemanticField }

    type IterShape =
        { Type: TypeId
          Payload: TypeId
          NextValue: SemanticField
          Stop: SemanticField
          Step: SemanticField
          Ascending: SemanticField
          Exhausted: SemanticField }

    let private field name (definition: SemanticTypeDefinition) =
        definition.Fields |> List.tryFind (fun field -> field.Name = name)

    let private declaredTemplate (draft: TypeApplicationDraft) =
        match draft.Template with
        | DeclaredTemplate typeId -> Some typeId
        | _ -> None

    let applicationPayload
        (authenticated: Map<AuthenticatedTypeIdentity, TypeId>)
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        identity
        typeId
        =
        match Map.tryFind identity authenticated, applications.TryGetValue typeId with
        | Some template, (true, draft) when declaredTemplate draft = Some template && draft.Arguments.Length = 1 ->
            Some draft.Arguments.Head
        | _ -> None

    let tryShape
        (authenticated: Map<AuthenticatedTypeIdentity, TypeId>)
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (tryDefinition: TypeId -> SemanticTypeDefinition option)
        typeId
        =
        let complete form payload boundName =
            tryDefinition typeId
            |> Option.bind (fun definition ->
                match field "Start" definition, field boundName definition with
                | Some start, Some bound ->
                    Some
                        { Form = form
                          Type = typeId
                          Payload = payload
                          Start = start
                          Bound = bound }
                | _ -> None)

        match applicationPayload authenticated applications RangeType typeId with
        | Some payload -> complete HalfOpen payload "End"
        | None ->
            match applicationPayload authenticated applications RangeInclusiveType typeId with
            | Some payload -> complete Inclusive payload "Last"
            | None -> None

    let tryIterShape
        (authenticated: Map<AuthenticatedTypeIdentity, TypeId>)
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (tryDefinition: TypeId -> SemanticTypeDefinition option)
        typeId
        =
        applicationPayload authenticated applications RangeIterType typeId
        |> Option.bind (fun payload ->
            tryDefinition typeId
            |> Option.bind (fun definition ->
                match
                    field "NextValue" definition,
                    field "Stop" definition,
                    field "Step" definition,
                    field "Ascending" definition,
                    field "Exhausted" definition
                with
                | Some nextValue, Some stop, Some step, Some ascending, Some exhausted ->
                    Some
                        { Type = typeId
                          Payload = payload
                          NextValue = nextValue
                          Stop = stop
                          Step = step
                          Ascending = ascending
                          Exhausted = exhausted }
                | _ -> None))

    let endpointType
        (builtins: BuiltinTypes)
        (authenticated: Map<AuthenticatedTypeIdentity, TypeId>)
        applications
        tryDefinition
        expected
        =
        expected
        |> Option.bind (tryShape authenticated applications tryDefinition)
        |> Option.map _.Payload
        |> Option.filter (NumericBinding.isInteger builtins)
