// What this file is:
// FunctionSignatures owns signature preparation and signature/extern results.
// What it does:
// Admits capability witnesses, checks declaration forms, combines diagnostics,
// caches successful and failed declarations and guards active demand chains.
// Why and how:
// Signatures and externs retain separate tables and independent depth bounds.
// The declaration driver binds their dependencies after begin admits a demand,
// then publishes its result and releases active membership in finally. Refused
// cycle/depth demands are returned without creating an independent cache entry.
// Per-declaration drafts preserve witness and diagnostic order while the driver
// resolves dependencies. Function and body IDs remain the declaration's IDs.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal FunctionSignatures =
    open BindingModel

    type State =
        private
            { Results: Dictionary<FunctionId, Result<FunctionHeader, Diagnostic list>>
              Active: HashSet<FunctionId> }

    type ExternState =
        private
            { Results: Dictionary<FunctionId, Result<ImportedFunction, Diagnostic list>>
              Active: HashSet<FunctionId> }

    let create () : State =
        { Results = Dictionary<FunctionId, Result<FunctionHeader, Diagnostic list>>()
          Active = HashSet<FunctionId>() }

    let createExtern () : ExternState =
        { Results = Dictionary<FunctionId, Result<ImportedFunction, Diagnostic list>>()
          Active = HashSet<FunctionId>() }

    let sourceGenericParameters (header: FunctionHeader) =
        header.GenericParameters
        |> List.indexed
        |> List.filter (fun (_, parameter) ->
            not (parameter.Name.StartsWith(capabilityWitnessPrefix, StringComparison.Ordinal)))

    let beginSignature (state: State) tree (declaration: FunctionDeclaration) =
        match state.Results.TryGetValue declaration.FunctionId with
        | true, result -> Some result
        | _ when state.Active.Contains declaration.FunctionId ->
            Some(Error [ diagnostic "SEM325" tree declaration.Syntax.Range "cyclic function signature completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error
                    [ diagnostic
                          "SEM324"
                          tree
                          declaration.Syntax.Range
                          "function signature completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add declaration.FunctionId |> ignore
            None

    let finishSignature (state: State) functionId result =
        state.Results.Add(functionId, result)
        result

    let leaveSignature (state: State) functionId =
        state.Active.Remove functionId |> ignore

    let beginExtern (state: ExternState) tree (header: FunctionHeader) =
        match state.Results.TryGetValue header.FunctionId with
        | true, result -> Some result
        | _ when state.Active.Contains header.FunctionId ->
            Some(Error [ diagnostic "SEM325" tree header.Syntax.Range "cyclic extern declaration completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error
                    [ diagnostic
                          "SEM324"
                          tree
                          header.Syntax.Range
                          "extern declaration completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add header.FunctionId |> ignore
            None

    let finishExtern (state: ExternState) functionId result =
        state.Results.Add(functionId, result)
        result

    let leaveExtern (state: ExternState) functionId =
        state.Active.Remove functionId |> ignore

    // Declaration-local diagnostics and capability witnesses stay with the signature.
    // The driver resolves each witness before the next is allocated and resolves
    // owner applications before requesting the immutable explicit substitution.
    type DeclarationDraft =
        private
            { Tree: SyntaxTree
              Declaration: FunctionDeclaration
              Problems: ResizeArray<Diagnostic>
              Witnesses: ResizeArray<int * SemanticGenericParameter * SemanticConstraint> }

    let prepareDeclaration tree declaration =
        { Tree = tree
          Declaration = declaration
          Problems = ResizeArray<Diagnostic>(declaration.Problems)
          Witnesses = ResizeArray() }

    let addProblem draft problem = draft.Problems.Add problem

    let explicitSubstitution draft ownerTypeId =
        let owner = draft.Declaration.Owner
        let explicitParameters = draft.Declaration.ExplicitParameters

        let explicitSubstitution =
            explicitParameters
            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
            |> Map.ofList

        let explicitSubstitution =
            owner
            |> Option.bind (fun _ -> ownerTypeId)
            |> Option.map (fun ownerType -> Map.add "Self" ownerType explicitSubstitution)
            |> Option.defaultValue explicitSubstitution

        explicitSubstitution

    let admitCapabilityWitness draft catalog index resolved context =
        match resolved with
        | Error problem ->
            draft.Problems.Add problem
            context
        | Ok(interface': InterfaceReference, arguments) ->
            let typeId, next = SemanticContext.addType context

            let witness =
                { TypeId = typeId
                  Name = $"{capabilityWitnessPrefix}{index}"
                  Kind = ConcreteTypeKind }

            SemanticTypeCatalog.registerParameter catalog witness

            draft.Witnesses.Add(
                index,
                witness,
                { Subject = typeId
                  InterfaceId = interface'.InterfaceId
                  Arguments = arguments }
            )

            next

    let parameters draft =
        draft.Declaration.ExplicitParameters
        @ (draft.Witnesses |> Seq.map (fun (_, witness, _) -> witness) |> Seq.toList)

    let capabilityTypes draft =
        draft.Witnesses
        |> Seq.map (fun (index, witness, _) ->
            draft.Declaration.Syntax.Parameters[index].Type.Range.Start, witness.TypeId)
        |> Map.ofSeq

    let withCapabilityConstraints draft constraints =
        constraints
        @ (draft.Witnesses
           |> Seq.map (fun (_, _, constraint') -> constraint')
           |> Seq.toList)

    let validateDeclaration draft rawFfiAuthorized trusted =
        let tree, syntax, problems = draft.Tree, draft.Declaration.Syntax, draft.Problems

        let isExtern =
            syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "extern")


        let declarationOnlyPrimitive =
            (syntax.Attributes
             |> List.exists (fun attribute ->
                 attribute.Text = "trusted"
                 || attribute.Text.StartsWith("trusted(", StringComparison.Ordinal)))
            && (match trusted with
                | Some TrustedRetainedCallbackStart
                | Some TrustedRetainedCallbackFinish
                | Some TrustedStructuredCallbackScope
                | Some TrustedStructuredChildStart
                | Some TrustedProcessArgumentCount
                | Some TrustedProcessArgument -> true
                | _ -> false)

        if syntax.DeclarationOnly && not isExtern && not declarationOnlyPrimitive then
            problems.Add(diagnostic "SEM093" tree syntax.Range "only interface functions may omit a body")

        if isExtern && not syntax.DeclarationOnly then
            problems.Add(diagnostic "SEM234" tree syntax.Range "extern function must omit its body")

        if
            isExtern
            && not (syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "unsafe"))
        then
            problems.Add(diagnostic "SEM235" tree syntax.Range "extern function must be unsafe")

        if isExtern && not rawFfiAuthorized then
            problems.Add(
                diagnostic "SEM236" tree syntax.Range "RawFfi authority is required for the exact extern module"
            )

        syntax.FailureType
        |> Option.filter (fun type' -> type'.Boundary = ErasedInterfaceSyntax)
        |> Option.iter (fun type' ->
            problems.Add(diagnostic "SEM180" tree type'.Range "erased interface cannot be a typed failure payload"))

    // Local errors precede diagnostics captured from dependent declarations.
    let finishDeclaration draft completedHeader dependencyProblems =
        draft.Problems.AddRange dependencyProblems

        match completedHeader with
        | Some header when draft.Problems.Count = 0 -> Ok header
        | _ when draft.Problems.Count > 0 -> Error(draft.Problems |> Seq.toList)
        | _ -> invalidOp "signature binding omitted its result and diagnostics"
