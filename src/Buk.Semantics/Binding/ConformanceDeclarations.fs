// What this file is:
// ConformanceDeclarations owns source conformance completion and publication state.
// What it does:
// Caches syntax-identity results, tracks active demands, drafts, selected parents
// and synthesized default implementations.
// Why and how:
// Syntax keys retain reference identity. Draft publication precedes rule registration
// and method-header publication; result caching follows both. The driver resolves
// dependencies and leaves active membership in finally. Parent and default updates
// retain their original phase and ordering, without a resolver callback.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal ConformanceDeclarations =
    open BindingModel

    type State =
        private
            { Drafts: ResizeArray<ConformanceDraft>
              Results: Dictionary<ConformanceSyntax, Result<ConformanceDraft, Diagnostic list>>
              Active: HashSet<ConformanceSyntax>
              DefaultKeys: HashSet<InterfaceId * TypeId list>
              Defaults: Dictionary<ConformanceId, SemanticInterfaceMethod * TypeId>
              Parents: Dictionary<ConformanceId, ConformanceId option> }

    let create () =
        { Drafts = ResizeArray<ConformanceDraft>()
          Results = Dictionary<ConformanceSyntax, Result<ConformanceDraft, Diagnostic list>>(HashIdentity.Reference)
          Active = HashSet<ConformanceSyntax>(HashIdentity.Reference)
          DefaultKeys = HashSet<InterfaceId * TypeId list>()
          Defaults = Dictionary<ConformanceId, SemanticInterfaceMethod * TypeId>()
          Parents = Dictionary<ConformanceId, ConformanceId option>() }

    let registerDraft state normalization (draft: ConformanceDraft) =
        state.Drafts.Add draft

        TypeNormalization.registerRule
            normalization
            TypeNormalization.DeclaredRule
            { ConformanceId = draft.ConformanceId
              Parent = None
              Parameters = draft.Parameters
              Target = draft.TargetTypeId
              InterfaceId = draft.Interface.InterfaceId
              Arguments = draft.InterfaceArguments
              Prerequisites = draft.Constraints
              AssociatedTypes = None }

    let beginCompletion state tree (syntax: ConformanceSyntax) =
        match state.Results.TryGetValue syntax with
        | true, result -> Some result
        | _ when state.Active.Contains syntax ->
            Some(Error [ diagnostic "SEM325" tree syntax.Range "cyclic conformance completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error [ diagnostic "SEM324" tree syntax.Range "conformance completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add syntax |> ignore
            None

    let finishCompletion state syntax result =
        state.Results.Add(syntax, result)
        result

    let leaveCompletion state syntax = state.Active.Remove syntax |> ignore
    let hasDefault state key = state.DefaultKeys.Contains key

    let registerDefault state key conformanceId method' payload =
        state.Defaults.Add(conformanceId, (method', payload))
        state.DefaultKeys.Add key |> ignore

    let setParent state normalization childId parent =
        state.Parents[childId] <- parent
        TypeNormalization.setParent normalization childId parent

    let tryParent state conformanceId = state.Parents.TryGetValue conformanceId
    let drafts state = state.Drafts :> seq<ConformanceDraft>

    let defaults state =
        state.Defaults :> seq<KeyValuePair<ConformanceId, SemanticInterfaceMethod * TypeId>>

    // Admit conformance parameters before target/interface demands. Rejected names
    // consume no identity; accepted parameters enter the shared catalog in order.
    let prepareParameters tree catalog (syntax: ConformanceSyntax) context =
        let mutable currentContext = context
        let problems = ResizeArray<Diagnostic>()
        let parameters = ResizeArray<SemanticGenericParameter>()
        let names = HashSet<string>(StringComparer.Ordinal)

        for parameter in syntax.GenericParameters do
            match parameter with
            | ConstParameterSyntax(token, _) ->
                problems.Add(
                    diagnostic
                        "SEM081"
                        tree
                        token.Range
                        "const generic parameters require the admitted usize const domain"
                )
            | ConstructorParameterSyntax(token, arity) when
                reservedCapabilityWitnessName token.Text || not (names.Add token.Text)
                ->
                problems.Add(
                    diagnostic "SEM077" tree token.Range $"invalid or duplicate constructor parameter '{token.Text}'"
                )
            | ConstructorParameterSyntax(token, arity) ->
                let typeId, next = SemanticContext.addType currentContext
                currentContext <- next

                parameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = ConstructorKind arity }
            | TypeParameterSyntax token when reservedCapabilityWitnessName token.Text || not (names.Add token.Text) ->
                problems.Add(diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'")
            | TypeParameterSyntax token ->
                let typeId, next = SemanticContext.addType currentContext
                currentContext <- next

                parameters.Add
                    { TypeId = typeId
                      Name = token.Text
                      Kind = ConcreteTypeKind }

        let parameters = parameters |> Seq.toList

        parameters
        |> List.iter (fun parameter -> SemanticTypeCatalog.registerParameter catalog parameter)

        let substitution =
            parameters
            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
            |> Map.ofList

        parameters, substitution, (names |> Seq.toList), currentContext, problems |> Seq.toList
