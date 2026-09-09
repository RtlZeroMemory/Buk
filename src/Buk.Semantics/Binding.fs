// What this file is:
// Binding is the source declaration and ordinary-body semantic entry point.
// What it does:
// Turns parsed modules and imported semantic facts into bound declarations, bodies
// and summaries, preserving lexical visibility and declaration-demand diagnostics.
// Why and how:
// Module completion and nested bodies share SemanticContext through explicit
// fork/merge boundaries. Structural shapes are interned by SemanticTypeCatalog;
// DeclarationCompletion resolves demand before the final summary snapshots here.
// Prepared initializer construction returns before execution so recursive constant
// demand does not retain the large body-construction frame at every depth.
namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Globalization
open System.Text
open Buk.Base
open Buk.SourceSyntax

type private LocalBinding =
    { Id: LocalId
      Type: TypeId
      Mutable: bool
      mutable Available: bool
      mutable Retirements: int
      mutable NoopEvidence: BoundExpression option
      mutable CallableEnvironmentObligation: bool }

// Per-body mutable facts share one capture across the recursive ordinary binder.
type private BodyBindingState =
    { mutable AmbientFailureType: TypeId option
      mutable BodyResultType: TypeId
      mutable InferredReturnTypes: ResizeArray<TypeId> option
      mutable BodyIsCleanup: bool
      mutable Context: SemanticContext
      mutable CaptureFailure: bool
      mutable ExpectedType: TypeId option
      mutable InferenceTypes: Set<TypeId>
      mutable ActiveGenerativeDomains: Set<TypeId>
      mutable DeferredLocals: Set<LocalId>
      mutable PatternOwners: Set<LocalId>
      mutable CapturedPatternOwners: Set<LocalId>
      mutable RepresentedPatternSubjects: Set<LocalId>
      mutable LoopOuterLocals: Set<LocalId> list
      mutable ArmedUses: Map<LocalId, CleanupId>
      mutable CapturedStates: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> option
      mutable OwnerScopeDepth: int
      mutable ActiveUnsafeReason: string option
      mutable BodyParameters: BoundParameter list
      mutable LookParameters: Set<LocalId>
      Locals: Dictionary<string, LocalBinding>
      LocalConstants: Dictionary<string, BoundExpression>
      InheritedConstants: Map<string, BoundExpression option>
      ConstantBudget: ConstantEvaluationBudget
      Errors: ResizeArray<Diagnostic>
      DeferredThunks: ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>
      NestedTargets: HashSet<FunctionId> }

// Real ordinary-body services travel together so dependency binding does not
// retain dozens of lifted service arguments at each recursive expression edge.
type private BodyBindingServices =
    { Tree: SyntaxTree
      SynchronizeContext: SemanticContext -> SemanticContext
      RecordCanonicalFix: CanonicalFixCandidate -> unit
      RecordClosureAuthority: ClosureAuthorityFact -> unit
      RecordUnsafeOperation: UnsafeOperation -> unit
      RecordPatternCall: FunctionId * Diagnostic -> unit
      UnsafeCategory: FunctionId -> UnsafeCategory option
      IsKnownType: string -> bool
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      FindTypeDefinition: TypeId -> Result<SemanticTypeDefinition option, Diagnostic list>
      IsLocalType: TypeId -> bool
      RequestCallableType: CallableContract -> TypeId
      RequestTupleType: TypeId list -> TypeId
      FindFunctionHeader: string -> Result<FunctionHeader option, Diagnostic>
      ConstantNames: Set<string>
      ResolveConstantOwner: TypeId -> string -> TypeId option
      ResolveConstant: TypeId option -> string -> TextRange -> Result<BoundExpression, Diagnostic>
      FindOwnedHeader: bool -> TypeId -> string -> Result<FunctionHeader option, Diagnostic>
      RetainedCallbackFinishHeaders: unit -> Result<FunctionHeader list, Diagnostic>
      ResolveOwnedFunction: bool -> TypeId -> Token -> Result<FunctionHeader option, Diagnostic>
      ResolveOwnedGenericApplication: TypeId -> Token -> TypeId list -> Result<FunctionHeader option, Diagnostic>
      ResolveCleanup: TypeId -> Result<FunctionHeader option, Diagnostic>
      ResolveType: Map<string, BoundExpression option> -> TypeSyntax option -> Result<TypeId, Diagnostic>
      ResolveTypeExpression: Map<string, BoundExpression option> -> ExpressionSyntax -> Result<TypeId, Diagnostic>
      ResolveFunctionExpression:
          Map<string, BoundExpression option> -> ExpressionSyntax -> Result<FunctionHeader, Diagnostic>
      ResolvePartialFunctionExpression:
          Map<string, BoundExpression option>
              -> ExpressionSyntax
              -> Result<FunctionHeader * TypeId option list, Diagnostic>
      ResolvePartialOwnedFunctionExpression:
          Map<string, BoundExpression option>
              -> TypeId
              -> Token
              -> BracketItemSyntax list
              -> Result<FunctionHeader * TypeId option list, Diagnostic>
      SpecializeFunction: FunctionHeader -> TypeId list -> Result<FunctionHeader, Diagnostic>
      SpecializePartialFunction: FunctionHeader -> (TypeId * TypeId) list -> FunctionHeader
      SubstituteInferredType: (TypeId * TypeId) list -> TypeId -> TypeId
      DischargeCandidates: TypeId -> TypeId -> DischargeCandidate list
      DirectlyConforms: TypeId -> InterfaceId -> TypeId list -> bool
      HasDefaultNoop: InterfaceId -> bool
      SetDefaultNoopEvidence: BoundExpression list option -> unit
      InferFunctionArguments:
          FunctionHeader
              -> TypeId option list
              -> TypeId option list
              -> (int * TypeId) list
              -> TypeId option
              -> Result<TypeId option list, Diagnostic>
      ContainsInferenceType: Set<TypeId> -> TypeId -> bool
      ContainsTypeIdentity: TypeId -> TypeId -> bool
      IsResultApplication: TypeId -> bool
      ResolveInterfaceMethod:
          Map<string, BoundExpression option>
              -> AuthenticatedProtocolIdentity option
              -> TypeId
              -> Token
              -> BracketItemSyntax list option
              -> Result<
                  InterfaceId *
                  TypeId list *
                  FunctionId *
                  bool *
                  string list *
                  ParameterRole list *
                  PassingMode list *
                  TypeId list *
                  TypeId *
                  TypeId option,
                  Diagnostic
               >
      ResolveFailureConversion: TypeId -> TypeId -> TextRange -> Result<BoundFailureConversion, Diagnostic>
      IsOpaqueReturn: TypeId -> bool
      BindOpaqueReturn: TypeId -> BoundExpression -> Result<BoundExpression, Diagnostic>
      BindErasedArgument: TypeId -> BoundExpression -> Result<BoundExpression, Diagnostic>
      RequestBuiltinApplication: BuiltinTypeTemplate -> TypeId -> TypeId
      RequestNamedApplication: string -> TypeId -> TypeId option
      RequestAuthenticatedApplication: AuthenticatedTypeIdentity -> TypeId -> TypeId option
      RequestNamedGenericApplication: string -> TypeId list -> TypeId option
      RequestRejectedApplication: TypeId -> TypeId -> (TypeId * FieldId * FieldId) option
      ResolveBuiltinApplication: TypeId -> (SemanticTypeKind * bool) option
      TryFixedArray: TypeId -> SemanticFixedArray option
      CrossingFacts: TypeId -> Set<CrossingFact>
      RequestFixedArray: TypeId -> uint64 -> TypeId
      RequestFixedArrayIterator: TypeId -> TypeId -> TypeId
      AllocateGenerativeDomain: unit -> TypeId
      AllocateFunctionBody: unit -> FunctionId * BodyId
      AllocateClosureEnvironment:
          TextRange -> SemanticGenericParameter list -> (PassingMode * TypeId * TextRange) list -> TypeId * FieldId list }

[<RequireQualifiedAccess>]
module Binding =
    open BindingModel

    open SignatureBinding

    let private bodyConstantScope (bodyState: BodyBindingState) =
        let constants =
            bodyState.LocalConstants
            |> Seq.fold (fun scope pair -> Map.add pair.Key (Some pair.Value) scope) bodyState.InheritedConstants

        bodyState.Locals
        |> Seq.fold (fun scope pair -> Map.add pair.Key None scope) constants

    let private unshadowedName (bodyState: BodyBindingState) (name: Token) =
        not (bodyState.Locals.ContainsKey name.Text)
        && not (bodyState.LocalConstants.ContainsKey name.Text)
        && not (Map.containsKey name.Text bodyState.InheritedConstants)

    let private tryBindConstant (services: BodyBindingServices) (bodyState: BodyBindingState) syntax =
        let range = expressionRange syntax

        let rec constantName =
            function
            | NameExpression token when unshadowedName bodyState token -> Some token.Text
            | MemberExpression(owner, Some member', _) ->
                constantName owner |> Option.map (fun owner -> owner + "." + member'.Text)
            | _ -> None

        let ownedConstant =
            match syntax with
            | MemberExpression(owner, Some member', _) when
                (match owner with
                 | BracketExpression(NameExpression name, _, _) -> unshadowedName bodyState name
                 | _ -> constantName owner |> Option.isSome)
                ->
                services.ResolveTypeExpression (bodyConstantScope bodyState) owner
                |> Result.toOption
                |> Option.bind (fun typeId -> services.ResolveConstantOwner typeId member'.Text)
                |> Option.map (fun typeId -> typeId, member'.Text)
            | _ -> None

        match syntax with
        | NameExpression token when
            not (bodyState.Locals.ContainsKey token.Text)
            && bodyState.LocalConstants.ContainsKey token.Text
            ->
            Some(
                Ok
                    { bodyState.LocalConstants[token.Text] with
                        Origin = range }
            )
        | NameExpression token when
            not (bodyState.Locals.ContainsKey token.Text)
            && Map.containsKey token.Text bodyState.InheritedConstants
            ->
            match bodyState.InheritedConstants[token.Text] with
            | Some value -> Some(Ok { value with Origin = range })
            | None ->
                Some(Error(diagnostic "SEM322" services.Tree range "type extent cannot depend on a runtime local"))
        | syntax when constantName syntax |> Option.exists services.ConstantNames.Contains ->
            Some(services.ResolveConstant None (constantName syntax |> Option.get) range)
        | _ when ownedConstant.IsSome ->
            let owner, name = ownedConstant.Value
            Some(services.ResolveConstant (Some owner) name range)
        | _ -> None

    let private synchronizeBodyServices (bodyState: BodyBindingState) (services: BodyBindingServices) =
        // Declaration queries and body allocation share one monotonic ID context.
        let synchronize query =
            bodyState.Context <- services.SynchronizeContext bodyState.Context

            try
                query ()
            finally
                bodyState.Context <- services.SynchronizeContext bodyState.Context

        { services with
            UnsafeCategory = fun a -> synchronize (fun () -> services.UnsafeCategory a)
            AllocateClosureEnvironment = fun a b c -> synchronize (fun () -> services.AllocateClosureEnvironment a b c)
            AllocateFunctionBody = fun () -> synchronize (fun () -> services.AllocateFunctionBody())
            AllocateGenerativeDomain = fun () -> synchronize (fun () -> services.AllocateGenerativeDomain())
            BindErasedArgument = fun a b -> synchronize (fun () -> services.BindErasedArgument a b)
            BindOpaqueReturn = fun a b -> synchronize (fun () -> services.BindOpaqueReturn a b)
            ContainsInferenceType = fun a b -> synchronize (fun () -> services.ContainsInferenceType a b)
            ContainsTypeIdentity = fun a b -> synchronize (fun () -> services.ContainsTypeIdentity a b)
            CrossingFacts = fun a -> synchronize (fun () -> services.CrossingFacts a)
            DirectlyConforms = fun a b c -> synchronize (fun () -> services.DirectlyConforms a b c)
            DischargeCandidates = fun a b -> synchronize (fun () -> services.DischargeCandidates a b)
            FindFunctionHeader = fun a -> synchronize (fun () -> services.FindFunctionHeader a)
            FindOwnedHeader = fun a b c -> synchronize (fun () -> services.FindOwnedHeader a b c)
            FindTypeDefinition = fun a -> synchronize (fun () -> services.FindTypeDefinition a)
            HasDefaultNoop = fun a -> synchronize (fun () -> services.HasDefaultNoop a)
            InferFunctionArguments = fun a b c d e -> synchronize (fun () -> services.InferFunctionArguments a b c d e)
            IsKnownType = fun a -> synchronize (fun () -> services.IsKnownType a)
            IsResultApplication = fun a -> synchronize (fun () -> services.IsResultApplication a)
            RequestAuthenticatedApplication =
                fun a b -> synchronize (fun () -> services.RequestAuthenticatedApplication a b)
            RequestBuiltinApplication = fun a b -> synchronize (fun () -> services.RequestBuiltinApplication a b)
            RequestCallableType = fun a -> synchronize (fun () -> services.RequestCallableType a)
            RequestFixedArray = fun a b -> synchronize (fun () -> services.RequestFixedArray a b)
            RequestFixedArrayIterator = fun a b -> synchronize (fun () -> services.RequestFixedArrayIterator a b)
            RequestNamedApplication = fun a b -> synchronize (fun () -> services.RequestNamedApplication a b)
            RequestNamedGenericApplication =
                fun a b -> synchronize (fun () -> services.RequestNamedGenericApplication a b)
            RequestRejectedApplication = fun a b -> synchronize (fun () -> services.RequestRejectedApplication a b)
            RequestTupleType = fun a -> synchronize (fun () -> services.RequestTupleType a)
            ResolveBuiltinApplication = fun a -> synchronize (fun () -> services.ResolveBuiltinApplication a)
            ResolveCleanup = fun a -> synchronize (fun () -> services.ResolveCleanup a)
            ResolveConstant = fun a b c -> synchronize (fun () -> services.ResolveConstant a b c)
            ResolveFailureConversion = fun a b c -> synchronize (fun () -> services.ResolveFailureConversion a b c)
            ResolveFunctionExpression =
                fun scope a -> synchronize (fun () -> services.ResolveFunctionExpression scope a)
            ResolveInterfaceMethod =
                fun scope a b c d -> synchronize (fun () -> services.ResolveInterfaceMethod scope a b c d)
            ResolveOwnedFunction = fun a b c -> synchronize (fun () -> services.ResolveOwnedFunction a b c)
            ResolveOwnedGenericApplication =
                fun a b c -> synchronize (fun () -> services.ResolveOwnedGenericApplication a b c)
            ResolvePartialFunctionExpression =
                fun scope a -> synchronize (fun () -> services.ResolvePartialFunctionExpression scope a)
            ResolvePartialOwnedFunctionExpression =
                fun scope a b c -> synchronize (fun () -> services.ResolvePartialOwnedFunctionExpression scope a b c)
            ResolveType = fun scope a -> synchronize (fun () -> services.ResolveType scope a)
            ResolveTypeExpression = fun scope a -> synchronize (fun () -> services.ResolveTypeExpression scope a)
            RetainedCallbackFinishHeaders = fun () -> synchronize (fun () -> services.RetainedCallbackFinishHeaders())
            SpecializeFunction = fun a b -> synchronize (fun () -> services.SpecializeFunction a b)
            SpecializePartialFunction = fun a b -> synchronize (fun () -> services.SpecializePartialFunction a b)
            SubstituteInferredType = fun a b -> synchronize (fun () -> services.SubstituteInferredType a b) }

    let private prepareBodyBinding
        (services: BodyBindingServices)
        (initialContext: SemanticContext)
        (header: FunctionHeader)
        (initializer: (ExpressionSyntax * TypeId option * Map<string, BoundExpression option>) option)
        =
        let builtins = SemanticContext.builtins initialContext

        let bodyState =
            { AmbientFailureType = header.FailureType
              BodyResultType = header.ResultType
              InferredReturnTypes = None
              BodyIsCleanup = header.IsCleanup
              Context = initialContext
              CaptureFailure = false
              ExpectedType = None
              InferenceTypes = Set.empty
              ActiveGenerativeDomains = Set.empty
              DeferredLocals = Set.empty
              PatternOwners = Set.empty
              CapturedPatternOwners = Set.empty
              RepresentedPatternSubjects = Set.empty
              LoopOuterLocals = []
              ArmedUses = Map.empty
              CapturedStates = None
              OwnerScopeDepth = 0
              ActiveUnsafeReason = None
              BodyParameters = []
              LookParameters = Set.empty
              Locals = Dictionary<string, LocalBinding>(StringComparer.Ordinal)
              LocalConstants = Dictionary<string, BoundExpression>(StringComparer.Ordinal)
              InheritedConstants =
                initializer
                |> Option.map (fun (_, _, scope) -> scope)
                |> Option.defaultValue Map.empty
              ConstantBudget = Meta.constantBudget ()
              Errors = ResizeArray<Diagnostic>()
              DeferredThunks = ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>()
              NestedTargets = HashSet<FunctionId>() }

        let services = synchronizeBodyServices bodyState services

        let bindUnsafeOperation range category create =
            match bodyState.ActiveUnsafeReason with
            | None ->
                Error(
                    diagnostic
                        "SEM257"
                        services.Tree
                        range
                        $"unsafe operation '{Ffi.unsafeCategoryName category}' requires a reasoned unsafe block"
                )
            | Some reason ->
                services.RecordUnsafeOperation
                    { Category = category
                      Reason = reason
                      EnclosingDeclaration = header.Name
                      Authority = None
                      Origin = range }

                Ok(create ())

        let bindUnsafeReconstruction range create =
            match bodyState.ActiveUnsafeReason with
            | None ->
                Error(
                    diagnostic
                        "SEM257"
                        services.Tree
                        range
                        $"unsafe operation '{Ffi.unsafeCategoryName RawViewReconstruction}' requires a reasoned unsafe block"
                )
            | Some reason ->
                services.RecordUnsafeOperation
                    { Category = RawViewReconstruction
                      Reason = reason
                      EnclosingDeclaration = header.Name
                      Authority = None
                      Origin = range }

                Ok(
                    create
                        { Site =
                            UnsafeSiteId.create
                                (services.Tree.ModulePath |> List.map _.Text |> String.concat ".")
                                header.Name
                                RawViewReconstruction
                                range
                          Reason = reason
                          AssertedProofClasses =
                            if
                                header.Syntax.Attributes
                                |> List.exists (fun attribute -> attribute.Text = "unsafe")
                            then
                                Set.ofList [ ProvenanceProof; AlignmentProof; ExtentProof; InitializationProof ]
                            else
                                Set.empty }
                )

        let resolveOwned hasReceiver owner (name: Token) =
            match services.FindOwnedHeader hasReceiver owner name.Text with
            | Error problem -> Error problem
            | Ok(Some target) -> Ok(Some target)
            | Ok None -> services.ResolveOwnedFunction hasReceiver owner name

        let tryDefinition typeId =
            match services.FindTypeDefinition typeId with
            | Error problems ->
                bodyState.Errors.AddRange problems
                None
            | Ok definition ->
                definition
                |> Option.orElseWith (fun () ->
                    services.ResolveBuiltinApplication typeId
                    |> Option.map (fun (kind, moveOnly) ->
                        { TypeId = typeId
                          Name = ""
                          Exported = true
                          Kind = kind
                          Representation = None
                          MoveOnlyRoot = moveOnly
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = []
                          Origin = TextRange.create 0 0 }))

        let requireThreadOutcomeSend operation range resultType failureType =
            if services.CrossingFacts resultType |> Set.contains SendRequired |> not then
                Error(diagnostic "SEM297" services.Tree range $"{operation} result does not prove Send")
            elif
                failureType
                |> Option.exists (fun typeId -> services.CrossingFacts typeId |> Set.contains SendRequired |> not)
            then
                Error(diagnostic "SEM297" services.Tree range $"{operation} failure does not prove Send")
            else
                Ok()

        let ensureRetainedCallbackOutcome range resultType failureType =
            services.RetainedCallbackFinishHeaders()
            |> Result.bind (fun targets ->
                targets
                |> Seq.choose (fun target ->
                    services.SpecializeFunction
                        target
                        [ resultType; failureType |> Option.defaultValue builtins.Unit ]
                    |> Result.toOption
                    |> Option.map _.ResultType)
                |> Seq.distinct
                |> Seq.toList
                |> function
                    | [ outcome ] -> Ok outcome
                    | _ ->
                        Error(diagnostic "SEM039" services.Tree range "missing authenticated Thread outcome surface"))

        let rec isAllocatorType visiting typeId =
            typeId = builtins.Allocator
            || (header.Constraints
                |> List.exists (fun constraint' ->
                    constraint'.Subject = typeId
                    && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                    && constraint'.Arguments.IsEmpty))
            || (not (Set.contains typeId visiting)
                && (tryDefinition typeId
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | OpaqueType representation -> isAllocatorType (Set.add typeId visiting) representation
                        | _ -> false)))

        let bindCaptured bind syntax =
            let previous = bodyState.CaptureFailure
            let previousStates = bodyState.CapturedStates
            let previousOwners = bodyState.CapturedPatternOwners
            let states = ResizeArray()
            bodyState.CaptureFailure <- true
            bodyState.CapturedStates <- Some states
            bodyState.CapturedPatternOwners <- bodyState.PatternOwners
            let result = bind syntax
            bodyState.CaptureFailure <- previous
            bodyState.CapturedStates <- previousStates
            bodyState.CapturedPatternOwners <- previousOwners
            result, Seq.toList states

        let isCopy _ typeId =
            OwnershipObligations.isDispositionCopy
                (fun typeId ->
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome))
                (fun typeId ->
                    match tryDefinition typeId with
                    | Some { Kind = BoxType _ }
                    | Some { Kind = ListType _ }
                    | Some { Kind = OwnedArrayType _ }
                    | Some { Kind = ErasedInterfaceType _ } -> Some DispositionStorageOwner
                    | Some { Kind = SmallListType(payload, _, _) } ->
                        Some(DispositionAggregate(false, false, [ payload ]))
                    | Some({ Kind = OpaqueType representation } as definition) ->
                        Some(
                            DispositionAggregate(definition.MoveOnlyRoot, definition.MustDropRoot, [ representation ])
                        )
                    | Some definition ->
                        Some(
                            DispositionAggregate(
                                definition.MoveOnlyRoot,
                                definition.MustDropRoot,
                                definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                |> List.map _.Type
                            )
                        )
                    | None ->
                        services.TryFixedArray typeId
                        |> Option.map (fun array -> DispositionFixedArray(array.Length, array.ElementTypeId)))
                typeId

        let bindExpected
            expected
            (bind: ExpressionSyntax -> Result<BoundExpression, Diagnostic>)
            syntax
            : Result<BoundExpression, Diagnostic> =
            let previous = bodyState.ExpectedType
            bodyState.ExpectedType <- Some expected
            let result = bind syntax
            bodyState.ExpectedType <- previous

            result
            |> Result.map (fun (value: BoundExpression) ->
                match tryDefinition value.Type with
                | Some { Kind = ViewType payload } when payload = expected && isCopy Set.empty expected ->
                    { Kind = BoundUnary(BoundViewRead, value)
                      Type = expected
                      Origin = value.Origin }
                | _ -> value)

        let bindWithoutExpected bind syntax =
            let previous = bodyState.ExpectedType
            bodyState.ExpectedType <- None
            let result = bind syntax
            bodyState.ExpectedType <- previous
            result

        let callableInvocationSatisfies required actual =
            match required, actual with
            | Look, Look
            | Change, (Look | Change)
            | Take, _ -> true
            | _ -> false

        let callableContractSatisfies (required: CallableContract) (actual: CallableContract) =
            required.UnsafeCallerObligation = actual.UnsafeCallerObligation
            && (required.Scoped || not actual.Scoped)
            && (not required.Escaping || actual.Escaping)
            && (not required.NoAlloc || actual.NoAlloc)
            && (not required.NonBlocking || actual.NonBlocking)
            && EffectFacts.within
                { Domains = required.Effects
                  Blocking = required.Blocking }
                { Domains = actual.Effects
                  Blocking = actual.Blocking }
            && (not required.NoPanic || actual.NoPanic)
            && (not required.NoTrap || actual.NoTrap)
            && callableInvocationSatisfies required.Invocation actual.Invocation
            && required.ParameterModes = actual.ParameterModes
            && required.ParameterTypes = actual.ParameterTypes
            && required.ResultType = actual.ResultType
            && required.FailureType = actual.FailureType
            && (required.Execution = Selectable || required.Execution = actual.Execution)
            && required.EntersRuntimeHost = actual.EntersRuntimeHost

        let callableTypeSatisfies requiredType actualType =
            match tryDefinition requiredType, tryDefinition actualType with
            | Some { Kind = CallableType required }, Some { Kind = CallableType actual } ->
                callableContractSatisfies required actual
            | _ -> false

        let requiresOwnedDisposition includeStorage typeId =
            OwnershipObligations.requiresCleanup
                (fun typeId ->
                    match services.TryFixedArray typeId with
                    | Some array -> Some(CleanupFixedArray(array.Length, array.ElementTypeId))
                    | None ->
                        tryDefinition typeId
                        |> Option.map (fun definition ->
                            let representation =
                                match definition.Kind with
                                | ListType payload
                                | OwnedArrayType payload
                                | SmallListType(payload, _, _) -> [ payload ]
                                | SmallListIteratorType representation -> [ representation ]
                                | OpaqueType representation when includeStorage -> [ representation ]
                                | _ -> []

                            CleanupAggregate(
                                definition.MustDropRoot
                                || (includeStorage
                                    && (match definition.Kind with
                                        | BoxType _
                                        | ListType _
                                        | OwnedArrayType _ -> true
                                        | _ -> false)),
                                representation
                                @ (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                   |> List.map _.Type)
                            )))
                typeId

        let isMustDrop _ typeId = requiresOwnedDisposition false typeId

        let rec isViewField (expression: BoundExpression) =
            match expression.Kind with
            | BoundField(receiver, _) ->
                (tryDefinition receiver.Type
                 |> Option.exists (fun definition ->
                     match definition.Kind with
                     | ViewType _
                     | MutViewType _ -> true
                     | _ -> false))
                || isViewField receiver
            | BoundMatch(subject, _, arms, _) ->
                isViewField subject
                || (arms
                    |> List.exists (fun arm -> (arm.Condition |> Option.exists isViewField) || isViewField arm.Value))
            | BoundCatch(value, _, handler, _) -> isViewField value || isViewField handler
            | _ -> false

        let isNonCopyViewField (expression: BoundExpression) =
            isViewField expression
            && (match services.ResolveBuiltinApplication expression.Type |> Option.map fst with
                | Some(ViewType payload)
                | Some(MutViewType payload) -> not (isCopy Set.empty payload)
                | _ -> not (isCopy Set.empty expression.Type))

        let rec expressionLocals (expression: BoundExpression) =
            let many values = values |> List.collect expressionLocals

            match expression.Kind with
            | BoundLocal local -> [ local ]
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values, _)
            | BoundSumCase(_, _, values) -> many values
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _)
            | BoundAwait(_, value) -> expressionLocals value
            | BoundBinary(left, _, right) -> expressionLocals left @ expressionLocals right
            | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionLocals)
            | BoundFixedArray values -> values |> List.collect expressionLocals
            | BoundFixedArrayRepeat(value, _) -> expressionLocals value
            | BoundMatch(subject, _, arms, _) ->
                expressionLocals subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map expressionLocals |> Option.defaultValue [])
                       @ expressionLocals arm.Value))
            | BoundFail(_, value, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAttempt(value, _, _, _, _) -> expressionLocals value
            | BoundCatch(value, _, handler, _) -> expressionLocals value @ expressionLocals handler
            | _ -> []

        let armedLocals expression =
            expressionLocals expression
            |> List.filter bodyState.ArmedUses.ContainsKey
            |> Set.ofList

        let isBox typeId =
            tryDefinition typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | BoxType _
                | ListType _
                | OwnedArrayType _ -> true
                | _ -> false)

        let addLocal name type' mutable' range =
            if bodyState.Locals.ContainsKey name || bodyState.LocalConstants.ContainsKey name then
                bodyState.Errors.Add(diagnostic "SEM011" services.Tree range $"duplicate local binding '{name}'")
                None
            else
                let localId, next = SemanticContext.addLocal bodyState.Context
                bodyState.Context <- next

                bodyState.Locals.Add(
                    name,
                    { Id = localId
                      Type = type'
                      Mutable = mutable'
                      Available = true
                      Retirements = 0
                      NoopEvidence = None
                      CallableEnvironmentObligation = false }
                )

                Some localId

        let localNames () =
            bodyState.Locals.Keys |> Seq.toList |> Set.ofList

        let lexicalCapability name =
            List.zip header.ParameterNames header.ParameterRoles
            |> List.exists (fun (parameterName, role) -> parameterName = name && role = UsingCapability)

        let availability (names: Set<string>) =
            names
            |> Seq.map (fun name -> name, bodyState.Locals[name].Available)
            |> Map.ofSeq

        let retirements (names: Set<string>) =
            names
            |> Seq.map (fun name -> name, bodyState.Locals[name].Retirements)
            |> Map.ofSeq

        let restoreAvailability (state: Map<string, bool>) =
            state
            |> Map.iter (fun name available -> bodyState.Locals[name].Available <- available)

        let restoreLocals (before: Set<string>) =
            bodyState.Locals.Keys
            |> Seq.filter (before.Contains >> not)
            |> Seq.toList
            |> List.iter (bodyState.Locals.Remove >> ignore)

        let parameters =
            let origins =
                (header.Syntax.Receiver
                 |> Option.map (fun _ -> [ header.Syntax.Range ])
                 |> Option.defaultValue [])
                @ (header.Syntax.Parameters |> List.map _.Range)

            List.zip
                (List.zip
                    (List.zip3 header.ParameterNames header.ParameterRoles header.ParameterModes)
                    header.ParameterTypes)
                origins
            |> List.choose (fun (((name, role, mode), type'), origin) ->
                if String.IsNullOrEmpty name then
                    bodyState.Errors.Add(
                        diagnostic "SEM012" services.Tree header.Syntax.Range "parameter name is missing"
                    )

                    None
                else
                    let mutable' = mode <> Look

                    addLocal name type' mutable' origin
                    |> Option.map (fun localId ->
                        { LocalId = localId
                          Name = name
                          Role = role
                          Mode = mode
                          Type = type'
                          Origin = origin }))

        bodyState.BodyParameters <- parameters

        let borrowedLookParameters (parameters: BoundParameter list) =
            let genericParameters = header.GenericParameters |> List.map _.TypeId |> Set.ofList

            parameters
            |> List.filter (fun parameter ->
                parameter.Mode = Look
                && not (
                    genericParameters
                    |> Seq.exists (fun generic -> services.ContainsTypeIdentity generic parameter.Type)
                )
                && not (isCopy Set.empty parameter.Type))
            |> List.map _.LocalId
            |> Set.ofList

        bodyState.LookParameters <- borrowedLookParameters parameters

        let requiresIncomingDisposition failureEdge (parameter: BoundParameter) =
            parameter.Mode = Take
            && (isMustDrop Set.empty parameter.Type
                || (failureEdge
                    && bodyState.AmbientFailureType.IsSome
                    && not (isCopy Set.empty parameter.Type)))

        let requiresConsistentOwnership (local: LocalBinding) =
            isMustDrop Set.empty local.Type
            || local.CallableEnvironmentObligation
            || (not bodyState.BodyIsCleanup
                && bodyState.BodyParameters
                   |> List.exists (fun parameter ->
                       requiresIncomingDisposition true parameter && parameter.LocalId = local.Id))

        let patternOwnerDiagnostics candidates outgoing range =
            bodyState.Locals
            |> Seq.choose (fun (KeyValue(name, local)) ->
                if
                    candidates |> Set.contains local.Id
                    && Some local.Id <> outgoing
                    && local.Available
                    && not (bodyState.RepresentedPatternSubjects.Contains local.Id)
                    && not (bodyState.DeferredLocals.Contains local.Id)
                    && not (bodyState.ArmedUses.ContainsKey local.Id)
                    && requiresConsistentOwnership local
                then
                    Some(
                        diagnostic
                            "SEM170"
                            services.Tree
                            range
                            $"MustDrop payload '{name}' is not consumed or transferred"
                    )
                else
                    None)

        let validatePatternOwners candidates outgoing range =
            patternOwnerDiagnostics candidates outgoing range
            |> Seq.iter bodyState.Errors.Add

        let validateMustDropExit failureEdge range =
            validatePatternOwners bodyState.PatternOwners None range

            if not bodyState.BodyIsCleanup then
                bodyState.BodyParameters
                |> List.filter (fun parameter ->
                    requiresIncomingDisposition failureEdge parameter
                    && not (bodyState.RepresentedPatternSubjects.Contains parameter.LocalId)
                    && not (bodyState.DeferredLocals.Contains parameter.LocalId)
                    && (bodyState.Locals.Values
                        |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available)))
                |> List.iter (fun parameter ->
                    bodyState.Errors.Add(
                        diagnostic
                            (if bodyState.AmbientFailureType.IsSome then
                                 "SEM174"
                             else
                                 "SEM170")
                            services.Tree
                            range
                            (if bodyState.AmbientFailureType.IsSome then
                                 $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, or Committed disposition on this failure edge"
                             else
                                 $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
                    ))

        let rec bindPattern subjectType allowBindings syntax =
            let patternSubjectType, lendField =
                match tryDefinition subjectType |> Option.map _.Kind with
                | Some(ViewType payload) -> payload, (services.RequestBuiltinApplication BuiltinView)
                | Some(MutViewType payload) -> payload, (services.RequestBuiltinApplication BuiltinMutView)
                | _ -> subjectType, id

            match syntax with
            | WildcardPattern _ -> Ok BoundWildcard
            | BindingPattern token when allowBindings ->
                match addLocal token.Text subjectType false token.Range with
                | Some local -> Ok(BoundBinding local)
                | None ->
                    Error(diagnostic "SEM047" services.Tree token.Range $"duplicate pattern binding '{token.Text}'")
            | BindingPattern token ->
                Error(diagnostic "SEM048" services.Tree token.Range "'is' patterns cannot introduce bindings")
            | IntegerRangePattern(lower, Some upper, inclusive, range) when subjectType = builtins.I32 ->
                match
                    Int32.TryParse(lower.Text, NumberStyles.None, CultureInfo.InvariantCulture),
                    Int32.TryParse(upper.Text, NumberStyles.None, CultureInfo.InvariantCulture)
                with
                | (true, lower), (true, upper) when lower < upper || (inclusive && lower = upper) ->
                    Ok(BoundInt32RangePattern(lower, upper, inclusive))
                | (true, _), (true, _) ->
                    Error(diagnostic "SEM074" services.Tree range "integer pattern range is empty")
                | _ -> Error(diagnostic "SEM006" services.Tree range "integer literal is outside i32 range")
            | IntegerRangePattern(lower, _, _, range) ->
                Error(
                    diagnostic
                        "SEM049"
                        services.Tree
                        (if subjectType = builtins.I32 then range else lower.Range)
                        "pattern range has the wrong type or missing bound"
                )
            | IntegerPattern token when subjectType = builtins.I32 ->
                match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value -> Ok(BoundInt32Pattern value)
                | false, _ ->
                    Error(diagnostic "SEM006" services.Tree token.Range "integer literal is outside i32 range")
            | BooleanPattern(_, value) when subjectType = builtins.Bool -> Ok(BoundBooleanPattern value)
            | IntegerPattern token
            | BooleanPattern(token, _) ->
                Error(diagnostic "SEM049" services.Tree token.Range "pattern literal has the wrong type")
            | TuplePattern(syntaxElements, range) ->
                match tryDefinition patternSubjectType with
                | Some { Kind = TupleType elementTypes
                         Fields = fields } when elementTypes.Length = syntaxElements.Length ->
                    let values =
                        List.zip3 fields elementTypes syntaxElements
                        |> List.map (fun (field, elementType, pattern) ->
                            field, bindPattern (lendField elementType) allowBindings pattern)

                    match
                        values
                        |> List.tryPick (fun (_, value) ->
                            match value with
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        Ok(
                            BoundProductPattern(
                                patternSubjectType,
                                values
                                |> List.choose (fun (field, value) ->
                                    match value with
                                    | Ok pattern -> Some(field.FieldId, pattern)
                                    | Error _ -> None)
                            )
                        )
                | Some { Kind = TupleType elementTypes } ->
                    Error(
                        diagnostic
                            "SEM069"
                            services.Tree
                            range
                            $"tuple pattern expects {elementTypes.Length} elements, found {syntaxElements.Length}"
                    )
                | _ -> Error(diagnostic "SEM069" services.Tree range "tuple pattern requires a tuple type")
            | ProductPattern(typeName, syntaxFields, hasRest, range) ->
                match tryDefinition patternSubjectType with
                | None -> Error(diagnostic "SEM069" services.Tree range "product pattern requires a product type")
                | Some definition when definition.Kind <> StructType && definition.Kind <> ViewStructType ->
                    Error(diagnostic "SEM069" services.Tree range "product pattern requires a product type")
                | Some definition when definition.Name <> typeName.Text ->
                    Error(
                        diagnostic
                            "SEM070"
                            services.Tree
                            typeName.Range
                            $"pattern type '{typeName.Text}' does not match '{definition.Name}'"
                    )
                | Some definition ->
                    let syntaxFields =
                        syntaxFields
                        |> List.choose (fun (name, pattern) -> name |> Option.map (fun name -> name, pattern))

                    let duplicate =
                        syntaxFields
                        |> List.groupBy (fst >> _.Text)
                        |> List.tryFind (fun (_, values) -> values.Length > 1)

                    match duplicate with
                    | Some(name, values) ->
                        Error(diagnostic "SEM071" services.Tree (values[1] |> fst).Range $"duplicate field '{name}'")
                    | None ->
                        let byName =
                            syntaxFields
                            |> List.map (fun (name, pattern) -> name.Text, (name, pattern))
                            |> Map.ofList

                        match
                            byName
                            |> Map.toList
                            |> List.tryFind (fun (name, _) ->
                                definition.Fields |> List.exists (fun field -> field.Name = name) |> not)
                        with
                        | Some(name, (token, _)) ->
                            Error(
                                diagnostic
                                    "SEM072"
                                    services.Tree
                                    token.Range
                                    $"unknown field '{name}' on '{definition.Name}'"
                            )
                        | None ->
                            let missing =
                                definition.Fields
                                |> List.filter (fun field -> not (byName.ContainsKey field.Name))

                            if not hasRest && not missing.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM073"
                                        services.Tree
                                        range
                                        $"product pattern is missing field '{missing.Head.Name}' or '..'"
                                )
                            else
                                let values =
                                    definition.Fields
                                    |> List.map (fun field ->
                                        match Map.tryFind field.Name byName with
                                        | Some(_, pattern) ->
                                            field, bindPattern (lendField field.Type) allowBindings pattern
                                        | None -> field, Ok BoundWildcard)

                                match
                                    values
                                    |> List.tryPick (fun (_, value) ->
                                        match value with
                                        | Error problem -> Some problem
                                        | Ok _ -> None)
                                with
                                | Some problem -> Error problem
                                | None ->
                                    Ok(
                                        BoundProductPattern(
                                            definition.TypeId,
                                            values
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok pattern -> Some(field.FieldId, pattern)
                                                | Error _ -> None)
                                        )
                                    )
            | CasePattern(typeName, caseName, payload, range) ->
                match tryDefinition patternSubjectType, caseName with
                | None, _ -> Error(diagnostic "SEM050" services.Tree range "case pattern requires a sum type")
                | _, None -> Error(diagnostic "SEM051" services.Tree range "case name is missing")
                | Some definition, Some caseName ->
                    match typeName with
                    | Some name when name.Text <> definition.Name ->
                        Error(
                            diagnostic
                                "SEM052"
                                services.Tree
                                name.Range
                                $"pattern type '{name.Text}' does not match '{definition.Name}'"
                        )
                    | _ ->
                        match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM053"
                                    services.Tree
                                    caseName.Range
                                    $"unknown case '{caseName.Text}' on '{definition.Name}'"
                            )
                        | Some case when case.Fields.Length <> payload.Length ->
                            Error(
                                diagnostic
                                    "SEM054"
                                    services.Tree
                                    range
                                    $"case '{case.Name}' expects {case.Fields.Length} payload patterns, found {payload.Length}"
                            )
                        | Some case ->
                            let values =
                                List.zip case.Fields payload
                                |> List.map (fun (field, pattern) ->
                                    bindPattern (lendField field.Type) allowBindings pattern)

                            match
                                values
                                |> List.tryPick (function
                                    | Error problem -> Some problem
                                    | Ok _ -> None)
                            with
                            | Some problem -> Error problem
                            | None ->
                                Ok(
                                    BoundCasePattern(
                                        definition.TypeId,
                                        case.CaseId,
                                        values
                                        |> List.choose (function
                                            | Ok value -> Some value
                                            | Error _ -> None)
                                    )
                                )

        let rec patternLocals pattern =
            match pattern with
            | BoundBinding local -> [ local ]
            | BoundCasePattern(_, _, payload) -> payload |> List.collect patternLocals
            | BoundProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
            | _ -> []

        let rec patternHasBinding pattern =
            match pattern with
            | BoundBinding _ -> true
            | BoundCasePattern(_, _, payload) -> payload |> List.exists patternHasBinding
            | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> patternHasBinding)
            | _ -> false

        let rec completeOwnerPattern checkCleanup allowRootCleanup subjectType pattern =
            let hasCleanup =
                match services.ResolveCleanup subjectType with
                | Ok None -> false
                | Ok(Some _)
                | Error _ -> true

            let cleanupSafe =
                not checkCleanup
                || not hasCleanup
                || (allowRootCleanup
                    && bodyState.BodyIsCleanup
                    && header.OwnerTypeId = Some subjectType)

            match pattern with
            | BoundBinding _ -> true
            | BoundWildcard
            | BoundInt32Pattern _
            | BoundInt32RangePattern _
            | BoundBooleanPattern _ -> isCopy Set.empty subjectType
            | BoundProductPattern(_, fields) ->
                match tryDefinition subjectType with
                | Some definition when
                    (definition.Kind = StructType
                     || (match definition.Kind with
                         | TupleType _ -> true
                         | _ -> false))
                    && not definition.Fields.IsEmpty
                    && cleanupSafe
                    ->
                    let byField = fields |> Map.ofList

                    byField.Count = fields.Length
                    && (definition.Fields
                        |> List.forall (fun field ->
                            match Map.tryFind field.FieldId byField with
                            | Some nested -> completeOwnerPattern checkCleanup false field.Type nested
                            | None -> isCopy Set.empty field.Type))
                | _ -> false
            | BoundCasePattern(_, caseId, payload) ->
                match tryDefinition subjectType with
                | Some definition when definition.Kind = UnionType && cleanupSafe ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.CaseId = caseId)
                    |> Option.exists (fun case ->
                        (case.Fields |> List.forall (fun field -> isCopy Set.empty field.Type))
                        || (payload.Length = case.Fields.Length
                            && List.forall2
                                (fun (field: SemanticField) nested ->
                                    completeOwnerPattern checkCleanup false field.Type nested)
                                case.Fields
                                payload))
                | _ -> false

        let consumesCompleteOwner checkCleanup subjectType pattern =
            match pattern with
            | BoundBinding _ when not (isCopy Set.empty subjectType) -> true
            | BoundProductPattern _
            | BoundCasePattern _ when not (isCopy Set.empty subjectType) ->
                completeOwnerPattern checkCleanup true subjectType pattern
            | _ -> false

        let resultShape typeId =
            tryDefinition typeId
            |> Option.bind (fun (definition: SemanticTypeDefinition) ->
                if
                    not (services.IsResultApplication typeId)
                    || definition.Kind <> UnionType
                    || not definition.Fields.IsEmpty
                    || definition.Cases.Length <> 2
                then
                    None
                else
                    match definition.Cases with
                    | [ ok; error ] when ok.Fields.Length = 1 && error.Fields.Length = 1 ->
                        Some(ok, ok.Fields.Head, error, error.Fields.Head)
                    | _ -> None)

        let rec capturedFailures (expression: BoundExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | BoundCall(_, Some failureType, Some BoundCapture, arguments) -> failureType :: many arguments
            | BoundInterfaceCall(_, _, _, Some failureType, Some BoundCapture, arguments, _) ->
                failureType :: many arguments
            | BoundCallableCall(callable, Some failureType, Some BoundCapture, arguments) ->
                failureType :: many (callable :: arguments)
            | BoundBoxCreate(_, BoundCapture, arguments) -> builtins.AllocError :: many arguments
            | BoundListReserve(receiver, additional, BoundCapture) ->
                builtins.AllocError :: many [ receiver; additional ]
            | BoundListAdd(_, receiver, value, rejectedType, _, _, BoundCapture) ->
                rejectedType :: many [ receiver; value ]
            | BoundSmallListSet(receiver, index, value, rejectedType, _, _, BoundCapture) ->
                rejectedType :: many [ receiver; index; value ]
            | BoundFail(_, value, failureType, BoundCapture) -> failureType :: capturedFailures value
            | BoundTryResult(value, _, _, _, _, _, failureType, BoundCapture) -> failureType :: capturedFailures value
            | BoundCall(_, _, _, arguments)
            | BoundBoxCreate(_, _, arguments)
            | BoundInterfaceCall(_, _, _, _, _, arguments, _)
            | BoundSumCase(_, _, arguments) -> many arguments
            | BoundCallableCall(callable, _, _, arguments) -> many (callable :: arguments)
            | BoundListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | BoundTransfer(_, _, operand)
            | BoundOpaquePack(_, operand)
            | BoundErasedPack(_, _, operand)
            | BoundPass(_, _, _, _, operand)
            | BoundUnary(_, operand)
            | BoundField(operand, _)
            | BoundIs(operand, _, _, _)
            | BoundAwait(_, operand) -> capturedFailures operand
            | BoundBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | BoundProduct(_, fields) -> fields |> List.collect (snd >> capturedFailures)
            | BoundFixedArray values -> many values
            | BoundFixedArrayRepeat(value, _) -> capturedFailures value
            | BoundMatch(subject, _, arms, _) ->
                capturedFailures subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map capturedFailures |> Option.defaultValue [])
                       @ capturedFailures arm.Value))
            | BoundCatch(_, _, handler, _) -> capturedFailures handler
            | BoundAttempt _ -> []
            | _ -> []

        let capturedFailure expression =
            match capturedFailures expression |> List.distinct with
            | [ failureType ] -> Some failureType
            | _ -> None

        let rec containsTransfer (expression: BoundExpression) =
            let any values = values |> List.exists containsTransfer

            match expression.Kind with
            | BoundTransfer _
            | BoundPass(_, Take, true, _, _) -> true
            | BoundPass(_, Take, false, _, value) when isMustDrop Set.empty value.Type -> true
            | BoundCall _
            | BoundCallableCall _
            | BoundProduct _
            | BoundFixedArray _
            | BoundFixedArrayRepeat _
            | BoundSumCase _
            | BoundBoxCreate _
            | BoundInterfaceCall _ when requiresOwnedDisposition true expression.Type -> true
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _)
            | BoundAwait(_, value) -> containsTransfer value
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values, _)
            | BoundSumCase(_, _, values) -> any values
            | BoundCallableCall(callable, _, _, values) -> any (callable :: values)
            | BoundBinary(left, _, right) -> containsTransfer left || containsTransfer right
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
            | BoundFixedArray values -> any values
            | BoundFixedArrayRepeat(value, _) -> containsTransfer value
            | BoundMatch(subject, _, arms, _) ->
                containsTransfer subject
                || (arms
                    |> List.exists (fun arm ->
                        arm.Condition |> Option.exists containsTransfer || containsTransfer arm.Value))
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _) -> containsTransfer value
            | BoundCatch(value, _, handler, _) -> containsTransfer value || containsTransfer handler
            | _ -> false

        let rec mayExitBeforeStorage (expression: BoundExpression) =
            let any values =
                values |> List.exists mayExitBeforeStorage

            match expression.Kind with
            | BoundPanic
            | BoundTrap
            | BoundFail _
            | BoundCall _
            | BoundCallableCall _
            | BoundBoxCreate _
            | BoundInterfaceCall _ -> true
            | BoundBinary(_,
                          (BoundAdd | BoundSubtract | BoundMultiply | BoundDivide | BoundRemainder | BoundListAddReserved | BoundSpanPrefix | BoundMutableSpanSplitAt | BoundFixedArrayIndex),
                          _) -> true
            | BoundUnary(BoundNegate, _) -> true
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _)
            | BoundAwait(_, value) -> mayExitBeforeStorage value
            | BoundBinary(left, _, right) -> mayExitBeforeStorage left || mayExitBeforeStorage right
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> mayExitBeforeStorage)
            | BoundFixedArray values -> any values
            | BoundFixedArrayRepeat(value, _) -> mayExitBeforeStorage value
            | BoundSumCase(_, _, values) -> any values
            | BoundMatch _
            | BoundCatch _
            | BoundAttempt _
            | BoundTryResult _ -> true
            | _ -> false

        let transferPrecedesExit values =
            OwnershipObligations.transferPrecedesExit containsTransfer mayExitBeforeStorage values

        let rec expressionDiverges (expression: BoundExpression) =
            match expression.Kind with
            | BoundFail _
            | BoundPanic
            | BoundTrap -> true
            | BoundTransfer(_, _, operand)
            | BoundOpaquePack(_, operand)
            | BoundErasedPack(_, _, operand)
            | BoundPass(_, _, _, _, operand)
            | BoundUnary(_, operand)
            | BoundField(operand, _)
            | BoundIs(operand, _, _, _)
            | BoundAwait(_, operand) -> expressionDiverges operand
            | BoundBinary(left, (BoundAnd | BoundOr), _) -> expressionDiverges left
            | BoundBinary(left, _, right) -> expressionDiverges left || expressionDiverges right
            | BoundCall(_, _, _, arguments)
            | BoundInterfaceCall(_, _, _, _, _, arguments, _)
            | BoundSumCase(_, _, arguments) -> arguments |> List.exists expressionDiverges
            | BoundCallableCall(callable, _, _, arguments) ->
                expressionDiverges callable || (arguments |> List.exists expressionDiverges)
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> expressionDiverges)
            | BoundFixedArray values -> values |> List.exists expressionDiverges
            | BoundFixedArrayRepeat(value, _) -> expressionDiverges value
            | BoundMatch(subject, _, arms, _) ->
                expressionDiverges subject
                || (arms |> List.forall (fun arm -> expressionDiverges arm.Value))
            | BoundCatch(value, _, handler, _) -> expressionDiverges value && expressionDiverges handler
            | BoundAttempt _
            | BoundTryResult _ -> false
            | _ -> false

        let rec conditionCanReturn expected (value: BoundExpression) =
            match value.Kind with
            | BoundBooleanConstant actual -> actual = expected
            | BoundUnary(BoundNot, operand) -> conditionCanReturn (not expected) operand
            | BoundBinary(left, BoundAnd, right) ->
                if expected then
                    conditionCanReturn true left && conditionCanReturn true right
                else
                    conditionCanReturn false left
                    || (conditionCanReturn true left && conditionCanReturn false right)
            | BoundBinary(left, BoundOr, right) ->
                if expected then
                    conditionCanReturn true left
                    || (conditionCanReturn false left && conditionCanReturn true right)
                else
                    conditionCanReturn false left && conditionCanReturn false right
            | _ -> not (expressionDiverges value)

        let readCopyView (value: BoundExpression) =
            match tryDefinition value.Type with
            | Some { Kind = ViewType payload } when isCopy Set.empty payload ->
                { Kind = BoundUnary(BoundViewRead, value)
                  Type = payload
                  Origin = value.Origin }
            | _ -> value

        let rec mapCallbackStatements mapExpression mapLocal statements =
            let nested = mapCallbackStatements mapExpression mapLocal

            statements
            |> List.map (function
                | BoundLocalDeclaration(local, mutable', value, range) ->
                    BoundLocalDeclaration(mapLocal local, mutable', mapExpression value, range)
                | BoundAssignment(local, value, range) -> BoundAssignment(mapLocal local, mapExpression value, range)
                | BoundFieldAssignment(target, value, range) ->
                    BoundFieldAssignment(mapExpression target, mapExpression value, range)
                | BoundExpressionStatement(value, range) -> BoundExpressionStatement(mapExpression value, range)
                | BoundReturn(local, value, range) -> BoundReturn(mapLocal local, mapExpression value, range)
                | BoundIf(condition, whenTrue, whenFalse, range) ->
                    BoundIf(mapExpression condition, nested whenTrue, nested whenFalse, range)
                | BoundWhile(condition, body, range) -> BoundWhile(mapExpression condition, nested body, range)
                | BoundLoop(body, range) -> BoundLoop(nested body, range)
                | BoundDefer(cleanup, target, captures, range) ->
                    BoundDefer(
                        cleanup,
                        target,
                        captures
                        |> List.map (fun (local, mode, type', cleanup) -> mapLocal local, mode, type', cleanup),
                        range
                    )
                | BoundUse(cleanup, local, target, value, range) ->
                    BoundUse(cleanup, mapLocal local, target, mapExpression value, range)
                | BoundAwaitFor(body, range) -> BoundAwaitFor(nested body, range)
                | BoundBlock(body, range) -> BoundBlock(nested body, range)
                | BoundBreak range -> BoundBreak range
                | BoundContinue range -> BoundContinue range)

        let rec bindRepeatedCallback
            (range: TextRange)
            (owner: string)
            (expectedParameters: (PassingMode * PassingMode * TypeId) list)
            (expectedResultType: TypeId option)
            (expectedFailureType: TypeId option)
            (inferFailureType: bool)
            (closeEnvironment: bool)
            (repeatable: bool)
            (allowedChangeCapture: bool)
            (requireNonBlocking: bool)
            (requiredEffects: EffectFacts option)
            (requireSafe: bool)
            (arguments: ExpressionSyntax list)
            =
            let inferFailureType =
                inferFailureType
                || (expectedFailureType
                    |> Option.exists (services.ContainsInferenceType bodyState.InferenceTypes))

            match arguments with
            | [ ClosureExpression(captures, closureParameters, bodySyntax, closureRange) ] ->
                let closureParameterBindings =
                    if closureParameters.Length = expectedParameters.Length then
                        List.zip closureParameters expectedParameters
                        |> List.map (fun (closureParameter, (closureMode, parameterMode, parameterType)) ->
                            if closureParameter.Mode |> Option.forall ((=) closureMode) then
                                Some(closureParameter, parameterMode, parameterType)
                            else
                                None)
                    else
                        []

                let validParameters =
                    closureParameters.Length = expectedParameters.Length
                    && (closureParameterBindings |> List.forall Option.isSome)

                if not validParameters then
                    bodyState.Errors.Add(
                        diagnostic "SEM227" services.Tree closureRange $"{owner} callback has an invalid parameter"
                    )

                if validParameters then
                    let outer =
                        bodyState.Locals |> Seq.map (fun pair -> pair.Key, pair.Value) |> Seq.toList

                    let outerState =
                        outer
                        |> List.map (fun (_, binding) -> binding.Id, binding.Available, binding.Retirements)

                    let seen = HashSet<string>(StringComparer.Ordinal)

                    let captureBindings =
                        captures
                        |> Option.defaultValue []
                        |> List.map (fun capture ->
                            match bodyState.Locals.TryGetValue capture.Name.Text with
                            | false, _ ->
                                Error(
                                    diagnostic
                                        "SEM010"
                                        services.Tree
                                        capture.Range
                                        $"unknown binding '{capture.Name.Text}'"
                                )
                            | true, binding when not (seen.Add capture.Name.Text) ->
                                Error(diagnostic "SEM011" services.Tree capture.Range "duplicate closure capture")
                            | true, binding when not binding.Available ->
                                Error(
                                    diagnostic
                                        "SEM117"
                                        services.Tree
                                        capture.Range
                                        $"binding '{capture.Name.Text}' was retired"
                                )
                            | true, _ when capture.Mode = CaptureTake && repeatable ->
                                Error(
                                    diagnostic
                                        "SEM227"
                                        services.Tree
                                        capture.Range
                                        $"{owner} repeatable callback cannot take its environment"
                                )
                            | true, _ when capture.Mode = CaptureChange && not allowedChangeCapture ->
                                Error(
                                    diagnostic
                                        "SEM227"
                                        services.Tree
                                        capture.Range
                                        $"{owner} func callable cannot change its environment"
                                )
                            | true, binding when capture.Mode = CaptureChange && not binding.Mutable ->
                                Error(
                                    diagnostic
                                        "SEM119"
                                        services.Tree
                                        capture.Range
                                        "change capture requires a mutable binding"
                                )
                            | true, binding when capture.Mode = CaptureCopy && not (isCopy Set.empty binding.Type) ->
                                Error(
                                    diagnostic
                                        "SEM227"
                                        services.Tree
                                        capture.Range
                                        "copy capture requires a proven-Copy value"
                                )
                            | true, binding -> Ok(capture, binding))

                    let duplicateParameter =
                        closureParameterBindings
                        |> List.choose id
                        |> List.tryFind (fun (closureParameter, _, _) -> not (seen.Add closureParameter.Name.Text))

                    match captureBindings |> List.tryFind Result.isError, duplicateParameter with
                    | Some(Error problem), _ -> Error problem
                    | _, Some(closureParameter, _, _) ->
                        Error(diagnostic "SEM011" services.Tree closureParameter.Range "duplicate closure binding")
                    | _ ->
                        let captureBindings =
                            captureBindings
                            |> List.choose (function
                                | Ok value -> Some value
                                | _ -> None)

                        let parameters = ResizeArray<BoundParameter>()
                        let arguments = ResizeArray<BoundExpression>()
                        let authorityFacts = ResizeArray<ClosureAuthorityFact>()

                        let takenCaptures =
                            ResizeArray(
                                captureBindings
                                |> List.choose (fun (capture, binding) ->
                                    if capture.Mode = CaptureTake then Some binding else None)
                            )

                        captureBindings
                        |> List.iteri (fun index (capture, outerBinding) ->
                            let mode =
                                match capture.Mode with
                                | CaptureLook -> Look
                                | CaptureChange -> Change
                                | CaptureTake
                                | CaptureCopy -> Take

                            let localId, next = SemanticContext.addLocal bodyState.Context
                            bodyState.Context <- next

                            bodyState.Locals[capture.Name.Text] <-
                                { Id = localId
                                  Type = outerBinding.Type
                                  Mutable = capture.Mode = CaptureChange
                                  Available = true
                                  Retirements = 0
                                  NoopEvidence = None
                                  CallableEnvironmentObligation = false }

                            parameters.Add
                                { LocalId = localId
                                  Name = capture.Name.Text
                                  Role = Ordinary
                                  Mode = mode
                                  Type = outerBinding.Type
                                  Origin = capture.Range }

                            authorityFacts.Add
                                { Closure = closureRange
                                  Role = ClosureCapture
                                  Name = capture.Name.Text
                                  Mode = mode
                                  NormalizedMode = mode
                                  Snapshot = capture.Mode = CaptureCopy
                                  Source = SourceAnnotation
                                  Witness = capture.Range
                                  Nested = false
                                  Retires = capture.Mode = CaptureTake
                                  TransfersCleanup =
                                    capture.Mode = CaptureTake
                                    && Map.containsKey outerBinding.Id bodyState.ArmedUses }

                            arguments.Add
                                { Kind =
                                    BoundPass(
                                        index,
                                        mode,
                                        capture.Mode = CaptureTake,
                                        (if capture.Mode = CaptureTake then
                                             Map.tryFind outerBinding.Id bodyState.ArmedUses
                                         else
                                             None),
                                        { Kind = BoundLocal outerBinding.Id
                                          Type = outerBinding.Type
                                          Origin = capture.Range }
                                    )
                                  Type = outerBinding.Type
                                  Origin = capture.Range })

                        let payloads =
                            closureParameterBindings
                            |> List.choose id
                            |> List.map (fun (closureParameter, parameterMode, parameterType) ->
                                let payloadLocal, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next

                                bodyState.Locals[closureParameter.Name.Text] <-
                                    { Id = payloadLocal
                                      Type = parameterType
                                      Mutable = parameterMode = Change
                                      Available = true
                                      Retirements = 0
                                      NoopEvidence = None
                                      CallableEnvironmentObligation = false }

                                closureParameter, parameterMode, parameterType, payloadLocal)

                        let previousFailureType = bodyState.AmbientFailureType
                        let previousCapturedStates = bodyState.CapturedStates
                        let previousCaptureFailure = bodyState.CaptureFailure
                        let previousExpected = bodyState.ExpectedType
                        let previousResultType = bodyState.BodyResultType
                        let previousInferredReturnTypes = bodyState.InferredReturnTypes
                        let previousParameters = bodyState.BodyParameters
                        let previousLookParameters = bodyState.LookParameters
                        let previousIsCleanup = bodyState.BodyIsCleanup
                        let previousDeferredLocals = bodyState.DeferredLocals
                        let previousPatternOwners = bodyState.PatternOwners
                        let previousCapturedPatternOwners = bodyState.CapturedPatternOwners
                        let previousPatternSubjects = bodyState.RepresentedPatternSubjects
                        let previousLoopOuterLocals = bodyState.LoopOuterLocals
                        let previousScopeDepth = bodyState.OwnerScopeDepth
                        let outerUses = bodyState.ArmedUses
                        bodyState.CapturedStates <- None
                        bodyState.AmbientFailureType <- expectedFailureType
                        bodyState.CaptureFailure <- inferFailureType

                        bodyState.BodyResultType <-
                            expectedResultType
                            |> Option.defaultValue (
                                match bodySyntax with
                                | ClosureBlockBody _ -> builtins.Unit
                                | ClosureExpressionBody _ -> previousResultType
                            )

                        bodyState.InferredReturnTypes <- None
                        bodyState.BodyIsCleanup <- false

                        bodyState.BodyParameters <-
                            [ yield! parameters
                              for parameter, mode, type', local in payloads do
                                  yield
                                      { LocalId = local
                                        Name = parameter.Name.Text
                                        Role = Ordinary
                                        Mode = mode
                                        Type = type'
                                        Origin = parameter.Range } ]

                        bodyState.LookParameters <-
                            Set.union bodyState.LookParameters (borrowedLookParameters bodyState.BodyParameters)

                        bodyState.DeferredLocals <- Set.empty
                        bodyState.PatternOwners <- Set.empty
                        bodyState.CapturedPatternOwners <- Set.empty
                        bodyState.RepresentedPatternSubjects <- Set.empty
                        bodyState.LoopOuterLocals <- []
                        bodyState.OwnerScopeDepth <- 0
                        // Caller cleanups transfer at construction, never inside the generated body.
                        bodyState.ArmedUses <- Map.empty

                        let bindExpressionBody bodySyntax =
                            match expectedResultType with
                            | Some resultType ->
                                match bodySyntax with
                                | PassingExpression(Take, _, _) -> bindTransfer resultType bodySyntax
                                | _ -> bindExpected resultType bindExpression bodySyntax
                            | None ->
                                let bind value =
                                    if inferFailureType then
                                        bindCaptured (bindWithoutExpected bindExpression) value |> fst
                                    else
                                        bindWithoutExpected bindExpression value

                                match bodySyntax with
                                | PassingExpression(Take, operand, _) ->
                                    bind operand
                                    |> Result.bind (fun value ->
                                        bindOrdinaryTransfer value.Type (Some value) bodySyntax)
                                | _ -> bind bodySyntax

                        let body =
                            match bodySyntax with
                            | ClosureExpressionBody expression ->
                                bindExpressionBody expression
                                |> Result.map (fun value ->
                                    value.Type, [ BoundExpressionStatement(value, closureRange) ])
                            | ClosureBlockBody statements ->
                                let beforeErrors = bodyState.Errors.Count
                                bodyState.ExpectedType <- None
                                // Declared bodies also check every syntactic return, including dead suffixes.
                                let witnesses = ResizeArray<TypeId>()

                                if expectedResultType.IsNone then
                                    bodyState.InferredReturnTypes <- Some witnesses

                                let statements = bindStatements 0 statements

                                let resultType =
                                    match expectedResultType with
                                    | Some resultType -> Some resultType
                                    | None ->
                                        if not (sequenceDiverges statements) && witnesses.Count = 0 then
                                            witnesses.Add builtins.Unit

                                        match witnesses |> Seq.distinct |> Seq.toList with
                                        | [ resultType ] -> Some resultType
                                        | [] ->
                                            bodyState.Errors.Add(
                                                diagnostic
                                                    "SEM227"
                                                    services.Tree
                                                    closureRange
                                                    "block callback requires a result witness or an expected result contract"
                                            )

                                            None
                                        | _ ->
                                            bodyState.Errors.Add(
                                                diagnostic
                                                    "SEM026"
                                                    services.Tree
                                                    closureRange
                                                    "callback return values have different types"
                                            )

                                            None

                                match resultType with
                                | Some resultType ->
                                    let statements = completeBodyStatements owner resultType closureRange statements

                                    if bodyState.Errors.Count > beforeErrors then
                                        Error bodyState.Errors[beforeErrors]
                                    else
                                        Ok(resultType, statements)
                                | None -> Error bodyState.Errors[beforeErrors]

                        bodyState.AmbientFailureType <- previousFailureType
                        bodyState.CapturedStates <- previousCapturedStates
                        bodyState.CaptureFailure <- previousCaptureFailure
                        bodyState.ExpectedType <- previousExpected
                        bodyState.BodyResultType <- previousResultType
                        bodyState.InferredReturnTypes <- previousInferredReturnTypes
                        bodyState.BodyParameters <- previousParameters
                        bodyState.LookParameters <- previousLookParameters
                        bodyState.BodyIsCleanup <- previousIsCleanup
                        bodyState.DeferredLocals <- previousDeferredLocals
                        bodyState.PatternOwners <- previousPatternOwners
                        bodyState.CapturedPatternOwners <- previousCapturedPatternOwners
                        bodyState.RepresentedPatternSubjects <- previousPatternSubjects
                        bodyState.LoopOuterLocals <- previousLoopOuterLocals
                        bodyState.OwnerScopeDepth <- previousScopeDepth
                        bodyState.ArmedUses <- outerUses

                        outerState
                        |> List.iter (fun (localId, available, retirements) ->
                            outer
                            |> List.find (fun (_, binding) -> binding.Id = localId)
                            |> snd
                            |> fun binding ->
                                binding.Available <- available
                                binding.Retirements <- retirements)

                        bodyState.Locals.Clear()
                        outer |> List.iter bodyState.Locals.Add

                        let inferCaptures (resultType, statements) =
                            let outerById =
                                outer
                                |> List.map (fun (name, binding) -> binding.Id, (name, binding))
                                |> Map.ofList

                            let modes = Dictionary<LocalId, PassingMode>()
                            let changes = HashSet<LocalId>()
                            let witnesses = Dictionary<LocalId, TextRange * bool>()

                            let mutable nestedDemand = false

                            let capture local mode witness =
                                if outerById.ContainsKey local then
                                    if mode = Change then
                                        changes.Add local |> ignore

                                    match modes.TryGetValue local with
                                    | true, previous when previous = mode -> ()
                                    | true, Take -> ()
                                    | true, Change when mode <> Take -> ()
                                    | _ ->
                                        modes[local] <- mode
                                        witnesses[local] <- witness, nestedDemand

                            let rec captureRoot mode witness (expression: BoundExpression) =
                                match expression.Kind with
                                | BoundLocal local -> capture local mode witness
                                | BoundField(receiver, _) -> captureRoot mode witness receiver
                                | _ -> ()

                            let rec visit (expression: BoundExpression) =
                                let many values = values |> List.iter visit

                                match expression.Kind with
                                | BoundLocal local -> capture local Look expression.Origin
                                | BoundTransfer(retires, _, { Kind = BoundLocal local }) ->
                                    capture local (if retires then Take else Look) expression.Origin
                                | BoundPass(_, mode, retires, _, { Kind = BoundLocal local }) ->
                                    capture
                                        local
                                        (if retires then Take
                                         else if mode = Change then Change
                                         else Look)
                                        expression.Origin
                                | BoundPass(_, Change, _, _, value) ->
                                    captureRoot Change expression.Origin value
                                    visit value
                                | BoundTransfer(true, _, value)
                                | BoundPass(_, Take, true, _, value) ->
                                    captureRoot Take expression.Origin value
                                    visit value
                                | BoundUnary((BoundFixedArrayAsMutableSpan | BoundBoxGetMut | BoundMutableSpanMut | BoundSpanNext | BoundMutableSpanNext | BoundListAsMutableSpan | BoundOwnedArrayAsPointer | BoundListNext | BoundSmallListClear | BoundSmallListAsMutableSpan),
                                             value) ->
                                    captureRoot Change expression.Origin value
                                    visit value
                                | BoundTransfer(_, _, value)
                                | BoundPass(_, _, _, _, value)
                                | BoundOpaquePack(_, value)
                                | BoundErasedPack(_, _, value)
                                | BoundUnary(_, value)
                                | BoundField(value, _)
                                | BoundIs(value, _, _, _) -> visit value
                                | BoundCall(target, _, _, values) when bodyState.NestedTargets.Contains target ->
                                    let previous = nestedDemand
                                    nestedDemand <- true
                                    many values
                                    nestedDemand <- previous
                                | BoundCall(_, _, _, values)
                                | BoundBoxCreate(_, _, values)
                                | BoundInterfaceCall(_, _, _, _, _, values, _)
                                | BoundAtomicOperation(_, _, values)
                                | BoundSumCase(_, _, values)
                                | BoundFixedArray values -> many values
                                | BoundCallableCall(callable, _, _, values) ->
                                    visit callable
                                    many values
                                | BoundClosedThunk(_, captures, _, _) ->
                                    let previous = nestedDemand
                                    nestedDemand <- true
                                    captures |> List.iter (snd >> visit)
                                    nestedDemand <- previous
                                | BoundListReserve(receiver, capacity, _) ->
                                    captureRoot Change expression.Origin receiver
                                    visit receiver
                                    visit capacity
                                | BoundListAdd(_, receiver, value, _, _, _, _)
                                | BoundBinary(receiver,
                                              (BoundFixedArrayGetMutChecked | BoundMutableSpanGetMutChecked | BoundSmallListRemove | BoundSmallListDrain | BoundListAddReserved | BoundScopeSpawn _ | BoundStructuredChildStart _),
                                              value) ->
                                    captureRoot Change expression.Origin receiver
                                    visit receiver
                                    visit value
                                | BoundBinary(receiver, _, value) ->
                                    visit receiver
                                    visit value
                                | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                    captureRoot Change expression.Origin receiver
                                    visit receiver
                                    visit index
                                    visit value
                                | BoundProduct(_, fields) -> fields |> List.iter (snd >> visit)
                                | BoundFixedArrayRepeat(value, _) -> visit value
                                | BoundMatch(subject, _, arms, _) ->
                                    visit subject

                                    arms
                                    |> List.iter (fun arm ->
                                        arm.Condition |> Option.iter visit
                                        visit arm.Value)
                                | BoundFail(_, value, _, _)
                                | BoundAttempt(value, _, _, _, _)
                                | BoundTryResult(value, _, _, _, _, _, _, _)
                                | BoundAwait(_, value) -> visit value
                                | BoundCatch(value, _, handler, _) ->
                                    visit value
                                    visit handler
                                | _ -> ()

                            let rec visitStatement statement =
                                match statement with
                                | BoundAssignment(local, value, range) ->
                                    capture local Change range
                                    visit value
                                | BoundFieldAssignment(target, value, range) ->
                                    captureRoot Change range target
                                    visit target
                                    visit value
                                | BoundLocalDeclaration(_, _, value, _)
                                | BoundExpressionStatement(value, _)
                                | BoundReturn(_, value, _)
                                | BoundUse(_, _, _, value, _) -> visit value
                                | BoundIf(condition, whenTrue, whenFalse, _) ->
                                    visit condition
                                    List.iter visitStatement whenTrue
                                    List.iter visitStatement whenFalse
                                | BoundWhile(condition, body, _) ->
                                    visit condition
                                    List.iter visitStatement body
                                | BoundLoop(body, _)
                                | BoundBlock(body, _)
                                | BoundAwaitFor(body, _) -> List.iter visitStatement body
                                | BoundDefer(_, _, captures, range) ->
                                    for local, mode, _, _ in captures do
                                        capture local mode range
                                | BoundBreak _
                                | BoundContinue _ -> ()

                            List.iter visitStatement statements

                            match
                                modes
                                |> Seq.tryFind (fun pair ->
                                    captures.IsSome
                                    || (pair.Value = Take && (repeatable || changes.Contains pair.Key))
                                    || (pair.Value = Change && not allowedChangeCapture))
                            with
                            | Some pair ->
                                let name, _ = outerById[pair.Key]

                                Error(
                                    diagnostic
                                        "SEM015"
                                        services.Tree
                                        closureRange
                                        (if captures.IsSome then
                                             $"binding '{name}' is not in the explicit capture list"
                                         else if pair.Value = Take then
                                             if repeatable then
                                                 $"{owner} repeatable callback cannot take its environment"
                                             else
                                                 $"binding '{name}' cannot require both Change and Take capture authority"
                                         else
                                             $"{owner} func callable cannot change its environment")
                                )
                            | None ->
                                let replacements = ResizeArray<LocalId * LocalId>()

                                modes
                                |> Seq.sortBy (fun pair -> LocalId.value pair.Key)
                                |> Seq.iter (fun pair ->
                                    let name, binding = outerById[pair.Key]
                                    let localId, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next
                                    replacements.Add(pair.Key, localId)

                                    if pair.Value = Take then
                                        takenCaptures.Add binding

                                    let witness, nested = witnesses[pair.Key]

                                    authorityFacts.Add
                                        { Closure = closureRange
                                          Role = ClosureCapture
                                          Name = name
                                          Mode = pair.Value
                                          NormalizedMode = pair.Value
                                          Snapshot = false
                                          Source = BodyDemand
                                          Witness = witness
                                          Nested = nested
                                          Retires = pair.Value = Take
                                          TransfersCleanup = pair.Value = Take && Map.containsKey binding.Id outerUses }

                                    parameters.Add
                                        { LocalId = localId
                                          Name = name
                                          Role = Ordinary
                                          Mode = pair.Value
                                          Type = binding.Type
                                          Origin = closureRange }

                                    arguments.Add
                                        { Kind =
                                            BoundPass(
                                                arguments.Count,
                                                pair.Value,
                                                pair.Value = Take,
                                                (if pair.Value = Take then
                                                     Map.tryFind binding.Id outerUses
                                                 else
                                                     None),
                                                { Kind = BoundLocal binding.Id
                                                  Type = binding.Type
                                                  Origin = closureRange }
                                            )
                                          Type = binding.Type
                                          Origin = closureRange })

                                payloads
                                |> List.iter (fun (closureParameter, parameterMode, parameterType, payloadLocal) ->
                                    parameters.Add
                                        { LocalId = payloadLocal
                                          Name = closureParameter.Name.Text
                                          Role = Ordinary
                                          Mode = parameterMode
                                          Type = parameterType
                                          Origin = closureParameter.Range })

                                let replacements = replacements |> Seq.toList |> Map.ofList

                                let local value =
                                    Map.tryFind value replacements |> Option.defaultValue value

                                let rec rewrite (expression: BoundExpression) =
                                    let many values = values |> List.map rewrite

                                    let kind =
                                        match expression.Kind with
                                        | BoundLocal value -> BoundLocal(local value)
                                        | BoundTransfer(retires, cleanup, value) ->
                                            BoundTransfer(retires, cleanup, rewrite value)
                                        | BoundPass(index, mode, retires, cleanup, value) ->
                                            BoundPass(index, mode, retires, cleanup, rewrite value)
                                        | BoundCall(target, failureType, failure, values) ->
                                            BoundCall(target, failureType, failure, many values)
                                        | BoundCallableCall(callable, failureType, failure, values) ->
                                            BoundCallableCall(rewrite callable, failureType, failure, many values)
                                        | BoundClosedThunk(target, captures, resultType, failureType) ->
                                            BoundClosedThunk(
                                                target,
                                                captures |> List.map (fun (field, value) -> field, rewrite value),
                                                resultType,
                                                failureType
                                            )
                                        | BoundBoxCreate(payload, failure, values) ->
                                            BoundBoxCreate(payload, failure, many values)
                                        | BoundListReserve(receiver, capacity, failure) ->
                                            BoundListReserve(rewrite receiver, rewrite capacity, failure)
                                        | BoundListAdd(reserved,
                                                       receiver,
                                                       value,
                                                       rejected,
                                                       valueField,
                                                       errorField,
                                                       failure) ->
                                            BoundListAdd(
                                                reserved,
                                                rewrite receiver,
                                                rewrite value,
                                                rejected,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                        | BoundSmallListSet(receiver,
                                                            index,
                                                            value,
                                                            rejected,
                                                            valueField,
                                                            errorField,
                                                            failure) ->
                                            BoundSmallListSet(
                                                rewrite receiver,
                                                rewrite index,
                                                rewrite value,
                                                rejected,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                        | BoundInterfaceCall(subject,
                                                             interfaceId,
                                                             target,
                                                             failureType,
                                                             failure,
                                                             values,
                                                             interfaceArguments) ->
                                            BoundInterfaceCall(
                                                subject,
                                                interfaceId,
                                                target,
                                                failureType,
                                                failure,
                                                many values,
                                                interfaceArguments
                                            )
                                        | BoundOpaquePack(implementer, value) ->
                                            BoundOpaquePack(implementer, rewrite value)
                                        | BoundErasedPack(implementer, interfaceId, value) ->
                                            BoundErasedPack(implementer, interfaceId, rewrite value)
                                        | BoundUnary(operation, value) -> BoundUnary(operation, rewrite value)
                                        | BoundBinary(left, operation, right) ->
                                            BoundBinary(rewrite left, operation, rewrite right)
                                        | BoundAtomicOperation(operation, plan, values) ->
                                            BoundAtomicOperation(operation, plan, many values)
                                        | BoundProduct(typeId, fields) ->
                                            BoundProduct(
                                                typeId,
                                                fields |> List.map (fun (field, value) -> field, rewrite value)
                                            )
                                        | BoundFixedArray values -> BoundFixedArray(many values)
                                        | BoundFixedArrayRepeat(value, length) ->
                                            BoundFixedArrayRepeat(rewrite value, length)
                                        | BoundField(value, field) -> BoundField(rewrite value, field)
                                        | BoundSumCase(typeId, caseId, values) ->
                                            BoundSumCase(typeId, caseId, many values)
                                        | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                                            BoundMatch(
                                                rewrite subject,
                                                local subjectLocal,
                                                arms
                                                |> List.map (fun arm ->
                                                    { arm with
                                                        Condition = arm.Condition |> Option.map rewrite
                                                        Value = rewrite arm.Value }),
                                                local resultLocal
                                            )
                                        | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                                            BoundIs(rewrite subject, local subjectLocal, pattern, local resultLocal)
                                        | BoundFail(errorLocal, value, failureType, failure) ->
                                            BoundFail(local errorLocal, rewrite value, failureType, failure)
                                        | BoundCatch(value, errorLocal, handler, resultLocal) ->
                                            BoundCatch(
                                                rewrite value,
                                                local errorLocal,
                                                rewrite handler,
                                                local resultLocal
                                            )
                                        | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                                            BoundAttempt(
                                                rewrite value,
                                                okCase,
                                                errorCase,
                                                local resultLocal,
                                                local errorLocal
                                            )
                                        | BoundTryResult(value,
                                                         okCase,
                                                         okField,
                                                         errorCase,
                                                         errorField,
                                                         resultLocal,
                                                         failureType,
                                                         failure) ->
                                            BoundTryResult(
                                                rewrite value,
                                                okCase,
                                                okField,
                                                errorCase,
                                                errorField,
                                                local resultLocal,
                                                failureType,
                                                failure
                                            )
                                        | BoundAwait(site, value) -> BoundAwait(site, rewrite value)
                                        | other -> other

                                    { expression with Kind = kind }

                                Ok(resultType, mapCallbackStatements rewrite local statements)

                        body
                        |> Result.bind inferCaptures
                        |> Result.bind (fun body ->
                            if
                                takenCaptures
                                |> Seq.exists (fun binding -> bodyState.DeferredLocals.Contains binding.Id)
                            then
                                Error(
                                    diagnostic
                                        "SEM155"
                                        services.Tree
                                        closureRange
                                        "closure capture is required by an active defer"
                                )
                            else
                                Ok body)
                        |> Result.bind (fun (resultType, statements) ->
                            takenCaptures
                            |> Seq.iter (fun binding ->
                                binding.Available <- false
                                binding.Retirements <- binding.Retirements + 1
                                bodyState.ArmedUses <- Map.remove binding.Id bodyState.ArmedUses)

                            closureParameterBindings
                            |> List.choose id
                            |> List.iteri (fun index (parameter, mode, _) ->
                                let sourceMode, _, _ = expectedParameters[index]

                                authorityFacts.Add
                                    { Closure = closureRange
                                      Role = ClosureParameter
                                      Name = parameter.Name.Text
                                      Mode = sourceMode
                                      NormalizedMode = mode
                                      Snapshot = false
                                      Source =
                                        if parameter.Mode.IsSome then
                                            SourceAnnotation
                                        else
                                            ExpectedContract
                                      Witness = parameter.Range
                                      Nested = false
                                      Retires = false
                                      TransfersCleanup = false })

                            authorityFacts |> Seq.iter services.RecordClosureAuthority

                            let functionId, bodyId = services.AllocateFunctionBody()
                            let parameters = parameters |> Seq.toList
                            let failures = ResizeArray<TypeId>()

                            mapCallbackStatements
                                (fun value ->
                                    failures.AddRange(capturedFailures value)
                                    value)
                                id
                                statements
                            |> ignore

                            let failures = failures |> Seq.distinct |> Seq.toList

                            let closureFailureType =
                                if inferFailureType then
                                    failures |> List.tryHead
                                else
                                    failures |> List.tryHead |> Option.orElse expectedFailureType

                            if inferFailureType && failures.Length > 1 then
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM128"
                                        services.Tree
                                        closureRange
                                        $"{owner} callback has multiple unhandled failure types"
                                )

                            let rec propagateReturnedFailure (expression: BoundExpression) =
                                let many values =
                                    values |> List.map propagateReturnedFailure

                                let propagate source = closureFailureType = Some source

                                let kind =
                                    match expression.Kind with
                                    | BoundCall(target, failure, Some BoundCapture, arguments) when
                                        failure |> Option.exists propagate
                                        ->
                                        BoundCall(
                                            target,
                                            failure,
                                            Some(BoundPropagate BoundFailureIdentity),
                                            many arguments
                                        )
                                    | BoundCall(target, failure, disposition, arguments) ->
                                        BoundCall(target, failure, disposition, many arguments)
                                    | BoundCallableCall(callable, failure, Some BoundCapture, arguments) when
                                        failure |> Option.exists propagate
                                        ->
                                        BoundCallableCall(
                                            propagateReturnedFailure callable,
                                            failure,
                                            Some(BoundPropagate BoundFailureIdentity),
                                            many arguments
                                        )
                                    | BoundCallableCall(callable, failure, disposition, arguments) ->
                                        BoundCallableCall(
                                            propagateReturnedFailure callable,
                                            failure,
                                            disposition,
                                            many arguments
                                        )
                                    | BoundInterfaceCall(subject,
                                                         interfaceId,
                                                         target,
                                                         failure,
                                                         Some BoundCapture,
                                                         arguments,
                                                         interfaceArguments) when failure |> Option.exists propagate ->
                                        BoundInterfaceCall(
                                            subject,
                                            interfaceId,
                                            target,
                                            failure,
                                            Some(BoundPropagate BoundFailureIdentity),
                                            many arguments,
                                            interfaceArguments
                                        )
                                    | BoundInterfaceCall(subject,
                                                         interfaceId,
                                                         target,
                                                         failure,
                                                         disposition,
                                                         arguments,
                                                         interfaceArguments) ->
                                        BoundInterfaceCall(
                                            subject,
                                            interfaceId,
                                            target,
                                            failure,
                                            disposition,
                                            many arguments,
                                            interfaceArguments
                                        )
                                    | BoundBoxCreate(payload, BoundCapture, arguments) when
                                        propagate builtins.AllocError
                                        ->
                                        BoundBoxCreate(payload, BoundPropagate BoundFailureIdentity, many arguments)
                                    | BoundBoxCreate(payload, failure, arguments) ->
                                        BoundBoxCreate(payload, failure, many arguments)
                                    | BoundListReserve(receiver, additional, BoundCapture) when
                                        propagate builtins.AllocError
                                        ->
                                        BoundListReserve(
                                            propagateReturnedFailure receiver,
                                            propagateReturnedFailure additional,
                                            BoundPropagate BoundFailureIdentity
                                        )
                                    | BoundListReserve(receiver, additional, failure) ->
                                        BoundListReserve(
                                            propagateReturnedFailure receiver,
                                            propagateReturnedFailure additional,
                                            failure
                                        )
                                    | BoundListAdd(reserved, receiver, added, rejected, ok, error, BoundCapture) when
                                        propagate rejected
                                        ->
                                        BoundListAdd(
                                            reserved,
                                            propagateReturnedFailure receiver,
                                            propagateReturnedFailure added,
                                            rejected,
                                            ok,
                                            error,
                                            BoundPropagate BoundFailureIdentity
                                        )
                                    | BoundListAdd(reserved, receiver, added, rejected, ok, error, failure) ->
                                        BoundListAdd(
                                            reserved,
                                            propagateReturnedFailure receiver,
                                            propagateReturnedFailure added,
                                            rejected,
                                            ok,
                                            error,
                                            failure
                                        )
                                    | BoundSmallListSet(receiver, index, added, rejected, ok, error, BoundCapture) when
                                        propagate rejected
                                        ->
                                        BoundSmallListSet(
                                            propagateReturnedFailure receiver,
                                            propagateReturnedFailure index,
                                            propagateReturnedFailure added,
                                            rejected,
                                            ok,
                                            error,
                                            BoundPropagate BoundFailureIdentity
                                        )
                                    | BoundSmallListSet(receiver, index, added, rejected, ok, error, failure) ->
                                        BoundSmallListSet(
                                            propagateReturnedFailure receiver,
                                            propagateReturnedFailure index,
                                            propagateReturnedFailure added,
                                            rejected,
                                            ok,
                                            error,
                                            failure
                                        )
                                    | BoundFail(local, value, failure, BoundCapture) when propagate failure ->
                                        BoundFail(
                                            local,
                                            propagateReturnedFailure value,
                                            failure,
                                            BoundPropagate BoundFailureIdentity
                                        )
                                    | BoundFail(local, value, failure, disposition) ->
                                        BoundFail(local, propagateReturnedFailure value, failure, disposition)
                                    | BoundTryResult(value,
                                                     ok,
                                                     okField,
                                                     error,
                                                     errorField,
                                                     local,
                                                     failure,
                                                     BoundCapture) when propagate failure ->
                                        BoundTryResult(
                                            propagateReturnedFailure value,
                                            ok,
                                            okField,
                                            error,
                                            errorField,
                                            local,
                                            failure,
                                            BoundPropagate BoundFailureIdentity
                                        )
                                    | BoundTryResult(value, ok, okField, error, errorField, local, failure, disposition) ->
                                        BoundTryResult(
                                            propagateReturnedFailure value,
                                            ok,
                                            okField,
                                            error,
                                            errorField,
                                            local,
                                            failure,
                                            disposition
                                        )
                                    | BoundTransfer(retires, cleanup, value) ->
                                        BoundTransfer(retires, cleanup, propagateReturnedFailure value)
                                    | BoundPass(index, mode, retires, cleanup, value) ->
                                        BoundPass(index, mode, retires, cleanup, propagateReturnedFailure value)
                                    | BoundOpaquePack(typeId, value) ->
                                        BoundOpaquePack(typeId, propagateReturnedFailure value)
                                    | BoundErasedPack(typeId, interfaceId, value) ->
                                        BoundErasedPack(typeId, interfaceId, propagateReturnedFailure value)
                                    | BoundUnary(operation, value) ->
                                        BoundUnary(operation, propagateReturnedFailure value)
                                    | BoundBinary(left, operation, right) ->
                                        BoundBinary(
                                            propagateReturnedFailure left,
                                            operation,
                                            propagateReturnedFailure right
                                        )
                                    | BoundAtomicOperation(operation, plan, arguments) ->
                                        BoundAtomicOperation(operation, plan, many arguments)
                                    | BoundProduct(typeId, fields) ->
                                        BoundProduct(
                                            typeId,
                                            fields
                                            |> List.map (fun (field, value) -> field, propagateReturnedFailure value)
                                        )
                                    | BoundFixedArray values -> BoundFixedArray(many values)
                                    | BoundFixedArrayRepeat(value, count) ->
                                        BoundFixedArrayRepeat(propagateReturnedFailure value, count)
                                    | BoundField(value, field) -> BoundField(propagateReturnedFailure value, field)
                                    | BoundSumCase(typeId, caseId, arguments) ->
                                        BoundSumCase(typeId, caseId, many arguments)
                                    | BoundMatch(subject, local, arms, result) ->
                                        BoundMatch(
                                            propagateReturnedFailure subject,
                                            local,
                                            arms
                                            |> List.map (fun arm ->
                                                { arm with
                                                    Condition = arm.Condition |> Option.map propagateReturnedFailure
                                                    Value = propagateReturnedFailure arm.Value }),
                                            result
                                        )
                                    | BoundIs(subject, local, pattern, result) ->
                                        BoundIs(propagateReturnedFailure subject, local, pattern, result)
                                    | BoundCatch(value, local, handler, result) ->
                                        BoundCatch(value, local, propagateReturnedFailure handler, result)
                                    | BoundAwait(site, value) -> BoundAwait(site, propagateReturnedFailure value)
                                    | BoundAttempt _
                                    | BoundClosedThunk _ -> expression.Kind
                                    | other -> other

                                { expression with Kind = kind }

                            let statements = mapCallbackStatements propagateReturnedFailure id statements

                            let statements =
                                match bodySyntax, statements with
                                | ClosureExpressionBody _, [ BoundExpressionStatement(value, origin) ] ->
                                    let returnLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next
                                    [ BoundReturn(returnLocal, value, origin) ]
                                | ClosureBlockBody _, _ -> statements
                                | _ -> invalidOp "expression callback lost its single bound value"

                            let thunk =
                                { FunctionId = functionId
                                  BodyId = bodyId
                                  Name = $"closure_at_{closureRange.Start}"
                                  Exported = false
                                  CExported = false
                                  UnsafeCallerObligation = false
                                  ConcurrencyPrimitive = None
                                  RuntimeLinkRole = None
                                  CompilerPrimitive = None
                                  OwnerTypeId = None
                                  ConformanceId = None
                                  HasReceiver = false
                                  IsCleanup = false
                                  Pure = false
                                  NoAlloc = false
                                  NonBlocking =
                                    requiredEffects
                                    |> Option.map (fun facts -> facts.Blocking = BlockingPolicy.NonBlocking)
                                    |> Option.defaultValue requireNonBlocking
                                  Effects = requiredEffects |> Option.map _.Domains |> Option.defaultValue Set.empty
                                  Blocking =
                                    requiredEffects
                                    |> Option.map _.Blocking
                                    |> Option.defaultWith (fun () ->
                                        if requireNonBlocking then
                                            BlockingPolicy.NonBlocking
                                        else
                                            BlockingUnknown)
                                  ActualExecution = Direct
                                  PublishedExecution = Direct
                                  EntersRuntimeHost = false
                                  Relations = RelationDescriptor.independent
                                  AccessSummary = AccessSummary.independent
                                  Parameters = parameters
                                  TakeFailureDispositions = []
                                  ResultType = resultType
                                  FailureType = closureFailureType
                                  Body =
                                    { ResultType = resultType
                                      FailureType = closureFailureType
                                      Parameters = parameters
                                      Statements = statements }
                                  Origin = closureRange }

                            let thunkHeader =
                                { header with
                                    FunctionId = functionId
                                    BodyId = bodyId
                                    Name = $"closure_at_{closureRange.Start}"
                                    Exported = false
                                    OwnerTypeId = None
                                    ConformanceId = None
                                    GenerativeParameter = None
                                    HasReceiver = false
                                    IsCleanup = false
                                    ParameterNames = parameters |> List.map _.Name
                                    ParameterRoles = parameters |> List.map _.Role
                                    ParameterModes = parameters |> List.map _.Mode
                                    ParameterTypes = parameters |> List.map _.Type
                                    ResultType = resultType
                                    FailureType = closureFailureType
                                    DeclaredEffects =
                                        { Domains =
                                            requiredEffects |> Option.map _.Domains |> Option.defaultValue Set.empty
                                          DomainsSpecified = requiredEffects.IsSome
                                          Blocking =
                                            requiredEffects
                                            |> Option.map _.Blocking
                                            |> Option.orElseWith (fun () ->
                                                if requireNonBlocking then
                                                    Some BlockingPolicy.NonBlocking
                                                else
                                                    None) }
                                    ExecutionCeiling = Inferred }

                            bodyState.DeferredThunks.Add(thunk, header.GenericParameters, thunkHeader)
                            bodyState.NestedTargets.Add thunk.FunctionId |> ignore

                            if closeEnvironment then
                                let captures =
                                    parameters
                                    |> List.take arguments.Count
                                    |> List.map (fun parameter -> parameter.Mode, parameter.Type, parameter.Origin)

                                if
                                    bodyState.ActiveGenerativeDomains
                                    |> Seq.exists (fun domain ->
                                        captures
                                        |> List.exists (fun (_, captureType, _) ->
                                            services.ContainsTypeIdentity domain captureType))
                                then
                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM309"
                                            services.Tree
                                            closureRange
                                            "generative domain cannot escape in a captured callable environment"
                                    )

                                let environmentType, fields =
                                    services.AllocateClosureEnvironment closureRange header.GenericParameters captures

                                Ok
                                    { Kind =
                                        BoundClosedThunk(
                                            functionId,
                                            List.zip fields (arguments |> Seq.toList),
                                            resultType,
                                            closureFailureType
                                        )
                                      Type = environmentType
                                      Origin = closureRange }
                            else
                                Ok
                                    { Kind = BoundCall(functionId, closureFailureType, None, arguments |> Seq.toList)
                                      Type = resultType
                                      Origin = closureRange })
                else
                    Error(diagnostic "SEM227" services.Tree closureRange $"{owner} callback has an invalid parameter")
            | [ consumer ] ->
                services.ResolveFunctionExpression (bodyConstantScope bodyState) consumer
                |> Result.bind (fun target ->
                    let effects = bindEffectNames target.Syntax.Effects

                    let targetEffects =
                        { Domains = target.DeclaredEffects.Domains
                          Blocking = target.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown }

                    match expectedResultType with
                    | Some resultType when
                        target.OwnerTypeId.IsNone
                        && target.GenericParameters.IsEmpty
                        && target.ParameterRoles = List.replicate expectedParameters.Length Ordinary
                        && target.ParameterModes = (expectedParameters |> List.map (fun (mode, _, _) -> mode))
                        && target.ParameterTypes = (expectedParameters |> List.map (fun (_, _, typeId) -> typeId))
                        && target.ResultType = resultType
                        && target.FailureType = expectedFailureType
                        && (not requireNonBlocking || effects.Contains "nonblocking")
                        && (requiredEffects
                            |> Option.forall (fun required -> EffectFacts.within required targetEffects))
                        && (not requireSafe || (effects.Contains "no_panic" && effects.Contains "no_trap"))
                        ->
                        Ok
                            { Kind = BoundCall(target.FunctionId, None, None, [])
                              Type = resultType
                              Origin = range }
                    | _ ->
                        Error(
                            diagnostic
                                "SEM227"
                                services.Tree
                                range
                                $"{owner} callback has an invalid signature or effects"
                        ))
            | _ -> Error(diagnostic "SEM018" services.Tree range $"{owner} expects one callback")

        and bindSmallListDrain range payloadType receiver arguments =
            bindRepeatedCallback
                range
                "SmallList.Drain"
                [ Take, Take, payloadType ]
                (Some builtins.Unit)
                None
                false
                false
                true
                true
                false
                None
                true
                arguments
            |> Result.map (fun callback ->
                { Kind = BoundBinary(receiver, BoundSmallListDrain, callback)
                  Type = builtins.Unit
                  Origin = range })

        and bindCondition syntax : Result<BoundExpression, Diagnostic> =
            let range = expressionRange syntax

            match syntax with
            | BinaryExpression(leftSyntax, (And | Or as operation), rightSyntax, _) ->
                let outer = localNames ()

                bindCondition leftSyntax
                |> Result.bind (fun left ->
                    let initial = availability outer
                    let initialUses = bodyState.ArmedUses
                    let previousOwners = bodyState.PatternOwners

                    let introduced () =
                        bodyState.Locals
                        |> Seq.choose (fun (KeyValue(name, local)) ->
                            if outer.Contains name then None else Some local.Id)
                        |> Set.ofSeq

                    let leftOwners = introduced ()
                    bodyState.PatternOwners <- Set.union bodyState.PatternOwners leftOwners

                    if operation = Or then
                        validatePatternOwners leftOwners None range
                        restoreLocals outer

                    let right = bindCondition rightSyntax

                    if operation = Or || Result.isError right then
                        validatePatternOwners (introduced ()) None range
                        restoreLocals outer

                    if operation = And then
                        match right with
                        | Ok value when not (conditionCanReturn false value) -> ()
                        | _ -> validatePatternOwners leftOwners None range

                    bodyState.PatternOwners <- previousOwners

                    right
                    |> Result.bind (fun right ->
                        if expressionDiverges right then
                            restoreAvailability initial
                            bodyState.ArmedUses <- initialUses
                        else
                            if
                                bodyState.ArmedUses <> initialUses
                                || (initial
                                    |> Map.exists (fun name available ->
                                        available <> bodyState.Locals[name].Available
                                        && requiresConsistentOwnership bodyState.Locals[name]))
                            then
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM169"
                                        services.Tree
                                        range
                                        "resource ownership differs across short-circuit join"
                                )

                            initial
                            |> Map.iter (fun name available ->
                                bodyState.Locals[name].Available <- available && bodyState.Locals[name].Available)

                        if left.Type <> builtins.Bool || right.Type <> builtins.Bool then
                            Error(diagnostic "SEM021" services.Tree range "condition must be bool")
                        else
                            Ok
                                { Kind = BoundBinary(left, (if operation = And then BoundAnd else BoundOr), right)
                                  Type = builtins.Bool
                                  Origin = range }))
            | UnaryExpression(Not, operand, _) ->
                let before = localNames ()
                let bound = bindCondition operand

                let introduced =
                    bodyState.Locals
                    |> Seq.choose (fun (KeyValue(name, local)) -> if before.Contains name then None else Some local.Id)
                    |> Set.ofSeq

                validatePatternOwners introduced None range
                restoreLocals before

                bound
                |> Result.bind (fun operand ->
                    if operand.Type <> builtins.Bool then
                        Error(diagnostic "SEM016" services.Tree range "logical negation requires bool")
                    else
                        Ok
                            { Kind = BoundUnary(BoundNot, operand)
                              Type = builtins.Bool
                              Origin = range })
            | IsExpression(subjectSyntax, patternSyntax, _) ->
                bindWithoutExpected bindExpression subjectSyntax
                |> Result.bind (fun subject ->
                    if isNonCopyViewField subject then
                        Error(
                            diagnostic "SEM206" services.Tree range "non-Copy View field cannot bind an owning pattern"
                        )
                    elif isBox subject.Type then
                        Error(diagnostic "SEM153" services.Tree range "Box pattern subject requires owner provenance")
                    else
                        bindPattern subject.Type true patternSyntax
                        |> Result.map (fun pattern ->
                            let subjectLocal, next = SemanticContext.addLocal bodyState.Context
                            bodyState.Context <- next
                            let resultLocal, next = SemanticContext.addLocal bodyState.Context
                            bodyState.Context <- next

                            { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                              Type = builtins.Bool
                              Origin = range }))
            | _ -> bindExpected builtins.Bool bindExpression syntax |> Result.map readCopyView

        and bindExpression (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
            let result =
                match tryBindConstant services bodyState syntax with
                | Some result -> result
                | None ->
                    match syntax with
                    | BinaryExpression(left, operator, right, range) when operator <> And && operator <> Or ->
                        bindBinary range left operator right
                    | _ -> bindExpressionCore syntax

            match result with
            | Ok expression ->
                match expression.Kind with
                | BoundCall(target, _, _, _)
                | BoundInterfaceCall(_, _, target, _, _, _, _) ->
                    patternOwnerDiagnostics bodyState.PatternOwners None expression.Origin
                    |> Seq.iter (fun problem -> services.RecordPatternCall(target, problem))
                | BoundCallableCall(callable, _, _, _) when
                    tryDefinition callable.Type
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | CallableType contract -> not contract.NoPanic
                        | _ -> false)
                    ->
                    validatePatternOwners bodyState.PatternOwners None expression.Origin
                | BoundBinary(_,
                              (BoundAdd | BoundSubtract | BoundMultiply | BoundDivide | BoundRemainder | BoundSpanPrefix | BoundMutableSpanSplitAt | BoundFixedArrayIndex | BoundListAddReserved),
                              _)
                | BoundUnary((BoundNegate | BoundSharedRetain | BoundSharedDowngrade | BoundWeakUpgrade), _)
                | BoundListAdd(false, _, _, _, _, _, _) ->
                    validatePatternOwners bodyState.PatternOwners None expression.Origin
                | _ -> ()
            | Error _ -> ()

            match result, bodyState.CapturedStates with
            | Ok expression, Some states ->
                match expression.Kind with
                | BoundCall(_, _, Some BoundCapture, _)
                | BoundCallableCall(_, _, Some BoundCapture, _)
                | BoundInterfaceCall(_, _, _, _, Some BoundCapture, _, _)
                | BoundBoxCreate(_, BoundCapture, _)
                | BoundListReserve(_, _, BoundCapture)
                | BoundListAdd(_, _, _, _, _, _, BoundCapture)
                | BoundSmallListSet(_, _, _, _, _, _, BoundCapture)
                | BoundFail(_, _, _, BoundCapture)
                | BoundTryResult(_, _, _, _, _, _, _, BoundCapture) ->
                    validatePatternOwners
                        (Set.difference bodyState.PatternOwners bodyState.CapturedPatternOwners)
                        None
                        expression.Origin

                    states.Add(availability (localNames ()), bodyState.ArmedUses)
                | _ -> ()
            | _ -> ()

            result

        and bindBinary range (leftSyntax: ExpressionSyntax) operator (rightSyntax: ExpressionSyntax) =
            let isInteger typeId =
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize

            let integerValueType typeId =
                if isInteger typeId then
                    Some typeId
                else
                    match tryDefinition typeId with
                    | Some { Kind = ViewType payload } when isCopy Set.empty payload && isInteger payload ->
                        Some payload
                    | _ -> None

            let left, right =
                match bodyState.ExpectedType with
                | Some expected when isInteger expected ->
                    bindExpected expected bindExpression leftSyntax, bindExpected expected bindExpression rightSyntax
                | _ ->
                    match leftSyntax with
                    | IntegerExpression _ ->
                        let right = bindWithoutExpected bindExpression rightSyntax

                        match right with
                        | Ok value ->
                            match integerValueType value.Type with
                            | Some typeId -> bindExpected typeId bindExpression leftSyntax, right
                            | None -> bindWithoutExpected bindExpression leftSyntax, right
                        | _ -> bindWithoutExpected bindExpression leftSyntax, right
                    | _ ->
                        let left = bindWithoutExpected bindExpression leftSyntax

                        match left with
                        | Ok value ->
                            match integerValueType value.Type with
                            | Some typeId -> left, bindExpected typeId bindExpression rightSyntax
                            | None -> left, bindWithoutExpected bindExpression rightSyntax
                        | _ -> left, bindWithoutExpected bindExpression rightSyntax

            let left = left |> Result.map readCopyView
            let right = right |> Result.map readCopyView

            let left, right =
                match left, right with
                | Ok left, Ok right when left.Type <> right.Type ->
                    match left.Kind, right.Kind with
                    | (BoundFail _ | BoundPanic | BoundTrap), _ -> Ok { left with Type = right.Type }, Ok right
                    | _, (BoundFail _ | BoundPanic | BoundTrap) -> Ok left, Ok { right with Type = left.Type }
                    | _ -> Ok left, Ok right
                | _ -> left, right

            match left, right with
            | Ok left, Ok right when left.Type = right.Type ->
                let arithmetic =
                    match operator with
                    | Add -> Some BoundAdd
                    | Subtract -> Some BoundSubtract
                    | Multiply -> Some BoundMultiply
                    | Divide -> Some BoundDivide
                    | Remainder -> Some BoundRemainder
                    | _ -> None

                let comparison =
                    match operator with
                    | EqualTo -> Some BoundEqual
                    | NotEqualTo -> Some BoundNotEqual
                    | LessThan -> Some BoundLess
                    | LessThanOrEqual -> Some BoundLessEqual
                    | GreaterThan -> Some BoundGreater
                    | GreaterThanOrEqual -> Some BoundGreaterEqual
                    | _ -> None

                match arithmetic, comparison with
                | Some operation, _ when isInteger left.Type ->
                    Ok
                        { Kind = BoundBinary(left, operation, right)
                          Type = left.Type
                          Origin = range }
                | _, Some operation when isInteger left.Type || left.Type = builtins.Bool ->
                    Ok
                        { Kind = BoundBinary(left, operation, right)
                          Type = builtins.Bool
                          Origin = range }
                | _, Some operation ->
                    let equality = operation = BoundEqual || operation = BoundNotEqual
                    let protocol = if equality then EqProtocol else OrdProtocol

                    let name =
                        { Kind = Identifier
                          Text = (if equality then "Equals" else "Compare")
                          Range = range }

                    services.ResolveInterfaceMethod (bodyConstantScope bodyState) (Some protocol) left.Type name None
                    |> Result.bind
                        (fun
                            (interfaceId,
                             arguments,
                             functionId,
                             receiver,
                             _,
                             roles,
                             modes,
                             types,
                             resultType,
                             failureType) ->
                            let expectedResult =
                                if equality then
                                    Some builtins.Bool
                                else
                                    Map.tryFind OrderingType services.AuthenticatedTypes

                            if
                                not receiver
                                || roles <> [ Ordinary; Ordinary ]
                                || modes <> [ Look; Look ]
                                || types <> [ left.Type; left.Type ]
                                || Some resultType <> expectedResult
                                || failureType.IsSome
                            then
                                Error(
                                    diagnostic
                                        "SEM013"
                                        services.Tree
                                        range
                                        "comparison requires the canonical Eq or Ord contract"
                                )
                            else
                                let values =
                                    [ left; right ]
                                    |> List.mapi (fun index value ->
                                        { value with
                                            Kind = BoundPass(index, Look, false, None, value) })

                                let call =
                                    { Kind =
                                        BoundInterfaceCall(
                                            left.Type,
                                            interfaceId,
                                            functionId,
                                            None,
                                            None,
                                            values,
                                            arguments
                                        )
                                      Type = resultType
                                      Origin = range }

                                let negate value =
                                    { Kind = BoundUnary(BoundNot, value)
                                      Type = builtins.Bool
                                      Origin = range }

                                if equality then
                                    Ok(if operation = BoundNotEqual then negate call else call)
                                else
                                    let caseName =
                                        if operation = BoundLess || operation = BoundGreaterEqual then
                                            "Less"
                                        else
                                            "Greater"

                                    match
                                        tryDefinition resultType
                                        |> Option.bind (fun definition ->
                                            definition.Cases
                                            |> List.tryFind (fun case' ->
                                                case'.Name = caseName && case'.Fields.IsEmpty))
                                    with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM013"
                                                services.Tree
                                                range
                                                "comparison requires canonical Ordering cases"
                                        )
                                    | Some case' ->
                                        let subjectLocal, next = SemanticContext.addLocal bodyState.Context
                                        bodyState.Context <- next
                                        let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                        bodyState.Context <- next

                                        let test =
                                            { Kind =
                                                BoundIs(
                                                    call,
                                                    subjectLocal,
                                                    BoundCasePattern(resultType, case'.CaseId, []),
                                                    resultLocal
                                                )
                                              Type = builtins.Bool
                                              Origin = range }

                                        Ok(
                                            if operation = BoundLessEqual || operation = BoundGreaterEqual then
                                                negate test
                                            else
                                                test
                                        ))
                | _ -> Error(diagnostic "SEM013" services.Tree range "operator is not defined for these operands")
            | Ok _, Ok _ -> Error(diagnostic "SEM014" services.Tree range "operator operands must have the same type")
            | Error problem, _
            | _, Error problem -> Error problem

        and bindExpressionCore (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
            let range = expressionRange syntax

            let rec mutableSyntax =
                function
                | NameExpression name when bodyState.Locals.ContainsKey name.Text -> bodyState.Locals[name.Text].Mutable
                | MemberExpression(receiver, Some _, _) -> mutableSyntax receiver
                | _ -> false

            let bindSumCase (definition: SemanticTypeDefinition) (caseName: Token) (arguments: ExpressionSyntax list) =
                match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                | None ->
                    Error(
                        diagnostic
                            "SEM056"
                            services.Tree
                            caseName.Range
                            $"unknown case '{caseName.Text}' on '{definition.Name}'"
                    )
                | Some case when case.Fields.Length <> arguments.Length ->
                    Error(
                        diagnostic
                            "SEM057"
                            services.Tree
                            range
                            $"case '{case.Name}' expects {case.Fields.Length} arguments, found {arguments.Length}"
                    )
                | Some case ->
                    let values =
                        List.zip case.Fields arguments
                        |> List.map (fun (field, argument) -> bindTransfer field.Type argument)

                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        let values =
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)

                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    services.Tree
                                    range
                                    "owning aggregate transfer must follow every operation that can exit"
                            )
                        else
                            match
                                List.zip case.Fields values
                                |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                            with
                            | Some(field, _) ->
                                Error(
                                    diagnostic "SEM058" services.Tree range $"payload '{field.Name}' has the wrong type"
                                )
                            | None ->
                                Ok
                                    { Kind = BoundSumCase(definition.TypeId, case.CaseId, values)
                                      Type = definition.TypeId
                                      Origin = range }

            let bindEmptyCaseType typeId (caseName: Token) =
                match tryDefinition typeId with
                | None -> Error(diagnostic "SEM055" services.Tree range "case selection requires a sum type")
                | Some definition ->
                    match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                    | Some case when case.Fields.IsEmpty ->
                        Ok
                            { Kind = BoundSumCase(definition.TypeId, case.CaseId, [])
                              Type = definition.TypeId
                              Origin = range }
                    | Some case ->
                        Error(diagnostic "SEM060" services.Tree range $"case '{case.Name}' requires payload arguments")
                    | None ->
                        Error(
                            diagnostic
                                "SEM056"
                                services.Tree
                                caseName.Range
                                $"unknown case '{caseName.Text}' on '{definition.Name}'"
                        )

            let bindEmptyCase typeExpression caseName =
                services.ResolveTypeExpression (bodyConstantScope bodyState) typeExpression
                |> Result.bind (fun typeId -> bindEmptyCaseType typeId caseName)

            let bindArgumentsWithConstraints
                (inferredCall: (FunctionHeader * TypeId option list * TypeId option) option)
                (callConstraints: SemanticConstraint list)
                (name: Token)
                (parameterNames: string list)
                (parameterRoles: ParameterRole list)
                (parameterModes: PassingMode list)
                (parameterTypes: TypeId list)
                (arguments: ExpressionSyntax list)
                =
                let slots = Array.create parameterTypes.Length None
                let resolved = ResizeArray<int * ExpressionSyntax>()
                let mutable positional = 0
                let mutable labeled = false
                let mutable argumentProblem: Diagnostic option = None

                let setSlot index value labelRange =
                    if slots[index].IsSome then
                        argumentProblem <- Some(diagnostic "SEM142" services.Tree labelRange "duplicate call argument")
                    else
                        slots[index] <- Some value
                        resolved.Add(index, value)

                for argument in arguments do
                    if argumentProblem.IsNone then
                        match argument with
                        | LabeledExpression(label, value, _) ->
                            labeled <- true

                            let matchesLabel index =
                                if label.Text = "in" then
                                    parameterRoles[index] = StorageDestination
                                elif label.Text = "into" then
                                    parameterModes[index] = Change
                                else
                                    parameterNames[index] = label.Text
                                    && parameterRoles[index] <> StorageDestination

                            let candidates =
                                [ 0 .. parameterTypes.Length - 1 ]
                                |> List.filter (fun index -> slots[index].IsNone && matchesLabel index)

                            match candidates with
                            | [ index ] -> setSlot index value label.Range
                            | [] ->
                                argumentProblem <-
                                    Some(
                                        diagnostic
                                            "SEM141"
                                            services.Tree
                                            label.Range
                                            $"unknown argument label '{label.Text}:'"
                                    )
                            | _ ->
                                argumentProblem <-
                                    Some(
                                        diagnostic
                                            "SEM143"
                                            services.Tree
                                            label.Range
                                            $"ambiguous argument label '{label.Text}:'"
                                    )
                        | value when labeled ->
                            argumentProblem <-
                                Some(
                                    diagnostic
                                        "SEM141"
                                        services.Tree
                                        (expressionRange value)
                                        "positional argument follows a label"
                                )
                        | value ->
                            while positional < slots.Length
                                  && (slots[positional].IsSome || parameterRoles[positional] <> Ordinary) do
                                positional <- positional + 1

                            if positional = slots.Length then
                                argumentProblem <-
                                    Some(diagnostic "SEM018" services.Tree range $"too many arguments to '{name.Text}'")
                            else
                                setSlot positional value (expressionRange value)
                                positional <- positional + 1

                match argumentProblem with
                | Some problem -> Error problem
                | None when
                    slots
                    |> Array.mapi (fun index value -> value.IsNone && parameterRoles[index] = Ordinary)
                    |> Array.exists id
                    ->
                    Error(
                        diagnostic
                            "SEM018"
                            services.Tree
                            range
                            $"function '{name.Text}' expects {parameterTypes.Length} arguments, found {resolved.Count}"
                    )
                | None ->
                    let seen =
                        Dictionary<string, ResizeArray<string list * PassingMode * bool * bool>>(StringComparer.Ordinal)

                    let passing syntax =
                        match syntax with
                        | PassingExpression(mode, operand, _) -> Some mode, operand
                        | _ -> None, syntax

                    let rec rootLocal syntax =
                        match syntax with
                        | NameExpression token -> Some token
                        | MemberExpression(receiver, _, _) -> rootLocal receiver
                        | _ -> None

                    let rec localPlace syntax =
                        match syntax with
                        | NameExpression token -> Some(token, [])
                        | MemberExpression(receiver, Some field, _) ->
                            localPlace receiver
                            |> Option.map (fun (root, path) -> root, path @ [ field.Text ])
                        | _ -> None

                    let rec prefix left right =
                        match left, right with
                        | [], _ -> true
                        | _, [] -> false
                        | leftHead :: leftTail, rightHead :: rightTail when leftHead = rightHead ->
                            prefix leftTail rightTail
                        | _ -> false

                    let overlaps left right = prefix left right || prefix right left

                    let wholeOwnerFieldRoot syntax =
                        match syntax with
                        | MemberExpression(NameExpression root, Some field, _) ->
                            match bodyState.Locals.TryGetValue root.Text with
                            | true, local ->
                                tryDefinition local.Type
                                |> Option.bind (fun definition ->
                                    definition.Fields
                                    |> List.tryFind (fun owned -> owned.Name = field.Text)
                                    |> Option.filter (fun owned ->
                                        definition.Fields
                                        |> List.filter (fun candidate -> candidate.FieldId <> owned.FieldId)
                                        |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                                    |> Option.map (fun _ -> root))
                            | _ -> None
                        | _ -> None

                    let bindArgument index expectedMode expectedArgumentType syntax =
                        let suppliedMode, operand = passing syntax

                        let bind mode retires =
                            (match tryDefinition expectedArgumentType with
                             | Some { Kind = ErasedInterfaceType _ } ->
                                 match operand with
                                 | NameExpression _ ->
                                     bindExpression operand
                                     |> Result.bind (fun value ->
                                         if value.Type = expectedArgumentType then
                                             Ok value
                                         else
                                             services.BindErasedArgument expectedArgumentType value)
                                 | _ ->
                                     Error(
                                         diagnostic
                                             "SEM194"
                                             services.Tree
                                             (expressionRange operand)
                                             "scoped erased dispatch requires a stable local value"
                                     )
                             | Some { Kind = CallableType _ } ->
                                 bindExpected expectedArgumentType bindExpression operand
                             | _ when services.ContainsInferenceType bodyState.InferenceTypes expectedArgumentType ->
                                 bindWithoutExpected bindExpression operand
                             | _ -> bindExpected expectedArgumentType bindExpression operand)
                            |> Result.bind (fun value ->
                                let value =
                                    match mode, tryDefinition value.Type with
                                    | Look, Some { Kind = ViewType payload } when payload = expectedArgumentType ->
                                        { Kind = BoundUnary(BoundViewRead, value)
                                          Type = expectedArgumentType
                                          Origin = value.Origin }
                                    | _ -> value

                                let value =
                                    if
                                        value.Type <> expectedArgumentType
                                        && callableTypeSatisfies expectedArgumentType value.Type
                                    then
                                        { value with
                                            Type = expectedArgumentType }
                                    else
                                        value

                                if
                                    value.Type <> expectedArgumentType
                                    && not (
                                        parameterRoles[index] = StorageDestination
                                        && isAllocatorType Set.empty value.Type
                                        && isAllocatorType Set.empty expectedArgumentType
                                    )
                                    && not (
                                        services.ContainsInferenceType bodyState.InferenceTypes expectedArgumentType
                                    )
                                then
                                    Error(
                                        diagnostic
                                            "SEM019"
                                            services.Tree
                                            range
                                            $"argument {index + 1} to '{name.Text}' has the wrong type"
                                    )
                                else
                                    let disarm =
                                        if retires then
                                            rootLocal operand
                                            |> Option.bind (fun token ->
                                                match bodyState.Locals.TryGetValue token.Text with
                                                | true, local -> Map.tryFind local.Id bodyState.ArmedUses
                                                | _ -> None)
                                        else
                                            None

                                    Ok
                                        { Kind = BoundPass(index, mode, retires, disarm, value)
                                          Type = value.Type
                                          Origin = expressionRange syntax })

                        match expectedMode, suppliedMode with
                        | Look, None -> bind Look false
                        | Look, Some _ ->
                            Error(
                                diagnostic
                                    "SEM121"
                                    services.Tree
                                    (expressionRange syntax)
                                    "Look argument has a passing marker"
                            )
                        | Change, Some Change ->
                            match operand with
                            | ClosureExpression _ when
                                tryDefinition expectedArgumentType
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | CallableType contract -> contract.Scoped
                                    | _ -> false)
                                ->
                                bind Change false
                            | NameExpression token ->
                                match bodyState.Locals.TryGetValue token.Text with
                                | true, local when local.Available && local.Mutable -> bind Change false
                                | true, local when not local.Available ->
                                    Error(
                                        diagnostic
                                            "SEM117"
                                            services.Tree
                                            token.Range
                                            $"binding '{token.Text}' was retired"
                                    )
                                | true, _ ->
                                    Error(
                                        diagnostic
                                            "SEM122"
                                            services.Tree
                                            token.Range
                                            $"change requires mutable binding '{token.Text}'"
                                    )
                                | _ ->
                                    Error(diagnostic "SEM015" services.Tree token.Range $"unknown value '{token.Text}'")
                            | MemberExpression _ ->
                                match rootLocal operand with
                                | Some token ->
                                    match bodyState.Locals.TryGetValue token.Text with
                                    | true, local when local.Available && local.Mutable -> bind Change false
                                    | true, local when not local.Available ->
                                        Error(
                                            diagnostic
                                                "SEM117"
                                                services.Tree
                                                token.Range
                                                $"binding '{token.Text}' was retired"
                                        )
                                    | true, _ ->
                                        Error(
                                            diagnostic
                                                "SEM122"
                                                services.Tree
                                                token.Range
                                                $"change requires mutable binding '{token.Text}'"
                                        )
                                    | _ ->
                                        Error(
                                            diagnostic
                                                "SEM015"
                                                services.Tree
                                                token.Range
                                                $"unknown value '{token.Text}'"
                                        )
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM122"
                                            services.Tree
                                            (expressionRange operand)
                                            "change requires a mutable local binding"
                                    )
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM122"
                                        services.Tree
                                        (expressionRange operand)
                                        "change requires a mutable local binding"
                                )
                        | Change, None when
                            tryDefinition expectedArgumentType
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | CallableType contract -> contract.Scoped
                                | _ -> false)
                            ->
                            bind Change false
                        | Change, _ ->
                            Error(
                                diagnostic
                                    "SEM119"
                                    services.Tree
                                    (expressionRange syntax)
                                    $"argument {index + 1} to '{name.Text}' requires 'change'"
                            )
                        | Take, Some Change ->
                            Error(
                                diagnostic "SEM121" services.Tree (expressionRange syntax) "Take argument uses 'change'"
                            )
                        | Take, Some Take ->
                            match operand with
                            | NameExpression token when
                                bodyState.Locals.TryGetValue token.Text
                                |> function
                                    | true, local -> bodyState.DeferredLocals.Contains local.Id
                                    | _ -> false
                                ->
                                Error(
                                    diagnostic
                                        "SEM155"
                                        services.Tree
                                        token.Range
                                        $"binding '{token.Text}' is required by an active defer"
                                )
                            | MemberExpression _ ->
                                match wholeOwnerFieldRoot operand with
                                | Some token ->
                                    let local = bodyState.Locals[token.Text]

                                    if bodyState.DeferredLocals.Contains local.Id then
                                        Error(
                                            diagnostic
                                                "SEM155"
                                                services.Tree
                                                token.Range
                                                $"binding '{token.Text}' is required by an active defer"
                                        )
                                    elif not local.Available then
                                        Error(
                                            diagnostic
                                                "SEM117"
                                                services.Tree
                                                token.Range
                                                $"binding '{token.Text}' was retired"
                                        )
                                    else
                                        bind Take true
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM124"
                                            services.Tree
                                            (expressionRange operand)
                                            "field transfer requires consuming its single-field owner"
                                    )
                            | _ ->
                                bind
                                    Take
                                    (match operand with
                                     | NameExpression _ -> true
                                     | _ -> false)
                            |> Result.map (fun value ->
                                match rootLocal operand with
                                | Some token ->
                                    let local = bodyState.Locals[token.Text]
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses
                                | _ -> ()

                                value)
                        | Take, None ->
                            match operand with
                            | MemberExpression _ ->
                                Error(
                                    diagnostic
                                        "SEM124"
                                        services.Tree
                                        (expressionRange operand)
                                        "field transfer requires Phase 3 place analysis"
                                )
                            | NameExpression token ->
                                match bodyState.Locals.TryGetValue token.Text with
                                | true, local when not local.Available ->
                                    Error(
                                        diagnostic
                                            "SEM117"
                                            services.Tree
                                            token.Range
                                            $"binding '{token.Text}' was retired"
                                    )
                                | true, local when not (isCopy Set.empty local.Type) ->
                                    Error(
                                        diagnostic
                                            "SEM120"
                                            services.Tree
                                            token.Range
                                            $"Take argument '{token.Text}' requires explicit 'take'"
                                    )
                                | _ -> bind Take false
                            | _ -> bind Take false
                        | _, Some Look ->
                            Error(diagnostic "SEM121" services.Tree (expressionRange syntax) "invalid Look marker")

                    let boundValues = ResizeArray<BoundExpression>()
                    let mutable inferenceCursor = 0
                    let mutable inferenceSeeded = false

                    let mutable priorInferred =
                        inferredCall
                        |> Option.map (fun (template, _, _) -> List.replicate template.GenericParameters.Length None)
                        |> Option.defaultValue []

                    let contextualArgumentType typeId =
                        match inferredCall, tryDefinition typeId with
                        | Some(template, explicitArguments, expectedResult), Some { Kind = CallableType _ } when
                            services.ContainsInferenceType bodyState.InferenceTypes typeId
                            ->
                            let knownArgumentTypes =
                                [ for position in inferenceCursor .. boundValues.Count - 1 do
                                      let value = boundValues[position]

                                      match value.Kind with
                                      | BoundPass(index, _, _, _, _) -> yield index, value.Type
                                      | _ -> () ]

                            services.InferFunctionArguments
                                template
                                explicitArguments
                                priorInferred
                                knownArgumentTypes
                                (if inferenceSeeded then None else expectedResult)
                            |> Result.map (fun arguments ->
                                priorInferred <- arguments
                                inferenceCursor <- boundValues.Count
                                inferenceSeeded <- true

                                let supplied =
                                    List.zip template.GenericParameters arguments
                                    |> List.choose (fun (parameter, argument) ->
                                        argument |> Option.map (fun argument -> parameter.TypeId, argument))

                                services.SubstituteInferredType supplied typeId)
                        | _ -> Ok typeId

                    let rec bindImplicit index =
                        if index = slots.Length then
                            Ok(boundValues |> Seq.toList)
                        elif slots[index].IsSome then
                            bindImplicit (index + 1)
                        else
                            let role = parameterRoles[index]

                            let typed =
                                parameters
                                |> List.filter (fun parameter ->
                                    parameter.Role = role
                                    && (parameter.Type = parameterTypes[index]
                                        || (role = UsingCapability
                                            && (callConstraints
                                                |> Seq.filter (fun constraint' ->
                                                    constraint'.Subject = parameterTypes[index])
                                                |> Seq.toList)
                                               |> function
                                                   | [] -> false
                                                   | requirements ->
                                                       requirements
                                                       |> List.forall (fun requirement ->
                                                           services.DirectlyConforms
                                                               parameter.Type
                                                               requirement.InterfaceId
                                                               requirement.Arguments
                                                           || (header.Constraints
                                                               |> List.exists (fun available ->
                                                                   available.Subject = parameter.Type
                                                                   && available.InterfaceId = requirement.InterfaceId
                                                                   && available.Arguments = requirement.Arguments))))
                                        || (role = StorageDestination
                                            && isAllocatorType Set.empty parameter.Type
                                            && isAllocatorType Set.empty parameterTypes[index])))

                            let candidates =
                                typed
                                |> List.filter (fun parameter ->
                                    bodyState.Locals[parameter.Name].Available
                                    && (match seen.TryGetValue parameter.Name with
                                        | true, accesses ->
                                            accesses
                                            |> Seq.exists (fun (_, mode, retires, _) -> mode = Change || retires)
                                            |> not
                                        | _ -> true))

                            let missingMessage =
                                if role = StorageDestination then
                                    $"missing StorageDestination argument 'in: {parameterNames[index]}'"
                                else
                                    $"missing lexical using argument '{parameterNames[index]}'"

                            let unavailableMessage =
                                if role = StorageDestination then
                                    $"forwarded StorageDestination '{parameterNames[index]}' is not passable"
                                else
                                    $"lexical using argument '{parameterNames[index]}' is not passable"

                            let ambiguousMessage =
                                if role = StorageDestination then
                                    $"ambiguous StorageDestination forwarding for '{parameterNames[index]}'"
                                else
                                    $"ambiguous lexical using argument '{parameterNames[index]}'"

                            let defaultNoop =
                                if role <> UsingCapability then
                                    false
                                else
                                    callConstraints
                                    |> List.exists (fun constraint' ->
                                        constraint'.Subject = parameterTypes[index]
                                        && services.HasDefaultNoop constraint'.InterfaceId)

                            match typed, candidates with
                            | [], _ when defaultNoop ->
                                boundValues.Add
                                    { Kind =
                                        BoundPass(
                                            index,
                                            parameterModes[index],
                                            false,
                                            None,
                                            { Kind = BoundUnitConstant
                                              Type = builtins.Unit
                                              Origin = range }
                                        )
                                      Type = builtins.Unit
                                      Origin = range }

                                bindImplicit (index + 1)
                            | [], _ -> Error(diagnostic "SEM144" services.Tree range missingMessage)
                            | _, [] -> Error(diagnostic "SEM147" services.Tree range unavailableMessage)
                            | _, [ candidate ] ->
                                let token =
                                    { Kind = Identifier
                                      Text = candidate.Name
                                      Range = candidate.Origin }

                                bindArgument index parameterModes[index] parameterTypes[index] (NameExpression token)
                                |> Result.bind (fun bound ->
                                    boundValues.Add bound
                                    bindImplicit (index + 1))
                            | _ -> Error(diagnostic "SEM145" services.Tree range ambiguousMessage)

                    let rec bindAll values =
                        match values with
                        | [] -> bindImplicit 0
                        | (index, value) :: remaining ->
                            let mode = parameterModes[index]
                            let type' = parameterTypes[index]
                            let suppliedMode, operand = passing value
                            let retires = mode = Take && suppliedMode = Some Take

                            let conflict =
                                match localPlace operand with
                                | Some(token, path) ->
                                    match seen.TryGetValue token.Text with
                                    | true, accesses ->
                                        accesses
                                        |> Seq.tryPick
                                            (fun (previousPath, previousMode, previousRetires, previousCopy) ->
                                                if
                                                    overlaps previousPath path
                                                    && (previousMode = Change
                                                        || previousRetires
                                                        || ((mode = Change || retires) && not previousCopy))
                                                then
                                                    Some token
                                                else
                                                    None)
                                    | _ -> None
                                | _ -> None

                            match conflict with
                            | Some token ->
                                Error(
                                    diagnostic
                                        "SEM125"
                                        services.Tree
                                        token.Range
                                        $"conflicting call authority for binding '{token.Text}'"
                                )
                            | None ->
                                contextualArgumentType type'
                                |> Result.bind (fun typeId -> bindArgument index mode typeId value)
                                |> Result.bind (fun bound ->
                                    boundValues.Add bound

                                    match localPlace operand with
                                    | Some(token, path) ->
                                        let copy = isCopy Set.empty type'

                                        let accesses =
                                            match seen.TryGetValue token.Text with
                                            | true, accesses -> accesses
                                            | _ ->
                                                let accesses = ResizeArray()
                                                seen[token.Text] <- accesses
                                                accesses

                                        accesses.Add(path, mode, retires, copy)
                                    | _ -> ()

                                    bindAll remaining)

                    bindAll (resolved |> Seq.toList)
                    |> Result.bind (fun values ->
                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    services.Tree
                                    range
                                    "owning call transfer must follow every argument that can exit"
                            )
                        else
                            Ok values)

            let bindArguments = bindArgumentsWithConstraints None []

            let bindAtomicMethod receiver (methodName: Token) arguments payloadType =
                let operation = methodName.Text

                let orderType identity display =
                    match Map.tryFind identity services.AuthenticatedTypes with
                    | Some typeId -> Ok typeId
                    | None ->
                        Error(diagnostic "SEM302" services.Tree range $"Atomic.{operation} requires Std.Sync.{display}")

                let orderValue (value: BoundExpression) =
                    let value =
                        match value.Kind with
                        | BoundPass(_, _, _, _, passed) -> passed
                        | _ -> value

                    match value.Kind, tryDefinition value.Type with
                    | BoundSumCase(_, caseId, []), Some definition ->
                        let identity =
                            services.AuthenticatedTypes
                            |> Map.toList
                            |> List.tryPick (fun (identity, typeId) ->
                                if typeId = value.Type then Some identity else None)

                        identity
                        |> Option.bind (fun identity ->
                            definition.Cases
                            |> List.map (fun case' -> case'.Name, case'.CaseId)
                            |> AtomicSemantics.authenticateCases identity)
                        |> Option.bind (Map.tryFind caseId)
                        |> Option.bind (function
                            | AtomicOrderRole order -> Some order
                            | _ -> None)
                    | _ -> None

                let bindAtomic names types atomicOperation resultType =
                    bindArguments
                        methodName
                        names
                        (List.replicate names.Length Ordinary)
                        (List.replicate names.Length Look)
                        types
                        arguments
                    |> Result.bind (fun values ->
                        let orders =
                            match atomicOperation, values with
                            | (AtomicCompareExchange | AtomicCompareExchangeWeak), [ _; _; success; failure ] ->
                                match orderValue success, orderValue failure with
                                | Some success, Some failure when AtomicSemantics.validComparison success failure ->
                                    Some [ success; failure ]
                                | _ -> None
                            | AtomicLoad, [ order ] -> orderValue order |> Option.map List.singleton
                            | (AtomicStore | AtomicExchange | AtomicFetchAdd), [ _; order ] ->
                                orderValue order |> Option.map List.singleton
                            | _ -> Some []

                        if orders.IsSome then
                            let resultCases =
                                let identity =
                                    match atomicOperation with
                                    | AtomicCompareExchange -> Some CompareExchangeType
                                    | AtomicCompareExchangeWeak -> Some WeakCompareExchangeType
                                    | _ -> None

                                match identity, tryDefinition resultType with
                                | Some identity, Some definition ->
                                    let roles =
                                        definition.Cases
                                        |> List.map (fun case' -> case'.Name, case'.CaseId)
                                        |> AtomicSemantics.authenticateCases identity

                                    roles
                                    |> Option.bind (fun roles ->
                                        let role expected =
                                            roles
                                            |> Map.toList
                                            |> List.tryPick (fun (caseId, role) ->
                                                if role = expected then Some caseId else None)

                                        match role AtomicExchangedRole, role AtomicMismatchRole with
                                        | Some exchanged, Some mismatch ->
                                            Some
                                                { Exchanged = exchanged
                                                  Mismatch = mismatch
                                                  Spurious = role AtomicSpuriousRole }
                                        | _ -> None)
                                | _ -> None

                            Ok
                                { Kind =
                                    BoundAtomicOperation(
                                        atomicOperation,
                                        { Orders = orders.Value
                                          ResultCases = resultCases },
                                        receiver :: values
                                    )
                                  Type = resultType
                                  Origin = range }
                        else
                            Error(
                                diagnostic "SEM304" services.Tree range "Atomic compare-exchange order pair is invalid"
                            ))

                match operation with
                | "Load" ->
                    orderType LoadOrderType "LoadOrder"
                    |> Result.bind (fun order -> bindAtomic [ "order" ] [ order ] AtomicLoad payloadType)
                | "Store" ->
                    orderType StoreOrderType "StoreOrder"
                    |> Result.bind (fun order ->
                        bindAtomic [ "value"; "order" ] [ payloadType; order ] AtomicStore builtins.Unit)
                | "Exchange" ->
                    orderType RmwOrderType "RmwOrder"
                    |> Result.bind (fun order ->
                        bindAtomic [ "value"; "order" ] [ payloadType; order ] AtomicExchange payloadType)
                | "FetchAdd" when payloadType = builtins.Bool ->
                    Error(
                        diagnostic
                            "SEM303"
                            services.Tree
                            range
                            "Atomic.FetchAdd requires the sealed AtomicInteger domain"
                    )
                | "FetchAdd" ->
                    orderType RmwOrderType "RmwOrder"
                    |> Result.bind (fun order ->
                        bindAtomic [ "value"; "order" ] [ payloadType; order ] AtomicFetchAdd payloadType)
                | ("CompareExchange" | "CompareExchangeWeak") as comparison ->
                    orderType RmwOrderType "RmwOrder"
                    |> Result.bind (fun successOrder ->
                        orderType CompareFailureOrderType "CompareFailureOrder"
                        |> Result.bind (fun failureOrder ->
                            let resultName =
                                if comparison = "CompareExchange" then
                                    "CompareExchange"
                                else
                                    "WeakCompareExchange"

                            let resultIdentity =
                                if comparison = "CompareExchange" then
                                    CompareExchangeType
                                else
                                    WeakCompareExchangeType

                            let resultType = services.RequestAuthenticatedApplication resultIdentity payloadType

                            match resultType with
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM302"
                                        services.Tree
                                        range
                                        $"Atomic.{comparison} requires Std.Sync.{resultName}[T]"
                                )
                            | Some resultType ->
                                bindAtomic
                                    [ "expected"; "desired"; "success"; "failure" ]
                                    [ payloadType; payloadType; successOrder; failureOrder ]
                                    (if comparison = "CompareExchange" then
                                         AtomicCompareExchange
                                     else
                                         AtomicCompareExchangeWeak)
                                    resultType))
                | _ -> Error(diagnostic "SEM039" services.Tree methodName.Range "Atomic has no such function")

            let bindCallValues (name: Token) (target: FunctionHeader) values =
                match target.FailureType with
                | None ->
                    Ok
                        { Kind = BoundCall(target.FunctionId, None, None, values)
                          Type = target.ResultType
                          Origin = range }
                | Some failureType when bodyState.CaptureFailure ->
                    Ok
                        { Kind = BoundCall(target.FunctionId, Some failureType, Some BoundCapture, values)
                          Type = target.ResultType
                          Origin = range }
                | Some failureType ->
                    match bodyState.AmbientFailureType with
                    | None ->
                        Error(
                            diagnostic
                                "SEM127"
                                services.Tree
                                range
                                $"call to failing function '{name.Text}' requires catch or attempt"
                        )
                    | Some ambient ->
                        services.ResolveFailureConversion failureType ambient range
                        |> Result.map (fun conversion ->
                            validateMustDropExit true range

                            { Kind =
                                BoundCall(target.FunctionId, Some failureType, Some(BoundPropagate conversion), values)
                              Type = target.ResultType
                              Origin = range })

            let bindCall (name: Token) (target: FunctionHeader) arguments =
                let unsafeCallable =
                    target.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "unsafe")

                if unsafeCallable && bodyState.ActiveUnsafeReason.IsNone then
                    Error(
                        diagnostic
                            "SEM240"
                            services.Tree
                            range
                            $"call to unsafe function '{name.Text}' requires a reasoned unsafe block"
                    )
                else
                    if unsafeCallable then
                        services.RecordUnsafeOperation
                            { Category = UnsafeCall
                              Reason = bodyState.ActiveUnsafeReason.Value
                              EnclosingDeclaration = header.Name
                              Authority = None
                              Origin = range }

                    match bodyState.ActiveUnsafeReason, services.UnsafeCategory target.FunctionId with
                    | Some reason, Some category ->
                        services.RecordUnsafeOperation
                            { Category = category
                              Reason = reason
                              EnclosingDeclaration = header.Name
                              Authority = Some "RawFfi"
                              Origin = range }
                    | _ -> ()

                    bindArgumentsWithConstraints
                        None
                        target.Constraints
                        name
                        target.ParameterNames
                        target.ParameterRoles
                        target.ParameterModes
                        target.ParameterTypes
                        arguments
                    |> Result.bind (bindCallValues name target)

            let resolveInferredFunction target explicitArguments actualTypes expectedResult =
                services.InferFunctionArguments
                    target
                    explicitArguments
                    (List.replicate target.GenericParameters.Length None)
                    (List.indexed actualTypes)
                    expectedResult
                |> Result.bind (fun arguments ->
                    if arguments |> List.exists Option.isNone then
                        Error(
                            diagnostic
                                "SEM083"
                                services.Tree
                                target.Syntax.Range
                                $"generic function '{target.Name}' requires type arguments"
                        )
                    else
                        services.SpecializeFunction target (arguments |> List.choose id))

            let bindInferredCall
                (name: Token)
                (target: FunctionHeader)
                (explicitArguments: TypeId option list)
                (explicitRange: TextRange option)
                arguments
                =
                let expectedResult = bodyState.ExpectedType
                let previous = bodyState.InferenceTypes

                let explicitArguments =
                    match target.GenerativeParameter with
                    | None -> Ok explicitArguments
                    | Some parameter ->
                        let index =
                            target.GenericParameters
                            |> List.map _.TypeId
                            |> ScopedRuntimeDomain.tryMarkerIndex parameter
                            |> Option.get

                        if explicitArguments[index].IsSome then
                            Error(
                                diagnostic
                                    "SEM309"
                                    services.Tree
                                    (explicitRange |> Option.defaultValue range)
                                    $"generative parameter '{target.GenericParameters[index].Name}' is compiler-created"
                            )
                        else
                            let domain = services.AllocateGenerativeDomain()
                            Ok(explicitArguments |> List.updateAt index (Some domain))

                match explicitArguments with
                | Error problem -> Error problem
                | Ok explicitArguments ->
                    bodyState.InferenceTypes <-
                        target.GenericParameters
                        |> List.choose (fun parameter ->
                            if target.GenerativeParameter = Some parameter.TypeId then
                                None
                            else
                                Some parameter.TypeId)
                        |> Set.ofList

                    let supplied =
                        List.zip target.GenericParameters explicitArguments
                        |> List.choose (fun (parameter, argument) ->
                            argument |> Option.map (fun argument -> parameter.TypeId, argument))

                    let bindingTarget =
                        if explicitArguments |> List.forall Option.isSome then
                            services.SpecializeFunction target (explicitArguments |> List.choose id)
                        else
                            Ok(services.SpecializePartialFunction target supplied)

                    let generativeDomain =
                        target.GenerativeParameter
                        |> Option.bind (fun parameter ->
                            target.GenericParameters
                            |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
                            |> Option.bind (fun index -> explicitArguments |> List.tryItem index)
                            |> Option.flatten)

                    let previousGenerativeDomains = bodyState.ActiveGenerativeDomains

                    bodyState.ActiveGenerativeDomains <-
                        generativeDomain
                        |> Option.map (fun domain -> Set.add domain bodyState.ActiveGenerativeDomains)
                        |> Option.defaultValue bodyState.ActiveGenerativeDomains

                    let values =
                        bindingTarget
                        |> Result.bind (fun target ->
                            bindArgumentsWithConstraints
                                (Some(target, explicitArguments, expectedResult))
                                target.Constraints
                                name
                                target.ParameterNames
                                target.ParameterRoles
                                target.ParameterModes
                                target.ParameterTypes
                                arguments)

                    bodyState.ActiveGenerativeDomains <- previousGenerativeDomains
                    bodyState.InferenceTypes <- previous

                    values
                    |> Result.bind (fun values ->
                        let actualTypes =
                            values
                            |> List.choose (fun value ->
                                match value.Kind with
                                | BoundPass(index, _, _, _, _) -> Some(index, value.Type)
                                | _ -> None)
                            |> Map.ofList
                            |> fun byIndex ->
                                [ 0 .. target.ParameterTypes.Length - 1 ]
                                |> List.map (fun index ->
                                    Map.tryFind index byIndex |> Option.defaultValue target.ParameterTypes[index])

                        let localNoopEvidence =
                            bodyState.Locals.Values
                            |> Seq.choose (fun binding ->
                                binding.NoopEvidence |> Option.map (fun evidence -> binding.Id, evidence))
                            |> Map.ofSeq

                        let rec expandNoopEvidence visiting (value: BoundExpression) =
                            match value.Kind with
                            | BoundLocal local when not (Set.contains local visiting) ->
                                localNoopEvidence
                                |> Map.tryFind local
                                |> Option.map (expandNoopEvidence (Set.add local visiting))
                                |> Option.defaultValue value
                            | BoundPass(index, mode, retires, cleanup, nested) ->
                                { value with
                                    Kind = BoundPass(index, mode, retires, cleanup, expandNoopEvidence visiting nested) }
                            | BoundTransfer(retires, cleanup, nested) ->
                                { value with
                                    Kind = BoundTransfer(retires, cleanup, expandNoopEvidence visiting nested) }
                            | _ -> value

                        let noopEvidence = values |> List.map (expandNoopEvidence Set.empty)

                        services.SetDefaultNoopEvidence(Some noopEvidence)

                        let resolved =
                            resolveInferredFunction target explicitArguments actualTypes expectedResult

                        services.SetDefaultNoopEvidence None

                        resolved
                        |> Result.bind (fun application ->
                            let domainEscapes =
                                generativeDomain
                                |> Option.exists (fun domain ->
                                    services.ContainsTypeIdentity domain application.ResultType
                                    || (application.FailureType
                                        |> Option.exists (services.ContainsTypeIdentity domain)))

                            if domainEscapes then
                                Error(
                                    diagnostic
                                        "SEM309"
                                        services.Tree
                                        range
                                        "generative domain cannot escape through a callback result or failure"
                                )
                            else
                                Ok application)
                        |> Result.bind (fun application ->
                            match explicitRange with
                            | Some range when explicitArguments |> List.exists Option.isSome ->
                                match
                                    resolveInferredFunction
                                        target
                                        (List.replicate target.GenericParameters.Length None)
                                        actualTypes
                                        expectedResult
                                with
                                | Ok inferred when inferred.FunctionId = application.FunctionId ->
                                    services.RecordCanonicalFix
                                        { Id = "CAN004"
                                          Range = range
                                          Replacement = ""
                                          Message = "generic arguments are uniquely inferable and may be omitted"
                                          Facts = [ "template", target.Name; "proof", "principal-local-inference" ] }
                                | _ -> ()
                            | _ -> ()

                            bindCallValues name application values))

            let bindInterfaceCall
                (name: Token)
                subjectType
                interfaceId
                interfaceArguments
                functionId
                parameterNames
                parameterRoles
                parameterModes
                parameterTypes
                resultType
                failureType
                arguments
                =
                bindArguments name parameterNames parameterRoles parameterModes parameterTypes arguments
                |> Result.bind (fun values ->
                    match failureType with
                    | None ->
                        Ok
                            { Kind =
                                BoundInterfaceCall(
                                    subjectType,
                                    interfaceId,
                                    functionId,
                                    None,
                                    None,
                                    values,
                                    interfaceArguments
                                )
                              Type = resultType
                              Origin = range }
                    | Some source when bodyState.CaptureFailure ->
                        Ok
                            { Kind =
                                BoundInterfaceCall(
                                    subjectType,
                                    interfaceId,
                                    functionId,
                                    Some source,
                                    Some BoundCapture,
                                    values,
                                    interfaceArguments
                                )
                              Type = resultType
                              Origin = range }
                    | Some source ->
                        match bodyState.AmbientFailureType with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM127"
                                    services.Tree
                                    range
                                    $"call to failing interface function '{name.Text}' requires catch or attempt"
                            )
                        | Some ambient ->
                            services.ResolveFailureConversion source ambient range
                            |> Result.map (fun conversion ->
                                validateMustDropExit true range

                                { Kind =
                                    BoundInterfaceCall(
                                        subjectType,
                                        interfaceId,
                                        functionId,
                                        Some source,
                                        Some(BoundPropagate conversion),
                                        values,
                                        interfaceArguments
                                    )
                                  Type = resultType
                                  Origin = range }))

            let bindInterfaceReceiverCall receiverType receiverSyntax methodName arguments =
                services.ResolveInterfaceMethod (bodyConstantScope bodyState) None receiverType methodName None
                |> Result.bind
                    (fun
                        (interfaceId,
                         interfaceArguments,
                         functionId,
                         hasReceiver,
                         names,
                         roles,
                         modes,
                         types,
                         resultType,
                         failureType) ->
                        let receiver =
                            match modes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindInterfaceCall
                            methodName
                            receiverType
                            interfaceId
                            interfaceArguments
                            functionId
                            names
                            roles
                            modes
                            types
                            resultType
                            failureType
                            (if hasReceiver then receiver :: arguments else arguments))

            let bindStorageCreate (name: Token) ownerType payloadType names modes types arguments =
                bindArguments name names [ Ordinary; StorageDestination ] modes types arguments
                |> Result.bind (fun values ->
                    if bodyState.CaptureFailure then
                        Ok
                            { Kind = BoundBoxCreate(payloadType, BoundCapture, values)
                              Type = ownerType
                              Origin = range }
                    else
                        match bodyState.AmbientFailureType with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM127"
                                    services.Tree
                                    range
                                    "call to failing function 'Create' requires catch or attempt"
                            )
                        | Some ambient ->
                            services.ResolveFailureConversion builtins.AllocError ambient range
                            |> Result.map (fun conversion ->
                                validateMustDropExit true range

                                { Kind = BoundBoxCreate(payloadType, BoundPropagate conversion, values)
                                  Type = ownerType
                                  Origin = range }))

            let bindBoxCreate name boxType payloadType arguments =
                bindStorageCreate
                    name
                    boxType
                    payloadType
                    [ "value"; "storage" ]
                    [ Take; Look ]
                    [ payloadType; builtins.Allocator ]
                    arguments

            let bindDischargeProvider owner payloadType providerSyntax =
                match providerSyntax with
                | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                    bindWithoutExpected bindExpression providerSyntax
                    |> Result.bind (fun provider ->
                        let targets =
                            services.DischargeCandidates provider.Type payloadType
                            |> List.choose (function
                                | ImportedDischargeMethod target -> Some target
                                | LocalDischargeMethod(conformanceId, methodName) ->
                                    let token =
                                        { Kind = Identifier
                                          Text = methodName
                                          Range = expressionRange providerSyntax }

                                    match resolveOwned false provider.Type token with
                                    | Ok(Some target) when target.ConformanceId = Some conformanceId -> Some target
                                    | _ -> None)
                            |> List.filter (fun target ->
                                target.GenericParameters.IsEmpty
                                && not target.HasReceiver
                                && target.ParameterRoles = [ Ordinary ]
                                && target.ParameterModes = [ Take ]
                                && target.ParameterTypes = [ payloadType ]
                                && target.ResultType = builtins.Unit
                                && target.FailureType.IsNone)
                            |> List.distinctBy _.FunctionId

                        match targets with
                        | [ target ] when
                            (tryDefinition provider.Type
                             |> Option.exists (fun definition ->
                                 definition.Fields.IsEmpty
                                 && (definition.Cases |> List.forall (fun case -> case.Fields.IsEmpty))))
                            ->
                            Ok
                                { Kind = BoundFunctionAddress target.FunctionId
                                  Type = builtins.USize
                                  Origin = range }
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM227"
                                    services.Tree
                                    range
                                    $"{owner} discharge provider must have one stateless nominal noalloc/no_panic/no_trap consuming capability method"
                            ))
                | _ ->
                    Error(
                        diagnostic
                            "SEM227"
                            services.Tree
                            (expressionRange providerSyntax)
                            $"{owner} discharge provider must be a lexical capability binding"
                    )

            let bindDischarge owner payloadType arguments =
                match arguments with
                | [] when not (isMustDrop Set.empty payloadType) ->
                    Ok
                        { Kind = BoundUnsignedConstant 0UL
                          Type = builtins.USize
                          Origin = range }
                | [ LabeledExpression(label, provider, _) ] when label.Text = "discharge" ->
                    bindDischargeProvider owner payloadType provider
                | [] ->
                    let candidates =
                        parameters
                        |> List.filter (fun parameter -> parameter.Role = UsingCapability)
                        |> List.choose (fun parameter ->
                            let binding = bodyState.Locals[parameter.Name]

                            if binding.Available then
                                let token =
                                    { Kind = Identifier
                                      Text = parameter.Name
                                      Range = parameter.Origin }

                                match bindDischargeProvider owner payloadType (NameExpression token) with
                                | Ok value -> Some value
                                | Error _ -> None
                            else
                                None)

                    match candidates with
                    | [ candidate ] -> Ok candidate
                    | [] ->
                        Error(
                            diagnostic
                                "SEM227"
                                services.Tree
                                range
                                $"resource-bearing {owner} requires a lexical Discharge[T] capability"
                        )
                    | _ -> Error(diagnostic "SEM145" services.Tree range "ambiguous lexical Discharge[T] capability")
                | _ ->
                    Error(
                        diagnostic
                            "SEM018"
                            services.Tree
                            range
                            $"{owner} expects only discharge: for a resource payload"
                    )

            let bindListCreate name listType payloadType arguments =
                let dischargeArguments, storageArguments =
                    arguments
                    |> List.partition (function
                        | LabeledExpression(label, _, _) -> label.Text = "discharge"
                        | _ -> false)

                bindStorageCreate
                    name
                    listType
                    payloadType
                    [ "capacity"; "storage" ]
                    [ Look; Look ]
                    [ builtins.USize; builtins.Allocator ]
                    storageArguments
                |> Result.bind (fun created ->
                    bindDischarge "List.Create" payloadType dischargeArguments
                    |> Result.map (fun discharge ->
                        match created.Kind with
                        | BoundBoxCreate(payload, failure, values) ->
                            { created with
                                Kind =
                                    BoundBoxCreate(
                                        payload,
                                        failure,
                                        values
                                        @ [ { Kind = BoundPass(2, Look, false, None, discharge)
                                              Type = builtins.USize
                                              Origin = range } ]
                                    ) }
                        | _ -> invalidOp "verified List.Create did not bind a storage creation"))

            let bindOwnedArrayCreate name ownedArrayType payloadType arguments =
                let dischargeArguments, arguments =
                    arguments
                    |> List.partition (function
                        | LabeledExpression(label, _, _) -> label.Text = "discharge"
                        | _ -> false)

                let rec separateInitializer positional kept remaining =
                    match remaining with
                    | [] -> None
                    | (LabeledExpression _ as argument) :: rest ->
                        separateInitializer positional (argument :: kept) rest
                    | argument :: rest when positional = 0 -> separateInitializer 1 (argument :: kept) rest
                    | initializer :: rest -> Some(initializer, List.rev kept @ rest)

                match separateInitializer 0 [] arguments with
                | None ->
                    Error(diagnostic "SEM018" services.Tree range "OwnedArray.Create expects count and initialize")
                | Some(initializer, storageArguments) ->
                    bindStorageCreate
                        name
                        ownedArrayType
                        payloadType
                        [ "count"; "storage" ]
                        [ Look; Look ]
                        [ builtins.USize; builtins.Allocator ]
                        storageArguments
                    |> Result.bind (fun created ->
                        bindDischarge "OwnedArray.Create" payloadType dischargeArguments
                        |> Result.bind (fun discharge ->
                            bindRepeatedCallback
                                range
                                "OwnedArray.Create"
                                [ Look, Take, builtins.USize ]
                                (Some payloadType)
                                None
                                false
                                false
                                true
                                true
                                false
                                None
                                false
                                [ initializer ]
                            |> Result.map (fun initialize ->
                                match created.Kind with
                                | BoundBoxCreate(payload, failure, values) ->
                                    { created with
                                        Kind =
                                            BoundBoxCreate(
                                                payload,
                                                failure,
                                                values
                                                @ [ { Kind = BoundPass(2, Look, false, None, discharge)
                                                      Type = builtins.USize
                                                      Origin = range }
                                                    initialize ]
                                            ) }
                                | _ -> invalidOp "verified OwnedArray.Create did not bind storage creation")))

            let decodeString (token: Token) =
                let value = StringBuilder()
                let mutable index = 1
                let mutable problem = None

                while index < token.Text.Length - 1 && problem.IsNone do
                    if token.Text[index] <> '\\' then
                        value.Append token.Text[index] |> ignore
                        index <- index + 1
                    elif index + 1 >= token.Text.Length - 1 then
                        problem <- Some "incomplete string escape"
                    else
                        match token.Text[index + 1] with
                        | '"' -> value.Append '"' |> ignore
                        | '\\' -> value.Append '\\' |> ignore
                        | 'n' -> value.Append '\n' |> ignore
                        | 'r' -> value.Append '\r' |> ignore
                        | 't' -> value.Append '\t' |> ignore
                        | '0' -> value.Append '\u0000' |> ignore
                        | escape -> problem <- Some $"unsupported string escape '\\{escape}'"

                        index <- index + 2

                match problem with
                | Some message -> Error(diagnostic "SEM209" services.Tree token.Range message)
                | None -> Ok(Encoding.UTF8.GetBytes(value.ToString()))

            match syntax with
            | IntegerExpression token ->
                let typeId = bodyState.ExpectedType |> Option.defaultValue builtins.I32

                if
                    typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                then
                    match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value when
                        typeId = builtins.USize
                        || (typeId = builtins.U32 && value <= uint64 UInt32.MaxValue)
                        || (typeId = builtins.U16 && value <= uint64 UInt16.MaxValue)
                        || (typeId = builtins.U8 && value <= uint64 Byte.MaxValue)
                        ->
                        Ok
                            { Kind = BoundUnsignedConstant value
                              Type = typeId
                              Origin = token.Range }
                    | _ ->
                        let name =
                            if typeId = builtins.U8 then "u8"
                            elif typeId = builtins.U16 then "u16"
                            elif typeId = builtins.U32 then "u32"
                            else "usize"

                        Error(diagnostic "SEM006" services.Tree token.Range $"integer literal is outside {name} range")
                elif typeId = builtins.I64 then
                    match Int64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value ->
                        Ok
                            { Kind = BoundInt64Constant value
                              Type = builtins.I64
                              Origin = token.Range }
                    | false, _ ->
                        Error(diagnostic "SEM006" services.Tree token.Range "integer literal is outside i64 range")
                else
                    match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value ->
                        Ok
                            { Kind = BoundInt32Constant value
                              Type = builtins.I32
                              Origin = token.Range }
                    | false, _ ->
                        Error(diagnostic "SEM006" services.Tree token.Range "integer literal is outside i32 range")
            | StringExpression token when
                bodyState.ExpectedType
                |> Option.exists (fun typeId -> typeId <> builtins.StringView)
                ->
                Error(diagnostic "SEM210" services.Tree token.Range "text literal requires StringView")
            | StringExpression token ->
                decodeString token
                |> Result.map (fun value ->
                    { Kind = BoundStringConstant value
                      Type = builtins.StringView
                      Origin = token.Range })
            | BooleanExpression(token, value) ->
                Ok
                    { Kind = BoundBooleanConstant value
                      Type = builtins.Bool
                      Origin = token.Range }
            | ClosureExpression _ ->
                match bodyState.ExpectedType |> Option.bind tryDefinition with
                | Some { Kind = CallableType contract } ->
                    bindRepeatedCallback
                        range
                        "callable"
                        (List.zip3 contract.ParameterModes contract.ParameterModes contract.ParameterTypes)
                        (Some contract.ResultType)
                        contract.FailureType
                        false
                        true
                        (contract.Invocation <> Take)
                        (contract.Invocation <> Look)
                        contract.NonBlocking
                        (Some
                            { Domains = contract.Effects
                              Blocking = contract.Blocking })
                        (contract.NoPanic || contract.NoTrap)
                        [ syntax ]
                    |> Result.bind (fun callable ->
                        match callable.Kind with
                        | BoundClosedThunk(_, captures, _, _) when contract.Escaping && not captures.IsEmpty ->
                            Error(
                                diagnostic
                                    "SEM299"
                                    services.Tree
                                    range
                                    "capturing closure cannot satisfy an escaping callable without explicit stable storage"
                            )
                        | BoundClosedThunk(_, _, resultType, failureType) ->
                            Ok
                                { callable with
                                    Type =
                                        services.RequestCallableType
                                            { contract with
                                                ResultType = resultType
                                                FailureType = failureType } }
                        | _ -> Ok callable)
                | _ -> Error(diagnostic "SEM299" services.Tree range "closure requires an expected callable type")
            | AwaitExpression(operand, range) ->
                bindExpression operand
                |> Result.map (fun value ->
                    { Kind = BoundAwait(ExplicitAwait, value)
                      Type = value.Type
                      Origin = range })
            | CaseExpression(Some name, _) ->
                match bodyState.ExpectedType with
                | Some typeId -> bindEmptyCaseType typeId name
                | None -> Error(diagnostic "SEM055" services.Tree range "case selection requires an expected sum type")
            | CaseExpression(None, _) -> Error(diagnostic "SEM056" services.Tree range "case selection requires a name")
            | NameExpression token ->
                match bodyState.Locals.TryGetValue token.Text with
                | true, local when local.Available ->
                    Ok
                        { Kind = BoundLocal local.Id
                          Type = local.Type
                          Origin = token.Range }
                | true, _ -> Error(diagnostic "SEM117" services.Tree token.Range $"binding '{token.Text}' was retired")
                | _ ->
                    match
                        bodyState.ExpectedType |> Option.bind tryDefinition, services.FindFunctionHeader token.Text
                    with
                    | _, Error problem -> Error problem
                    | Some { Kind = CallableType contract }, Ok(Some target) when
                        target.GenericParameters.IsEmpty
                        && target.ParameterRoles = List.replicate contract.ParameterTypes.Length Ordinary
                        && target.ParameterModes = contract.ParameterModes
                        && (List.zip target.ParameterTypes contract.ParameterTypes
                            |> List.forall (fun (actual, expected) ->
                                actual = expected || bodyState.InferenceTypes.Contains expected))
                        && (target.ResultType = contract.ResultType
                            || bodyState.InferenceTypes.Contains contract.ResultType)
                        && (match target.FailureType, contract.FailureType with
                            | None, None -> true
                            | Some actual, Some expected ->
                                actual = expected || bodyState.InferenceTypes.Contains expected
                            | _ -> false)
                        && contract.UnsafeCallerObligation = (target.Syntax.Attributes
                                                              |> List.exists (fun attribute ->
                                                                  attribute.Text = "unsafe"))
                        && (not contract.NoAlloc || target.NoAlloc || not target.Syntax.DeclarationOnly)
                        && (not contract.NonBlocking
                            || target.NonBlocking
                            || not target.Syntax.DeclarationOnly)
                        && ((not target.Syntax.DeclarationOnly
                             && not target.DeclaredEffects.DomainsSpecified
                             && target.DeclaredEffects.Blocking.IsNone)
                            || EffectFacts.within
                                { Domains = contract.Effects
                                  Blocking = contract.Blocking }
                                { Domains = target.DeclaredEffects.Domains
                                  Blocking = target.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown })
                        && (not contract.NoPanic || target.NoPanic || not target.Syntax.DeclarationOnly)
                        && (not contract.NoTrap || target.NoTrap || not target.Syntax.DeclarationOnly)
                        && (match contract.Execution, target.ExecutionCeiling with
                            | Direct, Inferred
                            | Selectable, _
                            | Suspending, RequiresSuspending -> true
                            | Suspending, Inferred when not target.Syntax.DeclarationOnly -> true
                            | _ -> false)
                        ->
                        let callableType =
                            services.RequestCallableType
                                { contract with
                                    ParameterTypes = target.ParameterTypes
                                    ResultType = target.ResultType
                                    FailureType = target.FailureType }

                        if contract.UnsafeCallerObligation && bodyState.ActiveUnsafeReason.IsNone then
                            Error(
                                diagnostic
                                    "SEM240"
                                    services.Tree
                                    token.Range
                                    $"address of unsafe function '{token.Text}' requires a reasoned unsafe block"
                            )
                        else
                            if contract.UnsafeCallerObligation then
                                services.RecordUnsafeOperation
                                    { Category = UnsafeCall
                                      Reason = bodyState.ActiveUnsafeReason.Value
                                      EnclosingDeclaration = header.Name
                                      Authority = None
                                      Origin = token.Range }

                            Ok
                                { Kind = BoundFunctionAddress target.FunctionId
                                  Type = callableType
                                  Origin = token.Range }
                    | Some { Kind = CallableType _ }, Ok(Some _) ->
                        Error(
                            diagnostic
                                "SEM299"
                                services.Tree
                                token.Range
                                $"function '{token.Text}' does not satisfy the callable type"
                        )
                    | Some { Kind = CallableType _ }, Ok None ->
                        Error(diagnostic "SEM299" services.Tree token.Range $"unknown callable '{token.Text}'")
                    | Some { Kind = CFunctionPointerType(convention, parameterTypes, resultType) }, Ok(Some target) when
                        convention = (if
                                          target.Syntax.Attributes
                                          |> List.exists (fun attribute ->
                                              attribute.Text = "callconv(.WinApi)"
                                              || attribute.Text = "callconv(WinApi)")
                                      then
                                          WinApi
                                      else
                                          C)
                        && target.CExported
                        && target.GenericParameters.IsEmpty
                        && target.ParameterRoles |> List.forall ((=) Ordinary)
                        && target.ParameterModes |> List.forall ((=) Look)
                        && target.ParameterTypes = parameterTypes
                        && target.ResultType = resultType
                        && target.FailureType.IsNone
                        && target.ExecutionCeiling <> RequiresSuspending
                        ->
                        bindUnsafeOperation token.Range ExternCallback (fun () ->
                            { Kind = BoundFunctionAddress target.FunctionId
                              Type = bodyState.ExpectedType.Value
                              Origin = token.Range })
                    | Some { Kind = CFunctionPointerType _ }, Ok(Some _) ->
                        Error(
                            diagnostic
                                "SEM261"
                                services.Tree
                                token.Range
                                $"function '{token.Text}' does not match the capture-free C callback type"
                        )
                    | Some { Kind = CFunctionPointerType _ }, Ok None ->
                        Error(
                            diagnostic
                                "SEM261"
                                services.Tree
                                token.Range
                                $"no visible capture-free C export '{token.Text}' matches the callback type"
                        )
                    | _ -> Error(diagnostic "SEM015" services.Tree token.Range $"unknown value '{token.Text}'")
            | UnsafeExpression(reason, value, _) ->
                match reason with
                | None -> Error(diagnostic "SEM241" services.Tree range "unsafe requires a reason")
                | Some reason ->
                    let text = reason.Text.Trim('"')

                    match Ffi.unsafeReason true text with
                    | Error message -> Error(diagnostic "SEM241" services.Tree reason.Range message)
                    | Ok _ ->
                        let previous = bodyState.ActiveUnsafeReason
                        bodyState.ActiveUnsafeReason <- Some text

                        try
                            bindExpression value
                        finally
                            bodyState.ActiveUnsafeReason <- previous
            | PassingExpression(Take,
                                (CallExpression(MemberExpression(NameExpression receiver, Some methodName, _), [], _) as call),
                                _) when
                methodName.Text = "IntoIter"
                && (match bodyState.Locals.TryGetValue receiver.Text with
                    | true, local ->
                        tryDefinition local.Type
                        |> Option.exists (fun value ->
                            match value.Kind with
                            | ListType _ -> true
                            | _ -> false)
                    | _ -> false)
                ->
                bindExpression call
            | PassingExpression _ ->
                Error(diagnostic "SEM118" services.Tree range "change/take is only valid on a call argument")
            | LabeledExpression _ ->
                Error(diagnostic "SEM141" services.Tree range "argument label is only valid in a call")
            | PanicExpression _ ->
                validateMustDropExit false range

                Ok
                    { Kind = BoundPanic
                      Type = bodyState.ExpectedType |> Option.defaultValue bodyState.BodyResultType
                      Origin = range }
            | TrapExpression _ ->
                Ok
                    { Kind = BoundTrap
                      Type = bodyState.ExpectedType |> Option.defaultValue bodyState.BodyResultType
                      Origin = range }
            | FailExpression(valueSyntax, _) ->
                let previousExpected = bodyState.ExpectedType

                bodyState.ExpectedType <-
                    if bodyState.CaptureFailure then
                        None
                    else
                        bodyState.AmbientFailureType

                let failureValue = bindExpression valueSyntax
                bodyState.ExpectedType <- previousExpected

                failureValue
                |> Result.bind (fun value ->
                    match value.Kind with
                    | BoundLocal localId when not (isCopy Set.empty value.Type) ->
                        let local = bodyState.Locals.Values |> Seq.find (fun local -> local.Id = localId)

                        if bodyState.LookParameters.Contains localId then
                            Error(
                                diagnostic
                                    "SEM207"
                                    services.Tree
                                    range
                                    "Look parameter ownership cannot be transferred"
                            )
                        elif bodyState.DeferredLocals.Contains localId then
                            Error(
                                diagnostic "SEM155" services.Tree range "failure value is required by an active defer"
                            )
                        else
                            let cleanup = Map.tryFind localId bodyState.ArmedUses
                            local.Available <- false
                            local.Retirements <- local.Retirements + 1
                            bodyState.ArmedUses <- Map.remove localId bodyState.ArmedUses

                            Ok
                                { value with
                                    Kind = BoundTransfer(true, cleanup, value) }
                    | _ -> Ok value)
                |> Result.bind (fun value ->
                    let successType =
                        bodyState.ExpectedType |> Option.defaultValue bodyState.BodyResultType

                    let failureLocal, next = SemanticContext.addLocal bodyState.Context
                    bodyState.Context <- next

                    if bodyState.CaptureFailure then
                        Ok
                            { Kind = BoundFail(failureLocal, value, value.Type, BoundCapture)
                              Type = successType
                              Origin = range }
                    else
                        validateMustDropExit true range

                        match bodyState.AmbientFailureType with
                        | None ->
                            Error(diagnostic "SEM128" services.Tree range "fail requires a function with 'fails E'")
                        | Some ambient ->
                            services.ResolveFailureConversion value.Type ambient range
                            |> Result.map (fun conversion ->
                                { Kind = BoundFail(failureLocal, value, ambient, BoundPropagate conversion)
                                  Type = successType
                                  Origin = range }))
            | CatchExpression(operandSyntax, arms, _) ->
                let outer = localNames ()
                let operand, failureStates = bindCaptured bindExpression operandSyntax

                operand
                |> Result.bind (fun (operand: BoundExpression) ->
                    match capturedFailure operand with
                    | None ->
                        Error(diagnostic "SEM129" services.Tree range "catch requires one stable native failure type")
                    | Some failureType when
                        isMustDrop Set.empty failureType
                        && (arms
                            |> List.forall (fun arm ->
                                match arm.Pattern with
                                | WildcardPattern _ -> true
                                | _ -> false))
                        ->
                        Error(
                            diagnostic "SEM175" services.Tree range "catch cannot discard a resource-bearing failure"
                        )
                    | Some failureType ->
                        let errorLocal, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next
                        let internalName = $"$catch{LocalId.value errorLocal}"

                        bodyState.Locals.Add(
                            internalName,
                            { Id = errorLocal
                              Type = failureType
                              Mutable = false
                              Available = true
                              Retirements = 0
                              NoopEvidence = None
                              CallableEnvironmentObligation = false }
                        )

                        let token =
                            { Kind = Identifier
                              Text = internalName
                              Range = range }

                        let afterOperand = availability outer
                        let afterOperandUses = bodyState.ArmedUses

                        match failureStates with
                        | [] -> ()
                        | (first, firstUses) :: rest ->
                            for state, uses in rest do
                                if
                                    uses <> firstUses
                                    || (outer
                                        |> Set.exists (fun name ->
                                            requiresConsistentOwnership bodyState.Locals[name]
                                            && state[name] <> first[name]))
                                then
                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM169"
                                            services.Tree
                                            range
                                            "captured failure edges have different ownership"
                                    )

                            restoreAvailability (
                                afterOperand
                                |> Map.map (fun name _ -> failureStates |> List.forall (fun (state, _) -> state[name]))
                            )

                            bodyState.ArmedUses <- firstUses

                        let handler =
                            match bodyState.ExpectedType with
                            | Some expected ->
                                bindExpected
                                    expected
                                    bindExpression
                                    (MatchExpression(NameExpression token, arms, range))
                            | None when not (expressionDiverges operand) ->
                                bindExpected
                                    operand.Type
                                    bindExpression
                                    (MatchExpression(NameExpression token, arms, range))
                            | None -> bindExpression (MatchExpression(NameExpression token, arms, range))

                        let afterHandler = availability outer
                        let handlerDiverges = handler |> Result.toOption |> Option.exists expressionDiverges

                        bodyState.Locals.Remove internalName |> ignore

                        if handlerDiverges then
                            restoreAvailability afterOperand
                            bodyState.ArmedUses <- afterOperandUses
                        elif
                            afterOperand
                            |> Map.exists (fun name _ ->
                                requiresConsistentOwnership bodyState.Locals[name]
                                && afterOperand[name] <> afterHandler[name])
                        then
                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM169"
                                    services.Tree
                                    range
                                    "catch cannot conditionally consume MustDrop ownership"
                            )

                            restoreAvailability afterOperand

                        if not handlerDiverges then
                            restoreAvailability (
                                afterOperand |> Map.map (fun name available -> available && afterHandler[name])
                            )

                        if not handlerDiverges && bodyState.ArmedUses <> afterOperandUses then
                            bodyState.Errors.Add(
                                diagnostic "SEM169" services.Tree range "catch cannot conditionally consume a resource"
                            )

                            bodyState.ArmedUses <- afterOperandUses

                        handler
                        |> Result.bind (fun handler ->
                            let operand =
                                match bodyState.ExpectedType, operand.Kind with
                                | None, BoundFail _ -> { operand with Type = handler.Type }
                                | _ -> operand

                            if handler.Type <> operand.Type then
                                Error(
                                    diagnostic "SEM130" services.Tree range "catch handler has the wrong success type"
                                )
                            elif isBox operand.Type then
                                Error(
                                    diagnostic
                                        "SEM152"
                                        services.Tree
                                        range
                                        "Box-valued catch requires owner provenance"
                                )
                            else
                                let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next

                                match handler.Kind with
                                | BoundMatch({ Kind = BoundLocal subject }, _, [ arm ], _) ->
                                    match arm.Pattern, arm.Condition, arm.Value.Kind with
                                    | BoundBinding binding,
                                      None,
                                      BoundFail(_,
                                                { Kind = BoundLocal forwarded },
                                                ambient,
                                                BoundPropagate BoundFailureIdentity) when
                                        subject = errorLocal
                                        && binding = forwarded
                                        && ambient = failureType
                                        && bodyState.AmbientFailureType = Some failureType
                                        ->
                                        let operandEnd = TextRange.finish (expressionRange operandSyntax)

                                        services.RecordCanonicalFix
                                            { Id = "CAN001"
                                              Range =
                                                TextRange.create operandEnd (TextRange.finish range - operandEnd)
                                              Replacement = ""
                                              Message =
                                                "same-domain forwarding catch is identical to direct propagation"
                                              Facts =
                                                [ "proof", "identity-failure-propagation"; "function", header.Name ] }
                                    | _ -> ()
                                | _ -> ()

                                Ok
                                    { Kind = BoundCatch(operand, errorLocal, handler, resultLocal)
                                      Type = operand.Type
                                      Origin = range }))
            | AttemptExpression(operandSyntax, _) ->
                let operand, failureStates =
                    match bodyState.ExpectedType |> Option.bind resultShape with
                    | Some(_, okField, _, _) -> bindCaptured (bindExpected okField.Type bindExpression) operandSyntax
                    | None -> bindCaptured bindExpression operandSyntax

                operand
                |> Result.bind (fun (operand: BoundExpression) ->
                    let success = availability (localNames ())

                    for failure, uses in failureStates do
                        if
                            uses <> bodyState.ArmedUses
                            || (failure
                                |> Map.exists (fun name available ->
                                    bodyState.Locals.ContainsKey name
                                    && requiresConsistentOwnership bodyState.Locals[name]
                                    && available <> success[name]))
                        then
                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM169"
                                    services.Tree
                                    range
                                    "attempt success and failure have different ownership"
                            )

                    match capturedFailure operand with
                    | None ->
                        Error(
                            diagnostic "SEM131" services.Tree range "attempt requires one stable native failure type"
                        )
                    | Some failureType when isMustDrop Set.empty failureType ->
                        Error(diagnostic "SEM175" services.Tree range "attempt cannot hide a resource-bearing failure")
                    | Some failureType ->
                        services.RequestNamedGenericApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Result)
                            [ operand.Type; failureType ]
                        |> Option.bind (fun resultType ->
                            resultShape resultType
                            |> Option.map (fun (ok, _, error, _) -> resultType, ok.CaseId, error.CaseId))
                        |> function
                            | Some(resultType, okCase, errorCase) ->
                                let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next
                                let errorLocal, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next

                                Ok
                                    { Kind = BoundAttempt(operand, okCase, errorCase, resultLocal, errorLocal)
                                      Type = resultType
                                      Origin = range }
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM132"
                                        services.Tree
                                        range
                                        "attempt requires an ordinary Result[success,failure] union application"
                                ))
            | TryExpression(operandSyntax, _) ->
                match operandSyntax with
                | PassingExpression(Take, _, _) ->
                    Error(diagnostic "SEM136" services.Tree range "try consumes Result data; remove 'take'")
                | _ ->
                    bindExpression operandSyntax
                    |> Result.bind (fun operand ->
                        match resultShape operand.Type with
                        | None -> Error(diagnostic "SEM133" services.Tree range "try requires Result data")
                        | Some(ok, okField, error, errorField) ->
                            let retirement =
                                match operandSyntax with
                                | NameExpression _ when isCopy Set.empty operand.Type -> Ok()
                                | NameExpression token ->
                                    match bodyState.Locals.TryGetValue token.Text with
                                    | true, local when bodyState.DeferredLocals.Contains local.Id ->
                                        Error(
                                            diagnostic
                                                "SEM155"
                                                services.Tree
                                                token.Range
                                                $"binding '{token.Text}' is required by an active defer"
                                        )
                                    | true, local when
                                        parameters
                                        |> List.tryFind (fun parameter -> parameter.LocalId = local.Id)
                                        |> Option.exists (fun parameter -> parameter.Mode <> Take)
                                        ->
                                        Error(
                                            diagnostic
                                                "SEM207"
                                                services.Tree
                                                token.Range
                                                "consuming Result transition requires Take authority"
                                        )
                                    | true, local when local.Available ->
                                        local.Available <- false
                                        local.Retirements <- local.Retirements + 1
                                        Ok()
                                    | true, _ ->
                                        Error(
                                            diagnostic
                                                "SEM117"
                                                services.Tree
                                                token.Range
                                                $"binding '{token.Text}' was retired"
                                        )
                                    | _ ->
                                        Error(
                                            diagnostic
                                                "SEM015"
                                                services.Tree
                                                token.Range
                                                $"unknown value '{token.Text}'"
                                        )
                                | _ -> Ok()

                            retirement
                            |> Result.bind (fun () ->
                                let failure =
                                    if bodyState.CaptureFailure then
                                        Ok BoundCapture
                                    else
                                        match bodyState.AmbientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM134"
                                                    services.Tree
                                                    range
                                                    "try requires a function with 'fails E'"
                                            )
                                        | Some ambient ->
                                            services.ResolveFailureConversion errorField.Type ambient range
                                            |> Result.map (fun conversion ->
                                                validateMustDropExit true range
                                                BoundPropagate conversion)

                                failure
                                |> Result.map (fun failure ->
                                    let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next

                                    { Kind =
                                        BoundTryResult(
                                            operand,
                                            ok.CaseId,
                                            okField.FieldId,
                                            error.CaseId,
                                            errorField.FieldId,
                                            resultLocal,
                                            errorField.Type,
                                            failure
                                        )
                                      Type = okField.Type
                                      Origin = range })))
            | UnaryExpression(Negate, operand, _) ->
                let typeId = bodyState.ExpectedType |> Option.defaultValue builtins.I32

                let minimumLiteral =
                    match operand with
                    | IntegerExpression token ->
                        match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, 2147483648UL when typeId = builtins.I32 -> Some(BoundInt32Constant Int32.MinValue)
                        | true, 9223372036854775808UL when typeId = builtins.I64 ->
                            Some(BoundInt64Constant Int64.MinValue)
                        | _ -> None
                    | _ -> None

                match minimumLiteral with
                | Some constant ->
                    Ok
                        { Kind = constant
                          Type = typeId
                          Origin = range }
                | None ->
                    match bindExpression operand |> Result.map readCopyView with
                    | Ok operand when operand.Type = builtins.I32 || operand.Type = builtins.I64 ->
                        Ok
                            { Kind = BoundUnary(BoundNegate, operand)
                              Type = operand.Type
                              Origin = range }
                    | Ok _ -> Error(diagnostic "SEM016" services.Tree range "negation requires a signed integer")
                    | Error problem -> Error problem
            | UnaryExpression(Not, _, _)
            | BinaryExpression(_, (And | Or), _, _) ->
                let before = localNames ()
                let bound = bindCondition syntax
                restoreLocals before
                bound
            | BinaryExpression _ -> invalidOp "nonlogical binary expression bypassed its binding dispatcher"
            | CallExpression(BracketExpression(MemberExpression(receiverSyntax, Some methodName, _), [ targetType ], _),
                             [],
                             _) when methodName.Text = "Reinterpret" ->
                bindWithoutExpected bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match tryDefinition receiver.Type with
                    | Some { Kind = RawPointerType((OutValue | OutPointer | Uninitialized), _) } ->
                        Error(
                            diagnostic
                                "SEM258"
                                services.Tree
                                range
                                "initialization-state pointers cannot be reinterpreted"
                        )
                    | Some { Kind = RawPointerType(kind, _) } ->
                        (match targetType.Tokens with
                         | [ name ] when name.Kind = Identifier ->
                             services.ResolveTypeExpression (bodyConstantScope bodyState) (NameExpression name)
                         | [ name; dot; associated ] when
                             name.Kind = Identifier && dot.Kind = Dot && associated.Kind = Identifier
                             ->
                             services.ResolveType
                                 (bodyConstantScope bodyState)
                                 (Some
                                     { Boundary = NamedTypeSyntax
                                       Name = Some name
                                       Arguments = []
                                       Associated = Some associated
                                       FixedArray = None
                                       Range = targetType.Range })
                         | _ ->
                             Error(
                                 diagnostic
                                     "SEM259"
                                     services.Tree
                                     targetType.Range
                                     "Reinterpret target must be a named pointee type"
                             ))
                        |> Result.bind (fun payload ->
                            let template =
                                match kind with
                                | ReadPointer -> Some BuiltinPtr
                                | MutablePointer -> Some BuiltinMutPtr
                                | NullableReadPointer -> Some BuiltinNullablePtr
                                | NullableMutablePointer -> Some BuiltinNullableMutPtr
                                | OutValue
                                | OutPointer
                                | Uninitialized -> None

                            match template with
                            | Some template ->
                                bindUnsafeOperation range PointerReinterpret (fun () ->
                                    { Kind = BoundUnary(BoundPointerReinterpret, receiver)
                                      Type = services.RequestBuiltinApplication template payload
                                      Origin = range })
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM258"
                                        services.Tree
                                        range
                                        "initialization-state pointers cannot be reinterpreted"
                                ))
                    | _ -> Error(diagnostic "SEM258" services.Tree range "Reinterpret requires a raw pointer"))
            | CallExpression(MemberExpression(receiverSyntax, Some methodName, _), [], _) when
                methodName.Text = "Nullable"
                ->
                bindWithoutExpected bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match tryDefinition receiver.Type with
                    | Some { Kind = RawPointerType(ReadPointer, payload) } ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundPointerNullable, receiver)
                              Type = services.RequestBuiltinApplication BuiltinNullablePtr payload
                              Origin = range })
                    | Some { Kind = RawPointerType(MutablePointer, payload) } ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundPointerNullable, receiver)
                              Type = services.RequestBuiltinApplication BuiltinNullableMutPtr payload
                              Origin = range })
                    | _ -> Error(diagnostic "SEM258" services.Tree range "Nullable requires a non-null raw pointer"))
            | CallExpression(MemberExpression(receiverSyntax, Some methodName, _), [], _) when
                methodName.Text = "IsNotNull"
                ->
                bindWithoutExpected bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match tryDefinition receiver.Type with
                    | Some { Kind = RawPointerType((NullableReadPointer | NullableMutablePointer), _) } ->
                        bindUnsafeOperation range RawPointerDeref (fun () ->
                            { Kind = BoundUnary(BoundPointerIsNotNull, receiver)
                              Type = builtins.Bool
                              Origin = range })
                    | _ -> Error(diagnostic "SEM258" services.Tree range "IsNotNull requires a nullable raw pointer"))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ pointer ], _) when
                methodName.Text = "FromRaw"
                && (typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.View
                    || typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.MutView)
                ->
                bindWithoutExpected bindExpression pointer
                |> Result.bind (fun pointer ->
                    match typeName.Text, tryDefinition pointer.Type with
                    | name, Some { Kind = RawPointerType(ReadPointer, payload) } when
                        name = BuiltinTypeIdentity.name BuiltinTypeIdentity.View
                        ->
                        bindUnsafeReconstruction range (fun evidence ->
                            { Kind = BoundUnary(BoundViewFromRaw evidence, pointer)
                              Type = services.RequestBuiltinApplication BuiltinView payload
                              Origin = range })
                    | name, Some { Kind = RawPointerType(MutablePointer, payload) } when
                        name = BuiltinTypeIdentity.name BuiltinTypeIdentity.MutView
                        ->
                        bindUnsafeReconstruction range (fun evidence ->
                            { Kind = BoundUnary(BoundMutViewFromRaw evidence, pointer)
                              Type = services.RequestBuiltinApplication BuiltinMutView payload
                              Origin = range })
                    | _ ->
                        Error(
                            diagnostic
                                "SEM312"
                                services.Tree
                                range
                                $"{typeName.Text}.FromRaw requires its matching typed raw pointer"
                        ))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ pointer; count ], _) when
                methodName.Text = "FromRaw"
                && (typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.Span
                    || typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.MutableSpan)
                ->
                bindWithoutExpected bindExpression pointer
                |> Result.bind (fun pointer ->
                    bindExpected builtins.USize bindExpression count
                    |> Result.bind (fun count ->
                        match typeName.Text, tryDefinition pointer.Type with
                        | name, Some { Kind = RawPointerType(ReadPointer, payload) } when
                            name = BuiltinTypeIdentity.name BuiltinTypeIdentity.Span
                            ->
                            bindUnsafeReconstruction range (fun evidence ->
                                { Kind = BoundBinary(pointer, BoundSpanFromRaw evidence, count)
                                  Type = services.RequestBuiltinApplication BuiltinSpan payload
                                  Origin = range })
                        | name, Some { Kind = RawPointerType(MutablePointer, payload) } when
                            name = BuiltinTypeIdentity.name BuiltinTypeIdentity.MutableSpan
                            ->
                            bindUnsafeReconstruction range (fun evidence ->
                                { Kind = BoundBinary(pointer, BoundMutableSpanFromRaw evidence, count)
                                  Type = services.RequestBuiltinApplication BuiltinMutableSpan payload
                                  Origin = range })
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM312"
                                    services.Tree
                                    range
                                    $"{typeName.Text}.FromRaw requires its matching typed raw pointer and usize count"
                            )))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.StringView
                && methodName.Text = "FromTrustedUtf8"
                ->
                bindExpression argument
                |> Result.bind (fun value ->
                    match tryDefinition value.Type with
                    | Some { Kind = SpanType payload } when payload = builtins.U8 ->
                        bindUnsafeOperation range TrustedIntrinsic (fun () ->
                            { Kind = BoundUnary(BoundSpanUtf8View, value)
                              Type = builtins.StringView
                              Origin = range })
                    | _ ->
                        Error(diagnostic "SEM205" services.Tree range "StringView.FromTrustedUtf8 requires Span[u8]"))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.USize
                && methodName.Text = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.From
                ->
                bindExpression argument
                |> Result.bind (fun value ->
                    let value =
                        match tryDefinition value.Type with
                        | Some { Kind = ViewType payload } when
                            isCopy Set.empty payload && (payload = builtins.U8 || payload = builtins.U32)
                            ->
                            { Kind = BoundUnary(BoundViewRead, value)
                              Type = payload
                              Origin = value.Origin }
                        | _ -> value

                    if value.Type = builtins.U8 then
                        Ok
                            { Kind = BoundUnary(BoundUSizeFromU8, value)
                              Type = builtins.USize
                              Origin = range }
                    elif value.Type = builtins.U32 then
                        Ok
                            { Kind = BoundUnary(BoundUSizeFromU32, value)
                              Type = builtins.USize
                              Origin = range }
                    else
                        Error(diagnostic "SEM205" services.Tree range "usize.From requires u8 or u32"))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.U16
                && methodName.Text = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.From
                ->
                bindExpected builtins.U8 bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundU16FromU8, value)
                      Type = builtins.U16
                      Origin = range })
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.U32
                && methodName.Text = "Truncate"
                ->
                bindExpected builtins.USize bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundU32TruncateUSize, value)
                      Type = builtins.U32
                      Origin = range })
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.I32
                && methodName.Text = "Truncate"
                ->
                bindExpected builtins.U32 bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundI32TruncateU32, value)
                      Type = builtins.I32
                      Origin = range })
            | CallExpression(MemberExpression(MemberExpression(NameExpression namespaceName, Some typeName, _),
                                              Some methodName,
                                              _),
                             [ argument ],
                             _) when namespaceName.Text = "C" && typeName.Text = "Size" && methodName.Text = "From" ->
                bindExpected builtins.USize bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundCSizeFromUSize, value)
                      Type = builtins.CSize
                      Origin = range })
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.USize
                && methodName.Text = "Truncate"
                ->
                bindExpected builtins.I64 bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundUSizeTruncateI64, value)
                      Type = builtins.USize
                      Origin = range })
            | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                             [],
                             _) when bodyState.Locals.ContainsKey receiverName.Text ->
                let local = bodyState.Locals[receiverName.Text]

                let sharedMember =
                    tryDefinition local.Type
                    |> Option.bind (fun definition -> Ownership.trySharedMember definition.Kind methodName.Text)

                match tryDefinition local.Type, methodName.Text with
                | Some { Kind = RawPointerType((ReadPointer | MutablePointer), payload) }, "Read" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range RawPointerDeref (fun () ->
                            { Kind = BoundUnary(BoundPointerRead, receiver)
                              Type = payload
                              Origin = range }))
                | Some { Kind = RawPointerType(MutablePointer, payload) }, "Take" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range RawPointerDeref (fun () ->
                            { Kind = BoundUnary(BoundPointerTake, receiver)
                              Type = payload
                              Origin = range }))
                | Some { Kind = RawPointerType(NullableReadPointer, payload) }, "AssumeNonNull" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range AssumeNonNull (fun () ->
                            { Kind = BoundUnary(BoundAssumeNonNull, receiver)
                              Type = services.RequestBuiltinApplication BuiltinPtr payload
                              Origin = range }))
                | Some { Kind = RawPointerType(NullableMutablePointer, payload) }, "AssumeNonNull" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range AssumeNonNull (fun () ->
                            { Kind = BoundUnary(BoundAssumeNonNull, receiver)
                              Type = services.RequestBuiltinApplication BuiltinMutPtr payload
                              Origin = range }))
                | Some { Kind = RawPointerType((OutValue | OutPointer), payload) }, "Take" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range OutPointerTake (fun () ->
                            local.Available <- false
                            local.Retirements <- local.Retirements + 1

                            { Kind = BoundUnary(BoundOutTake, receiver)
                              Type = payload
                              Origin = range }))
                | Some { Kind = RawPointerType(Uninitialized, payload) }, "AssumeInit" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range UninitAssume (fun () ->
                            local.Available <- false
                            local.Retirements <- local.Retirements + 1

                            { Kind = BoundUnary(BoundAssumeInit, receiver)
                              Type = payload
                              Origin = range }))
                | None, "Count" when services.TryFixedArray local.Type |> Option.isSome ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | None, "AsSpan" when services.TryFixedArray local.Type |> Option.isSome ->
                    let array = services.TryFixedArray local.Type |> Option.get

                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayAsSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan array.ElementTypeId
                          Origin = range })
                | None, "Iter" when services.TryFixedArray local.Type |> Option.isSome ->
                    let array = services.TryFixedArray local.Type |> Option.get

                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayAsSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan array.ElementTypeId
                          Origin = range })
                | None, ("AsMutableSpan" | "Mut") when
                    services.TryFixedArray local.Type |> Option.isSome && not local.Mutable
                    ->
                    Error(diagnostic "SEM202" services.Tree range "mutable fixed-array access requires a mutable array")
                | None, ("AsMutableSpan" | "Mut") when services.TryFixedArray local.Type |> Option.isSome ->
                    let array = services.TryFixedArray local.Type |> Option.get

                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayAsMutableSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinMutableSpan array.ElementTypeId
                          Origin = range })
                | None, "IntoIter" when
                    services.TryFixedArray local.Type |> Option.isSome
                    && bodyState.DeferredLocals.Contains local.Id
                    ->
                    Error(
                        diagnostic
                            "SEM155"
                            services.Tree
                            range
                            $"binding '{receiverName.Text}' is required by an active defer"
                    )
                | None, "IntoIter" when services.TryFixedArray local.Type |> Option.isSome ->
                    let array = services.TryFixedArray local.Type |> Option.get

                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindDischarge "fixed-array IntoIter" array.ElementTypeId []
                        |> Result.map (fun discharge ->
                            let iteratorType = services.RequestFixedArrayIterator array.ElementTypeId local.Type

                            let receiver =
                                if isCopy Set.empty local.Type then
                                    receiver
                                else
                                    let disarm = Map.tryFind local.Id bodyState.ArmedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

                                    { Kind = BoundTransfer(true, disarm, receiver)
                                      Type = receiver.Type
                                      Origin = range }

                            { Kind = BoundBinary(receiver, BoundFixedArrayIntoIter, discharge)
                              Type = iteratorType
                              Origin = range }))
                | None, "ByteLength" when local.Type = builtins.StringView ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundStringByteCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | None, "AsBytes" when local.Type = builtins.StringView ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundStringAsBytes, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan builtins.U8
                          Origin = range })
                | _, _ when sharedMember.IsSome ->
                    match sharedMember.Value with
                    | GetShared payloadType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSharedGet, receiver)
                              Type = services.RequestBuiltinApplication BuiltinView payloadType
                              Origin = range })
                    | RetainShared ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSharedRetain, receiver)
                              Type = local.Type
                              Origin = range })
                    | DowngradeShared payloadType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSharedDowngrade, receiver)
                              Type = services.RequestBuiltinApplication BuiltinWeak payloadType
                              Origin = range })
                    | UpgradeWeak payloadType ->
                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                (services.RequestBuiltinApplication BuiltinShared payloadType)
                        with
                        | Some resultType ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.map (fun receiver ->
                                { Kind = BoundUnary(BoundWeakUpgrade, receiver)
                                  Type = resultType
                                  Origin = range })
                        | None ->
                            Error(diagnostic "SEM206" services.Tree range "Weak.Upgrade requires Option[Shared[T]]")
                    | (ReleaseShared | ReleaseWeak) as operation ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            let cleanup = Map.tryFind local.Id bodyState.ArmedUses
                            local.Available <- false
                            local.Retirements <- local.Retirements + 1
                            bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

                            { Kind =
                                BoundUnary(
                                    (if operation = ReleaseShared then
                                         BoundSharedRelease
                                     else
                                         BoundWeakRelease),
                                    { Kind = BoundTransfer(true, cleanup, receiver)
                                      Type = receiver.Type
                                      Origin = range }
                                )
                              Type = builtins.Unit
                              Origin = range })
                | Some { Kind = BoxType payloadType }, "Get" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundBoxGet, receiver)
                          Type = services.RequestBuiltinApplication BuiltinView payloadType
                          Origin = range })
                | Some { Kind = BoxType payloadType }, "GetMut" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "Box.GetMut requires a mutable owner")
                | Some { Kind = BoxType payloadType }, "GetMut" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundBoxGetMut, receiver)
                          Type = services.RequestBuiltinApplication BuiltinMutView payloadType
                          Origin = range })
                | Some { Kind = SpanType _ }, "Count" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSpanCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = MutableSpanType _ }, "Count" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = MutableSpanType payloadType }, "AsSpan" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanAsSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = SpanType payloadType }, "AsPointer" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundSpanAsPointer, receiver)
                              Type = services.RequestBuiltinApplication BuiltinPtr payloadType
                              Origin = range }))
                | Some { Kind = MutableSpanType payloadType }, "AsPointer" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundMutableSpanAsPointer, receiver)
                              Type = services.RequestBuiltinApplication BuiltinMutPtr payloadType
                              Origin = range }))
                | Some { Kind = SpanType _ }, "Iter" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSpanIter, receiver)
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = MutableSpanType payloadType }, "Iter" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanIter, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = MutableSpanType _ }, "Mut" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "MutableSpan.Mut requires a mutable span")
                | Some { Kind = MutableSpanType _ }, "Mut" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanMut, receiver)
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = SpanType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "Span iterator Next requires a mutable iterator")
                | Some { Kind = SpanType payloadType }, "Next" ->
                    let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSpanNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" services.Tree range "Span.Next requires Option[T]")
                | Some { Kind = MutableSpanType payloadType }, "Next" when not local.Mutable ->
                    Error(
                        diagnostic "SEM202" services.Tree range "MutableSpan iterator Next requires a mutable iterator"
                    )
                | Some { Kind = MutableSpanType payloadType }, "Next" ->
                    let viewType = services.RequestBuiltinApplication BuiltinMutView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundMutableSpanNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" services.Tree range "MutableSpan.Next requires Option[T]")
                | Some { Kind = ListType _ }, "Count"
                | Some { Kind = OwnedArrayType _ }, "Count" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = ListType _ }, "Capacity" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListCapacity, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = ListType _ }, "IsEmpty"
                | Some { Kind = OwnedArrayType _ }, "IsEmpty" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListIsEmpty, receiver)
                          Type = builtins.Bool
                          Origin = range })
                | Some { Kind = ListType payloadType }, "AsSpan"
                | Some { Kind = OwnedArrayType payloadType }, "AsSpan" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "AsMutableSpan"
                | Some { Kind = OwnedArrayType _ }, "AsMutableSpan" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "AsMutableSpan requires a mutable collection")
                | Some { Kind = ListType payloadType }, "AsMutableSpan"
                | Some { Kind = OwnedArrayType payloadType }, "AsMutableSpan" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | Some { Kind = OwnedArrayType _ }, "StablePointer" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "StablePointer requires a mutable OwnedArray")
                | Some { Kind = OwnedArrayType payloadType }, "StablePointer" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundOwnedArrayAsPointer, receiver)
                              Type = services.RequestBuiltinApplication BuiltinMutPtr payloadType
                              Origin = range }))
                | Some { Kind = ListType payloadType }, "Iter"
                | Some { Kind = OwnedArrayType payloadType }, "Iter" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "Mut"
                | Some { Kind = OwnedArrayType _ }, "Mut" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "Mut requires a mutable collection")
                | Some { Kind = ListType payloadType }, "Mut"
                | Some { Kind = OwnedArrayType payloadType }, "Mut" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "DischargeRemaining"
                | Some { Kind = OwnedArrayType _ }, "DischargeRemaining" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        let disarm = Map.tryFind local.Id bodyState.ArmedUses
                        local.Available <- false
                        local.Retirements <- local.Retirements + 1
                        bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

                        { Kind =
                            BoundUnary(
                                BoundListDischargeRemaining,
                                { Kind = BoundTransfer(true, disarm, receiver)
                                  Type = receiver.Type
                                  Origin = range }
                            )
                          Type = builtins.Unit
                          Origin = range })
                | Some { Kind = ListType _ }, "IntoIter"
                | Some { Kind = OwnedArrayType _ }, "IntoIter" when bodyState.DeferredLocals.Contains local.Id ->
                    Error(
                        diagnostic
                            "SEM155"
                            services.Tree
                            range
                            $"binding '{receiverName.Text}' is required by an active defer"
                    )
                | Some { Kind = ListType _ }, "IntoIter"
                | Some { Kind = OwnedArrayType _ }, "IntoIter" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        let disarm = Map.tryFind local.Id bodyState.ArmedUses
                        local.Available <- false
                        local.Retirements <- local.Retirements + 1
                        bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

                        { Kind =
                            BoundUnary(
                                BoundListIntoIter,
                                { Kind = BoundTransfer(true, disarm, receiver)
                                  Type = receiver.Type
                                  Origin = range }
                            )
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = ListType payloadType }, "Next"
                | Some { Kind = OwnedArrayType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "owning iterator Next requires a mutable iterator")
                | Some { Kind = ListType payloadType }, "Next"
                | Some { Kind = OwnedArrayType payloadType }, "Next" ->
                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            payloadType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundListNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" services.Tree range "List.Next requires Option[T]")
                | Some { Kind = SmallListType _ }, "IntoIter" when bodyState.DeferredLocals.Contains local.Id ->
                    Error(
                        diagnostic
                            "SEM155"
                            services.Tree
                            range
                            $"binding '{receiverName.Text}' is required by an active defer"
                    )
                | Some { Kind = SmallListType _ }, "IntoIter" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        let iteratorType =
                            services.RequestBuiltinApplication BuiltinSmallListIterator receiver.Type

                        { Kind =
                            BoundUnary(
                                BoundSmallListIntoIter,
                                if isCopy Set.empty local.Type then
                                    receiver
                                else
                                    let disarm = Map.tryFind local.Id bodyState.ArmedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

                                    { Kind = BoundTransfer(true, disarm, receiver)
                                      Type = receiver.Type
                                      Origin = range }
                            )
                          Type = iteratorType
                          Origin = range })
                | Some { Kind = SmallListIteratorType _ }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "SmallList iterator Next requires a mutable iterator")
                | Some { Kind = SmallListIteratorType representation }, "Next" ->
                    let payloadType =
                        match tryDefinition representation with
                        | Some { Kind = SmallListType(payload, _, _) } -> payload
                        | _ -> invalidOp "authenticated SmallList iterator has no SmallList representation"

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            payloadType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind =
                                BoundBinary(
                                    receiver,
                                    BoundSmallListRemove,
                                    { Kind = BoundUnsignedConstant 0UL
                                      Type = builtins.USize
                                      Origin = range }
                                )
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" services.Tree range "SmallList.Next requires Option[T]")
                | Some { Kind = SmallListType(_, _, _) }, "Count" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = SmallListType(_, _, _) }, "Capacity" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListCapacity, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = SmallListType(_, _, _) }, "IsEmpty" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind =
                            BoundBinary(
                                { Kind = BoundUnary(BoundSmallListCount, receiver)
                                  Type = builtins.USize
                                  Origin = range },
                                BoundEqual,
                                { Kind = BoundUnsignedConstant 0UL
                                  Type = builtins.USize
                                  Origin = range }
                            )
                          Type = builtins.Bool
                          Origin = range })
                | Some { Kind = SmallListType _ }, "Clear" when not local.Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "SmallList.Clear requires a mutable collection")
                | Some { Kind = SmallListType _ }, "Clear" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListClear, receiver)
                          Type = builtins.Unit
                          Origin = range })
                | Some { Kind = SmallListType(payloadType, _, _) }, "AsSpan"
                | Some { Kind = SmallListType(payloadType, _, _) }, "Iter" ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListAsSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = SmallListType(_, _, _) }, ("AsMutableSpan" | "Mut") when not local.Mutable ->
                    Error(
                        diagnostic "SEM202" services.Tree range "mutable SmallList access requires a mutable collection"
                    )
                | Some { Kind = SmallListType(payloadType, _, _) }, ("AsMutableSpan" | "Mut") ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListAsMutableSpan, receiver)
                          Type = services.RequestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | _ ->
                    match resolveOwned true local.Type methodName with
                    | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindInferredCall
                            methodName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            [ receiver ]
                    | Ok(Some target) ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindCall methodName target [ receiver ]
                    | Ok None -> bindInterfaceReceiverCall local.Type receiverSyntax methodName []
                    | Error problem -> Error problem
            | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                             arguments,
                             _) when bodyState.Locals.ContainsKey receiverName.Text ->
                let receiverType = bodyState.Locals[receiverName.Text].Type

                let bindSpanAccess operation resultType index =
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindExpected builtins.USize bindExpression index
                        |> Result.map (fun index ->
                            { Kind = BoundBinary(receiver, operation, index)
                              Type = resultType
                              Origin = range }))

                let bindSpanSplit resultType index =
                    bindOrdinaryTransfer receiverType None (PassingExpression(Take, receiverSyntax, range))
                    |> Result.bind (fun receiver ->
                        bindExpected builtins.USize bindExpression index
                        |> Result.map (fun index ->
                            { Kind = BoundBinary(receiver, BoundMutableSpanSplitAt, index)
                              Type = resultType
                              Origin = range }))

                match tryDefinition receiverType, methodName.Text, arguments with
                | Some { Kind = AtomicType payloadType }, _, _ ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver -> bindAtomicMethod receiver methodName arguments payloadType)
                | Some { Kind = ViewType atomicType }, _, _
                | Some { Kind = MutViewType atomicType }, _, _ ->
                    match tryDefinition atomicType with
                    | Some { Kind = AtomicType payloadType } ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver -> bindAtomicMethod receiver methodName arguments payloadType)
                    | _ ->
                        Error(
                            diagnostic
                                "SEM039"
                                services.Tree
                                methodName.Range
                                $"type has no function '{methodName.Text}'"
                        )
                | Some { Kind = RawPointerType((ReadPointer | MutablePointer), _) }, "Offset", [ index ] ->
                    bindExpected builtins.USize bindExpression index
                    |> Result.bind (fun index ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindUnsafeOperation range RawPointerArithmetic (fun () ->
                                { Kind = BoundBinary(receiver, BoundPointerOffset, index)
                                  Type = receiverType
                                  Origin = range })))
                | Some { Kind = RawPointerType(MutablePointer, payload) }, "Write", [ value ] ->
                    bindExpected payload bindExpression value
                    |> Result.bind (fun value ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindUnsafeOperation range RawPointerDeref (fun () ->
                                { Kind = BoundBinary(receiver, BoundPointerWrite, value)
                                  Type = builtins.Unit
                                  Origin = range })))
                | None, "GetChecked", [ index ] when services.TryFixedArray receiverType |> Option.isSome ->
                    let array = services.TryFixedArray receiverType |> Option.get
                    let viewType = services.RequestBuiltinApplication BuiltinView array.ElementTypeId

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType -> bindSpanAccess BoundFixedArrayGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" services.Tree range "fixed-array GetChecked requires Option[T]")
                | None, "GetMutChecked", _ when
                    services.TryFixedArray receiverType |> Option.isSome
                    && not bodyState.Locals[receiverName.Text].Mutable
                    ->
                    Error(diagnostic "SEM202" services.Tree range "fixed-array GetMutChecked requires a mutable array")
                | None, "GetMutChecked", [ index ] when services.TryFixedArray receiverType |> Option.isSome ->
                    let array = services.TryFixedArray receiverType |> Option.get
                    let viewType = services.RequestBuiltinApplication BuiltinMutView array.ElementTypeId

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType -> bindSpanAccess BoundFixedArrayGetMutChecked resultType index
                    | None ->
                        Error(diagnostic "SEM206" services.Tree range "fixed-array GetMutChecked requires Option[T]")
                | None, "GetByteChecked", [ index ] when receiverType = builtins.StringView ->
                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            builtins.U8
                    with
                    | Some resultType -> bindSpanAccess BoundStringGetByteChecked resultType index
                    | None ->
                        Error(diagnostic "SEM206" services.Tree range "StringView.GetByteChecked requires Option[T]")
                | Some { Kind = SpanType payloadType }, "GetChecked", [ index ] ->
                    let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType -> bindSpanAccess BoundSpanGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" services.Tree range "Span.GetChecked requires Option[T]")
                | Some { Kind = SpanType _ }, "Prefix", [ count ] -> bindSpanAccess BoundSpanPrefix receiverType count
                | Some { Kind = MutableSpanType payloadType }, "GetChecked", [ index ] ->
                    let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType -> bindSpanAccess BoundMutableSpanGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" services.Tree range "MutableSpan.GetChecked requires Option[T]")
                | Some { Kind = MutableSpanType _ }, "GetMutChecked", _ when
                    not bodyState.Locals[receiverName.Text].Mutable
                    ->
                    Error(diagnostic "SEM202" services.Tree range "MutableSpan.GetMutChecked requires a mutable span")
                | Some { Kind = MutableSpanType payloadType }, "GetMutChecked", [ index ] ->
                    let viewType = services.RequestBuiltinApplication BuiltinMutView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType -> bindSpanAccess BoundMutableSpanGetMutChecked resultType index
                    | None ->
                        Error(diagnostic "SEM206" services.Tree range "MutableSpan.GetMutChecked requires Option[T]")
                | Some { Kind = MutableSpanType _ }, "SplitAtMut", _ when
                    not bodyState.Locals[receiverName.Text].Mutable
                    ->
                    Error(diagnostic "SEM202" services.Tree range "MutableSpan.SplitAtMut requires a mutable span")
                | Some { Kind = MutableSpanType _ }, "SplitAtMut", [ index ] ->
                    bindSpanSplit (services.RequestTupleType [ receiverType; receiverType ]) index
                | Some { Kind = ListType payloadType }, "GetChecked", [ index ]
                | Some { Kind = OwnedArrayType payloadType }, "GetChecked", [ index ] ->
                    let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType -> bindSpanAccess BoundListGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" services.Tree range "List.GetChecked requires Option[T]")
                | Some { Kind = OwnedArrayType _ }, "GetMutChecked", _ when
                    not bodyState.Locals[receiverName.Text].Mutable
                    ->
                    Error(
                        diagnostic "SEM202" services.Tree range "OwnedArray.GetMutChecked requires a mutable collection"
                    )
                | Some { Kind = OwnedArrayType payloadType }, "GetMutChecked", [ index ] ->
                    let viewType = services.RequestBuiltinApplication BuiltinMutView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                                          Type = services.RequestBuiltinApplication BuiltinMutableSpan payloadType
                                          Origin = range },
                                        BoundMutableSpanGetMutChecked,
                                        index
                                    )
                                  Type = resultType
                                  Origin = range }))
                    | None ->
                        Error(diagnostic "SEM206" services.Tree range "OwnedArray.GetMutChecked requires Option[T]")
                | Some { Kind = SmallListType(payloadType, _, _) }, "GetChecked", [ index ] ->
                    let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundSmallListAsSpan, receiver)
                                          Type = services.RequestBuiltinApplication BuiltinSpan payloadType
                                          Origin = range },
                                        BoundSpanGetChecked,
                                        index
                                    )
                                  Type = resultType
                                  Origin = range }))
                    | None -> Error(diagnostic "SEM206" services.Tree range "SmallList.GetChecked requires Option[T]")
                | Some { Kind = SmallListType _ }, "GetMutChecked", _ when
                    not bodyState.Locals[receiverName.Text].Mutable
                    ->
                    Error(
                        diagnostic "SEM202" services.Tree range "SmallList.GetMutChecked requires a mutable collection"
                    )
                | Some { Kind = SmallListType(payloadType, _, _) }, "GetMutChecked", [ index ] ->
                    let viewType = services.RequestBuiltinApplication BuiltinMutView payloadType

                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            viewType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundSmallListAsMutableSpan, receiver)
                                          Type = services.RequestBuiltinApplication BuiltinMutableSpan payloadType
                                          Origin = range },
                                        BoundMutableSpanGetMutChecked,
                                        index
                                    )
                                  Type = resultType
                                  Origin = range }))
                    | None ->
                        Error(diagnostic "SEM206" services.Tree range "SmallList.GetMutChecked requires Option[T]")
                | Some { Kind = SmallListType _ }, "Remove", _ when not bodyState.Locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "SmallList.Remove requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Remove", [ index ] ->
                    match
                        services.RequestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            payloadType
                    with
                    | Some resultType ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind = BoundBinary(receiver, BoundSmallListRemove, index)
                                  Type = resultType
                                  Origin = range }))
                    | None -> Error(diagnostic "SEM206" services.Tree range "SmallList.Remove requires Option[T]")
                | Some { Kind = SmallListType _ }, "Drain", _ when not bodyState.Locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "SmallList.Drain requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Drain", _ ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver -> bindSmallListDrain range payloadType receiver arguments)
                | Some { Kind = SmallListType _ }, "Set", _
                | Some { Kind = OwnedArrayType _ }, "Set", _ when not bodyState.Locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "Set requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Set", [ index; value ]
                | Some { Kind = OwnedArrayType payloadType }, "Set", [ index; value ] ->
                    match
                        Map.tryFind BoundsErrorType services.AuthenticatedTypes
                        |> Option.bind (services.RequestRejectedApplication payloadType)
                    with
                    | None -> Error(diagnostic "SEM206" services.Tree range "Set requires Rejected[T,BoundsError]")
                    | Some(rejectedType, valueField, errorField) ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.bind (fun index ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    let failure =
                                        if bodyState.CaptureFailure then
                                            Ok BoundCapture
                                        else
                                            match bodyState.AmbientFailureType with
                                            | None ->
                                                Error(
                                                    diagnostic
                                                        "SEM127"
                                                        services.Tree
                                                        range
                                                        "call to failing function 'Set' requires catch or attempt"
                                                )
                                            | Some ambient ->
                                                services.ResolveFailureConversion rejectedType ambient range
                                                |> Result.map (fun conversion ->
                                                    validateMustDropExit true range
                                                    BoundPropagate conversion)

                                    failure
                                    |> Result.map (fun failure ->
                                        { Kind =
                                            BoundSmallListSet(
                                                receiver,
                                                index,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                          Type = payloadType
                                          Origin = range }))))
                | Some { Kind = SmallListType _ }, "Add", _ when not bodyState.Locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "SmallList.Add requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Add", [ value ] ->
                    match
                        Map.tryFind CapacityErrorType services.AuthenticatedTypes
                        |> Option.bind (services.RequestRejectedApplication payloadType)
                    with
                    | None ->
                        Error(
                            diagnostic "SEM206" services.Tree range "SmallList.Add requires Rejected[T,CapacityError]"
                        )
                    | Some(rejectedType, valueField, errorField) ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                let failure =
                                    if bodyState.CaptureFailure then
                                        Ok BoundCapture
                                    else
                                        match bodyState.AmbientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM127"
                                                    services.Tree
                                                    range
                                                    "call to failing function 'Add' requires catch or attempt"
                                            )
                                        | Some ambient ->
                                            services.ResolveFailureConversion rejectedType ambient range
                                            |> Result.map (fun conversion ->
                                                validateMustDropExit true range
                                                BoundPropagate conversion)

                                failure
                                |> Result.map (fun failure ->
                                    { Kind =
                                        BoundListAdd(
                                            true,
                                            receiver,
                                            values.Head,
                                            rejectedType,
                                            valueField,
                                            errorField,
                                            failure
                                        )
                                      Type = builtins.Unit
                                      Origin = range })))
                | Some { Kind = ListType _ }, "Add", _ when not bodyState.Locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "List.Add requires a mutable list")
                | Some { Kind = ListType payloadType }, "Add", [ value ] ->
                    match services.RequestRejectedApplication payloadType builtins.AllocError with
                    | None -> Error(diagnostic "SEM206" services.Tree range "List.Add requires Rejected[T,AllocError]")
                    | Some(rejectedType, valueField, errorField) ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                if bodyState.CaptureFailure then
                                    Ok
                                        { Kind =
                                            BoundListAdd(
                                                false,
                                                receiver,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                BoundCapture
                                            )
                                          Type = builtins.Unit
                                          Origin = range }
                                else
                                    match bodyState.AmbientFailureType with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM127"
                                                services.Tree
                                                range
                                                "call to failing function 'Add' requires catch or attempt"
                                        )
                                    | Some ambient ->
                                        services.ResolveFailureConversion rejectedType ambient range
                                        |> Result.map (fun conversion ->
                                            validateMustDropExit true range

                                            { Kind =
                                                BoundListAdd(
                                                    false,
                                                    receiver,
                                                    values.Head,
                                                    rejectedType,
                                                    valueField,
                                                    errorField,
                                                    BoundPropagate conversion
                                                )
                                              Type = builtins.Unit
                                              Origin = range })))
                | Some { Kind = ListType _ }, "AddReserved", _ when not bodyState.Locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "List.AddReserved requires a mutable list")
                | Some { Kind = ListType payloadType }, "AddReserved", [ value ] ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                        |> Result.map (fun values ->
                            { Kind = BoundBinary(receiver, BoundListAddReserved, values.Head)
                              Type = builtins.Unit
                              Origin = range }))
                | Some { Kind = ListType _ }, "Reserve", _ when not bodyState.Locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" services.Tree range "List.Reserve requires a mutable list")
                | Some { Kind = ListType _ }, "Reserve", [ additional ] ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindExpected builtins.USize bindExpression additional
                        |> Result.bind (fun additional ->
                            if bodyState.CaptureFailure then
                                Ok
                                    { Kind = BoundListReserve(receiver, additional, BoundCapture)
                                      Type = builtins.Unit
                                      Origin = range }
                            else
                                match bodyState.AmbientFailureType with
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM127"
                                            services.Tree
                                            range
                                            "call to failing function 'Reserve' requires catch or attempt"
                                    )
                                | Some ambient ->
                                    services.ResolveFailureConversion builtins.AllocError ambient range
                                    |> Result.map (fun conversion ->
                                        validateMustDropExit true range

                                        { Kind = BoundListReserve(receiver, additional, BoundPropagate conversion)
                                          Type = builtins.Unit
                                          Origin = range })))
                | Some _, "Join", [] ->
                    resolveOwned true receiverType methodName
                    |> Result.bind (function
                        | Some target when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                            bindWithoutExpected bindExpression (PassingExpression(Take, receiverSyntax, range))
                            |> Result.map (fun receiver ->
                                { Kind = BoundUnary(BoundRetainedCallbackFinish target.FunctionId, receiver)
                                  Type = target.ResultType
                                  Origin = range })
                        | Some target ->
                            let receiver =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindCall methodName target [ receiver ]
                        | None ->
                            Error(diagnostic "SEM039" services.Tree range "missing trusted ThreadHandle.Join surface"))
                | Some _, "Spawn", _ when
                    (services.ResolveOwnedFunction true receiverType methodName
                     |> Result.toOption
                     |> Option.flatten
                     |> Option.exists (fun target ->
                         target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                         || target.ConcurrencyPrimitive = Some StructuredChildStart))
                    && not bodyState.Locals[receiverName.Text].Mutable
                    ->
                    Error(diagnostic "SEM202" services.Tree range "Scope.Spawn requires a mutable scope")
                | Some _, "Spawn", _ when
                    services.ResolveOwnedFunction true receiverType methodName
                    |> Result.toOption
                    |> Option.flatten
                    |> Option.exists (fun target ->
                        target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                        || target.ConcurrencyPrimitive = Some StructuredChildStart)
                    ->
                    bindWithoutExpected bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindRepeatedCallback
                            range
                            "Scope.Spawn"
                            []
                            None
                            bodyState.AmbientFailureType
                            false
                            true
                            false
                            true
                            false
                            None
                            false
                            arguments
                        |> Result.bind (fun work ->
                            let resultType, failureType =
                                match work.Kind with
                                | BoundClosedThunk(_, _, resultType, failureType) -> resultType, failureType
                                | _ -> invalidOp "Scope.Spawn did not bind closed work"

                            match services.ResolveOwnedFunction true receiverType methodName with
                            | Ok(Some target) when target.ConcurrencyPrimitive = Some StructuredChildStart ->
                                let expectedWork =
                                    target.ParameterTypes |> List.tryItem 1 |> Option.defaultValue work.Type

                                if
                                    (match target.ParameterTypes with
                                     | [ scopeType; expectedWork ] ->
                                         scopeType <> receiverType
                                         || (match tryDefinition expectedWork with
                                             | Some { Kind = CallableType contract } ->
                                                 contract.ParameterTypes <> []
                                                 || contract.ResultType <> resultType
                                                 || contract.FailureType <> failureType
                                             | _ -> true)
                                     | _ -> true)
                                then
                                    Error(
                                        diagnostic
                                            "SEM039"
                                            services.Tree
                                            range
                                            "structured Scope.Spawn work contract differs"
                                    )
                                else
                                    Ok
                                        { Kind =
                                            BoundBinary(
                                                receiver,
                                                BoundStructuredChildStart target.FunctionId,
                                                { work with Type = expectedWork }
                                            )
                                          Type = target.ResultType
                                          Origin = range }
                            | Ok _ ->
                                requireThreadOutcomeSend "Scope.Spawn" range resultType failureType
                                |> Result.bind (fun () ->
                                    services.ResolveOwnedGenericApplication
                                        receiverType
                                        methodName
                                        [ resultType; work.Type ])
                                |> Result.bind (function
                                    | Some target when target.ConcurrencyPrimitive = Some RuntimeScopeSpawn ->
                                        Ok
                                            { Kind = BoundBinary(receiver, BoundScopeSpawn target.FunctionId, work)
                                              Type = target.ResultType
                                              Origin = range }
                                    | Some _
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM039"
                                                services.Tree
                                                range
                                                "missing trusted Scope.Spawn surface"
                                        ))
                            | Error problem -> Error problem))
                | _ ->
                    match resolveOwned true receiverType methodName with
                    | Ok(Some target) when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                        bindWithoutExpected bindExpression (PassingExpression(Take, receiverSyntax, range))
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundRetainedCallbackFinish target.FunctionId, receiver)
                              Type = target.ResultType
                              Origin = range })
                    | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindInferredCall
                            methodName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            (receiver :: arguments)
                    | Ok(Some target) ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindCall methodName target (receiver :: arguments)
                    | Ok None -> bindInterfaceReceiverCall receiverType receiverSyntax methodName arguments
                    | Error problem -> Error problem
            | CallExpression(MemberExpression((NameExpression typeName as typeExpression), Some caseName, _),
                             arguments,
                             _) when services.IsKnownType typeName.Text && unshadowedName bodyState typeName ->
                match
                    services.ResolveTypeExpression (bodyConstantScope bodyState) typeExpression
                    |> Result.bind (fun id ->
                        match tryDefinition id with
                        | Some definition -> Ok definition
                        | None -> Error(diagnostic "SEM055" services.Tree range "sum construction requires a sum type"))
                with
                | Error problem -> Error problem
                | Ok definition ->
                    match resolveOwned false definition.TypeId caseName with
                    | Ok(Some target) when target.ConcurrencyPrimitive = Some RetainedCallbackStart ->
                        match arguments with
                        | [ workSyntax; LabeledExpression(label, storageSyntax, _) ] when label.Text = "in" ->
                            bindRepeatedCallback
                                range
                                "Thread.Spawn"
                                []
                                None
                                bodyState.AmbientFailureType
                                true
                                true
                                false
                                true
                                false
                                None
                                false
                                [ workSyntax ]
                            |> Result.bind (fun work ->
                                bindWithoutExpected bindExpression storageSyntax
                                |> Result.bind (fun storage ->
                                    if not (isAllocatorType Set.empty storage.Type) then
                                        Error(
                                            diagnostic
                                                "SEM019"
                                                services.Tree
                                                (expressionRange storageSyntax)
                                                "Thread.Spawn storage destination is not an Allocator"
                                        )
                                    else
                                        Ok storage)
                                |> Result.bind (fun storage ->
                                    match work.Kind with
                                    | BoundClosedThunk(_, captures, resultType, failureType) when
                                        captures
                                        |> List.forall (fun (_, capture) ->
                                            match capture.Kind with
                                            | BoundPass(_, Take, retires, cleanup, passed) when
                                                retires || (cleanup.IsNone && isCopy Set.empty passed.Type)
                                                ->
                                                services.CrossingFacts passed.Type |> Set.contains SendRequired
                                            | _ -> false)
                                        ->
                                        requireThreadOutcomeSend "Thread.Spawn" range resultType failureType
                                        |> Result.bind (fun () ->
                                            ensureRetainedCallbackOutcome range resultType failureType
                                            |> Result.bind (fun _ ->
                                                services.SpecializeFunction
                                                    target
                                                    [ resultType; failureType |> Option.defaultValue builtins.Unit ]
                                                |> Result.bind (fun specialized ->
                                                    match specialized.ParameterTypes with
                                                    | callableType :: _ ->
                                                        Ok
                                                            { Kind =
                                                                BoundBinary(
                                                                    storage,
                                                                    BoundRetainedCallbackStart
                                                                        specialized.FunctionId,
                                                                    { work with Type = callableType }
                                                                )
                                                              Type = specialized.ResultType
                                                              Origin = range }
                                                    | _ ->
                                                        Error(
                                                            diagnostic
                                                                "SEM306"
                                                                services.Tree
                                                                range
                                                                "Thread.Spawn lacks its callable parameter"
                                                        ))))
                                    | BoundClosedThunk(_, captures, _, _) when
                                        captures
                                        |> List.exists (fun (_, capture) ->
                                            match capture.Kind with
                                            | BoundPass(_, Take, retires, cleanup, passed) when
                                                retires || (cleanup.IsNone && isCopy Set.empty passed.Type)
                                                ->
                                                services.CrossingFacts passed.Type
                                                |> Set.contains SendRequired
                                                |> not
                                            | _ -> false)
                                        ->
                                        Error(
                                            diagnostic
                                                "SEM297"
                                                services.Tree
                                                range
                                                "Thread.Spawn capture does not prove Send"
                                        )
                                    | BoundClosedThunk _ ->
                                        Error(
                                            diagnostic
                                                "SEM227"
                                                services.Tree
                                                range
                                                "Thread.Spawn requires owned Take or explicit Copy captures"
                                        )
                                    | _ -> invalidOp "Thread.Spawn did not bind closed work"))
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM018"
                                    services.Tree
                                    range
                                    "Thread.Spawn requires work and one explicit 'in:' storage destination"
                            )
                    | Ok(Some target) when target.GenericParameters.IsEmpty -> bindCall caseName target arguments
                    | Ok(Some target) ->
                        bindInferredCall
                            caseName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            arguments
                    | Ok None -> bindSumCase definition caseName arguments
                    | Error problem -> Error problem
            | CallExpression(MemberExpression((BracketExpression(NameExpression typeName, _, _) as typeExpression),
                                              Some caseName,
                                              _),
                             arguments,
                             _) when unshadowedName bodyState typeName ->
                match
                    services.ResolveTypeExpression (bodyConstantScope bodyState) typeExpression
                    |> Result.bind (fun id ->
                        match tryDefinition id with
                        | Some definition -> Ok definition
                        | None -> Error(diagnostic "SEM055" services.Tree range "sum construction requires a sum type"))
                with
                | Error problem -> Error problem
                | Ok definition ->
                    match resolveOwned false definition.TypeId caseName with
                    | Ok(Some target) when target.GenericParameters.IsEmpty -> bindCall caseName target arguments
                    | Ok(Some target) ->
                        bindInferredCall
                            caseName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            arguments
                    | Ok None ->
                        match definition.Kind with
                        | BoxType payloadType when caseName.Text = "Create" ->
                            bindBoxCreate caseName definition.TypeId payloadType arguments
                        | BoxType _ ->
                            Error(diagnostic "SEM039" services.Tree caseName.Range "Box has no such static function")
                        | SharedType payloadType when caseName.Text = "Create" ->
                            bindStorageCreate
                                caseName
                                definition.TypeId
                                payloadType
                                [ "value"; "storage" ]
                                [ Take; Look ]
                                [ payloadType; builtins.Allocator ]
                                arguments
                        | SharedType _ ->
                            Error(diagnostic "SEM039" services.Tree caseName.Range "Shared has no such static function")
                        | AtomicType payloadType when caseName.Text = "Create" ->
                            if
                                payloadType <> builtins.Bool
                                && payloadType <> builtins.I32
                                && payloadType <> builtins.I64
                                && payloadType <> builtins.U8
                                && payloadType <> builtins.U16
                                && payloadType <> builtins.U32
                                && payloadType <> builtins.USize
                            then
                                Error(
                                    diagnostic
                                        "SEM301"
                                        services.Tree
                                        range
                                        "Atomic payload is outside the sealed AtomicValue domain"
                                )
                            else
                                bindArguments caseName [ "value" ] [ Ordinary ] [ Look ] [ payloadType ] arguments
                                |> Result.map (fun values ->
                                    { Kind =
                                        BoundAtomicOperation(AtomicCreate, { Orders = []; ResultCases = None }, values)
                                      Type = definition.TypeId
                                      Origin = range })
                        | AtomicType payloadType when caseName.Text = "IsAlwaysLockFree" && arguments.IsEmpty ->
                            if
                                payloadType <> builtins.Bool
                                && payloadType <> builtins.I32
                                && payloadType <> builtins.I64
                                && payloadType <> builtins.U8
                                && payloadType <> builtins.U16
                                && payloadType <> builtins.U32
                                && payloadType <> builtins.USize
                            then
                                Error(
                                    diagnostic
                                        "SEM301"
                                        services.Tree
                                        range
                                        "Atomic payload is outside the sealed AtomicValue domain"
                                )
                            else
                                Ok
                                    { Kind =
                                        BoundAtomicOperation(
                                            AtomicIsAlwaysLockFree,
                                            { Orders = []; ResultCases = None },
                                            []
                                        )
                                      Type = builtins.Bool
                                      Origin = range }
                        | AtomicType _ ->
                            Error(diagnostic "SEM039" services.Tree caseName.Range "Atomic has no such static function")
                        | ListType payloadType when caseName.Text = "Create" ->
                            bindListCreate caseName definition.TypeId payloadType arguments
                        | ListType _ ->
                            Error(diagnostic "SEM039" services.Tree caseName.Range "List has no such static function")
                        | OwnedArrayType payloadType when caseName.Text = "Create" ->
                            bindOwnedArrayCreate caseName definition.TypeId payloadType arguments
                        | OwnedArrayType payloadType when caseName.Text = "FromList" ->
                            bindArguments
                                caseName
                                [ "values" ]
                                [ Ordinary ]
                                [ Take ]
                                [ services.RequestBuiltinApplication BuiltinList payloadType ]
                                arguments
                            |> Result.map (fun values ->
                                { Kind = BoundUnary(BoundOwnedArrayFromList, values.Head)
                                  Type = definition.TypeId
                                  Origin = range })
                        | OwnedArrayType _ ->
                            Error(
                                diagnostic
                                    "SEM039"
                                    services.Tree
                                    caseName.Range
                                    "OwnedArray has no such static function"
                            )
                        | SmallListType(payloadType, _, _) when caseName.Text = "Create" ->
                            bindDischarge "SmallList.Create" payloadType arguments
                            |> Result.map (fun discharge ->
                                { Kind = BoundUnary(BoundSmallListCreate, discharge)
                                  Type = definition.TypeId
                                  Origin = range })
                        | SmallListType _ ->
                            Error(
                                diagnostic "SEM039" services.Tree caseName.Range "SmallList has no such static function"
                            )
                        | RawPointerType((OutValue | Uninitialized), _) when
                            caseName.Text = "Create" && arguments.IsEmpty
                            ->
                            Ok
                                { Kind =
                                    BoundUnary(
                                        BoundUninitCreate,
                                        { Kind = BoundUnitConstant
                                          Type = builtins.Unit
                                          Origin = range }
                                    )
                                  Type = definition.TypeId
                                  Origin = range }
                        | RawPointerType((OutValue | Uninitialized), _) when caseName.Text = "Create" ->
                            Error(diagnostic "SEM018" services.Tree range "function 'Create' expects no arguments")
                        | RawPointerType((NullableReadPointer | NullableMutablePointer), _) when
                            caseName.Text = "Null" && arguments.IsEmpty
                            ->
                            Ok
                                { Kind =
                                    BoundUnary(
                                        BoundNullPointer,
                                        { Kind = BoundUnitConstant
                                          Type = builtins.Unit
                                          Origin = range }
                                    )
                                  Type = definition.TypeId
                                  Origin = range }
                        | _ -> bindSumCase definition caseName arguments
                    | Error problem -> Error problem
            | CallExpression(BracketExpression(MemberExpression((NameExpression typeName as subjectSyntax),
                                                                Some methodName,
                                                                _),
                                               methodArguments,
                                               _),
                             arguments,
                             _) when services.IsKnownType typeName.Text && unshadowedName bodyState typeName ->
                services.ResolveTypeExpression (bodyConstantScope bodyState) subjectSyntax
                |> Result.bind (fun subjectType ->
                    services.ResolvePartialOwnedFunctionExpression
                        (bodyConstantScope bodyState)
                        subjectType
                        methodName
                        methodArguments)
                |> Result.bind (fun (target, explicitArguments) ->
                    bindInferredCall methodName target explicitArguments None arguments)
            | CallExpression(BracketExpression(MemberExpression((NameExpression typeName as subjectSyntax),
                                                                Some methodName,
                                                                _),
                                               methodArguments,
                                               _),
                             arguments,
                             _) when unshadowedName bodyState typeName ->
                let subjectType =
                    match subjectSyntax with
                    | NameExpression name ->
                        header.GenericParameters
                        |> List.tryFind (_.Name >> (=) name.Text)
                        |> Option.map (_.TypeId >> Ok)
                        |> Option.defaultWith (fun () ->
                            services.ResolveTypeExpression (bodyConstantScope bodyState) subjectSyntax)
                    | _ -> services.ResolveTypeExpression (bodyConstantScope bodyState) subjectSyntax

                match subjectType with
                | Error problem -> Error problem
                | Ok subjectType ->
                    services.ResolveInterfaceMethod
                        (bodyConstantScope bodyState)
                        None
                        subjectType
                        methodName
                        (Some methodArguments)
                    |> Result.bind
                        (fun
                            (interfaceId,
                             interfaceArguments,
                             functionId,
                             _,
                             parameterNames,
                             parameterRoles,
                             parameterModes,
                             parameterTypes,
                             resultType,
                             failureType) ->
                            bindInterfaceCall
                                methodName
                                subjectType
                                interfaceId
                                interfaceArguments
                                functionId
                                parameterNames
                                parameterRoles
                                parameterModes
                                parameterTypes
                                resultType
                                failureType
                                arguments)
            | CallExpression(MemberExpression((NameExpression typeName as subjectSyntax), Some methodName, _),
                             arguments,
                             _) when unshadowedName bodyState typeName ->
                let subjectType =
                    match subjectSyntax with
                    | NameExpression name ->
                        header.GenericParameters
                        |> List.tryFind (_.Name >> (=) name.Text)
                        |> Option.map (_.TypeId >> Ok)
                        |> Option.defaultWith (fun () ->
                            services.ResolveTypeExpression (bodyConstantScope bodyState) subjectSyntax)
                    | _ -> services.ResolveTypeExpression (bodyConstantScope bodyState) subjectSyntax

                match subjectType with
                | Error problem -> Error problem
                | Ok subjectType ->
                    services.ResolveInterfaceMethod (bodyConstantScope bodyState) None subjectType methodName None
                    |> Result.bind
                        (fun
                            (interfaceId,
                             interfaceArguments,
                             functionId,
                             _,
                             parameterNames,
                             parameterRoles,
                             parameterModes,
                             parameterTypes,
                             resultType,
                             failureType) ->
                            bindInterfaceCall
                                methodName
                                subjectType
                                interfaceId
                                interfaceArguments
                                functionId
                                parameterNames
                                parameterRoles
                                parameterModes
                                parameterTypes
                                resultType
                                failureType
                                arguments)
            | CallExpression(NameExpression name, arguments, _) ->
                match bodyState.Locals.TryGetValue name.Text with
                | true, local when local.Available ->
                    match tryDefinition local.Type with
                    | Some { Kind = CallableType contract } ->
                        if contract.UnsafeCallerObligation && bodyState.ActiveUnsafeReason.IsNone then
                            Error(
                                diagnostic
                                    "SEM240"
                                    services.Tree
                                    range
                                    $"call to unsafe callable '{name.Text}' requires a reasoned unsafe block"
                            )
                        else
                            if contract.UnsafeCallerObligation then
                                services.RecordUnsafeOperation
                                    { Category = UnsafeCall
                                      Reason = bodyState.ActiveUnsafeReason.Value
                                      EnclosingDeclaration = header.Name
                                      Authority = None
                                      Origin = range }

                            let targetSyntax =
                                if contract.Invocation = Look then
                                    NameExpression name
                                else
                                    PassingExpression(contract.Invocation, NameExpression name, name.Range)

                            bindArguments
                                name
                                [ "callable" ]
                                [ Ordinary ]
                                [ contract.Invocation ]
                                [ local.Type ]
                                [ targetSyntax ]
                            |> Result.bind (fun target ->
                                bindArguments
                                    name
                                    (List.replicate contract.ParameterTypes.Length "argument")
                                    (List.replicate contract.ParameterTypes.Length Ordinary)
                                    contract.ParameterModes
                                    contract.ParameterTypes
                                    arguments
                                |> Result.bind (fun values ->
                                    let finish failure =
                                        Ok
                                            { Kind =
                                                BoundCallableCall(target.Head, contract.FailureType, failure, values)
                                              Type = contract.ResultType
                                              Origin = range }

                                    match contract.FailureType with
                                    | None -> finish None
                                    | Some failureType when bodyState.CaptureFailure -> finish (Some BoundCapture)
                                    | Some failureType ->
                                        match bodyState.AmbientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM127"
                                                    services.Tree
                                                    range
                                                    $"call to failing callable '{name.Text}' requires catch or attempt"
                                            )
                                        | Some ambient ->
                                            services.ResolveFailureConversion failureType ambient range
                                            |> Result.bind (BoundPropagate >> Some >> finish)))
                    | _ -> Error(diagnostic "SEM031" services.Tree name.Range $"binding '{name.Text}' is not callable")
                | true, _ -> Error(diagnostic "SEM117" services.Tree name.Range $"binding '{name.Text}' was retired")
                | _ ->
                    match services.FindFunctionHeader name.Text with
                    | Error problem -> Error problem
                    | Ok None -> Error(diagnostic "SEM017" services.Tree name.Range $"unknown function '{name.Text}'")
                    | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                        bindInferredCall
                            name
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            arguments
                    | Ok(Some target) -> bindCall name target arguments
            | CallExpression((BracketExpression(NameExpression name, _, targetRange) as targetSyntax), arguments, _) ->
                services.ResolvePartialFunctionExpression (bodyConstantScope bodyState) targetSyntax
                |> Result.bind (fun (target, explicitArguments) ->
                    let suffix =
                        TextRange.create
                            (TextRange.finish name.Range)
                            (TextRange.finish targetRange - TextRange.finish name.Range)

                    bindInferredCall name target explicitArguments (Some suffix) arguments)
            | CallExpression(MemberExpression(receiverSyntax, Some methodName, _), arguments, _) ->
                let rec mutablePlace =
                    function
                    | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                        bodyState.Locals[name.Text].Mutable
                    | MemberExpression(receiver, Some _, _) -> mutablePlace receiver
                    | _ -> false

                bindWithoutExpected bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    let unary operation resultType =
                        if arguments.IsEmpty then
                            Ok
                                { Kind = BoundUnary(operation, receiver)
                                  Type = resultType
                                  Origin = range }
                        else
                            Error(
                                diagnostic
                                    "SEM018"
                                    services.Tree
                                    range
                                    $"function '{methodName.Text}' expects no arguments"
                            )

                    let indexed operation resultType =
                        match arguments with
                        | [ index ] ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind = BoundBinary(receiver, operation, index)
                                  Type = resultType
                                  Origin = range })
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM018"
                                    services.Tree
                                    range
                                    $"function '{methodName.Text}' expects one argument"
                            )

                    let splitMutableSpan resultType =
                        match arguments with
                        | [ index ] ->
                            bindOrdinaryTransfer
                                receiver.Type
                                (Some receiver)
                                (PassingExpression(Take, receiverSyntax, range))
                            |> Result.bind (fun consumed ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(consumed, BoundMutableSpanSplitAt, index)
                                      Type = resultType
                                      Origin = range }))
                        | _ ->
                            Error(diagnostic "SEM018" services.Tree range "function 'SplitAtMut' expects one argument")

                    match tryDefinition receiver.Type, methodName.Text with
                    | Some { Kind = SharedType payloadType }, ("Get" | "Retain" | "Downgrade") ->
                        match methodName.Text with
                        | "Get" -> unary BoundSharedGet (services.RequestBuiltinApplication BuiltinView payloadType)
                        | "Retain" -> unary BoundSharedRetain receiver.Type
                        | _ -> unary BoundSharedDowngrade (services.RequestBuiltinApplication BuiltinWeak payloadType)
                    | Some { Kind = ViewType ownerType }, ("Get" | "Retain" | "Downgrade")
                    | Some { Kind = MutViewType ownerType }, ("Get" | "Retain" | "Downgrade") ->
                        match tryDefinition ownerType with
                        | Some { Kind = SharedType payloadType } ->
                            let owner =
                                { Kind = BoundUnary(BoundViewRead, receiver)
                                  Type = ownerType
                                  Origin = range }

                            match methodName.Text with
                            | "Get" ->
                                unary BoundSharedGet (services.RequestBuiltinApplication BuiltinView payloadType)
                                |> Result.map (fun value ->
                                    { value with
                                        Kind = BoundUnary(BoundSharedGet, owner) })
                            | "Retain" ->
                                unary BoundSharedRetain ownerType
                                |> Result.map (fun value ->
                                    { value with
                                        Kind = BoundUnary(BoundSharedRetain, owner) })
                            | _ ->
                                unary BoundSharedDowngrade (services.RequestBuiltinApplication BuiltinWeak payloadType)
                                |> Result.map (fun value ->
                                    { value with
                                        Kind = BoundUnary(BoundSharedDowngrade, owner) })
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM039"
                                    services.Tree
                                    methodName.Range
                                    $"type has no function '{methodName.Text}'"
                            )
                    | Some { Kind = AtomicType payloadType }, _ ->
                        bindAtomicMethod receiver methodName arguments payloadType
                    | Some { Kind = ViewType atomicType }, _
                    | Some { Kind = MutViewType atomicType }, _ when
                        tryDefinition atomicType
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | AtomicType _ -> true
                            | _ -> false)
                        ->
                        match (tryDefinition atomicType).Value.Kind with
                        | AtomicType payloadType -> bindAtomicMethod receiver methodName arguments payloadType
                        | _ -> invalidOp "guarded Atomic view did not resolve to Atomic"
                    | Some { Kind = RawPointerType((ReadPointer | MutablePointer), payload) }, "Read" ->
                        unary BoundPointerRead payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range RawPointerDeref (fun () -> expression))
                    | Some { Kind = RawPointerType(MutablePointer, payload) }, "Take" ->
                        unary BoundPointerTake payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range RawPointerDeref (fun () -> expression))
                    | Some { Kind = RawPointerType((ReadPointer | MutablePointer), _) }, "Offset" ->
                        indexed BoundPointerOffset receiver.Type
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range RawPointerArithmetic (fun () -> expression))
                    | Some { Kind = RawPointerType(MutablePointer, payload) }, "Write" ->
                        match arguments with
                        | [ value ] ->
                            bindExpected payload bindExpression value
                            |> Result.bind (fun value ->
                                bindUnsafeOperation range RawPointerDeref (fun () ->
                                    { Kind = BoundBinary(receiver, BoundPointerWrite, value)
                                      Type = builtins.Unit
                                      Origin = range }))
                        | _ -> Error(diagnostic "SEM018" services.Tree range "function 'Write' expects one argument")
                    | Some { Kind = RawPointerType(NullableReadPointer, payload) }, "AssumeNonNull" ->
                        unary BoundAssumeNonNull (services.RequestBuiltinApplication BuiltinPtr payload)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range AssumeNonNull (fun () -> expression))
                    | Some { Kind = RawPointerType(NullableMutablePointer, payload) }, "AssumeNonNull" ->
                        unary BoundAssumeNonNull (services.RequestBuiltinApplication BuiltinMutPtr payload)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range AssumeNonNull (fun () -> expression))
                    | Some { Kind = RawPointerType((OutValue | OutPointer), payload) }, "Take" ->
                        unary BoundOutTake payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range OutPointerTake (fun () -> expression))
                    | Some { Kind = RawPointerType(Uninitialized, payload) }, "AssumeInit" ->
                        unary BoundAssumeInit payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range UninitAssume (fun () -> expression))
                    | None, "AsSpan" when services.TryFixedArray receiver.Type |> Option.isSome ->
                        let array = services.TryFixedArray receiver.Type |> Option.get

                        unary
                            BoundFixedArrayAsSpan
                            (services.RequestBuiltinApplication BuiltinSpan array.ElementTypeId)
                    | None, ("AsMutableSpan" | "Mut") when
                        services.TryFixedArray receiver.Type |> Option.isSome
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(
                            diagnostic
                                "SEM202"
                                services.Tree
                                range
                                "mutable fixed-array access requires a mutable array"
                        )
                    | None, ("AsMutableSpan" | "Mut") when services.TryFixedArray receiver.Type |> Option.isSome ->
                        let array = services.TryFixedArray receiver.Type |> Option.get

                        unary
                            BoundFixedArrayAsMutableSpan
                            (services.RequestBuiltinApplication BuiltinMutableSpan array.ElementTypeId)
                    | None, "Iter" when services.TryFixedArray receiver.Type |> Option.isSome ->
                        let array = services.TryFixedArray receiver.Type |> Option.get

                        unary
                            BoundFixedArrayAsSpan
                            (services.RequestBuiltinApplication BuiltinSpan array.ElementTypeId)
                    | None, "AsMutableSpan" when
                        services.TryFixedArray receiver.Type |> Option.isSome
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(
                            diagnostic
                                "SEM202"
                                services.Tree
                                range
                                "fixed-array AsMutableSpan requires a mutable array"
                        )
                    | None, "AsMutableSpan" when services.TryFixedArray receiver.Type |> Option.isSome ->
                        let array = services.TryFixedArray receiver.Type |> Option.get

                        unary
                            BoundFixedArrayAsMutableSpan
                            (services.RequestBuiltinApplication BuiltinMutableSpan array.ElementTypeId)
                    | None, "GetChecked" when services.TryFixedArray receiver.Type |> Option.isSome ->
                        let array = services.TryFixedArray receiver.Type |> Option.get
                        let viewType = services.RequestBuiltinApplication BuiltinView array.ElementTypeId

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundFixedArrayGetChecked resultType
                        | None ->
                            Error(diagnostic "SEM206" services.Tree range "fixed-array GetChecked requires Option[T]")
                    | None, "GetMutChecked" when
                        services.TryFixedArray receiver.Type |> Option.isSome
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(
                            diagnostic
                                "SEM202"
                                services.Tree
                                range
                                "fixed-array GetMutChecked requires a mutable array"
                        )
                    | None, "GetMutChecked" when services.TryFixedArray receiver.Type |> Option.isSome ->
                        let array = services.TryFixedArray receiver.Type |> Option.get
                        let viewType = services.RequestBuiltinApplication BuiltinMutView array.ElementTypeId

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundFixedArrayGetMutChecked resultType
                        | None ->
                            Error(
                                diagnostic "SEM206" services.Tree range "fixed-array GetMutChecked requires Option[T]"
                            )
                    | Some { Kind = SpanType _ }, "Count" -> unary BoundSpanCount builtins.USize
                    | Some { Kind = MutableSpanType _ }, "Count" -> unary BoundMutableSpanCount builtins.USize
                    | Some { Kind = SpanType payloadType }, "GetChecked" ->
                        let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundSpanGetChecked resultType
                        | None -> Error(diagnostic "SEM206" services.Tree range "Span.GetChecked requires Option[T]")
                    | Some { Kind = SpanType _ }, "Prefix" -> indexed BoundSpanPrefix receiver.Type
                    | Some { Kind = SpanType _ }, "Iter" -> Ok receiver
                    | Some { Kind = MutableSpanType payloadType }, "GetChecked" ->
                        let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundMutableSpanGetChecked resultType
                        | None ->
                            Error(diagnostic "SEM206" services.Tree range "MutableSpan.GetChecked requires Option[T]")
                    | Some { Kind = MutableSpanType _ }, "GetMutChecked" when not (mutablePlace receiverSyntax) ->
                        Error(
                            diagnostic "SEM202" services.Tree range "MutableSpan.GetMutChecked requires a mutable span"
                        )
                    | Some { Kind = MutableSpanType payloadType }, "GetMutChecked" ->
                        let viewType = services.RequestBuiltinApplication BuiltinMutView payloadType

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundMutableSpanGetMutChecked resultType
                        | None ->
                            Error(
                                diagnostic "SEM206" services.Tree range "MutableSpan.GetMutChecked requires Option[T]"
                            )
                    | Some { Kind = MutableSpanType _ }, "SplitAtMut" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "MutableSpan.SplitAtMut requires a mutable span")
                    | Some { Kind = MutableSpanType _ }, "SplitAtMut" ->
                        splitMutableSpan (services.RequestTupleType [ receiver.Type; receiver.Type ])
                    | Some { Kind = MutableSpanType payloadType }, "AsSpan" ->
                        unary BoundMutableSpanAsSpan (services.RequestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = MutableSpanType payloadType }, "Iter" ->
                        unary BoundMutableSpanIter (services.RequestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = SpanType payloadType }, "AsPointer" ->
                        unary BoundSpanAsPointer (services.RequestBuiltinApplication BuiltinPtr payloadType)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range PointerReinterpret (fun () -> expression))
                    | Some { Kind = MutableSpanType payloadType }, "AsPointer" ->
                        unary BoundMutableSpanAsPointer (services.RequestBuiltinApplication BuiltinMutPtr payloadType)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range PointerReinterpret (fun () -> expression))
                    | Some { Kind = ListType _ }, "Count"
                    | Some { Kind = OwnedArrayType _ }, "Count" -> unary BoundListCount builtins.USize
                    | Some { Kind = ListType _ }, "Capacity" -> unary BoundListCapacity builtins.USize
                    | Some { Kind = ListType _ }, "IsEmpty"
                    | Some { Kind = OwnedArrayType _ }, "IsEmpty" ->
                        Ok
                            { Kind =
                                BoundBinary(
                                    { Kind = BoundUnary(BoundListCount, receiver)
                                      Type = builtins.USize
                                      Origin = range },
                                    BoundEqual,
                                    { Kind = BoundUnsignedConstant 0UL
                                      Type = builtins.USize
                                      Origin = range }
                                )
                              Type = builtins.Bool
                              Origin = range }
                    | Some { Kind = ListType payloadType }, "AsSpan"
                    | Some { Kind = OwnedArrayType payloadType }, "AsSpan" ->
                        unary BoundListAsSpan (services.RequestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = ListType payloadType }, "Iter"
                    | Some { Kind = OwnedArrayType payloadType }, "Iter" ->
                        unary BoundListAsSpan (services.RequestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = ListType payloadType }, "GetChecked"
                    | Some { Kind = OwnedArrayType payloadType }, "GetChecked" ->
                        let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundListGetChecked resultType
                        | None -> Error(diagnostic "SEM206" services.Tree range "List.GetChecked requires Option[T]")
                    | Some { Kind = ListType _ }, "Reserve" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "List.Reserve requires a mutable list")
                    | Some { Kind = ListType _ }, "Reserve" ->
                        match arguments with
                        | [ additional ] ->
                            bindExpected builtins.USize bindExpression additional
                            |> Result.bind (fun additional ->
                                if bodyState.CaptureFailure then
                                    Ok
                                        { Kind = BoundListReserve(receiver, additional, BoundCapture)
                                          Type = builtins.Unit
                                          Origin = range }
                                else
                                    match bodyState.AmbientFailureType with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM127"
                                                services.Tree
                                                range
                                                "call to failing function 'Reserve' requires catch or attempt"
                                        )
                                    | Some ambient ->
                                        services.ResolveFailureConversion builtins.AllocError ambient range
                                        |> Result.map (fun conversion ->
                                            validateMustDropExit true range

                                            { Kind =
                                                BoundListReserve(receiver, additional, BoundPropagate conversion)
                                              Type = builtins.Unit
                                              Origin = range }))
                        | _ -> Error(diagnostic "SEM018" services.Tree range "function 'Reserve' expects one argument")
                    | Some { Kind = SmallListType _ }, "Add" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "SmallList.Add requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Add" ->
                        let rejected =
                            Map.tryFind CapacityErrorType services.AuthenticatedTypes
                            |> Option.bind (services.RequestRejectedApplication payloadType)

                        match arguments, rejected with
                        | [ value ], Some(rejectedType, valueField, errorField) ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                let failure =
                                    if bodyState.CaptureFailure then
                                        Ok BoundCapture
                                    else
                                        match bodyState.AmbientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM127"
                                                    services.Tree
                                                    range
                                                    "call to failing function 'Add' requires catch or attempt"
                                            )
                                        | Some ambient ->
                                            services.ResolveFailureConversion rejectedType ambient range
                                            |> Result.map (fun conversion ->
                                                validateMustDropExit true range
                                                BoundPropagate conversion)

                                failure
                                |> Result.map (fun failure ->
                                    { Kind =
                                        BoundListAdd(
                                            true,
                                            receiver,
                                            values.Head,
                                            rejectedType,
                                            valueField,
                                            errorField,
                                            failure
                                        )
                                      Type = builtins.Unit
                                      Origin = range }))
                        | [ _ ], None ->
                            Error(
                                diagnostic
                                    "SEM206"
                                    services.Tree
                                    range
                                    "SmallList.Add requires Rejected[T,CapacityError]"
                            )
                        | _ -> Error(diagnostic "SEM018" services.Tree range "function 'Add' expects one argument")
                    | Some { Kind = ListType _ }, "Add" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "List.Add requires a mutable list")
                    | Some { Kind = ListType payloadType }, "Add" ->
                        match arguments, services.RequestRejectedApplication payloadType builtins.AllocError with
                        | [ value ], Some(rejectedType, valueField, errorField) ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                if bodyState.CaptureFailure then
                                    Ok
                                        { Kind =
                                            BoundListAdd(
                                                false,
                                                receiver,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                BoundCapture
                                            )
                                          Type = builtins.Unit
                                          Origin = range }
                                else
                                    match bodyState.AmbientFailureType with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM127"
                                                services.Tree
                                                range
                                                "call to failing function 'Add' requires catch or attempt"
                                        )
                                    | Some ambient ->
                                        services.ResolveFailureConversion rejectedType ambient range
                                        |> Result.map (fun conversion ->
                                            validateMustDropExit true range

                                            { Kind =
                                                BoundListAdd(
                                                    false,
                                                    receiver,
                                                    values.Head,
                                                    rejectedType,
                                                    valueField,
                                                    errorField,
                                                    BoundPropagate conversion
                                                )
                                              Type = builtins.Unit
                                              Origin = range }))
                        | [ _ ], None ->
                            Error(diagnostic "SEM206" services.Tree range "List.Add requires Rejected[T,AllocError]")
                        | _ -> Error(diagnostic "SEM018" services.Tree range "function 'Add' expects one argument")
                    | Some { Kind = ListType _ }, "AddReserved" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "List.AddReserved requires a mutable list")
                    | Some { Kind = ListType payloadType }, "AddReserved" ->
                        match arguments with
                        | [ value ] ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.map (fun values ->
                                { Kind = BoundBinary(receiver, BoundListAddReserved, values.Head)
                                  Type = builtins.Unit
                                  Origin = range })
                        | _ ->
                            Error(
                                diagnostic "SEM018" services.Tree range "function 'AddReserved' expects one argument"
                            )
                    | Some { Kind = SmallListType(_, _, _) }, "Count" -> unary BoundSmallListCount builtins.USize
                    | Some { Kind = SmallListType(_, _, _) }, "Capacity" -> unary BoundSmallListCapacity builtins.USize
                    | Some { Kind = SmallListType(_, _, _) }, "IsEmpty" ->
                        match arguments with
                        | [] ->
                            Ok
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundSmallListCount, receiver)
                                          Type = builtins.USize
                                          Origin = range },
                                        BoundEqual,
                                        { Kind = BoundUnsignedConstant 0UL
                                          Type = builtins.USize
                                          Origin = range }
                                    )
                                  Type = builtins.Bool
                                  Origin = range }
                        | _ -> Error(diagnostic "SEM018" services.Tree range "function 'IsEmpty' expects no arguments")
                    | Some { Kind = SmallListType _ }, "Clear" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "SmallList.Clear requires a mutable collection")
                    | Some { Kind = SmallListType _ }, "Clear" -> unary BoundSmallListClear builtins.Unit
                    | Some { Kind = SmallListType _ }, "Drain" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "SmallList.Drain requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Drain" ->
                        bindSmallListDrain range payloadType receiver arguments
                    | Some { Kind = SmallListType(payloadType, _, _) }, "AsSpan"
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Iter" ->
                        unary BoundSmallListAsSpan (services.RequestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = SmallListType _ }, ("AsMutableSpan" | "Mut") when not (mutablePlace receiverSyntax) ->
                        Error(
                            diagnostic
                                "SEM202"
                                services.Tree
                                range
                                "mutable SmallList access requires a mutable collection"
                        )
                    | Some { Kind = SmallListType(payloadType, _, _) }, ("AsMutableSpan" | "Mut") ->
                        unary
                            BoundSmallListAsMutableSpan
                            (services.RequestBuiltinApplication BuiltinMutableSpan payloadType)
                    | Some { Kind = SmallListType(payloadType, _, _) }, "GetChecked" ->
                        let viewType = services.RequestBuiltinApplication BuiltinView payloadType

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType ->
                            let span =
                                { Kind = BoundUnary(BoundSmallListAsSpan, receiver)
                                  Type = services.RequestBuiltinApplication BuiltinSpan payloadType
                                  Origin = range }

                            match arguments with
                            | [ index ] ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(span, BoundSpanGetChecked, index)
                                      Type = resultType
                                      Origin = range })
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM018"
                                        services.Tree
                                        range
                                        "function 'GetChecked' expects one argument"
                                )
                        | None ->
                            Error(diagnostic "SEM206" services.Tree range "SmallList.GetChecked requires Option[T]")
                    | Some { Kind = SmallListType _ }, "GetMutChecked" when not (mutablePlace receiverSyntax) ->
                        Error(
                            diagnostic
                                "SEM202"
                                services.Tree
                                range
                                "SmallList.GetMutChecked requires a mutable collection"
                        )
                    | Some { Kind = SmallListType(payloadType, _, _) }, "GetMutChecked" ->
                        let viewType = services.RequestBuiltinApplication BuiltinMutView payloadType

                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType ->
                            let span =
                                { Kind = BoundUnary(BoundSmallListAsMutableSpan, receiver)
                                  Type = services.RequestBuiltinApplication BuiltinMutableSpan payloadType
                                  Origin = range }

                            match arguments with
                            | [ index ] ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(span, BoundMutableSpanGetMutChecked, index)
                                      Type = resultType
                                      Origin = range })
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM018"
                                        services.Tree
                                        range
                                        "function 'GetMutChecked' expects one argument"
                                )
                        | None ->
                            Error(diagnostic "SEM206" services.Tree range "SmallList.GetMutChecked requires Option[T]")
                    | Some { Kind = SmallListType _ }, "Set"
                    | Some { Kind = OwnedArrayType _ }, "Set" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" services.Tree range "Set requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Set"
                    | Some { Kind = OwnedArrayType payloadType }, "Set" ->
                        let rejected =
                            Map.tryFind BoundsErrorType services.AuthenticatedTypes
                            |> Option.bind (services.RequestRejectedApplication payloadType)

                        match arguments, rejected with
                        | [ index; value ], Some(rejectedType, valueField, errorField) ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.bind (fun index ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    let failure =
                                        if bodyState.CaptureFailure then
                                            Ok BoundCapture
                                        else
                                            match bodyState.AmbientFailureType with
                                            | None ->
                                                Error(
                                                    diagnostic
                                                        "SEM127"
                                                        services.Tree
                                                        range
                                                        "call to failing function 'Set' requires catch or attempt"
                                                )
                                            | Some ambient ->
                                                services.ResolveFailureConversion rejectedType ambient range
                                                |> Result.map (fun conversion ->
                                                    validateMustDropExit true range
                                                    BoundPropagate conversion)

                                    failure
                                    |> Result.map (fun failure ->
                                        { Kind =
                                            BoundSmallListSet(
                                                receiver,
                                                index,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                          Type = payloadType
                                          Origin = range })))
                        | [ _; _ ], None ->
                            Error(diagnostic "SEM206" services.Tree range "Set requires Rejected[T,BoundsError]")
                        | _ -> Error(diagnostic "SEM018" services.Tree range "function 'Set' expects two arguments")
                    | Some { Kind = SmallListType _ }, "Remove" when not (mutablePlace receiverSyntax) ->
                        Error(
                            diagnostic "SEM202" services.Tree range "SmallList removal requires a mutable collection"
                        )
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Remove" ->
                        match
                            services.RequestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                payloadType
                        with
                        | Some resultType ->
                            let index =
                                match arguments with
                                | [ index ] -> bindExpected builtins.USize bindExpression index
                                | _ ->
                                    Error(
                                        diagnostic
                                            "SEM018"
                                            services.Tree
                                            range
                                            "function 'Remove' expects one argument"
                                    )

                            index
                            |> Result.map (fun index ->
                                { Kind = BoundBinary(receiver, BoundSmallListRemove, index)
                                  Type = resultType
                                  Origin = range })
                        | None -> Error(diagnostic "SEM206" services.Tree range "SmallList.Remove requires Option[T]")
                    | Some _, "Join" ->
                        if not arguments.IsEmpty then
                            Error(diagnostic "SEM018" services.Tree range "function 'Join' expects no arguments")
                        else
                            resolveOwned true receiver.Type methodName
                            |> Result.bind (function
                                | Some target when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                                    bindOrdinaryTransfer
                                        receiver.Type
                                        None
                                        (PassingExpression(Take, receiverSyntax, range))
                                    |> Result.map (fun consumed ->
                                        { Kind = BoundUnary(BoundRetainedCallbackFinish target.FunctionId, consumed)
                                          Type = target.ResultType
                                          Origin = range })
                                | Some target ->
                                    let receiverSyntax =
                                        match target.ParameterModes with
                                        | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                        | _ -> receiverSyntax

                                    bindCall methodName target (receiverSyntax :: arguments)
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM039"
                                            services.Tree
                                            range
                                            "missing trusted ThreadHandle.Join surface"
                                    ))
                    | Some _, "Spawn" when
                        (services.ResolveOwnedFunction true receiver.Type methodName
                         |> Result.toOption
                         |> Option.flatten
                         |> Option.exists (fun target -> target.ConcurrencyPrimitive = Some RuntimeScopeSpawn))
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(diagnostic "SEM202" services.Tree range "Scope.Spawn requires a mutable scope")
                    | Some _, "Spawn" when
                        services.ResolveOwnedFunction true receiver.Type methodName
                        |> Result.toOption
                        |> Option.flatten
                        |> Option.exists (fun target -> target.ConcurrencyPrimitive = Some RuntimeScopeSpawn)
                        ->
                        bindRepeatedCallback
                            range
                            "Scope.Spawn"
                            []
                            None
                            bodyState.AmbientFailureType
                            false
                            true
                            false
                            true
                            false
                            None
                            false
                            arguments
                        |> Result.bind (fun work ->
                            let resultType, failureType =
                                match work.Kind with
                                | BoundClosedThunk(_, _, resultType, failureType) -> resultType, failureType
                                | _ -> invalidOp "Scope.Spawn did not bind closed work"

                            requireThreadOutcomeSend "Scope.Spawn" range resultType failureType
                            |> Result.bind (fun () ->
                                services.ResolveOwnedGenericApplication
                                    receiver.Type
                                    methodName
                                    [ resultType; work.Type ])
                            |> Result.bind (function
                                | Some target when target.ConcurrencyPrimitive = Some RuntimeScopeSpawn ->
                                    Ok
                                        { Kind = BoundBinary(receiver, BoundScopeSpawn target.FunctionId, work)
                                          Type = target.ResultType
                                          Origin = range }
                                | Some _
                                | None ->
                                    Error(
                                        diagnostic "SEM039" services.Tree range "missing trusted Scope.Spawn surface"
                                    )))
                    | _ when
                        services.TryFixedArray receiver.Type |> Option.isSome
                        && methodName.Text = "Count"
                        ->
                        unary BoundFixedArrayCount builtins.USize
                    | _ when
                        services.TryFixedArray receiver.Type |> Option.isSome
                        && methodName.Text = "AsSpan"
                        ->
                        let array = services.TryFixedArray receiver.Type |> Option.get

                        unary
                            BoundFixedArrayAsSpan
                            (services.RequestBuiltinApplication BuiltinSpan array.ElementTypeId)
                    | _ ->
                        let methodOwner =
                            match tryDefinition receiver.Type with
                            | Some { Kind = ViewType payload }
                            | Some { Kind = MutViewType payload } -> payload
                            | _ -> receiver.Type

                        match resolveOwned true methodOwner methodName with
                        | Ok(Some target) when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                            bindOrdinaryTransfer receiver.Type None (PassingExpression(Take, receiverSyntax, range))
                            |> Result.map (fun consumed ->
                                { Kind = BoundUnary(BoundRetainedCallbackFinish target.FunctionId, consumed)
                                  Type = target.ResultType
                                  Origin = range })
                        | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                            let receiverSyntax =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindInferredCall
                                methodName
                                target
                                (List.replicate target.GenericParameters.Length None)
                                None
                                (receiverSyntax :: arguments)
                        | Ok(Some target) ->
                            let receiverSyntax =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindCall methodName target (receiverSyntax :: arguments)
                        | Ok None -> bindInterfaceReceiverCall methodOwner receiverSyntax methodName arguments
                        | Error problem -> Error problem)
            | CallExpression(_, _, _) ->
                Error(diagnostic "SEM031" services.Tree range "call target must be a function name")
            | FixedArrayExpression(values, _) ->
                let finish typeId (bound: Result<BoundExpression, Diagnostic> list) =
                    match
                        bound
                        |> List.tryPick (function
                            | Ok _ -> None
                            | Error problem -> Some problem)
                    with
                    | Some problem -> Error problem
                    | None ->
                        let values = bound |> List.choose Result.toOption

                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    services.Tree
                                    range
                                    "owning aggregate transfer must follow every operation that can exit"
                            )
                        else
                            Ok
                                { Kind = BoundFixedArray values
                                  Type = typeId
                                  Origin = range }

                match bodyState.ExpectedType |> Option.bind services.TryFixedArray with
                | Some array when uint64 values.Length <> array.Length ->
                    Error(
                        diagnostic
                            "SEM211"
                            services.Tree
                            range
                            $"fixed-array literal expects {array.Length} elements, found {values.Length}"
                    )
                | Some array -> values |> List.map (bindTransfer array.ElementTypeId) |> finish array.TypeId
                | None when bodyState.ExpectedType.IsSome ->
                    Error(
                        diagnostic
                            "SEM212"
                            services.Tree
                            range
                            "fixed-array literal requires a fixed-array expected type"
                    )
                | None ->
                    match values with
                    | [] ->
                        Error(
                            diagnostic
                                "SEM213"
                                services.Tree
                                range
                                "empty fixed-array literal requires an expected type"
                        )
                    | firstSyntax :: remaining ->
                        bindWithoutExpected bindExpression firstSyntax
                        |> Result.bind (fun first ->
                            if not (isCopy Set.empty first.Type) then
                                Error(
                                    diagnostic
                                        "SEM214"
                                        services.Tree
                                        range
                                        "inferred fixed-array literal requires Copy elements or an explicit array type"
                                )
                            else
                                let typeId = services.RequestFixedArray first.Type (uint64 values.Length)

                                (Ok first :: (remaining |> List.map (bindExpected first.Type bindExpression)))
                                |> finish typeId)
            | FixedArrayRepeatExpression(valueSyntax, lengthSyntax, _) ->
                let length =
                    bindExpected builtins.USize bindExpression lengthSyntax
                    |> Result.bind (fun value ->
                        if value.Type <> builtins.USize then
                            Error(
                                diagnostic
                                    "SEM215"
                                    services.Tree
                                    value.Origin
                                    "fixed-array repeat length must have type usize"
                            )
                        else
                            Meta.evaluateConstant bodyState.ConstantBudget builtins services.Tree.FileId value
                            |> Result.map (fun normalized ->
                                match normalized.Kind with
                                | BoundUnsignedConstant length -> length
                                | _ -> invalidOp "usize constant evaluation must produce an unsigned constant"))

                length
                |> Result.bind (fun length ->
                    match bodyState.ExpectedType |> Option.bind services.TryFixedArray with
                    | Some array when array.Length <> length ->
                        Error(
                            diagnostic
                                "SEM216"
                                services.Tree
                                range
                                $"fixed-array repeat length {length} does not match expected length {array.Length}"
                        )
                    | Some array ->
                        bindTransfer array.ElementTypeId valueSyntax
                        |> Result.bind (fun value ->
                            if isCopy Set.empty value.Type then
                                Ok
                                    { Kind = BoundFixedArrayRepeat(value, length)
                                      Type = array.TypeId
                                      Origin = range }
                            else
                                Error(
                                    diagnostic
                                        "SEM217"
                                        services.Tree
                                        range
                                        "fixed-array repeat requires a Copy element"
                                ))
                    | None when bodyState.ExpectedType.IsSome ->
                        Error(
                            diagnostic
                                "SEM212"
                                services.Tree
                                range
                                "fixed-array literal requires a fixed-array expected type"
                        )
                    | None ->
                        bindWithoutExpected bindExpression valueSyntax
                        |> Result.bind (fun value ->
                            if isCopy Set.empty value.Type then
                                Ok
                                    { Kind = BoundFixedArrayRepeat(value, length)
                                      Type = services.RequestFixedArray value.Type length
                                      Origin = range }
                            else
                                Error(
                                    diagnostic
                                        "SEM217"
                                        services.Tree
                                        range
                                        "fixed-array repeat requires a Copy element"
                                )))
            | TupleExpression(values, tupleRange) ->
                let expectedElements =
                    bodyState.ExpectedType
                    |> Option.bind tryDefinition
                    |> Option.bind (fun definition ->
                        match definition.Kind with
                        | TupleType elements when elements.Length = values.Length -> Some elements
                        | _ -> None)

                let bound =
                    values
                    |> List.mapi (fun index value ->
                        expectedElements
                        |> Option.bind (List.tryItem index)
                        |> Option.map (fun expected -> bindTransfer expected value)
                        |> Option.defaultWith (fun () -> bindWithoutExpected bindExpression value))

                match
                    bound
                    |> List.tryPick (function
                        | Error problem -> Some problem
                        | Ok _ -> None)
                with
                | Some problem -> Error problem
                | None ->
                    let values: BoundExpression list = bound |> List.choose Result.toOption
                    let typeId = services.RequestTupleType(values |> List.map _.Type)

                    match tryDefinition typeId with
                    | None -> Error(diagnostic "SEM311" services.Tree tupleRange "tuple type identity is unavailable")
                    | Some definition when List.contains builtins.Allocator (values |> List.map _.Type) ->
                        Error(diagnostic "SEM148" services.Tree tupleRange "Allocator cannot be stored in a tuple")
                    | Some _ when transferPrecedesExit values ->
                        Error(
                            diagnostic
                                "SEM173"
                                services.Tree
                                tupleRange
                                "owning tuple transfer must follow every operation that can exit"
                        )
                    | Some definition ->
                        Ok
                            { Kind = BoundProduct(typeId, List.zip (definition.Fields |> List.map _.FieldId) values)
                              Type = typeId
                              Origin = tupleRange }
            | ProductExpression(typeExpression, fields, _) ->
                match services.ResolveTypeExpression (bodyConstantScope bodyState) typeExpression with
                | Error problem -> Error problem
                | Ok typeId ->
                    match tryDefinition typeId with
                    | None -> Error(diagnostic "SEM033" services.Tree range "type is not constructible")
                    | Some { Kind = OpaqueType _ } when not (services.IsLocalType typeId) ->
                        Error(diagnostic "SEM176" services.Tree range "opaque representation is module-owned")
                    | Some definition when
                        (match definition.Kind with
                         | ViewType _
                         | MutViewType _
                         | SpanType _
                         | MutableSpanType _
                         | ListType _ -> true
                         | _ -> false)
                        ->
                        Error(
                            diagnostic
                                "SEM204"
                                services.Tree
                                range
                                "compiler-known view construction requires an authenticated place"
                        )
                    | Some definition when not definition.Cases.IsEmpty ->
                        Error(
                            diagnostic
                                "SEM059"
                                services.Tree
                                range
                                $"sum case construction requires '{definition.Name}.Case'"
                        )
                    | Some definition ->
                        let supplied =
                            fields
                            |> List.choose (fun (name, value) ->
                                name |> Option.map (fun name -> name.Text, (name, value)))

                        let duplicate =
                            supplied
                            |> List.groupBy fst
                            |> List.tryFind (fun (_, values) -> values.Length > 1)

                        match duplicate with
                        | Some(name, values) ->
                            let token, _ = values[1] |> snd
                            Error(diagnostic "SEM034" services.Tree token.Range $"duplicate field '{name}'")
                        | None ->
                            let byName = supplied |> Map.ofList

                            let unknown =
                                byName
                                |> Map.toList
                                |> List.tryFind (fun (name, _) ->
                                    definition.Fields |> List.exists (fun field -> field.Name = name) |> not)

                            match unknown with
                            | Some(name, (token, _)) ->
                                Error(
                                    diagnostic
                                        "SEM035"
                                        services.Tree
                                        token.Range
                                        $"unknown field '{name}' on '{definition.Name}'"
                                )
                            | None ->
                                let missing =
                                    definition.Fields
                                    |> List.tryFind (fun field -> not (byName.ContainsKey field.Name))

                                match missing with
                                | Some field ->
                                    Error(
                                        diagnostic
                                            "SEM036"
                                            services.Tree
                                            range
                                            $"missing field '{field.Name}' on '{definition.Name}'"
                                    )
                                | None ->
                                    let boundFields =
                                        definition.Fields
                                        |> List.map (fun field ->
                                            let _, syntax = byName[field.Name]
                                            field, bindTransfer field.Type syntax)

                                    match
                                        boundFields
                                        |> List.tryPick (fun (_, value) ->
                                            match value with
                                            | Error problem -> Some problem
                                            | Ok _ -> None)
                                    with
                                    | Some problem -> Error problem
                                    | None ->
                                        let values =
                                            boundFields
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok value -> Some(field, value)
                                                | Error _ -> None)

                                        if transferPrecedesExit (values |> List.map snd) then
                                            Error(
                                                diagnostic
                                                    "SEM173"
                                                    services.Tree
                                                    range
                                                    "owning aggregate transfer must follow every operation that can exit"
                                            )
                                        else
                                            match
                                                values |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                                            with
                                            | Some(field, _) ->
                                                Error(
                                                    diagnostic
                                                        "SEM037"
                                                        services.Tree
                                                        range
                                                        $"field '{field.Name}' has the wrong type"
                                                )
                                            | None ->
                                                Ok
                                                    { Kind =
                                                        BoundProduct(
                                                            typeId,
                                                            values
                                                            |> List.map (fun (field, value) -> field.FieldId, value)
                                                        )
                                                      Type = typeId
                                                      Origin = range }
            | BracketExpression(receiverSyntax, [ item ], _) ->
                let rec arrayPlace (receiver: BoundExpression) =
                    match receiver.Kind with
                    | BoundLocal _ -> true
                    | BoundField(owner, _) -> arrayPlace owner
                    | _ -> false

                bindWithoutExpected bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match services.TryFixedArray receiver.Type with
                    | None ->
                        Error(
                            diagnostic
                                "SEM079"
                                services.Tree
                                range
                                "bracket suffix is neither a generic application nor an index"
                        )
                    | Some array ->
                        let indexSyntax =
                            match item.Tokens with
                            | [ token ] when token.Kind = Integer -> Some(IntegerExpression token)
                            | [ token ] when token.Kind = Identifier -> Some(NameExpression token)
                            | _ -> None

                        match indexSyntax with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM218"
                                    services.Tree
                                    item.Range
                                    "fixed-array index currently requires one usize value or integer literal"
                            )
                        | Some indexSyntax ->
                            bindExpected builtins.USize bindExpression indexSyntax
                            |> Result.bind (fun index ->
                                match index.Kind with
                                | _ when index.Type <> builtins.USize ->
                                    Error(
                                        diagnostic
                                            "SEM218"
                                            services.Tree
                                            item.Range
                                            "fixed-array index must have type usize"
                                    )
                                | _ when not (arrayPlace receiver) ->
                                    Error(
                                        diagnostic
                                            "SEM218"
                                            services.Tree
                                            (expressionRange receiverSyntax)
                                            "fixed-array indexing currently requires a local or field place"
                                    )
                                | BoundUnsignedConstant value when value >= array.Length ->
                                    Error(
                                        diagnostic
                                            "SEM219"
                                            services.Tree
                                            item.Range
                                            "fixed-array index is out of bounds"
                                    )
                                | _ ->
                                    let resultType =
                                        if isCopy Set.empty array.ElementTypeId then
                                            array.ElementTypeId
                                        else
                                            services.RequestBuiltinApplication BuiltinView array.ElementTypeId

                                    Ok
                                        { Kind = BoundBinary(receiver, BoundFixedArrayIndex, index)
                                          Type = resultType
                                          Origin = range }))
            | MemberExpression((NameExpression typeName as typeExpression), Some caseName, _) when
                services.IsKnownType typeName.Text && unshadowedName bodyState typeName
                ->
                bindEmptyCase typeExpression caseName
            | MemberExpression((BracketExpression(NameExpression typeName, _, _) as typeExpression), Some caseName, _) when
                services.IsKnownType typeName.Text && unshadowedName bodyState typeName
                ->
                bindEmptyCase typeExpression caseName
            | MemberExpression(receiverSyntax, name, _) ->
                match name, bindWithoutExpected bindExpression receiverSyntax with
                | None, _ -> Error(diagnostic "SEM038" services.Tree range "member name is missing")
                | _, Error problem -> Error problem
                | Some name, Ok receiver ->
                    let receiverKind =
                        tryDefinition receiver.Type
                        |> Option.map _.Kind
                        |> Option.orElseWith (fun () ->
                            services.ResolveBuiltinApplication receiver.Type |> Option.map fst)

                    match
                        receiverKind
                        |> Option.filter (fun definition ->
                            match definition with
                            | OpaqueType _ -> services.IsLocalType receiver.Type
                            | _ -> true)
                        |> Option.bind (fun definition ->
                            match definition with
                            | ViewType payload
                            | MutViewType payload -> tryDefinition payload
                            | _ -> tryDefinition receiver.Type)
                        |> Option.bind (fun definition ->
                            definition.Fields |> List.tryFind (fun field -> field.Name = name.Text))
                    with
                    | None -> Error(diagnostic "SEM039" services.Tree name.Range $"type has no field '{name.Text}'")
                    | Some field ->
                        let resultType =
                            match bodyState.ExpectedType |> Option.bind tryDefinition with
                            | Some { Kind = ViewType payload } when payload = field.Type -> bodyState.ExpectedType.Value
                            | Some { Kind = MutViewType payload } when
                                payload = field.Type && mutableSyntax receiverSyntax
                                ->
                                bodyState.ExpectedType.Value
                            | _ when
                                isCopy Set.empty field.Type
                                || (match tryDefinition field.Type |> Option.map _.Kind with
                                    | Some(ViewType _)
                                    | Some(MutViewType _) -> true
                                    | _ -> false)
                                ->
                                field.Type
                            | _ ->
                                match receiverKind with
                                | Some(ViewType _) -> services.RequestBuiltinApplication BuiltinView field.Type
                                | Some(MutViewType _) -> services.RequestBuiltinApplication BuiltinMutView field.Type
                                | _ -> field.Type

                        Ok
                            { Kind = BoundField(receiver, field.FieldId)
                              Type = resultType
                              Origin = range }
            | BracketExpression(_, _, _) ->
                Error(
                    diagnostic
                        "SEM079"
                        services.Tree
                        range
                        "bracket suffix is neither a generic application nor an index"
                )
            | IsExpression(subject, pattern, _) ->
                match bindWithoutExpected bindExpression subject with
                | Error problem -> Error problem
                | Ok subject when isBox subject.Type ->
                    Error(diagnostic "SEM153" services.Tree range "Box pattern subject requires owner provenance")
                | Ok subject ->
                    bindPattern subject.Type false pattern
                    |> Result.map (fun pattern ->
                        let subjectLocal, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next
                        let resultLocal, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next

                        { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                          Type = builtins.Bool
                          Origin = range })
            | MatchExpression(subjectSyntax, arms, _) ->
                match bindWithoutExpected bindExpression subjectSyntax with
                | Error problem -> Error problem
                | Ok subject when isBox subject.Type ->
                    Error(diagnostic "SEM153" services.Tree range "Box match subject requires owner provenance")
                | Ok subject ->
                    let boundArms = ResizeArray<BoundMatchArm>()
                    let covered = HashSet<string>(StringComparer.Ordinal)
                    let coveredCases = HashSet<CaseId>()
                    let mutable wildcardCovered = false
                    let mutable productCovered = false
                    let outer = localNames ()
                    let initial = availability outer
                    let initialUses = bodyState.ArmedUses
                    let armStates = ResizeArray<Map<string, bool>>()
                    let armUses = ResizeArray<Map<LocalId, CleanupId>>()
                    let mutable inferredArmType = bodyState.ExpectedType

                    let rec coverageKey pattern =
                        match pattern with
                        | BoundWildcard
                        | BoundBinding _ -> "*"
                        | BoundInt32Pattern value -> $"i:{value}"
                        | BoundInt32RangePattern(lower, upper, inclusive) -> $"r:{lower}:{upper}:{inclusive}"
                        | BoundBooleanPattern value -> $"b:{value}"
                        | BoundCasePattern(_, caseId, payload) ->
                            let payloadKey = payload |> List.map coverageKey |> String.concat ","
                            $"c:{CaseId.value caseId}({payloadKey})"
                        | BoundProductPattern(typeId, fields) ->
                            let fieldKey =
                                fields
                                |> List.map (fun (fieldId, fieldPattern) ->
                                    $"{FieldId.value fieldId}:{coverageKey fieldPattern}")
                                |> String.concat ","

                            $"p:{TypeId.value typeId}({fieldKey})"

                    let rec payloadIrrefutable pattern =
                        match pattern with
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let irrefutable pattern =
                        match pattern with
                        | BoundCasePattern(_, _, payload) -> payload |> List.forall payloadIrrefutable
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let caseIdentity pattern =
                        match pattern with
                        | BoundCasePattern(_, caseId, _) -> Some caseId
                        | _ -> None

                    for arm in arms do
                        restoreAvailability initial
                        bodyState.ArmedUses <- initialUses

                        match bindPattern subject.Type true arm.Pattern with
                        | Error problem -> bodyState.Errors.Add problem
                        | Ok pattern ->
                            let previousPatternOwners = bodyState.PatternOwners
                            let previousPatternSubjects = bodyState.RepresentedPatternSubjects

                            bodyState.PatternOwners <-
                                Set.union bodyState.PatternOwners (Set.ofList (patternLocals pattern))

                            if consumesCompleteOwner true subject.Type pattern then
                                match subject.Kind with
                                | BoundLocal local
                                | BoundTransfer(true, _, { Kind = BoundLocal local }) ->
                                    bodyState.RepresentedPatternSubjects <-
                                        Set.add local bodyState.RepresentedPatternSubjects
                                | _ -> ()

                            let condition = arm.Condition |> Option.map bindCondition
                            let afterCondition = availability outer

                            let conditionOwners =
                                bodyState.Locals
                                |> Seq.choose (fun (KeyValue(name, local)) ->
                                    if outer.Contains name then None else Some local.Id)
                                |> Set.ofSeq

                            bodyState.PatternOwners <- Set.union bodyState.PatternOwners conditionOwners

                            if
                                patternLocals pattern
                                |> List.exists (fun local ->
                                    bodyState.Locals.Values
                                    |> Seq.exists (fun binding -> binding.Id = local && not binding.Available))
                            then
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM126"
                                        services.Tree
                                        arm.Range
                                        "match condition cannot retire a pattern binding"
                                )

                            if
                                initial
                                |> Map.exists (fun name available -> available && not afterCondition[name])
                            then
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM126"
                                        services.Tree
                                        arm.Range
                                        "match condition cannot retire an outer binding"
                                )

                            let value =
                                match inferredArmType with
                                | Some expected -> bindExpected expected bindExpression arm.Value
                                | None -> bindExpression arm.Value

                            match condition with
                            | Some(Ok condition) when condition.Type <> builtins.Bool ->
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM061"
                                        services.Tree
                                        condition.Origin
                                        "match arm condition must be bool"
                                )
                            | Some(Error problem) -> bodyState.Errors.Add problem
                            | _ -> ()

                            match value with
                            | Error problem -> bodyState.Errors.Add problem
                            | Ok value ->
                                if inferredArmType.IsNone then
                                    match value.Kind with
                                    | BoundFail _
                                    | BoundPanic
                                    | BoundTrap -> ()
                                    | _ -> inferredArmType <- Some value.Type

                                if
                                    not (expressionDiverges value)
                                    && not (
                                        condition |> Option.exists (Result.toOption >> Option.exists expressionDiverges)
                                    )
                                then
                                    let outgoing =
                                        match value.Kind with
                                        | BoundLocal local
                                        | BoundTransfer(false, _, { Kind = BoundLocal local }) -> Some local
                                        | _ -> None

                                    validatePatternOwners
                                        (Set.difference bodyState.PatternOwners previousPatternOwners)
                                        outgoing
                                        arm.Range

                                    armStates.Add(availability outer)
                                    armUses.Add bodyState.ArmedUses

                                let key = coverageKey pattern
                                let caseCovered = caseIdentity pattern |> Option.exists coveredCases.Contains

                                if wildcardCovered || productCovered || caseCovered || covered.Contains key then
                                    bodyState.Errors.Add(
                                        diagnostic "SEM062" services.Tree arm.Range "unreachable match arm"
                                    )
                                else
                                    if arm.Condition.IsNone then
                                        covered.Add key |> ignore
                                        wildcardCovered <- key = "*"

                                        match caseIdentity pattern with
                                        | Some caseId when irrefutable pattern -> coveredCases.Add caseId |> ignore
                                        | _ -> ()

                                        match pattern with
                                        | BoundProductPattern _ when irrefutable pattern -> productCovered <- true
                                        | _ -> ()

                                    boundArms.Add(
                                        { Pattern = pattern
                                          Condition =
                                            condition
                                            |> Option.bind (function
                                                | Ok value -> Some value
                                                | Error _ -> None)
                                          Value = value
                                          Origin = arm.Range }
                                    )

                            bodyState.PatternOwners <- previousPatternOwners
                            bodyState.RepresentedPatternSubjects <- previousPatternSubjects

                        restoreLocals outer

                    restoreAvailability initial
                    bodyState.ArmedUses <- initialUses

                    if armStates.Count > 0 then
                        if armUses |> Seq.exists ((<>) armUses[0]) then
                            bodyState.Errors.Add(
                                diagnostic "SEM169" services.Tree range "resource ownership differs across match join"
                            )

                        bodyState.ArmedUses <- armUses[0]

                        initial
                        |> Map.iter (fun name _ ->
                            if
                                requiresConsistentOwnership bodyState.Locals[name]
                                && (armStates |> Seq.exists (fun state -> state[name] <> armStates[0][name]))
                            then
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM169"
                                        services.Tree
                                        range
                                        "incoming ownership differs across match join"
                                )

                            bodyState.Locals[name].Available <- armStates |> Seq.forall (fun state -> state[name]))

                    if boundArms.Count = 0 then
                        Error(diagnostic "SEM063" services.Tree range "match must have at least one valid arm")
                    else
                        let terminalRoot (expression: BoundExpression) =
                            match expression.Kind with
                            | BoundFail _
                            | BoundPanic
                            | BoundTrap -> true
                            | _ -> false

                        let resultType =
                            boundArms
                            |> Seq.tryFind (fun arm -> not (terminalRoot arm.Value))
                            |> Option.map (fun arm -> arm.Value.Type)
                            |> Option.defaultValue boundArms[0].Value.Type

                        let resultArms =
                            boundArms
                            |> Seq.map (fun arm ->
                                if terminalRoot arm.Value then
                                    { arm with
                                        Value = { arm.Value with Type = resultType } }
                                else
                                    arm)
                            |> Seq.toList

                        if resultArms |> List.exists (fun arm -> arm.Value.Type <> resultType) then
                            Error(diagnostic "SEM064" services.Tree range "match arms must have the same result type")
                        else
                            let exhaustive =
                                if wildcardCovered then
                                    true
                                elif subject.Type = builtins.Bool then
                                    covered.Contains "b:True" && covered.Contains "b:False"
                                else
                                    let definition =
                                        match tryDefinition subject.Type with
                                        | Some { Kind = ViewType payload }
                                        | Some { Kind = MutViewType payload } -> tryDefinition payload
                                        | definition -> definition

                                    match definition with
                                    | Some definition when not definition.Cases.IsEmpty ->
                                        definition.Cases |> List.forall (fun case -> coveredCases.Contains case.CaseId)
                                    | Some definition when
                                        definition.Kind = StructType
                                        || definition.Kind = ViewStructType
                                        || (match definition.Kind with
                                            | TupleType _ -> true
                                            | _ -> false)
                                        ->
                                        productCovered
                                    | _ -> false

                            if not exhaustive then
                                Error(diagnostic "SEM065" services.Tree range "match is not exhaustive")
                            elif isBox resultType then
                                Error(
                                    diagnostic "SEM152" services.Tree range "Box-valued match requires owner provenance"
                                )
                            else
                                let aggregateOwner =
                                    not (isCopy Set.empty subject.Type)
                                    && (tryDefinition subject.Type
                                        |> Option.exists (fun definition ->
                                            definition.Kind = StructType
                                            || definition.Kind = UnionType
                                            || (match definition.Kind with
                                                | TupleType _ -> true
                                                | _ -> false)))

                                let completeOwner =
                                    aggregateOwner
                                    && (resultArms
                                        |> List.forall (fun arm -> consumesCompleteOwner false subject.Type arm.Pattern))

                                let cleanupSafeOwner =
                                    completeOwner
                                    && (resultArms
                                        |> List.forall (fun arm -> consumesCompleteOwner true subject.Type arm.Pattern))

                                let partialOwner =
                                    aggregateOwner
                                    && not completeOwner
                                    && (resultArms |> List.exists (fun arm -> patternHasBinding arm.Pattern))

                                let retire local =
                                    let disarm = Map.tryFind local.Id bodyState.ArmedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses
                                    disarm

                                let rec ownsFreshResult (value: BoundExpression) =
                                    match value.Kind with
                                    | BoundLocal _
                                    | BoundField _
                                    | BoundPass _ -> false
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested) -> ownsFreshResult nested
                                    | _ -> true

                                let boundSubject =
                                    if completeOwner && not cleanupSafeOwner then
                                        Error(
                                            diagnostic
                                                "SEM170"
                                                services.Tree
                                                range
                                                "aggregate pattern cannot bypass an exact cleanup owner"
                                        )
                                    elif partialOwner then
                                        Error(
                                            diagnostic
                                                "SEM207"
                                                services.Tree
                                                range
                                                "partial non-Copy aggregate decomposition has no residual owner"
                                        )
                                    elif completeOwner then
                                        match subject.Kind with
                                        | BoundTransfer(true, _, { Kind = BoundLocal _ }) -> Ok subject
                                        | _ when ownsFreshResult subject -> Ok subject
                                        | _ ->
                                            match subjectSyntax with
                                            | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                                                let local = bodyState.Locals[name.Text]

                                                let takeAuthority =
                                                    parameters
                                                    |> List.tryFind (fun parameter -> parameter.LocalId = local.Id)
                                                    |> Option.forall (fun parameter -> parameter.Mode = Take)

                                                if not takeAuthority then
                                                    Error(
                                                        diagnostic
                                                            "SEM207"
                                                            services.Tree
                                                            name.Range
                                                            "consuming aggregate match requires Take authority"
                                                    )
                                                elif not local.Available then
                                                    Error(
                                                        diagnostic
                                                            "SEM117"
                                                            services.Tree
                                                            name.Range
                                                            $"binding '{name.Text}' was retired"
                                                    )
                                                else
                                                    Ok
                                                        { subject with
                                                            Kind = BoundTransfer(true, retire local, subject) }
                                            | _ ->
                                                Error(
                                                    diagnostic
                                                        "SEM207"
                                                        services.Tree
                                                        range
                                                        "consuming aggregate match requires an owned local subject"
                                                )
                                    elif aggregateOwner then
                                        Ok subject
                                    else
                                        match subjectSyntax with
                                        | NameExpression name when
                                            bodyState.Locals.ContainsKey name.Text
                                            && not (isCopy Set.empty subject.Type)
                                            ->
                                            let local = bodyState.Locals[name.Text]

                                            if local.Available then
                                                retire local |> ignore

                                            Ok subject
                                        | _ -> Ok subject

                                boundSubject
                                |> Result.map (fun subject ->
                                    let subjectLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next
                                    let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next

                                    { Kind = BoundMatch(subject, subjectLocal, resultArms, resultLocal)
                                      Type = resultType
                                      Origin = range })
            | InvalidExpression _ -> Error(diagnostic "SEM020" services.Tree range "invalid expression")

        and bindTransfer expectedTransferType syntax : Result<BoundExpression, Diagnostic> =
            if services.IsOpaqueReturn expectedTransferType then
                match syntax with
                | PassingExpression(_, _, range) ->
                    Error(
                        diagnostic
                            "SEM183"
                            services.Tree
                            range
                            "explicit transfer into an opaque return requires projected owner disposition"
                    )
                | _ ->
                    bindWithoutExpected bindExpression syntax
                    |> Result.bind (services.BindOpaqueReturn expectedTransferType)
            else
                bindOrdinaryTransfer expectedTransferType None syntax

        and bindOrdinaryTransfer expectedTransferType boundOperand syntax : Result<BoundExpression, Diagnostic> =
            let explicitTake, operand =
                match syntax with
                | PassingExpression(Take, operand, _) -> true, operand
                | PassingExpression(_, _, range) -> false, InvalidExpression range
                | _ -> false, syntax

            let wholeOwnerFieldRoot syntax =
                match syntax with
                | MemberExpression(NameExpression root, Some field, _) ->
                    match bodyState.Locals.TryGetValue root.Text with
                    | true, local ->
                        tryDefinition local.Type
                        |> Option.bind (fun definition ->
                            definition.Fields
                            |> List.tryFind (fun owned -> owned.Name = field.Text)
                            |> Option.filter (fun owned ->
                                definition.Fields
                                |> List.filter (fun candidate -> candidate.FieldId <> owned.FieldId)
                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                            |> Option.map (fun _ -> root, local))
                    | _ -> None
                | _ -> None

            let rec lookParameterRoot =
                function
                | NameExpression root when bodyState.Locals.ContainsKey root.Text ->
                    bodyState.LookParameters.Contains bodyState.Locals[root.Text].Id
                | MemberExpression(receiver, Some _, _) -> lookParameterRoot receiver
                | _ -> false

            match operand with
            | InvalidExpression range ->
                Error(diagnostic "SEM121" services.Tree range "storage transfer cannot use 'change'")
            | _ ->
                (match boundOperand with
                 | Some value -> Ok value
                 | None ->
                     match operand, tryDefinition expectedTransferType |> Option.map _.Kind with
                     | MemberExpression _, (Some(ViewType _) | Some(MutViewType _)) ->
                         bindExpected expectedTransferType bindExpression operand
                     | MemberExpression _, _ -> bindExpression operand
                     | _ -> bindExpected expectedTransferType bindExpression operand)
                |> Result.bind (fun value ->
                    if
                        explicitTake
                        && (match operand with
                            | MemberExpression _ -> wholeOwnerFieldRoot operand |> Option.isNone
                            | _ -> false)
                    then
                        Error(
                            diagnostic
                                "SEM124"
                                services.Tree
                                (expressionRange operand)
                                "field transfer requires consuming its single-field owner"
                        )
                    elif
                        isNonCopyViewField value
                        && not explicitTake
                        && (match tryDefinition expectedTransferType |> Option.map _.Kind with
                            | Some(ViewType _)
                            | Some(MutViewType _) -> false
                            | _ -> true)
                    then
                        Error(
                            diagnostic
                                "SEM206"
                                services.Tree
                                (expressionRange operand)
                                "non-Copy field observation through a View cannot transfer ownership"
                        )
                    elif value.Type <> expectedTransferType then
                        Error(
                            diagnostic
                                "SEM019"
                                services.Tree
                                (expressionRange syntax)
                                "stored value has the wrong type"
                        )
                    elif not (isCopy Set.empty expectedTransferType) && lookParameterRoot operand then
                        Error(
                            diagnostic
                                "SEM207"
                                services.Tree
                                (expressionRange operand)
                                "Look parameter ownership cannot be transferred"
                        )
                    elif not explicitTake && not (isMustDrop Set.empty expectedTransferType) then
                        Ok value
                    elif isCopy Set.empty expectedTransferType then
                        Ok value
                    else
                        match operand with
                        | MemberExpression _ when explicitTake ->
                            match wholeOwnerFieldRoot operand with
                            | Some(token, local) when not local.Available ->
                                Error(
                                    diagnostic "SEM117" services.Tree token.Range $"binding '{token.Text}' was retired"
                                )
                            | Some(token, local) when bodyState.DeferredLocals.Contains local.Id ->
                                Error(
                                    diagnostic
                                        "SEM155"
                                        services.Tree
                                        token.Range
                                        $"binding '{token.Text}' is required by an active defer"
                                )
                            | Some(_, local) ->
                                let disarm = Map.tryFind local.Id bodyState.ArmedUses
                                local.Available <- false
                                local.Retirements <- local.Retirements + 1
                                bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

                                Ok
                                    { Kind = BoundTransfer(true, disarm, value)
                                      Type = value.Type
                                      Origin = expressionRange syntax }
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM124"
                                        services.Tree
                                        (expressionRange operand)
                                        "field transfer requires consuming its single-field owner"
                                )
                        | NameExpression token ->
                            match bodyState.Locals.TryGetValue token.Text with
                            | true, local when not local.Available ->
                                Error(
                                    diagnostic "SEM117" services.Tree token.Range $"binding '{token.Text}' was retired"
                                )
                            | true, local when explicitTake ->
                                if bodyState.DeferredLocals.Contains local.Id then
                                    Error(
                                        diagnostic
                                            "SEM155"
                                            services.Tree
                                            token.Range
                                            $"binding '{token.Text}' is required by an active defer"
                                    )
                                else
                                    let disarm = Map.tryFind local.Id bodyState.ArmedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

                                    Ok
                                        { Kind = BoundTransfer(true, disarm, value)
                                          Type = value.Type
                                          Origin = expressionRange syntax }
                            | true, local when not (isCopy Set.empty local.Type) ->
                                Error(
                                    diagnostic
                                        "SEM120"
                                        services.Tree
                                        token.Range
                                        $"storage transfer of '{token.Text}' requires explicit 'take'"
                                )
                            | true, _ ->
                                Ok
                                    { Kind = BoundTransfer(false, None, value)
                                      Type = value.Type
                                      Origin = expressionRange syntax }
                            | _ -> Error(diagnostic "SEM015" services.Tree token.Range $"unknown value '{token.Text}'")
                        | _ ->
                            Ok
                                { Kind = BoundTransfer(false, None, value)
                                  Type = value.Type
                                  Origin = expressionRange syntax })

        and containsBreakForCurrentLoop statement =
            match statement with
            | BoundBreak _ -> true
            | BoundIf(_, whenTrue, whenFalse, _) ->
                List.exists containsBreakForCurrentLoop whenTrue
                || List.exists containsBreakForCurrentLoop whenFalse
            | BoundBlock(statements, _) -> List.exists containsBreakForCurrentLoop statements
            | BoundWhile _
            | BoundLoop _ -> false
            | _ -> false

        and statementDiverges statement =
            match statement with
            | BoundReturn _ -> true
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _) -> expressionDiverges value
            | BoundFieldAssignment(_, value, _) -> expressionDiverges value
            | BoundIf(_, whenTrue, whenFalse, _) -> sequenceDiverges whenTrue && sequenceDiverges whenFalse
            | BoundWhile({ Kind = BoundBooleanConstant true }, body, _)
            | BoundLoop(body, _) when not (List.exists containsBreakForCurrentLoop body) -> true
            | BoundDefer _ -> false
            | BoundBlock(statements, _) -> sequenceDiverges statements
            | _ -> false

        and sequenceDiverges statements =
            statements |> List.exists statementDiverges

        and completeBodyStatements name resultType range statements =
            if sequenceDiverges statements then
                statements
            elif resultType = builtins.Unit then
                let returnLocal, next = SemanticContext.addLocal bodyState.Context
                bodyState.Context <- next

                statements
                @ [ BoundReturn(
                        returnLocal,
                        { Kind = BoundUnitConstant
                          Type = builtins.Unit
                          Origin = range },
                        range
                    ) ]
            else
                bodyState.Errors.Add(
                    diagnostic "SEM030" services.Tree range $"function '{name}' may not return a value"
                )

                statements

        and tryObligationDefinition typeId =
            tryDefinition typeId
            |> Option.orElseWith (fun () ->
                BuiltinTypes.tryIdentity builtins typeId
                |> Option.map (fun _ ->
                    { TypeId = typeId
                      Name = ""
                      Exported = false
                      Kind = StructType
                      Representation = None
                      MoveOnlyRoot = false
                      MustDropRoot = false
                      NoSendRoot = false
                      NoSuspendRoot = false
                      Fields = []
                      Cases = []
                      Origin = TextRange.create 0 0 }))

        and owningClosureEnvironment (expression: BoundExpression) =
            match expression.Kind with
            | BoundClosedThunk(_, captures, _, _) ->
                not captures.IsEmpty
                && not (
                    OwnershipObligations.expressionIsNoopSafe
                        (header.GenericParameters |> List.map _.TypeId |> Set.ofList)
                        tryObligationDefinition
                        expression
                )
            | BoundTransfer(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAwait(_, value) -> owningClosureEnvironment value
            | BoundCatch(body, _, handler, _) -> owningClosureEnvironment body || owningClosureEnvironment handler
            | BoundMatch(_, _, arms, _) -> arms |> List.exists (_.Value >> owningClosureEnvironment)
            | _ -> false

        and bindStatements (loopDepth: int) (statements: StatementSyntax list) : BoundStatement list =
            let outerConstants = bodyState.LocalConstants.Keys |> Set.ofSeq

            try
                let bound = ResizeArray<BoundStatement>()
                let mutable pending = None

                let requireDischarge () =
                    pending
                    |> Option.iter (fun (local: LocalBinding, range) ->
                        if local.Available then
                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM321"
                                    services.Tree
                                    range
                                    "ownership-bearing closure environment requires immediate discharge or use"
                            ))

                    pending <- None

                for statement in statements do
                    let beforeErrors = bodyState.Errors.Count
                    let next = bindStatement loopDepth statement

                    match statement, next with
                    | ConstantStatement _, None when bodyState.Errors.Count = beforeErrors -> ()
                    | _ -> requireDischarge ()

                    match statement, next with
                    | TupleBindingStatement _, Some(BoundBlock(declarations, _)) -> declarations |> List.iter bound.Add
                    | _, Some declaration -> bound.Add declaration
                    | _, None -> ()

                    match next with
                    | Some(BoundLocalDeclaration(localId, _, value, range)) when owningClosureEnvironment value ->
                        pending <-
                            bodyState.Locals.Values
                            |> Seq.tryFind (_.Id >> (=) localId)
                            |> Option.map (fun local -> local, range)
                    | _ -> ()

                requireDischarge ()
                bound |> Seq.toList
            finally
                bodyState.LocalConstants.Keys
                |> Seq.filter (outerConstants.Contains >> not)
                |> Seq.toList
                |> List.iter (bodyState.LocalConstants.Remove >> ignore)

        and bindNestedStatements loopDepth statements =
            bodyState.OwnerScopeDepth <- bodyState.OwnerScopeDepth + 1
            let outerDeferredLocals = bodyState.DeferredLocals
            let outerUses = bodyState.ArmedUses |> Map.toSeq |> Seq.map fst |> Set.ofSeq

            try
                bindStatements loopDepth statements
            finally
                bodyState.DeferredLocals <- outerDeferredLocals
                bodyState.ArmedUses <- bodyState.ArmedUses |> Map.filter (fun local _ -> outerUses.Contains local)
                bodyState.OwnerScopeDepth <- bodyState.OwnerScopeDepth - 1

        and bindScopedStatements loopDepth statements =
            let before = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
            let bound = bindNestedStatements loopDepth statements

            bodyState.Locals.Keys
            |> Seq.filter (before.Contains >> not)
            |> Seq.toList
            |> List.iter (bodyState.Locals.Remove >> ignore)

            bound

        and bindPatternStatements loopDepth isLoop reachable before statements range =
            let previousOwners = bodyState.PatternOwners
            let previousLoops = bodyState.LoopOuterLocals

            let introduced =
                bodyState.Locals
                |> Seq.choose (fun (KeyValue(name, local)) -> if Set.contains name before then None else Some local.Id)
                |> Set.ofSeq

            if reachable then
                bodyState.PatternOwners <- Set.union bodyState.PatternOwners introduced

            if isLoop then
                let outer = before |> Seq.map (fun name -> bodyState.Locals[name].Id) |> Set.ofSeq
                bodyState.LoopOuterLocals <- outer :: bodyState.LoopOuterLocals

            let bound = bindNestedStatements loopDepth statements

            if reachable && not (sequenceDiverges bound) then
                validatePatternOwners introduced None range

            bodyState.PatternOwners <- previousOwners
            bodyState.LoopOuterLocals <- previousLoops
            bound

        and bindStatement (loopDepth: int) (statement: StatementSyntax) : BoundStatement option =
            let rec retainsOwnerLocal (expression: BoundExpression) =
                let many values = values |> List.exists retainsOwnerLocal

                match expression.Kind with
                | BoundLocal localId ->
                    bodyState.Locals.Values
                    |> Seq.exists (fun local -> local.Id = localId && isMustDrop Set.empty local.Type)
                | BoundTransfer(true, _, _)
                | BoundPass(_, Take, true, _, _) -> false
                | BoundTransfer(_, _, value)
                | BoundPass(_, _, _, _, value)
                | BoundOpaquePack(_, value)
                | BoundErasedPack(_, _, value)
                | BoundUnary(_, value)
                | BoundField(value, _)
                | BoundIs(value, _, _, _)
                | BoundFail(_, value, _, _)
                | BoundAttempt(value, _, _, _, _)
                | BoundTryResult(value, _, _, _, _, _, _, _)
                | BoundAwait(_, value) -> retainsOwnerLocal value
                | BoundCall _
                | BoundBoxCreate _
                | BoundSmallListSet _
                | BoundInterfaceCall _ -> false
                | BoundSumCase(_, _, values)
                | BoundFixedArray values -> many values
                | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                | BoundListReserve(left, right, _)
                | BoundBinary(left, _, right)
                | BoundCatch(left, _, right, _) -> many [ left; right ]
                | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                | BoundProduct(_, fields) -> fields |> List.map snd |> many
                | BoundFixedArrayRepeat(value, _) -> retainsOwnerLocal value
                | BoundMatch(subject, _, arms, _) ->
                    retainsOwnerLocal subject
                    || (arms
                        |> List.exists (fun arm ->
                            (arm.Condition |> Option.exists retainsOwnerLocal)
                            || retainsOwnerLocal arm.Value))
                | _ -> false

            let rec repeatableClosureGeneration (expression: BoundExpression) =
                match expression.Kind with
                | BoundClosedThunk(_, captures, _, _) -> loopDepth > 0 && not captures.IsEmpty
                | BoundTransfer(_, _, value)
                | BoundPass(_, _, _, _, value)
                | BoundOpaquePack(_, value)
                | BoundErasedPack(_, _, value)
                | BoundUnary(_, value)
                | BoundField(value, _)
                | BoundAttempt(value, _, _, _, _)
                | BoundTryResult(value, _, _, _, _, _, _, _)
                | BoundAwait(_, value) -> repeatableClosureGeneration value
                | BoundCatch(body, _, handler, _) ->
                    repeatableClosureGeneration body || repeatableClosureGeneration handler
                | BoundMatch(_, _, arms, _) -> arms |> List.exists (_.Value >> repeatableClosureGeneration)
                | _ -> false

            let takeCallable typeId =
                tryDefinition typeId
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> contract.Invocation = Take
                    | _ -> false)

            match statement with
            | UnsafeStatement(reason, body, range) ->
                match reason with
                | None -> None
                | Some reason ->
                    let text = reason.Text.Trim('"')

                    match Ffi.unsafeReason true text with
                    | Error message ->
                        bodyState.Errors.Add(diagnostic "SEM241" services.Tree reason.Range message)
                        None
                    | Ok _ ->
                        let previous = bodyState.ActiveUnsafeReason
                        bodyState.ActiveUnsafeReason <- Some text

                        try
                            Some(BoundBlock(bindScopedStatements loopDepth body, range))
                        finally
                            bodyState.ActiveUnsafeReason <- previous
            | UseStatement(name, initializer, range) ->
                let boundInitializer =
                    match initializer with
                    | PassingExpression(Take, operand, _) ->
                        bindExpression operand
                        |> Result.bind (fun value -> bindOrdinaryTransfer value.Type (Some value) initializer)
                    | _ -> bindExpression initializer

                match name, boundInitializer with
                | None, _ ->
                    bodyState.Errors.Add(diagnostic "SEM023" services.Tree range "resource binding name is missing")
                    None
                | _, Error problem ->
                    bodyState.Errors.Add problem
                    None
                | Some name, Ok value when
                    not (isMustDrop Set.empty value.Type)
                    && not (owningClosureEnvironment value)
                    && (tryDefinition value.Type
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | CallableType contract -> contract.Invocation = Take
                            | _ -> false)
                        |> not)
                    ->
                    bodyState.Errors.Add(diagnostic "SEM164" services.Tree range "use requires a MustDrop initializer")
                    None
                | Some _, Ok value when
                    (match value.Kind with
                     | BoundUnary(BoundListIntoIter, { Kind = BoundTransfer(true, _, _) })
                     | BoundUnary(BoundSmallListIntoIter, { Kind = BoundTransfer(true, _, _) })
                     | BoundUnary(BoundOwnedArrayFromList, { Kind = BoundPass(_, Take, true, _, _) })
                     | BoundUnary(BoundSharedRetain, _)
                     | BoundUnary(BoundSharedDowngrade, _)
                     | BoundUnary(BoundWeakUpgrade, _)
                     | BoundBinary({ Kind = BoundTransfer(true, _, _) }, BoundFixedArrayIntoIter, _) -> false
                     | _ -> retainsOwnerLocal value)
                    ->
                    bodyState.Errors.Add(
                        diagnostic "SEM171" services.Tree range "use initializer must create a fresh owner"
                    )

                    None
                | Some name, Ok value ->
                    let callable = owningClosureEnvironment value || takeCallable value.Type

                    match
                        if callable then
                            Ok None
                        else
                            services.ResolveCleanup value.Type
                    with
                    | Error problem ->
                        bodyState.Errors.Add problem
                        None
                    | Ok None when not callable ->
                        bodyState.Errors.Add(
                            diagnostic "SEM165" services.Tree range "use requires one exact @cleanup method"
                        )

                        None
                    | Ok cleanup ->
                        match addLocal name.Text value.Type true range with
                        | None -> None
                        | Some local ->
                            let cleanupId, next = SemanticContext.addCleanup bodyState.Context
                            bodyState.Context <- next
                            bodyState.ArmedUses <- Map.add local cleanupId bodyState.ArmedUses

                            let target =
                                cleanup
                                |> Option.map (_.FunctionId >> StaticCleanupTarget)
                                |> Option.defaultValue (CallableEnvironmentCleanupTarget value.Type)

                            Some(BoundUse(cleanupId, local, target, value, range))
            | TupleBindingStatement(kind, names, valueSyntax, range) ->
                match bindExpression valueSyntax with
                | Error problem ->
                    bodyState.Errors.Add problem
                    None
                | Ok value ->
                    match tryDefinition value.Type with
                    | Some { Kind = TupleType elements
                             Fields = fields } when
                        names.Length >= 2
                        && names.Length = elements.Length
                        && fields.Length = elements.Length
                        ->
                        let tupleLocal, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next

                        let tupleValue =
                            { Kind = BoundLocal tupleLocal
                              Type = value.Type
                              Origin = range }

                        let mutableElements =
                            kind = Mutable
                            || (match value.Kind with
                                | BoundBinary(_, BoundMutableSpanSplitAt, _) -> true
                                | _ -> false)

                        let declarations = ResizeArray<BoundStatement>()
                        declarations.Add(BoundLocalDeclaration(tupleLocal, false, value, range))

                        for name, field, element in List.zip3 names fields elements do
                            addLocal name.Text element mutableElements name.Range
                            |> Option.iter (fun local ->
                                declarations.Add(
                                    BoundLocalDeclaration(
                                        local,
                                        mutableElements,
                                        { Kind = BoundField(tupleValue, field.FieldId)
                                          Type = element
                                          Origin = name.Range },
                                        name.Range
                                    )
                                ))

                        if not (isCopy Set.empty value.Type) then
                            declarations.Add(
                                BoundExpressionStatement(
                                    { Kind = BoundTransfer(true, None, tupleValue)
                                      Type = value.Type
                                      Origin = range },
                                    range
                                )
                            )

                        Some(BoundBlock(declarations |> Seq.toList, range))
                    | Some { Kind = TupleType elements } ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM069"
                                services.Tree
                                range
                                $"tuple binding expects {elements.Length} names, found {names.Length}"
                        )

                        None
                    | _ ->
                        bodyState.Errors.Add(
                            diagnostic "SEM069" services.Tree range "tuple binding requires a tuple value"
                        )

                        None
            | ConstantStatement syntax ->
                match syntax.Name with
                | Some name when
                    bodyState.Locals.ContainsKey name.Text
                    || bodyState.LocalConstants.ContainsKey name.Text
                    ->
                    bodyState.Errors.Add(
                        diagnostic "SEM011" services.Tree name.Range $"duplicate local binding '{name.Text}'"
                    )
                | Some name ->
                    let declared =
                        match syntax.Type with
                        | Some annotation ->
                            services.ResolveType (bodyConstantScope bodyState) (Some annotation)
                            |> Result.map Some
                        | None -> Ok None

                    declared
                    |> Result.bind (fun declared ->
                        (match declared with
                         | Some typeId -> bindExpected typeId bindExpression syntax.Value
                         | None -> bindExpression syntax.Value)
                        |> Result.bind (fun value ->
                            if declared |> Option.exists ((<>) value.Type) then
                                Error(
                                    diagnostic
                                        "SEM327"
                                        services.Tree
                                        syntax.Range
                                        "constant initializer does not match its declared type"
                                )
                            elif not (Meta.isScalarConstantType builtins value.Type) then
                                Error(
                                    diagnostic
                                        "SEM322"
                                        services.Tree
                                        syntax.Range
                                        "local constants require an admitted integer or Boolean type"
                                )
                            else
                                Meta.evaluateConstant bodyState.ConstantBudget builtins services.Tree.FileId value))
                    |> function
                        | Ok value -> bodyState.LocalConstants.Add(name.Text, value)
                        | Error problem -> bodyState.Errors.Add problem
                | None ->
                    bodyState.Errors.Add(diagnostic "SEM326" services.Tree syntax.Range "constant name is missing")

                None
            | BindingStatement(kind, name, annotation, value, range) ->
                let declared =
                    annotation
                    |> Option.map (fun syntax -> services.ResolveType (bodyConstantScope bodyState) (Some syntax))

                let boundValue =
                    match declared with
                    | Some(Ok type') -> bindExpected type' bindExpression value
                    | _ -> bindExpression value

                match name, boundValue with
                | Some name, Ok value ->
                    match declared with
                    | _ when isNonCopyViewField value ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM206"
                                services.Tree
                                range
                                "non-Copy field observation through a View cannot transfer ownership"
                        )

                        None
                    | _ when value.Type = builtins.Allocator ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM148"
                                services.Tree
                                range
                                "Allocator can only be transported through using parameters"
                        )

                        None
                    | _ when isMustDrop Set.empty value.Type ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM166"
                                services.Tree
                                range
                                "MustDrop values must be bound with use or transferred"
                        )

                        None
                    | _ when
                        isBox value.Type
                        && (match value.Kind with
                            | BoundLocal _ -> true
                            | _ -> false)
                        ->
                        bodyState.Errors.Add(
                            diagnostic "SEM149" services.Tree range "Box assignment requires ownership transfer"
                        )

                        None
                    | _ when
                        isBox value.Type
                        && bodyState.OwnerScopeDepth > 0
                        && not (name.Text.StartsWith("<for:", StringComparison.Ordinal))
                        ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM151"
                                services.Tree
                                range
                                "Box owners are not admitted in nested control scopes before edge cleanup"
                        )

                        None
                    | Some(Error problem) ->
                        bodyState.Errors.Add problem
                        None
                    | Some(Ok type') when type' <> value.Type ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM022"
                                services.Tree
                                range
                                $"binding '{name.Text}' initializer has the wrong type"
                        )

                        None
                    | _ ->
                        addLocal name.Text value.Type (kind = Mutable) range
                        |> Option.map (fun id ->
                            bodyState.Locals[name.Text].CallableEnvironmentObligation <- owningClosureEnvironment value

                            if kind <> Mutable then
                                bodyState.Locals[name.Text].NoopEvidence <- Some value

                            BoundLocalDeclaration(id, (kind = Mutable), value, range))
                | None, _ ->
                    bodyState.Errors.Add(diagnostic "SEM023" services.Tree range "binding name is missing")
                    None
                | _, Error problem ->
                    bodyState.Errors.Add problem
                    None
            | AssignmentStatement(name, value, range) ->
                let local = bodyState.Locals.TryGetValue name.Text

                let boundValue =
                    match local with
                    | true, local -> bindExpected local.Type bindExpression value
                    | _ -> bindExpression value

                match local, boundValue with
                | (true, local), Ok value when not local.Mutable ->
                    bodyState.Errors.Add(
                        diagnostic "SEM024" services.Tree name.Range $"cannot assign immutable binding '{name.Text}'"
                    )

                    None
                | (true, local), Ok _ when bodyState.ArmedUses.ContainsKey local.Id ->
                    bodyState.Errors.Add(diagnostic "SEM171" services.Tree range "use owner cannot be replaced")
                    None
                | (true, local), Ok value when local.Type <> value.Type ->
                    bodyState.Errors.Add(
                        diagnostic "SEM025" services.Tree range $"assignment to '{name.Text}' has the wrong type"
                    )

                    None
                | (true, _), Ok value when isNonCopyViewField value ->
                    bodyState.Errors.Add(
                        diagnostic
                            "SEM206"
                            services.Tree
                            range
                            "non-Copy field observation through a View cannot transfer ownership"
                    )

                    None
                | (true, local), Ok _ when isBox local.Type ->
                    bodyState.Errors.Add(
                        diagnostic
                            "SEM149"
                            services.Tree
                            range
                            "Box assignment is not admitted before owner replacement"
                    )

                    None
                | (true, _), Ok value when owningClosureEnvironment value ->
                    bodyState.Errors.Add(
                        diagnostic
                            "SEM321"
                            services.Tree
                            range
                            "ownership-bearing closure environment requires an explicit use binding"
                    )

                    None
                | (true, local), Ok value when takeCallable local.Type && repeatableClosureGeneration value ->
                    bodyState.Errors.Add(
                        diagnostic
                            "SEM320"
                            services.Tree
                            range
                            "repeatable one-shot closure requires an explicit use binding"
                    )

                    None
                | (true, _), Ok value when not (Set.isEmpty (armedLocals value)) ->
                    bodyState.Errors.Add(diagnostic "SEM171" services.Tree range "use owner cannot escape into storage")
                    None
                | (true, local), Ok value ->
                    local.Available <- true
                    local.NoopEvidence <- None
                    Some(BoundAssignment(local.Id, value, range))
                | (false, _), _ ->
                    bodyState.Errors.Add(diagnostic "SEM015" services.Tree name.Range $"unknown value '{name.Text}'")
                    None
                | _, Error problem ->
                    bodyState.Errors.Add problem
                    None
            | FieldAssignmentStatement(target, value, range) ->
                let boundTarget = bindExpression target

                let rootLocal (expression: BoundExpression) =
                    let rec find (expression: BoundExpression) =
                        match expression.Kind with
                        | BoundLocal local -> Some local
                        | BoundField(receiver, _) -> find receiver
                        | _ -> None

                    find expression

                let rec writesThroughMutView (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundField(receiver, _) ->
                        match tryDefinition receiver.Type |> Option.map _.Kind with
                        | Some(MutViewType _) -> true
                        | Some(ViewType _) -> false
                        | _ -> writesThroughMutView receiver
                    | _ -> false

                let rec crossesSharedView (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundField(receiver, _) ->
                        match tryDefinition receiver.Type |> Option.map _.Kind with
                        | Some(ViewType _) -> true
                        | _ -> crossesSharedView receiver
                    | _ -> false

                let boundValue =
                    match boundTarget with
                    | Ok target -> bindExpected target.Type bindExpression value
                    | Error _ -> bindExpression value

                match boundTarget, boundValue with
                | Error problem, _
                | _, Error problem ->
                    bodyState.Errors.Add problem
                    None
                | Ok target, Ok value ->
                    match target.Kind, rootLocal target with
                    | BoundField _, Some localId ->
                        match bodyState.Locals.Values |> Seq.tryFind (fun local -> local.Id = localId) with
                        | Some _ when crossesSharedView target ->
                            bodyState.Errors.Add(
                                diagnostic "SEM202" services.Tree range "field assignment cannot cross a shared View"
                            )

                            None
                        | Some local when not local.Mutable && not (writesThroughMutView target) ->
                            bodyState.Errors.Add(
                                diagnostic "SEM202" services.Tree range "field assignment requires a mutable root"
                            )

                            None
                        | Some local when not local.Available ->
                            bodyState.Errors.Add(
                                diagnostic "SEM117" services.Tree range "field assignment root was retired"
                            )

                            None
                        | Some _ when
                            not (isCopy Set.empty target.Type)
                            && not (
                                tryDefinition target.Type
                                |> Option.exists (fun definition ->
                                    definition.Kind = UnionType
                                    && not definition.MoveOnlyRoot
                                    && not definition.MustDropRoot
                                    && (definition.Cases |> List.exists (fun case -> case.Fields.IsEmpty)))
                            )
                            ->
                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM203"
                                    services.Tree
                                    range
                                    "field owner replacement is not admitted for non-Copy values"
                            )

                            None
                        | Some _ when not (Set.isEmpty (armedLocals value)) ->
                            bodyState.Errors.Add(
                                diagnostic "SEM171" services.Tree range "use owner cannot escape into storage"
                            )

                            None
                        | Some _ -> Some(BoundFieldAssignment(target, value, range))
                        | None ->
                            bodyState.Errors.Add(
                                diagnostic "SEM202" services.Tree range "field assignment requires a local root"
                            )

                            None
                    | _ ->
                        bodyState.Errors.Add(
                            diagnostic "SEM202" services.Tree range "assignment target is not a field place"
                        )

                        None
            | ExpressionStatement(value, range) ->
                match bindExpression value with
                | Ok value ->
                    match value.Kind with
                    | BoundFail _
                    | BoundPanic ->
                        validateMustDropExit false range
                        Some(BoundExpressionStatement(value, range))
                    | BoundTrap -> Some(BoundExpressionStatement(value, range))
                    | _ when isMustDrop Set.empty value.Type ->
                        bodyState.Errors.Add(
                            diagnostic "SEM167" services.Tree range "MustDrop result cannot be discarded"
                        )

                        None
                    | _ when isBox value.Type ->
                        bodyState.Errors.Add(
                            diagnostic "SEM149" services.Tree range "Box result requires an owning binding"
                        )

                        None
                    | _ -> Some(BoundExpressionStatement(value, range))
                | Error problem ->
                    bodyState.Errors.Add problem
                    None
            | ReturnStatement(Some value, range) ->
                let bound =
                    match bodyState.InferredReturnTypes with
                    | None -> bindTransfer bodyState.BodyResultType value
                    | Some _ ->
                        let operand =
                            match value with
                            | PassingExpression(Take, operand, _) -> operand
                            | _ -> value

                        bindWithoutExpected bindExpression operand
                        |> Result.bind (fun bound -> bindOrdinaryTransfer bound.Type (Some bound) value)

                match bound with
                | Ok value when bodyState.InferredReturnTypes.IsSome && expressionDiverges value ->
                    let value =
                        match value.Kind with
                        | BoundTransfer(false, None, operand) -> operand
                        | _ -> value

                    Some(BoundExpressionStatement(value, range))
                | Ok value when bodyState.InferredReturnTypes.IsSome || value.Type = bodyState.BodyResultType ->
                    bodyState.InferredReturnTypes
                    |> Option.iter (fun witnesses -> witnesses.Add value.Type)

                    if not (expressionDiverges value) then
                        validateMustDropExit false range

                    let returnLocal, next = SemanticContext.addLocal bodyState.Context
                    bodyState.Context <- next
                    Some(BoundReturn(returnLocal, value, range))
                | Ok _ ->
                    bodyState.Errors.Add(diagnostic "SEM026" services.Tree range "return value has the wrong type")
                    None
                | Error problem ->
                    bodyState.Errors.Add problem
                    None
            | ReturnStatement(None, range) ->
                if bodyState.InferredReturnTypes.IsSome || bodyState.BodyResultType = builtins.Unit then
                    bodyState.InferredReturnTypes
                    |> Option.iter (fun witnesses -> witnesses.Add builtins.Unit)

                    validateMustDropExit false range
                    let returnLocal, next = SemanticContext.addLocal bodyState.Context
                    bodyState.Context <- next

                    Some(
                        BoundReturn(
                            returnLocal,
                            { Kind = BoundUnitConstant
                              Type = builtins.Unit
                              Origin = range },
                            range
                        )
                    )
                else
                    bodyState.Errors.Add(diagnostic "SEM027" services.Tree range "return value is required")
                    None
            | IfStatement(condition, whenTrue, whenFalse, range) ->
                let before = bodyState.Locals.Keys |> Seq.toList |> Set.ofList

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let initial = availability before
                    let initialUses = bodyState.ArmedUses

                    let boundTrue =
                        bindPatternStatements loopDepth false (conditionCanReturn true condition) before whenTrue range

                    let afterTrue = availability before
                    let afterTrueUses = bodyState.ArmedUses
                    restoreLocals before
                    restoreAvailability initial
                    bodyState.ArmedUses <- initialUses
                    let boundFalse = bindNestedStatements loopDepth whenFalse
                    let afterFalse = availability before
                    let afterFalseUses = bodyState.ArmedUses
                    restoreLocals before

                    let trueDiverges = sequenceDiverges boundTrue
                    let falseDiverges = sequenceDiverges boundFalse

                    if not trueDiverges && not falseDiverges then
                        before
                        |> Seq.filter (fun name ->
                            requiresConsistentOwnership bodyState.Locals[name]
                            && afterTrue[name] <> afterFalse[name])
                        |> Seq.iter (fun _ ->
                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM169"
                                    services.Tree
                                    range
                                    "MustDrop ownership differs across control-flow join"
                            ))

                    bodyState.ArmedUses <-
                        match trueDiverges, falseDiverges with
                        | true, false -> afterFalseUses
                        | false, true -> afterTrueUses
                        | false, false when afterTrueUses = afterFalseUses -> afterTrueUses
                        | false, false ->
                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM169"
                                    services.Tree
                                    range
                                    "resource ownership differs across control-flow join"
                            )

                            Map.empty
                        | true, true -> initialUses

                    initial
                    |> Map.iter (fun name available ->
                        bodyState.Locals[name].Available <-
                            match trueDiverges, falseDiverges with
                            | true, false -> afterFalse[name]
                            | false, true -> afterTrue[name]
                            | false, false -> afterTrue[name] && afterFalse[name]
                            | true, true -> available)

                    Some(BoundIf(condition, boundTrue, boundFalse, range))
                | Ok condition ->
                    restoreLocals before
                    bodyState.Errors.Add(diagnostic "SEM021" services.Tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    bodyState.Errors.Add problem
                    None
            | AwaitForStatement(pattern, source, body, range) ->
                let markNext (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundIs(next, pattern, patternLocalIds, bindings) ->
                        let target =
                            match next.Kind with
                            | BoundCall(target, _, _, _)
                            | BoundInterfaceCall(_, _, target, _, _, _, _) -> Some target
                            | _ -> None

                        match target with
                        | Some target ->
                            { expression with
                                Kind =
                                    BoundIs(
                                        { Kind = BoundAwait(AwaitForProtocol target, next)
                                          Type = next.Type
                                          Origin = next.Origin },
                                        pattern,
                                        patternLocalIds,
                                        bindings
                                    ) }
                        | _ -> expression
                    | _ -> expression

                let rec markLoop (statement: BoundStatement) =
                    match statement with
                    | BoundWhile(condition, body, origin) -> BoundWhile(markNext condition, body, origin)
                    | BoundBlock(statements, origin) -> BoundBlock(List.map markLoop statements, origin)
                    | statement -> statement

                bindStatement loopDepth (ForStatement(pattern, source, body, range))
                |> Option.map (markLoop >> fun statement -> BoundAwaitFor([ statement ], range))
            | ForStatement(pattern, source, body, range) ->
                let token kind text =
                    { Kind = kind
                      Text = text
                      Range = range }

                let iteratorName = token Identifier $"<for:{range.Start}>"
                let sourceName = token Identifier $"<for-source:{range.Start}>"

                let alreadyIterator =
                    match source with
                    | CallExpression(MemberExpression(_, Some methodName, _), [], _) ->
                        methodName.Text = "Iter"
                        || methodName.Text = "Mut"
                        || methodName.Text = "IntoIter"
                    | PassingExpression(Take, CallExpression(MemberExpression(_, Some methodName, _), [], _), _) ->
                        methodName.Text = "IntoIter"
                    | NameExpression name when
                        bodyState.Locals.ContainsKey name.Text
                        && services.TryFixedArray bodyState.Locals[name.Text].Type |> Option.isSome
                        ->
                        false
                    | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                        match tryDefinition bodyState.Locals[name.Text].Type with
                        | Some { Kind = SpanType _ }
                        | Some { Kind = MutableSpanType _ }
                        | Some { Kind = ListType _ }
                        | Some { Kind = OwnedArrayType _ }
                        | Some { Kind = SmallListType _ } -> false
                        | _ -> true
                    | _ -> false

                let consumingIterable =
                    match source with
                    | PassingExpression(Take, _, _) -> not alreadyIterator
                    | _ -> false

                let consumingIterator =
                    match source with
                    | CallExpression(MemberExpression(_, Some methodName, _), [], _)
                    | PassingExpression(Take, CallExpression(MemberExpression(_, Some methodName, _), [], _), _) ->
                        methodName.Text = "IntoIter"
                    | _ -> false

                let iterableSource =
                    match source with
                    | PassingExpression(Take, value, _) -> value
                    | _ -> source

                let consumingMustDrop =
                    match iterableSource with
                    | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                        match tryDefinition bodyState.Locals[name.Text].Type with
                        | Some { Kind = ListType payload }
                        | Some { Kind = OwnedArrayType payload }
                        | Some { Kind = SmallListType(payload, _, _) } -> isMustDrop Set.empty payload
                        | _ ->
                            services.TryFixedArray bodyState.Locals[name.Text].Type
                            |> Option.exists (fun array -> isMustDrop Set.empty array.ElementTypeId)
                    | _ -> false

                let rec isLocalPlace =
                    function
                    | NameExpression name -> bodyState.Locals.ContainsKey name.Text
                    | MemberExpression(receiver, Some _, _) -> isLocalPlace receiver
                    | _ -> false

                let directIterablePlace = isLocalPlace source && not alreadyIterator
                let directIteratorPlace = isLocalPlace source && alreadyIterator

                let iterator =
                    CallExpression(
                        MemberExpression(
                            (if directIterablePlace || consumingIterable then
                                 iterableSource
                             else
                                 NameExpression sourceName),
                            Some(token Identifier (if consumingIterable then "IntoIter" else "Iter")),
                            range
                        ),
                        [],
                        range
                    )

                let next =
                    CallExpression(
                        MemberExpression(
                            (if directIteratorPlace then
                                 source
                             else
                                 NameExpression iteratorName),
                            Some(token Identifier "Next"),
                            range
                        ),
                        [],
                        range
                    )

                let condition =
                    IsExpression(next, CasePattern(None, Some(token Identifier "Some"), [ pattern ], range), range)

                let desugared =
                    if directIteratorPlace then
                        [ WhileStatement(condition, body, range) ]
                    elif consumingIterable then
                        [ (if consumingMustDrop then
                               UseStatement(Some iteratorName, iterator, range)
                           else
                               BindingStatement(Mutable, Some iteratorName, None, iterator, range))
                          WhileStatement(condition, body, range) ]
                    elif alreadyIterator then
                        [ (if consumingIterator then
                               UseStatement(Some iteratorName, source, range)
                           else
                               BindingStatement(Mutable, Some iteratorName, None, source, range))
                          WhileStatement(condition, body, range) ]
                    elif directIterablePlace then
                        [ BindingStatement(Mutable, Some iteratorName, None, iterator, range)
                          WhileStatement(condition, body, range) ]
                    else
                        [ BindingStatement(Immutable, Some sourceName, None, source, range)
                          BindingStatement(Mutable, Some iteratorName, None, iterator, range)
                          WhileStatement(condition, body, range) ]

                Some(BoundBlock(bindScopedStatements loopDepth desugared, range))
            | WhileStatement(condition, body, range) ->
                let before = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
                let beforeCondition = availability before
                let beforeRetirements = retirements before
                let beforeUses = bodyState.ArmedUses

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let afterCondition = availability before
                    let afterConditionRetirements = retirements before

                    if bodyState.ArmedUses <> beforeUses then
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM169"
                                services.Tree
                                condition.Origin
                                "loop condition cannot consume a resource"
                        )

                    if
                        beforeRetirements
                        |> Map.exists (fun name count -> afterConditionRetirements[name] > count)
                    then
                        bodyState.Errors.Add(
                            diagnostic "SEM123" services.Tree condition.Origin "loop condition cannot retire a binding"
                        )

                    let boundBody =
                        bindPatternStatements (loopDepth + 1) true (conditionCanReturn true condition) before body range

                    let afterBody = availability before
                    let afterBodyRetirements = retirements before

                    if
                        afterConditionRetirements
                        |> Map.exists (fun name count -> afterBodyRetirements[name] > count)
                    then
                        bodyState.Errors.Add(
                            diagnostic "SEM123" services.Tree range "loop body cannot retire an outer binding"
                        )

                    if bodyState.ArmedUses <> beforeUses then
                        bodyState.Errors.Add(
                            diagnostic "SEM169" services.Tree range "loop body cannot consume an outer resource"
                        )

                    restoreLocals before
                    bodyState.ArmedUses <- beforeUses

                    beforeCondition
                    |> Map.iter (fun name available -> bodyState.Locals[name].Available <- available && afterBody[name])

                    Some(BoundWhile(condition, boundBody, range))
                | Ok condition ->
                    restoreLocals before
                    bodyState.Errors.Add(diagnostic "SEM021" services.Tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    bodyState.Errors.Add problem
                    None
            | LoopStatement(body, range) ->
                let before = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
                let initial = availability before
                let beforeRetirements = retirements before
                let beforeUses = bodyState.ArmedUses
                let bound = bindPatternStatements (loopDepth + 1) true true before body range
                let afterBody = availability before
                let afterRetirements = retirements before

                if
                    beforeRetirements
                    |> Map.exists (fun name count -> afterRetirements[name] > count)
                then
                    bodyState.Errors.Add(
                        diagnostic "SEM123" services.Tree range "loop body cannot retire an outer binding"
                    )

                if bodyState.ArmedUses <> beforeUses then
                    bodyState.Errors.Add(
                        diagnostic "SEM169" services.Tree range "loop body cannot consume an outer resource"
                    )

                restoreLocals before
                bodyState.ArmedUses <- beforeUses

                initial
                |> Map.iter (fun name available -> bodyState.Locals[name].Available <- available && afterBody[name])

                Some(BoundLoop(bound, range))
            | BreakStatement range when loopDepth > 0 ->
                let outer =
                    bodyState.LoopOuterLocals |> List.tryHead |> Option.defaultValue Set.empty

                validatePatternOwners (Set.difference bodyState.PatternOwners outer) None range
                Some(BoundBreak range)
            | ContinueStatement range when loopDepth > 0 ->
                let outer =
                    bodyState.LoopOuterLocals |> List.tryHead |> Option.defaultValue Set.empty

                validatePatternOwners (Set.difference bodyState.PatternOwners outer) None range
                Some(BoundContinue range)
            | BreakStatement range ->
                bodyState.Errors.Add(diagnostic "SEM028" services.Tree range "break is only valid inside a loop")
                None
            | ContinueStatement range ->
                bodyState.Errors.Add(diagnostic "SEM029" services.Tree range "continue is only valid inside a loop")
                None
            | DeferStatement(actions, range) ->
                let rec transfersControl statement =
                    match statement with
                    | ReturnStatement _
                    | BreakStatement _
                    | ContinueStatement _ -> true
                    | IfStatement(_, yes, no, _) -> List.exists transfersControl yes || List.exists transfersControl no
                    | ForStatement(_, _, body, _) -> List.exists transfersControl body
                    | WhileStatement(_, body, _)
                    | LoopStatement(body, _)
                    | DeferStatement(body, _)
                    | BlockStatement(body, _) -> List.exists transfersControl body
                    | _ -> false

                let outerNames = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
                let beforeActions = availability outerNames
                let beforeUses = bodyState.ArmedUses
                let boundActions = bindNestedStatements loopDepth actions

                let captureModes = Dictionary<LocalId, PassingMode * bool * CleanupId option>()

                let capture (local: LocalId) (mode: PassingMode) (cleanup: CleanupId option) =
                    if outerNames |> Seq.exists (fun name -> bodyState.Locals[name].Id = local) then
                        match captureModes.TryGetValue local with
                        | true, (previous, conflict, previousCleanup) ->
                            let conflict =
                                conflict
                                || (previous = Change && mode = Take)
                                || (previous = Take && mode = Change)
                                || (cleanup.IsSome && previousCleanup.IsSome && cleanup <> previousCleanup)

                            let mode =
                                if previous = Take || mode = Take then Take
                                elif previous = Change || mode = Change then Change
                                else Look

                            captureModes[local] <- mode, conflict, (cleanup |> Option.orElse previousCleanup)
                        | _ -> captureModes.Add(local, (mode, false, cleanup))

                let rec captureExpression (expression: BoundExpression) =
                    let many values = values |> List.iter captureExpression

                    let rec rootLocal (value: BoundExpression) =
                        match value.Kind with
                        | BoundLocal local -> Some local
                        | BoundField(receiver, _) -> rootLocal receiver
                        | _ -> None

                    match expression.Kind with
                    | BoundLocal local -> capture local Look None
                    | BoundTransfer(retires, cleanup, { Kind = BoundLocal local }) ->
                        capture local (if retires then Take else Look) cleanup
                    | BoundTransfer(_, _, value)
                    | BoundOpaquePack(_, value)
                    | BoundErasedPack(_, _, value) -> captureExpression value
                    | BoundPass(_, mode, retires, cleanup, { Kind = BoundLocal local }) ->
                        capture
                            local
                            (if retires then Take
                             elif mode = Change then Change
                             else Look)
                            cleanup
                    | BoundPass(_, Change, false, cleanup, value) ->
                        match rootLocal value with
                        | Some local -> capture local Change cleanup
                        | None -> captureExpression value
                    | BoundPass(_, _, _, _, value) -> captureExpression value
                    | BoundCall(_, _, _, values)
                    | BoundBoxCreate(_, _, values)
                    | BoundInterfaceCall(_, _, _, _, _, values, _)
                    | BoundSumCase(_, _, values) -> many values
                    | BoundUnary(_, value)
                    | BoundField(value, _)
                    | BoundIs(value, _, _, _) -> captureExpression value
                    | BoundBinary(left, _, right) ->
                        captureExpression left
                        captureExpression right
                    | BoundProduct(_, fields) -> fields |> List.iter (snd >> captureExpression)
                    | BoundFixedArray values -> many values
                    | BoundFixedArrayRepeat(value, _) -> captureExpression value
                    | BoundMatch(subject, _, arms, _) ->
                        captureExpression subject

                        arms
                        |> List.iter (fun arm ->
                            arm.Condition |> Option.iter captureExpression
                            captureExpression arm.Value)
                    | BoundFail(_, value, _, _)
                    | BoundTryResult(value, _, _, _, _, _, _, _)
                    | BoundAttempt(value, _, _, _, _) -> captureExpression value
                    | BoundCatch(value, _, handler, _) ->
                        captureExpression value
                        captureExpression handler
                    | _ -> ()

                let rec captureStatement statement =
                    match statement with
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundExpressionStatement(value, _)
                    | BoundReturn(_, value, _) -> captureExpression value
                    | BoundAssignment(local, value, _) ->
                        capture local Change None
                        captureExpression value
                    | BoundFieldAssignment(target, value, _) ->
                        target |> expressionLocals |> List.iter (fun local -> capture local Change None)
                        captureExpression value
                    | BoundIf(condition, yes, no, _) ->
                        captureExpression condition
                        List.iter captureStatement yes
                        List.iter captureStatement no
                    | BoundWhile(condition, body, _) ->
                        captureExpression condition
                        List.iter captureStatement body
                    | BoundLoop(body, _)
                    | BoundAwaitFor(body, _)
                    | BoundBlock(body, _) -> List.iter captureStatement body
                    | BoundDefer(_, _, captures, _) ->
                        captures
                        |> List.iter (fun (local, mode, _, cleanup) -> capture local mode cleanup)
                    | BoundUse(_, _, _, value, _) -> captureExpression value
                    | _ -> ()

                boundActions |> List.iter captureStatement
                restoreLocals outerNames

                let conflicting =
                    captureModes
                    |> Seq.tryFind (fun pair ->
                        let _, conflict, _ = pair.Value
                        conflict)

                if
                    actions.IsEmpty
                    || boundActions.Length <> actions.Length
                    || List.exists transfersControl actions
                then
                    bodyState.Errors.Add(
                        diagnostic
                            "SEM154"
                            services.Tree
                            range
                            "defer requires a non-empty synchronous action without return, break, or continue"
                    )

                    restoreAvailability beforeActions
                    bodyState.ArmedUses <- beforeUses
                    None
                elif conflicting.IsSome then
                    bodyState.Errors.Add(
                        diagnostic
                            "SEM154"
                            services.Tree
                            range
                            "one defer capture cannot require both Change and Take authority"
                    )

                    restoreAvailability beforeActions
                    bodyState.ArmedUses <- beforeUses
                    None
                else
                    let cleanupId, next = SemanticContext.addCleanup bodyState.Context
                    bodyState.Context <- next
                    let functionId, bodyId = services.AllocateFunctionBody()

                    let captures =
                        captureModes
                        |> Seq.map (fun pair ->
                            let local = pair.Key
                            let mode, _, cleanup = pair.Value

                            let binding =
                                bodyState.Locals.Values |> Seq.find (fun binding -> binding.Id = local)

                            local, mode, binding.Type, cleanup)
                        |> Seq.sortBy (fun (local, _, _, _) -> LocalId.value local)
                        |> Seq.toList

                    restoreAvailability beforeActions
                    bodyState.ArmedUses <- beforeUses

                    bodyState.DeferredLocals <-
                        captures
                        |> List.map (fun (local, _, _, _) -> local)
                        |> Set.ofList
                        |> Set.union bodyState.DeferredLocals

                    let captureParameters = ResizeArray<LocalId * LocalId>()

                    let parameters =
                        captures
                        |> List.map (fun (outerLocal, mode, typeId, _) ->
                            let parameterLocal, next = SemanticContext.addLocal bodyState.Context
                            bodyState.Context <- next
                            captureParameters.Add(outerLocal, parameterLocal)

                            { LocalId = parameterLocal
                              Name = "$capture"
                              Role = Ordinary
                              Mode = mode
                              Type = typeId
                              Origin = range })

                    let captureParameters = captureParameters |> Seq.toList |> Map.ofList

                    let outerCleanupIds =
                        captures |> List.choose (fun (_, _, _, cleanup) -> cleanup) |> Set.ofList

                    let transferredCleanup cleanup =
                        cleanup
                        |> Option.filter (fun cleanupId -> not (outerCleanupIds.Contains cleanupId))

                    let local localId =
                        Map.tryFind localId captureParameters |> Option.defaultValue localId

                    let rec rewriteExpression (expression: BoundExpression) =
                        let rewriteMany values = values |> List.map rewriteExpression

                        let kind =
                            match expression.Kind with
                            | BoundLocal localId -> BoundLocal(local localId)
                            | BoundTransfer(retires, cleanup, value) ->
                                BoundTransfer(retires, transferredCleanup cleanup, rewriteExpression value)
                            | BoundOpaquePack(implementer, value) ->
                                BoundOpaquePack(implementer, rewriteExpression value)
                            | BoundErasedPack(implementer, interfaceId, value) ->
                                BoundErasedPack(implementer, interfaceId, rewriteExpression value)
                            | BoundPass(index, mode, retires, cleanup, value) ->
                                BoundPass(index, mode, retires, transferredCleanup cleanup, rewriteExpression value)
                            | BoundCall(target, failureType, failure, values) ->
                                BoundCall(target, failureType, failure, rewriteMany values)
                            | BoundBoxCreate(payloadType, failure, values) ->
                                BoundBoxCreate(payloadType, failure, rewriteMany values)
                            | BoundInterfaceCall(subject,
                                                 interfaceId,
                                                 target,
                                                 failureType,
                                                 failure,
                                                 values,
                                                 interfaceArguments) ->
                                BoundInterfaceCall(
                                    subject,
                                    interfaceId,
                                    target,
                                    failureType,
                                    failure,
                                    rewriteMany values,
                                    interfaceArguments
                                )
                            | BoundUnary(operation, value) -> BoundUnary(operation, rewriteExpression value)
                            | BoundBinary(left, operation, right) ->
                                BoundBinary(rewriteExpression left, operation, rewriteExpression right)
                            | BoundProduct(typeId, fields) ->
                                BoundProduct(
                                    typeId,
                                    fields |> List.map (fun (field, value) -> field, rewriteExpression value)
                                )
                            | BoundFixedArray values -> BoundFixedArray(rewriteMany values)
                            | BoundFixedArrayRepeat(value, length) ->
                                BoundFixedArrayRepeat(rewriteExpression value, length)
                            | BoundField(value, field) -> BoundField(rewriteExpression value, field)
                            | BoundSumCase(typeId, caseId, values) -> BoundSumCase(typeId, caseId, rewriteMany values)
                            | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                                BoundMatch(
                                    rewriteExpression subject,
                                    subjectLocal,
                                    arms
                                    |> List.map (fun arm ->
                                        { arm with
                                            Condition = arm.Condition |> Option.map rewriteExpression
                                            Value = rewriteExpression arm.Value }),
                                    resultLocal
                                )
                            | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                                BoundIs(rewriteExpression subject, subjectLocal, pattern, resultLocal)
                            | BoundFail(errorLocal, value, failureType, failure) ->
                                BoundFail(errorLocal, rewriteExpression value, failureType, failure)
                            | BoundCatch(value, errorLocal, handler, resultLocal) ->
                                BoundCatch(rewriteExpression value, errorLocal, rewriteExpression handler, resultLocal)
                            | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                                BoundAttempt(rewriteExpression value, okCase, errorCase, resultLocal, errorLocal)
                            | BoundTryResult(value,
                                             okCase,
                                             okField,
                                             errorCase,
                                             errorField,
                                             resultLocal,
                                             failureType,
                                             failure) ->
                                BoundTryResult(
                                    rewriteExpression value,
                                    okCase,
                                    okField,
                                    errorCase,
                                    errorField,
                                    resultLocal,
                                    failureType,
                                    failure
                                )
                            | other -> other

                        { expression with Kind = kind }

                    let rec rewriteStatement statement =
                        match statement with
                        | BoundLocalDeclaration(localId, mutable', value, origin) ->
                            BoundLocalDeclaration(localId, mutable', rewriteExpression value, origin)
                        | BoundAssignment(localId, value, origin) ->
                            BoundAssignment(local localId, rewriteExpression value, origin)
                        | BoundFieldAssignment(target, value, origin) ->
                            BoundFieldAssignment(rewriteExpression target, rewriteExpression value, origin)
                        | BoundExpressionStatement(value, origin) ->
                            BoundExpressionStatement(rewriteExpression value, origin)
                        | BoundReturn(localId, value, origin) -> BoundReturn(localId, rewriteExpression value, origin)
                        | BoundIf(condition, yes, no, origin) ->
                            BoundIf(
                                rewriteExpression condition,
                                List.map rewriteStatement yes,
                                List.map rewriteStatement no,
                                origin
                            )
                        | BoundWhile(condition, body, origin) ->
                            BoundWhile(rewriteExpression condition, List.map rewriteStatement body, origin)
                        | BoundLoop(body, origin) -> BoundLoop(List.map rewriteStatement body, origin)
                        | BoundDefer(cleanupId, target, nestedCaptures, origin) ->
                            BoundDefer(
                                cleanupId,
                                target,
                                nestedCaptures
                                |> List.map (fun (localId, mode, typeId, cleanup) ->
                                    local localId, mode, typeId, transferredCleanup cleanup),
                                origin
                            )
                        | BoundUse(cleanupId, localId, target, value, origin) ->
                            BoundUse(cleanupId, localId, target, rewriteExpression value, origin)
                        | BoundBlock(body, origin) -> BoundBlock(List.map rewriteStatement body, origin)
                        | other -> other

                    let returnLocal, next = SemanticContext.addLocal bodyState.Context
                    bodyState.Context <- next

                    let statements =
                        (boundActions |> List.map rewriteStatement)
                        @ [ BoundReturn(
                                returnLocal,
                                { Kind = BoundUnitConstant
                                  Type = builtins.Unit
                                  Origin = range },
                                range
                            ) ]

                    let thunk =
                        { FunctionId = functionId
                          BodyId = bodyId
                          Name = $"defer_at_{range.Start}"
                          Exported = false
                          CExported = false
                          UnsafeCallerObligation = false
                          ConcurrencyPrimitive = None
                          RuntimeLinkRole = None
                          CompilerPrimitive = None
                          OwnerTypeId = None
                          ConformanceId = None
                          HasReceiver = false
                          IsCleanup = false
                          Pure = false
                          NoAlloc = true
                          NonBlocking = false
                          Effects = Set.empty
                          Blocking = BlockingUnknown
                          ActualExecution = Direct
                          PublishedExecution = Direct
                          EntersRuntimeHost = false
                          Relations = RelationDescriptor.independent
                          AccessSummary = AccessSummary.independent
                          Parameters = parameters
                          TakeFailureDispositions = []
                          ResultType = builtins.Unit
                          FailureType = None
                          Body =
                            { ResultType = builtins.Unit
                              FailureType = None
                              Parameters = parameters
                              Statements = statements }
                          Origin = range }

                    let thunkHeader =
                        { header with
                            FunctionId = functionId
                            BodyId = bodyId
                            Name = $"defer_at_{range.Start}"
                            Exported = false
                            OwnerTypeId = None
                            ConformanceId = None
                            HasReceiver = false
                            IsCleanup = false
                            ParameterNames = parameters |> List.map _.Name
                            ParameterRoles = parameters |> List.map _.Role
                            ParameterModes = parameters |> List.map _.Mode
                            ParameterTypes = parameters |> List.map _.Type
                            ResultType = builtins.Unit
                            FailureType = None
                            DeclaredEffects =
                                { Domains = Set.empty
                                  DomainsSpecified = false
                                  Blocking = None }
                            ExecutionCeiling = Inferred }

                    bodyState.DeferredThunks.Add(thunk, header.GenericParameters, thunkHeader)
                    bodyState.NestedTargets.Add thunk.FunctionId |> ignore

                    Some(BoundDefer(cleanupId, functionId, captures, range))
            | BlockStatement(body, range) -> Some(BoundBlock(bindScopedStatements loopDepth body, range))

        fun () ->
            match initializer with
            | Some(syntax, declaredType, _) ->
                (match declaredType with
                 | Some typeId -> bindExpected typeId bindExpression syntax
                 | None -> bindExpression syntax)
                |> Result.bind (fun value ->
                    match declaredType with
                    | Some typeId when value.Type <> typeId ->
                        Error(
                            diagnostic
                                "SEM327"
                                services.Tree
                                value.Origin
                                "constant initializer does not match its declared type"
                        )
                    | _ -> Ok value)
                |> Result.mapError List.singleton
                |> Result.bind (fun value ->
                    if bodyState.Errors.Count > 0 then
                        Error(bodyState.Errors |> Seq.toList)
                    else
                        Ok(ConstantInitializerBinding value, bodyState.DeferredThunks |> Seq.toList, bodyState.Context))
            | None ->
                let statements = bindStatements 0 header.Syntax.Body

                match header.ResultType, header.Syntax.Body |> List.tryLast with
                | resultType, Some(ReturnStatement(None, range)) when
                    resultType = builtins.Unit && bodyState.Errors.Count = 0
                    ->
                    services.RecordCanonicalFix
                        { Id = "CAN002"
                          Range = range
                          Replacement = ""
                          Message = "terminal Unit return is identical to lexical fallthrough"
                          Facts = [ "proof", "unit-fallthrough"; "function", header.Name ] }
                | _ -> ()

                let statements =
                    completeBodyStatements header.Name header.ResultType header.Syntax.Range statements

                if not (sequenceDiverges statements) then
                    parameters
                    |> List.filter (fun parameter ->
                        parameter.Mode = Take
                        && isMustDrop Set.empty parameter.Type
                        && not (bodyState.DeferredLocals.Contains parameter.LocalId)
                        && not (header.IsCleanup && parameter.Name = "self"))
                    |> List.filter (fun parameter ->
                        bodyState.Locals.Values
                        |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available))
                    |> List.iter (fun parameter ->
                        bodyState.Errors.Add(
                            diagnostic
                                (if bodyState.AmbientFailureType.IsSome then
                                     "SEM174"
                                 else
                                     "SEM170")
                                services.Tree
                                parameter.Origin
                                (if bodyState.AmbientFailureType.IsSome then
                                     $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, or Committed disposition"
                                 else
                                     $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
                        ))

                if bodyState.Errors.Count > 0 then
                    Error(bodyState.Errors |> Seq.toList)
                else
                    Ok(
                        { FunctionId = header.FunctionId
                          BodyId = header.BodyId
                          Name = header.Name
                          Exported = header.Exported
                          CExported = header.CExported
                          UnsafeCallerObligation =
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "unsafe")
                          ConcurrencyPrimitive = header.ConcurrencyPrimitive
                          RuntimeLinkRole = header.RuntimeLinkRole
                          CompilerPrimitive = header.CompilerPrimitive
                          OwnerTypeId = header.OwnerTypeId
                          ConformanceId = header.ConformanceId
                          HasReceiver = header.HasReceiver
                          IsCleanup = header.IsCleanup
                          Pure = header.Pure
                          NoAlloc = header.NoAlloc
                          NonBlocking = (bindEffectNames header.Syntax.Effects).Contains "nonblocking"
                          Effects = header.DeclaredEffects.Domains
                          Blocking = header.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown
                          ActualExecution = Direct
                          PublishedExecution = Direct
                          EntersRuntimeHost = false
                          Relations = header.Relations
                          AccessSummary = header.AccessSummary
                          Parameters = parameters
                          TakeFailureDispositions = []
                          ResultType = header.ResultType
                          FailureType = header.FailureType
                          Body =
                            { ResultType = header.ResultType
                              FailureType = header.FailureType
                              Parameters = parameters
                              Statements = statements }
                          Origin = header.Syntax.Range },
                        bodyState.DeferredThunks |> Seq.toList,
                        bodyState.Context
                    )

                |> Result.map (fun (function', thunks, next) -> FunctionBodyBinding function', thunks, next)

    let private bindPrimitiveBody (tree: SyntaxTree) (initialContext: SemanticContext) (header: FunctionHeader) =
        let mutable context = initialContext

        let origins =
            (header.Syntax.Receiver
             |> Option.map (fun _ -> [ header.Syntax.Range ])
             |> Option.defaultValue [])
            @ (header.Syntax.Parameters |> List.map _.Range)

        let parameters =
            List.zip
                (List.zip
                    (List.zip3 header.ParameterNames header.ParameterRoles header.ParameterModes)
                    header.ParameterTypes)
                origins
            |> List.map (fun (((name, role, mode), typeId), origin) ->
                let localId, next = SemanticContext.addLocal context
                context <- next

                { LocalId = localId
                  Name = name
                  Role = role
                  Mode = mode
                  Type = typeId
                  Origin = origin })

        let local (parameter: BoundParameter) =
            { Kind = BoundLocal parameter.LocalId
              Type = parameter.Type
              Origin = parameter.Origin }

        let transfer (parameter: BoundParameter) =
            { Kind = BoundTransfer(true, None, local parameter)
              Type = parameter.Type
              Origin = parameter.Origin }

        let primitive =
            match header.CompilerPrimitive, header.ConcurrencyPrimitive, parameters with
            | Some ProcessArgumentCount, None, [] ->
                Ok
                    { Kind =
                        BoundUnary(
                            BoundProcessArgumentCount header.FunctionId,
                            { Kind = BoundUnitConstant
                              Type = (SemanticContext.builtins context).Unit
                              Origin = header.Syntax.Range }
                        )
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | Some ProcessArgument, None, [ index ] ->
                Ok
                    { Kind = BoundUnary(BoundProcessArgument header.FunctionId, local index)
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | None, Some RetainedCallbackStart, [ work; storage ] ->
                Ok
                    { Kind = BoundBinary(local storage, BoundRetainedCallbackStart header.FunctionId, transfer work)
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | None, Some RetainedCallbackFinish, [ handle ] ->
                Ok
                    { Kind = BoundUnary(BoundRetainedCallbackFinish header.FunctionId, transfer handle)
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | None, Some StructuredCallbackScope, [ capacity; body; discharge; storage ] ->
                Ok
                    { Kind =
                        BoundStructuredCallbackScope(
                            header.FunctionId,
                            [ local capacity; transfer body; transfer discharge; local storage ]
                        )
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | None, Some StructuredChildStart, [ scope; work ] ->
                Ok
                    { Kind = BoundBinary(local scope, BoundStructuredChildStart header.FunctionId, transfer work)
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | _ -> Error(diagnostic "SEM306" tree header.Syntax.Range "invalid declaration-only primitive")

        primitive
        |> Result.map (fun primitive ->
            let returnLocal, next = SemanticContext.addLocal context
            context <- next

            let statements = [ BoundReturn(returnLocal, primitive, header.Syntax.Range) ]

            { FunctionId = header.FunctionId
              BodyId = header.BodyId
              Name = header.Name
              Exported = header.Exported
              CExported = header.CExported
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = header.ConcurrencyPrimitive
              RuntimeLinkRole = header.RuntimeLinkRole
              CompilerPrimitive = header.CompilerPrimitive
              OwnerTypeId = header.OwnerTypeId
              ConformanceId = header.ConformanceId
              HasReceiver = header.HasReceiver
              IsCleanup = header.IsCleanup
              Pure = header.Pure
              NoAlloc = header.NoAlloc
              NonBlocking = header.NonBlocking
              Effects = header.DeclaredEffects.Domains
              Blocking = header.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown
              ActualExecution = Direct
              PublishedExecution = Direct
              EntersRuntimeHost = false
              Relations = header.Relations
              AccessSummary = header.AccessSummary
              Parameters = parameters
              TakeFailureDispositions = []
              ResultType = header.ResultType
              FailureType = header.FailureType
              Body =
                { ResultType = header.ResultType
                  FailureType = header.FailureType
                  Parameters = parameters
                  Statements = statements }
              Origin = header.Syntax.Range },
            [],
            context)
        |> Result.mapError List.singleton

    let private runPreparedDefinition prepare header initializer =
        let run = prepare header initializer
        run ()

    let private bindModuleCore
        (imports: BindingImports)
        (rawFfiPackage: string)
        (rawFfiAuthority: RawFfiAuthority option)
        (trustedAuthority: TrustedAuthority option)
        (canonicalStdAuthority: CanonicalStdAuthority option)
        (context: SemanticContext)
        (tree: SyntaxTree)
        =
        let importedTypes = imports.Types
        let importedTypeTemplates = imports.TypeTemplates
        let importedTypeApplications = imports.TypeApplications
        let importedTypeConstructors = imports.TypeConstructors
        let importedTypeAliases = imports.TypeAliases
        let importedConstants = imports.Constants
        let importedFixedArrays = imports.FixedArrays
        let importedFunctions = imports.Functions
        let importedTemplates = imports.FunctionTemplates
        let importedApplications = imports.FunctionApplications
        let importedInterfaces = imports.Interfaces
        let importedConformances = imports.Conformances
        let importedAuthenticatedTypes = imports.AuthenticatedTypes
        let importedAuthenticatedProtocols = imports.AuthenticatedProtocols
        let importedClosureEnvironmentTemplates = imports.ClosureEnvironmentTemplates

        if not (List.isEmpty tree.Diagnostics) then
            Error(syntaxDiagnostics tree)
        else
            match tree.ModulePath with
            | [] -> Error [ diagnostic "SEM007" tree (TextRange.create 0 0) "module declaration is missing" ]
            | modulePath ->
                let moduleName = modulePath |> List.map _.Text |> String.concat "."

                let rawFfiAuthorized =
                    rawFfiAuthority |> Option.exists (Ffi.authorizeModule rawFfiPackage moduleName)

                let canonicalStdAuthorizes semantic =
                    canonicalStdAuthority
                    |> Option.exists (Ffi.authorizeCanonicalStd rawFfiPackage semantic)


                let moduleId, mutableContext = DeclarationIndex.reserveModule imports context

                let mutable currentContext = mutableContext
                let headers = ResizeArray<FunctionHeader>()
                let errors = ResizeArray<Diagnostic>()
                let canonicalFixCandidates = ResizeArray<CanonicalFixCandidate>()
                let patternCallChecks = ResizeArray<FunctionId * Diagnostic>()
                let closureAuthorityFacts = ResizeArray<ClosureAuthorityFact>()
                let unsafeOperations = ResizeArray<UnsafeOperation>()

                let constantDeclarations = DeclarationIndex.createConstantSources ()

                let constantState, importConstantProblems =
                    ConstantBinding.create tree importedConstants

                errors.AddRange importConstantProblems

                errors.AddRange(
                    DeclarationIndex.admitModuleConstants
                        constantDeclarations
                        tree
                        (ConstantBinding.keys constantState |> Set.ofSeq)
                )

                let typeHeaders, typeContext, typeProblems =
                    DeclarationIndex.declareTypes tree currentContext

                currentContext <- typeContext
                errors.AddRange typeProblems

                errors.AddRange(DeclarationIndex.admitOwnedConstants constantDeclarations tree typeHeaders)

                let aliasHeaders, aliasContext, aliasProblems =
                    DeclarationIndex.declareAliases tree currentContext

                currentContext <- aliasContext
                errors.AddRange aliasProblems

                errors.AddRange(DeclarationIndex.checkTypeNames tree typeHeaders aliasHeaders)

                let interfaceHeaders, interfaceContext, interfaceProblems =
                    DeclarationIndex.declareInterfaces tree currentContext

                currentContext <- interfaceContext
                errors.AddRange interfaceProblems

                let names, nameProblems =
                    DeclarationIndex.indexNames
                        tree
                        imports
                        rawFfiPackage
                        moduleName
                        canonicalStdAuthority
                        typeHeaders
                        aliasHeaders
                        interfaceHeaders

                errors.AddRange nameProblems
                let uniqueHeaders = names.UniqueHeaders
                let localTypeIds = names.LocalTypeIds
                let uniqueAliasHeaders = names.UniqueAliasHeaders
                let uniqueInterfaceHeaders = names.UniqueInterfaceHeaders
                let interfacesByName = names.InterfacesByName
                let importedTypeHeaders = names.ImportedTypeHeaders
                let headersByName = names.HeadersByName
                let importedTypesByName = names.ImportedTypesByName
                let knownTypes = names.KnownTypes
                let authenticatedTypes = names.AuthenticatedTypes
                let aliasesByName = names.AliasesByName
                let importedAliasesByName = names.ImportedAliasesByName
                let compilerHeadersByName = headersByName

                let builtins = SemanticContext.builtins currentContext
                let sourceApplications = DeclarationIndex.createApplications ()
                let applications = DeclarationIndex.applications sourceApplications
                let applicationsById = DeclarationIndex.applicationsById sourceApplications

                let typeCatalog =
                    SemanticTypeCatalog.create importedTypes importedFixedArrays importedTypeConstructors

                let normalization = TypeNormalization.create typeCatalog

                importedInterfaces
                |> List.iter (TypeNormalization.registerInterface normalization)

                for conformance in importedConformances do
                    TypeNormalization.registerRule
                        normalization
                        TypeNormalization.ImportedRule
                        { ConformanceId = conformance.ConformanceId
                          Parent = conformance.ParentConformanceId
                          Parameters = conformance.Parameters
                          Target = conformance.TargetTypeId
                          InterfaceId = conformance.InterfaceId
                          Arguments = conformance.InterfaceArguments
                          Prerequisites = conformance.Constraints
                          AssociatedTypes = Some conformance.AssociatedTypes }

                let constructors = SemanticTypeCatalog.constructors typeCatalog
                let fixedArrays = SemanticTypeCatalog.fixedArrays typeCatalog
                let foreignFunctionTypes = SemanticTypeCatalog.foreignDefinitions typeCatalog
                let callableTypes = SemanticTypeCatalog.callableDefinitions typeCatalog
                let tupleTypes = SemanticTypeCatalog.tupleDefinitions typeCatalog

                DeclarationIndex.registerParameters typeCatalog imports names

                for definition in importedTypes do
                    TypeDefinitions.importedBuiltinApplication importedTypeApplications definition
                    |> Option.iter (DeclarationIndex.registerBuiltinApplication sourceApplications typeCatalog builtins)

                let sourceTemplates =
                    DeclarationIndex.createTemplates uniqueHeaders importedTypeHeaders

                let declaredTemplatesById = DeclarationIndex.templatesById sourceTemplates

                DeclarationIndex.registerTemplateIds sourceTemplates typeCatalog

                for imported in importedTypeApplications do
                    DeclarationIndex.registerImportedApplication
                        sourceApplications
                        sourceTemplates
                        typeCatalog
                        builtins
                        importedInterfaces
                        imported

                let typeSyntax = TypeSyntaxBinding.create ()


                let functionApplicationState = FunctionApplications.create ()

                let applicationDefinitions = TypeDefinitions.createApplications ()

                let importedDefinitionsById =
                    importedTypes
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let typeDefinitions = TypeDefinitions.create importedTypeTemplates

                let functionSignatures = FunctionSignatures.create ()
                let externCompletions = FunctionSignatures.createExtern ()

                let completedCleanupHeaders = DeclarationContracts.createCleanupIndex ()

                let typeContainment = TypeDefinitions.createContainment ()

                let collectionCleanupHeaders = ResizeArray<FunctionHeader>()

                let collectionCleanupFunctions = ResizeArray<BoundFunction>()

                let functions = ResizeArray<BoundFunction>()

                let functionTemplates = ResizeArray<SemanticFunctionTemplate>()

                let syntheticHeaders = ResizeArray<FunctionHeader>()

                let syntheticTypes = ResizeArray<SemanticTypeDefinition>()

                let syntheticTypeTemplates = ResizeArray<SemanticTypeTemplate>()

                let interfaceCompletions =
                    InterfaceBinding.create importedInterfaces uniqueInterfaceHeaders

                let authenticatedProtocols =
                    Seq.append
                        (importedInterfaces
                         |> Seq.map (fun interface' -> interface'.Name, interface'.InterfaceId))
                        (uniqueInterfaceHeaders
                         |> Seq.map (fun header -> header.Name, header.InterfaceId))
                    |> Seq.choose (fun (name, interfaceId) ->
                        AuthenticatedProtocolIdentity.tryLocal rawFfiPackage moduleName name
                        |> Option.filter (AuthenticatedProtocolIdentity.stableKey >> canonicalStdAuthorizes)
                        |> Option.map (fun identity -> identity, interfaceId))
                    |> Map.ofSeq
                    |> Map.fold
                        (fun identities identity interfaceId -> Map.add identity interfaceId identities)
                        importedAuthenticatedProtocols

                let crossingState = Concurrency.createCrossingState ()

                let moduleLink = DeclarationContracts.attributeArgument "link" tree.ModuleAttributes

                let boundaryContracts = DeclarationContracts.createBoundaries ()

                let constantKeys =
                    Seq.append (DeclarationIndex.constantKeys constantDeclarations) (ConstantBinding.keys constantState)
                    |> Set.ofSeq

                let constantNames =
                    constantKeys
                    |> Seq.choose (function
                        | None, name -> Some name
                        | _ -> None)
                    |> Set.ofSeq

                let ownedConstantNames =
                    constantKeys
                    |> Seq.choose (function
                        | Some owner, name -> Some(owner, name)
                        | _ -> None)
                    |> Set.ofSeq


                let functionDeclarations, functionDeclarationsByName, functionContext =
                    DeclarationIndex.declareFunctions tree uniqueHeaders typeCatalog currentContext

                currentContext <- functionContext

                let importedHeaders =
                    FunctionSignatures.importedHeaders importedFunctions importedTemplates

                let importedTemplateHeaders =
                    FunctionSignatures.importedTemplateHeaders importedTemplates

                let importedFunctionHeadersByName =
                    DeclarationIndex.importedFunctionHeadersByName importedHeaders importedTemplateHeaders

                let conformanceDeclarations = ConformanceDeclarations.create ()








                // Registration has finished. Transfer its context into the one declaration
                // owner; later body demands and outer phases use that same advancing cursor.
                let declarationState: DeclarationCompletion.State =
                    { Context = currentContext
                      ResolvingTypeDepth = 0
                      DefaultNoopEvidence = None
                      Tree = tree
                      Builtins = builtins
                      RawFfiPackage = rawFfiPackage
                      ModuleName = moduleName
                      RawFfiAuthorized = rawFfiAuthorized
                      CanonicalStdAuthority = canonicalStdAuthority
                      TrustedAuthority = trustedAuthority
                      Names = names
                      Imports = imports
                      Errors = errors
                      Headers = headers
                      ConstantDeclarations = constantDeclarations
                      ConstantState = constantState
                      SourceApplications = sourceApplications
                      SourceTemplates = sourceTemplates
                      TypeCatalog = typeCatalog
                      Normalization = normalization
                      TypeSyntax = typeSyntax
                      FunctionApplications = functionApplicationState
                      ApplicationDefinitions = applicationDefinitions
                      ImportedDefinitionsById = importedDefinitionsById
                      TypeDefinitions = typeDefinitions
                      FunctionSignatures = functionSignatures
                      ExternCompletions = externCompletions
                      TypeContainment = typeContainment
                      CollectionCleanupHeaders = collectionCleanupHeaders
                      CollectionCleanupFunctions = collectionCleanupFunctions
                      SyntheticTypes = syntheticTypes
                      InterfaceCompletions = interfaceCompletions
                      ModuleLink = moduleLink
                      BoundaryContracts = boundaryContracts
                      FunctionDeclarations = functionDeclarations
                      FunctionDeclarationsByName = functionDeclarationsByName
                      ImportedHeaders = importedHeaders
                      ImportedTemplateHeaders = importedTemplateHeaders
                      ImportedFunctionHeadersByName = importedFunctionHeadersByName
                      ConformanceDeclarations = conformanceDeclarations
                      CrossingState = crossingState }

                // Construction must return before recursive constant execution:
                // retaining the large adapter frame at each edge exhausts the stack.
                // This is the only reverse edge into the ordinary expression binder.
                let rec bindInitializer (request: InitializerRequest) : InitializerBindingResult =
                    let run =
                        prepareDefinitionBinding
                            request.Header
                            (Some(request.Value, request.Expected, request.TypeNames, request.Constants))

                    run ()

                and prepareDefinitionBinding (header: FunctionHeader) initializer =
                    let firstProblem = errors.Count

                    let requestFunctionApplication =
                        (DeclarationCompletion.requestFunctionApplicationWithConstraints
                            declarationState
                            bindInitializer)
                            header.Constraints

                    let substitution =
                        (match initializer with
                         | Some(_, _, names, _) -> names
                         | None ->
                             header.GenericParameters
                             |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                             |> Map.ofList)
                        |> fun names ->
                            (DeclarationCompletion.withAssociatedTypes declarationState bindInitializer)
                                names
                                header.Constraints

                    let resolveInterfaceMethod
                        constantScope
                        protocol
                        subjectType
                        (name: Token)
                        (methodArguments: BracketItemSyntax list option)
                        =
                        let selectedInterface =
                            protocol
                            |> Option.bind (fun identity -> Map.tryFind identity authenticatedProtocols)

                        let rec validComparisonProtocol identity =
                            Map.tryFind identity authenticatedProtocols
                            |> Option.bind (fun interfaceId ->
                                Map.tryFind
                                    interfaceId
                                    (InterfaceBinding.definitions declarationState.InterfaceCompletions))
                            |> Option.exists (fun interface' ->
                                let resultType =
                                    if identity = EqProtocol then
                                        Some builtins.Bool
                                    else
                                        Map.tryFind OrderingType authenticatedTypes

                                let prerequisites =
                                    if identity = EqProtocol then
                                        interface'.Constraints.IsEmpty
                                    else
                                        validComparisonProtocol EqProtocol
                                        && (match interface'.Constraints with
                                            | [ constraint' ] ->
                                                constraint'.Subject = interface'.SelfTypeId
                                                && Some constraint'.InterfaceId = Map.tryFind
                                                    EqProtocol
                                                    authenticatedProtocols
                                                && constraint'.Arguments.IsEmpty
                                            | _ -> false)

                                interface'.Parameters.IsEmpty
                                && interface'.AssociatedTypes.IsEmpty
                                && interface'.AssociatedConstructors.IsEmpty
                                && interface'.AssociatedConsts.IsEmpty
                                && interface'.AssociatedRelations.IsEmpty
                                && prerequisites
                                && (match interface'.Methods with
                                    | [ method' ] ->
                                        method'.Name = (if identity = EqProtocol then "Equals" else "Compare")
                                        && method'.HasReceiver
                                        && method'.GenericParameters.IsEmpty
                                        && method'.ParameterRoles = [ Ordinary; Ordinary ]
                                        && method'.ParameterModes = [ Look; Look ]
                                        && method'.ParameterTypes = [ interface'.SelfTypeId; interface'.SelfTypeId ]
                                        && Some method'.ResultType = resultType
                                        && method'.FailureType.IsNone
                                        && method'.Pure
                                        && method'.NoAlloc
                                        && method'.Execution = Direct
                                    | _ -> false))

                        let validProtocol =
                            match protocol with
                            | Some(EqProtocol | OrdProtocol as identity) -> validComparisonProtocol identity
                            | _ -> true

                        let matchMethod
                            (interface': SemanticInterface<AssociatedConstantDefault>)
                            (arguments: TypeId list)
                            =
                            interface'.Methods
                            |> List.tryFind (fun method' ->
                                method'.Name = name.Text
                                && validProtocol
                                && (protocol.IsNone || selectedInterface = Some interface'.InterfaceId))
                            |> Option.bind (fun method' ->
                                let interfaceSubstitution =
                                    List.zip interface'.Parameters arguments
                                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                    |> Map.ofList
                                    |> Map.add interface'.SelfTypeId subjectType
                                    |> fun bindings ->
                                        (bindings, interface'.AssociatedTypes)
                                        ||> List.fold (fun bindings (_, slot, _) ->
                                            Map.add
                                                slot
                                                ((DeclarationCompletion.requestApplicationCore
                                                    declarationState
                                                    bindInitializer)
                                                    (AssociatedTemplate slot)
                                                    (subjectType :: arguments))
                                                bindings)

                                let application =
                                    match methodArguments with
                                    | None when method'.GenericParameters.IsEmpty -> Some(method'.FunctionId, [])
                                    | Some syntax when syntax.Length = method'.GenericParameters.Length ->
                                        match
                                            syntax
                                            |> List.map (fun item ->
                                                (DeclarationCompletion.resolveTokens declarationState bindInitializer)
                                                    constantScope
                                                    substitution
                                                    item.Tokens)
                                            |> TypeSyntaxBinding.collectResults
                                        with
                                        | Error problem ->
                                            errors.Add problem
                                            None
                                        | Ok supplied ->
                                            match
                                                (DeclarationCompletion.requestInterfaceFunctionApplication
                                                    declarationState
                                                    bindInitializer)
                                                    method'
                                                    supplied
                                            with
                                            | Error problem ->
                                                errors.Add problem
                                                None
                                            | Ok functionId ->
                                                for conformance in
                                                    (ConformanceDeclarations.drafts
                                                        declarationState.ConformanceDeclarations) do
                                                    if conformance.Interface.InterfaceId = interface'.InterfaceId then
                                                        headers
                                                        |> Seq.tryFind (fun candidate ->
                                                            candidate.ConformanceId = Some conformance.ConformanceId
                                                            && candidate.Name = method'.Name)
                                                        |> Option.iter (fun candidate ->
                                                            let implementationArguments =
                                                                (conformance.Parameters |> List.map _.TypeId)
                                                                @ supplied

                                                            if
                                                                candidate.GenericParameters.Length = implementationArguments.Length
                                                            then
                                                                match
                                                                    requestFunctionApplication
                                                                        candidate
                                                                        implementationArguments
                                                                with
                                                                | Ok _ -> ()
                                                                | Error problem -> errors.Add problem)

                                                Some(functionId, supplied)
                                    | _ -> None

                                application
                                |> Option.map (fun (functionId, supplied) ->
                                    let typeSubstitution =
                                        List.zip method'.GenericParameters supplied
                                        |> List.fold
                                            (fun state (parameter, argument) ->
                                                Map.add parameter.TypeId argument state)
                                            interfaceSubstitution

                                    interface'.InterfaceId,
                                    arguments,
                                    functionId,
                                    method'.HasReceiver,
                                    method'.ParameterNames,
                                    method'.ParameterRoles,
                                    method'.ParameterModes,
                                    method'.ParameterTypes
                                    |> List.map (
                                        (DeclarationCompletion.substituteType declarationState bindInitializer)
                                            typeSubstitution
                                            Set.empty
                                    ),
                                    (DeclarationCompletion.substituteType declarationState bindInitializer)
                                        typeSubstitution
                                        Set.empty
                                        method'.ResultType,
                                    method'.FailureType
                                    |> Option.map (
                                        (DeclarationCompletion.substituteType declarationState bindInitializer)
                                            typeSubstitution
                                            Set.empty
                                    )))

                        let constraints =
                            if protocol.IsNone then
                                header.Constraints
                            else
                                (DeclarationCompletion.expandInterfaceConstraints declarationState bindInitializer)
                                    header.Constraints

                        let constraintMatches =
                            constraints
                            |> List.choose (fun constraint' ->
                                if constraint'.Subject <> subjectType then
                                    None
                                else
                                    matchMethod
                                        (InterfaceBinding.definitions declarationState.InterfaceCompletions).[constraint'.InterfaceId]
                                        constraint'.Arguments)

                        let opaqueMatches =
                            match DeclarationContracts.tryOpaque declarationState.BoundaryContracts subjectType with
                            | true, draft ->
                                matchMethod
                                    (InterfaceBinding.definitions declarationState.InterfaceCompletions).[draft.Interface.InterfaceId]
                                    draft.InterfaceArguments
                                |> Option.toList
                            | _ -> []

                        let erasedMatches =
                            match DeclarationContracts.tryErased declarationState.BoundaryContracts subjectType with
                            | true, draft ->
                                matchMethod
                                    (InterfaceBinding.definitions declarationState.InterfaceCompletions).[draft.Interface.InterfaceId]
                                    draft.InterfaceArguments
                                |> Option.toList
                            | _ -> []

                        let concreteMatches =
                            selectedInterface
                            |> Option.filter (fun interfaceId ->
                                (DeclarationCompletion.hasNominalConformance declarationState bindInitializer)
                                    header.Constraints
                                    subjectType
                                    interfaceId
                                    [])
                            |> Option.bind (fun interfaceId ->
                                matchMethod
                                    (InterfaceBinding.definitions declarationState.InterfaceCompletions).[interfaceId]
                                    [])
                            |> Option.toList

                        let matches =
                            erasedMatches @ opaqueMatches @ constraintMatches @ concreteMatches
                            |> List.distinct

                        match matches with
                        | [ result ] -> Ok result
                        | [] when selectedInterface.IsSome && not validProtocol ->
                            Error(
                                diagnostic "SEM013" tree name.Range "canonical comparison protocol contract is invalid"
                            )
                        | [] ->
                            Error(
                                diagnostic
                                    "SEM105"
                                    tree
                                    name.Range
                                    $"type has no constrained interface method '{name.Text}'"
                            )
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM106"
                                    tree
                                    name.Range
                                    $"constrained interface method '{name.Text}' is ambiguous"
                            )

                    let resolveFailureConversion source target range =
                        if source = target then
                            Ok BoundFailureIdentity
                        else
                            let fromInterfaceId = Map.tryFind FromProtocol authenticatedProtocols

                            let fromMethodId =
                                fromInterfaceId
                                |> Option.bind (fun interfaceId ->
                                    Map.tryFind
                                        interfaceId
                                        (InterfaceBinding.definitions declarationState.InterfaceCompletions)
                                    |> Option.bind (fun interface' ->
                                        match interface'.Methods with
                                        | [ method' ] -> Some method'.FunctionId
                                        | _ -> None))

                            let fromMethodName =
                                fromInterfaceId
                                |> Option.bind (fun interfaceId ->
                                    Map.tryFind
                                        interfaceId
                                        (InterfaceBinding.definitions declarationState.InterfaceCompletions)
                                    |> Option.bind (fun interface' ->
                                        match interface'.Methods with
                                        | [ method' ] -> Some method'.Name
                                        | _ -> None))

                            let localCandidates =
                                (ConformanceDeclarations.drafts declarationState.ConformanceDeclarations)
                                |> Seq.filter (fun conformance ->
                                    conformance.TargetTypeId = target
                                    && fromInterfaceId = Some conformance.Interface.InterfaceId
                                    && conformance.InterfaceArguments = [ source ])
                                |> Seq.collect (fun conformance ->
                                    let explicit =
                                        headers
                                        |> Seq.filter (fun candidate ->
                                            candidate.ConformanceId = Some conformance.ConformanceId
                                            && fromMethodName = Some candidate.Name)
                                        |> Seq.toList

                                    (if explicit.IsEmpty then
                                         headers
                                         |> Seq.filter (fun candidate ->
                                             candidate.ConformanceId.IsNone
                                             && candidate.OwnerTypeId = Some target
                                             && fromMethodName = Some candidate.Name)
                                     else
                                         explicit)
                                    |> Seq.filter (fun candidate ->
                                        candidate.GenericParameters.IsEmpty
                                        && candidate.Constraints.IsEmpty
                                        && candidate.ParameterModes = [ Look ]
                                        && candidate.ParameterTypes = [ source ]
                                        && candidate.ResultType = target
                                        && candidate.FailureType.IsNone))
                                |> Seq.map _.FunctionId

                            let importedCandidates =
                                importedConformances
                                |> Seq.filter (fun (conformance: SemanticConformance) ->
                                    conformance.TargetTypeId = target
                                    && conformance.InterfaceArguments = [ source ]
                                    && fromInterfaceId = Some conformance.InterfaceId)
                                |> Seq.collect (fun conformance ->
                                    conformance.MethodBindings
                                    |> Seq.choose (fun (methodId, implementationId) ->
                                        if fromMethodId = Some methodId then
                                            Some implementationId
                                        else
                                            None))
                                |> Seq.filter (fun functionId ->
                                    importedFunctions
                                    |> List.exists (fun candidate ->
                                        candidate.FunctionId = functionId
                                        && candidate.ParameterModes = [ Look ]
                                        && candidate.ParameterTypes = [ source ]
                                        && candidate.ResultType = target
                                        && candidate.FailureType.IsNone))

                            let candidates =
                                Seq.append localCandidates importedCandidates |> Seq.distinct |> Seq.toList

                            match candidates with
                            | [ candidate ] -> Ok(BoundFailureFrom candidate)
                            | [] ->
                                Error(
                                    diagnostic
                                        "SEM137"
                                        tree
                                        range
                                        "failure type requires one visible direct From conversion"
                                )
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM139"
                                        tree
                                        range
                                        "failure type has multiple visible direct From conversions"
                                )

                    let resolveCleanup actualOwner =
                        match (DeclarationCompletion.findDefinition declarationState bindInitializer) actualOwner with
                        | Ok(Some definition) ->
                            (DeclarationCompletion.completeCollectionCleanup declarationState bindInitializer)
                                definition
                        | Ok None -> ()
                        | Error problems -> errors.AddRange problems

                        (DeclarationCompletion.completeDeclaredCleanups declarationState bindInitializer) actualOwner
                        |> Result.bind (fun declared ->
                            match DeclarationContracts.tryCleanup completedCleanupHeaders actualOwner with
                            | true, cleanup -> Ok(Some cleanup)
                            | _ ->
                                let candidates =
                                    Seq.concat
                                        [ declared :> seq<FunctionHeader>
                                          headers :> seq<FunctionHeader>
                                          declarationState.CollectionCleanupHeaders :> seq<FunctionHeader>
                                          declarationState.ImportedHeaders :> seq<FunctionHeader>
                                          declarationState.ImportedTemplateHeaders :> seq<FunctionHeader> ]
                                    |> Seq.filter (fun candidate ->
                                        candidate.IsCleanup && candidate.Syntax.Receiver.IsSome)
                                    |> Seq.distinctBy _.FunctionId
                                    |> Seq.choose (fun candidate ->
                                        let genericIds =
                                            candidate.GenericParameters |> List.map _.TypeId |> Set.ofList

                                        let rec infer visiting expected actual =
                                            if genericIds.Contains expected then
                                                Some(Map.ofList [ expected, actual ])
                                            elif expected = actual then
                                                Some Map.empty
                                            elif Set.contains (expected, actual) visiting then
                                                Some Map.empty
                                            else
                                                match
                                                    (DeclarationIndex.applicationsById
                                                        declarationState.SourceApplications)
                                                        .TryGetValue
                                                        expected,
                                                    (DeclarationIndex.applicationsById
                                                        declarationState.SourceApplications)
                                                        .TryGetValue
                                                        actual
                                                with
                                                | (true, expectedApplication), (true, actualApplication) when
                                                    (DeclarationCompletion.applicationTemplateId declarationState)
                                                        expectedApplication.Template = (DeclarationCompletion.applicationTemplateId
                                                        declarationState)
                                                        actualApplication.Template
                                                    && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                    ->
                                                    List.zip expectedApplication.Arguments actualApplication.Arguments
                                                    |> List.fold
                                                        (fun state (nestedExpected, nestedActual) ->
                                                            state
                                                            |> Option.bind (fun accumulated ->
                                                                infer
                                                                    (Set.add (expected, actual) visiting)
                                                                    nestedExpected
                                                                    nestedActual
                                                                |> Option.bind (fun nested ->
                                                                    nested
                                                                    |> Map.fold
                                                                        (fun current key value ->
                                                                            current
                                                                            |> Option.bind (fun bindings ->
                                                                                match
                                                                                    Map.tryFind key bindings
                                                                                with
                                                                                | None ->
                                                                                    Some(
                                                                                        Map.add
                                                                                            key
                                                                                            value
                                                                                            bindings
                                                                                    )
                                                                                | Some existing when
                                                                                    existing = value
                                                                                    ->
                                                                                    Some bindings
                                                                                | Some _ -> None))
                                                                        (Some accumulated))))
                                                        (Some Map.empty)
                                                | _ -> None

                                        candidate.OwnerTypeId
                                        |> Option.bind (fun expectedOwner ->
                                            infer Set.empty expectedOwner actualOwner)
                                        |> Option.bind (fun inferred ->
                                            if
                                                candidate.GenericParameters
                                                |> List.forall (fun parameter ->
                                                    Map.containsKey parameter.TypeId inferred)
                                            then
                                                Some(
                                                    candidate,
                                                    candidate.GenericParameters
                                                    |> List.map (fun parameter -> inferred[parameter.TypeId])
                                                )
                                            else
                                                None))
                                    |> Seq.toList

                                match candidates with
                                | [] -> Ok None
                                | [ cleanup, [] ] -> Ok(Some cleanup)
                                | [ cleanup, arguments ] ->
                                    requestFunctionApplication cleanup arguments |> Result.map Some
                                | _ ->
                                    Error(
                                        diagnostic
                                            "SEM160"
                                            tree
                                            header.Syntax.Range
                                            "type has more than one exact @cleanup method"
                                    ))

                    let createBodyServices () =
                        let ownedHeaders =
                            lazy
                                (Seq.concat
                                    [ headers :> seq<FunctionHeader>
                                      declarationState.CollectionCleanupHeaders :> seq<FunctionHeader>
                                      declarationState.ImportedTemplateHeaders :> seq<FunctionHeader>
                                      declarationState.ImportedHeaders :> seq<FunctionHeader> ]
                                 |> Seq.choose (fun candidate ->
                                     candidate.OwnerTypeId
                                     |> Option.map (fun owner ->
                                         (candidate.Syntax.Receiver.IsSome, owner, candidate.Name), candidate))
                                 |> Seq.distinctBy fst
                                 |> Map.ofSeq)

                        { Tree = tree
                          SynchronizeContext =
                            fun context -> DeclarationCompletion.synchronizeContext declarationState context
                          RecordCanonicalFix = canonicalFixCandidates.Add
                          RecordClosureAuthority = closureAuthorityFacts.Add
                          RecordUnsafeOperation = unsafeOperations.Add
                          RecordPatternCall = patternCallChecks.Add
                          UnsafeCategory =
                            (fun functionId ->
                                (DeclarationCompletion.findFfiFunction declarationState bindInitializer) functionId
                                |> Option.bind (fun function' -> function'.Ffi |> Option.map (fun _ -> FfiCall)))
                          IsKnownType =
                            (fun name ->
                                match Map.tryFind name substitution with
                                | Some typeId ->
                                    (DeclarationCompletion.isRepresentedType declarationState bindInitializer) typeId
                                | None -> knownTypes.ContainsKey name)
                          AuthenticatedTypes = authenticatedTypes
                          FindTypeDefinition = (DeclarationCompletion.findDefinition declarationState bindInitializer)
                          IsLocalType =
                            (fun typeId ->
                                declarationState.Names.LocalTypeIds.Contains typeId
                                || (match
                                        (DeclarationIndex.applicationsById declarationState.SourceApplications)
                                            .TryGetValue
                                            typeId
                                    with
                                    | true,
                                      { Template = DeclaredTemplate header
                                        Imported = false } -> declarationState.Names.LocalTypeIds.Contains header
                                    | _ -> false))
                          RequestCallableType = (DeclarationCompletion.requestCallableType declarationState)
                          RequestTupleType = (DeclarationCompletion.requestTupleType declarationState)
                          FindFunctionHeader =
                            (DeclarationCompletion.findFunctionHeader declarationState bindInitializer)
                          ConstantNames = constantNames
                          ResolveConstantOwner =
                            fun typeId name ->
                                let owner =
                                    match
                                        (DeclarationIndex.applicationsById declarationState.SourceApplications)
                                            .TryGetValue
                                            typeId
                                    with
                                    | true, { Template = DeclaredTemplate header } -> header
                                    | _ -> typeId

                                if ownedConstantNames.Contains(owner, name) then
                                    Some owner
                                else
                                    None
                          ResolveConstant = (DeclarationCompletion.resolveConstant declarationState bindInitializer)
                          FindOwnedHeader =
                            (fun hasReceiver owner name ->
                                (DeclarationCompletion.findDeclaredOwnedHeader declarationState bindInitializer)
                                    hasReceiver
                                    owner
                                    name
                                |> Result.map (Option.filter (fun target -> target.OwnerTypeId = Some owner))
                                |> Result.map (
                                    Option.orElseWith (fun () ->
                                        Map.tryFind (hasReceiver, owner, name) ownedHeaders.Value)
                                ))
                          RetainedCallbackFinishHeaders =
                            (DeclarationCompletion.retainedCallbackFinishHeaders declarationState bindInitializer)
                          ResolveOwnedFunction =
                            (fun hasReceiver actualOwner name ->
                                (DeclarationCompletion.findOwnedFunctionCandidates declarationState bindInitializer)
                                    hasReceiver
                                    actualOwner
                                    name.Text
                                |> Result.bind (fun available ->
                                    let candidates =
                                        available
                                        |> Seq.filter (fun candidate ->
                                            candidate.Name = name.Text
                                            && candidate.Syntax.Receiver.IsSome = hasReceiver
                                            && not candidate.GenericParameters.IsEmpty)
                                        |> Seq.choose (fun candidate ->
                                            (DeclarationCompletion.inferOwnerArguments
                                                declarationState
                                                bindInitializer)
                                                candidate
                                                actualOwner)
                                        |> Seq.toList

                                    match candidates with
                                    | [] -> Ok None
                                    | [ candidate, inferred ] when
                                        candidate.GenericParameters
                                        |> List.forall (fun parameter -> Map.containsKey parameter.TypeId inferred)
                                        ->
                                        candidate.GenericParameters
                                        |> List.map (fun parameter -> inferred[parameter.TypeId])
                                        |> requestFunctionApplication candidate
                                        |> Result.map Some
                                    | [ candidate, _ ] -> Ok(Some candidate)
                                    | _ ->
                                        Error(
                                            diagnostic
                                                "SEM106"
                                                tree
                                                name.Range
                                                $"generic owner method '{name.Text}' is ambiguous"
                                        )))
                          ResolveOwnedGenericApplication =
                            (fun actualOwner name methodArguments ->
                                (DeclarationCompletion.findOwnedFunctionCandidates declarationState bindInitializer)
                                    true
                                    actualOwner
                                    name.Text
                                |> Result.bind (fun available ->
                                    let candidates =
                                        available
                                        |> Seq.filter (fun candidate ->
                                            candidate.Name = name.Text
                                            && candidate.Syntax.Receiver.IsSome
                                            && not candidate.GenericParameters.IsEmpty)
                                        |> Seq.choose (fun candidate ->
                                            (DeclarationCompletion.inferOwnerArguments
                                                declarationState
                                                bindInitializer)
                                                candidate
                                                actualOwner
                                            |> Option.bind (fun (_, inferred) ->
                                                let unresolved =
                                                    candidate.GenericParameters
                                                    |> List.filter (fun parameter ->
                                                        not (Map.containsKey parameter.TypeId inferred))

                                                if unresolved.Length <> methodArguments.Length then
                                                    None
                                                else
                                                    let supplied =
                                                        List.zip unresolved methodArguments
                                                        |> List.fold
                                                            (fun values (parameter, argument) ->
                                                                Map.add parameter.TypeId argument values)
                                                            inferred

                                                    Some(
                                                        candidate,
                                                        candidate.GenericParameters
                                                        |> List.map (fun parameter -> supplied[parameter.TypeId])
                                                    )))
                                        |> Seq.toList

                                    match candidates with
                                    | [] -> Ok None
                                    | [ candidate, arguments ] ->
                                        requestFunctionApplication candidate arguments |> Result.map Some
                                    | _ ->
                                        Error(
                                            diagnostic
                                                "SEM106"
                                                tree
                                                name.Range
                                                $"generic owner method '{name.Text}' is ambiguous"
                                        )))
                          ResolveCleanup = resolveCleanup
                          ResolveType =
                            (fun scope ->
                                (DeclarationCompletion.resolveType declarationState bindInitializer) scope substitution)
                          ResolveTypeExpression =
                            (fun scope ->
                                (DeclarationCompletion.resolveTypeExpression declarationState bindInitializer)
                                    scope
                                    substitution)
                          ResolveFunctionExpression =
                            (fun scope ->
                                (DeclarationCompletion.resolveFunctionExpression declarationState bindInitializer)
                                    scope
                                    header.Constraints
                                    substitution)
                          ResolvePartialFunctionExpression =
                            (fun scope ->
                                (DeclarationCompletion.resolvePartialFunctionExpression
                                    declarationState
                                    bindInitializer)
                                    scope
                                    substitution)
                          ResolvePartialOwnedFunctionExpression =
                            (fun scope actualOwner name arguments ->
                                (DeclarationCompletion.findOwnedFunctionCandidates declarationState bindInitializer)
                                    false
                                    actualOwner
                                    name.Text
                                |> Result.bind (fun available ->
                                    available
                                    |> Seq.filter (fun candidate ->
                                        candidate.Name = name.Text
                                        && candidate.OwnerTypeId = Some actualOwner
                                        && not candidate.HasReceiver
                                        && not candidate.GenericParameters.IsEmpty)
                                    |> Seq.toList
                                    |> function
                                        | [ candidate ] ->
                                            (DeclarationCompletion.resolvePartialArguments
                                                declarationState
                                                bindInitializer)
                                                scope
                                                substitution
                                                name
                                                candidate
                                                arguments
                                        | [] ->
                                            Error(
                                                diagnostic
                                                    "SEM039"
                                                    tree
                                                    name.Range
                                                    $"type has no function '{name.Text}'"
                                            )
                                        | _ ->
                                            Error(
                                                diagnostic
                                                    "SEM106"
                                                    tree
                                                    name.Range
                                                    $"generic owner method '{name.Text}' is ambiguous"
                                            )))
                          SpecializeFunction = requestFunctionApplication
                          SpecializePartialFunction =
                            (fun template supplied ->
                                let substitution = supplied |> Map.ofList

                                { template with
                                    OwnerTypeId =
                                        template.OwnerTypeId
                                        |> Option.map (
                                            (DeclarationCompletion.substituteType declarationState bindInitializer)
                                                substitution
                                                Set.empty
                                        )
                                    Constraints =
                                        template.Constraints
                                        |> List.map (fun constraint' ->
                                            { constraint' with
                                                Subject =
                                                    (DeclarationCompletion.substituteType
                                                        declarationState
                                                        bindInitializer)
                                                        substitution
                                                        Set.empty
                                                        constraint'.Subject
                                                Arguments =
                                                    constraint'.Arguments
                                                    |> List.map (
                                                        (DeclarationCompletion.substituteType
                                                            declarationState
                                                            bindInitializer)
                                                            substitution
                                                            Set.empty
                                                    ) })
                                    ParameterTypes =
                                        template.ParameterTypes
                                        |> List.map (
                                            (DeclarationCompletion.substituteType declarationState bindInitializer)
                                                substitution
                                                Set.empty
                                        )
                                    ResultType =
                                        (DeclarationCompletion.substituteType declarationState bindInitializer)
                                            substitution
                                            Set.empty
                                            template.ResultType
                                    FailureType =
                                        template.FailureType
                                        |> Option.map (
                                            (DeclarationCompletion.substituteType declarationState bindInitializer)
                                                substitution
                                                Set.empty
                                        ) })
                          SubstituteInferredType =
                            (fun supplied typeId ->
                                (DeclarationCompletion.substituteType declarationState bindInitializer)
                                    (Map.ofList supplied)
                                    Set.empty
                                    typeId)
                          DischargeCandidates =
                            (fun provider payload ->
                                let methodFor interfaceId =
                                    (InterfaceBinding.drafts declarationState.InterfaceCompletions)
                                    |> Seq.tryFind (fun interface' -> interface'.InterfaceId = interfaceId)
                                    |> Option.bind (InterfaceBinding.nominalDischargeMethod builtins)

                                let local =
                                    (ConformanceDeclarations.drafts declarationState.ConformanceDeclarations)
                                    |> Seq.choose (fun conformance ->
                                        methodFor conformance.Interface.InterfaceId
                                        |> Option.map (fun method' ->
                                            LocalDischargeMethod(conformance.ConformanceId, method'.Name)))

                                let imported =
                                    importedConformances
                                    |> Seq.filter (fun conformance ->
                                        conformance.TargetTypeId = provider
                                        && conformance.InterfaceArguments = [ payload ])
                                    |> Seq.collect (fun conformance ->
                                        match methodFor conformance.InterfaceId with
                                        | Some method' ->
                                            conformance.MethodBindings
                                            |> Seq.choose (fun (slot, target) ->
                                                if slot = method'.FunctionId then
                                                    declarationState.ImportedHeaders
                                                    |> List.tryFind (fun header -> header.FunctionId = target)
                                                    |> Option.map ImportedDischargeMethod
                                                else
                                                    None)
                                        | None -> Seq.empty)

                                Seq.append local imported |> Seq.toList)
                          DirectlyConforms =
                            ((DeclarationCompletion.hasNominalConformance declarationState bindInitializer)
                                header.Constraints)
                          HasDefaultNoop =
                            (fun interfaceId ->
                                (InterfaceBinding.definitions declarationState.InterfaceCompletions)
                                |> Map.tryFind interfaceId
                                |> Option.exists _.DefaultNoop)
                          SetDefaultNoopEvidence = (fun evidence -> declarationState.DefaultNoopEvidence <- evidence)
                          InferFunctionArguments =
                            (fun template explicitArguments priorInferred actualTypes expectedResult ->
                                let genericIds = template.GenericParameters |> List.map _.TypeId |> Set.ofList

                                let tryCallable typeId =
                                    SemanticTypeCatalog.knownCallables declarationState.TypeCatalog
                                    |> Seq.tryPick (fun definition ->
                                        if definition.TypeId = typeId then
                                            match definition.Kind with
                                            | CallableType contract -> Some contract
                                            | _ -> None
                                        else
                                            None)

                                let tryTuple typeId =
                                    SemanticTypeCatalog.knownTuples declarationState.TypeCatalog
                                    |> Seq.tryPick (fun definition ->
                                        if definition.TypeId = typeId then
                                            match definition.Kind with
                                            | TupleType elements -> Some elements
                                            | _ -> None
                                        else
                                            None)

                                let rec infer visiting expected actual =
                                    if genericIds.Contains expected then
                                        [ expected, actual ]
                                    elif Set.contains expected visiting then
                                        []
                                    else
                                        match
                                            tryCallable expected,
                                            tryCallable actual,
                                            tryTuple expected,
                                            tryTuple actual
                                        with
                                        | _, _, Some expectedElements, Some actualElements when
                                            expectedElements.Length = actualElements.Length
                                            ->
                                            List.zip expectedElements actualElements
                                            |> List.collect (fun (nestedExpected, nestedActual) ->
                                                infer (Set.add expected visiting) nestedExpected nestedActual)
                                        | Some expectedCallable, Some actualCallable, _, _ when
                                            (match expectedCallable.Invocation, actualCallable.Invocation with
                                             | Look, Look
                                             | Change, (Look | Change)
                                             | Take, _ -> true
                                             | _ -> false)
                                            && expectedCallable.ParameterModes = actualCallable.ParameterModes
                                            && expectedCallable.ParameterTypes.Length = actualCallable.ParameterTypes.Length
                                            && expectedCallable.FailureType.IsSome = actualCallable.FailureType.IsSome
                                            ->
                                            [ yield!
                                                  List.zip
                                                      expectedCallable.ParameterTypes
                                                      actualCallable.ParameterTypes
                                                  |> List.collect (fun (nestedExpected, nestedActual) ->
                                                      infer (Set.add expected visiting) nestedExpected nestedActual)
                                              yield!
                                                  infer
                                                      (Set.add expected visiting)
                                                      expectedCallable.ResultType
                                                      actualCallable.ResultType
                                              match expectedCallable.FailureType, actualCallable.FailureType with
                                              | Some nestedExpected, Some nestedActual ->
                                                  yield! infer (Set.add expected visiting) nestedExpected nestedActual
                                              | _ -> () ]
                                        | _ ->
                                            match
                                                (DeclarationIndex.applicationsById declarationState.SourceApplications)
                                                    .TryGetValue
                                                    expected,
                                                (DeclarationIndex.applicationsById declarationState.SourceApplications)
                                                    .TryGetValue
                                                    actual
                                            with
                                            | (true,
                                               ({ Template = ParameterTemplate parameter } as expectedApplication)),
                                              (true, actualApplication) when
                                                genericIds.Contains parameter.TypeId
                                                && match parameter.Kind with
                                                   | ConstructorKind arity ->
                                                       arity = expectedApplication.Arguments.Length
                                                       && arity <= actualApplication.Arguments.Length
                                                   | _ -> false
                                                ->
                                                let rec compatible visiting expected actual =
                                                    expected = actual
                                                    || genericIds.Contains expected
                                                    || (not (Set.contains expected visiting)
                                                        && match
                                                            (DeclarationIndex.applicationsById
                                                                declarationState.SourceApplications)
                                                                .TryGetValue
                                                                expected,
                                                            (DeclarationIndex.applicationsById
                                                                declarationState.SourceApplications)
                                                                .TryGetValue
                                                                actual
                                                           with
                                                           | (true, expectedApplication), (true, actualApplication) ->
                                                               (DeclarationCompletion.applicationTemplateId
                                                                   declarationState)
                                                                   expectedApplication.Template = (DeclarationCompletion.applicationTemplateId
                                                                   declarationState)
                                                                   actualApplication.Template
                                                               && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                               && (List.zip
                                                                       expectedApplication.Arguments
                                                                       actualApplication.Arguments
                                                                   |> List.forall
                                                                       (fun (nestedExpected, nestedActual) ->
                                                                           compatible
                                                                               (Set.add expected visiting)
                                                                               nestedExpected
                                                                               nestedActual))
                                                           | _ -> false)

                                                let rec choose count start =
                                                    if count = 0 then
                                                        [ [] ]
                                                    else
                                                        [ for index in
                                                              start .. actualApplication.Arguments.Length - count do
                                                              for rest in choose (count - 1) (index + 1) do
                                                                  yield index :: rest ]

                                                let candidates =
                                                    choose expectedApplication.Arguments.Length 0
                                                    |> List.filter (fun indexes ->
                                                        List.zip
                                                            expectedApplication.Arguments
                                                            (indexes
                                                             |> List.map (fun index ->
                                                                 actualApplication.Arguments[index]))
                                                        |> List.forall (fun (nestedExpected, nestedActual) ->
                                                            compatible Set.empty nestedExpected nestedActual))

                                                match candidates with
                                                | [ indexes ] ->
                                                    let openIndexes = indexes |> Set.ofList

                                                    let constructor =
                                                        (DeclarationCompletion.requestConstructor declarationState)
                                                            ((DeclarationCompletion.applicationTemplateId
                                                                declarationState)
                                                                actualApplication.Template)
                                                            (actualApplication.Arguments
                                                             |> List.mapi (fun index argument ->
                                                                 if openIndexes.Contains index then
                                                                     None
                                                                 else
                                                                     Some argument))

                                                    (parameter.TypeId, constructor)
                                                    :: (List.zip
                                                            expectedApplication.Arguments
                                                            (indexes
                                                             |> List.map (fun index ->
                                                                 actualApplication.Arguments[index]))
                                                        |> List.collect (fun (nestedExpected, nestedActual) ->
                                                            infer
                                                                (Set.add expected visiting)
                                                                nestedExpected
                                                                nestedActual))
                                                | _ -> []
                                            | (true, expectedApplication), (true, actualApplication) when
                                                (DeclarationCompletion.applicationTemplateId declarationState)
                                                    expectedApplication.Template = (DeclarationCompletion.applicationTemplateId
                                                    declarationState)
                                                    actualApplication.Template
                                                && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                ->
                                                List.zip expectedApplication.Arguments actualApplication.Arguments
                                                |> List.collect (fun (nestedExpected, nestedActual) ->
                                                    infer (Set.add expected visiting) nestedExpected nestedActual)
                                            | _ -> []

                                let explicit =
                                    List.zip template.GenericParameters explicitArguments
                                    |> List.choose (fun (parameter, argument) ->
                                        argument |> Option.map (fun argument -> parameter.TypeId, argument))

                                let explicitlyBound = explicit |> List.map fst |> Set.ofList

                                let prior =
                                    List.zip template.GenericParameters priorInferred
                                    |> List.choose (fun (parameter, argument) ->
                                        argument |> Option.map (fun argument -> parameter.TypeId, argument))

                                let inferred =
                                    explicit
                                    @ ((prior
                                        @ (actualTypes
                                           |> List.collect (fun (index, actual) ->
                                               infer Set.empty template.ParameterTypes[index] actual))
                                        @ (expectedResult
                                           |> Option.map (infer Set.empty template.ResultType)
                                           |> Option.defaultValue []))
                                       |> List.filter (fst >> explicitlyBound.Contains >> not))
                                    |> List.groupBy fst

                                let conflict =
                                    inferred
                                    |> List.exists (snd >> List.map snd >> List.distinct >> List.length >> (<) 1)

                                let arguments =
                                    template.GenericParameters
                                    |> List.map (fun parameter ->
                                        inferred
                                        |> List.tryFind (fst >> (=) parameter.TypeId)
                                        |> Option.bind (snd >> List.tryHead)
                                        |> Option.map snd)

                                if conflict then
                                    Error(
                                        diagnostic
                                            "SEM083"
                                            tree
                                            template.Syntax.Range
                                            $"generic function '{template.Name}' requires type arguments"
                                    )
                                else
                                    Ok arguments)
                          ContainsInferenceType =
                            (fun genericIds typeId ->
                                let tryCallable typeId =
                                    SemanticTypeCatalog.knownCallables declarationState.TypeCatalog
                                    |> Seq.tryPick (fun definition ->
                                        if definition.TypeId = typeId then
                                            match definition.Kind with
                                            | CallableType contract -> Some contract
                                            | _ -> None
                                        else
                                            None)

                                let tryTuple typeId =
                                    SemanticTypeCatalog.knownTuples declarationState.TypeCatalog
                                    |> Seq.tryPick (fun definition ->
                                        if definition.TypeId = typeId then
                                            match definition.Kind with
                                            | TupleType elements -> Some elements
                                            | _ -> None
                                        else
                                            None)

                                let rec contains visiting current =
                                    genericIds.Contains current
                                    || (not (Set.contains current visiting)
                                        && match tryCallable current with
                                           | Some contract ->
                                               [ yield! contract.ParameterTypes
                                                 yield contract.ResultType
                                                 yield! contract.FailureType |> Option.toList ]
                                               |> List.exists (contains (Set.add current visiting))
                                           | None ->
                                               match tryTuple current with
                                               | Some elements ->
                                                   elements |> List.exists (contains (Set.add current visiting))
                                               | None ->
                                                   match
                                                       (DeclarationIndex.applicationsById
                                                           declarationState.SourceApplications)
                                                           .TryGetValue
                                                           current
                                                   with
                                                   | true, application ->
                                                       genericIds.Contains(
                                                           (DeclarationCompletion.applicationTemplateId
                                                               declarationState)
                                                               application.Template
                                                       )
                                                       || (application.Arguments
                                                           |> List.exists (contains (Set.add current visiting)))
                                                   | _ -> false)

                                contains Set.empty typeId)
                          ContainsTypeIdentity =
                            (DeclarationCompletion.containsCompletedType declarationState bindInitializer)
                          IsResultApplication =
                            (fun typeId ->
                                match
                                    (DeclarationIndex.applicationsById declarationState.SourceApplications).TryGetValue
                                        typeId
                                with
                                | true, application ->
                                    match application.Template with
                                    | BuiltinTemplate _ -> false
                                    | ParameterTemplate _
                                    | AssociatedTemplate _ -> false
                                    | DeclaredTemplate applicationTemplate ->
                                        match
                                            TypeDefinitions.tryTemplate
                                                declarationState.TypeDefinitions
                                                applicationTemplate
                                        with
                                        | true, template when
                                            Map.tryFind ResultType authenticatedTypes = Some applicationTemplate
                                            && ((DeclarationIndex.templatesById declarationState.SourceTemplates)[applicationTemplate])
                                                .Parameters.Length = 2
                                            && template.Kind = UnionType
                                            && template.Fields.IsEmpty
                                            ->
                                            match template.Cases with
                                            | [ ok; error ] ->
                                                ok.Fields.Length = 1
                                                && error.Fields.Length = 1
                                                && ok.Fields.Head.Type = ((DeclarationIndex.templatesById
                                                    declarationState.SourceTemplates)[applicationTemplate])
                                                    .Parameters[0]
                                                    .TypeId
                                                && error.Fields.Head.Type = ((DeclarationIndex.templatesById
                                                    declarationState.SourceTemplates)[applicationTemplate])
                                                    .Parameters[1]
                                                    .TypeId
                                            | _ -> false
                                        | _ -> false
                                | _ -> false)
                          ResolveInterfaceMethod = resolveInterfaceMethod
                          ResolveFailureConversion = resolveFailureConversion
                          IsOpaqueReturn = DeclarationContracts.hasOpaque declarationState.BoundaryContracts
                          BindOpaqueReturn =
                            (fun opaqueType value ->
                                let draft =
                                    DeclarationContracts.opaque declarationState.BoundaryContracts opaqueType

                                match draft.ImplementerTypeId with
                                | Some implementer when implementer <> value.Type ->
                                    Error(
                                        diagnostic
                                            "SEM185"
                                            tree
                                            value.Origin
                                            "opaque return paths select different concrete implementers"
                                    )
                                | _ ->
                                    let conforms =
                                        (ConformanceDeclarations.drafts declarationState.ConformanceDeclarations)
                                        |> Seq.exists (fun conformance ->
                                            conformance.TargetTypeId = value.Type
                                            && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                                            && conformance.InterfaceArguments = draft.InterfaceArguments)
                                        || (importedConformances
                                            |> List.exists (fun conformance ->
                                                conformance.TargetTypeId = value.Type
                                                && conformance.InterfaceId = draft.Interface.InterfaceId
                                                && conformance.InterfaceArguments = draft.InterfaceArguments))

                                    if not conforms then
                                        Error(
                                            diagnostic
                                                "SEM184"
                                                tree
                                                value.Origin
                                                "opaque return implementer lacks the required nominal conformance"
                                        )
                                    else
                                        (DeclarationCompletion.findDefinition declarationState bindInitializer)
                                            value.Type
                                        |> Result.mapError (function
                                            | problem :: _ -> problem
                                            | [] -> invalidOp "type completion omitted its diagnostic")
                                        |> Result.bind (fun definition ->
                                            if
                                                (DeclarationCompletion.isMustDrop declarationState bindInitializer)
                                                    Set.empty
                                                    value.Type
                                                || (definition
                                                    |> Option.exists (fun definition ->
                                                        match definition.Kind with
                                                        | BoxType _
                                                        | ListType _ -> true
                                                        | _ -> false))
                                            then
                                                Error(
                                                    diagnostic
                                                        "SEM189"
                                                        tree
                                                        value.Origin
                                                        "opaque return cannot erase a resource ownership obligation"
                                                )
                                            else
                                                DeclarationContracts.selectOpaqueImplementer
                                                    declarationState.BoundaryContracts
                                                    opaqueType
                                                    value.Type

                                                Ok
                                                    { Kind = BoundOpaquePack(value.Type, value)
                                                      Type = opaqueType
                                                      Origin = value.Origin }))
                          BindErasedArgument =
                            (fun erasedType value ->
                                let draft =
                                    DeclarationContracts.erased declarationState.BoundaryContracts erasedType

                                let conforms =
                                    (ConformanceDeclarations.drafts declarationState.ConformanceDeclarations)
                                    |> Seq.exists (fun conformance ->
                                        conformance.TargetTypeId = value.Type
                                        && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                                        && conformance.InterfaceArguments = draft.InterfaceArguments)

                                if not conforms then
                                    Error(
                                        diagnostic
                                            "SEM195"
                                            tree
                                            value.Origin
                                            "erased argument lacks the required nominal conformance"
                                    )
                                else
                                    Ok
                                        { Kind = BoundErasedPack(value.Type, draft.Interface.InterfaceId, value)
                                          Type = erasedType
                                          Origin = value.Origin })
                          RequestBuiltinApplication =
                            (fun builtin payload ->
                                (DeclarationCompletion.requestApplicationCore declarationState bindInitializer)
                                    (BuiltinTemplate builtin)
                                    [ payload ])
                          RequestNamedApplication =
                            (fun name payload ->
                                Map.tryFind name compilerHeadersByName
                                |> Option.filter (fun template -> template.Parameters.Length = 1)
                                |> Option.map (fun template ->
                                    (DeclarationCompletion.requestApplication declarationState bindInitializer)
                                        template
                                        [ payload ]))
                          RequestAuthenticatedApplication =
                            (fun identity payload ->
                                Map.tryFind identity authenticatedTypes
                                |> Option.bind (fun templateType ->
                                    declarationState.Names.HeadersByName
                                    |> Map.values
                                    |> Seq.tryFind (fun template ->
                                        template.TypeId = templateType && template.Parameters.Length = 1)
                                    |> Option.map (fun template ->
                                        (DeclarationCompletion.requestApplication declarationState bindInitializer)
                                            template
                                            [ payload ])))
                          RequestNamedGenericApplication =
                            (fun name arguments ->
                                Map.tryFind name compilerHeadersByName
                                |> Option.filter (fun template -> template.Parameters.Length = arguments.Length)
                                |> Option.map (fun template ->
                                    (DeclarationCompletion.requestApplication declarationState bindInitializer)
                                        template
                                        arguments))
                          RequestRejectedApplication =
                            (fun payload error ->
                                Map.tryFind RejectedType authenticatedTypes
                                |> Option.bind (fun templateType ->
                                    declarationState.Names.HeadersByName
                                    |> Map.values
                                    |> Seq.tryFind (fun template -> template.TypeId = templateType))
                                |> Option.filter (fun template ->
                                    template.Parameters.Length = 2
                                    && (match
                                            (DeclarationCompletion.findDefinition declarationState bindInitializer)
                                                template.TypeId
                                        with
                                        | Ok(Some definition) ->
                                            definition.Kind = StructType
                                            && definition.Fields.Length = 2
                                            && definition.Fields[0].Name = "Value"
                                            && definition.Fields[1].Name = "Error"
                                        | Error problems ->
                                            errors.AddRange problems
                                            false
                                        | _ -> false))
                                |> Option.bind (fun template ->
                                    let typeId =
                                        (DeclarationCompletion.requestApplication declarationState bindInitializer)
                                            template
                                            [ payload; error ]

                                    match
                                        (DeclarationCompletion.findDefinition declarationState bindInitializer) typeId
                                    with
                                    | Ok(Some definition) when definition.Fields.Length = 2 ->
                                        Some(typeId, definition.Fields[0].FieldId, definition.Fields[1].FieldId)
                                    | Error problems ->
                                        errors.AddRange problems
                                        None
                                    | _ -> None))
                          ResolveBuiltinApplication =
                            (fun typeId ->
                                match
                                    (DeclarationIndex.applicationsById declarationState.SourceApplications).TryGetValue
                                        typeId
                                with
                                | true, application ->
                                    match application.Template with
                                    | ParameterTemplate _
                                    | AssociatedTemplate _ -> None
                                    | BuiltinTemplate BuiltinBox -> Some(BoxType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinView -> Some(ViewType application.Arguments.Head, false)
                                    | BuiltinTemplate BuiltinMutView ->
                                        Some(MutViewType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinSpan -> Some(SpanType application.Arguments.Head, false)
                                    | BuiltinTemplate BuiltinMutableSpan ->
                                        Some(MutableSpanType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinList -> Some(ListType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinSmallListIterator ->
                                        Some(SmallListIteratorType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinOwnedArray ->
                                        Some(OwnedArrayType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinShared ->
                                        Some(SharedType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinWeak -> Some(WeakType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinAtomic ->
                                        Some(AtomicType application.Arguments.Head, true)
                                    | BuiltinTemplate BuiltinPtr ->
                                        Some(RawPointerType(ReadPointer, application.Arguments.Head), false)
                                    | BuiltinTemplate BuiltinMutPtr ->
                                        Some(RawPointerType(MutablePointer, application.Arguments.Head), false)
                                    | BuiltinTemplate BuiltinNullablePtr ->
                                        Some(RawPointerType(NullableReadPointer, application.Arguments.Head), false)
                                    | BuiltinTemplate BuiltinNullableMutPtr ->
                                        Some(RawPointerType(NullableMutablePointer, application.Arguments.Head), false)
                                    | BuiltinTemplate BuiltinOut ->
                                        Some(RawPointerType(OutValue, application.Arguments.Head), true)
                                    | BuiltinTemplate BuiltinOutPtr ->
                                        Some(RawPointerType(OutPointer, application.Arguments.Head), true)
                                    | BuiltinTemplate BuiltinUninit ->
                                        Some(RawPointerType(Uninitialized, application.Arguments.Head), true)
                                    | BuiltinTemplate BuiltinSmallList ->
                                        (SemanticTypeCatalog.fixedArrays declarationState.TypeCatalog)
                                        |> Seq.tryFind (fun array -> array.TypeId = application.Arguments[1])
                                        |> Option.map (fun storage ->
                                            SmallListType(application.Arguments[0], storage.TypeId, storage.Length),
                                            true)
                                    | DeclaredTemplate _ -> None
                                | _ -> None)
                          TryFixedArray =
                            (fun typeId ->
                                (SemanticTypeCatalog.fixedArrays declarationState.TypeCatalog)
                                |> Seq.tryFind (fun array -> array.TypeId = typeId))
                          CrossingFacts = (DeclarationCompletion.crossingFacts declarationState bindInitializer)
                          RequestFixedArray = (DeclarationCompletion.requestFixedArray declarationState)
                          RequestFixedArrayIterator =
                            (fun payload storage ->
                                let smallList =
                                    (DeclarationCompletion.requestApplicationCore declarationState bindInitializer)
                                        (BuiltinTemplate BuiltinSmallList)
                                        [ payload; storage ]

                                DeclarationCompletion.materializeApplication
                                    declarationState
                                    bindInitializer
                                    ((DeclarationIndex.applicationsById declarationState.SourceApplications)[smallList])

                                let iterator =
                                    (DeclarationCompletion.requestApplicationCore declarationState bindInitializer)
                                        (BuiltinTemplate BuiltinSmallListIterator)
                                        [ smallList ]

                                DeclarationCompletion.materializeApplication
                                    declarationState
                                    bindInitializer
                                    ((DeclarationIndex.applicationsById declarationState.SourceApplications)[iterator])

                                iterator)
                          AllocateGenerativeDomain =
                            (fun () ->
                                let typeId, next = SemanticContext.addType declarationState.Context
                                declarationState.Context <- next
                                typeId)
                          AllocateFunctionBody =
                            (fun () ->
                                let functionId, next = SemanticContext.addFunction declarationState.Context
                                declarationState.Context <- next
                                let bodyId, next = SemanticContext.addBody declarationState.Context
                                declarationState.Context <- next
                                functionId, bodyId)
                          AllocateClosureEnvironment =
                            (fun origin enclosingParameters captures ->
                                let environmentParameters =
                                    enclosingParameters
                                    |> List.filter (fun parameter ->
                                        captures
                                        |> List.exists (fun (_, captureType, _) ->
                                            (DeclarationCompletion.containsCompletedType
                                                declarationState
                                                bindInitializer)
                                                parameter.TypeId
                                                captureType))

                                let typeId, next = SemanticContext.addType declarationState.Context
                                declarationState.Context <- next

                                let templateParameters =
                                    environmentParameters
                                    |> List.map (fun parameter ->
                                        let parameterTypeId, next = SemanticContext.addType declarationState.Context

                                        declarationState.Context <- next

                                        let templateParameter =
                                            { parameter with
                                                TypeId = parameterTypeId }

                                        SemanticTypeCatalog.registerParameter
                                            declarationState.TypeCatalog
                                            templateParameter

                                        templateParameter)

                                let parameterSubstitution =
                                    List.zip environmentParameters templateParameters
                                    |> List.map (fun (argument, parameter) -> argument.TypeId, parameter.TypeId)
                                    |> Map.ofList

                                let fields =
                                    captures
                                    |> List.mapi (fun index (_, captureType, captureOrigin) ->
                                        let fieldId, next = SemanticContext.addField declarationState.Context
                                        declarationState.Context <- next

                                        { FieldId = fieldId
                                          Name = $"capture{index}"
                                          Type =
                                            if Map.isEmpty parameterSubstitution then
                                                captureType
                                            else
                                                (DeclarationCompletion.substituteType declarationState bindInitializer)
                                                    parameterSubstitution
                                                    Set.empty
                                                    captureType
                                          Origin = captureOrigin })

                                let definition =
                                    { TypeId = typeId
                                      Name = $"Closure{TypeId.value typeId}"
                                      Exported = false
                                      Kind = StructType
                                      Representation = None
                                      MoveOnlyRoot = true
                                      MustDropRoot = false
                                      NoSendRoot = false
                                      NoSuspendRoot = false
                                      Fields = fields
                                      Cases = []
                                      Origin = origin }

                                if environmentParameters.IsEmpty then
                                    declarationState.SyntheticTypes.Add definition
                                    typeId, (fields |> List.map _.FieldId)
                                else
                                    let templateHeader: TypeHeader =
                                        { Syntax =
                                            { Attributes = []
                                              ExportKeyword = None
                                              Kind = StructDeclaration
                                              Name = None
                                              GenericParameters = []
                                              Representation = None
                                              Fields = []
                                              Cases = []
                                              Constants = []
                                              Methods = []
                                              Range = origin }
                                          TypeId = typeId
                                          Name = definition.Name
                                          Parameters = templateParameters }

                                    DeclarationIndex.registerGeneratedTemplate
                                        declarationState.SourceTemplates
                                        declarationState.TypeCatalog
                                        templateHeader

                                    TypeDefinitions.registerTemplate declarationState.TypeDefinitions typeId definition

                                    syntheticTypeTemplates.Add
                                        { Definition = definition
                                          Parameters = templateParameters }

                                    let applicationTypeId =
                                        (DeclarationCompletion.requestApplicationCore declarationState bindInitializer)
                                            (DeclaredTemplate templateHeader.TypeId)
                                            (environmentParameters |> List.map _.TypeId)

                                    let application =
                                        (DeclarationIndex.applicationsById declarationState.SourceApplications)[applicationTypeId]

                                    (DeclarationCompletion.materializeApplication declarationState bindInitializer)
                                        application

                                    applicationTypeId, (application.FieldIds |> List.map snd)) }

                    let run =
                        match header.CompilerPrimitive, header.ConcurrencyPrimitive, header.Syntax.DeclarationOnly with
                        | Some ProcessArgumentCount, None, true
                        | Some ProcessArgument, None, true
                        | None, Some RetainedCallbackStart, true
                        | None, Some RetainedCallbackFinish, true
                        | None, Some StructuredCallbackScope, true
                        | None, Some StructuredChildStart, true ->
                            let context = declarationState.Context

                            fun () ->
                                bindPrimitiveBody tree context header
                                |> Result.map (fun (function', thunks, next) ->
                                    FunctionBodyBinding function', thunks, next)
                        | _ ->
                            let services = createBodyServices ()

                            prepareBodyBinding
                                services
                                declarationState.Context
                                header
                                (initializer
                                 |> Option.map (fun (value, expected, _, scope) -> value, expected, scope))

                    fun () ->
                        let bound = run ()

                        if errors.Count = firstProblem then
                            bound
                        else
                            let problems = errors |> Seq.skip firstProblem |> Seq.toList
                            errors.RemoveRange(firstProblem, errors.Count - firstProblem)

                            match bound with
                            | Ok _ -> Error problems
                            | Error bodyProblems -> Error(bodyProblems @ problems)


                let resolveLocalAlias =
                    DeclarationCompletion.resolveLocalAlias declarationState bindInitializer

                let requestApplication =
                    DeclarationCompletion.requestApplication declarationState bindInitializer

                let requestApplicationCore =
                    DeclarationCompletion.requestApplicationCore declarationState bindInitializer

                let resolveType = DeclarationCompletion.resolveType declarationState bindInitializer

                let completeNominal =
                    DeclarationCompletion.completeNominal declarationState bindInitializer

                let completeInterface =
                    DeclarationCompletion.completeInterface declarationState bindInitializer

                let withAssociatedTypes =
                    DeclarationCompletion.withAssociatedTypes declarationState bindInitializer

                let completeSignature =
                    DeclarationCompletion.completeSignature declarationState bindInitializer

                let substituteType =
                    DeclarationCompletion.substituteType declarationState bindInitializer

                let materializeApplication =
                    DeclarationCompletion.materializeApplication declarationState bindInitializer

                let isMustDrop = DeclarationCompletion.isMustDrop declarationState bindInitializer

                let requireFfiValue =
                    DeclarationCompletion.requireFfiValue declarationState bindInitializer

                let completeExtern =
                    DeclarationCompletion.completeExtern declarationState bindInitializer

                let tryDeclarationDefinition =
                    DeclarationCompletion.tryDeclarationDefinition declarationState bindInitializer

                let tryObligationDefinition =
                    DeclarationCompletion.tryObligationDefinition declarationState bindInitializer

                let validateCleanupGroup =
                    DeclarationCompletion.validateCleanupGroup declarationState bindInitializer

                let completeCollectionCleanup =
                    DeclarationCompletion.completeCollectionCleanup declarationState bindInitializer

                let inferOwnerArguments =
                    DeclarationCompletion.inferOwnerArguments declarationState bindInitializer

                let appliedHeader =
                    DeclarationCompletion.appliedHeader declarationState bindInitializer

                let requestInterfaceFunctionApplication =
                    DeclarationCompletion.requestInterfaceFunctionApplication declarationState bindInitializer

                let expandInterfaceConstraints =
                    DeclarationCompletion.expandInterfaceConstraints declarationState bindInitializer

                let conformancePrerequisitesSatisfied =
                    DeclarationCompletion.conformancePrerequisitesSatisfied declarationState bindInitializer

                let hasNominalConformance =
                    DeclarationCompletion.hasNominalConformance declarationState bindInitializer

                let requestFunctionApplicationWithConstraints =
                    DeclarationCompletion.requestFunctionApplicationWithConstraints declarationState bindInitializer

                let requestFunctionApplication =
                    DeclarationCompletion.requestFunctionApplication declarationState bindInitializer

                let completeConformance =
                    DeclarationCompletion.completeConformance declarationState bindInitializer

                let resolveConstant =
                    DeclarationCompletion.resolveConstant declarationState bindInitializer

                let applicationTemplateId =
                    DeclarationCompletion.applicationTemplateId declarationState

                let bindConstantInitializer =
                    DeclarationCompletion.bindConstantInitializer declarationState bindInitializer

                let localAliases =
                    uniqueAliasHeaders
                    |> List.choose (fun alias ->
                        match resolveLocalAlias alias with
                        | Ok value -> Some value
                        | Error problem ->
                            errors.Add problem
                            None)

                let allDefinitions =
                    uniqueHeaders
                    |> List.choose (fun header ->
                        match completeNominal header with
                        | Ok definition -> Some(header, definition)
                        | Error problems ->
                            errors.AddRange problems
                            None)

                let ordinaryTypes =
                    (importedTypes
                     |> List.filter (fun definition ->
                         importedTypeTemplates
                         |> List.exists (fun template -> template.Definition.TypeId = definition.TypeId)
                         |> not))
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then Some definition else None))

                let templates =
                    importedTypeTemplates
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then
                               None
                           else
                               Some
                                   { Definition = definition
                                     Parameters = header.Parameters }))

                for header in uniqueInterfaceHeaders do
                    match completeInterface header with
                    | Ok _ -> ()
                    | Error problems -> errors.AddRange problems

                if errors.Count > 0 then
                    Error(errors |> Seq.toList)
                else
                    let associatedSlots =
                        (InterfaceBinding.drafts interfaceCompletions)
                        |> Seq.collect (fun interface' ->
                            interface'.AssociatedTypes
                            |> List.map (fun (name, slot, _) -> slot, (interface', name)))
                        |> Map.ofSeq

                    let resolveClosedType syntax = resolveType Map.empty Map.empty syntax


                    for declaration in functionDeclarations do
                        match completeSignature declaration with
                        | Ok header -> headers.Add header
                        | Error problems -> errors.AddRange problems

                    if not rawFfiAuthorized then
                        importedFunctions
                        |> List.filter _.Ffi.IsSome
                        |> List.iter (fun imported ->
                            errors.Add(
                                diagnostic
                                    "SEM236"
                                    tree
                                    (TextRange.create 0 0)
                                    $"import of raw FFI function '{imported.Name}' requires authenticated RawFfi authority"
                            ))

                    for KeyValue(name, _) in importedFunctionHeadersByName do
                        if functionDeclarationsByName.ContainsKey name then
                            errors.Add(
                                diagnostic
                                    "SEM188"
                                    tree
                                    (TextRange.create 0 0)
                                    $"imported function '{name}' conflicts with a local declaration"
                            )

                    for application in importedApplications do
                        match
                            importedTemplateHeaders
                            |> List.tryFind (fun template -> template.FunctionId = application.TemplateFunctionId)
                        with
                        | Some template ->
                            FunctionApplications.addDraft
                                functionApplicationState
                                { FunctionId = application.FunctionId
                                  BodyId = application.BodyId
                                  Template = template
                                  Arguments = application.Arguments
                                  GenerativeDomain = application.GenerativeDomain
                                  LocalIds = application.LocalIds }

                            FunctionApplications.addHeader
                                functionApplicationState
                                (template.FunctionId, application.Arguments)
                                (appliedHeader template application.Arguments application.FunctionId application.BodyId)
                        | None -> FunctionApplications.addInterface functionApplicationState application

                    for syntax in tree.Conformances do
                        match completeConformance syntax with
                        | Ok _ -> ()
                        | Error problems -> errors.AddRange problems

                    errors.AddRange(
                        ConformanceDeclarations.validateParents
                            conformanceDeclarations
                            normalization
                            typeCatalog
                            importedConformances
                            tree
                    )

                    let resolveAssociatedTypes
                        (conformance: ConformanceDraft)
                        iteratorRoles
                        inferredIteratorItem
                        inferredIteratorError
                        =
                        let interface' =
                            (InterfaceBinding.definitions interfaceCompletions).[conformance.Interface.InterfaceId]

                        let mutable substitution =
                            List.zip interface'.Parameters conformance.InterfaceArguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                        let mutable nameSubstitution =
                            conformance.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                            |> Map.ofList
                            |> Map.add "Self" conformance.TargetTypeId
                            |> fun names -> withAssociatedTypes names conformance.Constraints

                        let suppliedTypes =
                            conformance.Syntax.AssociatedTypes
                            |> List.filter (_.ConstructorArity >> (=) 0)
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        let associatedTypes = ResizeArray<string * TypeId>()

                        let unresolvedSlots =
                            interface'.AssociatedTypes |> List.map (fun (_, slot, _) -> slot) |> Set.ofList

                        let containsUnresolvedAssociated root =
                            let pending = Stack<TypeId>([ root ])
                            let seen = HashSet<TypeId>()
                            let mutable found = false

                            while pending.Count > 0 && not found do
                                let current = pending.Pop()

                                if unresolvedSlots.Contains current then
                                    found <- true
                                elif seen.Add current then
                                    let children =
                                        match applicationsById.TryGetValue current with
                                        | true, application -> application.Arguments
                                        | _ ->
                                            match fixedArrays |> Seq.tryFind (fun array -> array.TypeId = current) with
                                            | Some array -> [ array.ElementTypeId ]
                                            | None ->
                                                match tryObligationDefinition current with
                                                | Some definition ->
                                                    match definition.Kind with
                                                    | TupleType elements -> elements
                                                    | CallableType contract ->
                                                        contract.ParameterTypes
                                                        @ [ contract.ResultType ]
                                                        @ (contract.FailureType |> Option.toList)
                                                    | OpaqueType representation -> [ representation ]
                                                    | _ ->
                                                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                                        |> List.map _.Type
                                                | None -> []

                                    children |> List.iter pending.Push

                            found

                        for name, associatedTypeId, defaultType in interface'.AssociatedTypes do
                            let selected =
                                match suppliedTypes |> List.tryFind (fst >> (=) name) with
                                | Some(_, item) ->
                                    match resolveType Map.empty nameSubstitution item.Value with
                                    | Ok typeId ->
                                        let inferred =
                                            match iteratorRoles with
                                            | Some(itemName, _, _, _) when name = itemName -> inferredIteratorItem
                                            | Some(_, errorName, _, _) when name = errorName -> inferredIteratorError
                                            | _ -> None

                                        if inferred = Some typeId then
                                            canonicalFixCandidates.Add(
                                                { Id = "CAN008"
                                                  Range = item.Range
                                                  Replacement = ""
                                                  Message = $"Iterator {name} is uniquely inferred from Next"
                                                  Facts =
                                                    [ "proof", "sealed-iterator-inference"; "associated-item", name ] }
                                            )

                                        Some typeId
                                    | Error problem ->
                                        errors.Add problem
                                        None
                                | None when iteratorRoles |> Option.exists (fun (itemName, _, _, _) -> name = itemName) ->
                                    match inferredIteratorItem with
                                    | Some itemType -> Some itemType
                                    | None ->
                                        match defaultType with
                                        | Some typeId -> Some(substituteType substitution Set.empty typeId)
                                        | None ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM096"
                                                    tree
                                                    conformance.Syntax.Range
                                                    $"conformance must define associated type '{name}'"
                                            )

                                            None
                                | None when
                                    iteratorRoles |> Option.exists (fun (_, errorName, _, _) -> name = errorName)
                                    ->
                                    match inferredIteratorError with
                                    | Some failureType -> Some failureType
                                    | None ->
                                        match defaultType with
                                        | Some typeId -> Some(substituteType substitution Set.empty typeId)
                                        | None ->
                                            Map.tryFind
                                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Never)
                                                knownTypes
                                | None ->
                                    match defaultType with
                                    | Some typeId -> Some(substituteType substitution Set.empty typeId)
                                    | None ->
                                        errors.Add(
                                            diagnostic
                                                "SEM096"
                                                tree
                                                conformance.Syntax.Range
                                                $"conformance must define associated type '{name}'"
                                        )

                                        None

                            selected
                            |> Option.iter (fun typeId ->
                                if containsUnresolvedAssociated typeId then
                                    errors.Add(
                                        diagnostic
                                            "SEM103"
                                            tree
                                            conformance.Syntax.Range
                                            $"associated type '{interface'.Name}.{name}' contains a recursive or unresolved projection"
                                    )
                                else
                                    associatedTypes.Add(name, typeId)
                                    substitution <- Map.add associatedTypeId typeId substitution
                                    nameSubstitution <- Map.add $"Self.{name}" typeId nameSubstitution)

                        associatedTypes |> Seq.toList

                    let resolvedAssociatedTypes = Dictionary<ConformanceId, (string * TypeId) list>()

                    for conformance in (ConformanceDeclarations.drafts conformanceDeclarations) do
                        if
                            Map.tryFind IteratorProtocol authenticatedProtocols
                            <> Some conformance.Interface.InterfaceId
                        then
                            let types = resolveAssociatedTypes conformance None None None
                            resolvedAssociatedTypes[conformance.ConformanceId] <- types
                            TypeNormalization.completeAssociatedTypes normalization conformance.ConformanceId types

                    TypeNormalization.enableAssociatedSelection normalization

                    match
                        Map.tryFind RejectedType authenticatedTypes
                        |> Option.bind (fun typeId ->
                            headersByName |> Map.values |> Seq.tryFind (_.TypeId >> (=) typeId))
                    with
                    | Some rejected when
                        rejected.Parameters.Length = 2
                        && (match TypeDefinitions.tryTemplate typeDefinitions rejected.TypeId with
                            | true, definition ->
                                definition.Kind = StructType
                                && definition.Fields.Length = 2
                                && definition.Fields[0].Name = "Value"
                                && definition.Fields[1].Name = "Error"
                            | _ -> false)
                        ->
                        applications
                        |> Seq.choose (fun application ->
                            match application.Template with
                            | BuiltinTemplate BuiltinList -> Some application.Arguments.Head
                            | _ -> None)
                        |> Seq.distinct
                        |> Seq.toList
                        |> List.iter (fun payload ->
                            requestApplication rejected [ payload; builtins.AllocError ] |> ignore)
                    | _ -> ()

                    match
                        (Map.tryFind RejectedType authenticatedTypes
                         |> Option.bind (fun typeId ->
                             headersByName |> Map.values |> Seq.tryFind (_.TypeId >> (=) typeId))),
                        Map.tryFind CapacityErrorType authenticatedTypes
                    with
                    | Some rejected, Some capacityError when
                        rejected.Parameters.Length = 2
                        && (match TypeDefinitions.tryTemplate typeDefinitions rejected.TypeId with
                            | true, definition ->
                                definition.Kind = StructType
                                && definition.Fields.Length = 2
                                && definition.Fields[0].Name = "Value"
                                && definition.Fields[1].Name = "Error"
                            | _ -> false)
                        ->
                        applications
                        |> Seq.choose (fun application ->
                            match application.Template with
                            | BuiltinTemplate BuiltinSmallList -> Some application.Arguments.Head
                            | _ -> None)
                        |> Seq.distinct
                        |> Seq.toList
                        |> List.iter (fun payload -> requestApplication rejected [ payload; capacityError ] |> ignore)
                    | _ -> ()

                    applications
                    |> Seq.choose (fun application ->
                        match application.Template with
                        | BuiltinTemplate BuiltinSmallList -> Some application.TypeId
                        | _ -> None)
                    |> Seq.toList
                    |> List.iter (fun smallList ->
                        requestApplicationCore (BuiltinTemplate BuiltinSmallListIterator) [ smallList ]
                        |> ignore)

                    applications
                    |> Seq.choose (fun application ->
                        match application.Template with
                        | BuiltinTemplate BuiltinShared -> Some application.Arguments.Head
                        | _ -> None)
                    |> Seq.toList
                    |> List.iter (fun payload ->
                        requestApplicationCore (BuiltinTemplate BuiltinWeak) [ payload ] |> ignore)


                    let mutable applicationIndex = 0

                    while applicationIndex < applications.Count do
                        materializeApplication applications[applicationIndex]
                        applicationIndex <- applicationIndex + 1

                    let erasedDefinitions =
                        (DeclarationContracts.erasedDrafts boundaryContracts)
                        |> Seq.map DeclarationContracts.definitionForErased
                        |> Seq.toList

                    let definitionsById =
                        Seq.concat
                            [ ordinaryTypes :> seq<_>
                              erasedDefinitions
                              TypeDefinitions.templates typeDefinitions
                              (TypeDefinitions.applications applicationDefinitions)
                              callableTypes
                              tupleTypes ]
                        |> Seq.map (fun definition -> definition.TypeId, definition)
                        |> Map.ofSeq

                    let generativeFacts =
                        TypeDefinitions.generativeFacts
                            definitionsById
                            callableTypes
                            tupleTypes
                            applicationsById
                            fixedArrays

                    let isDispositionCopy =
                        OwnershipObligations.isDispositionCopy
                            (TypeDefinitions.dispositionCopyBuiltin builtins)
                            (TypeDefinitions.dispositionCopyShape definitionsById fixedArrays)

                    for definition in (TypeDefinitions.applications applicationDefinitions) |> Seq.toList do
                        completeCollectionCleanup definition

                    for header in typeHeaders do
                        errors.AddRange(DeclarationContracts.typeAttributeProblems tree header)

                        if header.Syntax.Kind = ViewStructDeclaration && isMustDrop Set.empty header.TypeId then
                            errors.Add(
                                diagnostic
                                    "SEM158"
                                    tree
                                    header.Syntax.Range
                                    "view types cannot carry MustDrop ownership"
                            )

                    for header in headers do
                        errors.AddRange(DeclarationContracts.functionAttributeProblems tree header)

                        errors.AddRange(
                            DeclarationContracts.generativeProblems
                                tree
                                generativeFacts
                                definitionsById
                                callableTypes
                                tupleTypes
                                header
                        )

                        errors.AddRange(DeclarationContracts.executionProblems tree header)

                        match DeclarationContracts.trustedContract tree builtins definitionsById header with
                        | Error problem -> errors.Add problem
                        | Ok None -> ()
                        | Ok(Some reason) ->
                            let declaration =
                                match header.OwnerTypeId with
                                | Some owner ->
                                    typeHeaders
                                    |> Seq.tryFind (fun type' ->
                                        type'.TypeId = owner
                                        || (match applicationsById.TryGetValue owner with
                                            | true, { Template = DeclaredTemplate application } ->
                                                application = type'.TypeId
                                            | _ -> false))
                                    |> Option.map (fun owner ->
                                        Ffi.trustedMemberKey rawFfiPackage moduleName owner.Name header.Name)
                                    |> Option.defaultValue ""
                                | None -> Ffi.trustedFunctionKey rawFfiPackage moduleName header.Name

                            unsafeOperations.Add
                                { Category = TrustedIntrinsic
                                  Reason = reason
                                  EnclosingDeclaration = header.Name
                                  Authority =
                                    trustedAuthority |> Option.bind (Ffi.trustedEvidence rawFfiPackage declaration)
                                  Origin = header.Syntax.Range }

                    let cleanupGroups =
                        headers |> Seq.filter _.IsCleanup |> Seq.groupBy _.OwnerTypeId |> Seq.toList

                    for owner, values in cleanupGroups do
                        match validateCleanupGroup owner (values |> Seq.toList) with
                        | Ok() -> ()
                        | Error problems -> errors.AddRange problems

                    let declaredCleanupByType =
                        DeclarationContracts.declaredCleanups builtins.Unit cleanupGroups

                    let declaredCleanupByTemplate =
                        DeclarationContracts.declaredCleanupTemplates applicationsById declaredCleanupByType

                    let cleanupByType =
                        applications
                        |> Seq.choose (fun application ->
                            match
                                DeclarationContracts.tryDeclaredCleanupApplication
                                    declaredCleanupByType
                                    declaredCleanupByTemplate
                                    application
                            with
                            | None -> None
                            | Some cleanup ->
                                match requestFunctionApplication cleanup application.Arguments with
                                | Ok target -> Some(application.TypeId, target)
                                | Error problem ->
                                    errors.Add problem
                                    None)
                        |> Map.ofSeq
                        |> Map.fold (fun state typeId cleanup -> Map.add typeId cleanup state) declaredCleanupByType

                    let importedCleanupGroups, importedCleanupProblems =
                        DeclarationContracts.importedCleanupGroups tree importedHeaders importedTemplateHeaders

                    errors.AddRange importedCleanupProblems

                    let cleanupByType =
                        DeclarationContracts.mergeImportedCleanups importedCleanupGroups cleanupByType

                    let importedCleanupByTemplate =
                        DeclarationContracts.importedCleanupTemplates applicationsById importedCleanupGroups

                    let cleanupByType =
                        applications
                        |> Seq.toList
                        |> Seq.choose (fun application ->
                            DeclarationContracts.tryImportedCleanupApplication importedCleanupByTemplate application
                            |> Option.bind (fun cleanup ->
                                match requestFunctionApplication cleanup application.Arguments with
                                | Ok target -> Some(application.TypeId, target)
                                | Error problem ->
                                    errors.Add problem
                                    None))
                        |> Seq.fold (fun state (owner, cleanup) -> Map.add owner cleanup state) cleanupByType

                    let cleanupByType =
                        collectionCleanupHeaders
                        |> Seq.fold (fun state cleanup -> Map.add cleanup.OwnerTypeId.Value cleanup state) cleanupByType

                    DeclarationContracts.publishCleanups completedCleanupHeaders cleanupByType

                    errors.AddRange(DeclarationIndex.duplicateFunctionProblems tree headers)

                    let valueCycles = TypeDefinitions.valueLayoutCycles definitionsById

                    for definition in Seq.append ordinaryTypes (TypeDefinitions.applications applicationDefinitions) do
                        errors.AddRange(
                            TypeDefinitions.storageProblems tree builtins applicationsById valueCycles definition
                        )

                    for header in headers do
                        errors.AddRange(
                            TypeDefinitions.headerStorageProblems tree builtins definitionsById applicationsById header
                        )

                    let genericParameterIds =
                        (uniqueHeaders |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (importedTypeTemplates |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (uniqueAliasHeaders |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (importedTypeAliases |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (headers |> Seq.collect _.GenericParameters |> Seq.map _.TypeId |> Seq.toList)
                        @ (importedTemplates |> List.collect _.GenericParameters |> List.map _.TypeId)
                        @ ((ConformanceDeclarations.drafts conformanceDeclarations)
                           |> Seq.collect _.Parameters
                           |> Seq.map _.TypeId
                           |> Seq.toList)
                        @ (importedConformances |> List.collect _.Parameters |> List.map _.TypeId)
                        @ ((InterfaceBinding.drafts interfaceCompletions)
                           |> Seq.collect (fun interface' ->
                               interface'.SelfTypeId
                               :: ((interface'.Parameters |> List.map _.TypeId)
                                   @ (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                                   @ (interface'.AssociatedConstructors
                                      |> List.map (fun (_, parameter, _) -> parameter.TypeId))
                                   @ (interface'.Methods
                                      |> List.collect (fun method' -> method'.GenericParameters |> List.map _.TypeId))))
                           |> Seq.toList)
                        |> Set.ofList

                    let definitionsById =
                        (definitionsById |> Map.toList)
                        @ (foreignFunctionTypes
                           |> Seq.map (fun definition -> definition.TypeId, definition)
                           |> Seq.toList)
                        @ (callableTypes
                           |> Seq.map (fun definition -> definition.TypeId, definition)
                           |> Seq.toList)
                        @ (tupleTypes
                           |> Seq.map (fun definition -> definition.TypeId, definition)
                           |> Seq.toList)
                        |> Map.ofList

                    Seq.append headers (FunctionApplications.headers functionApplicationState)
                    |> Seq.filter (fun header ->
                        TypeDefinitions.containsScopedCallable definitionsById header.ResultType
                        && not (
                            header.Syntax.DeclarationOnly
                            && TypeDefinitions.isScopedCarrier definitionsById header.ResultType
                        ))
                    |> Seq.iter (fun header ->
                        errors.Add(
                            diagnostic
                                "SEM299"
                                tree
                                header.Syntax.Range
                                "scoped callable cannot escape through a function result"
                        ))

                    let interfaceMethodsById =
                        (InterfaceBinding.definitions interfaceCompletions)
                        |> Map.values
                        |> Seq.collect _.Methods
                        |> Seq.map (fun method' -> method'.FunctionId, method')
                        |> Map.ofSeq

                    (FunctionApplications.interfaces functionApplicationState)
                    |> Seq.choose (fun application ->
                        Map.tryFind application.TemplateFunctionId interfaceMethodsById
                        |> Option.bind (fun method' ->
                            if method'.GenericParameters.Length = application.Arguments.Length then
                                let substitution =
                                    List.zip method'.GenericParameters application.Arguments
                                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                    |> Map.ofList

                                Some(substituteType substitution Set.empty method'.ResultType)
                            else
                                None))
                    |> Seq.filter (TypeDefinitions.containsScopedCallable definitionsById)
                    |> Seq.iter (fun _ ->
                        errors.Add(
                            diagnostic
                                "SEM299"
                                tree
                                (TextRange.create 0 0)
                                "scoped callable cannot escape through a function result"
                        ))

                    for header in headers |> Seq.filter _.CExported do
                        errors.AddRange(DeclarationContracts.exportHeaderProblems tree header)

                        for index, parameterType in header.ParameterTypes |> List.indexed do
                            match
                                DeclarationContracts.exportParameterProblem
                                    tree
                                    header
                                    index
                                    (requireFfiValue parameterType)
                            with
                            | Some problem -> errors.Add problem
                            | None -> ()

                        match
                            DeclarationContracts.exportResultProblem tree header (requireFfiValue header.ResultType)
                        with
                        | Some problem -> errors.Add problem
                        | None -> ()

                    let localExternFunctions =
                        headers
                        |> Seq.filter (fun header ->
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "extern"))
                        |> Seq.choose (fun header ->
                            match completeExtern header with
                            | Ok bound -> Some bound
                            | Error problems ->
                                errors.AddRange problems
                                None)
                        |> Seq.toList

                    let allImportedFunctions = importedFunctions @ localExternFunctions

                    if errors.Count > 0 then
                        Error(errors |> Seq.toList)
                    else

                        syntheticHeaders.AddRange importedTemplateHeaders

                        for name in constantNames do
                            if
                                functionDeclarationsByName.ContainsKey name
                                || importedFunctionHeadersByName.ContainsKey name
                                || Map.containsKey name knownTypes
                                || Map.containsKey name aliasesByName
                                || Map.containsKey name importedAliasesByName
                                || Map.containsKey name interfacesByName
                            then
                                let range =
                                    match DeclarationIndex.tryConstantSource constantDeclarations (None, name) with
                                    | true, syntax -> syntax.Range
                                    | _ -> (ConstantBinding.value constantState (None, name)).Origin

                                errors.Add(
                                    diagnostic
                                        "SEM326"
                                        tree
                                        range
                                        $"constant '{name}' conflicts with another declaration"
                                )

                        for KeyValue((owner, name), syntax) in DeclarationIndex.constantSources constantDeclarations do
                            match resolveConstant owner name syntax.Range with
                            | Ok _ -> ()
                            | Error problem -> errors.Add problem

                        // Draft signatures can be used during initializer binding; only completed
                        // scalar defaults enter ordinary bodies, conformance values and projection.
                        let semanticInterfaces =
                            (InterfaceBinding.drafts interfaceCompletions)
                            |> Seq.choose (fun draft ->
                                let values =
                                    draft.AssociatedConsts
                                    |> List.map (fun (name, typeId, pending) ->
                                        match pending with
                                        | None -> Ok(name, typeId, None)
                                        | Some(NormalizedDefault value) -> Ok(name, typeId, Some value)
                                        | Some(DefaultInitializer syntax) ->
                                            bindConstantInitializer (
                                                Map.empty,
                                                draft.Parameters,
                                                (("Self", draft.SelfTypeId)
                                                 :: (draft.Parameters
                                                     |> List.map (fun parameter -> parameter.Name, parameter.TypeId))
                                                 |> Map.ofList),
                                                None,
                                                (Some typeId),
                                                syntax,
                                                (expressionRange syntax)
                                            )
                                            |> Result.map (fun value -> name, typeId, Some value))

                                let problems =
                                    values
                                    |> List.choose (function
                                        | Error problem -> Some problem
                                        | Ok _ -> None)

                                errors.AddRange problems

                                if problems.IsEmpty then
                                    Some(
                                        InterfaceBinding.withInterfaceConstants
                                            (values |> List.choose Result.toOption)
                                            draft
                                    )
                                else
                                    None)
                            |> Seq.toList

                        if errors.Count > 0 then
                            Error(errors |> Seq.toList)
                        else
                            for header in
                                headers
                                |> Seq.filter (fun header ->
                                    header.Syntax.Attributes
                                    |> List.exists (fun attribute -> attribute.Text = "extern")
                                    |> not) do
                                let bound = (runPreparedDefinition prepareDefinitionBinding) header None

                                match bound with
                                | Ok(FunctionBodyBinding function', thunks, next) ->
                                    if header.GenericParameters.IsEmpty then
                                        functions.Add function'
                                    else
                                        functionTemplates.Add
                                            { Function = function'
                                              Parameters = header.GenericParameters
                                              GenerativeParameter = header.GenerativeParameter
                                              Constraints = header.Constraints }

                                    for thunk, parameters, thunkHeader in thunks do
                                        syntheticHeaders.Add thunkHeader

                                        if parameters.IsEmpty then
                                            functions.Add thunk
                                        else
                                            functionTemplates.Add
                                                { Function = thunk
                                                  Parameters = parameters
                                                  GenerativeParameter = None
                                                  Constraints = thunkHeader.Constraints }

                                    declarationState.Context <- SemanticContext.merge declarationState.Context next
                                | Ok(ConstantInitializerBinding _, _, _) ->
                                    invalidOp "function binding returned a constant initializer"
                                | Error problems -> errors.AddRange problems

                            for KeyValue(conformanceId, (method', payload)) in
                                ConformanceDeclarations.defaults conformanceDeclarations do
                                // Body binding owns a forked semantic context. Allocate the generated
                                // implementation only after ordinary bodies have merged their IDs so the
                                // private witness cannot collide with a user local/function/body identity.
                                let functionId, next = SemanticContext.addFunction declarationState.Context
                                declarationState.Context <- next
                                let bodyId, next = SemanticContext.addBody declarationState.Context
                                declarationState.Context <- next
                                let parameterLocal, next = SemanticContext.addLocal declarationState.Context
                                declarationState.Context <- next
                                let resultLocal, next = SemanticContext.addLocal declarationState.Context
                                declarationState.Context <- next
                                let origin = TextRange.create 0 0

                                let parameter =
                                    { LocalId = parameterLocal
                                      Name = method'.ParameterNames.Head
                                      Role = Ordinary
                                      Mode = Take
                                      Type = payload
                                      Origin = origin }

                                let result =
                                    { Kind = BoundUnitConstant
                                      Type = builtins.Unit
                                      Origin = origin }

                                functions.Add
                                    { FunctionId = functionId
                                      BodyId = bodyId
                                      Name = method'.Name
                                      Exported = false
                                      CExported = false
                                      UnsafeCallerObligation = false
                                      ConcurrencyPrimitive = None
                                      RuntimeLinkRole = None
                                      CompilerPrimitive = None
                                      OwnerTypeId = Some builtins.Unit
                                      ConformanceId = Some conformanceId
                                      IsCleanup = false
                                      HasReceiver = false
                                      Pure = false
                                      NoAlloc = true
                                      NonBlocking = false
                                      Effects = Set.empty
                                      Blocking = BlockingUnknown
                                      ActualExecution = Direct
                                      PublishedExecution = Direct
                                      EntersRuntimeHost = false
                                      Relations = RelationDescriptor.independent
                                      AccessSummary = AccessSummary.independent
                                      Parameters = [ parameter ]
                                      TakeFailureDispositions = []
                                      ResultType = builtins.Unit
                                      FailureType = None
                                      Body =
                                        { ResultType = builtins.Unit
                                          FailureType = None
                                          Parameters = [ parameter ]
                                          Statements = [ BoundReturn(resultLocal, result, origin) ] }
                                      Origin = origin }

                                ConformanceDeclarations.registerDefaultBinding
                                    declarationState.ConformanceDeclarations
                                    conformanceId
                                    method'
                                    functionId

                            while applicationIndex < applications.Count do
                                materializeApplication applications[applicationIndex]
                                applicationIndex <- applicationIndex + 1

                            let templatesByFunctionId =
                                functionTemplates
                                |> Seq.map (fun template -> template.Function.FunctionId, template.Function)
                                |> Map.ofSeq

                            let syntheticHeadersByFunctionId =
                                syntheticHeaders
                                |> Seq.map (fun header -> header.FunctionId, header)
                                |> Map.ofSeq

                            let rec expressionCallableFacts (expression: BoundExpression) =
                                let join (leftExecution, leftHost) (rightExecution, rightHost) =
                                    Execution.join leftExecution rightExecution, leftHost || rightHost

                                let many values =
                                    values
                                    |> List.fold
                                        (fun facts value -> join facts (expressionCallableFacts value))
                                        (Direct, false)

                                match expression.Kind with
                                | BoundCallableCall(callable, _, _, arguments) ->
                                    let contract =
                                        tryDeclarationDefinition callable.Type
                                        |> Option.bind (fun definition ->
                                            match definition.Kind with
                                            | CallableType contract -> Some contract
                                            | _ -> None)

                                    let callableFacts =
                                        contract
                                        |> Option.map (fun value -> value.Execution, value.EntersRuntimeHost)
                                        |> Option.defaultValue (Direct, false)

                                    join callableFacts (many (callable :: arguments))
                                | BoundCall(_, _, _, values)
                                | BoundInterfaceCall(_, _, _, _, _, values, _)
                                | BoundAtomicOperation(_, _, values)
                                | BoundBoxCreate(_, _, values)
                                | BoundSumCase(_, _, values)
                                | BoundFixedArray values -> many values
                                | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                                | BoundListReserve(left, right, _)
                                | BoundBinary(left, _, right)
                                | BoundCatch(left, _, right, _) -> many [ left; right ]
                                | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                                | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                    many [ receiver; index; value ]
                                | BoundTransfer(_, _, value)
                                | BoundPass(_, _, _, _, value)
                                | BoundOpaquePack(_, value)
                                | BoundErasedPack(_, _, value)
                                | BoundUnary(_, value)
                                | BoundField(value, _)
                                | BoundIs(value, _, _, _)
                                | BoundFail(_, value, _, _)
                                | BoundAttempt(value, _, _, _, _)
                                | BoundTryResult(value, _, _, _, _, _, _, _)
                                | BoundAwait(_, value)
                                | BoundFixedArrayRepeat(value, _) -> expressionCallableFacts value
                                | BoundProduct(_, fields) -> fields |> List.map snd |> many
                                | BoundMatch(subject, _, arms, _) ->
                                    subject
                                    :: (arms
                                        |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                                    |> many
                                | _ -> Direct, false

                            let semanticInterfacesById =
                                semanticInterfaces
                                |> Seq.map (fun interface' -> interface'.InterfaceId, interface')
                                |> Map.ofSeq

                            let semanticConformances = ResizeArray<SemanticConformance>(importedConformances)
                            let conformanceConstraints = Dictionary<ConformanceId, SemanticConstraint list>()

                            for conformance in (ConformanceDeclarations.drafts conformanceDeclarations) do
                                let interface' = semanticInterfacesById[conformance.Interface.InterfaceId]

                                let mutable substitution =
                                    List.zip interface'.Parameters conformance.InterfaceArguments
                                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                    |> Map.ofList
                                    |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                                let mutable nameSubstitution =
                                    conformance.Parameters
                                    |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                                    |> Map.ofList
                                    |> Map.add "Self" conformance.TargetTypeId

                                conformanceConstraints.Add(conformance.ConformanceId, conformance.Constraints)

                                let suppliedTypes =
                                    conformance.Syntax.AssociatedTypes
                                    |> List.filter (_.ConstructorArity >> (=) 0)
                                    |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                                let suppliedConstructors =
                                    conformance.Syntax.AssociatedTypes
                                    |> List.filter (_.ConstructorArity >> (<) 0)
                                    |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                                let suppliedConsts =
                                    conformance.Syntax.AssociatedConsts
                                    |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                                let suppliedRelations =
                                    conformance.Syntax.AssociatedRelations
                                    |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                                suppliedTypes
                                |> List.groupBy fst
                                |> List.filter (snd >> List.length >> (<) 1)
                                |> List.iter (fun (name, items) ->
                                    let _, duplicate = items[1]

                                    errors.Add(
                                        diagnostic "SEM114" tree duplicate.Range $"duplicate associated type '{name}'"
                                    ))

                                suppliedConstructors
                                |> List.groupBy fst
                                |> List.filter (snd >> List.length >> (<) 1)
                                |> List.iter (fun (name, items) ->
                                    let _, duplicate = items[1]

                                    errors.Add(
                                        diagnostic
                                            "SEM114"
                                            tree
                                            duplicate.Range
                                            $"duplicate associated constructor '{name}'"
                                    ))

                                suppliedConsts
                                |> List.groupBy fst
                                |> List.filter (snd >> List.length >> (<) 1)
                                |> List.iter (fun (name, items) ->
                                    let _, duplicate = items[1]

                                    errors.Add(
                                        diagnostic "SEM115" tree duplicate.Range $"duplicate associated const '{name}'"
                                    ))

                                suppliedRelations
                                |> List.groupBy fst
                                |> List.filter (snd >> List.length >> (<) 1)
                                |> List.iter (fun (name, items) ->
                                    let _, duplicate = items[1]

                                    errors.Add(
                                        diagnostic
                                            "SEM199"
                                            tree
                                            duplicate.Range
                                            $"duplicate associated relation '{name}'"
                                    ))

                                let associatedTypes = ResizeArray<string * TypeId>()
                                let associatedConstructors = ResizeArray<string * TypeId>()
                                let associatedConsts = ResizeArray<string * BoundExpression>()
                                let associatedRelations = ResizeArray<string * AssociatedRelationValue>()

                                let iteratorRoles =
                                    if
                                        Map.tryFind IteratorProtocol authenticatedProtocols = Some
                                            interface'.InterfaceId
                                    then
                                        let required, defaulted =
                                            interface'.AssociatedTypes
                                            |> List.partition (fun (_, _, value) -> value.IsNone)

                                        match
                                            required, defaulted, interface'.AssociatedRelations, interface'.Methods
                                        with
                                        | [ (itemName, _, _) ], [ (errorName, _, _) ], [ (relationName, _) ], [ next ] ->
                                            Some(itemName, errorName, relationName, next.Name)
                                        | _ -> None
                                    else
                                        None

                                let iteratorCandidates =
                                    match iteratorRoles with
                                    | Some(_, _, _, nextName) ->
                                        headers
                                        |> Seq.filter (fun header ->
                                            header.ConformanceId.IsNone
                                            && header.OwnerTypeId = Some conformance.TargetTypeId
                                            && header.Name = nextName
                                            && header.HasReceiver
                                            && header.GenericParameters.IsEmpty
                                            && header.Constraints.IsEmpty
                                            && header.ParameterRoles = [ Ordinary ]
                                            && header.ParameterModes = [ Change ])
                                        |> Seq.toList
                                    | None -> []

                                let unique values =
                                    match List.distinct values with
                                    | [ value ] -> Some value
                                    | _ -> None

                                let inferredIteratorItems =
                                    iteratorCandidates
                                    |> List.choose (fun candidate ->
                                        match applicationsById.TryGetValue candidate.ResultType with
                                        | true,
                                          { Template = DeclaredTemplate option
                                            Arguments = [ itemType ] } when
                                            Map.tryFind OptionType authenticatedTypes = Some option
                                            ->
                                            Some(candidate, itemType)
                                        | _ -> None)

                                let inferredIteratorItem = inferredIteratorItems |> List.map snd |> unique

                                let inferredIteratorError =
                                    iteratorCandidates
                                    |> List.choose (fun candidate ->
                                        candidate.FailureType
                                        |> Option.orElseWith (fun () -> Map.tryFind NeverType authenticatedTypes))
                                    |> unique

                                let inferredIteratorRelation =
                                    let target =
                                        { Root = ResultRoot
                                          Path = OptionSemanticRoles.payloadPath }

                                    let source = { Root = ReceiverRoot; Path = [] }

                                    inferredIteratorItems
                                    |> List.map (fun (candidate, _) ->
                                        if RelationDescriptor.relations candidate.Relations |> List.isEmpty then
                                            ForwardedRelation
                                        else
                                            match RelationDescriptor.unapply target source candidate.Relations with
                                            | Ok descriptor when RelationDescriptor.isAssociatedPreset descriptor ->
                                                ExactRelation descriptor
                                            | _ -> ForwardedRelation)
                                    |> unique

                                for name, defaultDescriptor in interface'.AssociatedRelations do
                                    match suppliedRelations |> List.tryFind (fst >> (=) name) with
                                    | Some(_, item) ->
                                        match bindRelationDescriptor item.Descriptor with
                                        | Ok descriptor ->
                                            associatedRelations.Add(name, descriptor)

                                            if
                                                (iteratorRoles
                                                 |> Option.exists (fun (_, _, relationName, _) -> name = relationName))
                                                && inferredIteratorRelation = Some descriptor
                                            then
                                                canonicalFixCandidates.Add(
                                                    { Id = "CAN008"
                                                      Range = item.Range
                                                      Replacement = ""
                                                      Message = "Iterator ItemRelation is uniquely inferred from Next"
                                                      Facts =
                                                        [ "proof", "sealed-iterator-inference"
                                                          "associated-item", name ] }
                                                )
                                        | Error message -> errors.Add(diagnostic "SEM198" tree item.Range message)
                                    | None when
                                        iteratorRoles
                                        |> Option.exists (fun (_, _, relationName, _) -> name = relationName)
                                        ->
                                        match inferredIteratorRelation with
                                        | Some relation -> associatedRelations.Add(name, relation)
                                        | None -> associatedRelations.Add(name, defaultDescriptor)
                                    | None -> associatedRelations.Add(name, defaultDescriptor)

                                let resolvedTypes =
                                    match resolvedAssociatedTypes.TryGetValue conformance.ConformanceId with
                                    | true, types -> types
                                    | _ ->
                                        resolveAssociatedTypes
                                            conformance
                                            iteratorRoles
                                            inferredIteratorItem
                                            inferredIteratorError

                                for name, typeId in resolvedTypes do
                                    let _, associatedTypeId, _ =
                                        interface'.AssociatedTypes
                                        |> List.find (fun (candidate, _, _) -> candidate = name)

                                    associatedTypes.Add(name, typeId)
                                    substitution <- Map.add associatedTypeId typeId substitution
                                    nameSubstitution <- Map.add $"Self.{name}" typeId nameSubstitution

                                for name, parameter, defaultConstructor in interface'.AssociatedConstructors do
                                    let expectedArity =
                                        match parameter.Kind with
                                        | ConstructorKind arity -> arity
                                        | _ -> 0

                                    let selected =
                                        match suppliedConstructors |> List.tryFind (fst >> (=) name) with
                                        | Some(_, item) when item.ConstructorArity <> expectedArity ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM286"
                                                    tree
                                                    item.Range
                                                    $"associated constructor '{name}' expects {expectedArity} holes, found {item.ConstructorArity}"
                                            )

                                            None
                                        | Some(_, item) ->
                                            match resolveType Map.empty nameSubstitution item.Value with
                                            | Ok constructorId -> Some constructorId
                                            | Error problem ->
                                                errors.Add problem
                                                None
                                        | None ->
                                            defaultConstructor |> Option.map (substituteType substitution Set.empty)

                                    match selected with
                                    | None ->
                                        errors.Add(
                                            diagnostic
                                                "SEM286"
                                                tree
                                                conformance.Syntax.Range
                                                $"conformance must define associated constructor '{name}'"
                                        )
                                    | Some constructorId ->
                                        let actualArity =
                                            match SemanticTypeCatalog.tryConstructor typeCatalog constructorId with
                                            | Some constructor -> Some constructor.HoleCount
                                            | _ ->
                                                match SemanticTypeCatalog.tryParameter typeCatalog constructorId with
                                                | Some { Kind = ConstructorKind arity } -> Some arity
                                                | _ -> None

                                        if actualArity = Some expectedArity then
                                            associatedConstructors.Add(name, constructorId)
                                            substitution <- Map.add parameter.TypeId constructorId substitution
                                            nameSubstitution <- Map.add $"Self.{name}" constructorId nameSubstitution
                                        else
                                            errors.Add(
                                                diagnostic
                                                    "SEM286"
                                                    tree
                                                    conformance.Syntax.Range
                                                    $"associated constructor '{name}' expects arity {expectedArity}"
                                            )

                                for name, typeId, defaultValue in interface'.AssociatedConsts do
                                    let typeId = substituteType substitution Set.empty typeId

                                    match suppliedConsts |> List.tryFind (fst >> (=) name) with
                                    | Some(_, item) ->
                                        match item.Value with
                                        | None ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM097"
                                                    tree
                                                    item.Range
                                                    $"associated const '{name}' requires a value"
                                            )
                                        | Some value ->
                                            let bound =
                                                resolveType Map.empty nameSubstitution (Some item.Type)
                                                |> Result.bind (fun declaredType ->
                                                    if declaredType <> typeId then
                                                        Error(
                                                            diagnostic
                                                                "SEM327"
                                                                tree
                                                                item.Range
                                                                $"associated const '{name}' annotation differs from its required type"
                                                        )
                                                    else
                                                        bindConstantInitializer (
                                                            Map.empty,
                                                            conformance.Parameters,
                                                            nameSubstitution,
                                                            item.Name,
                                                            (Some typeId),
                                                            value,
                                                            item.Range
                                                        ))

                                            match bound with
                                            | Ok value -> associatedConsts.Add(name, value)
                                            | Error problem -> errors.Add problem
                                    | None ->
                                        match defaultValue with
                                        | Some value -> associatedConsts.Add(name, { value with Type = typeId })
                                        | None ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM097"
                                                    tree
                                                    conformance.Syntax.Range
                                                    $"conformance must define associated const '{name}'"
                                            )

                                let knownAssociatedTypes =
                                    interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name) |> Set.ofList

                                let knownAssociatedConstructors =
                                    interface'.AssociatedConstructors
                                    |> List.map (fun (name, _, _) -> name)
                                    |> Set.ofList

                                let knownAssociatedConsts =
                                    interface'.AssociatedConsts |> List.map (fun (name, _, _) -> name) |> Set.ofList

                                let knownAssociatedRelations =
                                    interface'.AssociatedRelations |> List.map fst |> Set.ofList

                                suppliedTypes
                                |> List.filter (fst >> knownAssociatedTypes.Contains >> not)
                                |> List.iter (fun (name, item) ->
                                    errors.Add(diagnostic "SEM098" tree item.Range $"unknown associated type '{name}'"))

                                suppliedConstructors
                                |> List.filter (fst >> knownAssociatedConstructors.Contains >> not)
                                |> List.iter (fun (name, item) ->
                                    errors.Add(
                                        diagnostic "SEM098" tree item.Range $"unknown associated constructor '{name}'"
                                    ))

                                suppliedConsts
                                |> List.filter (fst >> knownAssociatedConsts.Contains >> not)
                                |> List.iter (fun (name, item) ->
                                    errors.Add(
                                        diagnostic "SEM107" tree item.Range $"unknown associated const '{name}'"
                                    ))

                                suppliedRelations
                                |> List.filter (fst >> knownAssociatedRelations.Contains >> not)
                                |> List.iter (fun (name, item) ->
                                    errors.Add(
                                        diagnostic "SEM200" tree item.Range $"unknown associated relation '{name}'"
                                    ))

                                let bindings = ResizeArray<FunctionId * FunctionId>()

                                for method in interface'.Methods do
                                    let explicit =
                                        headers
                                        |> Seq.filter (fun header ->
                                            header.ConformanceId = Some conformance.ConformanceId
                                            && header.Name = method.Name)
                                        |> Seq.toList

                                    let inherent =
                                        headers
                                        |> Seq.filter (fun header ->
                                            header.ConformanceId.IsNone && header.Name = method.Name)
                                        |> Seq.toList

                                    let candidates = if explicit.IsEmpty then inherent else explicit

                                    let declaredConstraints =
                                        match conformanceConstraints.TryGetValue conformance.ConformanceId with
                                        | true, values -> expandInterfaceConstraints values
                                        | _ -> []

                                    let exact =
                                        candidates
                                        |> List.choose (fun candidate ->
                                            inferOwnerArguments candidate conformance.TargetTypeId
                                            |> Option.bind (fun (_, ownerArguments) ->
                                                let ownerArguments =
                                                    if candidate.ConformanceId = Some conformance.ConformanceId then
                                                        conformance.Parameters
                                                        |> List.fold
                                                            (fun state parameter ->
                                                                Map.add parameter.TypeId parameter.TypeId state)
                                                            ownerArguments
                                                    else
                                                        ownerArguments

                                                let methodParameters =
                                                    candidate.GenericParameters
                                                    |> List.filter (fun parameter ->
                                                        not (Map.containsKey parameter.TypeId ownerArguments))

                                                if methodParameters.Length <> method.GenericParameters.Length then
                                                    None
                                                elif
                                                    not (
                                                        List.forall2
                                                            (fun
                                                                (source: SemanticGenericParameter)
                                                                (target: SemanticGenericParameter) ->
                                                                source.Kind = target.Kind)
                                                            methodParameters
                                                            method.GenericParameters
                                                    )
                                                then
                                                    None
                                                else
                                                    let arguments =
                                                        List.zip methodParameters method.GenericParameters
                                                        |> List.fold
                                                            (fun state (source, target) ->
                                                                Map.add source.TypeId target.TypeId state)
                                                            ownerArguments

                                                    let normalize = substituteType arguments Set.empty
                                                    let expected = substituteType substitution Set.empty
                                                    let expectedFailure = method.FailureType |> Option.map expected

                                                    let infallibleIterator =
                                                        candidate.FailureType.IsNone
                                                        && expectedFailure = Map.tryFind
                                                            (BuiltinProtocolIdentity.name
                                                                BuiltinProtocolIdentity.Never)
                                                            knownTypes
                                                        && iteratorCandidates
                                                           |> List.exists (fun inferred ->
                                                               inferred.FunctionId = candidate.FunctionId)

                                                    let constraintsSatisfied =
                                                        candidate.Constraints
                                                        |> List.forall (fun constraint' ->
                                                            let subject = normalize constraint'.Subject

                                                            let arguments =
                                                                constraint'.Arguments |> List.map normalize

                                                            declaredConstraints
                                                            |> List.exists (fun available ->
                                                                available.Subject = subject
                                                                && available.InterfaceId = constraint'.InterfaceId
                                                                && available.Arguments = arguments)
                                                            || hasNominalConformance
                                                                declaredConstraints
                                                                subject
                                                                constraint'.InterfaceId
                                                                arguments)

                                                    if
                                                        constraintsSatisfied
                                                        && candidate.ParameterRoles = method.ParameterRoles
                                                        && candidate.ParameterModes = method.ParameterModes
                                                        && (candidate.ParameterTypes |> List.map normalize) = (method.ParameterTypes
                                                                                                               |> List.map
                                                                                                                   expected)
                                                        && normalize candidate.ResultType = expected method.ResultType
                                                        && ((candidate.FailureType |> Option.map normalize) = expectedFailure
                                                            || infallibleIterator)
                                                    then
                                                        Some(
                                                            candidate,
                                                            candidate.GenericParameters
                                                            |> List.map (fun parameter -> arguments[parameter.TypeId])
                                                        )
                                                    else
                                                        None))

                                    match
                                        ConformanceDeclarations.tryDefaultBinding
                                            declarationState.ConformanceDeclarations
                                            conformance.ConformanceId
                                    with
                                    | true, (defaultMethod, functionId) when
                                        defaultMethod.FunctionId = method.FunctionId
                                        ->
                                        bindings.Add(method.FunctionId, functionId)
                                    | _ ->
                                        match exact with
                                        | [ candidate, arguments ] when
                                            candidate.ConformanceId.IsSome || arguments.IsEmpty
                                            ->
                                            bindings.Add(method.FunctionId, candidate.FunctionId)
                                        | [ candidate, arguments ] ->
                                            match
                                                requestFunctionApplicationWithConstraints
                                                    declaredConstraints
                                                    candidate
                                                    arguments
                                            with
                                            | Ok application -> bindings.Add(method.FunctionId, application.FunctionId)
                                            | Error problem -> errors.Add problem
                                        | [] when method.HasDefault ->
                                            bindings.Add(method.FunctionId, method.FunctionId)
                                        | [] ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM100"
                                                    tree
                                                    conformance.Syntax.Range
                                                    $"no exact inherent member satisfies '{method.Name}'"
                                            )
                                        | _ ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM101"
                                                    tree
                                                    conformance.Syntax.Range
                                                    $"multiple exact members satisfy '{method.Name}'"
                                            )

                                let knownMethods = interface'.Methods |> List.map _.Name |> Set.ofList

                                conformance.Syntax.Methods
                                |> List.choose _.Name
                                |> List.filter (_.Text >> knownMethods.Contains >> not)
                                |> List.iter (fun name ->
                                    errors.Add(
                                        diagnostic
                                            "SEM102"
                                            tree
                                            name.Range
                                            $"unknown conformance function '{name.Text}'"
                                    ))

                                semanticConformances.Add
                                    { ConformanceId = conformance.ConformanceId
                                      DeclarationKey = None
                                      ParentConformanceId =
                                        match
                                            ConformanceDeclarations.tryParent
                                                conformanceDeclarations
                                                conformance.ConformanceId
                                        with
                                        | true, parent -> parent
                                        | _ -> None
                                      Parameters = conformance.Parameters
                                      Constraints = conformance.Constraints
                                      TargetTypeId = conformance.TargetTypeId
                                      InterfaceId = interface'.InterfaceId
                                      InterfaceArguments = conformance.InterfaceArguments
                                      AssociatedTypes = associatedTypes |> Seq.toList
                                      AssociatedConstructors = associatedConstructors |> Seq.toList
                                      AssociatedConsts = associatedConsts |> Seq.toList
                                      AssociatedRelations = associatedRelations |> Seq.toList
                                      MethodBindings = bindings |> Seq.toList }

                            let semanticConformancesById =
                                semanticConformances
                                |> Seq.map (fun conformance -> conformance.ConformanceId, conformance)
                                |> Map.ofSeq

                            for child in semanticConformances do
                                match
                                    child.ParentConformanceId
                                    |> Option.bind (fun parent -> Map.tryFind parent semanticConformancesById)
                                with
                                | None -> ()
                                | Some parent ->
                                    let bindings =
                                        TypeNormalization.matchPattern
                                            typeCatalog
                                            parent.TargetTypeId
                                            parent.InterfaceArguments
                                            parent.InterfaceId
                                            child.TargetTypeId
                                            child.InterfaceArguments
                                            child.InterfaceId
                                            parent.Parameters

                                    let substitute bindings typeId =
                                        substituteType bindings Set.empty typeId

                                    let sameTypes bindings left right =
                                        let normalize values =
                                            values
                                            |> List.map (fun (name, typeId) -> name, substitute bindings typeId)
                                            |> Map.ofList

                                        normalize left = (right |> Map.ofList)

                                    let sameContract =
                                        match bindings with
                                        | None -> false
                                        | Some bindings ->
                                            sameTypes bindings parent.AssociatedTypes child.AssociatedTypes
                                            && sameTypes
                                                bindings
                                                parent.AssociatedConstructors
                                                child.AssociatedConstructors
                                            && (parent.AssociatedRelations |> Map.ofList) = (child.AssociatedRelations
                                                                                             |> Map.ofList)
                                            && (parent.AssociatedConsts |> List.map fst |> Set.ofList) = (child.AssociatedConsts
                                                                                                          |> List.map
                                                                                                              fst
                                                                                                          |> Set.ofList)
                                            && (parent.MethodBindings |> List.map fst |> Set.ofList) = (child.MethodBindings
                                                                                                        |> List.map fst
                                                                                                        |> Set.ofList)

                                    if not sameContract then
                                        let origin =
                                            (ConformanceDeclarations.drafts conformanceDeclarations)
                                            |> Seq.tryFind (fun draft -> draft.ConformanceId = child.ConformanceId)
                                            |> Option.map _.Syntax.Range
                                            |> Option.defaultValue (TextRange.create 0 0)

                                        errors.Add(
                                            diagnostic
                                                "SEM296"
                                                tree
                                                origin
                                                "specialization must preserve its parent's public contract"
                                        )

                            for conformance in semanticConformances do
                                let interface': SemanticInterface = semanticInterfacesById[conformance.InterfaceId]

                                let origin =
                                    (ConformanceDeclarations.drafts conformanceDeclarations)
                                    |> Seq.tryFind (fun draft -> draft.ConformanceId = conformance.ConformanceId)
                                    |> Option.map _.Syntax.Range
                                    |> Option.defaultValue (TextRange.create 0 0)

                                if
                                    interface'.Parameters.Length = conformance.InterfaceArguments.Length
                                    && interface'.AssociatedTypes.Length = conformance.AssociatedTypes.Length
                                    && interface'.AssociatedConstructors.Length = conformance.AssociatedConstructors.Length
                                then
                                    let substitution =
                                        ((List.zip
                                            (interface'.Parameters |> List.map _.TypeId)
                                            conformance.InterfaceArguments)
                                         @ (List.zip
                                             (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                                             (conformance.AssociatedTypes |> List.map snd))
                                         @ (List.zip
                                             (interface'.AssociatedConstructors
                                              |> List.map (fun (_, parameter, _) -> parameter.TypeId))
                                             (conformance.AssociatedConstructors |> List.map snd)))
                                        |> Map.ofList
                                        |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                                    let declared =
                                        conformanceConstraints
                                        |> _.TryGetValue(conformance.ConformanceId)
                                        |> function
                                            | true, constraints -> constraints
                                            | _ -> []

                                    for prerequisite in interface'.Constraints do
                                        let subject = substituteType substitution Set.empty prerequisite.Subject

                                        let arguments =
                                            prerequisite.Arguments |> List.map (substituteType substitution Set.empty)

                                        let satisfied =
                                            semanticConformances
                                            |> Seq.exists (fun candidate ->
                                                candidate.TargetTypeId = subject
                                                && candidate.InterfaceId = prerequisite.InterfaceId
                                                && candidate.InterfaceArguments = arguments)
                                            || (declared
                                                |> List.exists (fun constraint' ->
                                                    constraint'.Subject = subject
                                                    && constraint'.InterfaceId = prerequisite.InterfaceId
                                                    && constraint'.Arguments = arguments))

                                        if not satisfied then
                                            errors.Add(
                                                diagnostic
                                                    "SEM187"
                                                    tree
                                                    origin
                                                    "conformance does not satisfy an interface prerequisite"
                                            )

                            let mutable functionApplicationIndex = 0

                            while functionApplicationIndex < FunctionApplications.count functionApplicationState do
                                let caller =
                                    FunctionApplications.item functionApplicationState functionApplicationIndex

                                if caller.Arguments.Length = caller.Template.GenericParameters.Length then
                                    match Map.tryFind caller.Template.FunctionId templatesByFunctionId with
                                    | None -> ()
                                    | Some template ->
                                        let substitution =
                                            List.zip caller.Template.GenericParameters caller.Arguments
                                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                            |> Map.ofList

                                        let availableConstraints =
                                            caller.Template.Constraints
                                            |> List.map (fun constraint' ->
                                                { constraint' with
                                                    Subject = substituteType substitution Set.empty constraint'.Subject
                                                    Arguments =
                                                        constraint'.Arguments
                                                        |> List.map (substituteType substitution Set.empty) })

                                        let requestFunctionApplication =
                                            requestFunctionApplicationWithConstraints availableConstraints

                                        let applicationsByFunctionId =
                                            (FunctionApplications.drafts functionApplicationState)
                                            |> Seq.map (fun application -> application.FunctionId, application)
                                            |> Map.ofSeq

                                        template.Body.Statements
                                        |> List.collect BoundFlow.statementCalls
                                        |> List.iter (fun target ->
                                            match
                                                Map.tryFind target applicationsByFunctionId,
                                                Map.tryFind target templatesByFunctionId
                                            with
                                            | Some nested, _ ->
                                                let arguments =
                                                    nested.Arguments
                                                    |> List.map (substituteType substitution Set.empty)

                                                match requestFunctionApplication nested.Template arguments with
                                                | Ok _ -> ()
                                                | Error problem -> errors.Add problem
                                            | None, Some nestedTemplate ->
                                                let nestedParameters =
                                                    functionTemplates
                                                    |> Seq.find (fun nested -> nested.Function.FunctionId = target)
                                                    |> _.Parameters

                                                let arguments =
                                                    nestedParameters
                                                    |> List.map (fun parameter ->
                                                        substituteType substitution Set.empty parameter.TypeId)

                                                match
                                                    Map.tryFind nestedTemplate.FunctionId syntheticHeadersByFunctionId
                                                with
                                                | Some nestedHeader ->
                                                    match requestFunctionApplication nestedHeader arguments with
                                                    | Ok _ -> ()
                                                    | Error problem -> errors.Add problem
                                                | None -> ()
                                            | _ -> ())

                                        let interfaceApplicationsById =
                                            (FunctionApplications.interfaces functionApplicationState)
                                            |> Seq.map (fun application -> application.FunctionId, application)
                                            |> Map.ofSeq

                                        template.Body.Statements
                                        |> List.collect BoundFlow.statementInterfaceCalls
                                        |> List.iter (fun (subject, interfaceId, interfaceArguments, slot) ->
                                            let templateSlot, methodArguments =
                                                match Map.tryFind slot interfaceApplicationsById with
                                                | None -> slot, []
                                                | Some application ->
                                                    application.TemplateFunctionId,
                                                    application.Arguments
                                                    |> List.map (substituteType substitution Set.empty)

                                            let method' =
                                                semanticInterfacesById[interfaceId].Methods
                                                |> List.find (fun method' -> method'.FunctionId = templateSlot)

                                            if not methodArguments.IsEmpty then
                                                requestInterfaceFunctionApplication method' methodArguments |> ignore

                                            let actualSubject = substituteType substitution Set.empty subject

                                            semanticConformances
                                            |> Seq.choose (fun conformance ->
                                                TypeNormalization.matchPattern
                                                    typeCatalog
                                                    conformance.TargetTypeId
                                                    conformance.InterfaceArguments
                                                    conformance.InterfaceId
                                                    actualSubject
                                                    (interfaceArguments
                                                     |> List.map (substituteType substitution Set.empty))
                                                    interfaceId
                                                    conformance.Parameters
                                                |> Option.filter (fun bindings ->
                                                    conformancePrerequisitesSatisfied
                                                        availableConstraints
                                                        bindings
                                                        conformance.Constraints)
                                                |> Option.map (fun bindings -> conformance, bindings))
                                            |> Seq.tryExactlyOne
                                            |> Option.iter (fun (conformance, bindings) ->
                                                conformance.MethodBindings
                                                |> List.tryFind (fst >> (=) templateSlot)
                                                |> Option.iter (fun (_, target) ->
                                                    let implementation =
                                                        match
                                                            (FunctionApplications.drafts functionApplicationState)
                                                            |> Seq.tryFind (fun application ->
                                                                application.FunctionId = target)
                                                        with
                                                        | Some application ->
                                                            let bindings =
                                                                List.zip method'.GenericParameters methodArguments
                                                                |> List.fold
                                                                    (fun state (parameter, argument) ->
                                                                        Map.add parameter.TypeId argument state)
                                                                    bindings

                                                            Some(
                                                                application.Template,
                                                                application.Arguments
                                                                |> List.map (substituteType bindings Set.empty)
                                                            )
                                                        | None ->
                                                            Seq.append headers importedTemplateHeaders
                                                            |> Seq.tryFind (fun candidate ->
                                                                candidate.FunctionId = target
                                                                && not candidate.GenericParameters.IsEmpty)
                                                            |> Option.map (fun candidate ->
                                                                candidate,
                                                                (conformance.Parameters
                                                                 |> List.map (fun parameter ->
                                                                     bindings[parameter.TypeId]))
                                                                @ methodArguments)

                                                    implementation
                                                    |> Option.iter (fun (candidate, arguments) ->
                                                        match requestFunctionApplication candidate arguments with
                                                        | Ok _ -> ()
                                                        | Error problem -> errors.Add problem))))

                                functionApplicationIndex <- functionApplicationIndex + 1

                            while applicationIndex < applications.Count do
                                materializeApplication applications[applicationIndex]
                                applicationIndex <- applicationIndex + 1

                            let rec patternLocals (pattern: BoundPattern) =
                                match pattern with
                                | BoundBinding local -> [ local ]
                                | BoundCasePattern(_, _, payload) -> payload |> List.collect patternLocals
                                | BoundProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
                                | _ -> []

                            let rec expressionLocals (expression: BoundExpression) =
                                match expression.Kind with
                                | BoundLocal local -> [ local ]
                                | BoundCall(_, _, _, arguments)
                                | BoundInterfaceCall(_, _, _, _, _, arguments, _)
                                | BoundAtomicOperation(_, _, arguments)
                                | BoundSumCase(_, _, arguments) -> arguments |> List.collect expressionLocals
                                | BoundUnary(_, operand)
                                | BoundField(operand, _) -> expressionLocals operand
                                | BoundBinary(left, _, right) -> expressionLocals left @ expressionLocals right
                                | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionLocals)
                                | BoundFixedArray values -> values |> List.collect expressionLocals
                                | BoundFixedArrayRepeat(value, _) -> expressionLocals value
                                | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                                    subjectLocal :: resultLocal :: expressionLocals subject
                                    @ (arms
                                       |> List.collect (fun arm ->
                                           patternLocals arm.Pattern
                                           @ (arm.Condition |> Option.map expressionLocals |> Option.defaultValue [])
                                           @ expressionLocals arm.Value))
                                | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                                    subjectLocal :: resultLocal :: patternLocals pattern @ expressionLocals subject
                                | BoundFail(local, value, _, _) -> local :: expressionLocals value
                                | BoundCatch(value, errorLocal, handler, resultLocal) ->
                                    errorLocal :: resultLocal :: expressionLocals value @ expressionLocals handler
                                | BoundAttempt(value, _, _, resultLocal, errorLocal) ->
                                    resultLocal :: errorLocal :: expressionLocals value
                                | BoundTryResult(value, _, _, _, _, resultLocal, _, _) ->
                                    resultLocal :: expressionLocals value
                                | BoundAwait(_, value) -> expressionLocals value
                                | _ -> []

                            let rec statementLocals (statement: BoundStatement) =
                                match statement with
                                | BoundLocalDeclaration(local, _, value, _)
                                | BoundAssignment(local, value, _) -> local :: expressionLocals value
                                | BoundUse(_, local, _, value, _) -> local :: expressionLocals value
                                | BoundExpressionStatement(value, _) -> expressionLocals value
                                | BoundFieldAssignment(target, value, _) ->
                                    expressionLocals target @ expressionLocals value
                                | BoundReturn(local, value, _) -> local :: expressionLocals value
                                | BoundIf(condition, yes, no, _) ->
                                    expressionLocals condition
                                    @ (yes |> List.collect statementLocals)
                                    @ (no |> List.collect statementLocals)
                                | BoundWhile(condition, body, _) ->
                                    expressionLocals condition @ (body |> List.collect statementLocals)
                                | BoundLoop(body, _)
                                | BoundAwaitFor(body, _)
                                | BoundBlock(body, _) -> body |> List.collect statementLocals
                                | BoundDefer(_, _, captures, _) -> captures |> List.map (fun (local, _, _, _) -> local)
                                | _ -> []

                            for application in (FunctionApplications.drafts functionApplicationState) do
                                match Map.tryFind application.Template.FunctionId templatesByFunctionId with
                                | None -> ()
                                | Some template ->
                                    let locals =
                                        (template.Parameters |> List.map _.LocalId)
                                        @ (template.Body.Statements |> List.collect statementLocals)
                                        |> List.distinct

                                    application.LocalIds <-
                                        locals
                                        |> List.map (fun local ->
                                            let replacement, next = SemanticContext.addLocal declarationState.Context
                                            declarationState.Context <- next
                                            local, replacement)

                            // Body binding can materialize types that no declaration signature requests.
                            let definitionsById =
                                Seq.concat
                                    [ definitionsById.Values :> seq<_>
                                      (TypeDefinitions.applications applicationDefinitions)
                                      foreignFunctionTypes
                                      callableTypes
                                      tupleTypes
                                      syntheticTypes
                                      (DeclarationContracts.erasedDrafts boundaryContracts)
                                      |> Seq.map DeclarationContracts.definitionForErased ]
                                |> Seq.map (fun definition -> definition.TypeId, definition)
                                |> Map.ofSeq

                            let closureEnvironmentTemplates =
                                Seq.append
                                    importedClosureEnvironmentTemplates
                                    (syntheticTypeTemplates |> Seq.map (fun template -> template.Definition.TypeId))
                                |> Set.ofSeq

                            Seq.append
                                (allDefinitions |> Seq.map snd)
                                (TypeDefinitions.applications applicationDefinitions)
                            |> Seq.iter (fun definition ->
                                let closureEnvironment =
                                    match applicationsById.TryGetValue definition.TypeId with
                                    | true, application ->
                                        closureEnvironmentTemplates.Contains(
                                            applicationTemplateId application.Template
                                        )
                                    | _ -> false

                                if
                                    not closureEnvironment
                                    && not (TypeDefinitions.isScopedCarrier definitionsById definition.TypeId)
                                then
                                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                    |> List.filter (_.Type >> TypeDefinitions.containsScopedCallable definitionsById)
                                    |> List.iter (fun field ->
                                        errors.Add(
                                            diagnostic
                                                "SEM299"
                                                tree
                                                field.Origin
                                                "scoped callable cannot escape into durable storage"
                                        )))

                            functions.AddRange collectionCleanupFunctions

                            let allBoundFunctions =
                                Seq.append functions (functionTemplates |> Seq.map _.Function) |> Seq.toList

                            let functionsById =
                                allBoundFunctions
                                |> Seq.map (fun function' -> function'.FunctionId, function')
                                |> Map.ofSeq

                            let applicationTemplatesById =
                                (FunctionApplications.drafts functionApplicationState)
                                |> Seq.map (fun application -> application.FunctionId, application.Template.FunctionId)
                                |> Map.ofSeq

                            let canonicalFunction functionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId

                            let summaryCalls statements =
                                let calls = System.Collections.Generic.HashSet<FunctionId>()
                                let expressions = System.Collections.Generic.Stack<BoundExpression>()
                                let pendingStatements = System.Collections.Generic.Stack<BoundStatement>()
                                let pushExpressions values = values |> List.iter expressions.Push

                                let pushStatements values =
                                    values |> List.iter pendingStatements.Push

                                pushStatements statements

                                while pendingStatements.Count > 0 || expressions.Count > 0 do
                                    if expressions.Count = 0 then
                                        match pendingStatements.Pop() with
                                        | BoundLocalDeclaration(_, _, value, _)
                                        | BoundAssignment(_, value, _)
                                        | BoundExpressionStatement(value, _)
                                        | BoundReturn(_, value, _) -> expressions.Push value
                                        | BoundFieldAssignment(target, value, _) -> pushExpressions [ target; value ]
                                        | BoundIf(condition, yes, no, _) ->
                                            expressions.Push condition
                                            pushStatements yes
                                            pushStatements no
                                        | BoundWhile(condition, body, _) ->
                                            expressions.Push condition
                                            pushStatements body
                                        | BoundLoop(body, _)
                                        | BoundAwaitFor(body, _)
                                        | BoundBlock(body, _) -> pushStatements body
                                        | BoundDefer(_, target, _, _) -> calls.Add target |> ignore
                                        | BoundUse(_, _, target, value, _) ->
                                            target
                                            |> CleanupTarget.functionId
                                            |> Option.iter (fun functionId -> calls.Add functionId |> ignore)

                                            expressions.Push value
                                        | _ -> ()
                                    else
                                        match expressions.Pop().Kind with
                                        | BoundCall(target, _, _, arguments) ->
                                            calls.Add target |> ignore
                                            pushExpressions arguments
                                        | BoundInterfaceCall(_, _, _, _, _, arguments, _)
                                        | BoundBoxCreate(_, _, arguments)
                                        | BoundAtomicOperation(_, _, arguments)
                                        | BoundSumCase(_, _, arguments)
                                        | BoundFixedArray arguments -> pushExpressions arguments
                                        | BoundCallableCall(callable, _, _, arguments) ->
                                            expressions.Push callable
                                            pushExpressions arguments
                                        | BoundClosedThunk(_, captures, _, _) ->
                                            captures |> List.iter (snd >> expressions.Push)
                                        | BoundListReserve(left, right, _)
                                        | BoundBinary(left, _, right)
                                        | BoundCatch(left, _, right, _) -> pushExpressions [ left; right ]
                                        | BoundListAdd(_, receiver, value, _, _, _, _) ->
                                            pushExpressions [ receiver; value ]
                                        | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                            pushExpressions [ receiver; index; value ]
                                        | BoundTransfer(_, _, value)
                                        | BoundOpaquePack(_, value)
                                        | BoundErasedPack(_, _, value)
                                        | BoundPass(_, _, _, _, value)
                                        | BoundUnary(_, value)
                                        | BoundField(value, _)
                                        | BoundIs(value, _, _, _)
                                        | BoundFail(_, value, _, _)
                                        | BoundAttempt(value, _, _, _, _)
                                        | BoundTryResult(value, _, _, _, _, _, _, _)
                                        | BoundAwait(_, value)
                                        | BoundFixedArrayRepeat(value, _) -> expressions.Push value
                                        | BoundProduct(_, fields) -> fields |> List.iter (snd >> expressions.Push)
                                        | BoundMatch(subject, _, arms, _) ->
                                            expressions.Push subject

                                            for arm in arms do
                                                arm.Condition |> Option.iter expressions.Push
                                                expressions.Push arm.Value
                                        | _ -> ()

                                calls |> Seq.toList

                            let summaryFunctionIds =
                                functionsById.Keys |> Seq.map canonicalFunction |> Seq.distinct |> Seq.toList

                            let summaryDependencies =
                                summaryFunctionIds
                                |> List.map (fun functionId ->
                                    functionId,
                                    functionsById[functionId].Body.Statements
                                    |> summaryCalls
                                    |> List.map canonicalFunction
                                    |> List.filter functionsById.ContainsKey
                                    |> List.distinct)
                                |> Map.ofList

                            let summaryDependents =
                                let result =
                                    functionsById
                                    |> Map.keys
                                    |> Seq.map (fun functionId -> functionId, ResizeArray<FunctionId>())
                                    |> dict

                                for KeyValue(source, dependencies) in summaryDependencies do
                                    for dependency in dependencies do
                                        result[dependency].Add source

                                result

                            let importedSummary functionId =
                                allImportedFunctions
                                |> List.tryFind (fun imported -> imported.FunctionId = functionId)
                                |> Option.map (fun imported ->
                                    imported.FailureType,
                                    imported.NoAlloc,
                                    imported.MayPanic,
                                    imported.MayTrap,
                                    imported.Pure,
                                    imported.Effects,
                                    imported.Blocking)
                                |> Option.orElseWith (fun () ->
                                    importedTemplates
                                    |> List.tryFind (fun imported -> imported.Function.FunctionId = functionId)
                                    |> Option.map (fun imported ->
                                        imported.Function.FailureType,
                                        imported.NoAlloc,
                                        imported.Function.MayPanic,
                                        imported.Function.MayTrap,
                                        imported.Pure,
                                        imported.Effects,
                                        imported.Blocking))

                            let cleanupSafeCache = System.Collections.Generic.Dictionary<FunctionId, bool>()

                            let rec cleanupSafeCore visiting functionId =
                                if Set.contains functionId visiting then
                                    true
                                else
                                    let bodyFunctionId =
                                        Map.tryFind functionId applicationTemplatesById
                                        |> Option.defaultValue functionId

                                    match Map.tryFind bodyFunctionId functionsById with
                                    | None ->
                                        importedSummary functionId
                                        |> Option.exists (fun (failure, noAlloc, mayPanic, mayTrap, _, _, _) ->
                                            failure.IsNone && noAlloc && not mayPanic && not mayTrap)
                                    | Some function' when function'.FailureType.IsSome -> false
                                    | Some function' ->
                                        let visiting = Set.add functionId visiting

                                        let rec expressionSafe (expression: BoundExpression) =
                                            let many values = values |> List.forall expressionSafe

                                            match expression.Kind with
                                            | BoundPanic
                                            | BoundTrap
                                            | BoundBoxCreate _
                                            | BoundFail _ -> false
                                            | BoundInterfaceCall(_, _, slot, failure, _, arguments, _) ->
                                                many arguments
                                                && failure.IsNone
                                                && (semanticInterfaces
                                                    |> Seq.collect _.Methods
                                                    |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                                    |> Option.exists (fun method' ->
                                                        method'.NoAlloc && method'.NoPanic && method'.NoTrap))
                                            | BoundAtomicOperation(_, _, arguments) -> many arguments
                                            | BoundCall(target, _, _, arguments) ->
                                                many arguments && cleanupSafe visiting target
                                            | BoundTransfer(_, _, nested)
                                            | BoundOpaquePack(_, nested)
                                            | BoundErasedPack(_, _, nested)
                                            | BoundPass(_, _, _, _, nested)
                                            | BoundField(nested, _)
                                            | BoundIs(nested, _, _, _) -> expressionSafe nested
                                            | BoundUnary(BoundNegate, _) -> false
                                            | BoundUnary(_, nested) -> expressionSafe nested
                                            | BoundBinary(left, operation, right) ->
                                                expressionSafe left
                                                && expressionSafe right
                                                && (match operation with
                                                    | BoundAdd
                                                    | BoundSubtract
                                                    | BoundMultiply
                                                    | BoundDivide
                                                    | BoundRemainder
                                                    | BoundListAddReserved -> false
                                                    | _ -> true)
                                            | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                            | BoundFixedArray values -> many values
                                            | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                                            | BoundSumCase(_, _, values) -> many values
                                            | BoundMatch(subject, _, arms, _) ->
                                                expressionSafe subject
                                                && (arms
                                                    |> List.forall (fun arm ->
                                                        arm.Condition |> Option.forall expressionSafe
                                                        && expressionSafe arm.Value))
                                            | BoundCatch(value, _, handler, _) ->
                                                expressionSafe value && expressionSafe handler
                                            | BoundAttempt(value, _, _, _, _)
                                            | BoundTryResult(value, _, _, _, _, _, _, _)
                                            | BoundAwait(_, value) -> expressionSafe value
                                            | _ -> true

                                        let rec statementSafe (statement: BoundStatement) =
                                            match statement with
                                            | BoundLocalDeclaration(_, _, value, _)
                                            | BoundAssignment(_, value, _)
                                            | BoundExpressionStatement(value, _)
                                            | BoundReturn(_, value, _) -> expressionSafe value
                                            | BoundFieldAssignment(target, value, _) ->
                                                expressionSafe target && expressionSafe value
                                            | BoundIf(condition, yes, no, _) ->
                                                expressionSafe condition
                                                && List.forall statementSafe yes
                                                && List.forall statementSafe no
                                            | BoundWhile(condition, body, _) ->
                                                expressionSafe condition && List.forall statementSafe body
                                            | BoundLoop(body, _)
                                            | BoundAwaitFor(body, _)
                                            | BoundBlock(body, _) -> List.forall statementSafe body
                                            | BoundDefer(_, target, _, _) -> cleanupSafe visiting target
                                            | BoundUse(_, _, target, value, _) ->
                                                expressionSafe value
                                                && (target
                                                    |> CleanupTarget.functionId
                                                    |> Option.forall (cleanupSafe visiting))
                                            | _ -> true

                                        function'.Body.Statements |> List.forall statementSafe

                            and cleanupSafe visiting functionId =
                                let functionId = canonicalFunction functionId

                                match cleanupSafeCache.TryGetValue functionId with
                                | true, result -> result
                                | _ ->
                                    let result = cleanupSafeCore visiting functionId

                                    // A value computed below another DFS root contains a neutral
                                    // back-edge approximation. Only root results are complete SCC
                                    // summaries and may be shared with later callers.
                                    if Set.isEmpty visiting then
                                        cleanupSafeCache[functionId] <- result

                                    result

                            let bodyExitSafeCache =
                                System.Collections.Generic.Dictionary<bool * bool * FunctionId, bool>()

                            let rec bodyExitSafeCore requireNoPanic requireNoTrap visiting functionId =
                                if Set.contains functionId visiting then
                                    true
                                else
                                    let bodyFunctionId =
                                        Map.tryFind functionId applicationTemplatesById
                                        |> Option.defaultValue functionId

                                    match Map.tryFind bodyFunctionId functionsById with
                                    | None ->
                                        importedSummary functionId
                                        |> Option.exists (fun (_, _, mayPanic, mayTrap, _, _, _) ->
                                            (not requireNoPanic || not mayPanic) && (not requireNoTrap || not mayTrap))
                                    | Some function' ->
                                        let visiting = Set.add functionId visiting

                                        let rec expressionSafe (expression: BoundExpression) =
                                            let many values = values |> List.forall expressionSafe

                                            match expression.Kind with
                                            | BoundPanic -> not requireNoPanic
                                            | BoundTrap -> not requireNoTrap
                                            | BoundCall(target, _, _, arguments) ->
                                                many arguments
                                                && bodyExitSafe requireNoPanic requireNoTrap visiting target
                                            | BoundInterfaceCall(_, _, slot, _, _, arguments, _) ->
                                                many arguments
                                                && (semanticInterfaces
                                                    |> Seq.collect _.Methods
                                                    |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                                    |> Option.exists (fun method' ->
                                                        (not requireNoPanic || method'.NoPanic)
                                                        && (not requireNoTrap || method'.NoTrap)))
                                            | BoundAtomicOperation(_, _, arguments) -> many arguments
                                            | BoundCallableCall(callable, _, _, arguments) ->
                                                many (callable :: arguments)
                                                && (tryDeclarationDefinition callable.Type
                                                    |> Option.exists (fun definition ->
                                                        match definition.Kind with
                                                        | CallableType contract ->
                                                            (not requireNoPanic || contract.NoPanic)
                                                            && (not requireNoTrap || contract.NoTrap)
                                                        | _ -> false))
                                            | BoundBoxCreate(_, _, arguments)
                                            | BoundSumCase(_, _, arguments)
                                            | BoundFixedArray arguments -> many arguments
                                            | BoundListReserve(receiver, capacity, _) ->
                                                expressionSafe receiver && expressionSafe capacity
                                            | BoundListAdd(smallList, receiver, value, _, _, _, _) ->
                                                (not requireNoPanic || smallList)
                                                && expressionSafe receiver
                                                && expressionSafe value
                                            | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                                expressionSafe receiver && expressionSafe index && expressionSafe value
                                            | BoundTransfer(_, _, nested)
                                            | BoundOpaquePack(_, nested)
                                            | BoundErasedPack(_, _, nested)
                                            | BoundPass(_, _, _, _, nested)
                                            | BoundField(nested, _)
                                            | BoundIs(nested, _, _, _)
                                            | BoundFail(_, nested, _, _)
                                            | BoundAttempt(nested, _, _, _, _)
                                            | BoundTryResult(nested, _, _, _, _, _, _, _)
                                            | BoundAwait(_, nested) -> expressionSafe nested
                                            | BoundUnary(operation, nested) ->
                                                expressionSafe nested
                                                && (not requireNoPanic
                                                    || (operation <> BoundNegate
                                                        && operation <> BoundSharedRetain
                                                        && operation <> BoundSharedDowngrade
                                                        && operation <> BoundWeakUpgrade))
                                            | BoundBinary(left, operation, right) ->
                                                expressionSafe left
                                                && expressionSafe right
                                                && (not requireNoPanic
                                                    || (operation <> BoundAdd
                                                        && operation <> BoundSubtract
                                                        && operation <> BoundMultiply
                                                        && operation <> BoundDivide
                                                        && operation <> BoundRemainder
                                                        && operation <> BoundSpanPrefix
                                                        && operation <> BoundMutableSpanSplitAt
                                                        && operation <> BoundFixedArrayIndex
                                                        && operation <> BoundListAddReserved))
                                            | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                            | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                                            | BoundMatch(subject, _, arms, _) ->
                                                expressionSafe subject
                                                && (arms
                                                    |> List.forall (fun arm ->
                                                        arm.Condition |> Option.forall expressionSafe
                                                        && expressionSafe arm.Value))
                                            | BoundCatch(value, _, handler, _) ->
                                                expressionSafe value && expressionSafe handler
                                            | _ -> true

                                        let rec statementSafe =
                                            function
                                            | BoundLocalDeclaration(_, _, value, _)
                                            | BoundAssignment(_, value, _)
                                            | BoundExpressionStatement(value, _)
                                            | BoundReturn(_, value, _) -> expressionSafe value
                                            | BoundFieldAssignment(target, value, _) ->
                                                expressionSafe target && expressionSafe value
                                            | BoundIf(condition, yes, no, _) ->
                                                expressionSafe condition
                                                && List.forall statementSafe yes
                                                && List.forall statementSafe no
                                            | BoundWhile(condition, body, _) ->
                                                expressionSafe condition && List.forall statementSafe body
                                            | BoundLoop(body, _)
                                            | BoundAwaitFor(body, _)
                                            | BoundBlock(body, _) -> List.forall statementSafe body
                                            | BoundDefer(_, target, _, _) -> cleanupSafe visiting target
                                            | BoundUse(_, _, target, value, _) ->
                                                expressionSafe value
                                                && (target
                                                    |> CleanupTarget.functionId
                                                    |> Option.forall (cleanupSafe visiting))
                                            | _ -> true

                                        function'.Body.Statements |> List.forall statementSafe

                            and bodyExitSafe requireNoPanic requireNoTrap visiting functionId =
                                let functionId = canonicalFunction functionId
                                let key = requireNoPanic, requireNoTrap, functionId

                                match bodyExitSafeCache.TryGetValue key with
                                | true, result -> result
                                | _ ->
                                    let result = bodyExitSafeCore requireNoPanic requireNoTrap visiting functionId

                                    if Set.isEmpty visiting then
                                        bodyExitSafeCache[key] <- result

                                    result

                            let drainSafe visiting functionId =
                                bodyExitSafe true true visiting functionId

                            let bodyEffectFactsCache =
                                System.Collections.Generic.Dictionary<FunctionId, EffectFacts>()

                            let rec bodyEffectFactsCore visiting functionId =
                                if Set.contains functionId visiting then
                                    EffectFacts.none
                                else
                                    let bodyFunctionId =
                                        Map.tryFind functionId applicationTemplatesById
                                        |> Option.defaultValue functionId

                                    match Map.tryFind bodyFunctionId functionsById with
                                    | None ->
                                        importedSummary bodyFunctionId
                                        |> Option.map (fun (_, _, _, _, _, effects, blocking) ->
                                            { Domains = effects
                                              Blocking = blocking })
                                        |> Option.defaultValue EffectFacts.unknown
                                    | Some function' ->
                                        let visiting = Set.add functionId visiting

                                        let thread blocking =
                                            { Domains = Set.singleton EffectDomain.Thread
                                              Blocking = blocking }

                                        let many values =
                                            values |> List.fold EffectFacts.join EffectFacts.none

                                        let rec expressionFacts (expression: BoundExpression) =
                                            let nested values =
                                                values |> List.map expressionFacts |> many

                                            match expression.Kind with
                                            | BoundCall(target, _, _, arguments) ->
                                                EffectFacts.join
                                                    (nested arguments)
                                                    (publishedEffectFacts visiting target)
                                            | BoundInterfaceCall(_, _, slot, _, _, arguments, _) ->
                                                let contract =
                                                    semanticInterfaces
                                                    |> Seq.collect _.Methods
                                                    |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                                    |> Option.map (fun method' ->
                                                        { Domains = method'.Effects
                                                          Blocking = method'.Blocking })
                                                    |> Option.defaultValue EffectFacts.unknown

                                                EffectFacts.join (nested arguments) contract
                                            | BoundCallableCall(callable, _, _, arguments) ->
                                                let contract =
                                                    tryDeclarationDefinition callable.Type
                                                    |> Option.bind (fun definition ->
                                                        match definition.Kind with
                                                        | CallableType contract ->
                                                            Some
                                                                { Domains = contract.Effects
                                                                  Blocking = contract.Blocking }
                                                        | _ -> None)
                                                    |> Option.defaultValue EffectFacts.unknown

                                                EffectFacts.join (nested (callable :: arguments)) contract
                                            | BoundBinary(storage, BoundRetainedCallbackStart _, value) ->
                                                EffectFacts.join
                                                    (nested [ storage; value ])
                                                    (thread BlockingPolicy.NonBlocking)
                                            | BoundUnary(BoundRetainedCallbackFinish _, value) ->
                                                EffectFacts.join
                                                    (expressionFacts value)
                                                    (thread BlockingPolicy.Blocking)
                                            | BoundBinary(left, BoundStructuredChildStart _, right) ->
                                                EffectFacts.join
                                                    (nested [ left; right ])
                                                    (thread BlockingPolicy.NonBlocking)
                                            | BoundStructuredCallbackScope(_, arguments) ->
                                                EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                                            | BoundAtomicOperation(_, _, arguments) ->
                                                EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                                            | BoundUnary((BoundListDischargeRemaining | BoundSmallListDischargeRemaining | BoundSharedRelease | BoundWeakRelease),
                                                         value) ->
                                                EffectFacts.join
                                                    (expressionFacts value)
                                                    { Domains = Set.empty
                                                      Blocking = BlockingPolicy.Blocking }
                                            | BoundBoxCreate(_, _, arguments)
                                            | BoundSumCase(_, _, arguments)
                                            | BoundFixedArray arguments -> nested arguments
                                            | BoundListReserve(receiver, capacity, _) -> nested [ receiver; capacity ]
                                            | BoundListAdd(_, receiver, value, _, _, _, _) -> nested [ receiver; value ]
                                            | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                                nested [ receiver; index; value ]
                                            | BoundTransfer(_, _, value)
                                            | BoundOpaquePack(_, value)
                                            | BoundErasedPack(_, _, value)
                                            | BoundPass(_, _, _, _, value)
                                            | BoundUnary(_, value)
                                            | BoundField(value, _)
                                            | BoundIs(value, _, _, _)
                                            | BoundFail(_, value, _, _)
                                            | BoundAttempt(value, _, _, _, _)
                                            | BoundTryResult(value, _, _, _, _, _, _, _)
                                            | BoundAwait(_, value)
                                            | BoundFixedArrayRepeat(value, _) -> expressionFacts value
                                            | BoundBinary(left, _, right)
                                            | BoundCatch(left, _, right, _) -> nested [ left; right ]
                                            | BoundProduct(_, fields) -> fields |> List.map snd |> nested
                                            | BoundMatch(subject, _, arms, _) ->
                                                subject
                                                :: (arms
                                                    |> List.collect (fun arm ->
                                                        (arm.Condition |> Option.toList) @ [ arm.Value ]))
                                                |> nested
                                            | _ -> EffectFacts.none

                                        let rec statementFacts =
                                            function
                                            | BoundLocalDeclaration(_, _, value, _)
                                            | BoundAssignment(_, value, _)
                                            | BoundExpressionStatement(value, _)
                                            | BoundReturn(_, value, _) -> expressionFacts value
                                            | BoundFieldAssignment(target, value, _) ->
                                                many [ expressionFacts target; expressionFacts value ]
                                            | BoundIf(condition, yes, no, _) ->
                                                many
                                                    [ expressionFacts condition
                                                      yes |> List.map statementFacts |> many
                                                      no |> List.map statementFacts |> many ]
                                            | BoundWhile(condition, body, _) ->
                                                many
                                                    [ expressionFacts condition
                                                      body |> List.map statementFacts |> many ]
                                            | BoundLoop(body, _)
                                            | BoundAwaitFor(body, _)
                                            | BoundBlock(body, _) -> body |> List.map statementFacts |> many
                                            | BoundDefer(_, target, _, _) -> publishedEffectFacts visiting target
                                            | BoundUse(_, _, target, value, _) ->
                                                target
                                                |> CleanupTarget.functionId
                                                |> Option.map (publishedEffectFacts visiting)
                                                |> Option.defaultValue
                                                    { Domains = Set.empty
                                                      Blocking = BlockingPolicy.Blocking }
                                                |> EffectFacts.join (expressionFacts value)
                                            | _ -> EffectFacts.none

                                        function'.Body.Statements |> List.map statementFacts |> many

                            and bodyEffectFacts visiting functionId =
                                let functionId = canonicalFunction functionId

                                match bodyEffectFactsCache.TryGetValue functionId with
                                | true, result -> result
                                | _ ->
                                    let result = bodyEffectFactsCore visiting functionId

                                    if Set.isEmpty visiting then
                                        bodyEffectFactsCache[functionId] <- result

                                    result

                            and publishedEffectFacts visiting functionId =
                                let bodyFunctionId =
                                    Map.tryFind functionId applicationTemplatesById
                                    |> Option.defaultValue functionId

                                match Map.tryFind bodyFunctionId functionsById with
                                | None -> bodyEffectFacts visiting functionId
                                | Some function' ->
                                    let actual = bodyEffectFacts visiting functionId

                                    { Domains =
                                        if Set.isEmpty function'.Effects then
                                            actual.Domains
                                        else
                                            function'.Effects
                                      Blocking =
                                        if function'.Blocking = BlockingUnknown then
                                            actual.Blocking
                                        else
                                            function'.Blocking }

                            let effectSafeCache =
                                System.Collections.Generic.Dictionary<bool * FunctionId, bool>()

                            let rec effectSafeCore requirePure visiting functionId =
                                if Set.contains functionId visiting then
                                    true
                                else
                                    let bodyFunctionId =
                                        Map.tryFind functionId applicationTemplatesById
                                        |> Option.defaultValue functionId

                                    match Map.tryFind bodyFunctionId functionsById with
                                    | None ->
                                        importedSummary functionId
                                        |> Option.exists (fun (_, noAlloc, _, _, isPure, _, _) ->
                                            noAlloc && (not requirePure || isPure))
                                    | Some function' ->
                                        let visiting = Set.add functionId visiting

                                        let rec expressionSafe (expression: BoundExpression) =
                                            let many values = values |> List.forall expressionSafe

                                            match expression.Kind with
                                            | BoundAtomicOperation(_, _, arguments) -> many arguments && not requirePure
                                            | BoundBoxCreate _
                                            | BoundListReserve _
                                            | BoundListAdd _
                                            | BoundSmallListSet _ -> false
                                            | BoundCall(target, _, _, arguments) ->
                                                many arguments && effectSafe requirePure visiting target
                                            | BoundCallableCall(callable, _, _, arguments) ->
                                                many (callable :: arguments)
                                                && not requirePure
                                                && (tryDeclarationDefinition callable.Type
                                                    |> Option.exists (fun definition ->
                                                        match definition.Kind with
                                                        | CallableType contract -> contract.NoAlloc
                                                        | _ -> false))
                                            | BoundInterfaceCall(_, _, slot, _, _, arguments, _) ->
                                                many arguments
                                                && (semanticInterfaces
                                                    |> Seq.collect _.Methods
                                                    |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                                    |> Option.exists (fun method' ->
                                                        method'.NoAlloc && (not requirePure || method'.Pure)))
                                            | BoundUnary((BoundListDischargeRemaining | BoundSmallListDischargeRemaining | BoundSharedRelease | BoundWeakRelease),
                                                         nested) -> expressionSafe nested && not requirePure
                                            | BoundTransfer(_, _, nested)
                                            | BoundOpaquePack(_, nested)
                                            | BoundErasedPack(_, _, nested)
                                            | BoundPass(_, _, _, _, nested)
                                            | BoundUnary(_, nested)
                                            | BoundField(nested, _)
                                            | BoundIs(nested, _, _, _)
                                            | BoundFail(_, nested, _, _)
                                            | BoundAttempt(nested, _, _, _, _)
                                            | BoundTryResult(nested, _, _, _, _, _, _, _)
                                            | BoundAwait(_, nested) -> expressionSafe nested
                                            | BoundBinary(left, _, right) -> expressionSafe left && expressionSafe right
                                            | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                            | BoundFixedArray values -> many values
                                            | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                                            | BoundSumCase(_, _, values) -> many values
                                            | BoundMatch(subject, _, arms, _) ->
                                                expressionSafe subject
                                                && (arms
                                                    |> List.forall (fun arm ->
                                                        arm.Condition |> Option.forall expressionSafe
                                                        && expressionSafe arm.Value))
                                            | BoundCatch(value, _, handler, _) ->
                                                expressionSafe value && expressionSafe handler
                                            | _ -> true

                                        let rec statementSafe =
                                            function
                                            | BoundLocalDeclaration(_, _, value, _)
                                            | BoundAssignment(_, value, _)
                                            | BoundExpressionStatement(value, _)
                                            | BoundReturn(_, value, _) -> expressionSafe value
                                            | BoundFieldAssignment(target, value, _) ->
                                                expressionSafe target && expressionSafe value
                                            | BoundIf(condition, yes, no, _) ->
                                                expressionSafe condition
                                                && List.forall statementSafe yes
                                                && List.forall statementSafe no
                                            | BoundWhile(condition, body, _) ->
                                                expressionSafe condition && List.forall statementSafe body
                                            | BoundLoop(body, _)
                                            | BoundAwaitFor(body, _)
                                            | BoundBlock(body, _) -> List.forall statementSafe body
                                            | BoundDefer(_, target, _, _) -> effectSafe requirePure visiting target
                                            | BoundUse(_, _, target, value, _) ->
                                                expressionSafe value
                                                && (match target with
                                                    | StaticCleanupTarget target ->
                                                        effectSafe requirePure visiting target
                                                    | CallableEnvironmentCleanupTarget _ -> not requirePure)
                                            | _ -> true

                                        function'.Body.Statements |> List.forall statementSafe

                            and effectSafe requirePure visiting functionId =
                                let functionId = canonicalFunction functionId
                                let key = requirePure, functionId

                                match effectSafeCache.TryGetValue key with
                                | true, result -> result
                                | _ ->
                                    let result = effectSafeCore requirePure visiting functionId

                                    if Set.isEmpty visiting then
                                        effectSafeCache[key] <- result

                                    result

                            let solveBooleanSummary
                                (cache: System.Collections.Generic.Dictionary<'Key, bool>)
                                (key: FunctionId -> 'Key)
                                (evaluate: FunctionId -> bool)
                                =
                                let pending = System.Collections.Generic.Queue<FunctionId>()
                                let queued = System.Collections.Generic.HashSet<FunctionId>()

                                for functionId in summaryFunctionIds do
                                    cache[key functionId] <- true
                                    pending.Enqueue functionId
                                    queued.Add functionId |> ignore

                                while pending.Count > 0 do
                                    let functionId = pending.Dequeue()
                                    queued.Remove functionId |> ignore
                                    let cacheKey = key functionId
                                    let result = evaluate functionId

                                    if cache[cacheKey] <> result then
                                        cache[cacheKey] <- result

                                        for dependent in summaryDependents[functionId] do
                                            if queued.Add dependent then
                                                pending.Enqueue dependent

                            solveBooleanSummary cleanupSafeCache id (cleanupSafeCore Set.empty)

                            for requireNoPanic, requireNoTrap in [ true, false; false, true; true, true ] do
                                solveBooleanSummary
                                    bodyExitSafeCache
                                    (fun functionId -> requireNoPanic, requireNoTrap, functionId)
                                    (bodyExitSafeCore requireNoPanic requireNoTrap Set.empty)

                            for target, problem in patternCallChecks do
                                let interfaceSafe =
                                    semanticInterfaces
                                    |> Seq.collect _.Methods
                                    |> Seq.exists (fun method' -> method'.FunctionId = target && method'.NoPanic)

                                if not interfaceSafe && not (bodyExitSafe true false Set.empty target) then
                                    errors.Add problem

                            let pendingEffects = System.Collections.Generic.Queue<FunctionId>()
                            let queuedEffects = System.Collections.Generic.HashSet<FunctionId>()

                            for functionId in summaryFunctionIds do
                                bodyEffectFactsCache[functionId] <- EffectFacts.none
                                pendingEffects.Enqueue functionId
                                queuedEffects.Add functionId |> ignore

                            while pendingEffects.Count > 0 do
                                let functionId = pendingEffects.Dequeue()
                                queuedEffects.Remove functionId |> ignore
                                let result = bodyEffectFactsCore Set.empty functionId

                                if bodyEffectFactsCache[functionId] <> result then
                                    bodyEffectFactsCache[functionId] <- result

                                    for dependent in summaryDependents[functionId] do
                                        if queuedEffects.Add dependent then
                                            pendingEffects.Enqueue dependent

                            for requirePure in [ true; false ] do
                                solveBooleanSummary
                                    effectSafeCache
                                    (fun functionId -> requirePure, functionId)
                                    (effectSafeCore requirePure Set.empty)

                            let exitCeilings =
                                Seq.concat
                                    [ headers :> seq<FunctionHeader>
                                      collectionCleanupHeaders :> seq<FunctionHeader>
                                      syntheticHeaders :> seq<FunctionHeader> ]
                                |> Seq.map (fun header -> header.FunctionId, header)
                                |> Map.ofSeq

                            allBoundFunctions
                            |> Seq.iter (fun function' ->
                                match Map.tryFind function'.FunctionId exitCeilings with
                                | Some header when
                                    (header.NoPanic && not (bodyExitSafe true false Set.empty function'.FunctionId))
                                    || (header.NoTrap && not (bodyExitSafe false true Set.empty function'.FunctionId))
                                    ->
                                    errors.Add(
                                        diagnostic
                                            "SEM309"
                                            tree
                                            function'.Origin
                                            "function exceeds its no_panic/no_trap effect ceiling"
                                    )
                                | _ -> ())

                            allBoundFunctions
                            |> Seq.iter (fun function' ->
                                match Map.tryFind function'.FunctionId exitCeilings with
                                | Some header ->
                                    let actual = bodyEffectFacts Set.empty function'.FunctionId
                                    let domainCeiling = header.Pure || header.DeclaredEffects.DomainsSpecified

                                    if
                                        (domainCeiling
                                         && not (Set.isSubset actual.Domains header.DeclaredEffects.Domains))
                                        || (header.DeclaredEffects.Blocking
                                            |> Option.exists (fun ceiling ->
                                                not (BlockingPolicy.satisfies ceiling actual.Blocking)))
                                    then
                                        errors.Add(
                                            diagnostic
                                                "SEM310"
                                                tree
                                                function'.Origin
                                                "function exceeds its declared uses/Blocking effect ceiling"
                                        )
                                | None -> ())

                            allBoundFunctions
                            |> Seq.filter _.IsCleanup
                            |> Seq.filter (fun cleanup -> not (cleanupSafe Set.empty cleanup.FunctionId))
                            |> Seq.iter (fun cleanup ->
                                errors.Add(
                                    diagnostic
                                        "SEM168"
                                        tree
                                        cleanup.Origin
                                        "@cleanup must be transitively noalloc, no_panic, no_trap, and infallible"
                                ))

                            for conformance in semanticConformances do
                                let interface' = semanticInterfacesById[conformance.InterfaceId]

                                for slot, target in conformance.MethodBindings do
                                    match
                                        interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                    with
                                    | Some method' when
                                        functionsById.ContainsKey target
                                        && (let actualEffects = publishedEffectFacts Set.empty target

                                            (method'.Pure && not (effectSafe true Set.empty target))
                                            || (method'.NoAlloc && not (effectSafe false Set.empty target))
                                            || not (
                                                EffectFacts.within
                                                    { Domains = method'.Effects
                                                      Blocking = method'.Blocking }
                                                    actualEffects
                                            )
                                            || (method'.NoPanic && not (bodyExitSafe true false Set.empty target))
                                            || (method'.NoTrap && not (bodyExitSafe false true Set.empty target)))
                                        ->
                                        errors.Add(
                                            diagnostic
                                                "SEM191"
                                                tree
                                                functionsById[target].Origin
                                                "interface implementation exceeds its pure/noalloc effect ceiling"
                                        )
                                    | _ -> ()

                            allBoundFunctions
                            |> Seq.collect (fun function' ->
                                function'.Body.Statements |> List.collect BoundFlow.statementDeferredTargets)
                            |> Seq.distinct
                            |> Seq.filter (cleanupSafe Set.empty >> not)
                            |> Seq.iter (fun target ->
                                let thunk = functionsById[target]

                                errors.Add(
                                    diagnostic
                                        "SEM168"
                                        tree
                                        thunk.Origin
                                        "defer action must be transitively noalloc, no_panic, no_trap, and infallible"
                                ))

                            allBoundFunctions
                            |> Seq.collect (fun function' ->
                                function'.Body.Statements |> List.collect BoundFlow.statementDrainTargets)
                            |> Seq.distinct
                            |> Seq.filter (drainSafe Set.empty >> not)
                            |> Seq.iter (fun target ->
                                let consumer = functionsById[target]

                                errors.Add(
                                    diagnostic
                                        "SEM227"
                                        tree
                                        consumer.Origin
                                        "SmallList.Drain consumer must be transitively no_panic, no_trap, and infallible"
                                ))

                            let exactFunction functionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId
                                |> fun target -> Map.tryFind target functionsById

                            let interfaceTarget subject interfaceId interfaceArguments slot =
                                let matching =
                                    semanticConformances
                                    |> Seq.choose (fun conformance ->
                                        TypeNormalization.matchPattern
                                            typeCatalog
                                            conformance.TargetTypeId
                                            conformance.InterfaceArguments
                                            conformance.InterfaceId
                                            subject
                                            interfaceArguments
                                            interfaceId
                                            conformance.Parameters
                                        |> Option.filter (fun bindings ->
                                            conformancePrerequisitesSatisfied [] bindings conformance.Constraints
                                            && conformance.Parameters
                                               |> List.forall (fun parameter ->
                                                   Map.containsKey parameter.TypeId bindings))
                                        |> Option.map (fun bindings -> conformance, bindings))
                                    |> Seq.toList

                                let matchingById =
                                    matching
                                    |> List.map (fun (conformance, bindings) ->
                                        conformance.ConformanceId, (conformance, bindings))
                                    |> Map.ofList

                                Specialization.selectMostSpecific
                                    (fun conformanceId ->
                                        Map.tryFind conformanceId matchingById
                                        |> Option.bind (fst >> _.ParentConformanceId))
                                    (matchingById |> Map.keys |> Seq.toList)
                                |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)
                                |> Option.bind (fun (conformance, _) ->
                                    let slot = Map.tryFind slot applicationTemplatesById |> Option.defaultValue slot
                                    conformance.MethodBindings |> List.tryFind (fst >> (=) slot) |> Option.map snd)

                            let directTakenLocal (value: BoundExpression) =
                                match value with
                                | { Kind = BoundPass(index, Take, true, _, { Kind = BoundLocal local }) } ->
                                    Some(index, local)
                                | _ -> None

                            let directDisposition target =
                                match exactFunction target with
                                | Some function' when function'.FailureType.IsSome -> None
                                | Some function' when function'.IsCleanup -> Some(Discharged target)
                                | Some _ -> Some(Committed target)
                                | None ->
                                    allImportedFunctions
                                    |> List.tryFind (fun imported -> imported.FunctionId = target)
                                    |> Option.bind (fun imported ->
                                        if imported.FailureType.IsSome then None
                                        elif imported.IsCleanup then Some(Discharged target)
                                        else Some(Committed target))

                            let invocationDependencies =
                                Dictionary<FunctionId * int, Set<(FunctionId * int) * (FunctionId * int)>>()

                            let analyzeParameter (function': BoundFunction) (parameter: BoundParameter) =
                                let key =
                                    function'.FunctionId,
                                    (function'.Parameters
                                     |> List.findIndex (fun value -> value.LocalId = parameter.LocalId))

                                let rec analyzeExpression inFailurePayload (value: BoundExpression) =
                                    let many values =
                                        values
                                        |> List.map (analyzeExpression inFailurePayload)
                                        |> List.fold
                                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                                Set.union dispositions nextDispositions,
                                                Set.union dependencies nextDependencies)
                                            (Set.empty, Set.empty)

                                    let call target values =
                                        let mutable nested = many values

                                        for value in values do
                                            match value.Kind with
                                            | BoundPass(index,
                                                        Take,
                                                        _,
                                                        _,
                                                        { Kind = BoundClosedThunk(thunk, captures, _, _) }) ->
                                                for _, capture in captures do
                                                    match directTakenLocal capture with
                                                    | Some(captureIndex, local) when local = parameter.LocalId ->
                                                        match directDisposition target with
                                                        | Some disposition ->
                                                            nested <- Set.add disposition (fst nested), snd nested
                                                        | None ->
                                                            let known =
                                                                match invocationDependencies.TryGetValue key with
                                                                | true, values -> values
                                                                | _ -> Set.empty

                                                            invocationDependencies[key] <-
                                                                Set.add ((target, index), (thunk, captureIndex)) known
                                                    | _ -> ()
                                            | _ -> ()

                                        values
                                        |> List.choose directTakenLocal
                                        |> List.filter (snd >> (=) parameter.LocalId)
                                        |> List.fold
                                            (fun (dispositions, dependencies) (index, _) ->
                                                match directDisposition target with
                                                | Some disposition -> Set.add disposition dispositions, dependencies
                                                | None -> dispositions, Set.add (target, index) dependencies)
                                            nested

                                    match value.Kind with
                                    | BoundTransfer(true, _, { Kind = BoundLocal local }) when local = parameter.LocalId ->
                                        if inFailurePayload then
                                            Set.singleton Returned, Set.empty
                                        else
                                            Set.empty, Set.empty
                                    | BoundCall(target, _, _, values) -> call target values
                                    | BoundCallableCall(callable, _, _, values) ->
                                        let dispositions, dependencies = many (callable :: values)

                                        match directTakenLocal callable with
                                        | Some(_, local) when local = parameter.LocalId ->
                                            Set.add (Invoked parameter.Type) dispositions, dependencies
                                        | _ -> dispositions, dependencies
                                    | BoundListAdd(_, receiver, added, _, _, _, BoundPropagate _) ->
                                        let receiverDispositions, receiverDependencies =
                                            analyzeExpression false receiver

                                        let addedDispositions, addedDependencies = analyzeExpression true added

                                        Set.union receiverDispositions addedDispositions,
                                        Set.union receiverDependencies addedDependencies
                                    | BoundListAdd(_, receiver, added, _, _, _, BoundCapture) ->
                                        many [ receiver; added ]
                                    | BoundSmallListSet(receiver, index, added, _, _, _, BoundPropagate _) ->
                                        let receiverDispositions, receiverDependencies =
                                            analyzeExpression false receiver

                                        let indexDispositions, indexDependencies = analyzeExpression false index
                                        let addedDispositions, addedDependencies = analyzeExpression true added

                                        Set.unionMany [ receiverDispositions; indexDispositions; addedDispositions ],
                                        Set.unionMany [ receiverDependencies; indexDependencies; addedDependencies ]
                                    | BoundSmallListSet(receiver, index, added, _, _, _, BoundCapture) ->
                                        many [ receiver; index; added ]
                                    | BoundInterfaceCall(subject, interfaceId, slot, _, _, values, interfaceArguments) ->
                                        interfaceTarget subject interfaceId interfaceArguments slot
                                        |> Option.map (fun target -> call target values)
                                        |> Option.toList
                                        |> List.fold
                                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                                Set.union dispositions nextDispositions,
                                                Set.union dependencies nextDependencies)
                                            (many values)
                                    | BoundBoxCreate(_, _, values) ->
                                        let dispositions, dependencies = many values

                                        values
                                        |> List.choose directTakenLocal
                                        |> List.filter (snd >> (=) parameter.LocalId)
                                        |> List.fold
                                            (fun (dispositions, dependencies) _ ->
                                                Set.add Returned dispositions, dependencies)
                                            (dispositions, dependencies)
                                    | BoundStructuredCallbackScope(_, values) ->
                                        let dispositions, dependencies = many values

                                        values
                                        |> List.indexed
                                        |> List.choose (fun (index, value) ->
                                            match value.Kind with
                                            | BoundPass(_, Take, true, _, { Kind = BoundLocal local })
                                            | BoundTransfer(true, _, { Kind = BoundLocal local }) -> Some(index, local)
                                            | _ -> None)
                                        |> List.filter (snd >> (=) parameter.LocalId)
                                        |> List.fold
                                            (fun (dispositions, dependencies) (index, _) ->
                                                match index with
                                                | 1 ->
                                                    Set.add (EnvironmentDischarged parameter.Type) dispositions,
                                                    dependencies
                                                | 2 -> Set.add (Invoked parameter.Type) dispositions, dependencies
                                                | _ -> dispositions, dependencies)
                                            (dispositions, dependencies)
                                    | BoundFail(_, nested, _, BoundPropagate _) -> analyzeExpression true nested
                                    | BoundFail(_, nested, _, BoundCapture) -> analyzeExpression false nested
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundUnary(_, nested)
                                    | BoundField(nested, _)
                                    | BoundIs(nested, _, _, _) -> analyzeExpression inFailurePayload nested
                                    | BoundBinary(left, _, right) -> many [ left; right ]
                                    | BoundProduct(_, fields) -> fields |> List.map snd |> many
                                    | BoundFixedArray values -> many values
                                    | BoundFixedArrayRepeat(value, _) -> analyzeExpression inFailurePayload value
                                    | BoundSumCase(_, _, values) -> many values
                                    | BoundMatch(subject, _, arms, _) ->
                                        subject
                                        :: (arms
                                            |> List.collect (fun arm ->
                                                (arm.Condition |> Option.toList) @ [ arm.Value ]))
                                        |> many
                                    | BoundCatch(value, _, handler, _) -> many [ value; handler ]
                                    | BoundTryResult(({ Kind = BoundLocal local } as nested),
                                                     _,
                                                     _,
                                                     _,
                                                     _,
                                                     _,
                                                     _,
                                                     BoundPropagate _) when local = parameter.LocalId ->
                                        let dispositions, dependencies = analyzeExpression inFailurePayload nested
                                        Set.add Returned dispositions, dependencies
                                    | BoundAttempt(nested, _, _, _, _)
                                    | BoundTryResult(nested, _, _, _, _, _, _, _)
                                    | BoundAwait(_, nested) -> analyzeExpression inFailurePayload nested
                                    | _ -> Set.empty, Set.empty

                                let rec statement =
                                    function
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> analyzeExpression false value
                                    | BoundFieldAssignment(target, value, _) ->
                                        let firstDispositions, firstDependencies = analyzeExpression false target
                                        let secondDispositions, secondDependencies = analyzeExpression false value

                                        Set.union firstDispositions secondDispositions,
                                        Set.union firstDependencies secondDependencies
                                    | BoundIf(condition, yes, no, _) ->
                                        sequence (BoundExpressionStatement(condition, condition.Origin) :: yes @ no)
                                    | BoundWhile(condition, body, _) ->
                                        sequence (BoundExpressionStatement(condition, condition.Origin) :: body)
                                    | BoundLoop(body, _)
                                    | BoundAwaitFor(body, _)
                                    | BoundBlock(body, _) -> sequence body
                                    | BoundUse(_, _, target, value, _) ->
                                        let dispositions, dependencies = analyzeExpression false value

                                        match value.Kind with
                                        | BoundLocal local
                                        | BoundTransfer(true, _, { Kind = BoundLocal local }) when
                                            local = parameter.LocalId
                                            ->
                                            let disposition =
                                                match target with
                                                | StaticCleanupTarget target -> Discharged target
                                                | CallableEnvironmentCleanupTarget typeId ->
                                                    EnvironmentDischarged typeId

                                            Set.add disposition dispositions, dependencies
                                        | _ ->
                                            match value.Kind with
                                            | BoundUnary(BoundOwnedArrayFromList,
                                                         { Kind = BoundPass(_,
                                                                            Take,
                                                                            true,
                                                                            _,
                                                                            { Kind = BoundLocal local }) }) when
                                                local = parameter.LocalId
                                                ->
                                                Set.add (Transferred value.Type) dispositions, dependencies
                                            | _ -> dispositions, dependencies
                                    | BoundDefer(_, target, captures, _) when
                                        captures
                                        |> List.exists (fun (local, mode, _, _) ->
                                            local = parameter.LocalId && mode = Take)
                                        ->
                                        (directDisposition target |> Option.toList |> Set.ofList), Set.empty
                                    | _ -> Set.empty, Set.empty

                                and sequence statements =
                                    statements
                                    |> List.map statement
                                    |> List.fold
                                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                            Set.union dispositions nextDispositions,
                                            Set.union dependencies nextDependencies)
                                        (Set.empty, Set.empty)

                                sequence function'.Body.Statements

                            let requiredParameters (function': BoundFunction) =
                                function'.Parameters
                                |> List.mapi (fun index parameter -> index, parameter)
                                |> List.filter (fun (_, parameter) ->
                                    function'.FailureType.IsSome
                                    && parameter.Mode = Take
                                    && not (isDispositionCopy parameter.Type))

                            let analyses =
                                allBoundFunctions
                                |> List.collect (fun function' ->
                                    requiredParameters function'
                                    |> List.map (fun (index, parameter) ->
                                        (function'.FunctionId, index), analyzeParameter function' parameter))
                                |> Map.ofList

                            let dispositionOwnerTypes =
                                allBoundFunctions
                                |> List.collect (fun function' ->
                                    requiredParameters function'
                                    |> List.map (fun (index, parameter) ->
                                        (function'.FunctionId, index), parameter.Type))
                                |> Map.ofList

                            let initialSummaries =
                                [ yield! allImportedFunctions; yield! importedTemplates |> List.map _.Function ]
                                |> List.collect (fun imported ->
                                    imported.TakeFailureDispositions
                                    |> List.map (fun (index, values) ->
                                        (imported.FunctionId, index), Set.ofList values))
                                |> List.fold (fun state (key, values) -> Map.add key values state) Map.empty

                            let summaries =
                                OwnershipObligations.resolveTakeFailureDispositions
                                    (fun (target, index) ->
                                        Map.tryFind target applicationTemplatesById |> Option.defaultValue target,
                                        index)
                                    directDisposition
                                    (invocationDependencies
                                     |> Seq.map (fun pair -> pair.Key, pair.Value)
                                     |> Map.ofSeq)
                                    dispositionOwnerTypes
                                    initialSummaries
                                    analyses

                            let finalizeFunction (function': BoundFunction) =
                                let actualEffects = bodyEffectFacts Set.empty function'.FunctionId

                                let declaredEffects =
                                    Map.tryFind function'.FunctionId exitCeilings
                                    |> Option.map _.DeclaredEffects
                                    |> Option.defaultValue
                                        { Domains = Set.empty
                                          DomainsSpecified = false
                                          Blocking = None }

                                let publishedEffects =
                                    if declaredEffects.DomainsSpecified || function'.Pure then
                                        declaredEffects.Domains
                                    else
                                        actualEffects.Domains

                                let publishedBlocking =
                                    declaredEffects.Blocking |> Option.defaultValue actualEffects.Blocking

                                let dispositions =
                                    requiredParameters function'
                                    |> List.map (fun (index, parameter) ->
                                        let key = function'.FunctionId, index

                                        let values =
                                            match Map.tryFind key analyses with
                                            | Some(_, dependencies) when
                                                dependencies
                                                |> Set.forall (fun dependency ->
                                                    let target, index = dependency

                                                    let target =
                                                        Map.tryFind target applicationTemplatesById
                                                        |> Option.defaultValue target

                                                    Map.tryFind (target, index) summaries
                                                    |> Option.exists (Set.isEmpty >> not))
                                                ->
                                                Map.tryFind key summaries |> Option.defaultValue Set.empty
                                            | _ -> Set.empty

                                        if values.IsEmpty then
                                            errors.Add(
                                                diagnostic
                                                    "SEM174"
                                                    tree
                                                    parameter.Origin
                                                    $"fallible Take owner '{parameter.Name}' has no verified Returned, Transferred, Discharged, or Committed disposition"
                                            )

                                        index, values |> Set.toList)

                                { function' with
                                    Pure = function'.Pure || effectSafe true Set.empty function'.FunctionId
                                    NoAlloc =
                                        function'.NoAlloc
                                        || (function'.IsCleanup && cleanupSafe Set.empty function'.FunctionId)
                                        || effectSafe false Set.empty function'.FunctionId
                                    NonBlocking = publishedBlocking = BlockingPolicy.NonBlocking
                                    Effects = publishedEffects
                                    Blocking = publishedBlocking
                                    TakeFailureDispositions = dispositions }

                            let effectFinalizedFunctions = functions |> Seq.map finalizeFunction |> Seq.toList

                            let effectFinalizedFunctionTemplates =
                                functionTemplates
                                |> Seq.map (fun template ->
                                    { template with
                                        Function = finalizeFunction template.Function })
                                |> Seq.toList

                            for template in effectFinalizedFunctionTemplates do
                                template.GenerativeParameter
                                |> Option.iter (fun marker ->
                                    let invalidCarrierDisposition =
                                        template.Function.Parameters
                                        |> List.tryFindIndex (fun parameter ->
                                            TypeDefinitions.containsGenerativeType
                                                generativeFacts
                                                marker
                                                parameter.Type)
                                        |> Option.bind (fun index ->
                                            template.Function.TakeFailureDispositions
                                            |> List.tryFind (fst >> (=) index))
                                        |> Option.exists (fun (_, dispositions) ->
                                            dispositions
                                            |> List.exists (function
                                                | Discharged _
                                                | EnvironmentDischarged _
                                                | Committed _
                                                | Invoked _ -> false
                                                | Returned
                                                | Transferred _ -> true))

                                    if invalidCarrierDisposition then
                                        errors.Add(
                                            diagnostic
                                                "SEM309"
                                                tree
                                                template.Function.Origin
                                                "generative callback ownership cannot escape on typed failure"
                                        ))

                            let fieldNames: Map<FieldId, string> =
                                definitionsById
                                |> Map.values
                                |> Seq.collect (fun (definition: SemanticTypeDefinition) ->
                                    definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                |> Seq.map (fun (field: SemanticField) -> field.FieldId, field.Name)
                                |> Map.ofSeq

                            let inferAccessSummary (function': BoundFunction) =
                                let offset = if function'.HasReceiver then 1 else 0

                                let roots =
                                    function'.Parameters
                                    |> List.indexed
                                    |> List.map (fun (index, parameter) ->
                                        parameter.LocalId,
                                        { Root =
                                            if function'.HasReceiver && index = 0 then
                                                ReceiverRoot
                                            else
                                                ParameterRoot(index - offset)
                                          Path = [] })
                                    |> Map.ofList

                                let rec place (expression: BoundExpression) =
                                    match expression.Kind with
                                    | BoundLocal local -> Map.tryFind local roots
                                    | BoundField(parent, field) ->
                                        Option.map2
                                            (fun parent name ->
                                                { parent with
                                                    Path = parent.Path @ [ name ] })
                                            (place parent)
                                            (Map.tryFind field fieldNames)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundTransfer(_, _, nested) -> place nested
                                    | _ -> None

                                let accesses = ResizeArray<BoundaryAccess>()

                                let normalize target =
                                    let rootType =
                                        match target.Root with
                                        | ReceiverRoot when function'.HasReceiver ->
                                            function'.Parameters |> List.tryHead |> Option.map _.Type
                                        | ParameterRoot index when index >= 0 ->
                                            function'.Parameters |> List.tryItem (index + offset) |> Option.map _.Type
                                        | _ -> None

                                    let rec visiblePath typeId accepted remaining =
                                        match remaining, Map.tryFind typeId definitionsById with
                                        | [], _ -> accepted
                                        | _, Some { Kind = OpaqueType _ } -> accepted
                                        | name :: rest, Some definition ->
                                            definition.Fields
                                            |> List.tryFind (fun field -> field.Name = name)
                                            |> Option.map (fun field ->
                                                visiblePath field.Type (accepted @ [ name ]) rest)
                                            |> Option.defaultValue accepted
                                        | _ -> accepted

                                    { target with
                                        Path =
                                            rootType
                                            |> Option.map (fun typeId -> visiblePath typeId [] target.Path)
                                            |> Option.defaultValue target.Path }

                                function'.Parameters
                                |> List.indexed
                                |> List.iter (fun (index, parameter) ->
                                    if parameter.Mode = Take then
                                        accesses.Add
                                            { AccessKind = AccessTake
                                              Target =
                                                normalize
                                                    { Root =
                                                        if function'.HasReceiver && index = 0 then
                                                            ReceiverRoot
                                                        else
                                                            ParameterRoot(index - offset)
                                                      Path = [] } })

                                let add kind expression =
                                    place expression
                                    |> Option.iter (fun target ->
                                        let mode =
                                            match target.Root with
                                            | ReceiverRoot when function'.HasReceiver ->
                                                function'.Parameters |> List.tryHead |> Option.map _.Mode
                                            | ParameterRoot index when index >= 0 ->
                                                function'.Parameters
                                                |> List.tryItem (index + offset)
                                                |> Option.map _.Mode
                                            | _ -> None

                                        let kind =
                                            match mode, kind with
                                            | Some Look, _ -> AccessLook
                                            | Some Change, (AccessTake | AccessInvalidate) -> AccessChange
                                            | _ -> kind

                                        accesses.Add
                                            { AccessKind = kind
                                              Target = normalize target })

                                let rec expression (value: BoundExpression) =
                                    let many values = values |> List.iter expression

                                    match value.Kind with
                                    | BoundLocal _
                                    | BoundField _ -> add AccessLook value
                                    | BoundTransfer(true, _, nested) -> add AccessTake nested
                                    | BoundTransfer(false, _, nested) -> expression nested
                                    | BoundPass(_, mode, _, _, nested) ->
                                        match mode with
                                        | Look -> add AccessLook nested
                                        | Change -> add AccessChange nested
                                        | Take -> add AccessTake nested
                                    | BoundCall(_, _, _, values)
                                    | BoundInterfaceCall(_, _, _, _, _, values, _)
                                    | BoundAtomicOperation(_, _, values)
                                    | BoundBoxCreate(_, _, values)
                                    | BoundSumCase(_, _, values)
                                    | BoundFixedArray values -> many values
                                    | BoundClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> expression)
                                    | BoundListReserve(left, right, _)
                                    | BoundBinary(left, _, right)
                                    | BoundCatch(left, _, right, _) -> many [ left; right ]
                                    | BoundListAdd(_, receiver, item, _, _, _, _) ->
                                        add AccessChange receiver
                                        expression item
                                    | BoundSmallListSet(receiver, index, item, _, _, _, _) ->
                                        add AccessChange receiver
                                        many [ index; item ]
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundUnary(_, nested)
                                    | BoundIs(nested, _, _, _)
                                    | BoundFail(_, nested, _, _)
                                    | BoundAttempt(nested, _, _, _, _)
                                    | BoundTryResult(nested, _, _, _, _, _, _, _)
                                    | BoundAwait(_, nested) -> expression nested
                                    | BoundProduct(_, fields) -> fields |> List.iter (snd >> expression)
                                    | BoundFixedArrayRepeat(nested, _) -> expression nested
                                    | BoundMatch(subject, _, arms, _) ->
                                        expression subject

                                        arms
                                        |> List.iter (fun arm ->
                                            arm.Condition |> Option.iter expression
                                            expression arm.Value)
                                    | _ -> ()

                                let rec statement =
                                    function
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _)
                                    | BoundUse(_, _, _, value, _) -> expression value
                                    | BoundAssignment(local, value, _) ->
                                        Map.tryFind local roots
                                        |> Option.iter (fun target ->
                                            accesses.Add
                                                { AccessKind = AccessChange
                                                  Target = normalize target })

                                        expression value
                                    | BoundFieldAssignment(target, value, _) ->
                                        add AccessChange target
                                        expression value
                                    | BoundIf(condition, yes, no, _) ->
                                        expression condition
                                        (yes @ no) |> List.iter statement
                                    | BoundWhile(condition, body, _) ->
                                        expression condition
                                        body |> List.iter statement
                                    | BoundLoop(body, _)
                                    | BoundAwaitFor(body, _)
                                    | BoundBlock(body, _) -> body |> List.iter statement
                                    | BoundDefer(_, _, captures, _) ->
                                        captures
                                        |> List.iter (fun (local, mode, _, _) ->
                                            Map.tryFind local roots
                                            |> Option.iter (fun target ->
                                                accesses.Add
                                                    { AccessKind =
                                                        match mode with
                                                        | Look -> AccessLook
                                                        | Change -> AccessChange
                                                        | Take -> AccessTake
                                                      Target = normalize target }))
                                    | _ -> ()

                                function'.Body.Statements |> List.iter statement
                                let inferred = accesses |> Seq.toList |> AccessSummary.create

                                if
                                    function'.AccessSummary <> AccessSummary.independent
                                    && not (AccessSummary.refines function'.AccessSummary inferred)
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM201"
                                            tree
                                            function'.Origin
                                            $"declared access summary for '{function'.Name}' does not cover its body"
                                    )

                                { function' with
                                    AccessSummary =
                                        if function'.AccessSummary = AccessSummary.independent then
                                            inferred
                                        else
                                            function'.AccessSummary }

                            let accessFinalizedFunctions =
                                effectFinalizedFunctions |> List.map inferAccessSummary

                            let accessFinalizedFunctionTemplates =
                                effectFinalizedFunctionTemplates
                                |> List.map (fun template ->
                                    { template with
                                        Function = inferAccessSummary template.Function })

                            let executionHeaders =
                                Seq.concat
                                    [ headers :> seq<FunctionHeader>
                                      collectionCleanupHeaders :> seq<FunctionHeader>
                                      syntheticHeaders :> seq<FunctionHeader> ]
                                |> Seq.map (fun header -> header.FunctionId, header.ExecutionCeiling)
                                |> Map.ofSeq

                            let rec expressionCalls (expression: BoundExpression) =
                                let many values = values |> List.collect expressionCalls

                                match expression.Kind with
                                | BoundCall(target, _, _, values) -> target :: many values
                                | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                                | BoundInterfaceCall(_, _, target, _, _, values, _) -> target :: many values
                                | BoundAtomicOperation(_, _, values) -> many values
                                | BoundBoxCreate(_, _, values)
                                | BoundSumCase(_, _, values)
                                | BoundFixedArray values -> many values
                                | BoundListReserve(left, right, _)
                                | BoundBinary(left, _, right)
                                | BoundCatch(left, _, right, _) -> many [ left; right ]
                                | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                                | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                    many [ receiver; index; value ]
                                | BoundTransfer(_, _, value)
                                | BoundPass(_, _, _, _, value)
                                | BoundOpaquePack(_, value)
                                | BoundErasedPack(_, _, value)
                                | BoundUnary(_, value)
                                | BoundField(value, _)
                                | BoundIs(value, _, _, _)
                                | BoundFail(_, value, _, _)
                                | BoundAttempt(value, _, _, _, _)
                                | BoundTryResult(value, _, _, _, _, _, _, _)
                                | BoundAwait(_, value) -> expressionCalls value
                                | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionCalls)
                                | BoundFixedArrayRepeat(value, _) -> expressionCalls value
                                | BoundMatch(subject, _, arms, _) ->
                                    expressionCalls subject
                                    @ (arms
                                       |> List.collect (fun arm ->
                                           (arm.Condition |> Option.toList |> List.collect expressionCalls)
                                           @ expressionCalls arm.Value))
                                | _ -> []

                            let rec statementCalls statement =
                                match statement with
                                | BoundLocalDeclaration(_, _, value, _)
                                | BoundAssignment(_, value, _)
                                | BoundExpressionStatement(value, _)
                                | BoundReturn(_, value, _)
                                | BoundUse(_, _, _, value, _) -> expressionCalls value
                                | BoundFieldAssignment(left, right, _) -> expressionCalls left @ expressionCalls right
                                | BoundIf(condition, yes, no, _) ->
                                    expressionCalls condition @ ((yes @ no) |> List.collect statementCalls)
                                | BoundWhile(condition, body, _) ->
                                    expressionCalls condition @ (body |> List.collect statementCalls)
                                | BoundLoop(body, _)
                                | BoundAwaitFor(body, _)
                                | BoundBlock(body, _) -> body |> List.collect statementCalls
                                | BoundDefer(_, target, _, _) -> [ target ]
                                | _ -> []

                            let rec statementCallableFacts statement =
                                let join (leftExecution, leftHost) (rightExecution, rightHost) =
                                    Execution.join leftExecution rightExecution, leftHost || rightHost

                                let many statements =
                                    statements
                                    |> List.fold
                                        (fun facts statement -> join facts (statementCallableFacts statement))
                                        (Direct, false)

                                match statement with
                                | BoundLocalDeclaration(_, _, value, _)
                                | BoundAssignment(_, value, _)
                                | BoundExpressionStatement(value, _)
                                | BoundReturn(_, value, _)
                                | BoundUse(_, _, _, value, _) -> expressionCallableFacts value
                                | BoundFieldAssignment(left, right, _) ->
                                    join (expressionCallableFacts left) (expressionCallableFacts right)
                                | BoundIf(condition, yes, no, _) ->
                                    join (expressionCallableFacts condition) (many (yes @ no))
                                | BoundWhile(condition, body, _) -> join (expressionCallableFacts condition) (many body)
                                | BoundLoop(body, _)
                                | BoundAwaitFor(body, _)
                                | BoundBlock(body, _) -> many body
                                | _ -> Direct, false

                            let externalExecutions = Dictionary<FunctionId, ExecutionKind>()
                            let externalRuntimeHosts = Dictionary<FunctionId, bool>()

                            allImportedFunctions
                            |> List.iter (fun function' ->
                                externalExecutions[function'.FunctionId] <- function'.ActualExecution

                                externalRuntimeHosts[function'.FunctionId] <- function'.EntersRuntimeHost)

                            importedTemplates
                            |> List.iter (fun template ->
                                externalExecutions[template.Function.FunctionId] <- template.Function.ActualExecution

                                externalRuntimeHosts[template.Function.FunctionId] <-
                                    template.Function.EntersRuntimeHost)

                            semanticInterfaces
                            |> Seq.collect _.Methods
                            |> Seq.iter (fun method' ->
                                externalExecutions[method'.FunctionId] <- method'.Execution
                                externalRuntimeHosts[method'.FunctionId] <- method'.EntersRuntimeHost)

                            let allEffectFinalized =
                                accessFinalizedFunctions
                                @ (accessFinalizedFunctionTemplates |> List.map _.Function)

                            let equations =
                                (allEffectFinalized
                                 |> List.map (fun function' ->
                                     let callableExecution, callableRuntimeHost =
                                         function'.Body.Statements
                                         |> List.fold
                                             (fun (execution, entersHost) statement ->
                                                 let nestedExecution, nestedEntersHost =
                                                     statementCallableFacts statement

                                                 Execution.join execution nestedExecution,
                                                 entersHost || nestedEntersHost)
                                             (Direct, false)

                                     { FunctionId = function'.FunctionId
                                       Ceiling =
                                         Map.tryFind function'.FunctionId executionHeaders
                                         |> Option.defaultValue Inferred
                                       Calls =
                                         if function'.ConcurrencyPrimitive = Some RuntimeHostEntry then
                                             []
                                         else
                                             function'.Body.Statements |> List.collect statementCalls |> List.distinct
                                       Intrinsic =
                                         if function'.ConcurrencyPrimitive = Some RuntimeHostEntry then
                                             Direct
                                         else
                                             Execution.join
                                                 (function'.CompilerPrimitive
                                                  |> Option.map CompilerPrimitive.execution
                                                  |> Option.defaultValue Direct)
                                                 callableExecution
                                       EntersRuntimeHost =
                                         function'.ConcurrencyPrimitive = Some RuntimeHostEntry || callableRuntimeHost }))
                                @ ((FunctionApplications.drafts functionApplicationState)
                                   |> Seq.map (fun application ->
                                       { FunctionId = application.FunctionId
                                         Ceiling = Inferred
                                         Calls = [ application.Template.FunctionId ]
                                         Intrinsic = Direct
                                         EntersRuntimeHost = false })
                                   |> Seq.toList)

                            let inferredExecutions =
                                Execution.infer externalExecutions equations
                                |> List.map (fun (functionId, actual, ceiling) -> functionId, (actual, ceiling))
                                |> Map.ofList

                            let runtimeHostEntries =
                                Execution.inferRuntimeHostEntries externalExecutions externalRuntimeHosts equations
                                |> Map.ofList

                            let withExecution (function': BoundFunction) =
                                let actual, ceiling =
                                    Map.tryFind function'.FunctionId inferredExecutions
                                    |> Option.defaultValue (Direct, Inferred)

                                if not (Execution.satisfies ceiling actual) then
                                    errors.Add(
                                        diagnostic
                                            "SEM229"
                                            tree
                                            function'.Origin
                                            $"function execution {actual} does not satisfy its {ceiling} ceiling"
                                    )

                                if
                                    actual = Suspending
                                    && Map.tryFind function'.FunctionId runtimeHostEntries = Some true
                                    && function'.ConcurrencyPrimitive <> Some RuntimeHostEntry
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM319"
                                            tree
                                            function'.Origin
                                            "a suspending RuntimeHost activation cannot enter another RuntimeHost"
                                    )

                                if ceiling = AdmitsSelectable && actual = Selectable then
                                    errors.Add(
                                        diagnostic
                                            "SEM310"
                                            tree
                                            function'.Origin
                                            "body-bearing functions infer selectable execution; remove redundant 'suspends'"
                                    )

                                { function' with
                                    ActualExecution = actual
                                    PublishedExecution = Execution.published ceiling actual
                                    EntersRuntimeHost =
                                        Map.tryFind function'.FunctionId runtimeHostEntries |> Option.defaultValue false }

                            let finalizedFunctions = accessFinalizedFunctions |> List.map withExecution

                            let finalizedFunctionTemplates =
                                accessFinalizedFunctionTemplates
                                |> List.map (fun template ->
                                    { template with
                                        Function = withExecution template.Function })

                            let templateExecutions =
                                finalizedFunctionTemplates
                                |> List.map (fun template -> template.Function.FunctionId, template.Function)
                                |> Map.ofList

                            let publishedExecutions =
                                Seq.concat
                                    [ finalizedFunctions
                                      |> Seq.map (fun function' -> function'.FunctionId, function'.PublishedExecution)
                                      finalizedFunctionTemplates
                                      |> Seq.map (fun template ->
                                          template.Function.FunctionId, template.Function.PublishedExecution)
                                      allImportedFunctions
                                      |> Seq.map (fun function' -> function'.FunctionId, function'.Execution)
                                      (FunctionApplications.drafts functionApplicationState)
                                      |> Seq.map (fun application ->
                                          application.FunctionId,
                                          (Map.tryFind application.Template.FunctionId templateExecutions
                                           |> Option.map _.PublishedExecution
                                           |> Option.defaultWith (fun () ->
                                               match application.Template.ExecutionCeiling with
                                               | Inferred -> Direct
                                               | AdmitsSelectable -> Selectable
                                               | RequiresSuspending -> Suspending)))
                                      semanticInterfaces
                                      |> Seq.collect _.Methods
                                      |> Seq.map (fun method' -> method'.FunctionId, method'.Execution) ]
                                |> Map.ofSeq

                            let executionName target =
                                Map.tryFind target functionsById
                                |> Option.map _.Name
                                |> Option.orElseWith (fun () ->
                                    allImportedFunctions
                                    |> List.tryFind (fun function' -> function'.FunctionId = target)
                                    |> Option.map _.Name)
                                |> Option.orElseWith (fun () ->
                                    importedTemplates
                                    |> List.tryFind (fun template -> template.Function.FunctionId = target)
                                    |> Option.map _.Function.Name)
                                |> Option.orElseWith (fun () ->
                                    semanticInterfaces
                                    |> Seq.collect _.Methods
                                    |> Seq.tryFind (fun method' -> method'.FunctionId = target)
                                    |> Option.map _.Name)
                                |> Option.defaultValue $"function#{FunctionId.value target}"

                            let publishedRuntimeHostEntries =
                                Seq.concat
                                    [ semanticInterfaces
                                      |> Seq.collect _.Methods
                                      |> Seq.map (fun method' -> method'.FunctionId, method'.EntersRuntimeHost)
                                      finalizedFunctions
                                      |> Seq.map (fun function' -> function'.FunctionId, function'.EntersRuntimeHost)
                                      finalizedFunctionTemplates
                                      |> Seq.map (fun template ->
                                          template.Function.FunctionId, template.Function.EntersRuntimeHost)
                                      importedTemplates
                                      |> Seq.map (fun template ->
                                          template.Function.FunctionId, template.Function.EntersRuntimeHost)
                                      (FunctionApplications.drafts functionApplicationState)
                                      |> Seq.map (fun application ->
                                          application.FunctionId,
                                          (Map.tryFind application.FunctionId runtimeHostEntries
                                           |> Option.defaultValue false))
                                      allImportedFunctions
                                      |> Seq.map (fun function' -> function'.FunctionId, function'.EntersRuntimeHost) ]
                                |> Map.ofSeq

                            for conformance in semanticConformances do
                                let interface' = semanticInterfacesById[conformance.InterfaceId]

                                for slot, target in conformance.MethodBindings do
                                    match
                                        interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                    with
                                    | Some method' ->
                                        let actual =
                                            Map.tryFind target publishedExecutions |> Option.defaultValue Direct

                                        if method'.Execution <> Selectable && actual <> method'.Execution then
                                            errors.Add(
                                                diagnostic
                                                    "SEM233"
                                                    tree
                                                    (Map.tryFind target functionsById
                                                     |> Option.map _.Origin
                                                     |> Option.defaultValue (TextRange.create 0 0))
                                                    $"interface member '{method'.Name}' requires {method'.Execution} execution but implementation publishes {actual}"
                                            )

                                        let actualRuntimeHostEntry = Map.tryFind target publishedRuntimeHostEntries

                                        if actualRuntimeHostEntry <> Some method'.EntersRuntimeHost then
                                            errors.Add(
                                                diagnostic
                                                    "SEM319"
                                                    tree
                                                    (Map.tryFind target functionsById
                                                     |> Option.map _.Origin
                                                     |> Option.defaultValue (TextRange.create 0 0))
                                                    $"interface member '{method'.Name}' publishes RuntimeHost entry {method'.EntersRuntimeHost}, but implementation '{executionName target}' publishes {actualRuntimeHostEntry}"
                                            )
                                    | None -> ()

                            let rec validateAwaitExpression awaitFor awaited (expression: BoundExpression) =
                                let many values =
                                    values |> List.iter (validateAwaitExpression awaitFor None)

                                let validateCall target =
                                    let execution = Map.tryFind target publishedExecutions |> Option.defaultValue Direct

                                    let loopAwait =
                                        match awaited with
                                        | Some(AwaitForProtocol selected) -> awaitFor && selected = target
                                        | _ -> false

                                    let selectedAwait = awaited.IsSome

                                    if execution <> Direct && not selectedAwait then
                                        errors.Add(
                                            diagnostic
                                                "SEM230"
                                                tree
                                                expression.Origin
                                                $"call to '{executionName target}' has {execution} execution and requires source await"
                                        )
                                    elif execution = Direct && selectedAwait && not loopAwait then
                                        errors.Add(
                                            diagnostic
                                                "SEM231"
                                                tree
                                                expression.Origin
                                                $"call to '{executionName target}' is Direct and cannot suspend"
                                        )

                                match expression.Kind with
                                | BoundAwait(site, value) ->
                                    if
                                        (match site with
                                         | AwaitForProtocol _ -> true
                                         | _ -> false)
                                        && not awaitFor
                                    then
                                        errors.Add(
                                            diagnostic
                                                "SEM232"
                                                tree
                                                expression.Origin
                                                "await-for protocol selection is only valid in an await-for loop"
                                        )

                                    match value.Kind with
                                    | BoundCall _
                                    | BoundCallableCall _
                                    | BoundInterfaceCall _ -> validateAwaitExpression awaitFor (Some site) value
                                    | _ ->
                                        errors.Add(
                                            diagnostic
                                                "SEM232"
                                                tree
                                                expression.Origin
                                                "await requires one selected callable operation"
                                        )

                                        validateAwaitExpression awaitFor None value
                                | BoundCall(target, _, _, values) ->
                                    validateCall target
                                    many values
                                | BoundCallableCall(callable, _, _, values) ->
                                    let execution =
                                        tryDeclarationDefinition callable.Type
                                        |> Option.bind (fun definition ->
                                            match definition.Kind with
                                            | CallableType contract -> Some contract.Execution
                                            | _ -> None)
                                        |> Option.defaultValue Direct

                                    if execution <> Direct && awaited.IsNone then
                                        errors.Add(
                                            diagnostic
                                                "SEM230"
                                                tree
                                                expression.Origin
                                                $"callable has {execution} execution and requires source await"
                                        )
                                    elif execution = Direct && awaited.IsSome then
                                        errors.Add(
                                            diagnostic "SEM231" tree expression.Origin "Direct callable cannot suspend"
                                        )

                                    validateAwaitExpression awaitFor None callable
                                    many values
                                | BoundInterfaceCall(_, _, target, _, _, values, _) ->
                                    validateCall target
                                    many values
                                | BoundBoxCreate(_, _, values)
                                | BoundAtomicOperation(_, _, values)
                                | BoundSumCase(_, _, values)
                                | BoundFixedArray values -> many values
                                | BoundListReserve(left, right, _)
                                | BoundBinary(left, _, right)
                                | BoundCatch(left, _, right, _) -> many [ left; right ]
                                | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                                | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                    many [ receiver; index; value ]
                                | BoundTransfer(_, _, value)
                                | BoundPass(_, _, _, _, value)
                                | BoundOpaquePack(_, value)
                                | BoundErasedPack(_, _, value)
                                | BoundUnary(_, value)
                                | BoundField(value, _)
                                | BoundIs(value, _, _, _)
                                | BoundFail(_, value, _, _)
                                | BoundAttempt(value, _, _, _, _)
                                | BoundTryResult(value, _, _, _, _, _, _, _) ->
                                    validateAwaitExpression awaitFor None value
                                | BoundProduct(_, fields) ->
                                    fields |> List.iter (snd >> validateAwaitExpression awaitFor None)
                                | BoundFixedArrayRepeat(value, _) -> validateAwaitExpression awaitFor None value
                                | BoundMatch(subject, _, arms, _) ->
                                    validateAwaitExpression awaitFor None subject

                                    arms
                                    |> List.iter (fun arm ->
                                        arm.Condition |> Option.iter (validateAwaitExpression awaitFor None)
                                        validateAwaitExpression awaitFor None arm.Value)
                                | _ -> ()

                            let rec validateAwaitStatement awaitFor statement =
                                match statement with
                                | BoundLocalDeclaration(_, _, value, _)
                                | BoundAssignment(_, value, _)
                                | BoundExpressionStatement(value, _)
                                | BoundReturn(_, value, _)
                                | BoundUse(_, _, _, value, _) -> validateAwaitExpression awaitFor None value
                                | BoundFieldAssignment(left, right, _) ->
                                    validateAwaitExpression awaitFor None left
                                    validateAwaitExpression awaitFor None right
                                | BoundIf(condition, yes, no, _) ->
                                    validateAwaitExpression awaitFor None condition
                                    (yes @ no) |> List.iter (validateAwaitStatement awaitFor)
                                | BoundWhile(condition, body, _) ->
                                    validateAwaitExpression awaitFor None condition
                                    body |> List.iter (validateAwaitStatement awaitFor)
                                | BoundLoop(body, _)
                                | BoundBlock(body, _) -> body |> List.iter (validateAwaitStatement awaitFor)
                                | BoundAwaitFor(body, _) -> body |> List.iter (validateAwaitStatement true)
                                | _ -> ()

                            finalizedFunctions
                            |> List.iter (fun function' ->
                                function'.Body.Statements |> List.iter (validateAwaitStatement false))

                            finalizedFunctionTemplates
                            |> List.iter (fun template ->
                                template.Function.Body.Statements |> List.iter (validateAwaitStatement false))

                            let dispositionRows
                                (functionId: FunctionId)
                                (parameterModes: PassingMode list)
                                (parameterTypes: TypeId list)
                                (failureType: TypeId option)
                                =
                                if failureType.IsSome then
                                    List.zip parameterModes parameterTypes
                                    |> List.indexed
                                    |> List.choose (fun (index, (mode, typeId)) ->
                                        if mode = Take && not (isDispositionCopy typeId) then
                                            Map.tryFind (functionId, index) summaries
                                            |> Option.map (Set.toList >> fun values -> index, values)
                                        else
                                            None)
                                else
                                    []

                            let finalizedInterfaces =
                                semanticInterfaces
                                |> Seq.map (fun interface' ->
                                    { interface' with
                                        Methods =
                                            interface'.Methods
                                            |> List.map (fun method' ->
                                                let implementations =
                                                    semanticConformances
                                                    |> Seq.choose (fun conformance ->
                                                        if conformance.InterfaceId = interface'.InterfaceId then
                                                            conformance.MethodBindings
                                                            |> List.tryFind (fst >> (=) method'.FunctionId)
                                                            |> Option.map snd
                                                        else
                                                            None)
                                                    |> Seq.distinct
                                                    |> Seq.toList

                                                let candidates =
                                                    implementations
                                                    |> List.map (fun target ->
                                                        dispositionRows
                                                            target
                                                            method'.ParameterModes
                                                            method'.ParameterTypes
                                                            method'.FailureType)
                                                    |> List.distinct

                                                let dispositions =
                                                    if not method'.TakeFailureDispositions.IsEmpty then
                                                        method'.TakeFailureDispositions
                                                    else
                                                        match candidates with
                                                        | [ values ] -> values
                                                        | _ -> []

                                                if
                                                    (method'.FailureType.IsSome
                                                     && List.zip method'.ParameterModes method'.ParameterTypes
                                                        |> List.exists (fun (mode, typeId) ->
                                                            mode = Take && not (isDispositionCopy typeId)))
                                                    && (dispositions.IsEmpty
                                                        || candidates |> List.exists ((<>) dispositions))
                                                then
                                                    errors.Add(
                                                        diagnostic
                                                            "SEM174"
                                                            tree
                                                            (TextRange.create 0 0)
                                                            $"fallible Take interface method '{method'.Name}' has no single verified disposition"
                                                    )

                                                { method' with
                                                    TakeFailureDispositions = dispositions }) })
                                |> Seq.toList

                            for draft in (DeclarationContracts.opaqueDrafts boundaryContracts) do
                                if draft.ImplementerTypeId.IsNone then
                                    errors.Add(
                                        diagnostic
                                            "SEM186"
                                            tree
                                            draft.Interface.Origin
                                            "opaque return has no verified concrete implementer"
                                    )

                            if errors.Count > 0 then
                                Error(errors |> Seq.toList)
                            else
                                let bound =
                                    { ModuleId = moduleId
                                      Context = declarationState.Context
                                      Name = moduleName
                                      AuthenticatedTypes = authenticatedTypes
                                      AuthenticatedProtocols = authenticatedProtocols
                                      FileId = tree.FileId
                                      CExports =
                                        finalizedFunctions
                                        |> List.choose (fun function' ->
                                            if function'.CExported then
                                                Some(function'.FunctionId, function'.Name)
                                            else
                                                None)
                                      NativeDependencies = moduleLink |> Option.toList
                                      UnsafeOperations = unsafeOperations |> Seq.toList
                                      Types =
                                        (ordinaryTypes
                                         |> List.filter (fun definition ->
                                             not (applicationsById.ContainsKey definition.TypeId)))
                                        @ erasedDefinitions
                                        @ (syntheticTypes |> Seq.toList)
                                        @ (foreignFunctionTypes |> Seq.toList)
                                        @ (callableTypes |> Seq.toList)
                                        @ (tupleTypes |> Seq.toList)
                                      TypeTemplates = templates @ (syntheticTypeTemplates |> Seq.toList)
                                      TypeApplications =
                                        applications
                                        |> Seq.map (fun application ->
                                            { TypeId = application.TypeId
                                              TemplateTypeId = applicationTemplateId application.Template
                                              Arguments = application.Arguments
                                              FieldIds = application.FieldIds
                                              CaseIds = application.CaseIds
                                              Concrete =
                                                application.ImportedConcrete
                                                |> Option.defaultWith (fun () ->
                                                    TypeDefinitions.isConcrete
                                                        builtins
                                                        typeCatalog
                                                        applicationsById
                                                        genericParameterIds
                                                        application.TypeId) })
                                        |> Seq.toList
                                      TypeConstructors = constructors |> Seq.toList
                                      TypeAliases = importedTypeAliases @ localAliases
                                      FixedArrays = fixedArrays |> Seq.toList
                                      Functions = finalizedFunctions
                                      FunctionTemplates = finalizedFunctionTemplates
                                      FunctionApplications =
                                        ((FunctionApplications.drafts functionApplicationState)
                                         |> Seq.map (fun application ->
                                             { FunctionId = application.FunctionId
                                               BodyId = application.BodyId
                                               TemplateFunctionId = application.Template.FunctionId
                                               Arguments = application.Arguments
                                               GenerativeDomain = application.GenerativeDomain
                                               LocalIds = application.LocalIds
                                               Concrete =
                                                 application.Arguments
                                                 |> List.forall (
                                                     TypeDefinitions.isClosedGenericArgument
                                                         builtins
                                                         typeCatalog
                                                         applicationsById
                                                         genericParameterIds
                                                 ) })
                                         |> Seq.toList)
                                        @ ((FunctionApplications.interfaces functionApplicationState)
                                           |> Seq.map (fun application ->
                                               { application with
                                                   Concrete =
                                                       application.Arguments
                                                       |> List.forall (
                                                           TypeDefinitions.isClosedGenericArgument
                                                               builtins
                                                               typeCatalog
                                                               applicationsById
                                                               genericParameterIds
                                                       ) })
                                           |> Seq.toList)
                                      ImportedFunctions = allImportedFunctions
                                      Constants = ConstantBinding.values constantState |> Seq.toList
                                      ImportedFunctionTemplates = importedTemplates |> List.map _.Function
                                      Interfaces = finalizedInterfaces
                                      Conformances = semanticConformances |> Seq.toList
                                      OpaqueInterfaces =
                                        (DeclarationContracts.opaqueDrafts boundaryContracts)
                                        |> Seq.choose (fun draft ->
                                            match draft.FunctionId, draft.ImplementerTypeId with
                                            | Some functionId, Some implementer ->
                                                Some
                                                    { TypeId = draft.TypeId
                                                      FunctionId = functionId
                                                      InterfaceId = draft.Interface.InterfaceId
                                                      InterfaceArguments = draft.InterfaceArguments
                                                      ImplementerTypeId = implementer }
                                            | _ -> None)
                                        |> Seq.toList
                                      ErasedInterfaces =
                                        (DeclarationContracts.erasedDrafts boundaryContracts)
                                        |> Seq.map (fun draft ->
                                            { TypeId = draft.TypeId
                                              InterfaceId = draft.Interface.InterfaceId
                                              InterfaceArguments = draft.InterfaceArguments })
                                        |> Seq.toList
                                      ClosureAuthorityFacts = closureAuthorityFacts |> Seq.toList
                                      CanonicalFixCandidates = canonicalFixCandidates |> Seq.toList }

                                let recursionDiagnostics =
                                    (Concurrency.analyze bound).Findings
                                    |> List.choose (fun finding ->
                                        if finding.Classification = DefiniteRecursion then
                                            Some(
                                                diagnostic
                                                    "SEM305"
                                                    tree
                                                    finding.Origin
                                                    "definite recursive acquisition of the same non-reentrant lock"
                                            )
                                        else
                                            None)
                                    |> List.distinct

                                if recursionDiagnostics.IsEmpty then
                                    Ok bound
                                else
                                    Error recursionDiagnostics

    let bindModule context tree =
        bindModuleCore BindingImports.empty "" None None None context tree

    let bindFfiModule package authority context tree =
        bindModuleCore BindingImports.empty package (Some authority) None None context tree

    let bindPackageModule rawFfiPackage rawFfiAuthority trustedAuthority canonicalStdAuthority context tree =
        bindModuleCore
            BindingImports.empty
            rawFfiPackage
            rawFfiAuthority
            trustedAuthority
            canonicalStdAuthority
            context
            tree

    let bindModuleWithImports
        imports
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        context
        tree
        =
        bindModuleCore imports rawFfiPackage rawFfiAuthority trustedAuthority canonicalStdAuthority context tree
