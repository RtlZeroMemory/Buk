// What this file is:
// DeclarationContracts owns source declaration contract admission.
// What it does:
// Checks attributes, generative and trusted shapes, execution, cleanup and C
// boundary contracts; owns cleanup indexes and opaque/erased drafts.
// Why and how:
// Declaration drivers supply source headers and authenticated identity/type facts
// at their existing validation boundaries. This owner preserves source-specific restrictions
// while CompilerPrimitiveContract remains the sole structural contract authority.
// Opaque selections use immutable facts in one module-local store; erased contracts
// validate before interning. C boundary diagnostics return between ABI dependency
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
            { Opaque: LayerMap<TypeId, OpaqueInterfaceDraft>
              Erased: LayerMap<TypeId, ErasedInterfaceDraft>
              ErasedByContract: LayerMap<InterfaceId * TypeId list, ErasedInterfaceDraft> }

    let createBoundaries scope =
        { Opaque = LayerMap(scope, Dictionary())
          Erased = LayerMap(scope, Dictionary())
          ErasedByContract = LayerMap(scope, Dictionary()) }

    /// The worker-private boundary state (T5.2): forked stores (drafts are immutable
    /// records shared as values).
    let forkBoundaries (scope: LayerScope) (state: BoundaryState) : BoundaryState =
        { Opaque = scope.Forked state.Opaque
          Erased = scope.Forked state.Erased
          ErasedByContract = scope.Forked state.ErasedByContract }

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
                    && (RelationDescriptor.relations method'.Relations
                        |> List.forall (function
                            | ExclusiveBorrow({ Root = ResultRoot }, _) -> false
                            | _ -> true))
                    && not (containsSelf Set.empty method'.ResultType)
                    && (method'.ParameterTypes.Tail |> List.forall (containsSelf Set.empty >> not))))

        if not supported then
            Error(
                diagnostic
                    "SEM193"
                    tree
                    range
                    "erased interface requires scoped pure/noalloc/no_panic/no_trap Look dispatch without associated contracts or exclusive-result facts"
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
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          Representation = None
          MoveOnlyRoot = false
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          Kind = ErasedInterfaceType draft.Interface.InterfaceId
          Fields = []
          Cases = []
          FiniteScalar = None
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

    // Attribute groups retain source order. Unsupported names take precedence
    // over duplicate reporting, whose origin is the second attribute occurrence.
    let private attributeProblems tree (allowed: Set<string>) (attributes: Token list) =
        let errors = ResizeArray<Diagnostic>()

        attributes
        |> List.groupBy (fun attribute ->
            let opening = attribute.Text.IndexOf('(')

            if opening < 0 then
                attribute.Text
            else
                attribute.Text.Substring(0, opening))
        |> List.iter (fun (name, values) ->
            if not (Set.contains name allowed) then
                errors.Add(diagnostic "SEM156" tree values.Head.Range $"unsupported attribute '@{name}'")
            elif values.Length > 1 then
                errors.Add(diagnostic "SEM157" tree values[1].Range $"duplicate attribute '@{name}'"))

        errors |> Seq.toList

    let typeAttributeProblems tree (header: TypeHeader) =
        attributeProblems
            tree
            (Set.ofList
                [ "must_drop"
                  "move_only"
                  "no_send"
                  "no_suspend"
                  "repr"
                  "unsafe"
                  "derive" ])
            header.Syntax.Attributes

    let functionAttributeProblems tree (header: FunctionHeader) =
        attributeProblems
            tree
            (Set.ofList
                [ "cleanup"
                  "extern"
                  "trusted"
                  "unsafe"
                  "callconv"
                  "extern_name"
                  "export"
                  "generative" ])
            header.Syntax.Attributes

    let executionProblems tree (header: FunctionHeader) =
        if
            not header.Syntax.DeclarationOnly
            && header.Syntax.Execution = Some SuspendingExecutionSyntax
        then
            [ diagnostic
                  "SEM308"
                  tree
                  header.Syntax.Range
                  "body-bearing functions infer exact suspending execution; remove 'suspends always'" ]
        else
            []

    // Authenticated roles are input facts. Validate their existing declaration
    // shapes here; the driver records resolved-graph authority evidence only
    // after this classification succeeds. No package-name authorization is added.
    let trustedContract
        tree
        (builtins: BuiltinTypes)
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (header: FunctionHeader)
        =
        let trustedAttribute =
            header.Syntax.Attributes
            |> List.exists (fun attribute ->
                attribute.Text = "trusted"
                || attribute.Text.StartsWith("trusted(", StringComparison.Ordinal))

        if not trustedAttribute then
            Ok None
        else
            let common bodyRequired =
                header.ConformanceId.IsNone
                && header.Syntax.DeclarationOnly <> bodyRequired
                && not header.CExported

            // CE7: the work or body a trusted concurrency surface takes may own resources, so
            // its canonical header declares it `must_drop func take` (an unmarked closure
            // widens into it). Runtime `Scope.Spawn` types its work by an unbounded W, so a
            // resource-owning runtime child stays SEM095 at the call until ASYNC-SCOPES-001
            // types that work as a callable (coordinator-approved amendment K44).
            let mustDropWork index =
                header.ParameterTypes
                |> List.tryItem index
                |> Option.bind (fun typeId -> Map.tryFind typeId definitionsById)
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> contract.Invocation = Take && contract.MustDrop
                    | _ -> false)

            let concurrencyShape primitive =
                header.CompilerPrimitive.IsNone
                && (match primitive with
                    | RuntimeHostEntry ->
                        common true
                        && header.OwnerTypeId.IsSome
                        && not header.HasReceiver
                        && not header.IsCleanup
                        && header.GenerativeParameter.IsSome
                        && mustDropWork 1
                    | RuntimeScopeSpawn ->
                        common true
                        && header.OwnerTypeId.IsSome
                        && header.HasReceiver
                        && not header.IsCleanup
                        && List.tryHead header.ParameterModes = Some Change
                    | MutexAcquire
                    | MutexScopedAcquire
                    | RwLockReadAcquire
                    | RwLockWriteAcquire
                    | RwLockScopedReadAcquire
                    | RwLockScopedWriteAcquire ->
                        common true
                        && header.OwnerTypeId.IsSome
                        && header.HasReceiver
                        && not header.IsCleanup
                        && List.tryHead header.ParameterModes = Some Change
                    | LockGuardRelease ->
                        common true
                        && header.OwnerTypeId.IsSome
                        && header.HasReceiver
                        && header.IsCleanup
                        && header.ParameterModes = [ Take ]
                    | RetainedCallbackFinish ->
                        common false
                        && header.OwnerTypeId.IsSome
                        && header.HasReceiver
                        && header.ParameterModes = [ Take ]
                        && (if header.IsCleanup then
                                header.ResultType = builtins.Unit && header.FailureType.IsNone
                            else
                                true)
                    | RetainedCallbackStart ->
                        common false
                        && header.OwnerTypeId.IsNone
                        && not header.HasReceiver
                        && not header.IsCleanup
                        && mustDropWork 0
                    | StructuredCallbackScope ->
                        common false
                        && header.OwnerTypeId.IsNone
                        && not header.HasReceiver
                        && not header.IsCleanup
                        && header.ParameterModes = [ Look; Take; Look; Look ]
                        && mustDropWork 1
                    | StructuredChildStart ->
                        common false
                        && header.OwnerTypeId.IsSome
                        && header.HasReceiver
                        && not header.IsCleanup
                        && header.ParameterModes = [ Change; Take ]
                        && mustDropWork 1)

            let runtimeLinkShape role =
                header.CompilerPrimitive.IsNone
                && header.ConcurrencyPrimitive.IsNone
                && common true
                && header.OwnerTypeId.IsNone
                && not header.HasReceiver
                && not header.IsCleanup
                && header.GenericParameters.IsEmpty
                && header.FailureType.IsNone
                && (match role with
                    | ForeignThreadStartSupport ->
                        header.ParameterRoles = [ Ordinary; Ordinary ]
                        && header.ParameterModes = [ Look; Look ]
                    | ForeignThreadJoinSupport ->
                        header.ParameterRoles = [ Ordinary ]
                        && header.ParameterModes = [ Take ]
                        && header.ResultType = builtins.Bool)

            let trustedContract =
                match header.CompilerPrimitive, header.ConcurrencyPrimitive, header.RuntimeLinkRole with
                | Some((ProcessArgumentCount | ProcessArgument) as primitive), None, None when
                    common false
                    && header.Syntax.Execution.IsNone
                    && (primitive <> ProcessArgument || not header.NoTrap)
                    && CompilerPrimitiveContract.validProcessArguments
                        primitive
                        builtins.USize
                        (fun typeId ->
                            Map.tryFind typeId definitionsById
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | SpanType element -> element = builtins.U8 || element = builtins.U16
                                | _ -> false))
                        { GenericArity = header.GenericParameters.Length
                          OwnerType = header.OwnerTypeId
                          IsCleanup = header.IsCleanup
                          HasReceiver = header.HasReceiver
                          UnsafeCallerObligation =
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "unsafe")
                          CExported = header.CExported
                          ParameterRoles = header.ParameterRoles
                          ParameterModes = header.ParameterModes
                          ParameterTypes = header.ParameterTypes
                          ResultType = header.ResultType
                          FailureType = header.FailureType
                          Pure = header.Pure
                          NoAlloc = header.NoAlloc
                          NonBlocking = header.NonBlocking
                          Effects = header.DeclaredEffects.Domains
                          Blocking = header.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown
                          ActualExecution = Direct
                          PublishedExecution = Direct
                          HasBody = true }
                    ->
                    Some "authenticated startup argument primitive"
                | Some SuspendExecution, None, None when
                    common true
                    && header.OwnerTypeId.IsNone
                    && header.GenericParameters.IsEmpty
                    && header.Syntax.Execution.IsNone
                    ->
                    Some "authenticated compiler suspension primitive"
                | None, Some primitive, None when concurrencyShape primitive ->
                    Some "authenticated concurrency primitive"
                | None, None, Some role when runtimeLinkShape role -> Some "authenticated runtime link role"
                | _ -> None

            match trustedContract with
            | None ->
                Error(
                    diagnostic
                        "SEM306"
                        tree
                        header.Syntax.Range
                        "trusted declaration requires exact resolved-graph authority and primitive shape"
                )
            | Some reason -> Ok(Some reason)

    // Export checks mirror the existing extern demand boundaries: header facts
    // precede each ABI demand, and each returned ABI result is diagnosed before
    // the driver requests the next parameter or result representation.
    let exportHeaderProblems tree (header: FunctionHeader) =
        let errors = ResizeArray<Diagnostic>()
        let effects = SignatureBinding.bindEffectNames header.Syntax.Effects

        if
            not header.Exported
            || header.OwnerTypeId.IsSome
            || header.Syntax.DeclarationOnly
        then
            errors.Add(
                diagnostic "SEM250" tree header.Syntax.Range "@export(.C) requires a public body-bearing free function"
            )

        if header.GenericParameters.IsEmpty |> not || header.FailureType.IsSome then
            errors.Add(
                diagnostic "SEM251" tree header.Syntax.Range "@export(.C) cannot expose generics or typed failure"
            )

        if not (effects.Contains "no_panic" && effects.Contains "no_trap") then
            errors.Add(
                diagnostic
                    "SEM252"
                    tree
                    header.Syntax.Range
                    "@export(.C) requires explicit no_panic and no_trap containment"
            )

        errors |> Seq.toList

    let exportParameterProblem tree (header: FunctionHeader) index result =
        match result with
        | Ok(CScalarValue CVoid) ->
            Some(diagnostic "SEM253" tree header.Syntax.Range $"C export parameter {index + 1} cannot be void")
        | Ok _ -> None
        | Error path ->
            Some(diagnostic "SEM254" tree header.Syntax.Range $"C export parameter {index + 1} is not CAbiSafe: {path}")

    let exportResultProblem tree (header: FunctionHeader) result =
        match result with
        | Ok _ -> None
        | Error path -> Some(diagnostic "SEM255" tree header.Syntax.Range $"C export result is not CAbiSafe: {path}")

    // Carrier validation uses the existing graph snapshot and budget, but scans
    // the current callable/tuple collections for escaping carriers at each check.
    // Preserve query order: successful cached queries and failed budget charges
    // remain shared with later disposition checks through the same facts value.
    let private validGenerativeShape
        facts
        (definitionsById: Map<TypeId, SemanticTypeDefinition>)
        (callableTypes: seq<SemanticTypeDefinition>)
        (tupleTypes: seq<SemanticTypeDefinition>)
        (header: FunctionHeader)
        marker
        =
        let containsSemanticType = TypeDefinitions.containsGenerativeType facts

        let escapingCallableContainsMarker =
            [ yield! definitionsById |> Map.values |> Seq.toList
              yield! callableTypes |> Seq.toList
              yield! tupleTypes |> Seq.toList ]
            |> List.distinctBy _.TypeId
            |> List.exists (fun definition ->
                match definition.Kind with
                | CallableType contract when contract.Escaping -> containsSemanticType marker definition.TypeId
                | CFunctionPointerType _ -> containsSemanticType marker definition.TypeId
                | _ -> false)

        let carriers =
            List.zip3 header.ParameterRoles header.ParameterModes header.ParameterTypes
            |> List.filter (fun (role, _, typeId) -> role = Ordinary && containsSemanticType marker typeId)

        let validSupport =
            List.zip3 header.ParameterRoles header.ParameterModes header.ParameterTypes
            |> List.forall (fun (role, mode, typeId) ->
                not (containsSemanticType marker typeId)
                || role = Ordinary
                || (role = UsingCapability && mode = Look))

        let supportSubjects =
            List.zip3 header.ParameterRoles header.ParameterModes header.ParameterTypes
            |> List.choose (fun (role, mode, typeId) ->
                if role = UsingCapability && mode = Look then
                    Some typeId
                else
                    None)
            |> Set.ofList

        let validCarrier (role, mode, typeId) =
            match TypeDefinitions.tryGenerativeDefinition facts typeId with
            | Some { Kind = CallableType contract } ->
                role = Ordinary
                && mode = Take
                && contract.Scoped
                && not contract.Escaping
                && contract.Invocation = Take
                && (contract.ParameterTypes |> List.exists (containsSemanticType marker))
                && not (containsSemanticType marker contract.ResultType)
                && (contract.FailureType |> Option.forall (containsSemanticType marker >> not))
            | _ -> false

        carriers.Length = 1
        && (carriers |> List.forall validCarrier)
        && validSupport
        && not escapingCallableContainsMarker
        && (header.OwnerTypeId |> Option.forall (containsSemanticType marker >> not))
        && not (containsSemanticType marker header.ResultType)
        && (header.FailureType |> Option.forall (containsSemanticType marker >> not))
        && (header.Constraints
            |> List.forall (fun constraint' ->
                (not (containsSemanticType marker constraint'.Subject)
                 && (constraint'.Arguments |> List.forall (containsSemanticType marker >> not)))
                || supportSubjects.Contains constraint'.Subject))

    let generativeProblems tree facts definitionsById callableTypes tupleTypes (header: FunctionHeader) =
        let errors = ResizeArray<Diagnostic>()

        let generativeAttributes =
            header.Syntax.Attributes
            |> List.filter (fun attribute ->
                attribute.Text = "generative"
                || attribute.Text.StartsWith("generative(", StringComparison.Ordinal))

        match generativeAttributes, header.GenerativeParameter with
        | [], None -> ()
        | [ _ ], Some parameter ->
            match
                header.GenericParameters
                |> List.tryFind (fun candidate -> candidate.TypeId = parameter)
            with
            | Some { Kind = ConcreteTypeKind } ->
                if header.ConcurrencyPrimitive <> Some RuntimeHostEntry then
                    errors.Add(
                        diagnostic
                            "SEM309"
                            tree
                            header.Syntax.Range
                            "@generative is reserved for an authenticated generative primitive"
                    )
                elif not (validGenerativeShape facts definitionsById callableTypes tupleTypes header parameter) then
                    errors.Add(
                        diagnostic
                            "SEM309"
                            tree
                            header.Syntax.Range
                            "@generative requires one nonescaping one-shot callback carrier and forbids domain escape"
                    )
            | _ ->
                errors.Add(
                    diagnostic
                        "SEM309"
                        tree
                        header.Syntax.Range
                        "@generative requires one concrete generic type parameter"
                )
        | _ ->
            errors.Add(
                diagnostic "SEM309" tree header.Syntax.Range "@generative requires one named generic type parameter"
            )

        errors |> Seq.toList

    // One module owns the completed cleanup index. Publication replaces matching
    // entries in map order; lookup never completes or specializes a declaration.
    type CleanupIndex = private CleanupIndex of Dictionary<TypeId, FunctionHeader>

    let createCleanupIndex () = CleanupIndex(Dictionary())

    /// The worker-private cleanup index (T5.2): a copy of the completed table, so a
    /// private publication cannot write the canonical index.
    let forkCleanupIndex (CleanupIndex values) =
        CleanupIndex(Dictionary<TypeId, FunctionHeader>(values))

    let tryCleanup (CleanupIndex values) typeId = values.TryGetValue typeId

    let publishCleanups (CleanupIndex values) (completed: Map<TypeId, FunctionHeader>) =
        for KeyValue(owner, cleanup) in completed do
            values[owner] <- cleanup

    // These immutable indexes preserve declared/imported precedence while the
    // driver retains each ordered function-application demand between selections.
    let declaredCleanups unitType (cleanupGroups: (TypeId option * seq<FunctionHeader>) list) =
        cleanupGroups
        |> List.choose (fun (owner, values) ->
            match owner, values |> Seq.toList with
            | Some owner, [ cleanup ] when validCleanupContract unitType cleanup -> Some(owner, cleanup)
            | _ -> None)
        |> Map.ofList

    let declaredCleanupTemplates
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (declaredCleanupByType: Map<TypeId, FunctionHeader>)
        =
        declaredCleanupByType
        |> Map.toSeq
        |> Seq.choose (fun (owner, cleanup) ->
            match applicationsById.TryGetValue owner with
            | true, { Template = DeclaredTemplate template } -> Some(template, cleanup)
            | _ -> None)
        |> Map.ofSeq

    let importedCleanupGroups (importedHeaders: FunctionHeader list) importedTemplateHeaders =
        let errors = ResizeArray<Diagnostic>()

        let importedCleanupGroups =
            (importedHeaders @ importedTemplateHeaders)
            |> List.filter _.IsCleanup
            |> List.groupBy _.OwnerTypeId

        for owner, values in importedCleanupGroups do
            if owner.IsNone || values.Length <> 1 then
                errors.Add(packageDiagnostic "SEM160" "imported type has an invalid or duplicate @cleanup method")

        importedCleanupGroups, (errors |> Seq.toList)

    let mergeImportedCleanups (importedCleanupGroups: (TypeId option * FunctionHeader list) list) cleanupByType =
        importedCleanupGroups
        |> List.choose (function
            | Some owner, [ cleanup ] -> Some(owner, cleanup)
            | _ -> None)
        |> List.fold (fun state (owner, cleanup) -> Map.add owner cleanup state) cleanupByType

    let importedCleanupTemplates
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (importedCleanupGroups: (TypeId option * FunctionHeader list) list)
        =
        importedCleanupGroups
        |> List.choose (function
            | Some owner, [ cleanup ] ->
                match applicationsById.TryGetValue owner with
                | true, { Template = DeclaredTemplate template } -> Some(template, cleanup)
                | _ -> Some(owner, cleanup)
            | _ -> None)
        |> Map.ofList

    let tryDeclaredCleanupApplication
        (declared: Map<TypeId, FunctionHeader>)
        (templates: Map<TypeId, FunctionHeader>)
        (application: TypeApplicationDraft)
        =
        if declared.ContainsKey application.TypeId then
            None
        else
            match application.Template with
            | BuiltinTemplate _ -> None
            | ParameterTemplate _
            | AssociatedTemplate _ -> None
            | DeclaredTemplate template -> Map.tryFind template templates

    let tryImportedCleanupApplication (templates: Map<TypeId, FunctionHeader>) (application: TypeApplicationDraft) =
        match application.Template with
        | DeclaredTemplate template -> Map.tryFind template templates
        | _ -> None

    // Builtin or exact contextual allocator evidence wins before cycle rejection.
    // Only an unresolved result permits a definition demand; the caller preserves
    // its own definition lookup, diagnostics and opaque-representation recursion.
    let tryContextualAllocatorResult (builtins: BuiltinTypes) (constraints: SemanticConstraint list) visiting typeId =
        if
            typeId = builtins.Allocator
            || (constraints
                |> List.exists (fun constraint' ->
                    constraint'.Subject = typeId
                    && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                    && constraint'.Arguments.IsEmpty))
        then
            Some true
        elif Set.contains typeId visiting then
            Some false
        else
            None

    let tryAllocatorResult builtins visiting typeId =
        tryContextualAllocatorResult builtins [] visiting typeId

    let allocatorRepresentation (definition: SemanticTypeDefinition) =
        match definition.Kind with
        | OpaqueType representation -> Some representation
        | _ -> None

    // A scoped callable ends the live walk. Otherwise return fields then case
    // fields in source order; the driver pushes them onto its existing LIFO stack.
    let scopedCallableShape (definition: SemanticTypeDefinition option) =
        match definition with
        | Some { Kind = CallableType contract } when contract.Scoped -> true, []
        | Some definition -> false, (definition.Fields @ (definition.Cases |> List.collect _.Fields))
        | None -> false, []
