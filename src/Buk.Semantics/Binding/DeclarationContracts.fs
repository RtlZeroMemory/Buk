// What this file is:
// DeclarationContracts owns source declaration contract admission.
// What it does:
// Checks suspension, cleanup and extern contracts and owns opaque/erased drafts.
// Why and how:
// The signature owner supplies authenticated identity and completed type/effect
// facts after relation binding. This owner preserves source-specific restrictions
// while CompilerPrimitiveContract remains the sole structural contract authority.
// Opaque selections use immutable facts in one module-local store; erased contracts
// validate before interning. Extern diagnostics return between ABI dependency
// demands so the driver retains their order relative to dependency diagnostics.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal DeclarationContracts =
    open BindingModel

    let validCleanupContract unitType (cleanup: FunctionHeader) =
        cleanup.ConformanceId.IsNone
        && cleanup.Syntax.GenericParameters.IsEmpty
        && cleanup.Syntax.Receiver = Some Take
        && cleanup.Syntax.Parameters.IsEmpty
        && cleanup.ResultType = unitType
        && cleanup.FailureType.IsNone
        && (not cleanup.Syntax.DeclarationOnly
            || cleanup.ConcurrencyPrimitive = Some RetainedCallbackFinish)

    type CleanupGroup =
        private
            { Tree: SyntaxTree
              Problems: ResizeArray<Diagnostic> }

    // Duplicate admission precedes owner demands. Each member then contributes
    // owner and shape diagnostics; dependency diagnostics are appended last.
    let prepareCleanupGroup tree (values: FunctionHeader list) =
        let problems = ResizeArray<Diagnostic>()

        if values.Length > 1 then
            problems.Add(diagnostic "SEM160" tree values[1].Syntax.Range "type has more than one @cleanup method")

        { Tree = tree; Problems = problems }

    let finishCleanupMember draft unitType (cleanup: FunctionHeader) ownerAdmitted =
        match ownerAdmitted with
        | None ->
            draft.Problems.Add(
                diagnostic "SEM161" draft.Tree cleanup.Syntax.Range "@cleanup requires an inherent method"
            )
        | Some false ->
            draft.Problems.Add(diagnostic "SEM162" draft.Tree cleanup.Syntax.Range "@cleanup owner must be MustDrop")
        | Some true -> ()

        if not (validCleanupContract unitType cleanup) then
            draft.Problems.Add(
                diagnostic
                    "SEM163"
                    draft.Tree
                    cleanup.Syntax.Range
                    "@cleanup requires one inherent 'take self' receiver, Unit result, and no failure"
            )

    let finishCleanupGroup draft (dependencyProblems: Diagnostic array) =
        draft.Problems.AddRange dependencyProblems

        if draft.Problems.Count = 0 then
            Ok()
        else
            Error(draft.Problems |> Seq.toList)

    let validatePrimitiveHeader tree i32Type (header: FunctionHeader) =
        let syntax = header.Syntax

        match header.CompilerPrimitive with
        | Some SuspendExecution when
            header.NoPanic
            || header.NoTrap
            || header.Pure
            || header.NoAlloc
            || header.NonBlocking
            || not header.DeclaredEffects.Domains.IsEmpty
            || header.DeclaredEffects.Blocking.IsSome
            || header.ConcurrencyPrimitive.IsSome
            || header.RuntimeLinkRole.IsSome
            || not (
                CompilerPrimitiveContract.validSuspendExecution
                    i32Type
                    { GenericArity = header.GenericParameters.Length
                      OwnerType = header.OwnerTypeId
                      IsCleanup = header.IsCleanup
                      HasReceiver = header.HasReceiver
                      UnsafeCallerObligation =
                        syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "unsafe")
                      CExported = header.CExported
                      ParameterRoles = header.ParameterRoles
                      ParameterModes = header.ParameterModes
                      ParameterTypes = header.ParameterTypes
                      ResultType = header.ResultType
                      FailureType = header.FailureType
                      Pure = true
                      NoAlloc = true
                      NonBlocking = true
                      Effects = Set.empty
                      Blocking = NonBlocking
                      ActualExecution = Suspending
                      PublishedExecution = Suspending
                      HasBody = not syntax.DeclarationOnly }
            )
            ->
            Error(
                diagnostic
                    "SEM306"
                    tree
                    syntax.Range
                    "suspension primitive declaration has an invalid structural contract"
            )
        | _ -> Ok header

    // One module owns pending opaque selections and interned erased contracts.
    // Published draft facts are immutable; selection/link updates stay here.
    type BoundaryState =
        private
            { Opaque: Dictionary<TypeId, OpaqueInterfaceDraft>
              Erased: Dictionary<TypeId, ErasedInterfaceDraft>
              ErasedByContract: Dictionary<InterfaceId * TypeId list, ErasedInterfaceDraft> }

    let createBoundaries () =
        { Opaque = Dictionary()
          Erased = Dictionary()
          ErasedByContract = Dictionary() }

    let tryOpaque state typeId = state.Opaque.TryGetValue typeId
    let opaque state typeId = state.Opaque[typeId]
    let hasOpaque state typeId = state.Opaque.ContainsKey typeId

    let opaqueDrafts state =
        state.Opaque.Values :> seq<OpaqueInterfaceDraft>

    let tryErased state typeId = state.Erased.TryGetValue typeId
    let erased state typeId = state.Erased[typeId]
    let hasErased state typeId = state.Erased.ContainsKey typeId

    let erasedDrafts state =
        state.Erased.Values :> seq<ErasedInterfaceDraft>

    let attachOpaqueFunction state resultType functionId =
        match state.Opaque.TryGetValue resultType with
        | true, draft ->
            state.Opaque[resultType] <-
                { draft with
                    FunctionId = Some functionId }
        | _ -> ()

    let selectOpaqueImplementer state opaqueType implementer =
        let draft = state.Opaque[opaqueType]

        state.Opaque[opaqueType] <-
            { draft with
                ImplementerTypeId = Some implementer }

    let admitOpaque
        state
        tree
        range
        (definition: SemanticInterface<AssociatedConstantDefault>)
        interface'
        arguments
        context
        =
        if
            not definition.AssociatedTypes.IsEmpty
            || not definition.AssociatedConsts.IsEmpty
        then
            Error(diagnostic "SEM188" tree range "opaque associated contracts require projected normalization"), context
        else
            let typeId, next = SemanticContext.addType context

            state.Opaque.Add(
                typeId,
                { TypeId = typeId
                  Interface = interface'
                  InterfaceArguments = arguments
                  FunctionId = None
                  ImplementerTypeId = None }
            )

            Ok typeId, next

    // Validate before cache lookup. Self traversal follows only source application
    // arguments, retaining the original visiting set and admitted erased subset.
    let admitErased
        state
        tree
        range
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (interface': SemanticInterface<AssociatedConstantDefault>)
        (interfaceHeader: InterfaceReference)
        arguments
        context
        =
        let rec containsSelf visiting typeId =
            if typeId = interface'.SelfTypeId then
                true
            elif Set.contains typeId visiting then
                false
            else
                match applications.TryGetValue typeId with
                | true, application -> application.Arguments |> List.exists (containsSelf (Set.add typeId visiting))
                | _ -> false

        let supported =
            interface'.Parameters.IsEmpty
            && interface'.Constraints.IsEmpty
            && interface'.AssociatedTypes.IsEmpty
            && interface'.AssociatedConsts.IsEmpty
            && interface'.Methods.Length = 1
            && (interface'.Methods
                |> List.forall (fun method' ->
                    method'.GenericParameters.IsEmpty
                    && method'.FailureType.IsNone
                    && method'.Pure
                    && method'.NoAlloc
                    && method'.NoPanic
                    && method'.NoTrap
                    && not method'.ParameterModes.IsEmpty
                    && method'.ParameterModes.Head = Look
                    && method'.ParameterTypes.Head = interface'.SelfTypeId
                    && not (containsSelf Set.empty method'.ResultType)
                    && (method'.ParameterTypes.Tail |> List.forall (containsSelf Set.empty >> not))))

        if not supported then
            Error(
                diagnostic
                    "SEM193"
                    tree
                    range
                    "erased interface requires scoped pure/noalloc/no_panic/no_trap Look dispatch without associated contracts"
            ),
            context
        else
            let key = interfaceHeader.InterfaceId, arguments

            match state.ErasedByContract.TryGetValue key with
            | true, draft -> Ok draft.TypeId, context
            | _ ->
                let typeId, next = SemanticContext.addType context

                let draft =
                    { TypeId = typeId
                      Interface = interfaceHeader
                      InterfaceArguments = arguments }

                state.Erased.Add(typeId, draft)
                state.ErasedByContract.Add(key, draft)
                Ok typeId, next

    let definitionForErased (draft: ErasedInterfaceDraft) =
        { TypeId = draft.TypeId
          Name = $"<erased:{draft.Interface.Name}>"
          Exported = false
          Representation = None
          MoveOnlyRoot = false
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          Kind = ErasedInterfaceType draft.Interface.InterfaceId
          Fields = []
          Cases = []
          Origin = draft.Interface.Origin }

    let attributeArgument prefix (attributes: Token list) =
        attributes
        |> List.tryPick (fun attribute ->
            let opening = prefix + "("

            if
                attribute.Text.StartsWith(opening, StringComparison.Ordinal)
                && attribute.Text.EndsWith(')')
            then
                Some(attribute.Text.Substring(opening.Length, attribute.Text.Length - opening.Length - 1))
            else
                None)



    // Extern diagnostics are produced at each demand boundary so recursive ABI
    // diagnostics retain their original interleaving in the driver's error buffer.
    let externHeaderProblems tree (moduleLink: string option) (header: FunctionHeader) =
        let errors = ResizeArray<Diagnostic>()

        if header.GenericParameters.IsEmpty |> not then
            errors.Add(diagnostic "SEM237" tree header.Syntax.Range "extern function cannot be generic")

        if not header.Exported then
            errors.Add(diagnostic "SEM256" tree header.Syntax.Range "extern function must be exported")

        if header.FailureType.IsSome || header.ExecutionCeiling <> Inferred then
            errors.Add(diagnostic "SEM238" tree header.Syntax.Range "extern function cannot fail or suspend across C")

        if moduleLink.IsNone then
            errors.Add(
                diagnostic "SEM239" tree header.Syntax.Range "extern module requires one @link(logical_dependency)"
            )

        errors |> Seq.toList

    let externParameterProblem tree (header: FunctionHeader) index result =
        match result with
        | Ok(CScalarValue CVoid) ->
            Some(diagnostic "SEM246" tree header.Syntax.Range $"extern parameter {index + 1} cannot have type C.Void")
        | Ok _ -> None
        | Error path ->
            Some(diagnostic "SEM247" tree header.Syntax.Range $"extern parameter {index + 1} is not CAbiSafe: {path}")

    let externResultProblem tree (header: FunctionHeader) result =
        match result with
        | Ok _ -> None
        | Error path -> Some(diagnostic "SEM248" tree header.Syntax.Range $"extern result is not CAbiSafe: {path}")

    let externConventionProblem tree (header: FunctionHeader) =
        match attributeArgument "callconv" header.Syntax.Attributes with
        | None
        | Some "C"
        | Some ".C"
        | Some "WinApi"
        | Some ".WinApi" -> None
        | Some convention ->
            Some(diagnostic "SEM249" tree header.Syntax.Range $"unsupported C calling convention '{convention}'")
