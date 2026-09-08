// What this file is:
// InterfaceBinding owns interface declaration completion and source/import drafts.
// What it does:
// Registers successful definitions, caches results and bounds active completion.
// Why and how:
// The declaration driver resolves member dependencies between begin and finish.
// Publication preserves draft, normalization, definition-index and result order;
// finally releases active membership after either success or failure. Consumers
// receive immutable map values or enumeration, not mutable completion tables.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal InterfaceBinding =
    open BindingModel

    type State =
        private
            { Headers: Map<InterfaceId, InterfaceHeader>
              Drafts: ResizeArray<SemanticInterface<AssociatedConstantDefault>>
              mutable ById: Map<InterfaceId, SemanticInterface<AssociatedConstantDefault>>
              Results: Dictionary<InterfaceId, Result<SemanticInterface<AssociatedConstantDefault>, Diagnostic list>>
              Active: HashSet<InterfaceId> }

    let withInterfaceConstants constants (interface': SemanticInterface<'Before>) : SemanticInterface<'After> =
        { InterfaceId = interface'.InterfaceId
          SelfTypeId = interface'.SelfTypeId
          SelfKind = interface'.SelfKind
          Name = interface'.Name
          Exported = interface'.Exported
          DefaultNoop = interface'.DefaultNoop
          Parameters = interface'.Parameters
          Constraints = interface'.Constraints
          AssociatedTypes = interface'.AssociatedTypes
          AssociatedConstructors = interface'.AssociatedConstructors
          AssociatedConsts = constants
          AssociatedRelations = interface'.AssociatedRelations
          Methods = interface'.Methods }

    let create (importedInterfaces: SemanticInterface list) (uniqueInterfaceHeaders: InterfaceHeader list) =
        let drafts =
            importedInterfaces
            |> Seq.map (fun interface' ->
                interface'
                |> withInterfaceConstants (
                    interface'.AssociatedConsts
                    |> List.map (fun (name, typeId, value) -> name, typeId, value |> Option.map NormalizedDefault)
                ))
            |> ResizeArray<SemanticInterface<AssociatedConstantDefault>>

        { Headers =
            uniqueInterfaceHeaders
            |> List.map (fun header -> header.InterfaceId, header)
            |> Map.ofList
          Drafts = drafts
          ById = drafts |> Seq.map (fun draft -> draft.InterfaceId, draft) |> Map.ofSeq
          Results = Dictionary<InterfaceId, Result<SemanticInterface<AssociatedConstantDefault>, Diagnostic list>>()
          Active = HashSet<InterfaceId>() }

    let beginCompletion state tree (header: InterfaceHeader) =
        match state.Results.TryGetValue header.InterfaceId with
        | true, result -> Some result
        | _ when state.Active.Contains header.InterfaceId ->
            Some(Error [ diagnostic "SEM325" tree header.Syntax.Range "cyclic interface member completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error
                    [ diagnostic
                          "SEM324"
                          tree
                          header.Syntax.Range
                          "interface member completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add header.InterfaceId |> ignore
            None

    let finishCompletion state normalization (header: InterfaceHeader) result =
        match result with
        | Ok draft ->
            state.Drafts.Add draft
            TypeNormalization.registerInterface normalization draft
            state.ById <- Map.add header.InterfaceId draft state.ById
        | Error _ -> ()

        state.Results.Add(header.InterfaceId, result)
        result

    let leaveCompletion state interfaceId =
        state.Active.Remove interfaceId |> ignore

    let definitions state = state.ById
    let headers state = state.Headers

    let drafts state =
        state.Drafts :> seq<SemanticInterface<AssociatedConstantDefault>>

    // Reject invalid interface boundaries and arity before any argument demand.
    let prepareReference tree allocatorType (interfacesByName: Map<string, InterfaceReference>) (syntax: TypeSyntax) =
        match syntax.Boundary, syntax.Name with
        | TupleSyntax _, _ -> Error(diagnostic "SEM181" tree syntax.Range "a tuple type is not an interface")
        | OpaqueInterfaceSyntax, _
        | ErasedInterfaceSyntax, _ ->
            Error(
                diagnostic
                    "SEM181"
                    tree
                    syntax.Range
                    "interface constraints use a named interface without an opaque or erased boundary"
            )
        | ForeignFunctionSyntax _, _ ->
            Error(diagnostic "SEM181" tree syntax.Range "a foreign function pointer is not an interface")
        | CallableSyntax _, _ -> Error(diagnostic "SEM181" tree syntax.Range "a callable type is not an interface")
        | NamedTypeSyntax, None -> Error(diagnostic "SEM086" tree syntax.Range "interface name is missing")
        | NamedTypeSyntax, Some name when
            BuiltinProtocolIdentity.is BuiltinProtocolIdentity.Allocator name.Text
            && syntax.Arguments.IsEmpty
            ->
            Ok(
                { InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                  SelfTypeId = allocatorType
                  SelfKind = ConcreteTypeKind
                  Name = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Allocator
                  Parameters = []
                  Origin = name.Range }
            )
        | NamedTypeSyntax, Some name ->
            match Map.tryFind name.Text interfacesByName with
            | None -> Error(diagnostic "SEM086" tree name.Range $"unknown interface '{name.Text}'")
            | Some header when header.Parameters.Length <> syntax.Arguments.Length ->
                Error(
                    diagnostic
                        "SEM087"
                        tree
                        name.Range
                        $"interface '{name.Text}' expects {header.Parameters.Length} arguments, found {syntax.Arguments.Length}"
                )
            | Some header -> Ok header

    let finishReference tree allocatorType (syntax: TypeSyntax) header arguments =
        if List.contains allocatorType arguments then
            Error(diagnostic "SEM148" tree syntax.Range "Allocator cannot be used as a generic interface argument")
        else
            Ok(header, arguments)
