// What this file is:
// FunctionApplications owns admitted function and interface application indexes.
// What it does:
// Keeps each ordered growing draft collection and its corresponding identity index.
// Why and how:
// The driver proves constraints and resolves the applied signature before source
// publication. Imported drafts precede their applied-header demand. Interface
// requests allocate function then body through SemanticContext only on a miss.
// Consumers drain the growing collection by count/index before freezing results.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

module internal FunctionApplications =
    type State =
        private
            { Drafts: ResizeArray<FunctionApplicationDraft>
              Interfaces: ResizeArray<SemanticFunctionApplication>
              Headers: Dictionary<FunctionId * TypeId list, FunctionHeader>
              InterfaceIds: Dictionary<FunctionId * TypeId list, FunctionId> }

    let create () =
        { Drafts = ResizeArray<FunctionApplicationDraft>()
          Interfaces = ResizeArray<SemanticFunctionApplication>()
          Headers = Dictionary<FunctionId * TypeId list, FunctionHeader>()
          InterfaceIds = Dictionary<FunctionId * TypeId list, FunctionId>() }

    let tryHeader state key = state.Headers.TryGetValue key
    let addDraft state draft = state.Drafts.Add draft
    let addHeader state key header = state.Headers.Add(key, header)

    let addInterface state (application: SemanticFunctionApplication) =
        state.Interfaces.Add application
        state.InterfaceIds.Add((application.TemplateFunctionId, application.Arguments), application.FunctionId)

    let requestInterface state template arguments context =
        match state.InterfaceIds.TryGetValue((template, arguments)) with
        | true, functionId -> functionId, context
        | _ ->
            let functionId, next = SemanticContext.addFunction context
            let bodyId, next = SemanticContext.addBody next

            addInterface
                state
                { FunctionId = functionId
                  BodyId = bodyId
                  TemplateFunctionId = template
                  Arguments = arguments
                  GenerativeDomain = None
                  LocalIds = []
                  Concrete = false }

            functionId, next

    let publishSource state (template: FunctionHeader) arguments functionId bodyId application =
        state.Drafts.Add
            { FunctionId = functionId
              BodyId = bodyId
              Template = template
              Arguments = arguments
              GenerativeDomain =
                template.GenerativeParameter
                |> Option.bind (fun parameter ->
                    template.GenericParameters
                    |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
                    |> Option.map (fun index -> arguments[index]))
              LocalIds = [] }

        state.Headers.Add((template.FunctionId, arguments), application)

    let drafts state =
        state.Drafts :> seq<FunctionApplicationDraft>

    let interfaces state =
        state.Interfaces :> seq<SemanticFunctionApplication>

    let headers state =
        state.Headers.Values :> seq<FunctionHeader>

    let count state = state.Drafts.Count
    let item state index = state.Drafts[index]
