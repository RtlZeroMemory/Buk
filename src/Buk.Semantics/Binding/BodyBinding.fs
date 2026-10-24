// What this file is:
// BodyBinding owns the ordinary syntax driver and prepared body/initializer runners.
// What it does:
// Sequences body-family facts and concrete declaration demands while maintaining
// local availability, cleanup, captures and expected types in BodyState.
// Why and how:
// Preparation returns a runner before recursive constant evaluation begins.
// Declaration queries share the monotonic context and synchronize in finally,
// because even failed shape or inference requests may allocate identities.
// The sole reverse callback is ordinary initializer binding; module state contains
// shared data owners and output collections, never a table of query callbacks.
namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Globalization
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal BodyBinding =
    open BindingModel
    open SignatureBinding

    type ModuleState =
        { Declaration: DeclarationCompletion.State
          CompletedCleanupHeaders: DeclarationContracts.CleanupIndex
          AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
          OwnedConstantNames: HashSet<TypeId * string>
          CanonicalFixCandidates: LayerList<CanonicalFixCandidate>
          ClosureAuthorityFacts: LayerList<ClosureAuthorityFact>
          ExpressionInferenceFacts: LayerList<ExpressionInferenceFact>
          UnsafeOperations: LayerList<UnsafeOperation>
          PatternCallChecks: LayerList<FunctionId * Diagnostic>
          SyntheticTypeTemplates: LayerList<SemanticTypeTemplate>
          // RS2's suspension position (amendment K42): the owned bindings available at
          // each suspension point, checked by `TypeDefinitions.recursiveTypeProblems`.
          SuspensionHolds: LayerList<TypeId * string * TextRange>
          // A suspension point's cancellation-exit reports (decision EI-CANCEL-MUSTDROP),
          // emitted after K42's suspension check so that a SEM150 there is the one report.
          CancellationEdges: LayerList<Diagnostic>
          // The origin of each closure and defer thunk and each closure environment type the
          // bodies created (decision ID1); a speculative inference round discards its own.
          GeneratedFunctions: LayerList<FunctionId * GeneratedOrigin>
          GeneratedEnvironments: LayerList<TypeId * GeneratedOrigin>
          // Each generative domain with the declaration whose body allocates it and the call
          // that allocates it (decision ID1: domains are keyed from their origin).
          GenerativeSites: LayerList<TypeId * FunctionId * TextRange> }

    /// Where an ordinary transfer's value goes.
    type private TransferDestination =
        /// A value position: an argument, an initializer of an owner or a literal component.
        | ValueDestination
        /// The value of a `return`.
        | ResultDestination
        /// A `let` or `var` initializer: a write-token field projection stays a reborrow of
        /// its holder (BF-G4A, owner ruling of 30 September 2026).
        | BindingInitializer
        /// The whole local an assignment statement names: its name and the statement's range.
        | LocalPlace of name: string * range: TextRange
        /// The field or element place of an assignment statement.
        | ProjectedPlace

    /// Where the exit-edge report of an implicit closure Take capture goes once inference
    /// proves the capture.
    type private EdgeReport =
        /// A call's Panic edge, known once the callee's effect summary is.
        | AtCall of FunctionId
        /// A Panic edge known at the operation.
        | AtOperation
        /// A suspension point's cancellation exit.
        | AtSuspension

    // Observation follows the existing field/index/view place spine to its owner.
    // A held place lends its value; a fresh MustDrop root must be bound with use
    // or transferred, since ordinary statement reclaim cannot discharge it.
    let rec private temporaryObservationProblem isMustDrop tree (value: BoundExpression) =
        let rootProblem () =
            if isMustDrop value.Type && (BoundFlow.placeRoot value).IsNone then
                Some(
                    diagnostic
                        "SEM166"
                        tree
                        value.Origin
                        "MustDrop temporary must be bound with use or transferred before it is observed"
                )
            else
                None

        match value.Kind with
        | BoundField(owner, _) -> temporaryObservationProblem isMustDrop tree owner
        | BoundBinary(owner, operation, _) ->
            if operation = BoundFixedArrayIndex then
                temporaryObservationProblem isMustDrop tree owner
            else
                rootProblem ()
        | BoundUnary(operation, owner) ->
            if operation = BoundViewRead then
                temporaryObservationProblem isMustDrop tree owner
            else
                rootProblem ()
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundFloatConstant _
        | BoundInt32Constant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundTransfer _
        | BoundPass _
        | BoundCall _
        | BoundCallableCall _
        | BoundClosedThunk _
        | BoundBoxCreate _
        | BoundListReserve _
        | BoundListAdd _
        | BoundSmallListSet _
        | BoundInterfaceCall _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundAtomicOperation _
        | BoundStructuredCallbackScope _
        | BoundMutableSpanGetDisjointMutChecked _
        | BoundProduct _
        | BoundFixedArray _
        | BoundFixedArrayRepeat _
        | BoundFloatOperation _
        | BoundIntegerNamed _
        | BoundSumCase _
        | BoundMatch _
        | BoundBlockValue _
        | BoundIs _
        | BoundFail _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _
        | BoundAwait _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> rootProblem ()

    // A failure-set member without a direct From into a local nominal union that derives
    // From gets the machine-applicable repair: add one unary case for that member. The
    // insertion point is the repair's proof; the canonical fix (CAN022) adds exactly
    // this case there.
    let private withDerivedFromRepair
        (declarationState: DeclarationCompletion.State)
        (scopeRange: TextRange)
        target
        (members: TypeId list)
        (resolve: TypeId -> Result<_, Diagnostic>)
        (problem: Diagnostic)
        resolved
        =
        let describe = DeclarationCompletion.typeDisplay declarationState

        let declaration =
            DeclarationIndex.localTypeHeader declarationState.Names declarationState.SourceApplications target
            |> Option.filter (fun owner -> ModuleScope.sameModule declarationState.Scope owner.Syntax.Range scopeRange)
            |> Option.map _.Syntax
            |> Option.filter (fun syntax ->
                syntax.Kind = UnionDeclaration
                && syntax.GenericParameters.IsEmpty
                && not syntax.Cases.IsEmpty
                && syntax.Attributes
                   |> List.exists (fun attribute ->
                       attribute.Text.StartsWith("derive(", StringComparison.Ordinal)
                       && attribute.Text.Substring(7).TrimEnd(')').Split(',')
                          |> Array.exists (fun selector -> selector.Trim() = "From")))

        let missing =
            members |> List.filter (fun member' -> Result.isError (resolve member'))

        match declaration, missing with
        | Some syntax, [ member' ] ->
            let typeName = describe member'

            let caseName =
                match typeName.IndexOf '[' with
                | -1 -> typeName
                | index -> typeName.Substring(0, index)

            let taken =
                syntax.Cases
                |> List.exists (fun case -> case.Name |> Option.exists (fun name -> name.Text = caseName))

            if
                not taken
                && caseName.Length > 0
                && Char.IsLetter caseName[0]
                && caseName
                   |> Seq.forall (fun character -> Char.IsLetterOrDigit character || character = '_')
            then
                let last = List.last syntax.Cases

                // The insertion point is the repair's proof: the canonical fix
                // (CAN022) adds exactly this case there.
                Error
                    { problem with
                        Related =
                            problem.Related
                            @ [ { Span = TextRange.create (TextRange.finish last.Range) 0
                                  Label = $"add the derived From case `{caseName}({typeName})` here" } ] }
            else
                resolved
        | _ -> resolved

    // A closure or defer the origin walk did not see is a compiler invariant failure (R86):
    // a deterministic invariant result of the binding, never thrown, never a user diagnostic.
    let private generatedSteps (bodyState: BodyBindingState) tree range fallback steps =
        match steps with
        | Ok steps -> steps
        | Error problem ->
            bodyState.Errors.Add(invariantDiagnostic tree range problem)
            [ fallback ]

    let private prepareDefinition
        (moduleState: ModuleState)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (inferFailure: bool)
        (header: FunctionHeader)
        initializer
        =
        let declarationState = moduleState.Declaration
        let tree = declarationState.Tree
        let errors = declarationState.Errors
        // A body resolves top-level names in its declaring module's namespace.
        let knownTypes =
            DeclarationIndex.knownTypesAt declarationState.Names header.Syntax.Range

        let authenticatedTypes = declarationState.Names.AuthenticatedTypes
        let authenticatedProtocols = moduleState.AuthenticatedProtocols
        let importedConformances = declarationState.Imports.Conformances
        let completedCleanupHeaders = moduleState.CompletedCleanupHeaders

        // The module constants the body's module names: its own, its imports' and (reported
        // where used) another module's.
        let constantNames =
            ModuleScope.at declarationState.Scope declarationState.ModuleConstants header.Syntax.Range
            |> Map.keys
            |> Set.ofSeq

        let ownedConstantNames = moduleState.OwnedConstantNames
        let canonicalFixCandidates = moduleState.CanonicalFixCandidates
        let closureAuthorityFacts = moduleState.ClosureAuthorityFacts
        let generatedFunctions = moduleState.GeneratedFunctions
        let generatedEnvironments = moduleState.GeneratedEnvironments
        let generativeSites = moduleState.GenerativeSites
        let unsafeOperations = moduleState.UnsafeOperations
        let patternCallChecks = moduleState.PatternCallChecks
        let cancellationEdges = moduleState.CancellationEdges
        let syntheticTypeTemplates = moduleState.SyntheticTypeTemplates

        let firstProblem = errors.Count
        // The body's own expression-inference facts start here: a default note is found among
        // them only, so the lookup never reads another body's facts (PERF-IDENTITY-001 T4.7, F6).
        let firstInferenceFact = moduleState.ExpressionInferenceFacts.Count

        let inferredSubstitution =
            (match initializer with
             | Some(_, _, names, _) -> names
             | None ->
                 header.GenericParameters
                 |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                 |> Map.ofList)
            |> fun names ->
                (DeclarationCompletion.withAssociatedTypes declarationState bindInitializer) names header.Constraints

        let substitution =
            // Default templates explicitly bind their associated slots; retain
            // those exact generic identities in the lexical body.
            header.GenericParameters
            |> List.fold (fun current parameter -> Map.add parameter.Name parameter.TypeId current) inferredSubstitution

        let resolveInterfaceMethod =
            DeclarationCompletion.resolveInterfaceMethod
                declarationState
                bindInitializer
                authenticatedProtocols
                header
                substitution

        let resolveInterfaceSlot =
            DeclarationCompletion.resolveInterfaceSlot
                declarationState
                bindInitializer
                authenticatedProtocols
                header
                substitution

        let resolveQualifiedInterfaceSlot interfaceId =
            DeclarationCompletion.resolveInterfaceSlotWith
                (Some interfaceId)
                declarationState
                bindInitializer
                authenticatedProtocols
                header
                substitution

        let selectedBodyDischarge () =
            match header.ConcurrencyPrimitive, header.ParameterTypes with
            | (Some StructuredCallbackScope | Some RuntimeHostEntry), [ _; payload; provider; _ ] ->
                let name =
                    { Kind = Identifier
                      Text = "Discharge"
                      Range = header.Syntax.Range }

                resolveInterfaceMethod Map.empty (Some DischargeProtocol) provider name MemberBinding.NoMethodArguments
                |> Result.bind
                    (fun (interfaceId, arguments, target, receiver, _, roles, modes, types, result, failure) ->
                        if
                            not receiver
                            && roles = [ Ordinary ]
                            && modes = [ Take ]
                            && types = [ payload ]
                            && result = declarationState.Builtins.Unit
                            && failure.IsNone
                        then
                            Ok(
                                Some
                                    { Kind = BoundInterfaceMethodAddress(provider, interfaceId, target, arguments)
                                      Type = declarationState.Builtins.USize
                                      Origin = header.Syntax.Range }
                            )
                        else
                            Error(diagnostic "SEM306" tree header.Syntax.Range "invalid selected Discharge contract"))
            | _ -> Ok None

        let resolveFailureConversion source target range =
            let resolve source =
                DeclarationCompletion.resolveFailureConversion
                    declarationState
                    bindInitializer
                    header.Constraints
                    authenticatedProtocols
                    source
                    target
                    range

            let resolved = resolve source

            match resolved, SemanticTypeCatalog.tryFailureSet declarationState.TypeCatalog source with
            | Error problem, Some members ->
                withDerivedFromRepair declarationState header.Syntax.Range target members resolve problem resolved
            | _ -> resolved


        let resolveNumericConversion protocol source target range =
            DeclarationCompletion.resolveNumericConversion
                declarationState
                bindInitializer
                header.Constraints
                authenticatedProtocols
                protocol
                source
                target
                range

        let resolveCleanup =
            DeclarationCompletion.resolveCleanup declarationState bindInitializer header completedCleanupHeaders

        let prepareOrdinary () =
            let initialContext = declarationState.Context

            let initializer =
                initializer
                |> Option.map (fun (value, expected, _, scope) -> value, expected, scope)

            let builtins = SemanticContext.builtins initialContext

            let bodyState =
                BodyState.create
                    header
                    initialContext
                    (initializer
                     |> Option.map (fun (_, _, scope) -> scope)
                     |> Option.defaultValue Map.empty)
                    (match initializer with
                     | Some(value, _, _) -> GeneratedNames.ofExpression tree.FileId value
                     | None -> GeneratedNames.ofBody tree.FileId header.Syntax.Body)

            // Bare `fails` inference (IT4) binds the body like an inferring closure:
            // every marked escaping failure is captured, never converted, and the
            // caller normalizes the captured set into the header contract. A bare
            // `fails` body whose inference was rejected still has no contract when it
            // is bound for its diagnostics; it keeps the inferring frame, so an unmarked
            // failing call is SEM416 with CAN019, never SEM127 (ERA1 FR2 R2-2).
            if
                inferFailure
                || (header.Syntax.InferredFailure.IsSome && header.FailureType.IsNone)
            then
                bodyState.AmbientFailureType <- None
                bodyState.CaptureFailure <- true

            // Builtin type spellings and their qualifiers (`C` of `C.Size`) are reserved
            // declaration names, so an unshadowed qualifier with a builtin spelling resolves
            // to exactly that builtin type. Static intrinsic arms dispatch on this resolved
            // identity; a lexical value of the same name keeps ordinary receiver binding.
            // A generic parameter shadows a builtin qualifier like a local does (decision D11):
            // `C.Size.From(x)` with a parameter `C` names C's associated `Size`.
            let unshadowedQualifier (name: Token) =
                BodyState.unshadowedName bodyState name
                && not (substitution.ContainsKey name.Text)

            let tryBuiltinQualifier (name: Token) =
                if unshadowedQualifier name then
                    BuiltinTypeIdentity.tryParse name.Text
                else
                    None

            let tryBuiltinQualifiedName (qualifier: Token) (name: Token) =
                if unshadowedQualifier qualifier then
                    BuiltinTypeIdentity.tryParse $"{qualifier.Text}.{name.Text}"
                else
                    None

            let tryOrdinaryInteger name =
                tryBuiltinQualifier name
                |> Option.map (BuiltinTypes.id builtins)
                |> Option.filter (NumericBinding.isInteger builtins)

            // From/TryFrom static calls also name Rune, whose conversions are nominal
            // conformances like the integers' (u32.From(Rune), Rune.TryFrom(u32)).
            let tryConversionScalar name =
                tryOrdinaryInteger name
                |> Option.orElseWith (fun () ->
                    match tryBuiltinQualifier name with
                    | Some BuiltinTypeIdentity.Rune -> Some builtins.Rune
                    | Some BuiltinTypeIdentity.F32 -> Some builtins.F32
                    | Some BuiltinTypeIdentity.F64 -> Some builtins.F64
                    | _ -> None)

            // Shape, ownership and inference queries can allocate on failure.
            // Merge body identities before demand and adopt the shared context in
            // finally so later local allocations cannot reuse a declaration ID.
            let synchronize query =
                bodyState.Context <- DeclarationCompletion.synchronizeContext declarationState bodyState.Context

                try
                    query ()
                finally
                    bodyState.Context <- DeclarationCompletion.synchronizeContext declarationState bodyState.Context

            let bodyTree: SyntaxTree = tree

            let describeType = DeclarationCompletion.typeDisplay declarationState

            let typeMismatch =
                TypeDisplay.mismatchWithOrigins describeType (DeclarationCompletion.typeOrigin declarationState)

            let bodyRecordCanonicalFix: CanonicalFixCandidate -> unit =
                canonicalFixCandidates.Add

            let bodyRecordClosureAuthority: ClosureAuthorityFact -> unit =
                closureAuthorityFacts.Add

            let bodyRecordUnsafeOperation: UnsafeOperation -> unit = unsafeOperations.Add

            let bodyRecordPatternCall: FunctionId * Diagnostic -> unit = patternCallChecks.Add

            let bodyUnsafeCategory: FunctionId -> UnsafeCategory option =
                (fun functionId ->
                    (DeclarationCompletion.findFfiFunction declarationState bindInitializer) functionId
                    |> Option.bind (fun function' -> function'.Ffi |> Option.map (fun _ -> FfiCall)))

            let bodyIsKnownType: string -> bool =
                (fun name ->
                    match Map.tryFind name substitution with
                    | Some typeId -> (DeclarationCompletion.isRepresentedType declarationState) typeId
                    | None -> knownTypes.ContainsKey name)

            let bodyAuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId> =
                authenticatedTypes

            let isHashState typeId =
                Map.tryFind HashStateType bodyAuthenticatedTypes = Some typeId

            let bodyFindTypeDefinition: TypeId -> Result<SemanticTypeDefinition option, Diagnostic list> =
                (DeclarationCompletion.findDefinition declarationState bindInitializer)

            // Module authority (sealed/opaque construction, extraction and mutation) belongs to the
            // declaring module, not to every module of the package.
            let bodyIsLocalType typeId =
                DeclarationIndex.isLocalType declarationState.Names declarationState.SourceApplications typeId
                && (DeclarationIndex.localTypeHeader declarationState.Names declarationState.SourceApplications typeId
                    |> Option.forall (fun owner ->
                        ModuleScope.sameModule declarationState.Scope owner.Syntax.Range header.Syntax.Range))

            // A module-private type's representation (fields, cases, construction, patterns and
            // updates) is visible only in its declaring module.
            let bodyPrivateRepresentation typeId range =
                match
                    DeclarationIndex.localTypeHeader declarationState.Names declarationState.SourceApplications typeId
                with
                | Some owner when
                    Visibility.ofKeyword owner.Syntax.Visibility = PrivateVisibility
                    && not (ModuleScope.sameModule declarationState.Scope owner.Syntax.Range header.Syntax.Range)
                    ->
                    // A use whose type name was already rejected at this position reports once.
                    ModuleScope.reportedAt declarationState.Scope range.Start
                    |> Option.orElseWith (fun () ->
                        Some(
                            ModuleScope.representationDiagnostic
                                declarationState.Scope
                                owner.Name
                                owner.Syntax.Range
                                range
                        ))
                | _ -> None

            let bodyRequestCallableType: CallableContract -> TypeId =
                (DeclarationCompletion.requestCallableType declarationState)

            let bodyRequestTupleType: TypeId list -> TypeId =
                (DeclarationCompletion.requestTupleType declarationState)

            let bodyFindFunctionHeader: Token -> Result<FunctionHeader option, Diagnostic> =
                (DeclarationCompletion.findFunctionHeader declarationState bindInitializer)

            let bodyConstantNames: Set<string> = constantNames

            // Keep the applied owner so inherent recipes specialize at this read.
            let bodyResolveConstantOwner =
                ConstantBinding.owner declarationState.SourceApplications ownedConstantNames

            let bodyResolveConstant: TypeId option -> string -> TextRange -> Result<BoundExpression, Diagnostic> =
                (DeclarationCompletion.resolveConstant declarationState bindInitializer)

            let bodyResolveAssociatedConstant =
                DeclarationCompletion.resolveAssociatedConstant declarationState bindInitializer

            let bodyMemberCandidates =
                DeclarationCompletion.memberCandidates declarationState bindInitializer header.Constraints


            let bodyRetainedCallbackFinishHeaders: unit -> Result<FunctionHeader list, Diagnostic> =
                (DeclarationCompletion.retainedCallbackFinishHeaders declarationState bindInitializer)

            let bodyResolveOwnedFunction =
                DeclarationCompletion.resolveOwnedFunction declarationState bindInitializer header.Constraints

            let bodyResolveOwnedGenericApplication =
                DeclarationCompletion.resolveOwnedGenericApplication declarationState bindInitializer header.Constraints

            let bodyResolveCleanupAt: TextRange option -> TypeId -> Result<FunctionHeader option, Diagnostic> =
                resolveCleanup

            let bodyResolveType: Map<string, BoundExpression option> -> TypeSyntax option -> Result<TypeId, Diagnostic> =
                (fun scope ->
                    (DeclarationCompletion.resolveTypeWithConstraints
                        declarationState
                        bindInitializer
                        header.Constraints)
                        scope
                        substitution)

            let bodyResolveTypeExpression
                : Map<string, BoundExpression option> -> ExpressionSyntax -> Result<TypeId, Diagnostic> =
                (fun scope ->
                    (DeclarationCompletion.resolveTypeExpressionWithConstraints
                        declarationState
                        bindInitializer
                        header.Constraints)
                        scope
                        substitution)

            let bodyResolveFunctionExpression
                : Map<string, BoundExpression option> -> ExpressionSyntax -> Result<FunctionHeader, Diagnostic> =
                (fun scope ->
                    (DeclarationCompletion.resolveFunctionExpression declarationState bindInitializer)
                        scope
                        header.Constraints
                        substitution)

            let bodyResolvePartialFunctionExpression
                : Map<string, BoundExpression option>
                      -> ExpressionSyntax
                      -> Result<FunctionHeader * TypeId option list, Diagnostic> =
                (fun scope ->
                    (DeclarationCompletion.resolvePartialFunctionExpressionWithConstraints
                        declarationState
                        bindInitializer
                        header.Constraints)
                        scope
                        substitution)

            let bodyResolvePartialOwnedFunctionExpression =
                DeclarationCompletion.resolvePartialOwnedFunctionExpressionWithConstraints
                    declarationState
                    bindInitializer
                    header.Constraints
                    substitution

            // A call's application reports an unsatisfied bound at the call (`useRange`).
            let bodySpecializeFunction
                (useRange: TextRange)
                : FunctionHeader -> TypeId list -> Result<FunctionHeader, Diagnostic> =
                (DeclarationCompletion.requestFunctionApplicationAt declarationState bindInitializer)
                    (Some useRange)
                    header.Constraints

            let bodySpecializePartialFunction =
                DeclarationCompletion.specializePartialFunction declarationState

            let bodySubstituteInferredType: (TypeId * TypeId) list -> TypeId -> TypeId =
                (fun supplied typeId ->
                    (DeclarationCompletion.substituteType declarationState) (Map.ofList supplied) typeId)

            let bodyDischargeCandidates =
                MemberBinding.dischargeCandidates
                    builtins
                    declarationState.InterfaceCompletions
                    declarationState.ConformanceDeclarations
                    importedConformances
                    declarationState.ImportedHeaders

            let bodyDirectlyConforms: TypeId -> InterfaceId -> TypeId list -> bool =
                ((DeclarationCompletion.hasNominalConformance declarationState bindInitializer) header.Constraints)

            let bodyHasDefaultNoop: InterfaceId -> bool =
                (fun interfaceId ->
                    (InterfaceBinding.definitions declarationState.InterfaceCompletions)
                    |> Map.tryFind interfaceId
                    |> Option.exists _.DefaultNoop)

            let bodySetDefaultNoopEvidence: BoundExpression list option -> unit =
                (fun evidence -> declarationState.DefaultNoopEvidence <- evidence)

            // Enclosing declaration parameters are rigid identities, even when a
            // selected recursive/owner call reuses the same semantic parameter ID.
            let rigidInferenceTypes =
                header.GenericParameters |> List.map _.TypeId |> Set.ofList

            let bodyInferFunctionArguments =
                DeclarationCompletion.inferFunctionArguments declarationState rigidInferenceTypes

            let bodyContainsInferenceType: Set<TypeId> -> TypeId -> bool =
                ExpressionInference.containsInferenceType
                    declarationState.CheckInferenceWork
                    declarationState.TypeCatalog
                    (DeclarationIndex.applicationsById declarationState.SourceApplications)
                    declarationState.Builtins

            let bodyContainsTypeIdentity: TypeId -> TypeId -> bool =
                (DeclarationCompletion.containsCompletedType declarationState bindInitializer)

            let bodyIsResultApplication: TypeId -> bool =
                FailureBinding.isResultApplication
                    (DeclarationIndex.applicationsById declarationState.SourceApplications)
                    declarationState.TypeDefinitions
                    declarationState.SourceTemplates
                    authenticatedTypes

            let bodyResolveInterfaceMethod
                : Map<string, BoundExpression option>
                      -> AuthenticatedProtocolIdentity option
                      -> TypeId
                      -> Token
                      -> MemberBinding.InterfaceMethodArguments
                      -> Result<MemberBinding.SelectedInterfaceMethod, Diagnostic> =
                resolveInterfaceMethod

            let bodyResolveInterfaceSlot
                : Map<string, BoundExpression option>
                      -> AuthenticatedProtocolIdentity option
                      -> TypeId
                      -> Token
                      -> MemberBinding.InterfaceMethodArguments
                      -> Result<MemberBinding.SelectedInterfaceMethod * FunctionHeader, Diagnostic> =
                resolveInterfaceSlot

            let bodyResolveFailureConversion
                : TypeId -> TypeId -> TextRange -> Result<BoundFailureConversion, Diagnostic> =
                resolveFailureConversion

            let bodyIsOpaqueReturn: TypeId -> bool =
                DeclarationContracts.hasOpaque declarationState.BoundaryContracts

            let bodyBindOpaqueReturn =
                DeclarationCompletion.bindOpaqueReturn declarationState bindInitializer

            let bodyBindErasedArgument: TypeId -> BoundExpression -> Result<BoundExpression, Diagnostic> =
                (fun erasedType value ->
                    let draft =
                        DeclarationContracts.erased declarationState.BoundaryContracts erasedType

                    MemberBinding.erasedArgument tree declarationState.ConformanceDeclarations draft erasedType value)

            let bodyRequestBuiltinApplication: BuiltinTypeTemplate -> TypeId -> TypeId =
                (fun builtin payload ->
                    (DeclarationCompletion.requestApplicationCore declarationState)
                        (BuiltinTemplate builtin)
                        [ payload ])

            let bodyRequestAuthenticatedApplication =
                DeclarationCompletion.requestAuthenticatedApplication declarationState

            let bodyRequestAuthenticatedGenericApplication =
                DeclarationCompletion.requestAuthenticatedGenericApplication declarationState

            let bodyRequestRejectedApplication =
                DeclarationCompletion.requestRejectedApplication declarationState bindInitializer

            let bodyResolveBuiltinApplication: TypeId -> (SemanticTypeKind * bool) option =
                TypeDefinitions.tryBuiltinApplicationShape
                    (DeclarationIndex.applicationsById declarationState.SourceApplications)
                    (SemanticTypeCatalog.fixedArrays declarationState.TypeCatalog)

            let bodyTryFixedArray: TypeId -> SemanticFixedArray option =
                (fun typeId ->
                    (SemanticTypeCatalog.fixedArrays declarationState.TypeCatalog)
                    |> Seq.tryFind (fun array -> array.TypeId = typeId))

            let bodyCrossingFacts: TypeId -> Set<CrossingFact> =
                (DeclarationCompletion.crossingFacts declarationState bindInitializer)

            let bodyRequestFixedArray: TypeId -> ConstantExtent -> TypeId =
                (DeclarationCompletion.requestFixedArray declarationState)

            let bodyRequestUSizeConstant value =
                let term =
                    { ValueType = builtins.USize
                      Expression = ScalarValue(ScalarUnsigned value) }

                match
                    SemanticTypeCatalog.requestConstantArgumentUnlocated
                        declarationState.TypeCatalog
                        declarationState.Context
                        (Meta.constantBudget ())
                        builtins
                        Map.empty
                        term
                with
                | Ok(typeId, context) ->
                    declarationState.Context <- context
                    typeId
                | Error _ -> invalidOp "validated usize constant argument was rejected"

            let bodyRequestFixedArrayIterator =
                DeclarationCompletion.requestFixedArrayIterator declarationState

            let bodyAllocateGenerativeDomain: unit -> TypeId =
                (fun () ->
                    let typeId, next = SemanticContext.addType declarationState.Context
                    declarationState.Context <- next
                    declarationState.Layers.Created(OwnedKey "domain", [ IdentityClaim.ofType typeId ])
                    typeId)

            let bodyAllocateFunctionBody: unit -> FunctionId * BodyId =
                (fun () ->
                    let functionId, next = SemanticContext.addFunction declarationState.Context
                    declarationState.Context <- next
                    let bodyId, next = SemanticContext.addBody declarationState.Context
                    declarationState.Context <- next

                    declarationState.Layers.Created(
                        OwnedKey "function",
                        [ IdentityClaim.ofFunction functionId; IdentityClaim.ofBody bodyId ]
                    )

                    functionId, bodyId)

            let bodyAllocateClosureEnvironment =
                DeclarationCompletion.allocateClosureEnvironment declarationState bindInitializer syntheticTypeTemplates

            let bodyUnsafeCategory = fun a -> synchronize (fun () -> bodyUnsafeCategory a)

            let bodyAllocateClosureEnvironment =
                fun a b c d e -> synchronize (fun () -> bodyAllocateClosureEnvironment a b c d e)

            let bodyAllocateFunctionBody =
                fun () -> synchronize (fun () -> bodyAllocateFunctionBody ())

            let bodyAllocateGenerativeDomain =
                fun () -> synchronize (fun () -> bodyAllocateGenerativeDomain ())

            let bodyBindErasedArgument =
                fun a b -> synchronize (fun () -> bodyBindErasedArgument a b)

            let bodyBindOpaqueReturn =
                fun a b -> synchronize (fun () -> bodyBindOpaqueReturn a b)

            let bodyContainsInferenceType =
                fun a b -> synchronize (fun () -> bodyContainsInferenceType a b)

            let bodyContainsTypeIdentity =
                fun a b -> synchronize (fun () -> bodyContainsTypeIdentity a b)

            let bodyCrossingFacts = fun a -> synchronize (fun () -> bodyCrossingFacts a)

            let bodyDirectlyConforms =
                fun a b c -> synchronize (fun () -> bodyDirectlyConforms a b c)

            let bodyDischargeCandidates =
                fun a b -> synchronize (fun () -> bodyDischargeCandidates a b)

            let bodyFindFunctionHeader =
                fun a -> synchronize (fun () -> bodyFindFunctionHeader a)

            let bodyMemberCandidates =
                fun a b c d -> synchronize (fun () -> bodyMemberCandidates a b c d)


            let bodyFindTypeDefinition =
                fun a -> synchronize (fun () -> bodyFindTypeDefinition a)

            let bodyHasDefaultNoop = fun a -> synchronize (fun () -> bodyHasDefaultNoop a)

            let bodyInferFunctionArguments =
                fun a b c d e ->
                    synchronize (fun () -> bodyInferFunctionArguments a b c d e)
                    |> Result.mapError fst

            let bodyIsKnownType = fun a -> synchronize (fun () -> bodyIsKnownType a)

            let bodyIsResultApplication =
                fun a -> synchronize (fun () -> bodyIsResultApplication a)

            let bodyRequestAuthenticatedApplication =
                fun a b -> synchronize (fun () -> bodyRequestAuthenticatedApplication a b)

            let bodyRequestBuiltinApplication =
                fun a b -> synchronize (fun () -> bodyRequestBuiltinApplication a b)

            let bodyRequestCallableType =
                fun a -> synchronize (fun () -> bodyRequestCallableType a)

            let bodyRequestFixedArray =
                fun a b -> synchronize (fun () -> bodyRequestFixedArray a b)

            let bodyRequestFixedArrayIterator =
                fun a b -> synchronize (fun () -> bodyRequestFixedArrayIterator a b)

            let bodyRequestAuthenticatedGenericApplication =
                fun identity arguments ->
                    synchronize (fun () -> bodyRequestAuthenticatedGenericApplication identity arguments)

            let bodyRequestAuthenticatedGenericApplication =
                fun a b -> synchronize (fun () -> bodyRequestAuthenticatedGenericApplication a b)

            let bodyRequestRejectedApplication =
                fun a b -> synchronize (fun () -> bodyRequestRejectedApplication a b)

            let bodyRequestTupleType = fun a -> synchronize (fun () -> bodyRequestTupleType a)

            let bodyCapturedFailure expression =
                match BoundFlow.capturedFailures builtins.AllocError expression with
                | [] -> None
                | members ->
                    Some(synchronize (fun () -> DeclarationCompletion.requestFailureSet declarationState members))

            let bodyResolveBuiltinApplication =
                fun a -> synchronize (fun () -> bodyResolveBuiltinApplication a)

            let bodyResolveCleanupAt =
                fun a b -> synchronize (fun () -> bodyResolveCleanupAt a b)

            // Cleanup questions that report nothing themselves; a `use` asks at its own range.
            let bodyResolveCleanup = bodyResolveCleanupAt None

            let bodyResolveConstant =
                fun a b c -> synchronize (fun () -> bodyResolveConstant a b c)

            let bodyResolveAssociatedConstant =
                fun a b c -> synchronize (fun () -> bodyResolveAssociatedConstant a b c)

            let bodyResolveFailureConversion =
                fun a b c -> synchronize (fun () -> bodyResolveFailureConversion a b c)

            let bodyResolveNumericConversion =
                fun a b c d -> synchronize (fun () -> resolveNumericConversion a b c d)

            let bodyResolveFunctionExpression =
                fun scope a -> synchronize (fun () -> bodyResolveFunctionExpression scope a)

            let bodyResolveInterfaceMethod =
                fun scope a b c d -> synchronize (fun () -> bodyResolveInterfaceMethod scope a b c d)

            let bodyResolveInterfaceSlot =
                fun scope a b c d -> synchronize (fun () -> bodyResolveInterfaceSlot scope a b c d)

            let bodyResolveQualifiedInterfaceSlot =
                fun interfaceId scope subject name arguments ->
                    synchronize (fun () -> resolveQualifiedInterfaceSlot interfaceId scope None subject name arguments)

            let bodyResolveOwnedFunction =
                fun a b c -> synchronize (fun () -> bodyResolveOwnedFunction a b c)

            let bodyResolveOwnedGenericApplication =
                fun a b c -> synchronize (fun () -> bodyResolveOwnedGenericApplication a b c)

            let bodyResolvePartialFunctionExpression =
                fun scope a -> synchronize (fun () -> bodyResolvePartialFunctionExpression scope a)

            let bodyResolvePartialOwnedFunctionExpression =
                fun scope a b c -> synchronize (fun () -> bodyResolvePartialOwnedFunctionExpression scope a b c)

            let bodyResolveType = fun scope a -> synchronize (fun () -> bodyResolveType scope a)

            let bodyResolveTypeExpression =
                fun scope a -> synchronize (fun () -> bodyResolveTypeExpression scope a)

            let bodyRetainedCallbackFinishHeaders =
                fun () -> synchronize (fun () -> bodyRetainedCallbackFinishHeaders ())

            let bodySpecializeFunction =
                fun range a b -> synchronize (fun () -> bodySpecializeFunction range a b)

            let bodySpecializePartialFunction =
                fun a b -> synchronize (fun () -> bodySpecializePartialFunction a b)

            let bodySubstituteInferredType =
                fun a b -> synchronize (fun () -> bodySubstituteInferredType a b)

            let tryBindConstant (bodyState: BodyBindingState) syntax =
                let range = expressionRange syntax

                let constantName = BodyState.constantName bodyState

                let parameterValue name =
                    Map.tryFind name substitution
                    |> Option.bind (fun typeId ->
                        match SemanticTypeCatalog.tryParameter declarationState.TypeCatalog typeId with
                        | Some { Kind = ConstKind valueType } ->
                            Some
                                { Type = valueType
                                  Origin = range
                                  Kind = BoundConstantParameter typeId }
                        | _ ->
                            SemanticTypeCatalog.tryConstantArgument declarationState.TypeCatalog typeId
                            |> Option.map (fun argument -> Meta.expressionOfConstantTerm range argument.Term))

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
                        Some(Error(diagnostic "SEM322" bodyTree range "type extent cannot depend on a runtime local"))
                | NameExpression token when
                    not (bodyState.Locals.ContainsKey token.Text)
                    && (parameterValue token.Text).IsSome
                    ->
                    Some(Ok(parameterValue token.Text |> Option.get))
                | syntax when constantName syntax |> Option.exists bodyConstantNames.Contains ->
                    let name = constantName syntax |> Option.get
                    // A qualified constant is visible through its root declaration.
                    ModuleScope.check declarationState.Scope (name.Split('.')[0]) range
                    Some(bodyResolveConstant None name range)
                | MemberExpression(owner, Some member', _) when
                    (match owner with
                     | BracketExpression(NameExpression name, _, _) -> BodyState.unshadowedName bodyState name
                     | _ -> constantName owner |> Option.isSome)
                    ->
                    match bodyResolveTypeExpression (BodyState.constantScope bodyState) owner with
                    | Error problem -> Some(Error problem)
                    | Ok typeId ->
                        // Only tag-only enums reserve and own Cases; every other owner
                        // resolves the member through its ordinary constant tables.
                        let tagOnlyCases =
                            if member'.Text = "Cases" then
                                match bodyFindTypeDefinition typeId with
                                | Ok(Some definition) when
                                    TypeDefinitions.isTagOnly definition
                                    && (match definition.Kind with
                                        | EnumType
                                        | FlagsEnumType -> true
                                        | _ -> false)
                                    ->
                                    Some definition
                                | _ -> None
                            else
                                None

                        match tagOnlyCases with
                        | Some definition ->
                            let count = TypeDefinitions.tableCases definition |> List.length

                            let arrayType = bodyRequestFixedArray definition.TypeId (KnownExtent(uint64 count))

                            Some(Ok(FiniteScalarBinding.casesConstant range arrayType definition))
                        | None ->
                            match bodyResolveConstantOwner typeId member'.Text with
                            | Some owner -> Some(bodyResolveConstant (Some owner) member'.Text range)
                            | None ->
                                match bodyResolveAssociatedConstant typeId member'.Text range with
                                | Error problem -> Some(Error problem)
                                | Ok(Some value) -> Some(Ok value)
                                | Ok None ->
                                    match
                                        synchronize (fun () ->
                                            DeclarationCompletion.resolveConstrainedConstant
                                                declarationState
                                                header.Constraints
                                                typeId
                                                member'.Text
                                                range)
                                    with
                                    | Ok None -> None
                                    | result -> Some(result |> Result.map Option.get)
                | _ -> None

            let bindUnsafeOperation range category create =
                ForeignExpressionBinding.unsafeOperation
                    bodyTree
                    range
                    header.Name
                    category
                    bodyState.ActiveUnsafeReason
                |> Result.map (fun operation ->
                    bodyRecordUnsafeOperation operation
                    create ())

            let pointerUnaryType (contract: ForeignExpressionBinding.PointerUnaryContract) =
                match contract.Result with
                | ForeignExpressionBinding.PointeeResult -> contract.PayloadType
                | ForeignExpressionBinding.PointerResult template ->
                    bodyRequestBuiltinApplication template contract.PayloadType
                | ForeignExpressionBinding.ExactResult typeId -> typeId

            let bindUnsafeReconstruction range create =
                ForeignExpressionBinding.unsafeOperation
                    bodyTree
                    range
                    header.Name
                    RawViewReconstruction
                    bodyState.ActiveUnsafeReason
                |> Result.map (fun operation ->
                    bodyRecordUnsafeOperation operation

                    create (
                        ForeignExpressionBinding.reconstructionEvidence
                            bodyTree
                            header
                            bodyState.GeneratedBody
                            range
                            operation.Reason
                    ))

            // A member call on a concrete owner selects among its inherent and conformance members
            // (decisions MR1-MR3); an owner with no such member falls back to the generic owner route.
            let resolveOwnedSelection hasReceiver owner (name: Token) =
                bodyMemberCandidates hasReceiver owner name.Text name.Range
                |> Result.bind (MemberBinding.selectMember bodyTree hasReceiver name (describeType owner))

            // A selection as a target; None when the member is a default-fulfilled slot (the caller
            // binds it through the interface route) or no member of that name exists.
            let ownedTarget hasReceiver owner (name: Token) selection =
                synchronize (fun () ->
                    DeclarationCompletion.ownedMemberTarget
                        declarationState
                        bindInitializer
                        header.Constraints
                        hasReceiver
                        owner
                        name
                        selection)

            let resolveOwned hasReceiver owner (name: Token) =
                resolveOwnedSelection hasReceiver owner name
                |> Result.bind (ownedTarget hasReceiver owner name)

            let tryDefinition typeId =
                match bodyFindTypeDefinition typeId with
                | Error problems ->
                    bodyState.Errors.AddRange problems
                    None
                | Ok definition ->
                    definition
                    |> Option.orElseWith (fun () ->
                        bodyResolveBuiltinApplication typeId
                        |> Option.map (fun (kind, moveOnly) ->
                            { TypeId = typeId
                              Name = ""
                              Exported = true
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
                              Origin = SyntheticOrigin.range }))

            // The binder's EL1 classifier: the same reading HIR and MIR apply, so a call
            // the binder admits is the call MIR loans (decision EL1).
            let borrowClassifier =
                BorrowClassifier.create
                    builtins.StringView
                    (fun typeId ->
                        SemanticTypeCatalog.tryParameter declarationState.TypeCatalog typeId
                        |> Option.isSome)
                    (fun typeId ->
                        bodyTryFixedArray typeId
                        |> Option.map (fun array -> array.ElementTypeId, ConstantExtent.isZero array.Length))
                    // A scalar is a field-less struct; `describe` walks fields and sum cases.
                    (tryDefinition >> Option.map SemanticBorrowTypes.describe)

            // A directly held write token passed by Look lends exclusive referent authority.
            let isWriteToken typeId =
                tryDefinition typeId |> Option.exists SemanticBorrowTypes.writeToken

            // A field or element place rooted at a local that is itself a write token (a BA10
            // field alias, a MutView local): a write there writes the token's referent, which
            // a Look of the token lends (OD2b), so a capture of it is Look.
            let tokenRootedWrite (place: BoundExpression) =
                PlaceBinding.fieldReceivers place
                |> Seq.tryLast
                |> Option.exists (fun root -> (BoundFlow.placeRoot root).IsSome && isWriteToken root.Type)

            // A known body: a named function's address or a closure literal.
            let rec knownBody (value: BoundExpression) =
                match value.Kind with
                | BoundFunctionAddress _
                | BoundClosedThunk _ -> true
                | BoundPass(_, _, _, _, nested)
                | BoundTransfer(_, _, nested) -> knownBody nested
                | _ -> false

            // Callable adoption (EL1, EL1a, RE6): a callable local initialized from a known
            // body adopts that body's contract as its type, so calling it needs no stated
            // facts. The caller loans stay sound without the body's facts at binding: the use
            // applies every exclusive-capable source of a path without a reading
            // (CallableContract.callerRelations). A `var` keeps the adoption because callable
            // identity carries the reading (CALLABLE-IDENTITY-EL1-001): a reassignment must be
            // a value of that same contract, never one coerced from another contract.
            let adoptsKnownBody (local: LocalBinding) =
                local.NoopEvidence |> Option.exists knownBody

            // SEM357: a call through a callable value whose result path has no EL1 reading.
            // The hints name each fixing annotation over the callable's parameters by
            // position; they are never applied (OD3).
            let callableReadingDiagnostic range problems =
                let place (value: BoundaryPlace) =
                    let root =
                        match value.Root with
                        | EnvironmentRoot
                        | ReceiverRoot -> "self"
                        | ResultRoot -> "result"
                        | ParameterRoot index -> $"parameter{index}"

                    root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

                let describe problem =
                    match problem with
                    | AmbiguousExclusiveSources(target, _) ->
                        $"'{place target}' could borrow exclusively from several inputs"
                    | NoBackingSource(target, _) -> $"'{place target}' has no input that could back it"

                let details = problems |> List.map describe |> String.concat "; "

                { diagnostic
                      "SEM357"
                      bodyTree
                      range
                      $"callable result needs explicit relation facts to preserve its borrow sources and authority: {details}" with
                    Notes =
                        problems
                        |> List.collect (BodylessReading.hints place)
                        |> List.map (fun hint -> $"hint: name the callable's parameters and state {hint}") }

            // Field access through a View or MutView reads its payload's representation.
            let fieldOwnerType typeId =
                match tryDefinition typeId |> Option.map _.Kind with
                | Some(ViewType payload)
                | Some(MutViewType payload) -> payload
                | _ -> typeId

            // The representation-privacy check, evaluated once per use as a pattern.
            let (|PrivateRepresentation|_|) range typeId = bodyPrivateRepresentation typeId range

            let (|PrivateDefinition|_|) range (definition: SemanticTypeDefinition option) =
                definition
                |> Option.bind (fun definition -> bodyPrivateRepresentation definition.TypeId range)

            let (|PrivateField|_|) (name: Token option) (receiver: BoundExpression) =
                name
                |> Option.bind (fun name -> bodyPrivateRepresentation (fieldOwnerType receiver.Type) name.Range)

            let bodyApplications =
                DeclarationIndex.applicationsById declarationState.SourceApplications

            let bodyRangeShape typeId =
                RangeBinding.tryShape bodyAuthenticatedTypes bodyApplications tryDefinition typeId

            let bodyRangeIterShape typeId =
                RangeBinding.tryIterShape bodyAuthenticatedTypes bodyApplications tryDefinition typeId

            // A type parameter is Copy only where a `requires T: Copy` bound in scope proves it.
            let copyBounds = GenericBounds.copyBounds header.Constraints

            let isCopy typeId =
                OwnershipObligations.isDispositionCopy
                    copyBounds
                    (OwnershipObligations.isCopyScalar builtins)
                    (fun typeId ->
                        match tryDefinition typeId with
                        | Some definition -> Some(OwnershipObligations.semanticCopyShape definition)
                        | None ->
                            bodyTryFixedArray typeId
                            |> Option.map (fun array ->
                                OwnershipObligations.fixedArrayCopyShape array.Length array.ElementTypeId))
                    typeId

            let substituteInferenceType supplied =
                let rec substitute visiting typeId =
                    declarationState.CheckInferenceWork()
                    let normalized = bodySubstituteInferredType supplied typeId

                    if normalized <> typeId || Set.contains typeId visiting then
                        normalized
                    else
                        match tryDefinition typeId with
                        | Some { Kind = CallableType contract } ->
                            let visiting = Set.add typeId visiting

                            bodyRequestCallableType
                                { contract with
                                    ParameterTypes = contract.ParameterTypes |> List.map (substitute visiting)
                                    ResultType = substitute visiting contract.ResultType
                                    FailureType = contract.FailureType |> Option.map (substitute visiting) }
                        | _ -> typeId

                substitute Set.empty

            // Read the same unary contracts as value binding. Receiver authority,
            // unsafe admission and arity remain value checks; discovery only interns
            // the result shape and never constructs a value or changes a local.
            let discoverUnaryResult receiver owner (name: Token) =
                let definition = tryDefinition owner

                let storage =
                    match ungroupPlace receiver with
                    | NameExpression _ ->
                        StorageBinding.tryLocalUnary builtins bodyTree name.Range true definition name.Text
                    | _ -> StorageBinding.tryGeneralUnary builtins bodyTree name.Range true definition name.Text

                match FloatOperation.isFloat builtins owner, FloatOperation.receiverOperation name.Text, storage with
                | true, Some(FloatToBits, 0), _ -> Some(FloatOperation.bitsType builtins owner)
                | true, Some(_, 0), _ -> Some owner
                | _, _, Some(Ok contract) ->
                    match contract.Result with
                    | StorageBinding.ReceiverResult -> Some owner
                    | StorageBinding.ExactResult result -> Some result
                    | StorageBinding.AppliedResult(template, payload) ->
                        Some(bodyRequestBuiltinApplication template payload)
                | _ ->
                    bodyTryFixedArray owner
                    |> Option.bind (fun array ->
                        PlaceBinding.tryFixedArrayUnary bodyTree name.Range true name.Text
                        |> Option.bind (Result.toOption)
                        |> Option.map (fun contract ->
                            match contract.ResultTemplate with
                            | Some template -> bodyRequestBuiltinApplication template array.ElementTypeId
                            | None -> builtins.USize))

            let discoveryQueries () : ExpressionInference.Discovery =
                let scope = BodyState.constantScope bodyState

                let constantScope runtimeNames constants =
                    let scope =
                        Map.fold (fun scope name value -> Map.add name (Some value) scope) scope constants

                    Set.fold (fun scope name -> Map.add name None scope) scope runtimeNames

                { Tree = bodyTree
                  Builtins = builtins
                  CheckWork = declarationState.CheckInferenceWork
                  RigidTypes = rigidInferenceTypes
                  IsCopy = isCopy
                  ExpectedOrigin = bodyState.ExpectedOrigin
                  View =
                    fun mutableView typeId ->
                        bodyRequestBuiltinApplication (if mutableView then BuiltinMutView else BuiltinView) typeId
                  FormatProduct = bodyRequestAuthenticatedGenericApplication
                  Definition = tryDefinition
                  AuthenticatedTypes = bodyAuthenticatedTypes
                  Applications = bodyApplications
                  ResolveType =
                    fun runtimeNames constants syntax ->
                        bodyResolveTypeExpression (constantScope runtimeNames constants) syntax
                        |> Result.toOption
                  ContextualNominal = DeclarationCompletion.contextualNominal declarationState
                  ResolveAnnotation =
                    fun runtimeNames constants syntax ->
                        bodyResolveType (constantScope runtimeNames constants) (Some syntax)
                        |> Result.toOption
                  SelectMember = fun owner name -> resolveOwned true owner name |> Result.toOption |> Option.flatten
                  UnaryResult = discoverUnaryResult
                  IndexResult =
                    fun owner item ->
                        RangeBinding.classifyBracketItem bodyTree item
                        |> Result.toOption
                        |> Option.bind (function
                            | Choice1Of2 _ ->
                                let payload =
                                    match tryDefinition owner |> Option.map _.Kind with
                                    | Some(ViewType payload)
                                    | Some(MutViewType payload) -> payload
                                    | _ -> owner

                                bodyTryFixedArray payload
                                |> Option.map (fun array ->
                                    if isCopy array.ElementTypeId then
                                        array.ElementTypeId
                                    else
                                        bodyRequestBuiltinApplication BuiltinView array.ElementTypeId)
                            | Choice2Of2 _ -> None)
                  FixedArrayShape = bodyTryFixedArray
                  FixedArray = bodyRequestFixedArray
                  RuntimeNames = bodyState.Locals.Keys |> Set.ofSeq
                  BindConstant =
                    fun runtimeNames constants syntax ->
                        let scope = constantScope runtimeNames constants

                        synchronize (fun () ->
                            let declared =
                                syntax.Type
                                |> Option.map (fun annotation ->
                                    bodyResolveType scope (Some annotation) |> Result.map Some)
                                |> Option.defaultValue (Ok None)

                            let parameters =
                                SemanticTypeCatalog.parameters declarationState.TypeCatalog
                                |> Seq.filter (fun parameter ->
                                    substitution |> Map.exists (fun _ typeId -> typeId = parameter.TypeId))
                                |> Seq.toList

                            declared
                            |> Result.bind (fun declared ->
                                DeclarationCompletion.bindConstantExpressionWithConstraints
                                    declarationState
                                    bindInitializer
                                    header.Constraints
                                    None
                                    (scope, parameters, substitution, None, declared, syntax.Value, syntax.Range)
                                |> Result.bind (
                                    ConstantBinding.evaluateLocalInitializer
                                        bodyState.ConstantBudget
                                        builtins
                                        describeType
                                        bodyTree
                                        syntax.Range
                                        declared
                                )))
                        |> Result.toOption
                  RepeatExtent =
                    fun runtimeNames constants length ->
                        let constantScope = constantScope runtimeNames constants

                        synchronize (fun () ->
                            DeclarationCompletion.resolveConstantExtentWithBudget
                                declarationState
                                bindInitializer
                                header.Constraints
                                bodyState.ConstantBudget
                                constantScope
                                substitution
                                "SEM215"
                                length)
                        |> Result.toOption
                  SelectCall =
                    fun runtimeNames constants locals syntax ->
                        let scope = constantScope runtimeNames constants

                        match syntax with
                        | NameExpression name when Map.containsKey name.Text locals -> None
                        | NameExpression name ->
                            bodyFindFunctionHeader name
                            |> Result.toOption
                            |> Option.flatten
                            |> Option.map (fun target -> target, List.replicate target.GenericParameters.Length None)
                        | MemberExpression(owner, Some name, _) ->
                            synchronize (fun () ->
                                match
                                    DeclarationCompletion.selectedNominal
                                        declarationState
                                        bindInitializer
                                        header.Constraints
                                        scope
                                        substitution
                                        owner
                                with
                                | Some(ownerHeader, _, explicit) ->
                                    DeclarationCompletion.findOwnedFunctionCandidates
                                        declarationState
                                        bindInitializer
                                        false
                                        ownerHeader.TypeId
                                        name.Text
                                    |> Result.toOption
                                    |> Option.bind (fun candidates ->
                                        candidates
                                        |> List.filter (fun candidate ->
                                            candidate.OwnerTypeId
                                            |> Option.exists (fun owner ->
                                                DeclarationCompletion.declaredOwnerId declarationState owner = ownerHeader.TypeId))
                                        |> function
                                            | [ target ] ->
                                                let pins =
                                                    List.zip ownerHeader.Parameters explicit
                                                    |> List.map (fun (parameter, value) -> parameter.TypeId, value)
                                                    |> Map.ofList

                                                Some(
                                                    target,
                                                    target.GenericParameters
                                                    |> List.map (fun parameter ->
                                                        Map.tryFind parameter.TypeId pins |> Option.flatten)
                                                )
                                            | _ -> None)
                                | None -> bodyResolvePartialFunctionExpression scope syntax |> Result.toOption)
                        | _ -> bodyResolvePartialFunctionExpression scope syntax |> Result.toOption
                  Substitute = substituteInferenceType
                  Infer =
                    fun target explicit prior actual expected ->
                        synchronize (fun () ->
                            DeclarationCompletion.inferFunctionArguments
                                declarationState
                                rigidInferenceTypes
                                target
                                explicit
                                prior
                                actual
                                expected)
                  Contains = bodyContainsInferenceType
                  Tuple = bodyRequestTupleType
                  Callable = bodyRequestCallableType
                  Record = moduleState.ExpressionInferenceFacts.Add
                  Nominal =
                    fun runtimeNames constants syntax ->
                        synchronize (fun () ->
                            DeclarationCompletion.selectedNominal
                                declarationState
                                bindInitializer
                                header.Constraints
                                (constantScope runtimeNames constants)
                                substitution
                                syntax)
                  ApplyNominal =
                    fun header arguments ->
                        synchronize (fun () ->
                            DeclarationCompletion.requestApplication declarationState header arguments)
                  InferNominal =
                    fun header explicit prior equations ->
                        synchronize (fun () ->
                            DeclarationCompletion.inferShapeArguments
                                declarationState
                                rigidInferenceTypes
                                header
                                explicit
                                prior
                                equations) }

            let discoveryLocals () =
                let constants =
                    bodyConstantNames
                    |> Seq.choose (fun name ->
                        bodyResolveConstant None name header.Syntax.Range
                        |> Result.toOption
                        |> Option.map (fun value -> name, value.Type))
                    |> Map.ofSeq

                let lexicalConstants =
                    BodyState.constantScope bodyState
                    |> Map.fold
                        (fun scope name value ->
                            match value with
                            | Some value -> Map.add name value.Type scope
                            | None -> Map.remove name scope)
                        constants

                // A BA10 exclusive alias is named as its payload (fieldAliasUse), so inference
                // sees the payload type, not the MutView the alias is stored as.
                let namedType (local: LocalBinding) =
                    match tryDefinition local.Type |> Option.map _.Kind with
                    | Some(MutViewType payload) when bodyState.FieldAliases.Contains local.Id -> payload
                    | _ -> local.Type

                bodyState.Locals
                |> Seq.fold (fun scope pair -> Map.add pair.Key (namedType pair.Value) scope) lexicalConstants

            let requireThreadOutcomeSend operation range resultType failureType =
                ConcurrencyBinding.requireSend bodyTree range $"{operation} result" (bodyCrossingFacts resultType)
                |> Result.bind (fun () ->
                    match failureType with
                    | Some failureType ->
                        ConcurrencyBinding.requireSend
                            bodyTree
                            range
                            $"{operation} failure"
                            (bodyCrossingFacts failureType)
                    | None -> Ok())

            let ensureRetainedCallbackOutcome range resultType failureType =
                bodyRetainedCallbackFinishHeaders ()
                |> Result.bind (fun targets ->
                    targets
                    |> Seq.choose (fun target ->
                        bodySpecializeFunction
                            range
                            target
                            [ resultType; failureType |> Option.defaultValue builtins.Unit ]
                        |> Result.toOption
                        |> Option.map _.ResultType)
                    |> Seq.toList
                    |> ConcurrencyBinding.retainedOutcome bodyTree range)

            let rec isAllocatorType visiting typeId =
                match DeclarationContracts.tryContextualAllocatorResult builtins header.Constraints visiting typeId with
                | Some result -> result
                | None ->
                    tryDefinition typeId
                    |> Option.bind DeclarationContracts.allocatorRepresentation
                    |> Option.exists (fun representation -> isAllocatorType (Set.add typeId visiting) representation)

            let bindCaptured bind syntax =
                let scope = BodyState.enterCaptured bodyState
                let result = bind syntax
                let states = BodyState.leaveCaptured bodyState scope
                result, states

            // Expected-value adaptation is independent of syntax evaluation so an
            // already-bound receiver keeps the same proven Copy conversion.
            let adaptExpected expected (value: BoundExpression) =
                match tryDefinition value.Type with
                | Some { Kind = ViewType payload } when payload = expected && isCopy expected ->
                    { Kind = BoundUnary(BoundViewRead, value)
                      Type = expected
                      Origin = value.Origin }
                | _ -> value

            // The source declaration of each parameter slot of `target` (the receiver has none), for
            // diagnostics that name where an argument's expected type is declared. An imported
            // header's syntax is synthetic and gives none.
            let headerParameterOrigins (target: FunctionHeader) =
                let declared (range: TextRange) =
                    if SyntheticOrigin.isSynthetic range then
                        None
                    else
                        Some range

                (if target.HasReceiver then [ None ] else [])
                @ (target.Syntax.Parameters |> List.map (_.Range >> declared))

            // The source declaration of a field of a type, when the type is declared in this
            // package's source (an imported field's origin is synthetic).
            let fieldOrigin (field: SemanticField) =
                if SyntheticOrigin.isSynthetic field.Origin then
                    None
                else
                    Some field.Origin

            let withExpectedOrigin origin action =
                let previous = bodyState.ExpectedOrigin
                bodyState.ExpectedOrigin <- origin

                try
                    action ()
                finally
                    bodyState.ExpectedOrigin <- previous

            let bindExpected
                expected
                (bind: ExpressionSyntax -> Result<BoundExpression, Diagnostic>)
                syntax
                : Result<BoundExpression, Diagnostic> =
                let previous = BodyState.setExpected bodyState (Some expected)
                let result = bind syntax
                BodyState.setExpected bodyState previous |> ignore

                result |> Result.map (adaptExpected expected)

            let bindWithoutExpected bind syntax =
                let previous = BodyState.setExpected bodyState None
                let result = withExpectedOrigin None (fun () -> bind syntax)
                BodyState.setExpected bodyState previous |> ignore
                result

            let callableTypeSatisfies requiredType actualType =
                let requiredType = substituteInferenceType [] requiredType
                let actualType = substituteInferenceType [] actualType

                match tryDefinition requiredType, tryDefinition actualType with
                // Both sides are compared by their completed EL1 readings (RE3), so an
                // implied spelling and the equivalent explicit one coerce both ways.
                | Some { Kind = CallableType required }, Some { Kind = CallableType actual } ->
                    CallableContract.satisfies
                        (Map.tryFind NeverType authenticatedTypes)
                        borrowClassifier
                        required
                        actual
                | _ -> false

            // A Change argument also lends its slot for writing: the callee may store any
            // value of the parameter's contract there, so the slot's contract must admit the
            // parameter's as well (no_panic, noalloc and the other ceilings both ways). Scope
            // is the exception: the borrow solver rejects a scoped value stored through a
            // Change parameter (SEM351).
            let callableArgumentAdmits writesBack requiredType actualType =
                match
                    tryDefinition (substituteInferenceType [] requiredType),
                    tryDefinition (substituteInferenceType [] actualType)
                with
                | Some { Kind = CallableType required }, Some { Kind = CallableType actual } ->
                    CallableContract.argumentAdmits
                        (Map.tryFind NeverType authenticatedTypes)
                        borrowClassifier
                        writesBack
                        required
                        actual
                | _ -> false

            // A callable value of unknown origin whose contract has no EL1 reading cannot
            // prove it refines a stated contract: SEM357 at the coercion, with the fixing
            // annotations as hints, instead of a type mismatch.
            let missingReadingCoercion expected (value: BoundExpression) =
                match tryDefinition expected, tryDefinition value.Type with
                | Some { Kind = CallableType required }, Some { Kind = CallableType actual } when
                    not (List.isEmpty (CallableContract.missingReading borrowClassifier actual))
                    && CallableContract.satisfies
                        (Map.tryFind NeverType authenticatedTypes)
                        borrowClassifier
                        required
                        { actual with
                            Relations = required.Relations }
                    ->
                    Some(
                        callableReadingDiagnostic value.Origin (CallableContract.missingReading borrowClassifier actual)
                    )
                | _ -> None

            let coerceCallableArgument expected (value: BoundExpression) =
                let compatible writesBack actual =
                    actual = expected || callableArgumentAdmits writesBack expected actual

                match value.Kind with
                | BoundPass(index, mode, retires, cleanup, nested) when
                    compatible (mode = Change) value.Type || compatible (mode = Change) nested.Type
                    ->
                    let nested =
                        if compatible (mode = Change) nested.Type then
                            ClosureBinding.refineValue callableTypeSatisfies expected nested
                        else
                            nested

                    { value with
                        Kind = BoundPass(index, mode, retires, cleanup, nested)
                        Type = expected }
                | _ when compatible false value.Type -> ClosureBinding.refineValue callableTypeSatisfies expected value
                | _ ->
                    match missingReadingCoercion expected value with
                    | Some problem ->
                        bodyState.Errors.Add problem
                        { value with Type = expected }
                    | None -> value

            // MustDrop and owned disposition (MustDrop or StorageReclaim) are distinct questions
            // over one catalog shape. A type parameter in the MustDrop scope (`requires T:
            // MustDrop`, a default template's Self, interface parameters and associated slots,
            // and the associated types of these) is a MustDrop root here (decision BF-G3); any
            // other one admits only arguments with no cleanup obligation, which every call
            // checks from the signature.
            let inMustDropScope =
                DeclarationCompletion.mustDropScope declarationState header.Constraints

            // Every List carries a discharge policy (a generic payload is never default-noop),
            // so reclaiming a List of a MustDrop-scope payload discharges each remaining item at
            // instantiation, as `Iterator.Collect`'s list on a failure edge (BF-G3, ruling A).
            // The permission covers the List value itself (the queried root), exactly as MIR's
            // registered-cleanup rule exempts only a storage-owner root: a List reached as a
            // member (a field of `Bag[I.Item]`, a tuple element) or stored as another
            // container's payload carries its payload's obligation, so the template gets the
            // concrete twin's diagnostic (SEM166, SEM227) rather than an instance internal error.
            let ownedDispositionQuery includeStorage policyDischargedRoot typeId =
                OwnershipObligations.requiresCleanup
                    UnknownHasNoCleanup
                    (OwnershipObligations.isCopyScalar builtins)
                    (fun reached ->
                        match bodyTryFixedArray reached with
                        | _ when inMustDropScope reached -> Some OwnershipObligations.mustDropParameterShape
                        | Some array ->
                            Some(OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
                        | None ->
                            tryDefinition reached
                            |> Option.map (fun definition ->
                                match definition.Kind with
                                | ListType payload when
                                    policyDischargedRoot
                                    && reached = typeId
                                    && not includeStorage
                                    && inMustDropScope payload
                                    ->
                                    OwnershipObligations.policyDischargedShape
                                | _ when includeStorage ->
                                    OwnershipObligations.semanticOwnedDispositionShape definition
                                | _ -> OwnershipObligations.semanticCleanupShape definition))
                    typeId

            let requiresOwnedDisposition includeStorage typeId =
                ownedDispositionQuery includeStorage true typeId

            let isMustDrop typeId = requiresOwnedDisposition false typeId

            // A container payload is stored, never the queried List local: it needs a
            // discharge exactly when it carries a cleanup obligation, with no policy permission.
            let payloadRequiresDischarge typeId =
                ownedDispositionQuery false false typeId

            // An incoming Take parameter is no registered storage-owner root either: MIR exempts
            // only such a root from its exit and cancellation checks (MIR055), so a parameter's
            // disposition is the same unexempted query as a stored payload's. A generic
            // `take a: List[T]` then needs the concrete twin's disposition (SEM170) on every
            // exit edge, a suspension included (BP-R257g, BP-R257h).
            let incomingRequiresDisposition typeId = payloadRequiresDischarge typeId

            // BORROW-CLOSEOUT-002 C6 C (BP-R261a/b): source that moves or registers a value states
            // that transfer by the value's own reading, never the policy-discharged one. A generic
            // `List[T]` whose payload is in MustDrop scope needs the visible `take` and admits
            // `use` exactly as its concrete MustDrop twin does; the BF-G3 ruling-A permission
            // (isMustDrop) covers only the compiler's own reclaim of a body-local root.
            let transferIsMustDrop typeId = payloadRequiresDischarge typeId

            // An old value may be overwritten in place when nothing reachable through its
            // owned storage needs a disposition or is a reference count, erased owner or
            // callable. One walk judges each reachable type once (GraphComponents.allReachable),
            // so a recursive back edge adds nothing: a storage-recursive type is retirable
            // exactly when its finite member set is (RS1, Step 5).
            let canImplicitlyRetire typeId =
                typeId
                |> GraphComponents.allReachable (fun typeId ->
                    if isMustDrop typeId then
                        None
                    else
                        match bodyTryFixedArray typeId with
                        | Some array when ConstantExtent.isZero array.Length -> Some []
                        | Some array -> Some [ array.ElementTypeId ]
                        | None ->
                            match tryDefinition typeId with
                            | None -> if isCopy typeId then Some [] else None
                            | Some definition ->
                                match definition.Kind with
                                // An unmarked callable's environment is obligation-free: its old
                                // value is reclaimed as storage (CE1). A `must_drop` one is
                                // MustDrop, rejected above.
                                | CallableType _ -> Some []
                                | SharedType _
                                | WeakType _
                                | ErasedInterfaceType _ -> None
                                | BoxType payload
                                | ListType payload
                                | OwnedArrayType payload
                                | OpaqueType payload
                                | SmallListType(payload, _, _)
                                | SmallListIteratorType payload -> Some [ payload ]
                                | _ ->
                                    Some(
                                        (definition.Fields |> List.map _.Type)
                                        @ (definition.Cases
                                           |> List.collect (fun case -> case.Fields |> List.map _.Type))
                                    ))

            let isCallableType typeId =
                tryDefinition typeId
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | CallableType _ -> true
                    | _ -> false)

            // CE8: a callable coercion that fails on the `must_drop` permission says so. A
            // `must_drop` value never narrows to an unmarked type (it may carry obligations);
            // an unmarked value reaches a `must_drop` type only by widening, so a mismatch in
            // that direction is an invariant slot (a `change` parameter).
            let callablePermissionNotes expected actual =
                match tryDefinition expected, tryDefinition actual with
                | Some { Kind = CallableType expectedContract }, Some { Kind = CallableType actualContract } when
                    expectedContract.MustDrop <> actualContract.MustDrop
                    ->
                    if actualContract.MustDrop then
                        [ $"a must_drop callable may carry cleanup obligations; '{describeType expected}' admits only obligation-free environments" ]
                    else
                        [ $"a change slot keeps its callable type exactly; '{describeType actual}' does not widen to '{describeType expected}' there" ]
                | _ -> []

            let isNeverType typeId =
                Map.tryFind NeverType authenticatedTypes = Some typeId

            let wholeOwnerFieldRoot syntax =
                PlaceBinding.wholeOwnerCandidate bodyState syntax
                |> Option.bind (fun (root, local, name) ->
                    let hasCleanup, _ =
                        DeclarationContracts.tryCleanup completedCleanupHeaders local.Type

                    let moduleOwnedOpaqueRepresentation =
                        tryDefinition local.Type
                        |> Option.exists (fun definition ->
                            match definition.Kind, definition.Fields with
                            | OpaqueType _, [ representation ] -> representation.Name = name
                            | _ -> false)

                    let currentCleanupReceiver =
                        bodyState.BodyIsCleanup
                        && header.OwnerTypeId = Some local.Type
                        && (bodyState.BodyParameters
                            |> List.tryHead
                            |> Option.exists (fun parameter ->
                                parameter.Mode = Take
                                && parameter.Type = local.Type
                                && parameter.LocalId = local.Id))

                    let transferredTakeParameter =
                        bodyState.BodyParameters
                        |> List.exists (fun parameter ->
                            parameter.Mode = Take
                            && parameter.Type = local.Type
                            && parameter.LocalId = local.Id)
                        && not (bodyState.ArmedUses.ContainsKey local.Id)

                    let opaqueRepresentationAuthority =
                        moduleOwnedOpaqueRepresentation
                        && (transferredTakeParameter || currentCleanupReceiver)

                    let cleanupSafe =
                        opaqueRepresentationAuthority
                        || (PatternBinding.ownerCleanupSafe
                                true
                                true
                                bodyState.BodyIsCleanup
                                header.OwnerTypeId
                                local.Type
                                hasCleanup
                            && (not hasCleanup || currentCleanupReceiver))

                    if not cleanupSafe then
                        None
                    else
                        tryDefinition local.Type
                        |> PlaceBinding.otherOwnerFields name
                        |> Option.filter (List.forall (fun field -> isCopy field.Type))
                        |> Option.map (fun _ -> root, local))

            let isViewField expression =
                PlaceBinding.viewFieldReceiverTypes expression
                |> Seq.exists (fun typeId -> PlaceBinding.isView (tryDefinition typeId))

            let isNonCopyViewField (expression: BoundExpression) =
                isViewField expression
                && (match bodyResolveBuiltinApplication expression.Type |> Option.map fst with
                    | Some(ViewType payload)
                    | Some(MutViewType payload) -> not (isCopy payload)
                    | _ -> not (isCopy expression.Type))

            let projectedFieldType (expression: BoundExpression) =
                PlaceBinding.projectedField expression
                |> Option.bind (fun (receiver, fieldId) ->
                    tryDefinition (fieldOwnerType receiver.Type)
                    |> Option.bind (fun definition ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.FieldId = fieldId)
                        |> Option.map _.Type))

            let isFreshProjectedView expectedType (expression: BoundExpression) =
                match projectedFieldType expression, tryDefinition expectedType |> Option.map _.Kind with
                | Some sourceType, (Some(ViewType payload) | Some(MutViewType payload)) -> sourceType = payload
                | _ -> false

            let isWriteTokenFieldProjection expectedType operand (expression: BoundExpression) =
                match projectedFieldType expression, tryDefinition expectedType, operand with
                | Some sourceType, Some definition, MemberExpression _ when
                    sourceType = expectedType && SemanticBorrowTypes.writeToken definition
                    ->
                    true
                | _ -> false

            // The ownership admission of a `let` initializer, shared by a name binding
            // and a tuple binding: a non-Copy View field, an Allocator and a MustDrop
            // value cannot be bound by `let`.
            // A BA10 exclusive alias of a non-Copy payload is a borrowed place: it is used in
            // place (a field step, a Look or Change argument), never copied or moved out
            // into another binding. Moving the payload needs `match take` on an owned local.
            let exclusiveAliasValueProblem (value: BoundExpression) =
                match PlaceBinding.viewReadOfLocal value with
                | Some(local, _) when bodyState.FieldAliases.Contains local && not (isCopy value.Type) ->
                    Some(
                        diagnostic
                            "SEM207"
                            bodyTree
                            value.Origin
                            "a pattern binding out of a field borrows that field (BA10); its payload cannot be moved or copied out"
                    )
                | Some _
                | None -> None

            let letInitializerProblem range (value: BoundExpression) =
                // A write token stored in a View's field is a shared downgrade (OD2b),
                // as the same field read through a Look parameter is: binding it copies no
                // ownership, and TokenReach rejects a write through the binding.
                if
                    isNonCopyViewField value
                    && not (projectedFieldType value |> Option.exists isWriteToken)
                then
                    Some(
                        diagnostic
                            "SEM206"
                            bodyTree
                            range
                            "non-Copy field observation through a View cannot transfer ownership"
                    )
                elif value.Type = builtins.Allocator then
                    Some(
                        diagnostic "SEM148" bodyTree range "Allocator can only be transported through using parameters"
                    )
                elif isMustDrop value.Type then
                    Some(diagnostic "SEM166" bodyTree range "MustDrop values must be bound with use or transferred")
                else
                    exclusiveAliasValueProblem value

            let mustDropTemporaryProblem = temporaryObservationProblem isMustDrop bodyTree

            let armedLocals (expression: BoundExpression) =
                if isCopy expression.Type then
                    Set.empty
                else
                    BoundFlow.expressionLocals expression |> BodyState.armedLocals bodyState

            let isBox typeId =
                tryDefinition typeId
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | BoxType _
                    | ListType _
                    | OwnedArrayType _ -> true
                    | _ -> false)

            // The storage kind an `isBox` owner-provenance message names (SEM152, SEM153; A42).
            let storageName typeId =
                match tryDefinition typeId |> Option.map _.Kind with
                | Some(ListType _) -> "List"
                | Some(OwnedArrayType _) -> "OwnedArray"
                | _ -> "Box"

            // The shared storage-owner root rule (OwnershipObligations.storageOwnerRoot, the
            // twin of MirStorageOwners.isRoot): Box, List, OwnedArray and an unmarked
            // `func take` callable. A bare statement discard of one has no reclaim point
            // (SEM149, K58); `_ = value` and an owning binding reclaim it.
            let isStorageOwnerRoot typeId =
                tryDefinition typeId
                |> Option.exists OwnershipObligations.semanticStorageOwnerRoot

            // A struct, tuple, union or fixed array that holds a storage owner in a field,
            // payload or element: StorageReclaim reclaims it field by field where an owning
            // binding ends, so a discarded one has no reclaim point (SEM149), like a Box.
            let ownsNestedStorage typeId =
                let rec reaches visited typeId =
                    if Set.contains typeId visited then
                        false
                    elif isStorageOwnerRoot typeId then
                        true
                    else
                        let visited = Set.add typeId visited

                        match bodyTryFixedArray typeId with
                        | Some array -> not (ConstantExtent.isZero array.Length) && reaches visited array.ElementTypeId
                        | None ->
                            match tryDefinition typeId with
                            // A type parameter carries no obligation in its template (decision
                            // BF-G3); a storage owner it stands for in an instance is reclaimed
                            // where the discarded temporary's statement ends.
                            | None -> false
                            | Some definition ->
                                match definition.Kind with
                                | SmallListType(payload, _, _) -> reaches visited payload
                                | _ ->
                                    (definition.Fields |> List.exists (fun field -> reaches visited field.Type))
                                    || (definition.Cases
                                        |> List.exists (fun case ->
                                            case.Fields |> List.exists (fun field -> reaches visited field.Type)))

                not (isStorageOwnerRoot typeId) && reaches Set.empty typeId

            let addLocal = BodyState.addLocal bodyState bodyTree
            let localNames = BodyState.localNames bodyState

            let availability = BodyState.availability bodyState
            let retirements = BodyState.retirements bodyState
            let restoreRetirements = BodyState.restoreRetirements bodyState
            let restoreAvailability = BodyState.restoreAvailability bodyState
            let restoreLocals = BodyState.restoreLocals bodyState

            let rec negatedPatternLocals (expression: BoundExpression) =
                match expression.Kind with
                | BoundIs(_, _, pattern, _, true) -> BoundFlow.patternLocals pattern
                | BoundUnary(_, nested) -> negatedPatternLocals nested
                | BoundBinary(left, _, right) -> negatedPatternLocals left @ negatedPatternLocals right
                | _ -> []

            let isBorrowedType typeId =
                match tryDefinition typeId |> Option.map _.Kind with
                | Some(ViewType _)
                | Some(MutViewType _) -> true
                | _ -> not (isCopy typeId)

            let borrowedResultLocals = HashSet<LocalId>()

            // The loop depth whose `while` condition is being bound (SE-W1): a break or
            // continue written there would leave that loop from neither inside nor outside
            // its body, so it is rejected. A closure body or a loop nested in the condition
            // binds at another depth or resets it.
            let whileConditionDepth = ref -1

            // The pattern bindings a borrowed subject lent (BA10). A join is checked after
            // its arms' bindings left scope, so their lending outlives the scope here.
            let lentPatternLocals = HashSet<LocalId>()

            let recordLentPatternLocals previousIds borrowedSubject =
                if borrowedSubject then
                    for binding in bodyState.Locals.Values do
                        if binding.Borrowed && not (Set.contains binding.Id previousIds) then
                            lentPatternLocals.Add binding.Id |> ignore

            // A value join (match, value `if`, value block, catch) yields one of its
            // results: a result that is a borrowed place makes transferring the join (a
            // return, a store or a take argument) a transfer of that place (GC4).
            let borrowedJoinValue (value: BoundExpression) =
                (value.Kind.IsBoundMatch
                 || value.Kind.IsBoundBlockValue
                 || value.Kind.IsBoundCatch)
                && (BoundFlow.retainedOwnerLocals isCopy value
                    |> Seq.exists (fun local ->
                        bodyState.LookParameters.Contains local
                        || lentPatternLocals.Contains local
                        || bodyState.Locals.Values
                           |> Seq.exists (fun candidate -> candidate.Id = local && candidate.Borrowed)))

            let withWhileConditionDepth depth (bind: unit -> 'T) : 'T =
                let outerConditionDepth = whileConditionDepth.Value
                whileConditionDepth.Value <- depth

                try
                    bind ()
                finally
                    whileConditionDepth.Value <- outerConditionDepth

            let borrowedBound =
                PatternBinding.borrowedValue
                    bodyState
                    isBorrowedType
                    isWriteToken
                    tryDefinition
                    borrowedResultLocals.Contains

            // The owned local a `let`/`var` initializer names whole (`let s = h`): lowering
            // moves it into the new local (transferOwnedLocal), so the binding retires here
            // and a later use is SEM117, not a MIR032. A borrowed or Change-parameter root
            // stays in place as an alias; a MustDrop or Box local keeps its own rules.
            let movedInitializerLocal (value: BoundExpression) (syntax: ExpressionSyntax) =
                ArgumentBinding.rootLocal (BindingModel.ungroupPlace syntax)
                |> Option.bind (fun token ->
                    match bodyState.Locals.TryGetValue token.Text with
                    | true, local -> Some(token, local)
                    | false, _ -> None)
                |> Option.filter (fun (_, local) ->
                    value.Kind = BoundLocal local.Id
                    && not (isCopy value.Type)
                    && not (isMustDrop value.Type)
                    && not (isBox value.Type)
                    && not (borrowedBound value)
                    && not (bodyState.ArmedUses.ContainsKey local.Id)
                    && not (
                        bodyState.BodyParameters
                        |> List.exists (fun parameter -> parameter.LocalId = local.Id && parameter.Mode = Change)
                    ))

            let parameters = BodyState.bindParameters bodyTree bodyState header

            // A Look parameter of a type that is not proven Copy is borrowed, generic or not
            // (decision GC4): its value is never copied or moved out.
            let borrowedLookParameters (parameters: BoundParameter list) =
                parameters
                |> List.filter (fun parameter -> parameter.Mode = Look && not (isCopy parameter.Type))
                |> List.map _.LocalId
                |> Set.ofList

            bodyState.LookParameters <- borrowedLookParameters parameters

            // RS2's suspension position (amendment K42): the owned bindings still available
            // at a suspension point stay in the frame that a cancellation reclaims. Look and
            // Change parameters, views, field aliases, a match subject that the arm's pattern
            // bindings represent (they hold its ownership) and the bindings of frames
            // enclosing a closure body are not that frame's to reclaim.
            let recordSuspensionHolds range =
                let lent =
                    parameters @ bodyState.BodyParameters
                    |> List.filter (fun parameter -> parameter.Mode <> Take)
                    |> List.map _.LocalId
                    |> Set.ofList

                for KeyValue(name, local) in bodyState.Locals do
                    if
                        local.Available
                        && not local.Borrowed
                        && not (lent.Contains local.Id)
                        && not (bodyState.FieldAliases.Contains local.Id)
                        && not (bodyState.RepresentedPatternSubjects.Contains local.Id)
                        && not (bodyState.EnclosingFrameLocals.Contains local.Id)
                    then
                        moduleState.SuspensionHolds.Add((local.Type, $"'{name}'", range))

            let requiresIncomingDisposition failureEdge (parameter: BoundParameter) =
                parameter.Mode = Take
                && (incomingRequiresDisposition parameter.Type
                    || (failureEdge
                        && bodyState.AmbientFailureType.IsSome
                        && not (isCopy parameter.Type)))

            let requiresConsistentOwnership (local: LocalBinding) =
                isMustDrop local.Type
                || (not bodyState.BodyIsCleanup
                    && bodyState.BodyParameters
                       |> List.exists (fun parameter ->
                           requiresIncomingDisposition true parameter && parameter.LocalId = local.Id))

            let patternOwnerDiagnostics candidates outgoing range =
                PatternBinding.pendingOwners bodyState candidates outgoing
                |> Seq.choose (fun (name, local) ->
                    if requiresConsistentOwnership local then
                        Some(PatternBinding.ownerExitDiagnostic bodyTree range name)
                    else
                        None)

            // A literal of a generic type's application must satisfy the type's own bounds.
            let admitTypeBounds range (value: BoundExpression) =
                match
                    synchronize (fun () ->
                        DeclarationCompletion.typeApplicationBoundProblem
                            declarationState
                            bindInitializer
                            header.Constraints
                            range
                            value.Type)
                with
                | Some problem -> Error problem
                | None -> Ok value

            let validatePatternOwners candidates outgoing range =
                patternOwnerDiagnostics candidates outgoing range
                |> Seq.iter bodyState.Errors.Add

            // Pattern scopes emit MirStorageDead on every leaving edge. The primitive
            // reclaim owner handles final storage; semantic obligations still need
            // an explicit disposition before the scope joins another path.
            let validatePatternExit candidates outgoing range =
                validatePatternOwners candidates outgoing range

            // The one Panic-edge obligation check (decision MP1): a MustDrop owner that no
            // `use`/`defer` registration covers (a pending pattern owner or Take
            // parameter) must not be live where the body may panic. An explicit `panic`
            // reports at once; an operation that may panic reports through the same
            // owners, deferred for calls until their effect summaries are known.
            // Change parameters whose value is not proven Copy and is currently moved out: the
            // place must be restored before any exit, a Panic edge included (decision GC4).
            let movedChangeParameters () =
                bodyState.BodyParameters
                |> List.filter (fun parameter ->
                    parameter.Mode = Change
                    && not (isCopy parameter.Type)
                    && not (
                        bodyState.Locals.Values
                        |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available)
                    ))

            let changeExitDiagnostic range (parameter: BoundParameter) exit =
                diagnostic
                    "SEM207"
                    bodyTree
                    range
                    $"Change parameter '{parameter.Name}' was moved out and is not restored {exit}"

            // A moved Change parameter must be restored before every exit (decision GC4): a
            // Panic edge and a suspension, where a cancellation exits (A38, A40), included.
            let changeEdgeDiagnostics edge range =
                let exit =
                    match edge with
                    | PatternBinding.PanicEdge -> "where this operation may panic"
                    | PatternBinding.CancellationEdge -> "at this suspension, where a cancellation exits"

                movedChangeParameters ()
                |> Seq.map (fun parameter -> changeExitDiagnostic range parameter exit)

            // Whether `use` can register a value of this type: a Take callable, or a type with
            // one exact @cleanup (the SEM170 advice names `use` only then). A pure, synchronized
            // lookup: diagnostics are also built speculatively (closure Take candidates), so it
            // must request no application and must not race the parallel binder.
            let registrable typeId =
                tryDefinition typeId
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> contract.Invocation = Take
                    | _ -> false)
                || synchronize (fun () ->
                    match DeclarationContracts.tryCleanup completedCleanupHeaders typeId with
                    | true, _ -> true
                    | _ ->
                        Seq.concat
                            [ declarationState.Headers :> seq<FunctionHeader>
                              declarationState.CollectionCleanupHeaders :> seq<FunctionHeader>
                              declarationState.ImportedHeaders :> seq<FunctionHeader>
                              declarationState.ImportedTemplateHeaders :> seq<FunctionHeader> ]
                        |> MemberBinding.cleanupCandidates
                            builtins
                            (DeclarationIndex.applicationsById declarationState.SourceApplications)
                            typeId
                        |> List.length = 1)

            // One report per owner at one operation: nested operators that share
            // a start (`a + b + c`) would otherwise repeat the same diagnostic.
            let unreported (problems: seq<Diagnostic>) =
                problems
                |> Seq.filter (fun (problem: Diagnostic) ->
                    Seq.append bodyState.Errors cancellationEdges
                    |> Seq.exists (fun (known: Diagnostic) ->
                        known.Id = problem.Id
                        && known.FileId = problem.FileId
                        && (known.Range |> Option.map _.Start) = (problem.Range |> Option.map _.Start)
                        && known.Message = problem.Message)
                    |> not)
                |> List.ofSeq

            let exitEdgeDiagnostics edge range =
                // A NoSuspend value may not be held across a suspension at all, registered or
                // not: MIR reports it there (SEM349), which is that site's one report.
                let cancellationObliged requiresDisposition typeId =
                    requiresDisposition typeId
                    && not (bodyCrossingFacts typeId |> Set.contains NoSuspendRequired)

                let owners =
                    PatternBinding.pendingOwners bodyState bodyState.PatternOwners None
                    |> Seq.choose (fun (name, local) ->
                        let obliged =
                            match edge with
                            | PatternBinding.PanicEdge -> requiresConsistentOwnership local
                            | PatternBinding.CancellationEdge -> cancellationObliged isMustDrop local.Type

                        if obliged then
                            Some(
                                PatternBinding.exitEdgeDiagnostic
                                    edge
                                    (registrable local.Type)
                                    bodyTree
                                    range
                                    name
                                    local.Origin
                            )
                        else
                            None)

                let parameters =
                    if bodyState.BodyIsCleanup then
                        Seq.empty
                    else
                        bodyState.BodyParameters
                        |> Seq.filter (fun parameter ->
                            requiresIncomingDisposition false parameter
                            && PatternBinding.pendingParameter bodyState parameter
                            && (match edge with
                                | PatternBinding.PanicEdge -> true
                                | PatternBinding.CancellationEdge ->
                                    cancellationObliged incomingRequiresDisposition parameter.Type))
                        |> Seq.map (fun parameter ->
                            PatternBinding.exitEdgeDiagnostic
                                edge
                                (registrable parameter.Type)
                                bodyTree
                                range
                                parameter.Name
                                (Some parameter.Origin))

                Seq.concat [ owners; parameters; changeEdgeDiagnostics edge range ]
                |> unreported

            // Inside a scoped closure body, an outer MustDrop owner that the body later
            // takes becomes an implicit Take capture only after capture inference. Each
            // operation that may panic records the outer owners still available there;
            // once inference proves an owner a Take capture, the same Panic-edge
            // diagnostic is reported (deferred for calls, like the owners above).
            let closureTakeCandidates =
                Stack<Set<LocalId> * ResizeArray<LocalId * EdgeReport * Diagnostic>>()

            let recordClosureTakeCandidates report range =
                if closureTakeCandidates.Count > 0 then
                    let outerOwners, candidates = closureTakeCandidates.Peek()

                    let edge =
                        match report with
                        | AtCall _
                        | AtOperation -> PatternBinding.PanicEdge
                        | AtSuspension -> PatternBinding.CancellationEdge

                    for KeyValue(name, local) in bodyState.Locals do
                        if outerOwners.Contains local.Id && local.Available then
                            candidates.Add(
                                local.Id,
                                report,
                                PatternBinding.exitEdgeDiagnostic
                                    edge
                                    (registrable local.Type)
                                    bodyTree
                                    range
                                    name
                                    local.Origin
                            )

            // A suspension point is a cancellation exit (decision EI-CANCEL-MUSTDROP): the
            // MustDrop owners live there, which no registration covers, are reported like a
            // Panic edge's. The reports wait in the module, so that K42's SEM150 at the same
            // suspension, which `use` cannot fix, is the one report there.
            let recordCancellationEdge range =
                exitEdgeDiagnostics PatternBinding.CancellationEdge range
                |> List.iter cancellationEdges.Add

                recordClosureTakeCandidates AtSuspension range

            // A primitive operation is a Panic edge exactly when the canonical
            // PrimitiveEffect table says it may panic (BA4, MP1); an expression or an
            // assigned place (an indexed write) reports it here.
            let primitivePanicEdge (expression: BoundExpression) =
                if
                    BoundOperation.expressionEffect
                        (fun typeId ->
                            bodyTryFixedArray typeId
                            |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                        expression.Kind
                    |> Option.exists PrimitiveEffect.mayPanic
                then
                    exitEdgeDiagnostics PatternBinding.PanicEdge expression.Origin
                    |> List.iter bodyState.Errors.Add

                    recordClosureTakeCandidates AtOperation expression.Origin

            // A Change parameter lends its place: a value that is not proven Copy may be moved
            // out only when the place is restored before every exit (decision GC4).
            let validateChangeRestored range =
                movedChangeParameters ()
                |> List.iter (fun parameter ->
                    bodyState.Errors.Add(changeExitDiagnostic range parameter "before this exit"))

            // A body that falls through exits at its closing brace, the last character of its range.
            let validateChangeRestoredAtEnd (range: TextRange) =
                validateChangeRestored (TextRange.create (max range.Start (TextRange.finish range - 1)) 1)

            let validateMustDropExit failureEdge range =
                validatePatternOwners bodyState.PatternOwners None range
                validateChangeRestored range

                if not bodyState.BodyIsCleanup then
                    bodyState.BodyParameters
                    |> List.filter (fun parameter ->
                        requiresIncomingDisposition failureEdge parameter
                        && PatternBinding.pendingParameter bodyState parameter)
                    |> List.iter (fun parameter ->
                        bodyState.Errors.Add(
                            PatternBinding.parameterExitDiagnostic
                                bodyTree
                                range
                                bodyState.AmbientFailureType.IsSome
                                parameter
                        ))

            let patternOwnerType typeId =
                match tryDefinition typeId |> Option.map _.Kind with
                | Some(ViewType payload)
                | Some(MutViewType payload) -> payload
                | _ -> typeId

            // A shared view observes storage-owner reads in place, including a Box
            // held in a checked element. This receiver never gains ownership or mutable
            // authority. Every other member keeps the view as its receiver.
            let viewedStorageOwner typeId (memberName: string) (arguments: ExpressionSyntax list) =
                match tryDefinition typeId |> Option.map _.Kind with
                // A checked element access of a viewed fixed array (`h[i].GetChecked(j)`)
                // reads through the element's view, as AsSpan does (FR25, A6).
                | Some(ViewType payload) when
                    memberName = "GetChecked"
                    && arguments.Length = 1
                    && (bodyTryFixedArray payload).IsSome
                    ->
                    Some payload
                | Some(ViewType payload) when arguments.IsEmpty ->
                    match tryDefinition payload |> Option.map _.Kind, memberName with
                    | Some(BoxType _), "Get" -> Some payload
                    | Some(ListType _), ("Count" | "Capacity" | "AsSpan" | "Iter")
                    | Some(OwnedArrayType _), ("Count" | "AsSpan" | "Iter")
                    | Some(SmallListType _), ("Count" | "Capacity" | "AsSpan" | "Iter") -> Some payload
                    | _, ("Count" | "AsSpan") when (bodyTryFixedArray payload).IsSome -> Some payload
                    | _ -> None
                | _ -> None

            let externalSealedPattern typeId =
                let owner = patternOwnerType typeId

                tryDefinition owner
                |> Option.exists (fun definition -> definition.Sealed && not (bodyIsLocalType owner))

            // The root name and field path of a place rooted at a name (`o.B.C` is `o`, [B; C]).
            let rec fieldChain syntax =
                match syntax with
                | NameExpression token -> Some(token, [])
                | MemberExpression(receiver, Some field, _) ->
                    fieldChain receiver |> Option.map (fun (root, path) -> root, path @ [ field ])
                | _ -> None

            // PARTIAL-MOVE-RECLAIM-001 (BB2): the hidden local that holds a remaining field of a
            // split owner, keyed by the owner's local (never its name) and live only in the scope
            // that declared it.
            let splitTarget syntax =
                match fieldChain syntax with
                | Some(root, (_ :: _ as path)) ->
                    match bodyState.Locals.TryGetValue root.Text with
                    | true, local when not local.Available ->
                        match bodyState.Splits.TryGetValue local.Id with
                        | true, split ->
                            let routed =
                                Map.tryFind (path |> List.map _.Text |> String.concat ".") split.Remaining
                                |> Option.filter bodyState.Locals.ContainsKey

                            if routed.IsSome then
                                bodyState.SplitRoutes.Add((local.Id, root.Range))

                            routed
                        | _ -> None
                    | _ -> None
                | _ -> None

            // A place that names a remaining field of a split owner reads its hidden local instead:
            // `owner.field` (at any depth) and any place, call receiver or passed operand built on it.
            let rec splitPlace syntax =
                match syntax with
                | MemberExpression(receiver, field, range) ->
                    // One splitTarget call per place: it records the routed read (SplitRoutes).
                    (match
                        field
                        |> Option.bind (fun token -> splitTarget syntax |> Option.map (fun hidden -> token, hidden))
                     with
                     | Some(token, hidden) ->
                         NameExpression
                             { token with
                                 Text = hidden
                                 Range = range }
                     | None -> MemberExpression(splitPlace receiver, field, range))
                | BracketExpression(receiver, items, range) -> BracketExpression(splitPlace receiver, items, range)
                | GroupedExpression(inner, range) -> GroupedExpression(splitPlace inner, range)
                | PassingExpression(mode, operand, range) -> PassingExpression(mode, splitPlace operand, range)
                | CallExpression(callee, arguments, range) -> CallExpression(splitPlace callee, arguments, range)
                | _ -> syntax

            let splitting syntax =
                if bodyState.Splits.Count = 0 then
                    syntax
                else
                    splitPlace syntax

            // Only a representation visible here is split: a module-private type of another
            // module keeps its fields behind SEM369 (C6 review F2), reported by the ordinary path.
            // An imported type's representation is visible here only when the type (or its
            // template) is imported by name in this module: a non-exported type reached through
            // an exported function has no name here, so it never splits (CO-R87).
            let importedVisible (place: ExpressionSyntax) typeId (definition: SemanticTypeDefinition) =
                let range = expressionRange place

                let template =
                    match
                        (DeclarationIndex.applicationsById declarationState.SourceApplications).TryGetValue typeId
                    with
                    | true, application ->
                        match application.Template with
                        | DeclaredTemplate header ->
                            tryDefinition header
                            |> Option.map (fun headerDefinition -> headerDefinition.Name, header)
                        | _ -> None
                    | _ -> None

                (definition.Name, typeId) :: Option.toList template
                |> List.exists (fun (name, candidate) ->
                    ModuleScope.importsType declarationState.Scope range name candidate)

            // PARTIAL-MOVE-RECLAIM-001 (BB2): a move of the non-Copy field path `o.F` (`o.B.C`)
            // out of an available owned local or Take parameter `o` splits `o` when every
            // aggregate on the path is a plain struct or tuple (no cleanup routine, no MustDrop
            // root or obligation, not sealed) and some field left behind owns something; with
            // only Copy fields left, the field leaves with its retired single-field owner as
            // before. Returns the owner and, per aggregate on the path, its definition and the
            // field that moves on.
            let splitPlan (place: ExpressionSyntax) =
                let splittable typeId =
                    let hasCleanup, _ = DeclarationContracts.tryCleanup completedCleanupHeaders typeId

                    tryDefinition typeId
                    |> Option.filter (fun definition ->
                        (definition.Kind.IsStructType || definition.Kind.IsTupleType)
                        // A struct of this package, or an exported imported struct whose
                        // representation is not module-owned (CO-R87, refining rev-c6-2 F2): a
                        // non-exported or opaque imported type never splits.
                        && (definition.Kind.IsTupleType
                            || (DeclarationIndex.localTypeHeader
                                    declarationState.Names
                                    declarationState.SourceApplications
                                    typeId)
                                .IsSome
                            || (definition.Exported
                                && not definition.ModuleOwned
                                && importedVisible place typeId definition))
                        && (bodyPrivateRepresentation typeId (expressionRange place)).IsNone
                        && not hasCleanup
                        && not definition.MustDropRoot
                        && not definition.Sealed
                        && not (isMustDrop typeId))

                let rec layers typeId (fields: Token list) =
                    match fields with
                    | [] -> Some []
                    | field :: rest ->
                        splittable typeId
                        |> Option.bind (fun definition ->
                            definition.Fields
                            |> List.tryFind (fun candidate -> candidate.Name = field.Text)
                            |> Option.bind (fun moved ->
                                layers moved.Type rest |> Option.map (fun inner -> (definition, moved) :: inner)))

                match fieldChain (BindingModel.ungroupPlace place) with
                | Some(owner, (_ :: _ as fields)) ->
                    match bodyState.Locals.TryGetValue owner.Text with
                    | true, local when
                        local.Available
                        && not local.Borrowed
                        && not (bodyState.ArmedUses.ContainsKey local.Id)
                        ->
                        layers local.Type fields
                        |> Option.filter (fun path ->
                            let _, moved = List.last path

                            not (isCopy moved.Type)
                            && not (isWriteToken moved.Type)
                            && not (PlaceBinding.isView (tryDefinition moved.Type))
                            && path
                               |> List.exists (fun (definition, moved) ->
                                   definition.Fields
                                   |> List.exists (fun other ->
                                       other.FieldId <> moved.FieldId && not (isCopy other.Type))))
                        |> Option.map (fun path -> owner, local, path)
                    | _ -> None
                | _ -> None

            // The hidden local name of a remaining field path of a split owner: unique per split
            // and never a source name.
            let splitCount = ref 0

            let splitHiddenName (owner: Token) path =
                $"{owner.Text}%%split{splitCount.Value}.{path}"

            // The whole-owner pattern of a split by `o.F is P`: the moved field gets `P`, every
            // other field the hidden local of its path (taken when not Copy). The type must be
            // nameable in a pattern here. Returns the pattern and the remaining paths.
            let splitPattern (owner: Token) (path: (SemanticTypeDefinition * SemanticField) list) patternSyntax =
                let remaining = ResizeArray<string * string>()

                let rec layer prefix (path: (SemanticTypeDefinition * SemanticField) list) =
                    match path with
                    | [] -> Some patternSyntax
                    | (definition, moved) :: rest ->
                        layer (prefix + moved.Name + ".") rest
                        |> Option.bind (fun inner ->
                            let child (field: SemanticField) =
                                if field.FieldId = moved.FieldId then
                                    inner
                                else
                                    let hidden = splitHiddenName owner (prefix + field.Name)
                                    remaining.Add(prefix + field.Name, hidden)

                                    PatternSyntax.BindingPattern({ owner with Text = hidden }, not (isCopy field.Type))

                            match definition.Kind with
                            | TupleType _ ->
                                Some(PatternSyntax.TuplePattern(definition.Fields |> List.map child, owner.Range))
                            | _ when bodyIsKnownType definition.Name ->
                                Some(
                                    PatternSyntax.ProductPattern(
                                        { owner with Text = definition.Name },
                                        definition.Fields
                                        |> List.map (fun field -> Some { owner with Text = field.Name }, child field),
                                        false,
                                        owner.Range
                                    )
                                )
                            | _ -> None)

                layer "" path |> Option.map (fun pattern -> pattern, Map.ofSeq remaining)

            let rec patternHasTake syntax =
                match syntax with
                | PatternSyntax.BindingPattern(_, take)
                | PatternSyntax.TypeAscribedPattern(_, take, _, _) -> take
                | PatternSyntax.AlternativePattern(left, right, _) -> patternHasTake left || patternHasTake right
                | PatternSyntax.CasePattern(_, _, children, _)
                | PatternSyntax.TuplePattern(children, _) -> children |> List.exists patternHasTake
                | PatternSyntax.ProductPattern(_, fields, _, _) -> fields |> List.exists (snd >> patternHasTake)
                | _ -> false

            let patternExtractsPayloadTake syntax =
                match syntax with
                | PatternSyntax.CasePattern _
                | PatternSyntax.TypeAscribedPattern _
                | PatternSyntax.ProductPattern _
                | PatternSyntax.TuplePattern _ -> patternHasTake syntax
                | PatternSyntax.AlternativePattern _ -> patternHasTake syntax
                | _ -> false

            let rec nonCopyPatternBinding pattern =
                match pattern with
                | BoundBinding(local, _, _) ->
                    bodyState.Locals.Values
                    |> Seq.exists (fun binding -> binding.Id = local && not (isCopy binding.Type))
                | BoundCasePattern(_, _, children) -> children |> List.exists nonCopyPatternBinding
                | BoundAlternativePattern members -> List.exists nonCopyPatternBinding members
                | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> nonCopyPatternBinding)
                | _ -> false

            // A binding that takes ownership of a non-Copy payload. A write token read out of
            // a held place is a reborrow (OD2b), never a second owner.
            let rec ownedPatternBinding pattern =
                match pattern with
                | BoundBinding(local, _, _) ->
                    bodyState.Locals.Values
                    |> Seq.exists (fun binding ->
                        binding.Id = local
                        && not (isCopy binding.Type)
                        && not (isWriteToken binding.Type))
                | BoundCasePattern(_, _, children) -> children |> List.exists ownedPatternBinding
                | BoundAlternativePattern members -> List.exists ownedPatternBinding members
                | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> ownedPatternBinding)
                | BoundWildcard
                | BoundScalarPattern _
                | BoundBooleanPattern _ -> false

            let patternExtractsNonCopyPayload pattern =
                match pattern with
                | BoundCasePattern(_, _, children) -> children |> List.exists nonCopyPatternBinding
                | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> nonCopyPatternBinding)
                | BoundAlternativePattern members -> List.exists nonCopyPatternBinding members
                | _ -> false

            // The local a field path (`holder.A.B`, at least one field) is rooted in. Such a
            // subject is a place inside its holder, never an owned local subject (BA10).
            let fieldPathRoot (syntax: ExpressionSyntax) =
                let rec root depth syntax =
                    match syntax with
                    | GroupedExpression(inner, _) -> root depth inner
                    | MemberExpression(receiver, Some _, _) -> root (depth + 1) receiver
                    | NameExpression name when depth > 0 ->
                        match bodyState.Locals.TryGetValue name.Text with
                        | true, local -> Some local
                        | _ -> None
                    | _ -> None

                root 0 syntax

            // BA10: a pattern that binds a non-Copy payload out of a field of a holder borrows
            // that field; it never moves the payload. The subject is then matched through a
            // shared View of the field, so the bindings are views whose loans the borrow
            // solver tracks for their live range. A write token bound out of a struct or
            // case field, at any depth, stays on the held-token reborrow path (OD2b), which
            // keeps its exclusive authority. A root the caller already lends (a Look
            // parameter, a borrowed local) keeps its borrowed bindings in `is`; `match`
            // has no borrowed-binding form, so it borrows that field the same way.
            let patternBorrowsField lookRoots (subjectSyntax: ExpressionSyntax) (subject: BoundExpression) patterns =
                let borrowsPayload pattern =
                    let lendsToken =
                        match pattern with
                        | PatternSyntax.CasePattern _
                        | PatternSyntax.TypeAscribedPattern _
                        | PatternSyntax.ProductPattern _ -> true
                        | _ -> false

                    let queries = discoveryQueries ()

                    PatternBinding.evidenceScope
                        queries.CheckWork
                        queries.Definition
                        queries.View
                        (queries.ResolveAnnotation queries.RuntimeNames Map.empty)
                        Map.empty
                        subject.Type
                        pattern
                    |> Map.exists (fun _ bound -> not (isCopy bound) && not (lendsToken && isWriteToken bound))

                not (isCopy subject.Type)
                && not (PlaceBinding.isView (tryDefinition subject.Type))
                && not (isViewField subject)
                && (fieldPathRoot subjectSyntax
                    |> Option.exists (fun root ->
                        let lent = root.Borrowed || bodyState.LookParameters.Contains root.Id
                        lookRoots || not lent))
                && (patterns |> List.exists borrowsPayload)

            // OD2b: a pattern over a holder's field (at any depth) that binds no non-Copy
            // payload other than write tokens and takes nothing is a held-token reborrow; its
            // write-token bindings are borrowed and the holder keeps its field. `is` and
            // `match` share this one rule.
            let heldTokenField (subjectSyntax: ExpressionSyntax) = (fieldPathRoot subjectSyntax).IsSome

            // BA10's loan kind for a borrowed field subject: exclusive under a holder that
            // may be changed (a var local, a Change parameter) with no shared View on the
            // path, shared otherwise (a let local, a Look parameter, a borrowed root).
            // `true` means the subject is matched through a MutView and its bindings are
            // exclusive aliases of the payload (BodyState.FieldAliases).
            let exclusiveFieldLoan (subjectSyntax: ExpressionSyntax) (subject: BoundExpression) =
                PlaceBinding.mutableSyntax bodyState subjectSyntax
                && not (
                    PlaceBinding.fieldReceivers subject
                    |> Seq.exists (fun receiver -> PlaceBinding.isView (tryDefinition receiver.Type))
                )
                && (fieldPathRoot subjectSyntax
                    |> Option.exists (fun root -> not root.Borrowed && not (bodyState.LookParameters.Contains root.Id)))

            let fieldLoanType exclusive (subject: BoundExpression) =
                bodyRequestBuiltinApplication (if exclusive then BuiltinMutView else BuiltinView) subject.Type

            // Registers the bindings of a pattern matched through an exclusive field loan as
            // aliases: a name use reads them as the payload place (fieldAliasUse).
            let registerFieldAliases exclusive pattern =
                if exclusive then
                    for local in BoundFlow.patternLocals pattern do
                        bodyState.FieldAliases.Add local |> ignore

            // A name use of a BA10 exclusive alias is the payload place behind its MutView:
            // it keeps the payload type, so Look and Change arguments see the payload.
            let fieldAliasUse (local: LocalBinding) (value: BoundExpression) =
                match tryDefinition local.Type |> Option.map _.Kind with
                | Some(MutViewType payload) when bodyState.FieldAliases.Contains local.Id ->
                    PlaceBinding.readView value payload
                | _ -> value

            // A non-Copy field step through a BA10 exclusive alias projects through its MutView
            // (keeping the alias's authority) and, as a value, names the field place itself, as
            // the alias's own name use does (fieldAliasUse). A step a MutView is expected of
            // (`let m: MutView[T] = t.F`) stays the view.
            let fieldAliasStep fieldType (projected: BoundExpression) =
                match PlaceBinding.fieldPlaceRoot projected, tryDefinition projected.Type |> Option.map _.Kind with
                | Some local, Some(MutViewType payload) when
                    payload = fieldType
                    && bodyState.FieldAliases.Contains local
                    && bodyState.ExpectedType <> Some projected.Type
                    ->
                    PlaceBinding.readView projected fieldType
                | _ -> projected

            // A field or index step through an alias projects through its MutView, so the
            // step keeps the alias's exclusive authority (as a MutView local's own steps do).
            let fieldAliasPlace (value: BoundExpression) =
                match PlaceBinding.viewReadOfLocal value with
                | Some(local, alias) when bodyState.FieldAliases.Contains local -> alias
                | Some _
                | None -> value

            // A pattern subject naming a non-Copy BA10 exclusive alias is matched in place
            // through the alias's MutView, as the field it borrows was: the pattern's bindings
            // are exclusive aliases of the payload's parts in turn. No payload value is read
            // out of the view.
            let aliasSubject (subject: BoundExpression) =
                if isCopy subject.Type then
                    None
                else
                    match PlaceBinding.viewReadOfLocal subject with
                    | Some(local, alias) when bodyState.FieldAliases.Contains local -> Some alias
                    | Some _
                    | None -> None

            // A member call on a local name takes the local-receiver route only when the name
            // reads the local itself. A shared view of a storage owner (viewedStorageOwner) and
            // a BA10 exclusive alias (whose name use is the payload place, fieldAliasUse) take
            // the general receiver route, which sees the payload's members.
            let localReceiverRoute (receiverName: Token) memberName arguments =
                match bodyState.Locals.TryGetValue receiverName.Text with
                | true, local ->
                    not (bodyState.FieldAliases.Contains local.Id)
                    && local.Type <> builtins.StringView
                    && (viewedStorageOwner local.Type memberName arguments).IsNone
                | false, _ -> false

            // BA10 with BF-G4A: an explicit `take` pattern over a direct field of an owned
            // local is the field transfer `take holder.Field` followed by a match of the
            // moved value. The transfer's own complete-owner proof admits it, and its
            // retirement applies: the holder is retired at the subject, whether or not the
            // pattern matches, so a later use of the holder or a second take is SEM117 and
            // a take in a loop is SEM123. Every other subject (a holder that is not a
            // complete owner, a lent root, a deeper path, an element, a view) yields None
            // and keeps the borrowing rule, which rejects the `take`. A `match` over a
            // field keeps borrowing it; its moving spelling is a field transfer, then a match.
            let takenFieldSubject (subjectSyntax: ExpressionSyntax) (subject: BoundExpression) pattern =
                let ownedRoot (root: LocalBinding) =
                    not root.Borrowed
                    && not (bodyState.LookParameters.Contains root.Id)
                    && not (
                        bodyState.BodyParameters
                        |> List.exists (fun parameter -> parameter.LocalId = root.Id && parameter.Mode <> Take)
                    )

                // The field must retire implicitly (no MustDrop part, no unproven generic
                // part): the moved value would otherwise need its disposition on the edge
                // where the pattern does not match. It must carry no borrow either (no view
                // or write token, known after substitution): a token moved out of a holder
                // would be a second live exclusive token beside the one it was stored from.
                if
                    not (isCopy subject.Type)
                    && canImplicitlyRetire subject.Type
                    && BodylessReading.borrowedPaths borrowClassifier.BorrowShape subject.Type = Some []
                    && not (isViewField subject)
                    && patternHasTake pattern
                then
                    wholeOwnerFieldRoot (BindingModel.ungroupPlace subjectSyntax)
                    |> Option.filter (snd >> ownedRoot)
                    |> Option.map (fun (token, root) ->
                        StorageBinding.transferOwner bodyTree bodyState token subject.Origin subject root)
                else
                    None

            // An alternative member that earlier coverage rows or earlier members of the
            // same alternative already cover is unreachable (SEM062): one check for match
            // arms and `is` patterns.
            let unreachableAlternativeMembers subjectType rows syntax pattern =
                let space = PatternCoverage.definitionSpace builtins tryDefinition bodyIsLocalType

                PatternBinding.alternativeCoverageChecks
                    declarationState.CheckInferenceWork
                    tryDefinition
                    syntax
                    pattern
                |> Seq.filter (fun (_, candidate, earlier) ->
                    not (
                        PatternCoverage.reachable
                            declarationState.CheckInferenceWork
                            space
                            subjectType
                            (rows @ earlier)
                            candidate
                    ))
                |> Seq.map (fun (memberRange, _, _) ->
                    diagnostic "SEM062" bodyTree memberRange "unreachable pattern alternative")
                |> List.ofSeq

            let rec irrefutablePattern pattern =
                match pattern with
                | BoundBinding _
                | BoundWildcard -> true
                | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> irrefutablePattern)
                | BoundAlternativePattern members -> List.exists irrefutablePattern members
                | BoundCasePattern _
                | BoundScalarPattern _
                | BoundBooleanPattern _ -> false

            // Where the pattern does not match, the value moved out of the field has no owner
            // left to drop it. The take is admitted only when that residue needs no drop: an
            // irrefutable pattern, or a case with irrefutable payload patterns over a union
            // whose other cases hold only Copy fields.
            let takenFieldResidueFree subjectType pattern =
                let freeCases =
                    tryDefinition subjectType
                    |> Option.map (fun definition ->
                        definition.Cases
                        |> List.filter (fun case -> case.Fields |> List.forall (fun field -> isCopy field.Type))
                        |> List.map (fun case -> CoverCase(case.CaseId, case.Fields |> List.map (fun _ -> CoverAny))))
                    |> Option.defaultValue []

                PatternCoverage.missing
                    declarationState.CheckInferenceWork
                    (PatternCoverage.definitionSpace builtins tryDefinition bodyIsLocalType)
                    subjectType
                    (PatternCoverage.ofBound pattern :: freeCases)
                |> Option.isNone

            // A pattern qualifier (`x is Kind.Case`, `x is Type { ... }`) resolves in the body's
            // module view and names the matched type by identity: the type, type template or alias
            // target its name binds there, compared with the value's type or its template.
            let patternQualifies (qualifier: Token) (typeId: TypeId) =
                ModuleScope.check declarationState.Scope qualifier.Text qualifier.Range

                let named =
                    match
                        Map.tryFind
                            qualifier.Text
                            (DeclarationIndex.knownTypesAt declarationState.Names qualifier.Range)
                    with
                    | Some named -> Some named
                    | None ->
                        match
                            Map.tryFind
                                qualifier.Text
                                (DeclarationIndex.aliasesAt declarationState.Names qualifier.Range),
                            Map.tryFind
                                qualifier.Text
                                (DeclarationIndex.importedAliasesAt declarationState.Names qualifier.Range)
                        with
                        | Some alias, _ ->
                            DeclarationCompletion.resolveLocalAlias declarationState bindInitializer alias
                            |> Result.toOption
                            |> Option.map _.TargetTypeId
                        | None, Some alias -> Some alias.TargetTypeId
                        | None, None -> None

                named
                |> Option.exists (fun named ->
                    named = typeId
                    || DeclarationCompletion.declaredOwnerId declarationState typeId = named)

            let rec bindPattern subjectType allowBindings syntax =
                let patternSubjectType, lendField =
                    match tryDefinition subjectType |> Option.map _.Kind with
                    | Some(ViewType payload) -> payload, (bodyRequestBuiltinApplication BuiltinView)
                    | Some(MutViewType payload) -> payload, (bodyRequestBuiltinApplication BuiltinMutView)
                    | _ -> subjectType, id

                let definition =
                    match syntax with
                    | TuplePattern _
                    | ProductPattern _
                    | TypeAscribedPattern _
                    | CasePattern _ -> tryDefinition patternSubjectType
                    | _ -> None

                let hiddenRepresentation =
                    match syntax with
                    | TuplePattern _ -> None
                    | ProductPattern(_, _, _, patternRange)
                    | CasePattern(_, _, _, patternRange) ->
                        definition
                        |> Option.bind (fun _ -> bodyPrivateRepresentation patternSubjectType patternRange)
                    | _ -> None

                let annotation =
                    match syntax with
                    | TypeAscribedPattern(_, _, annotation, _) ->
                        bodyResolveType (BodyState.constantScope bodyState) (Some annotation)
                        |> Result.map Some
                    | _ -> Ok None

                match
                    match hiddenRepresentation with
                    | Some problem -> Error problem
                    | None ->
                        annotation
                        |> Result.bind (fun annotatedType ->
                            PatternBinding.prepare
                                bodyTree
                                bodyState
                                builtins
                                describeType
                                subjectType
                                patternSubjectType
                                definition
                                patternQualifies
                                allowBindings
                                (bodyIsLocalType patternSubjectType)
                                annotatedType
                                syntax)
                with
                | Error problem -> Error problem
                | Ok(ReadyPattern pattern) -> Ok pattern
                | Ok(AlternativeChildren(left, right, range)) ->
                    let before = localNames ()

                    let introduced () =
                        bodyState.Locals
                        |> Seq.filter (fun pair -> not (Set.contains pair.Key before))
                        |> Seq.map (fun pair -> pair.Key, pair.Value)
                        |> Map.ofSeq

                    let rec modes pattern =
                        match pattern with
                        | BoundBinding(local, take, _) -> [ local, take ]
                        | BoundCasePattern(_, _, children) -> List.collect modes children
                        | BoundProductPattern(_, fields) -> List.collect (snd >> modes) fields
                        | BoundAlternativePattern(first :: _) -> modes first
                        | _ -> []

                    let first = bindPattern subjectType allowBindings left
                    let firstLocals = introduced ()
                    restoreLocals before
                    let second = bindPattern subjectType allowBindings right
                    let secondLocals = introduced ()
                    restoreLocals before
                    firstLocals |> Map.iter (BodyState.insertLocal bodyState)

                    match first, second with
                    | Error problem, _
                    | _, Error problem -> Error problem
                    | Ok first, Ok second ->
                        let firstModes = modes first |> Map.ofList
                        let secondModes = modes second |> Map.ofList

                        let names =
                            Set.union (firstLocals |> Map.keys |> Set.ofSeq) (secondLocals |> Map.keys |> Set.ofSeq)

                        let mismatch =
                            names
                            |> Seq.tryPick (fun name ->
                                match Map.tryFind name firstLocals, Map.tryFind name secondLocals with
                                | Some a, Some b when a.Type = b.Type && firstModes[a.Id] = secondModes[b.Id] -> None
                                | Some _, Some _ ->
                                    Some $"pattern alternatives differ in type or take mode for binding '{name}'"
                                | _ -> Some $"pattern alternatives must both bind '{name}'")

                        match mismatch with
                        | Some message -> Error(diagnostic "SEM047" bodyTree range message)
                        | None ->
                            let identities =
                                secondLocals
                                |> Map.toList
                                |> List.map (fun (name, local) -> local.Id, firstLocals[name].Id)
                                |> Map.ofList

                            let rec rename pattern =
                                match pattern with
                                | BoundBinding(local, take, origin) ->
                                    BoundBinding(Map.find local identities, take, origin)
                                | BoundCasePattern(owner, caseId, children) ->
                                    BoundCasePattern(owner, caseId, List.map rename children)
                                | BoundProductPattern(owner, fields) ->
                                    BoundProductPattern(
                                        owner,
                                        fields |> List.map (fun (field, child) -> field, rename child)
                                    )
                                | BoundAlternativePattern members -> BoundAlternativePattern(List.map rename members)
                                | _ -> pattern

                            let members =
                                match first with
                                | BoundAlternativePattern members -> members
                                | _ -> [ first ]

                            Ok(BoundAlternativePattern(members @ [ rename second ]))
                | Ok(ProductChildren(typeId, children)) ->
                    let values =
                        children
                        |> List.map (fun (fieldId, childType, syntax) ->
                            fieldId,
                            match syntax with
                            | Some syntax -> bindPattern (lendField childType) allowBindings syntax
                            | None -> Ok BoundWildcard)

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
                                typeId,
                                values
                                |> List.choose (fun (fieldId, value) ->
                                    match value with
                                    | Ok pattern -> Some(fieldId, pattern)
                                    | Error _ -> None)
                            )
                        )
                | Ok(CaseChildren(typeId, caseId, children)) ->
                    let values =
                        children
                        |> List.map (fun (childType, syntax) -> bindPattern (lendField childType) allowBindings syntax)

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
                                typeId,
                                caseId,
                                values
                                |> List.choose (function
                                    | Ok value -> Some value
                                    | Error _ -> None)
                            )
                        )

            let rec completeOwnerPattern checkCleanup allowRootCleanup subjectType pattern =
                let hasCleanup =
                    match bodyResolveCleanup subjectType with
                    | Ok None -> false
                    | Ok(Some _)
                    | Error _ -> true

                let cleanupSafe =
                    PatternBinding.ownerCleanupSafe
                        checkCleanup
                        allowRootCleanup
                        bodyState.BodyIsCleanup
                        header.OwnerTypeId
                        subjectType
                        hasCleanup

                match pattern with
                | BoundBinding _ -> true
                | BoundAlternativePattern members ->
                    List.forall (completeOwnerPattern checkCleanup allowRootCleanup subjectType) members
                | BoundWildcard
                | BoundScalarPattern _
                | BoundBooleanPattern _ -> isCopy subjectType
                | BoundProductPattern(_, fields) ->
                    PatternBinding.ownerProduct cleanupSafe (tryDefinition subjectType) fields
                    |> Option.exists (
                        List.forall (fun (fieldType, nested) ->
                            match nested with
                            | Some nested -> completeOwnerPattern checkCleanup false fieldType nested
                            | None -> isCopy fieldType)
                    )
                | BoundCasePattern(_, caseId, payload) ->
                    PatternBinding.ownerCase cleanupSafe (tryDefinition subjectType) caseId
                    |> Option.exists (fun case ->
                        (case.Fields |> List.forall (fun field -> isCopy field.Type))
                        || (PatternBinding.ownerCaseChildren case payload
                            |> Option.exists (
                                List.forall (fun (fieldType, nested) ->
                                    completeOwnerPattern checkCleanup false fieldType nested)
                            )))

            let consumesCompleteOwner checkCleanup subjectType pattern =
                match pattern with
                | BoundBinding _ when not (isCopy subjectType) -> true
                | BoundProductPattern _
                | BoundCasePattern _
                | BoundAlternativePattern _ when not (isCopy subjectType) ->
                    completeOwnerPattern checkCleanup true subjectType pattern
                | _ -> false

            // A MustDrop temporary as an `is` or `match` subject has no place a later Close
            // could reach, so its patterns must discharge it on every path. An `is` on a sum
            // with no exact cleanup gets MIR's residual-pattern cleanup (the for-loop desugaring,
            // `Make(v) is not .Have(r)`): every MustDrop payload of a case the pattern does not
            // take is an exact cleanup owner (a payload that is not MustDrop keeps its ordinary
            // disposal there); with irrefutable payload patterns the selected case's payloads are
            // instead taken by the pattern or exact cleanup owners (for a @must_drop sum only on
            // a negated test, as MIR's `remaining` admits it). Otherwise every pattern takes
            // the complete owner cleanup-safely, and irrefutably for an `is`, whose mismatch edge
            // binds nothing. SEM166 at the subject otherwise.
            let patternTemporaryProblem isTest negated (subject: BoundExpression) (patterns: BoundPattern list) =
                let exactCleanup typeId =
                    match bodyResolveCleanup typeId with
                    | Ok(Some _) -> true
                    | Ok None
                    | Error _ -> false

                let residualField fieldType =
                    not (isMustDrop fieldType) || exactCleanup fieldType

                let residualCase (case: SemanticCase) =
                    case.Fields |> List.forall (fun field -> residualField field.Type)

                // The selected case's payloads leave through the pattern on the matched edge
                // only when every payload pattern is irrefutable (MIR's `remaining`).
                let selectedCaseTaken (case: SemanticCase) payload =
                    List.forall irrefutablePattern payload
                    && (PatternBinding.ownerCaseChildren case payload
                        |> Option.exists (
                            List.forall (fun (fieldType, nested) ->
                                residualField fieldType || completeOwnerPattern true false fieldType nested)
                        ))

                let residualCleanup () =
                    match isTest, patterns, tryDefinition subject.Type with
                    | true, [ BoundCasePattern(_, selected, payload) ], Some definition when
                        not (exactCleanup subject.Type)
                        ->
                        let selectedExempt = negated || not definition.MustDropRoot

                        definition.Cases
                        |> List.forall (fun case ->
                            residualCase case
                            || (selectedExempt && case.CaseId = selected && selectedCaseTaken case payload))
                    | true, _, _
                    | false, _, _ -> false

                let discharges pattern =
                    consumesCompleteOwner true subject.Type pattern
                    && (not isTest || irrefutablePattern pattern)

                if residualCleanup () || List.forall discharges patterns then
                    None
                else
                    mustDropTemporaryProblem subject

            // An `is` pattern that decomposes an owned local subject completely moves its
            // payloads into the bindings where the pattern matches: the subject is retired
            // there (MIR retires it on the matched edge), so a later use is SEM117 and a
            // second decomposition in a loop is SEM123. A borrowed subject lends its
            // payloads and keeps its owner. The subject is a local, never a held place, so a
            // write-token payload moves out of it too: the reborrow of a held token (OD2b)
            // does not apply, and HIR and MIR retire the local on that edge (h27, TV-17).
            let rec matchedOwners (condition: BoundExpression) =
                match PlaceBinding.conditionPattern condition with
                | Choice1Of2(subject, pattern, _) ->
                    if
                        PatternBinding.decomposes pattern
                        && nonCopyPatternBinding pattern
                        && not (borrowedBound subject)
                        && not (isCopy subject.Type)
                        && completeOwnerPattern false true subject.Type pattern
                    then
                        bodyState.Locals.Values
                        |> Seq.filter (fun local -> subject.Kind = BoundLocal local.Id)
                        |> Seq.toList
                    else
                        []
                | Choice2Of2 operands -> operands |> List.collect matchedOwners

            // `matchedEdge` says the caller scopes the retirement to the edge where the
            // pattern matched (the branch a sole positive `is` guards). Every other
            // condition shape retires the owner on both edges, which would hide a MustDrop
            // owner that is still live where the pattern did not match.
            let retireMatchedOwners matchedEdge range condition (owners: LocalBinding list) =
                let residueFree (owner: LocalBinding) =
                    match PlaceBinding.conditionPattern condition with
                    | Choice1Of2(subject, pattern, negated) ->
                        negated
                        && subject.Kind = BoundLocal owner.Id
                        && (tryDefinition subject.Type
                            |> Option.exists (fun definition -> not definition.MustDropRoot))
                        && takenFieldResidueFree subject.Type pattern
                    | Choice2Of2 _ -> false

                for owner in owners do
                    if not matchedEdge && isMustDrop owner.Type && not (residueFree owner) then
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM207"
                                bodyTree
                                range
                                "an is pattern decomposes a MustDrop owner only as the sole positive condition of an if; use match"
                        )
                    elif bodyState.ArmedUses.ContainsKey owner.Id then
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM207"
                                bodyTree
                                range
                                "an is pattern cannot decompose a use-bound owner; its cleanup stays registered"
                        )
                    elif owner.Available then
                        owner.Available <- false
                        owner.Retirements <- owner.Retirements + 1

            let resultShape typeId =
                tryDefinition typeId
                |> Option.bind (fun (definition: SemanticTypeDefinition) ->
                    FailureBinding.resultShape (bodyIsResultApplication typeId) definition)

            let containsTransfer expression =
                BoundFlow.transferRequirements expression
                |> Seq.exists (function
                    | BoundFlow.AlwaysTransfers -> true
                    | BoundFlow.RequiresMustDrop typeId -> isMustDrop typeId
                    | BoundFlow.RequiresOwnedStorage typeId -> requiresOwnedDisposition true typeId)

            let transferPrecedesExit values =
                OwnershipObligations.transferPrecedesExit
                    containsTransfer
                    (BoundFlow.mayExitBeforeStorage (fun typeId ->
                        bodyTryFixedArray typeId
                        |> Option.bind (fun array -> ConstantExtent.tryValue array.Length)))
                    values

            let readCopyView (value: BoundExpression) =
                match PlaceBinding.copyViewPayload (tryDefinition value.Type) with
                | Some payload when isCopy payload -> PlaceBinding.readView value payload
                | _ -> value

            let integerValueType typeId =
                if NumericBinding.isInteger builtins typeId then
                    Some typeId
                else
                    match tryDefinition typeId with
                    | Some { Kind = ViewType payload } when isCopy payload && NumericBinding.isInteger builtins payload ->
                        Some payload
                    | _ -> None

            let completeRangeValue inclusive (range: TextRange) (start: BoundExpression) (finish: BoundExpression) =
                let payload =
                    if start.Type = finish.Type && NumericBinding.isInteger builtins start.Type then
                        Some start.Type
                    else
                        None

                match payload with
                | None ->
                    if start.Type <> finish.Type then
                        Error(
                            diagnostic "SEM345" bodyTree range "range endpoints must use the same admitted integer type"
                        )
                    else
                        Error(diagnostic "SEM345" bodyTree range "range endpoints must use an admitted integer type")
                | Some payload ->
                    let identity = if inclusive then RangeInclusiveType else RangeType

                    match bodyRequestAuthenticatedApplication identity payload with
                    | None ->
                        Error(
                            diagnostic
                                "SEM206"
                                bodyTree
                                range
                                (if inclusive then
                                     "inclusive ranges require authenticated RangeInclusive[T]"
                                 else
                                     "ranges require authenticated Range[T]")
                        )
                    | Some typeId ->
                        match bodyRangeShape typeId with
                        | None ->
                            Error(
                                diagnostic "SEM206" bodyTree range "range value is not the authenticated interval type"
                            )
                        | Some shape -> RangeBinding.complete builtins describeType bodyTree range shape start finish

            // Each diagnostic pass repeats these demands in capture order. Do not
            // cache the first pass: failure precedence retains the second traversal.
            let retainedCaptureSend capture =
                match ConcurrencyBinding.retainedCapture capture with
                | ConcurrencyBinding.NotOwnedCapture -> None
                | ConcurrencyBinding.CaptureNeedsCopy typeId when not (isCopy typeId) -> None
                | ConcurrencyBinding.CaptureNeedsCopy typeId
                | ConcurrencyBinding.OwnedCapture typeId -> Some(bodyCrossingFacts typeId |> Set.contains SendRequired)

            // A field update that replaces an empty-case union on its type alone (the
            // assignment site's exception) needs current empty-case evidence: an update the
            // body's flow facts do not prove would discard an old value with an obligation
            // (SEM203), where the HIR verifier fails closed (HIR044, FR1 C10).
            let reportUnprovenEmptyCaseUpdates statements =
                let caseShapes typeId =
                    tryDefinition typeId
                    |> Option.map (fun definition ->
                        definition.Cases |> List.map (fun case -> case.CaseId, case.Fields.IsEmpty))
                    |> Option.defaultValue []

                let changesEnvironment typeId =
                    match tryDefinition typeId with
                    | Some { Kind = CallableType contract } -> contract.Invocation <> Look
                    | _ -> false

                for range, typeId in
                    BoundFlow.unprovenEmptyCaseUpdates
                        (canImplicitlyRetire >> not)
                        caseShapes
                        changesEnvironment
                        statements do
                    bodyState.Errors.Add(
                        diagnostic
                            "SEM203"
                            bodyTree
                            range
                            $"assignment would discard the old {describeType typeId} value, whose cleanup is a semantic or unproven obligation; prove the field holds an empty case here (an `is` test of it in an enclosing `if` or match guard, or the false edge of a test that excludes every case with fields, with no store, move or call that can change the field between the test and the update), move the old value out first, or use a replacement method that returns it"
                    )

            let completeBodyStatements name resultType range statements =
                reportUnprovenEmptyCaseUpdates statements

                BodyState.completeStatements
                    bodyTree
                    bodyState
                    builtins.Unit
                    name
                    resultType
                    range
                    (BoundFlow.sequenceDivergesWithFacts isNeverType statements)
                    statements

            let tryObligationDefinition typeId =
                tryDefinition typeId
                |> Option.orElseWith (fun () -> TypeDefinitions.bodyBuiltinObligation builtins typeId)

            // A type parameter of this body, or an associated type projected from one.
            let isTemplateParameter =
                let parameters = header.GenericParameters |> List.map _.TypeId |> Set.ofList

                DeclarationCompletion.projectedFrom declarationState parameters.Contains

            // CE4: the one environment classifier over the binder catalog. A Take capture is
            // obligation-class by its captured type (OwnershipObligations), with BF-G3's
            // bounds: a MustDrop-scope parameter is an obligation root, any other carries
            // none. Builtins without a definition take their obligation-free shape.
            let captureObligation typeId =
                OwnershipObligations.environmentCaptureObligation
                    (OwnershipObligations.isCopyScalar builtins)
                    (fun typeId ->
                        match bodyTryFixedArray typeId with
                        | _ when inMustDropScope typeId -> Some OwnershipObligations.mustDropParameterShape
                        | _ when isTemplateParameter typeId -> Some OwnershipObligations.unboundedParameterShape
                        | Some array ->
                            Some(OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
                        | None ->
                            tryObligationDefinition typeId
                            |> Option.map OwnershipObligations.semanticCleanupShape)
                    typeId

            // An obligation-class capture's one canonical cleanup (CE4, callables' erasure
            // rule): an exact `@cleanup` (a carrier's captured Discharge policy included) or a
            // Take callable's own environment cleanup. Without one, no callable type can
            // hold the capture.
            let captureHasCanonicalCleanup typeId =
                match tryDefinition typeId with
                | Some { Kind = CallableType contract } when contract.Invocation = Take -> true
                | _ ->
                    match bodyResolveCleanup typeId with
                    | Ok(Some _) -> true
                    | Ok None
                    | Error _ -> false

            // Where the obligation of an obligation-class capture comes from, for SEM418: a
            // `must_drop` callable names itself, a member names its field.
            let captureObligationPath (capture: ClosureTakeCapture) =
                match tryDefinition capture.Type with
                | Some { Kind = CallableType _ } -> $" through callable '{capture.Name}' ({describeType capture.Type})"
                | Some definition when not definition.MustDropRoot ->
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                    |> List.tryFind (fun field -> captureObligation field.Type)
                    |> Option.map (fun field -> $" through field '{field.Name}' ({describeType field.Type})")
                    |> Option.defaultValue ""
                | _ -> ""

            // SEM418's example declaration: the displayed callable type with `must_drop` after
            // the unsafe and scope prefixes (callable_signature). The display prints
            // restrictions and relations as a bracketed suffix that is not source, so a type
            // whose display has one gets the plain example instead.
            let mustDropExample (text: string) =
                let rec split (prefix: string) (rest: string) =
                    match
                        [ "unsafe "; "scoped "; "escaping " ]
                        |> List.tryFind (fun word -> rest.StartsWith(word, StringComparison.Ordinal))
                    with
                    | Some word -> split (prefix + word) (rest.Substring word.Length)
                    | None -> prefix + "must_drop " + rest

                if text.Contains(" [", StringComparison.Ordinal) then
                    "type Work = must_drop func take(): i32;"
                else
                    $"type Work = {split String.Empty text};"

            // SEM418, the one conversion owner (CE2, CE8): the closed thunk of closure function
            // `functionId` receiving the callable type `expected`. `permitted` says whether the
            // target admits obligations (a `must_drop` type). Every obligation-class capture needs
            // a canonical cleanup, whatever the target, so all of them are checked for one before
            // the permission is: the first capture without one is the "no canonical cleanup"
            // variant; otherwise an unmarked target reports the first obligation-class capture.
            // Every closure this body binds records its Take captures (possibly none), so a
            // missing entry is an invariant failure, never an obligation-free environment.
            let closureEnvironmentProblem (expectedText: string) permitted functionId =
                let obligations =
                    match bodyState.ClosureTakeCaptures.TryGetValue functionId with
                    | true, captures -> captures |> List.filter (_.Type >> captureObligation)
                    | _ -> invalidOp "SEM418 closure environment has no recorded Take captures"

                match obligations |> List.tryFind (_.Type >> captureHasCanonicalCleanup >> not) with
                | Some capture ->
                    Some
                        { diagnostic
                              "SEM418"
                              bodyTree
                              capture.Witness
                              $"closure environment takes '{capture.Name}' ({describeType capture.Type}), which has no canonical cleanup, so no callable type can hold it" with
                            Notes =
                                [ $"help: consume '{capture.Name}' before creating the closure, or pass it to the closure as an argument" ] }
                | None when permitted -> None
                | None ->
                    obligations
                    |> List.tryHead
                    |> Option.map (fun capture ->
                        let help =
                            $"help: declare it `must_drop` (for example `{mustDropExample expectedText}`) so every holder disposes of the callable explicitly; or invoke the closure here; or keep '{capture.Name}' outside the closure"

                        { diagnostic
                              "SEM418"
                              bodyTree
                              capture.Witness
                              $"closure environment takes '{capture.Name}' ({describeType capture.Type}), which carries a cleanup obligation{captureObligationPath capture}; the expected callable type '{expectedText}' admits only obligation-free environments" with
                            Related =
                                bodyState.ExpectedOrigin
                                |> Option.map (fun origin ->
                                    { Span = origin
                                      Label = "the expected type is declared here" })
                                |> Option.toList
                            Fixes = []
                            Notes = [ help ] })

            // The environment check where a trusted concurrency surface retypes the closed work of
            // closure function `functionId` to its declared callable parameter type
            // (ConcurrencyBinding's entry points).
            let admitClosedWork expected functionId =
                match tryDefinition expected with
                | Some { Kind = CallableType contract } ->
                    match closureEnvironmentProblem (describeType expected) contract.MustDrop functionId with
                    | Some problem -> Error problem
                    | None -> Ok()
                | _ -> Ok()

            let rec bindRepeatedCallback
                (range: TextRange)
                (requirements: CallbackRequirements)
                (arguments: ExpressionSyntax list)
                =
                let owner = requirements.Owner
                let expectedParameters = requirements.Parameters
                let expectedResultType = requirements.ResultType
                let expectedFailureType = requirements.FailureType
                let closeEnvironment = requirements.CloseEnvironment
                let repeatable = requirements.Repeatable
                let allowedChangeCapture = requirements.AllowChangeCapture
                let requireNonBlocking = requirements.RequireNonBlocking
                let requiredEffects = requirements.RequiredEffects
                let requireSafe = requirements.RequireSafe

                let inferFailureType =
                    requirements.InferFailureType
                    || (expectedFailureType
                        |> Option.exists (bodyContainsInferenceType bodyState.InferenceTypes))

                match arguments with
                | [ ClosureExpression(captures, closureParameters, bodySyntax, closureRange) ] ->
                    let closureParameterBindings, validArity =
                        ClosureBinding.parameters closureParameters expectedParameters

                    let annotationConflict =
                        validArity
                        && (closureParameterBindings
                            |> List.choose id
                            |> List.exists (fun (parameter, _, expectedType) ->
                                match parameter.Type with
                                | None -> false
                                | Some annotation ->
                                    match bodyResolveType (BodyState.constantScope bodyState) (Some annotation) with
                                    | Error problem ->
                                        bodyState.Errors.Add problem
                                        true
                                    | Ok actual when actual = expectedType -> false
                                    | Ok _ ->
                                        bodyState.Errors.Add(
                                            diagnostic
                                                "SEM331"
                                                bodyTree
                                                parameter.Range
                                                "closure parameter type does not match the expected callable contract"
                                        )

                                        true))

                    let validParameters = validArity && not annotationConflict

                    if not validArity then
                        bodyState.Errors.Add(
                            diagnostic "SEM227" bodyTree closureRange $"{owner} callback has an invalid parameter"
                        )

                    if validParameters then
                        let outer, outerState = BodyState.closureLocals bodyState

                        let seen = HashSet<string>(StringComparer.Ordinal)

                        let captureBindings =
                            captures
                            |> Option.defaultValue []
                            |> List.map (fun capture ->
                                (if BodyState.isPoisoned bodyState capture.Name.Text then
                                     Error(BodyState.poisonedUse bodyState bodyTree capture.Range capture.Name.Text)
                                 else
                                     ClosureBinding.capture
                                         bodyTree
                                         owner
                                         repeatable
                                         allowedChangeCapture
                                         bodyState.Locals
                                         seen
                                         capture)
                                |> Result.bind (ClosureBinding.admitExplicitCapture bodyTree bodyState isCopy capture))

                        match
                            ClosureBinding.finishCaptureAdmission bodyTree seen closureParameterBindings captureBindings
                        with
                        | Error problem -> Error problem
                        | Ok captureBindings ->
                            let parameters = ResizeArray<BoundParameter>()
                            let arguments = ResizeArray<BoundExpression>()
                            let authorityFacts = ResizeArray<ClosureAuthorityFact>()

                            let takenCaptures =
                                captureBindings
                                |> List.choose (fun (capture, binding) ->
                                    if capture.Mode = CaptureTake then Some binding else None)
                                |> ResizeArray

                            // Take captures with their witnesses, in capture order (SEM418).
                            let takeWitnesses =
                                captureBindings
                                |> List.choose (fun (capture, binding) ->
                                    if capture.Mode = CaptureTake then
                                        Some
                                            { Name = capture.Name.Text
                                              Type = binding.Type
                                              Witness = capture.Range }
                                    else
                                        None)
                                |> ResizeArray

                            captureBindings
                            |> List.iteri (fun index (capture, outerBinding) ->
                                let mode = ClosureBinding.captureMode capture.Mode

                                let localId, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next

                                BodyState.shadowClosureLocal
                                    bodyState
                                    capture.Name.Text
                                    localId
                                    outerBinding.Type
                                    (capture.Mode = CaptureChange)

                                ClosureBinding.appendExplicitCapture
                                    parameters
                                    authorityFacts
                                    arguments
                                    bodyState.ArmedUses
                                    closureRange
                                    index
                                    capture
                                    outerBinding
                                    localId
                                    mode)

                            let payloads = BodyState.bindClosureParameters bodyState closureParameterBindings

                            let closureContext = BodyState.closureContext bodyState
                            let outerUses = closureContext.ArmedUses

                            let resultType =
                                expectedResultType
                                |> Option.defaultValue (
                                    match bodySyntax with
                                    | ClosureBlockBody _ -> builtins.Unit
                                    | ClosureExpressionBody _ -> closureContext.BodyResultType
                                )

                            let bodyParameters = List.ofSeq parameters @ payloads

                            // The thunk's steps name the body before it binds: its unsafe
                            // evidence names the thunk (CLOSURE-RAW-VIEW-EVIDENCE-001).
                            let closureSteps =
                                GeneratedNames.closure bodyState.GeneratedOrigins closureRange
                                |> generatedSteps bodyState bodyTree closureRange (ClosureStep 0)

                            BodyState.enterClosureBody
                                bodyState
                                closureSteps
                                expectedFailureType
                                inferFailureType
                                resultType
                                bodyParameters

                            let borrowed = borrowedLookParameters bodyState.BodyParameters

                            BodyState.enterClosureOwnership
                                bodyState
                                borrowed
                                (outer |> List.map (fun (_, binding) -> binding.Id) |> Set.ofList)

                            let takeCandidates = ResizeArray<LocalId * EdgeReport * Diagnostic>()

                            closureTakeCandidates.Push(
                                outer
                                |> List.choose (fun (_, binding) ->
                                    if binding.Available && isMustDrop binding.Type then
                                        Some binding.Id
                                    else
                                        None)
                                |> Set.ofList,
                                takeCandidates
                            )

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
                                    // An expression body returns its value: the exit checks of a
                                    // `return` apply, so a MustDrop Take capture it still holds is
                                    // SEM170 at the expression (A34).
                                    bindExpressionBody expression
                                    |> Result.bind (
                                        ClosureBinding.expressionBody
                                            isNeverType
                                            bodyState
                                            (validateMustDropExit false)
                                            closureRange
                                    )
                                | ClosureBlockBody statements ->
                                    let beforeErrors = bodyState.Errors.Count
                                    let outerFlow = BodyState.enterFlowBody bodyState
                                    bodyState.ExpectedType <- None
                                    // Declared bodies also check every syntactic return, including dead suffixes.
                                    let witnesses = ResizeArray<TypeId>()

                                    if expectedResultType.IsNone then
                                        bodyState.InferredReturnTypes <- Some witnesses

                                    let statements = withWhileConditionDepth -1 (fun () -> bindStatements 0 statements)

                                    let resultType =
                                        ClosureBinding.blockResult
                                            bodyTree
                                            closureRange
                                            builtins.Unit
                                            expectedResultType
                                            witnesses
                                            bodyState.Errors
                                            statements

                                    if not (BoundFlow.sequenceDivergesWithFacts isNeverType statements) then
                                        validateChangeRestoredAtEnd closureRange

                                        BodyState.validateFallthroughTakeParameters
                                            bodyTree
                                            bodyState
                                            incomingRequiresDisposition
                                            false
                                            payloads

                                    let body =
                                        match resultType with
                                        | Some resultType ->
                                            let statements =
                                                completeBodyStatements owner resultType closureRange statements

                                            if bodyState.Errors.Count > beforeErrors then
                                                Error bodyState.Errors[beforeErrors]
                                            else
                                                Ok(resultType, statements)
                                        | None -> Error bodyState.Errors[beforeErrors]

                                    BodyState.leaveFlowBody bodyState outerFlow
                                    body

                            closureTakeCandidates.Pop() |> ignore
                            BodyState.restoreClosureContext bodyState closureContext
                            BodyState.restoreClosureLocals bodyState outer outerState

                            let inferCaptures (resultType, statements) =
                                let outerById =
                                    outer
                                    |> List.map (fun (name, binding) -> binding.Id, (name, binding))
                                    |> Map.ofList

                                let demands =
                                    ClosureBinding.captureDemands
                                        isWriteToken
                                        tokenRootedWrite
                                        outerById.ContainsKey
                                        bodyState.NestedTargets
                                        statements

                                match
                                    ClosureBinding.validateCaptureDemands
                                        bodyTree
                                        closureRange
                                        owner
                                        captures.IsSome
                                        repeatable
                                        allowedChangeCapture
                                        outerById
                                        demands
                                with
                                | Error error -> Error error
                                | Ok() ->
                                    let replacements = ResizeArray<LocalId * LocalId>()

                                    demands
                                    |> Seq.sortBy (fun pair -> LocalId.value pair.Key)
                                    |> Seq.iter (fun pair ->
                                        let demand = pair.Value
                                        let name, binding = outerById[pair.Key]
                                        let localId, next = SemanticContext.addLocal bodyState.Context
                                        bodyState.Context <- next
                                        replacements.Add(pair.Key, localId)

                                        if demand.Mode = Take then
                                            takenCaptures.Add binding

                                            takeWitnesses.Add
                                                { Name = name
                                                  Type = binding.Type
                                                  Witness = demand.Witness }

                                            for owner, report, problem in takeCandidates do
                                                if owner = pair.Key then
                                                    match report with
                                                    | AtCall target -> bodyRecordPatternCall (target, problem)
                                                    | AtOperation -> bodyState.Errors.Add problem
                                                    | AtSuspension -> cancellationEdges.Add problem

                                        ClosureBinding.appendInferredCapture
                                            parameters
                                            authorityFacts
                                            arguments
                                            outerUses
                                            closureRange
                                            name
                                            binding
                                            localId
                                            demand.Mode
                                            demand.Witness
                                            demand.NameOrigin
                                            demand.Nested)

                                    payloads |> List.iter parameters.Add

                                    let replacements = replacements |> Seq.toList |> Map.ofList

                                    Ok(resultType, ClosureBinding.rewriteCapturedLocals id replacements statements)

                            body
                            |> Result.bind inferCaptures
                            |> Result.bind (fun body ->
                                BodyState.retireClosureCaptures bodyTree closureRange bodyState takenCaptures
                                |> Result.map (fun () -> body))
                            |> Result.bind (fun (resultType, statements) ->
                                ClosureBinding.appendParameterAuthority
                                    authorityFacts
                                    closureRange
                                    expectedParameters
                                    closureParameterBindings

                                authorityFacts |> Seq.iter bodyRecordClosureAuthority

                                let functionId, bodyId = bodyAllocateFunctionBody ()
                                let parameters = parameters |> Seq.toList
                                let failures = ClosureBinding.capturedFailureTypes builtins.AllocError statements

                                let closureFailureType =
                                    ClosureBinding.failureType
                                        inferFailureType
                                        expectedFailureType
                                        (match failures with
                                         | [] -> None
                                         | members ->
                                             Some(
                                                 synchronize (fun () ->
                                                     DeclarationCompletion.requestFailureSet declarationState members)
                                             ))

                                // A closure's failure type obeys the header rule (A42): a bare
                                // Box or List failure has no owner provenance (SEM153).
                                closureFailureType
                                |> Option.bind tryDefinition
                                |> Option.bind (fun definition -> TypeDefinitions.storageFailureName definition.Kind)
                                |> Option.iter (
                                    TypeDefinitions.storageFailureDiagnostic bodyTree closureRange
                                    >> bodyState.Errors.Add
                                )

                                let failureConversions =
                                    failures
                                    |> List.choose (fun source ->
                                        closureFailureType
                                        |> Option.bind (fun target ->
                                            match bodyResolveFailureConversion source target closureRange with
                                            | Ok conversion -> Some(source, conversion)
                                            | Error problem ->
                                                bodyState.Errors.Add problem
                                                None))
                                    |> Map.ofList

                                let statements =
                                    ClosureBinding.propagateFailure
                                        builtins.AllocError
                                        closureFailureType
                                        failureConversions
                                        statements

                                let statements =
                                    match bodySyntax, statements with
                                    | ClosureExpressionBody _, [ BoundExpressionStatement(value, origin) ] ->
                                        let returnLocal, next = SemanticContext.addLocal bodyState.Context
                                        bodyState.Context <- next
                                        [ BoundReturn(returnLocal, value, origin) ]
                                    | ClosureBlockBody _, _ -> statements
                                    | _ -> invalidOp "expression callback lost its single bound value"

                                let generated =
                                    { Declaration = header.FunctionId
                                      Steps = closureSteps }

                                generatedFunctions.Add(functionId, generated)

                                let thunk, thunkHeader =
                                    ClosureBinding.thunk
                                        header
                                        closureRange
                                        generated.Steps
                                        functionId
                                        bodyId
                                        parameters
                                        resultType
                                        closureFailureType
                                        statements
                                        requiredEffects
                                        requireNonBlocking
                                        requirements.CallableContract

                                BodyState.publishThunk bodyState header.GenericParameters thunk thunkHeader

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
                                                bodyContainsTypeIdentity domain captureType))
                                    then
                                        bodyState.Errors.Add(
                                            diagnostic
                                                "SEM309"
                                                bodyTree
                                                closureRange
                                                "generative domain cannot escape in a captured callable environment"
                                        )

                                    let environmentType, fields, environmentDefinition =
                                        bodyAllocateClosureEnvironment
                                            closureRange
                                            generated.Steps
                                            header.GenericParameters
                                            header.Constraints
                                            captures

                                    generatedEnvironments.Add(environmentDefinition, generated)

                                    bodyState.ClosureTakeCaptures[functionId] <- takeWitnesses |> Seq.toList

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
                                        { Kind =
                                            BoundCall(functionId, closureFailureType, None, arguments |> Seq.toList)
                                          Type = resultType
                                          Origin = closureRange })
                    else
                        Error(diagnostic "SEM227" bodyTree closureRange $"{owner} callback has an invalid parameter")
                | [ consumer ] ->
                    bodyResolveFunctionExpression (BodyState.constantScope bodyState) consumer
                    |> Result.bind (fun target ->
                        ClosureBinding.namedCallback
                            bodyTree
                            range
                            owner
                            expectedParameters
                            expectedResultType
                            expectedFailureType
                            requireNonBlocking
                            requiredEffects
                            requireSafe
                            target)
                | _ -> Error(diagnostic "SEM018" bodyTree range $"{owner} expects one callback")

            and bindSmallListDrain range payloadType receiver arguments =
                bindRepeatedCallback range (StorageBinding.drainCallback builtins.Unit payloadType) arguments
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
                            validatePatternExit leftOwners None range
                            restoreLocals outer

                        let right = bindCondition rightSyntax

                        if operation = Or || Result.isError right then
                            validatePatternExit (introduced ()) None range
                            restoreLocals outer

                        if operation = And then
                            match right with
                            | Ok value when not (BoundFlow.conditionCanReturn false value) -> ()
                            | _ -> validatePatternExit leftOwners None range

                        bodyState.PatternOwners <- previousOwners

                        right
                        |> Result.bind (fun right ->
                            if BoundFlow.expressionDivergesWithFacts isNeverType right then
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
                                            bodyTree
                                            range
                                            "resource ownership differs across short-circuit join"
                                    )

                                initial
                                |> Map.iter (fun name available ->
                                    bodyState.Locals[name].Available <- available && bodyState.Locals[name].Available)

                            if left.Type <> builtins.Bool || right.Type <> builtins.Bool then
                                Error(diagnostic "SEM021" bodyTree range "condition must be bool")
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
                        |> Seq.choose (fun (KeyValue(name, local)) ->
                            if before.Contains name then None else Some local.Id)
                        |> Set.ofSeq

                    validatePatternExit introduced None range
                    restoreLocals before

                    bound
                    |> Result.bind (fun operand ->
                        if operand.Type <> builtins.Bool then
                            Error(diagnostic "SEM016" bodyTree range "logical negation requires bool")
                        else
                            Ok
                                { Kind = BoundUnary(BoundNot, operand)
                                  Type = builtins.Bool
                                  Origin = range })
                | IsExpression(subjectSyntax, false, patternSyntax, isRange) when
                    patternHasTake patternSyntax
                    && (splitPlan subjectSyntax
                        |> Option.exists (fun (owner, _, path) -> (splitPattern owner path patternSyntax).IsSome))
                    ->
                    // PARTIAL-MOVE-RECLAIM-001 (BB2): `o.F is P` that takes out of `F` while another
                    // field of `o` owns something is the whole-owner pattern
                    // `o is S { F: P, G: take <hidden>, ... }`. Where it matches, `o` is consumed and
                    // its other fields live on as hidden owned locals with ordinary cleanup on every
                    // exit (`o.G` reads them); where it does not, `o` stays whole.
                    let owner, local, path = (splitPlan subjectSyntax).Value
                    let product, remaining = (splitPattern owner path patternSyntax).Value

                    bindCondition (IsExpression(NameExpression owner, false, product, isRange))
                    |> Result.map (fun bound ->
                        splitCount.Value <- splitCount.Value + 1

                        bodyState.Splits[local.Id] <-
                            { Moved = path |> List.map (snd >> _.Name) |> String.concat "."
                              Remaining = remaining }

                        bound)
                | IsExpression(subjectSyntax, negated, patternSyntax, _) ->
                    bindWithoutExpected bindExpression subjectSyntax
                    |> Result.bind (fun subject ->
                        // `moved` says the subject is a field taken out of its retired holder.
                        match aliasSubject subject with
                        | Some alias -> Ok(alias, false, true)
                        | None ->
                            match takenFieldSubject subjectSyntax subject patternSyntax with
                            | Some moved -> moved |> Result.map (fun moved -> moved, true, false)
                            | None when patternBorrowsField false subjectSyntax subject [ patternSyntax ] ->
                                let exclusive = exclusiveFieldLoan subjectSyntax subject

                                bindExpected (fieldLoanType exclusive subject) bindExpression subjectSyntax
                                |> Result.map (fun view -> view, false, exclusive)
                            | None -> Ok(subject, false, false))
                    |> Result.bind (fun (subject, moved, exclusive) ->
                        if isNonCopyViewField subject then
                            Error(
                                diagnostic "SEM206" bodyTree range "non-Copy View field cannot bind an owning pattern"
                            )
                        elif isBox subject.Type then
                            Error(
                                diagnostic
                                    "SEM153"
                                    bodyTree
                                    range
                                    $"{storageName subject.Type} pattern subject requires owner provenance"
                            )
                        else
                            let isBorrowingView typeId =
                                match tryDefinition typeId |> Option.map _.Kind with
                                | Some(ViewType _)
                                | Some(MutViewType _) -> true
                                | _ -> false

                            let borrowedSubject =
                                let rec isBorrowed (expression: BoundExpression) =
                                    match expression.Kind with
                                    | BoundLocal local ->
                                        bodyState.BodyParameters
                                        |> List.exists (fun parameter ->
                                            parameter.LocalId = local
                                            && parameter.Mode <> Take
                                            && isBorrowedType parameter.Type
                                            && not (
                                                header.GenericParameters
                                                |> List.exists (fun generic -> generic.TypeId = parameter.Type)
                                            ))
                                        || (bodyState.Locals.Values
                                            |> Seq.exists (fun binding ->
                                                binding.Id = local && binding.Borrowed && isBorrowedType binding.Type))
                                    | BoundField(receiver, _) -> isBorrowed receiver
                                    | BoundBinary(receiver, BoundFixedArrayIndex, _) -> isBorrowed receiver
                                    | BoundUnary(BoundViewRead, receiver) -> isBorrowed receiver
                                    | _ -> false

                                isBorrowingView subject.Type
                                || (isBorrowedType subject.Type && isBorrowed subject)

                            let previousLocalIds = bodyState.Locals.Values |> Seq.map _.Id |> Set.ofSeq

                            if externalSealedPattern subject.Type && patternExtractsPayloadTake patternSyntax then
                                Error(
                                    diagnostic
                                        "SEM190"
                                        bodyTree
                                        range
                                        "sealed aggregate pattern extraction is module-owned"
                                )
                            elif
                                (borrowedSubject
                                 || (not (isCopy subject.Type) && heldTokenField subjectSyntax && not moved))
                                && patternHasTake patternSyntax
                            then
                                Error(
                                    diagnostic
                                        "SEM207"
                                        bodyTree
                                        range
                                        "explicit pattern take requires an owned scrutinee"
                                )
                            else
                                bindPattern subject.Type true patternSyntax
                                |> Result.bind (fun pattern ->
                                    if
                                        externalSealedPattern subject.Type && patternExtractsNonCopyPayload pattern
                                    then
                                        Error(
                                            diagnostic
                                                "SEM190"
                                                bodyTree
                                                range
                                                "sealed aggregate pattern extraction is module-owned"
                                        )
                                    elif moved && not (takenFieldResidueFree subject.Type pattern) then
                                        Error(
                                            diagnostic
                                                "SEM207"
                                                bodyTree
                                                range
                                                "a field taken by a pattern leaves a value to drop where the pattern does not match"
                                        )
                                    elif
                                        not borrowedSubject
                                        && (moved
                                            || (bodyState.Locals.Values
                                                |> Seq.exists (fun local -> subject.Kind = BoundLocal local.Id)))
                                        && ownedPatternBinding pattern
                                        && not (consumesCompleteOwner false subject.Type pattern)
                                    then
                                        // The match spelling's rule: the other non-Copy parts
                                        // of the subject would be left without an owner.
                                        Error(
                                            diagnostic
                                                "SEM207"
                                                bodyTree
                                                range
                                                "partial non-Copy aggregate decomposition has no residual owner"
                                        )
                                    else
                                        match patternTemporaryProblem true negated subject [ pattern ] with
                                        | Some problem -> Error problem
                                        | None ->
                                            unreachableAlternativeMembers subject.Type [] patternSyntax pattern
                                            |> bodyState.Errors.AddRange

                                            Ok pattern)
                                |> Result.map (fun pattern ->
                                    PatternBinding.borrowBindings
                                        bodyState
                                        previousLocalIds
                                        (borrowedSubject, not moved && heldTokenField subjectSyntax)
                                        isWriteToken

                                    recordLentPatternLocals previousLocalIds borrowedSubject

                                    registerFieldAliases exclusive pattern

                                    let subjectLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next
                                    let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next

                                    let positive =
                                        { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal, negated)
                                          Type = builtins.Bool
                                          Origin = range }

                                    positive))
                | GroupedExpression(inner, _) -> bindCondition inner
                | _ -> bindExpected builtins.Bool bindExpression syntax |> Result.map readCopyView

            // Place binding follows the same source order as value binding, but
            // retains an index address instead of copying its selected element.
            // A checked MutView records the authority for both stores and Change.
            and bindPlace exclusive (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
                let syntax = splitting syntax

                match syntax with
                | GroupedExpression(inner, _) -> bindPlace exclusive inner
                | BracketExpression(receiverSyntax, [ item ], range) ->
                    match RangeBinding.classifyBracketItem bodyTree item with
                    | Error problem -> Error problem
                    | Ok(Choice2Of2 _) ->
                        Error(diagnostic "SEM346" bodyTree range "slice expressions are not assignable places")
                    | Ok(Choice1Of2 _) ->
                        bindPlace exclusive receiverSyntax
                        |> Result.map fieldAliasPlace
                        |> Result.bind (fun receiver ->
                            let kind = tryDefinition receiver.Type |> Option.map _.Kind

                            let arrayType =
                                match kind with
                                | Some(ViewType payload)
                                | Some(MutViewType payload) -> payload
                                | _ -> receiver.Type

                            let crossesShared =
                                kind
                                |> Option.exists (function
                                    | ViewType _ -> true
                                    | _ -> false)
                                || (PlaceBinding.fieldReceivers receiver
                                    |> Seq.exists (fun owner ->
                                        tryDefinition owner.Type |> PlaceBinding.sharedViewBoundary))

                            let mutableReceiver =
                                kind
                                |> Option.exists (function
                                    | MutViewType _ -> true
                                    | _ -> false)
                                || PlaceBinding.mutableSyntax bodyState receiverSyntax

                            let directSpan =
                                kind
                                |> Option.exists (function
                                    | MutableSpanType _ -> true
                                    | _ -> false)

                            if
                                exclusive
                                && kind
                                   |> Option.exists (function
                                       | SpanType _ -> true
                                       | _ -> false)
                            then
                                Error(
                                    diagnostic
                                        "SEM202"
                                        bodyTree
                                        range
                                        $"indexed mutation requires MutableSpan rather than {describeType receiver.Type}"
                                )
                            elif exclusive && (crossesShared || not (mutableReceiver || directSpan)) then
                                Error(diagnostic "SEM202" bodyTree range "indexed mutation requires mutable backing")
                            else
                                PlaceBinding.indexReceiver
                                    bodyTree
                                    range
                                    (bodyTryFixedArray arrayType)
                                    (tryDefinition arrayType |> Option.map _.Kind)
                                |> Result.bind (fun (elementType, array) ->
                                    PlaceBinding.indexSyntax bodyTree item
                                    |> Result.bind (bindExpected builtins.USize bindExpression)
                                    |> Result.bind (fun index ->
                                        PlaceBinding.validateIndex bodyTree builtins item.Range array index
                                        |> Result.map (fun () ->
                                            let place =
                                                PlaceBinding.index
                                                    range
                                                    (bodyRequestBuiltinApplication
                                                        (if exclusive then BuiltinMutView else BuiltinView)
                                                        elementType)
                                                    receiver
                                                    index

                                            primitivePanicEdge place
                                            place))))
                | MemberExpression(receiverSyntax, Some name, range) ->
                    bindPlace exclusive receiverSyntax
                    |> Result.map fieldAliasPlace
                    |> Result.bind (fun receiver ->
                        let owner =
                            match tryDefinition receiver.Type |> Option.map _.Kind with
                            | Some(ViewType payload)
                            | Some(MutViewType payload) -> payload
                            | _ -> receiver.Type

                        match bodyPrivateRepresentation owner range with
                        | Some problem -> Error problem
                        | None -> PlaceBinding.field bodyTree name (tryDefinition owner)
                        |> Result.bind (fun field ->
                            match tryDefinition owner with
                            | Some { Kind = OpaqueType _ } when not (bodyIsLocalType owner) ->
                                Error(
                                    diagnostic
                                        "SEM176"
                                        bodyTree
                                        range
                                        "opaque representation mutation is module-owned"
                                )
                            | Some definition when definition.Sealed && not (bodyIsLocalType owner) ->
                                Error(diagnostic "SEM190" bodyTree range "sealed aggregate mutation is module-owned")
                            | _ ->
                                match bodyRangeIterShape owner with
                                | Some _ ->
                                    Error(
                                        diagnostic
                                            "SEM206"
                                            bodyTree
                                            range
                                            "RangeIter cursor fields are produced by Iter, StepBy and Rev"
                                    )
                                | None ->
                                    let resultType =
                                        if
                                            isCopy field.Type
                                            || PlaceBinding.isView (tryDefinition field.Type)
                                            || isWriteToken field.Type
                                        then
                                            field.Type
                                        else
                                            match tryDefinition receiver.Type |> Option.map _.Kind with
                                            | Some(MutViewType _) ->
                                                bodyRequestBuiltinApplication BuiltinMutView field.Type
                                            | Some(ViewType _) -> bodyRequestBuiltinApplication BuiltinView field.Type
                                            | _ -> field.Type

                                    Ok(PlaceBinding.project range resultType receiver field.FieldId)))
                | _ -> bindWithoutExpected bindExpression syntax

            and bindExpression (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
                let syntax = splitting syntax

                match syntax with
                | GroupedExpression(inner, _) -> bindExpression inner
                | _ ->
                    let result =
                        match tryBindConstant bodyState syntax with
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
                            exitEdgeDiagnostics PatternBinding.PanicEdge expression.Origin
                            |> List.iter (fun problem -> bodyRecordPatternCall (target, problem))

                            recordClosureTakeCandidates (AtCall target) expression.Origin
                        | BoundCallableCall(callable, _, _, _) when
                            tryDefinition callable.Type
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | CallableType contract -> not contract.NoPanic
                                | _ -> false)
                            ->
                            exitEdgeDiagnostics PatternBinding.PanicEdge expression.Origin
                            |> List.iter bodyState.Errors.Add

                            recordClosureTakeCandidates AtOperation expression.Origin
                        | _ -> primitivePanicEdge expression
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
                match operator with
                | ShiftLeft
                | ShiftRight ->
                    let left =
                        match bodyState.ExpectedType with
                        | Some expected when NumericBinding.isInteger builtins expected ->
                            bindExpected expected bindExpression leftSyntax
                        | _ -> bindWithoutExpected bindExpression leftSyntax
                        |> Result.map readCopyView

                    let right =
                        bindExpected builtins.U32 bindExpression rightSyntax |> Result.map readCopyView

                    NumericBinding.binary builtins bodyTree range operator left right
                    |> Result.bind (function
                        | CompletedBinary value -> Ok value
                        | SameTypeOperation _
                        | NominalComparison _ ->
                            Error(
                                diagnostic
                                    "SEM013"
                                    bodyTree
                                    range
                                    "shift requires an integer left operand and u32 count"
                            ))
                | _ ->
                    let integerValueType typeId =
                        if NumericBinding.isNumeric builtins typeId then
                            Some typeId
                        else
                            match tryDefinition typeId with
                            | Some { Kind = ViewType payload } when
                                isCopy payload && NumericBinding.isNumeric builtins payload
                                ->
                                Some payload
                            | _ -> None

                    let left, right =
                        match bodyState.ExpectedType with
                        | Some expected when NumericBinding.isNumeric builtins expected ->
                            bindExpected expected bindExpression leftSyntax,
                            bindExpected expected bindExpression rightSyntax
                        | _ ->
                            match
                                NumericBinding.isNumericSyntax leftSyntax, NumericBinding.isNumericSyntax rightSyntax
                            with
                            | true, false ->
                                let right = bindWithoutExpected bindExpression rightSyntax

                                match right with
                                | Ok value ->
                                    match integerValueType value.Type with
                                    | Some typeId -> bindExpected typeId bindExpression leftSyntax, right
                                    | None -> bindWithoutExpected bindExpression leftSyntax, right
                                | _ -> bindWithoutExpected bindExpression leftSyntax, right
                            | false, true ->
                                let left = bindWithoutExpected bindExpression leftSyntax

                                match left with
                                | Ok value ->
                                    match integerValueType value.Type with
                                    | Some typeId -> left, bindExpected typeId bindExpression rightSyntax
                                    | None -> left, bindWithoutExpected bindExpression rightSyntax
                                | _ -> left, bindWithoutExpected bindExpression rightSyntax
                            | _ ->
                                bindWithoutExpected bindExpression leftSyntax,
                                bindWithoutExpected bindExpression rightSyntax

                    let left = left |> Result.map readCopyView
                    let right = right |> Result.map readCopyView

                    NumericBinding.binary builtins bodyTree range operator left right
                    |> Result.bind (function
                        | CompletedBinary value -> Ok value
                        | SameTypeOperation(operation, left, right) ->
                            let flagsType typeId =
                                match tryDefinition typeId with
                                | Some { Kind = FlagsEnumType
                                         FiniteScalar = Some _ } -> true
                                | _ -> false

                            match operation, left.Type = right.Type with
                            | (BoundBitAnd | BoundBitOr | BoundBitXor), true when flagsType left.Type ->
                                Ok
                                    { Kind = BoundBinary(left, operation, right)
                                      Type = left.Type
                                      Origin = range }
                            | _ ->
                                Error(diagnostic "SEM013" bodyTree range "operator is not defined for these operands")
                        | NominalComparison(operation, left, right) ->
                            let tagOnly typeId =
                                match tryDefinition typeId with
                                | Some { Kind = (EnumType | FlagsEnumType)
                                         Cases = cases } when cases |> List.forall (fun case -> case.Fields.IsEmpty) ->
                                    true
                                | _ -> false

                            let flagsType typeId =
                                match tryDefinition typeId with
                                | Some { Kind = FlagsEnumType
                                         FiniteScalar = Some _ } -> true
                                | _ -> false

                            match operation, left.Type = right.Type with
                            | (BoundEqual | BoundNotEqual), true when tagOnly left.Type ->
                                Ok
                                    { Kind = BoundBinary(left, operation, right)
                                      Type = builtins.Bool
                                      Origin = range }
                            | (BoundBitAnd | BoundBitOr | BoundBitXor), true when flagsType left.Type ->
                                Ok
                                    { Kind = BoundBinary(left, operation, right)
                                      Type = left.Type
                                      Origin = range }
                            | _ ->
                                let equality, protocol, name = NumericBinding.comparisonTarget operation range

                                bodyResolveInterfaceMethod
                                    (BodyState.constantScope bodyState)
                                    (Some protocol)
                                    left.Type
                                    name
                                    MemberBinding.NoMethodArguments
                                |> Result.bind (fun selected ->
                                    let expectedResult =
                                        if equality then
                                            Some builtins.Bool
                                        else
                                            Map.tryFind OrderingType bodyAuthenticatedTypes

                                    NumericBinding.comparisonCall bodyTree range expectedResult left right selected)
                                |> Result.bind (fun call ->
                                    // The operands are the call's arguments: an owned temporary
                                    // must follow every operand that can exit (MP1, ERA1 K38).
                                    if transferPrecedesExit [ left; right ] then
                                        Error(
                                            diagnostic
                                                "SEM173"
                                                bodyTree
                                                range
                                                "owning call transfer must follow every argument that can exit"
                                        )
                                    else
                                        Ok call)
                                |> Result.bind (fun call ->
                                    if equality then
                                        Ok(NumericBinding.equality builtins range operation call)
                                    else
                                        tryDefinition call.Type
                                        |> NumericBinding.orderingCase bodyTree range operation
                                        |> Result.map (fun case' ->
                                            let subjectLocal, next = SemanticContext.addLocal bodyState.Context
                                            bodyState.Context <- next
                                            let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                            bodyState.Context <- next

                                            NumericBinding.ordering
                                                builtins
                                                range
                                                operation
                                                call
                                                case'.CaseId
                                                subjectLocal
                                                resultLocal)))

            and bindRangeMember
                (callRange: TextRange)
                (methodName: Token)
                (arguments: ExpressionSyntax list)
                (receiverSyntax: ExpressionSyntax)
                (receiver: BoundExpression)
                =
                let missingOption message =
                    Error(diagnostic "SEM206" bodyTree callRange message)

                let optionType payload message =
                    match bodyRequestAuthenticatedApplication OptionType payload with
                    | Some typeId -> Ok typeId
                    | None -> missingOption message

                let iterType payload =
                    match bodyRequestAuthenticatedApplication RangeIterType payload with
                    | Some typeId -> Ok typeId
                    | None -> missingOption "range iteration requires authenticated RangeIter[T]"

                match
                    RangeBinding.tryUnaryMethod
                        bodyAuthenticatedTypes
                        bodyApplications
                        tryDefinition
                        receiver.Type
                        methodName.Text
                with
                | Some RangeBinding.RangeIsEmpty when arguments.IsEmpty ->
                    Ok(RangeBinding.query callRange BoundRangeIsEmpty builtins.Bool receiver)
                | Some RangeBinding.RangeTryLength when arguments.IsEmpty ->
                    optionType builtins.USize "Range.TryLength requires Option[usize]"
                    |> Result.map (fun resultType ->
                        RangeBinding.query callRange BoundRangeTryLength resultType receiver)
                | Some RangeBinding.RangeIter when arguments.IsEmpty ->
                    match bodyRangeShape receiver.Type with
                    | Some shape ->
                        iterType shape.Payload
                        |> Result.map (fun resultType ->
                            RangeBinding.query callRange BoundRangeIter resultType receiver)
                    | None -> missingOption "range iteration requires authenticated Range[T]"
                | Some RangeBinding.RangeIterRev when arguments.IsEmpty ->
                    match bodyRangeShape receiver.Type with
                    | Some shape ->
                        iterType shape.Payload
                        |> Result.map (fun resultType ->
                            RangeBinding.query callRange BoundRangeIterRev resultType receiver)
                    | None when (bodyRangeIterShape receiver.Type).IsSome ->
                        Ok(RangeBinding.query callRange BoundRangeIterRev receiver.Type receiver)
                    | None -> missingOption "range reversal requires authenticated range iteration"
                | Some RangeBinding.RangeIterNext when arguments.IsEmpty ->
                    match bodyRangeIterShape receiver.Type with
                    | None -> missingOption "range Next requires authenticated RangeIter[T]"
                    | Some shape ->
                        match PlaceBinding.mutableSyntax bodyState receiverSyntax with
                        | false ->
                            Error(
                                diagnostic "SEM202" bodyTree callRange "range iterator Next requires a mutable iterator"
                            )
                        | true when
                            match receiverSyntax with
                            | NameExpression _ -> false
                            | _ -> true
                            ->
                            Error(
                                diagnostic
                                    "SEM202"
                                    bodyTree
                                    callRange
                                    "range iterator Next requires a mutable local iterator"
                            )
                        | true ->
                            optionType shape.Payload "RangeIter.Next requires Option[T]"
                            |> Result.map (fun resultType ->
                                RangeBinding.query callRange BoundRangeIterNext resultType receiver)
                | Some _ ->
                    Error(diagnostic "SEM018" bodyTree callRange $"function '{methodName.Text}' expects no arguments")
                | None ->
                    match
                        RangeBinding.tryContains
                            bodyAuthenticatedTypes
                            bodyApplications
                            tryDefinition
                            receiver.Type
                            methodName.Text
                    with
                    | Some payload ->
                        match arguments with
                        | [ value ] ->
                            bindExpected payload bindExpression value
                            |> Result.map (fun value -> RangeBinding.containsBool builtins callRange receiver value)
                        | _ -> Error(diagnostic "SEM018" bodyTree callRange "function 'Contains' expects one argument")
                    | None when
                        RangeBinding.tryStepBy
                            bodyAuthenticatedTypes
                            bodyApplications
                            tryDefinition
                            receiver.Type
                            methodName.Text
                        ->
                        match arguments with
                        | [ stride ] ->
                            let steppedReceiver =
                                match bodyRangeShape receiver.Type with
                                | Some shape ->
                                    iterType shape.Payload
                                    |> Result.map (fun resultType ->
                                        RangeBinding.query callRange BoundRangeIter resultType receiver)
                                | None -> Ok receiver

                            steppedReceiver
                            |> Result.bind (fun receiver ->
                                bindExpected builtins.USize bindExpression stride
                                |> Result.map (fun stride -> RangeBinding.stepBy callRange receiver stride))
                        | _ -> Error(diagnostic "SEM018" bodyTree callRange "function 'StepBy' expects one argument")
                    | None ->
                        Error(diagnostic "SEM039" bodyTree methodName.Range $"type has no function '{methodName.Text}'")

            and bindSlice (callRange: TextRange) (receiverSyntax: ExpressionSyntax) (bounds: RangeBinding.SliceBounds) =
                if bounds.Inclusive then
                    Error(diagnostic "SEM346" bodyTree bounds.Range "inclusive slicing is not admitted")
                else
                    let exclusiveSource = RangeBinding.exclusiveSliceSource receiverSyntax
                    let exclusive = exclusiveSource.IsSome
                    let sourceSyntax = exclusiveSource |> Option.defaultValue receiverSyntax

                    let convert (source: BoundExpression) =
                        let view operation template payload =
                            Ok
                                { Kind = BoundUnary(operation, source)
                                  Type = bodyRequestBuiltinApplication template payload
                                  Origin = source.Origin }

                        match
                            tryDefinition source.Type |> Option.map _.Kind, exclusive, bodyTryFixedArray source.Type
                        with
                        | Some(SpanType _), false, _ -> Ok source
                        | Some(SpanType _), true, _ ->
                            Error(
                                diagnostic
                                    "SEM346"
                                    bodyTree
                                    callRange
                                    "exclusive slicing requires a mutable contiguous source"
                            )
                        | Some(MutableSpanType payload), false, _ -> view BoundMutableSpanAsSpan BuiltinSpan payload
                        | Some(MutableSpanType _), true, _ -> Ok source
                        | Some(ListType payload), false, _
                        | Some(OwnedArrayType payload), false, _ -> view BoundListAsSpan BuiltinSpan payload
                        | Some(ListType payload), true, _
                        | Some(OwnedArrayType payload), true, _ ->
                            view BoundListAsMutableSpan BuiltinMutableSpan payload
                        | Some(SmallListType(payload, _, _)), false, _ -> view BoundSmallListAsSpan BuiltinSpan payload
                        | Some(SmallListType(payload, _, _)), true, _ ->
                            view BoundSmallListAsMutableSpan BuiltinMutableSpan payload
                        | _, false, Some array -> view BoundFixedArrayAsSpan BuiltinSpan array.ElementTypeId
                        | _, true, Some array ->
                            view BoundFixedArrayAsMutableSpan BuiltinMutableSpan array.ElementTypeId
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM347"
                                    bodyTree
                                    callRange
                                    "slice requires a contiguous array, span or collection"
                            )

                    bindWithoutExpected bindExpression sourceSyntax
                    |> Result.bind convert
                    |> Result.bind (fun span ->
                        match bounds.Start, bounds.End with
                        | None, None -> Ok span
                        | None, Some finishSyntax ->
                            bindExpected builtins.USize bindExpression finishSyntax
                            |> Result.map (fun finish -> RangeBinding.partition callRange false span finish span.Type)
                        | Some startSyntax, None ->
                            bindExpected builtins.USize bindExpression startSyntax
                            |> Result.map (fun start -> RangeBinding.partition callRange true span start span.Type)
                        | Some startSyntax, Some finishSyntax ->
                            bindExpected builtins.USize bindExpression startSyntax
                            |> Result.bind (fun start ->
                                bindExpected builtins.USize bindExpression finishSyntax
                                |> Result.bind (fun finish ->
                                    completeRangeValue false bounds.Range start finish
                                    |> Result.map (fun rangeValue ->
                                        RangeBinding.slice callRange exclusive span rangeValue span.Type))))

            and bindExpressionCore (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
                let range = expressionRange syntax

                let bindSumCase
                    (definition: SemanticTypeDefinition)
                    (caseName: Token)
                    (arguments: ExpressionSyntax list)
                    =
                    match bodyPrivateRepresentation definition.TypeId range with
                    | Some problem -> Error problem
                    | None when definition.Sealed && not (bodyIsLocalType definition.TypeId) ->
                        Error(diagnostic "SEM190" bodyTree range "sealed aggregate construction is module-owned")
                    | None ->
                        ConstructionBinding.prepareCase bodyTree range definition caseName arguments.Length
                        |> Result.bind (fun case ->
                            List.zip case.Fields arguments
                            |> List.map (fun (field, argument) -> bindTransfer field.Type argument)
                            |> ConstructionBinding.collectValues
                            |> Result.bind (fun values ->
                                ConstructionBinding.completeCase
                                    describeType
                                    bodyTree
                                    range
                                    definition.TypeId
                                    case
                                    values
                                    (transferPrecedesExit values)))
                        |> Result.bind (admitTypeBounds range)

                let bindEmptyCaseType typeId (caseName: Token) =
                    match tryDefinition typeId with
                    | PrivateDefinition range problem -> Error problem
                    | Some definition when definition.Sealed && not (bodyIsLocalType typeId) ->
                        Error(diagnostic "SEM190" bodyTree range "sealed aggregate construction is module-owned")
                    | definition ->
                        ConstructionBinding.emptyCase bodyTree range definition caseName
                        |> Result.bind (admitTypeBounds range)

                let resolveConstructionType typeExpression =
                    let queries = discoveryQueries ()

                    match queries.Nominal queries.RuntimeNames Map.empty typeExpression with
                    | None ->
                        match queries.ContextualNominal typeExpression bodyState.ExpectedType with
                        | Some typeId -> Ok typeId
                        | None -> bodyResolveTypeExpression (BodyState.constantScope bodyState) typeExpression
                    | Some(ownerHeader, _, explicit) ->
                        let discoveredOwner =
                            if List.forall Option.isSome explicit then
                                Ok(Some(queries.ApplyNominal ownerHeader (List.choose id explicit)))
                            else
                                match syntax with
                                | CallExpression(callee, arguments, _) ->
                                    match
                                        queries.SelectCall queries.RuntimeNames Map.empty (discoveryLocals ()) callee
                                    with
                                    | Some(target, supplied) ->
                                        ExpressionInference.discoverCall
                                            queries
                                            (discoveryLocals ())
                                            None
                                            target
                                            supplied
                                            bodyState.ExpectedType
                                            arguments
                                            range
                                        |> Result.map (fun inferred ->
                                            let byId =
                                                List.zip target.GenericParameters inferred
                                                |> List.map (fun (parameter, value) -> parameter.TypeId, value)
                                                |> Map.ofList

                                            let arguments =
                                                List.zip ownerHeader.Parameters explicit
                                                |> List.map (fun (parameter, pin) ->
                                                    pin
                                                    |> Option.orElseWith (fun () ->
                                                        Map.tryFind parameter.TypeId byId |> Option.flatten))

                                            if List.forall Option.isSome arguments then
                                                Some(queries.ApplyNominal ownerHeader (List.choose id arguments))
                                            else
                                                None)
                                    | None ->
                                        ExpressionInference.discoverExpression
                                            queries
                                            (discoveryLocals ())
                                            bodyState.ExpectedType
                                            syntax
                                | _ ->
                                    ExpressionInference.discoverExpression
                                        queries
                                        (discoveryLocals ())
                                        bodyState.ExpectedType
                                        syntax

                        discoveredOwner
                        |> Result.bind (function
                            | Some typeId -> Ok typeId
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM083"
                                        bodyTree
                                        range
                                        $"nominal type '{ownerHeader.Name}' requires type arguments"
                                ))

                let bindEmptyCase typeExpression caseName =
                    resolveConstructionType typeExpression
                    |> Result.bind (fun typeId -> bindEmptyCaseType typeId caseName)

                let bindArgumentsWithConstraints
                    (boundReceiver: BoundExpression option)
                    (inferredCall: (FunctionHeader * TypeId option list * TypeId option) option)
                    (callConstraints: SemanticConstraint list)
                    (parameterOrigins: TextRange option list)
                    (name: Token)
                    (parameterNames: string list)
                    (parameterRoles: ParameterRole list)
                    (parameterModes: PassingMode list)
                    (parameterTypes: TypeId list)
                    (arguments: ExpressionSyntax list)
                    =
                    let arguments = arguments |> List.map splitting

                    match
                        ArgumentBinding.layout
                            bodyTree
                            range
                            name
                            parameterNames
                            parameterRoles
                            parameterModes
                            parameterTypes
                            arguments
                    with
                    | Error problem -> Error problem
                    | Ok layout ->
                        let slots = layout.Slots

                        let seen = ArgumentBinding.createImplicitSelection ()

                        let bindArgumentCore index expectedMode expectedArgumentType syntax =
                            let _, operand = ArgumentBinding.passing syntax

                            // General member dispatch has already bound its receiver.
                            // Reuse only that first value; all parameter authority,
                            // adaptation, overlap and failure checks still run here.
                            let bindOperand adaptValue bindSyntax =
                                match boundReceiver with
                                | Some receiver when index = 0 -> Ok(adaptValue receiver)
                                | _ -> bindSyntax operand

                            let bind mode retires =
                                (match mode, tryDefinition expectedArgumentType with
                                 | Change, _ when
                                     (match operand with
                                      | BracketExpression _
                                      | MemberExpression _ -> true
                                      | _ -> false)
                                     ->
                                     bindOperand id (bindPlace true)
                                     |> Result.map (fun value ->
                                         match tryDefinition value.Type |> Option.map _.Kind with
                                         | Some(MutViewType payload) when payload = expectedArgumentType ->
                                             PlaceBinding.readView value payload
                                         | _ -> value)
                                 | _, Some { Kind = ErasedInterfaceType _ } ->
                                     match operand with
                                     | NameExpression _ ->
                                         bindOperand id bindExpression
                                         |> Result.bind (fun value ->
                                             if value.Type = expectedArgumentType then
                                                 Ok value
                                             else
                                                 bodyBindErasedArgument expectedArgumentType value)
                                     | _ ->
                                         Error(
                                             diagnostic
                                                 "SEM194"
                                                 bodyTree
                                                 (expressionRange operand)
                                                 "scoped erased dispatch requires a stable local value"
                                         )
                                 | _, Some { Kind = CallableType _ } ->
                                     bindOperand
                                         (adaptExpected expectedArgumentType)
                                         (bindExpected expectedArgumentType bindExpression)
                                 | _ when bodyContainsInferenceType bodyState.InferenceTypes expectedArgumentType ->
                                     bindOperand id (bindWithoutExpected bindExpression)
                                 | _ ->
                                     bindOperand
                                         (adaptExpected expectedArgumentType)
                                         (bindExpected expectedArgumentType bindExpression))
                                |> Result.bind (fun value ->
                                    match mode, expectedMode, ArgumentBinding.passing syntax with
                                    | Change, Change, (Some Change, _) ->
                                        match operand with
                                        | (BracketExpression _ | MemberExpression _) when
                                            PlaceBinding.fieldReceivers value
                                            |> Seq.exists (fun receiver ->
                                                tryDefinition receiver.Type |> PlaceBinding.sharedViewBoundary)
                                            ->
                                            Error(
                                                diagnostic
                                                    "SEM122"
                                                    bodyTree
                                                    (expressionRange syntax)
                                                    "change cannot cross a shared View"
                                            )
                                        | _ -> Ok value
                                    | Look, _, _ ->
                                        mustDropTemporaryProblem value
                                        |> Option.map Error
                                        |> Option.defaultValue (Ok value)
                                    | _ -> Ok value)
                                |> Result.bind (fun value ->
                                    // A Copy element of an indexed array place is lent as that
                                    // place, as the in-place form and a non-indexed field are.
                                    let value =
                                        match mode with
                                        | Look ->
                                            PlaceBinding.lookElementPlace
                                                isCopy
                                                (fun typeId ->
                                                    isCopy typeId
                                                    && ((bodyTryFixedArray typeId).IsSome
                                                        || (match tryDefinition typeId |> Option.map _.Kind with
                                                            | Some(StructType | ViewStructType | UnionType | TupleType _) ->
                                                                true
                                                            | _ -> false)))
                                                (bodyTryFixedArray >> Option.isSome)
                                                (bodyRequestBuiltinApplication BuiltinView)
                                                value
                                            |> Option.defaultValue value
                                        | Change
                                        | Take -> value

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
                                            && callableArgumentAdmits
                                                (expectedMode = Change)
                                                expectedArgumentType
                                                value.Type
                                        then
                                            ClosureBinding.refineValue callableTypeSatisfies expectedArgumentType value
                                        else
                                            value

                                    match
                                        (if value.Type <> expectedArgumentType then
                                             missingReadingCoercion expectedArgumentType value
                                         else
                                             None)
                                    with
                                    | Some problem -> Error problem
                                    | None ->
                                        if
                                            value.Type <> expectedArgumentType
                                            && not (
                                                parameterRoles[index] = StorageDestination
                                                && isAllocatorType Set.empty value.Type
                                                && isAllocatorType Set.empty expectedArgumentType
                                            )
                                            && not (
                                                bodyContainsInferenceType bodyState.InferenceTypes expectedArgumentType
                                            )
                                        then
                                            Error
                                                { diagnostic
                                                      "SEM019"
                                                      bodyTree
                                                      range
                                                      $"argument {index + 1} to '{name.Text}' has the wrong type: {typeMismatch expectedArgumentType value.Type}" with
                                                    Fixes = []
                                                    Notes = callablePermissionNotes expectedArgumentType value.Type }
                                        elif
                                            mode = Take && not (isCopy expectedArgumentType) && borrowedJoinValue value
                                        then
                                            Error(
                                                diagnostic
                                                    "SEM207"
                                                    bodyTree
                                                    range
                                                    "borrowed value ownership cannot be transferred"
                                            )
                                        else
                                            Ok(ArgumentBinding.pass bodyState index mode retires syntax value))

                            let mutableViewBoundary =
                                match expectedMode, ArgumentBinding.passing syntax with
                                | Change, (Some Change, NameExpression token) ->
                                    // A BA10 exclusive alias lends its MutView's authority.
                                    match bodyState.Locals.TryGetValue token.Text with
                                    | true, local when local.Available && bodyState.FieldAliases.Contains local.Id ->
                                        Some true
                                    | _ -> None
                                | Change, (Some Change, (MemberExpression _ as operand)) ->
                                    ArgumentBinding.rootLocal operand
                                    |> Option.bind (fun root ->
                                        match bodyState.Locals.TryGetValue root.Text with
                                        | true, local when local.Available ->
                                            tryDefinition local.Type |> PlaceBinding.mutableViewBoundary
                                        | _ -> None)
                                | _ -> None

                            let authority =
                                ArgumentBinding.authority
                                    bodyTree
                                    bodyState
                                    name
                                    index
                                    expectedMode
                                    mutableViewBoundary
                                    syntax

                            let selected =
                                match authority with
                                | Error problem -> Error problem
                                | Ok(ArgumentPass(mode, retires)) -> Ok(mode, retires)
                                | Ok(ArgumentScopedChange markerSupplied) ->
                                    let scoped =
                                        tryDefinition expectedArgumentType
                                        |> Option.exists (fun definition ->
                                            match definition.Kind with
                                            | CallableType contract -> contract.Scoped
                                            | _ -> false)

                                    ArgumentBinding.scopedChange bodyTree name index syntax markerSupplied scoped
                                | Ok(ArgumentCopyName(token, typeId)) ->
                                    ArgumentBinding.copiedName bodyTree token (isCopy typeId)
                                | Ok ArgumentFieldTake ->
                                    ArgumentBinding.fieldTake
                                        bodyTree
                                        bodyState
                                        (wholeOwnerFieldRoot operand |> Option.map fst)
                                | Ok ArgumentCopyField -> Ok(Take, false)
                                | Ok ArgumentIndexedTake ->
                                    ArgumentBinding.indexedTake bodyTree operand (RangeBinding.isSliceSyntax operand)

                            selected
                            |> Result.bind (fun (mode, retires) -> bind mode retires)
                            |> Result.bind (fun value ->
                                match authority with
                                | Ok ArgumentCopyField ->
                                    ArgumentBinding.copiedField bodyTree operand value (isCopy value.Type)
                                | Ok ArgumentFieldTake when
                                    wholeOwnerFieldRoot operand |> Option.isNone
                                    && not (BoundFlow.freshProjection isWriteToken isMustDrop value)
                                    ->
                                    Error(
                                        diagnostic
                                            "SEM124"
                                            bodyTree
                                            (expressionRange operand)
                                            "field transfer requires consuming its single-field owner"
                                    )
                                | _ -> Ok value)
                            |> Result.map (ArgumentBinding.retireExplicit bodyState expectedMode syntax)
                            |> Result.mapError (fun problem ->
                                if problem.Id <> "SEM019" then
                                    problem
                                else
                                    // Discovery records actual defaults, never guesses
                                    // from an i32 solution. Keep the ordinary conflict
                                    // and locate the literal that preceded it.
                                    let facts = moduleState.ExpressionInferenceFacts

                                    let defaults =
                                        seq {
                                            for index in facts.Count - 1 .. -1 .. firstInferenceFact -> facts[index]
                                        }
                                        |> Seq.tryFind (fun fact ->
                                            fact.Region = range && fact.SelectedName = name.Text)
                                        |> Option.map (fun fact ->
                                            fact.Evidence
                                            |> List.choose (fun (role, span) ->
                                                ExpressionInference.numericDefaultNote role
                                                |> Option.map (fun label -> { Span = span; Label = label })))
                                        |> Option.defaultValue []

                                    { problem with
                                        Related = problem.Related @ defaults })

                        // A selected slot owns its expected type: its origin is the parameter's
                        // declaration when the callee is declared in this package's source, never
                        // the enclosing result annotation.
                        let bindArgument index mode typeId syntax =
                            let origin =
                                if parameterOrigins.Length = parameterTypes.Length then
                                    parameterOrigins[index]
                                else
                                    None

                            withExpectedOrigin origin (fun () -> bindArgumentCore index mode typeId syntax)

                        let boundValues = ResizeArray<BoundExpression>()

                        let discovered =
                            match inferredCall with
                            | None -> Ok []
                            | Some(template, explicitArguments, expectedResult) ->
                                let queries = discoveryQueries ()
                                let locals = discoveryLocals ()

                                ExpressionInference.discoverCall
                                    queries
                                    locals
                                    (boundReceiver |> Option.map _.Type)
                                    template
                                    explicitArguments
                                    expectedResult
                                    arguments
                                    range

                        let contextualArgumentType typeId =
                            discovered
                            |> Result.map (fun arguments ->
                                match inferredCall with
                                | Some(template, _, _) ->
                                    let supplied =
                                        List.zip template.GenericParameters arguments
                                        |> List.choose (fun (parameter, argument) ->
                                            argument |> Option.map (fun argument -> parameter.TypeId, argument))

                                    bodySubstituteInferredType supplied typeId
                                | None -> typeId)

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
                                                               bodyDirectlyConforms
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

                                let candidates = ArgumentBinding.implicitCandidates bodyState seen typed

                                let defaultNoop =
                                    if role <> UsingCapability then
                                        false
                                    else
                                        callConstraints
                                        |> List.exists (fun constraint' ->
                                            constraint'.Subject = parameterTypes[index]
                                            && bodyHasDefaultNoop constraint'.InterfaceId)

                                match
                                    ArgumentBinding.selectImplicit
                                        bodyTree
                                        range
                                        role
                                        parameterNames[index]
                                        typed
                                        candidates
                                        defaultNoop
                                with
                                | Error problem -> Error problem
                                | Ok None ->
                                    boundValues.Add(
                                        ArgumentBinding.defaultNoopPass builtins range index parameterModes[index]
                                    )

                                    bindImplicit (index + 1)
                                | Ok(Some candidate) ->
                                    let token =
                                        { Kind = Identifier
                                          Text = candidate.Name
                                          Range = candidate.Origin }

                                    bindArgument
                                        index
                                        parameterModes[index]
                                        parameterTypes[index]
                                        (NameExpression token)
                                    |> Result.bind (fun bound ->
                                        boundValues.Add bound
                                        bindImplicit (index + 1))

                        let rec bindAll values =
                            match values with
                            | [] -> bindImplicit 0
                            | (index, value) :: remaining ->
                                let mode = parameterModes[index]
                                let type' = parameterTypes[index]
                                let suppliedMode, operand = ArgumentBinding.passing value
                                let retires = mode = Take && suppliedMode = Some Take

                                contextualArgumentType type'
                                |> Result.bind (fun typeId ->
                                    bindArgument index mode typeId value
                                    |> Result.bind (fun bound ->
                                        boundValues.Add bound
                                        ArgumentBinding.recordPass seen mode retires operand
                                        bindAll remaining))

                        // A binding an argument of this call retires stays this call's while
                        // its later arguments bind (CLOSEOUT-C9-ARGRETIRE1); the record ends
                        // with the call, whatever the outcome.
                        let outerRetirements = bodyState.ArgumentRetirements

                        let boundArguments =
                            try
                                discovered |> Result.bind (fun _ -> bindAll layout.Ordered)
                            finally
                                bodyState.ArgumentRetirements <- outerRetirements

                        boundArguments
                        |> Result.bind (fun values ->
                            if transferPrecedesExit values then
                                Error(
                                    diagnostic
                                        "SEM173"
                                        bodyTree
                                        range
                                        "owning call transfer must follow every argument that can exit"
                                )
                            else
                                Ok values)

                let bindArguments = bindArgumentsWithConstraints None None [] []

                // Hidden-address MutView methods use the existing authenticated payload
                // read/store route. Set retires the old owner; Replace returns that owner.
                let bindMutViewMethod range (methodName: Token) arguments payload receiver =
                    match methodName.Text, arguments with
                    | "Get", [] when isCopy payload -> Ok(PlaceBinding.readView receiver payload)
                    | "Get", [] -> Error(diagnostic "SEM039" bodyTree range "MutView.Get requires a Copy payload")
                    | "Set", _ when not (canImplicitlyRetire payload) ->
                        Error(
                            diagnostic
                                "SEM203"
                                bodyTree
                                range
                                $"old-value cleanup cannot be proven for {describeType payload}; use Replace(take value) to return it"
                        )
                    | ("Set" | "Replace"), [ value ] ->
                        bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payload ] [ value ]
                        |> Result.map (fun values ->
                            { Kind =
                                BoundBinary(
                                    receiver,
                                    (if methodName.Text = "Set" then
                                         BoundViewSet
                                     else
                                         BoundViewReplace),
                                    values.Head
                                )
                              Type = if methodName.Text = "Set" then builtins.Unit else payload
                              Origin = range })
                    | _ ->
                        Error(
                            diagnostic "SEM018" bodyTree range $"MutView.{methodName.Text} has invalid argument count"
                        )


                let bindAtomicMethod receiver (methodName: Token) arguments payloadType =
                    AtomicBinding.prepare builtins bodyTree range bodyAuthenticatedTypes methodName payloadType
                    |> Result.bind (fun prepared ->
                        let resultType =
                            match prepared.Result with
                            | KnownAtomicResult typeId -> Ok typeId
                            | AppliedAtomicResult(identity, display) ->
                                bodyRequestAuthenticatedApplication identity payloadType
                                |> AtomicBinding.resultApplication bodyTree range methodName display

                        resultType
                        |> Result.bind (fun resultType ->
                            bindArguments
                                methodName
                                prepared.Names
                                prepared.Roles
                                prepared.Modes
                                prepared.Types
                                arguments
                            |> Result.bind (fun values ->
                                let orderValue value =
                                    let operand = AtomicBinding.orderOperand value
                                    let definition = tryDefinition operand.Type
                                    AtomicBinding.orderValue bodyAuthenticatedTypes operand definition

                                AtomicBinding.orderArguments prepared.Operation values
                                |> List.map orderValue
                                |> AtomicBinding.orders bodyTree range prepared.Operation
                                |> Result.map (fun orders ->
                                    let definition = tryDefinition resultType
                                    let resultCases = AtomicBinding.resultCases prepared.Operation definition

                                    AtomicBinding.instance
                                        range
                                        prepared.Operation
                                        resultType
                                        orders
                                        resultCases
                                        receiver
                                        values))))

                let inhabitedFailure failureType =
                    FailureBinding.inhabitedFailure (Map.tryFind NeverType authenticatedTypes) failureType

                let bindCallFailure description failureType =
                    if (inhabitedFailure failureType).IsSome && not bodyState.HandlingFailure then
                        bodyState.PropagationEdges <- bodyState.PropagationEdges + 1

                    FailureBinding.prepareCallFailure
                        bodyTree
                        range
                        description
                        failureType
                        (bodyState.HandlingFailure || bodyState.PropagationAllowed)
                        (bodyState.BodyIsCleanup || bodyState.InDeferActions)
                        bodyState.CaptureFailure
                        bodyState.AmbientFailureType
                        (Map.tryFind NeverType authenticatedTypes)
                    |> Result.bind (function
                        | FailureBinding.CallFailureReady failure -> Ok failure
                        | FailureBinding.CallFailureConversion(source, ambient) ->
                            bodyResolveFailureConversion source ambient range
                            |> Result.map (fun conversion ->
                                validateMustDropExit true range
                                Some(BoundPropagate conversion)))

                let bindCallValues (name: Token) (target: FunctionHeader) values =
                    let failureType = inhabitedFailure target.FailureType

                    bindCallFailure $"function '{name.Text}'" failureType
                    |> Result.map (fun failure -> MemberBinding.call range target failureType failure values)

                let bindCall (boundReceiver: BoundExpression option) (name: Token) (target: FunctionHeader) arguments =
                    let unsafeCallable =
                        target.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "unsafe")

                    ForeignExpressionBinding.unsafeCallable
                        bodyTree
                        range
                        $"call to unsafe function '{name.Text}'"
                        header.Name
                        unsafeCallable
                        bodyState.ActiveUnsafeReason
                    |> Result.bind (fun operation ->
                        operation |> Option.iter bodyRecordUnsafeOperation

                        match bodyState.ActiveUnsafeReason, bodyUnsafeCategory target.FunctionId with
                        | Some reason, Some category ->
                            bodyRecordUnsafeOperation
                                { Category = category
                                  Reason = reason
                                  EnclosingDeclaration = header.Name
                                  Authority = Some "RawFfi"
                                  Origin = range }
                        | _ -> ()

                        bindArgumentsWithConstraints
                            boundReceiver
                            None
                            target.Constraints
                            (headerParameterOrigins target)
                            name
                            target.ParameterNames
                            target.ParameterRoles
                            target.ParameterModes
                            target.ParameterTypes
                            arguments
                        |> Result.bind (bindCallValues name target))

                // Substitute Self/associated first so imported callable
                // ParameterTypes are interned locally before inference.
                let resolveInferredFunction target explicitArguments actualTypes expectedResult =
                    let supplied = ExpressionInference.suppliedArguments target explicitArguments
                    let specialized = bodySpecializePartialFunction target supplied
                    let intern typeId = substituteInferenceType supplied typeId

                    let specialized =
                        { specialized with
                            ParameterTypes = specialized.ParameterTypes |> List.map intern
                            ResultType = intern specialized.ResultType
                            FailureType = specialized.FailureType |> Option.map intern
                            Constraints =
                                specialized.Constraints
                                |> List.map (fun constraint' ->
                                    { constraint' with
                                        Subject = intern constraint'.Subject
                                        Arguments = constraint'.Arguments |> List.map intern }) }

                    bodyInferFunctionArguments
                        specialized
                        explicitArguments
                        (List.replicate target.GenericParameters.Length None)
                        actualTypes
                        expectedResult
                    |> Result.bind (ExpressionInference.completeArguments bodyTree specialized)
                    |> Result.bind (bodySpecializeFunction range target)

                let bindRetainedCall (target: FunctionHeader) explicitArguments arguments =
                    bodyInferFunctionArguments
                        target
                        explicitArguments
                        (List.replicate target.GenericParameters.Length None)
                        []
                        bodyState.ExpectedType
                    |> Result.bind (fun hints ->
                        let requirements = ConcurrencyBinding.retainedCallback bodyState.AmbientFailureType
                        let failureHint = hints |> List.tryItem 1 |> Option.flatten

                        let requirements =
                            { requirements with
                                ResultType = List.head hints
                                FailureType =
                                    match failureHint with
                                    | Some typeId when typeId = builtins.Unit -> None
                                    | Some typeId -> Some typeId
                                    | None -> requirements.FailureType
                                InferFailureType = failureHint.IsNone }

                        ConcurrencyBinding.retainedArguments bodyTree range arguments
                        |> Result.bind (fun (workSyntax, storageSyntax) ->
                            bindRepeatedCallback range requirements [ workSyntax ]
                            |> Result.bind (fun work ->
                                bindWithoutExpected bindExpression storageSyntax
                                |> Result.bind (fun storage ->
                                    ConcurrencyBinding.retainedStorage
                                        bodyTree
                                        (expressionRange storageSyntax)
                                        storage
                                        (isAllocatorType Set.empty storage.Type))
                                |> Result.bind (fun storage ->
                                    match work.Kind with
                                    | BoundClosedThunk(functionId, captures, resultType, failureType) when
                                        captures
                                        |> List.forall (fun (_, capture) ->
                                            retainedCaptureSend capture |> Option.defaultValue false)
                                        ->
                                        requireThreadOutcomeSend "Thread.Spawn" range resultType failureType
                                        |> Result.bind (fun () ->
                                            ensureRetainedCallbackOutcome range resultType failureType
                                            |> Result.bind (fun _ ->
                                                bodyInferFunctionArguments
                                                    target
                                                    explicitArguments
                                                    [ Some resultType
                                                      Some(failureType |> Option.defaultValue builtins.Unit) ]
                                                    []
                                                    bodyState.ExpectedType
                                                |> Result.bind (
                                                    ExpressionInference.completeArguments bodyTree target
                                                )
                                                |> Result.bind (bodySpecializeFunction range target)
                                                |> Result.bind (fun target ->
                                                    match target.ParameterTypes with
                                                    | callableType :: _ ->
                                                        admitClosedWork callableType functionId
                                                    | [] -> Ok()
                                                    |> Result.bind (fun () ->
                                                        ConcurrencyBinding.retainedStart
                                                            bodyTree
                                                            range
                                                            storage
                                                            work
                                                            target))))
                                    | BoundClosedThunk(_, captures, _, _) when
                                        captures
                                        |> List.exists (fun (_, capture) ->
                                            retainedCaptureSend capture |> Option.exists not)
                                        ->
                                        Error(
                                            diagnostic
                                                "SEM297"
                                                bodyTree
                                                range
                                                "Thread.Spawn capture does not prove Send"
                                        )
                                    | BoundClosedThunk _ ->
                                        Error(
                                            diagnostic
                                                "SEM227"
                                                bodyTree
                                                range
                                                "Thread.Spawn requires owned Take or explicit Copy captures"
                                        )
                                    | _ -> invalidOp "Thread.Spawn did not bind closed work"))))

                let bindOrdinaryInferredCall
                    (boundReceiver: BoundExpression option)
                    (name: Token)
                    (target: FunctionHeader)
                    (explicitArguments: TypeId option list)
                    (explicitRange: TextRange option)
                    arguments
                    =
                    let expectedResult = bodyState.ExpectedType
                    let previous = bodyState.InferenceTypes

                    let explicitArguments =
                        ExpressionInference.generativeSlot
                            bodyTree
                            (explicitRange |> Option.defaultValue range)
                            target
                            explicitArguments
                        |> Result.map (function
                            | None -> explicitArguments
                            | Some index ->
                                let domain = bodyAllocateGenerativeDomain ()

                                generativeSites.Add(
                                    domain,
                                    header.FunctionId,
                                    explicitRange |> Option.defaultValue range
                                )

                                explicitArguments |> List.updateAt index (Some domain))

                    match explicitArguments with
                    | Error problem -> Error problem
                    | Ok explicitArguments ->
                        bodyState.InferenceTypes <-
                            Set.difference (ExpressionInference.inferenceTypes target) rigidInferenceTypes

                        let supplied = ExpressionInference.suppliedArguments target explicitArguments

                        let bindingTarget =
                            if explicitArguments |> List.forall Option.isSome then
                                bodySpecializeFunction range target (explicitArguments |> List.choose id)
                            else
                                Ok(bodySpecializePartialFunction target supplied)

                        let generativeDomain = ExpressionInference.generativeDomain target explicitArguments

                        let previousGenerativeDomains = bodyState.ActiveGenerativeDomains

                        bodyState.ActiveGenerativeDomains <-
                            generativeDomain
                            |> Option.map (fun domain -> Set.add domain bodyState.ActiveGenerativeDomains)
                            |> Option.defaultValue bodyState.ActiveGenerativeDomains

                        let values =
                            bindingTarget
                            |> Result.bind (fun target ->
                                bindArgumentsWithConstraints
                                    boundReceiver
                                    (Some(target, explicitArguments, expectedResult))
                                    target.Constraints
                                    (headerParameterOrigins target)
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
                            let genericIds = ExpressionInference.inferenceTypes target

                            let actualTypes =
                                ExpressionInference.actualArgumentTypes target values
                                |> List.filter (fun (index, _) ->
                                    target.ParameterRoles[index] <> StorageDestination
                                    || target.ParameterTypes[index]
                                       |> bodySubstituteInferredType supplied
                                       |> bodyContainsInferenceType genericIds)

                            let localNoopEvidence = BodyState.noopEvidence bodyState
                            let noopEvidence = BoundFlow.expandNoopEvidence localNoopEvidence values

                            bodySetDefaultNoopEvidence (Some noopEvidence)

                            let resolved =
                                resolveInferredFunction target explicitArguments actualTypes expectedResult

                            bodySetDefaultNoopEvidence None

                            resolved
                            |> Result.bind (fun application ->
                                let domainEscapes =
                                    generativeDomain
                                    |> Option.exists (fun domain ->
                                        bodyContainsTypeIdentity domain application.ResultType
                                        || (application.FailureType
                                            |> Option.exists (bodyContainsTypeIdentity domain)))

                                if domainEscapes then
                                    Error(
                                        diagnostic
                                            "SEM309"
                                            bodyTree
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
                                        bodyRecordCanonicalFix
                                            { Id = "CAN004"
                                              Range = range
                                              Applicability = MachineApplicable
                                              Replacement = ""
                                              Message = "generic arguments are uniquely inferable and may be omitted"
                                              Facts =
                                                [ "template", target.Name; "proof", "principal-local-inference" ] }
                                    | _ -> ()
                                | _ -> ()

                                let values =
                                    List.zip application.ParameterTypes values
                                    |> List.map (fun (expected, value) -> coerceCallableArgument expected value)

                                bindCallValues name application values))

                // All spellings of the authenticated module function use the same
                // retained crossing path, including explicit generic/result context.
                let bindInferredCall receiver name (target: FunctionHeader) explicitArguments explicitRange arguments =
                    if target.ConcurrencyPrimitive = Some RetainedCallbackStart then
                        bindRetainedCall target explicitArguments arguments
                    else
                        bindOrdinaryInferredCall receiver name target explicitArguments explicitRange arguments

                let canonicalDisjointSourceHeader () =
                    let canonicalKey = "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut"

                    let canonicalImportedFunctionIds =
                        [ yield! declarationState.Imports.Functions
                          yield! declarationState.Imports.FunctionTemplates |> List.map _.Function ]
                        |> List.choose (fun imported ->
                            if imported.DeclarationKey = canonicalKey then
                                Some imported.FunctionId
                            else
                                None)
                        |> Set.ofList

                    Seq.concat
                        [ declarationState.ImportedTemplateHeaders :> seq<FunctionHeader>
                          declarationState.ImportedHeaders :> seq<FunctionHeader> ]
                    |> Seq.filter (fun candidate ->
                        canonicalImportedFunctionIds.Contains candidate.FunctionId
                        && not (
                            declarationState.Headers
                            |> Seq.exists (fun local -> local.FunctionId = candidate.FunctionId)
                        ))
                    |> Seq.distinctBy _.FunctionId
                    |> Seq.toList
                    |> function
                        | [ target ] -> Ok target
                        | [] ->
                            Error(
                                diagnostic
                                    "SEM206"
                                    bodyTree
                                    range
                                    "GetDisjointMut requires the canonical Std.Kernel source owner"
                            )
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM106"
                                    bodyTree
                                    range
                                    "GetDisjointMut has more than one canonical source owner"
                            )

                let bindCanonicalDisjointSourceCall name receiver indices length =
                    canonicalDisjointSourceHeader ()
                    |> Result.bind (fun target ->
                        let constantArgument =
                            match length with
                            | KnownExtent value -> bodyRequestUSizeConstant value
                            | DependentExtent typeId -> typeId

                        let explicitArguments =
                            target.GenericParameters
                            |> List.map (fun parameter -> if parameter.Name = "K" then Some constantArgument else None)

                        let values =
                            [ receiver; indices ]
                            |> List.mapi (fun index value ->
                                { Kind = BoundPass(index, target.ParameterModes[index], false, None, value)
                                  Type = value.Type
                                  Origin = value.Origin })

                        let actualTypes = ExpressionInference.actualArgumentTypes target values

                        resolveInferredFunction target explicitArguments actualTypes bodyState.ExpectedType
                        |> Result.bind (fun application ->
                            let values =
                                List.zip application.ParameterTypes values
                                |> List.map (fun (expected, value) -> coerceCallableArgument expected value)

                            bindCallValues name application values))

                let bindCheckedCanonicalDisjoint receiver indices resultType =
                    match Map.tryFind DisjointIndexErrorType bodyAuthenticatedTypes with
                    | None -> Error(diagnostic "SEM206" bodyTree range "GetDisjointMut requires DisjointIndexError")
                    | Some errorType ->
                        bodyFindTypeDefinition errorType
                        |> Result.mapError List.head
                        |> Result.bind (function
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM206"
                                        bodyTree
                                        range
                                        "GetDisjointMut requires the authenticated DisjointIndexError"
                                )
                            | Some definition ->
                                match
                                    definition.Cases |> List.tryFind (fun case' -> case'.Name = "OutOfBounds"),
                                    definition.Cases |> List.tryFind (fun case' -> case'.Name = "Duplicate")
                                with
                                | Some outOfBounds, Some duplicate ->
                                    let failure =
                                        bindCallFailure "function 'GetDisjointMut'" (Some errorType)
                                        |> Result.map Option.get

                                    failure
                                    |> Result.map (fun failure ->
                                        { Kind =
                                            BoundMutableSpanGetDisjointMutChecked(
                                                receiver,
                                                indices,
                                                errorType,
                                                outOfBounds.CaseId,
                                                duplicate.CaseId,
                                                failure
                                            )
                                          Type = resultType
                                          Origin = range })
                                | _ ->
                                    Error(
                                        diagnostic
                                            "SEM206"
                                            bodyTree
                                            range
                                            "GetDisjointMut requires the canonical DisjointIndexError cases"
                                    ))

                let isCanonicalDisjointSource =
                    let canonicalKey =
                        Ffi.trustedFunctionKey
                            declarationState.RawFfiPackage
                            (declarationState.ModuleAt header.Syntax.Range)
                            header.Name

                    declarationState.ModuleAt header.Syntax.Range = "Std.Kernel"
                    && header.Name = "GetDisjointMut"
                    && canonicalKey = "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut"
                    && declarationState.CanonicalStdAuthority
                       |> Option.exists (
                           Ffi.authorizeCanonicalStd
                               declarationState.RawFfiPackage
                               (AuthenticatedTypeIdentity.stableKey DisjointIndexErrorType)
                       )

                let bindInterfaceCall
                    (boundReceiver: BoundExpression option)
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
                    bindArgumentsWithConstraints
                        boundReceiver
                        None
                        []
                        []
                        name
                        parameterNames
                        parameterRoles
                        parameterModes
                        parameterTypes
                        arguments
                    |> Result.bind (fun values ->
                        let failureType = inhabitedFailure failureType

                        bindCallFailure $"interface function '{name.Text}'" failureType
                        |> Result.map (fun failure ->
                            MemberBinding.interfaceCall
                                range
                                subjectType
                                interfaceId
                                interfaceArguments
                                functionId
                                resultType
                                failureType
                                failure
                                values))

                // A generic interface method selected without written method
                // arguments comes back unapplied: its template is the slot
                // contract with the slot's own method parameters and bounds.
                // Those parameters are solved from this call by the same local
                // inference an ordinary generic call uses, and the solved
                // arguments then select the slot application.
                let bindSelectedInterfaceCall
                    (boundReceiver: BoundExpression option)
                    (name: Token)
                    subjectType
                    (resolveSolved: TypeId list -> Result<MemberBinding.SelectedInterfaceMethod, Diagnostic>)
                    (argumentsFor: bool -> PassingMode list -> ExpressionSyntax list)
                    (
                        ((interfaceId,
                          interfaceArguments,
                          functionId,
                          hasReceiver,
                          parameterNames,
                          parameterRoles,
                          parameterModes,
                          parameterTypes,
                          resultType,
                          failureType): MemberBinding.SelectedInterfaceMethod),
                        (target: FunctionHeader)
                    ) =
                    let receiver = if hasReceiver then boundReceiver else None
                    let arguments = argumentsFor hasReceiver parameterModes

                    if target.GenericParameters.IsEmpty || functionId <> target.FunctionId then
                        bindInterfaceCall
                            receiver
                            name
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
                    else
                        let omitted = List.replicate target.GenericParameters.Length None
                        let expectedResult = bodyState.ExpectedType
                        let previous = bodyState.InferenceTypes

                        bodyState.InferenceTypes <-
                            Set.difference (ExpressionInference.inferenceTypes target) rigidInferenceTypes

                        let values =
                            bindArgumentsWithConstraints
                                receiver
                                (Some(target, omitted, expectedResult))
                                target.Constraints
                                (headerParameterOrigins target)
                                name
                                parameterNames
                                parameterRoles
                                parameterModes
                                parameterTypes
                                arguments

                        bodyState.InferenceTypes <- previous

                        values
                        |> Result.bind (fun values ->
                            let genericIds = ExpressionInference.inferenceTypes target

                            let actualTypes =
                                ExpressionInference.actualArgumentTypes target values
                                |> List.filter (fun (index, _) ->
                                    target.ParameterRoles[index] <> StorageDestination
                                    || bodyContainsInferenceType genericIds target.ParameterTypes[index])

                            bodyInferFunctionArguments target omitted omitted actualTypes expectedResult
                            |> Result.bind (ExpressionInference.completeArguments bodyTree target)
                            |> Result.bind resolveSolved
                            |> Result.bind
                                (fun
                                    (interfaceId,
                                     interfaceArguments,
                                     functionId,
                                     _,
                                     _,
                                     _,
                                     _,
                                     solvedTypes,
                                     resultType,
                                     failureType) ->
                                    let values =
                                        List.zip solvedTypes values
                                        |> List.map (fun (expected, value) -> coerceCallableArgument expected value)

                                    let failureType = inhabitedFailure failureType

                                    bindCallFailure $"interface function '{name.Text}'" failureType
                                    |> Result.map (fun failure ->
                                        MemberBinding.interfaceCall
                                            range
                                            subjectType
                                            interfaceId
                                            interfaceArguments
                                            functionId
                                            resultType
                                            failureType
                                            failure
                                            values)))

                // `u64.From(value)` whose source is not a concrete integer can
                // only mean the in-scope bound `requires u64: From[T]` (or
                // TryFrom). Such a call binds through that bound's slot before
                // the scalar conversion intrinsic is considered; the intrinsic
                // stays the route for concrete integer sources. Slot selection
                // is the ordinary constrained one, so two such bounds on one
                // scalar are ambiguous like any two bounded candidates.
                let hasBoundScalarConversion protocol targetType sourceType =
                    not (NumericBinding.isInteger builtins sourceType)
                    && (Map.tryFind protocol authenticatedProtocols
                        |> Option.exists (fun interfaceId ->
                            MemberBinding.constraintProvesConversion
                                header.Constraints
                                interfaceId
                                sourceType
                                targetType))

                let bindBoundScalarConversion targetType (methodName: Token) argument =
                    let resolve =
                        bodyResolveInterfaceSlot (BodyState.constantScope bodyState) None targetType methodName

                    resolve MemberBinding.InferMethodArguments
                    |> Result.bind (
                        bindSelectedInterfaceCall
                            None
                            methodName
                            targetType
                            (MemberBinding.SolvedMethodArguments >> resolve >> Result.map fst)
                            (fun _ _ -> [ argument ])
                    )

                let isListTargetAnnotation (item: BracketItemSyntax) =
                    match item.Tokens with
                    | first :: _ when first.Kind = Identifier && first.Text = "List" ->
                        TypeSyntaxBinding.labeledGenericArgument item.Tokens |> Option.isNone
                    | _ -> false

                // Collect already returns List[Item]. A positional List[_] / List
                // argument is the documented target annotation, not Error.
                let stripListTargetAnnotations resultType arguments =
                    match tryDefinition resultType with
                    | Some { Kind = ListType _ } -> arguments |> List.filter (isListTargetAnnotation >> not)
                    | _ -> arguments

                let bindGenericAdapterCall
                    (boundReceiver: BoundExpression option)
                    (receiverType: TypeId)
                    receiverSyntax
                    methodName
                    (methodArguments: BracketItemSyntax list option)
                    arguments
                    =
                    DeclarationCompletion.findInterfaceDefaultHeader
                        declarationState
                        bindInitializer
                        header.Constraints
                        receiverType
                        methodName
                    |> Result.bind (function
                        | None -> Ok None
                        | Some(target, methodParameters) ->
                            let typeArguments =
                                stripListTargetAnnotations target.ResultType (methodArguments |> Option.defaultValue [])

                            let sourceParameters = List.indexed methodParameters

                            DeclarationCompletion.resolvePartialParameterArgumentsWithConstraints
                                declarationState
                                bindInitializer
                                header.Constraints
                                (BodyState.constantScope bodyState)
                                substitution
                                methodName
                                sourceParameters
                                sourceParameters.Length
                                typeArguments
                            |> Result.bind (fun methodExplicit ->
                                let explicitArguments =
                                    DeclarationCompletion.defaultOwnerArguments
                                        declarationState
                                        target
                                        methodParameters
                                        receiverType
                                        methodExplicit

                                let receiverSyntax =
                                    match target.ParameterModes with
                                    | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                    | _ -> receiverSyntax

                                bindInferredCall
                                    boundReceiver
                                    methodName
                                    target
                                    explicitArguments
                                    (if typeArguments.IsEmpty then None else Some range)
                                    (receiverSyntax :: arguments)
                                |> Result.map Some))

                // A member no candidate provides on another package's type is one that package does
                // not export (SEM363 across packages, as within a package): name the member, its
                // type and its package.
                // The package of another package's type, or of the template of an application of
                // one (whether the dependency or this package instantiates it).
                let importedOwnerPackage typeId =
                    let imports = declarationState.Imports

                    match
                        (DeclarationIndex.applicationsById declarationState.SourceApplications).TryGetValue typeId
                    with
                    | true, { Template = DeclaredTemplate template } -> template
                    | _ -> typeId
                    |> fun owner -> Map.tryFind owner imports.DeclarationKeys.TypePackages

                let importedMemberProblem receiverType (methodName: Token) (problem: Diagnostic) =
                    // No member (receiver calls) and no case (static calls) of the name.
                    let remapped = set [ "SEM105"; "SEM056" ]

                    match importedOwnerPackage receiverType with
                    | Some package when problem.Range = Some methodName.Range && remapped.Contains problem.Id ->
                        diagnostic
                            "SEM363"
                            bodyTree
                            methodName.Range
                            $"package '{package}' exports no member '{methodName.Text}' of '{describeType receiverType}'; another package's type offers only its exported members"
                    | _ -> problem

                // On another package's type with cases, a name that is no case may equally be a
                // member that package does not export: the importer sees neither, because private
                // members are not contract. The unknown case (SEM056) says so in a note naming the
                // package (decision MR7).
                let importedCaseProblem typeId (caseName: Token) (problem: Diagnostic) =
                    match importedOwnerPackage typeId with
                    | Some package when problem.Id = "SEM056" && problem.Range = Some caseName.Range ->
                        { problem with
                            Notes = problem.Notes @ [ $"or a member that package '{package}' does not export" ] }
                    | _ -> problem

                // A receiverless member of a concrete type that its interface default fulfils
                // (`Type.M(...)`) binds through the interface slot, like `T.M(...)` on a bound.
                let bindStaticInterfaceSlot subjectType (name: Token) arguments =
                    let resolve =
                        bodyResolveInterfaceSlot (BodyState.constantScope bodyState) None subjectType name

                    resolve MemberBinding.InferMethodArguments
                    |> Result.bind (
                        bindSelectedInterfaceCall
                            None
                            name
                            subjectType
                            (MemberBinding.SolvedMethodArguments >> resolve >> Result.map fst)
                            (fun _ _ -> arguments)
                    )

                let bindInterfaceReceiverCall
                    (boundReceiver: BoundExpression option)
                    (receiverType: TypeId)
                    receiverSyntax
                    methodName
                    (methodArguments: BracketItemSyntax list option)
                    arguments
                    =
                    bindGenericAdapterCall
                        boundReceiver
                        receiverType
                        receiverSyntax
                        methodName
                        methodArguments
                        arguments
                    |> Result.bind (function
                        | Some expression -> Ok expression
                        | None ->
                            let resolve =
                                bodyResolveInterfaceSlot
                                    (BodyState.constantScope bodyState)
                                    None
                                    receiverType
                                    methodName

                            resolve (
                                match methodArguments with
                                | Some syntax -> MemberBinding.SyntaxMethodArguments syntax
                                | None -> MemberBinding.InferMethodArguments
                            )
                            |> Result.bind (
                                bindSelectedInterfaceCall
                                    boundReceiver
                                    methodName
                                    receiverType
                                    (MemberBinding.SolvedMethodArguments >> resolve >> Result.map fst)
                                    (fun hasReceiver modes ->
                                        MemberBinding.interfaceReceiverArguments
                                            range
                                            hasReceiver
                                            modes
                                            receiverSyntax
                                            arguments)
                            )
                            |> Result.mapError (importedMemberProblem receiverType methodName))

                let tryBindCompilerKnownReceiverMethod
                    (methodName: Token)
                    (arguments: ExpressionSyntax list)
                    (receiver: BoundExpression)
                    =
                    let floatNamed () =
                        match FloatOperation.receiverOperation methodName.Text with
                        | Some(operation, arity) when NumericBinding.isFloat builtins receiver.Type ->
                            if arguments.Length <> arity then
                                Some(
                                    Error(
                                        diagnostic
                                            "SEM018"
                                            bodyTree
                                            range
                                            $"function '{methodName.Text}' expects {arity} arguments"
                                    )
                                )
                            else
                                arguments
                                |> List.fold
                                    (fun state syntax ->
                                        state
                                        |> Result.bind (fun values ->
                                            bindExpected receiver.Type bindExpression syntax
                                            |> Result.bind (fun argument ->
                                                if argument.Type = receiver.Type then
                                                    Ok(argument :: values)
                                                else
                                                    Error(
                                                        diagnostic
                                                            "SEM019"
                                                            bodyTree
                                                            argument.Origin
                                                            "float operation argument has the wrong type"
                                                    ))))
                                    (Ok [])
                                |> Result.map (fun arguments ->
                                    { Kind = BoundFloatOperation(operation, receiver :: List.rev arguments)
                                      Type =
                                        (if operation = FloatToBits then
                                             FloatOperation.bitsType builtins receiver.Type
                                         else
                                             receiver.Type)
                                      Origin = range })
                                |> Some
                        | _ -> None

                    let integerNamed () =
                        match FiniteScalarBinding.integerNamed methodName.Text with
                        | Some operation when NumericBinding.isInteger builtins receiver.Type ->
                            let signed = IntegerConversion.admitted builtins receiver.Type |> Option.exists snd

                            let bytesType =
                                NumericBinding.integerWidth builtins receiver.Type
                                |> Option.map (fun bits ->
                                    bodyRequestFixedArray builtins.U8 (KnownExtent(uint64 (bits / 8))))

                            let optionType = bodyRequestAuthenticatedApplication OptionType receiver.Type

                            match
                                FiniteScalarBinding.integerNamedResult
                                    builtins
                                    optionType
                                    bytesType
                                    receiver.Type
                                    signed
                                    operation
                            with
                            | None ->
                                Some(
                                    Error(
                                        diagnostic
                                            "SEM039"
                                            bodyTree
                                            methodName.Range
                                            $"type has no function '{methodName.Text}'"
                                    )
                                )
                            | Some resultType when FiniteScalarBinding.integerNamedUnary operation ->
                                if arguments.IsEmpty then
                                    Some(
                                        Ok
                                            { Kind = BoundIntegerNamed(operation, [ receiver ])
                                              Type = resultType
                                              Origin = range }
                                    )
                                else
                                    Some(
                                        Error(
                                            diagnostic
                                                "SEM018"
                                                bodyTree
                                                range
                                                $"function '{methodName.Text}' expects no arguments"
                                        )
                                    )
                            | Some resultType ->
                                match arguments with
                                | [ argument ] ->
                                    let expected =
                                        match operation with
                                        | IntegerRotateLeft
                                        | IntegerRotateRight
                                        | IntegerCheckedShl -> builtins.U32
                                        | _ -> receiver.Type

                                    Some(
                                        bindExpected expected bindExpression argument
                                        |> Result.map (fun argument ->
                                            { Kind = BoundIntegerNamed(operation, [ receiver; argument ])
                                              Type = resultType
                                              Origin = range })
                                    )
                                | _ ->
                                    Some(
                                        Error(
                                            diagnostic
                                                "SEM018"
                                                bodyTree
                                                range
                                                $"function '{methodName.Text}' expects one argument"
                                        )
                                    )
                        | _ -> None

                    let flagsMember () =
                        match tryDefinition receiver.Type, methodName.Text, arguments with
                        | Some { Kind = FlagsEnumType
                                 FiniteScalar = Some facts },
                          "Bits",
                          [] ->
                            Some(
                                NumericBinding.convertWithFacts
                                    builtins
                                    bodyTree
                                    range
                                    ExactIntegerConversion
                                    facts.IntegerType
                                    receiver
                                    (Some facts)
                                    false
                                    None
                            )
                        | Some { Kind = FlagsEnumType
                                 FiniteScalar = Some facts },
                          "IsEmpty",
                          [] ->
                            Some(
                                NumericBinding.convertWithFacts
                                    builtins
                                    bodyTree
                                    range
                                    ExactIntegerConversion
                                    facts.IntegerType
                                    receiver
                                    (Some facts)
                                    false
                                    None
                                |> Result.map (fun bits ->
                                    { Kind =
                                        BoundBinary(
                                            bits,
                                            BoundEqual,
                                            FiniteScalarBinding.bitsConstant builtins range facts 0UL
                                        )
                                      Type = builtins.Bool
                                      Origin = range })
                            )
                        | Some { Kind = FlagsEnumType
                                 FiniteScalar = Some _ },
                          "Has",
                          [ mask ] ->
                            Some(
                                bindExpected receiver.Type bindExpression mask
                                |> Result.map (fun mask ->
                                    let bits =
                                        { Kind = BoundBinary(receiver, BoundBitAnd, mask)
                                          Type = receiver.Type
                                          Origin = range }

                                    { Kind = BoundBinary(bits, BoundEqual, mask)
                                      Type = builtins.Bool
                                      Origin = range })
                            )
                        | Some { Kind = FlagsEnumType }, "Bits", _
                        | Some { Kind = FlagsEnumType }, "IsEmpty", _ ->
                            Some(
                                Error(
                                    diagnostic
                                        "SEM018"
                                        bodyTree
                                        range
                                        $"function '{methodName.Text}' expects no arguments"
                                )
                            )
                        | Some { Kind = FlagsEnumType }, "Has", _ ->
                            Some(Error(diagnostic "SEM018" bodyTree range "function 'Has' expects one argument"))
                        | _ -> None

                    let hashMix () =
                        match isHashState receiver.Type, methodName.Text, arguments with
                        | true, "Mix", [ argument ] ->
                            Some(
                                bindExpected builtins.U32 bindExpression argument
                                |> Result.map (fun bits ->
                                    { Kind = BoundIntegerNamed(IntegerHashMix, [ receiver; bits ])
                                      Type = receiver.Type
                                      Origin = range })
                            )
                        | true, "Mix", _ ->
                            Some(Error(diagnostic "SEM018" bodyTree range "function 'Mix' expects one argument"))
                        | _ -> None

                    let stringMember () =
                        if receiver.Type <> builtins.StringView then
                            None
                        else
                            match methodName.Text, arguments with
                            | "ByteLength", [] ->
                                Some(
                                    Ok
                                        { Kind = BoundUnary(BoundStringByteCount, receiver)
                                          Type = builtins.USize
                                          Origin = range }
                                )
                            | "AsBytes", [] ->
                                Some(
                                    Ok
                                        { Kind = BoundUnary(BoundStringAsBytes, receiver)
                                          Type = bodyRequestBuiltinApplication BuiltinSpan builtins.U8
                                          Origin = range }
                                )
                            | "GetByteChecked", [ index ] ->
                                Some(
                                    match bodyRequestAuthenticatedApplication OptionType builtins.U8 with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM206"
                                                bodyTree
                                                range
                                                "StringView.GetByteChecked requires Option[T]"
                                        )
                                    | Some resultType ->
                                        bindExpected builtins.USize bindExpression index
                                        |> Result.map (fun index ->
                                            { Kind = BoundBinary(receiver, BoundStringGetByteChecked, index)
                                              Type = resultType
                                              Origin = range })
                                )
                            | ("ByteLength" | "AsBytes"), _ ->
                                Some(
                                    Error(
                                        diagnostic
                                            "SEM018"
                                            bodyTree
                                            range
                                            $"function '{methodName.Text}' expects no arguments"
                                    )
                                )
                            | "GetByteChecked", _ ->
                                Some(
                                    Error(
                                        diagnostic
                                            "SEM018"
                                            bodyTree
                                            range
                                            "function 'GetByteChecked' expects one argument"
                                    )
                                )
                            | _ -> None

                    floatNamed ()
                    |> Option.orElseWith integerNamed
                    |> Option.orElseWith flagsMember
                    |> Option.orElseWith hashMix
                    |> Option.orElseWith stringMember

                // Compiler-known static members of an already resolved nominal type.
                // The caller consults declared owned functions first, so a user type
                // keeps its own static function of the same name; finite scalars
                // reserve these inherent names, so they cannot be user-declared there.
                let tryBindCompilerKnownStatic
                    (definition: SemanticTypeDefinition)
                    (methodName: Token)
                    (arguments: ExpressionSyntax list)
                    =
                    let single bind =
                        match arguments with
                        | [ argument ] -> bind argument
                        | _ ->
                            Error(
                                diagnostic "SEM018" bodyTree range $"function '{methodName.Text}' expects one argument"
                            )

                    match methodName.Text, definition with
                    | "Seed", _ when isHashState definition.TypeId ->
                        single (fun argument ->
                            bindExpected builtins.U32 bindExpression argument
                            |> Result.map (fun bits ->
                                { Kind = BoundIntegerNamed(IntegerHashSeed, [ bits ])
                                  Type = definition.TypeId
                                  Origin = range }))
                        |> Some
                    | "FromBitsTruncate",
                      { Kind = FlagsEnumType
                        FiniteScalar = Some facts } ->
                        single (fun argument ->
                            bindExpected facts.IntegerType bindExpression argument
                            |> Result.bind (fun value ->
                                NumericBinding.convertWithFacts
                                    builtins
                                    bodyTree
                                    range
                                    TruncatingIntegerConversion
                                    definition.TypeId
                                    value
                                    None
                                    true
                                    (Some facts)))
                        |> Some
                    | "TryFrom", { FiniteScalar = Some facts } when authenticatedProtocols.ContainsKey TryFromProtocol ->
                        bodyResolveNumericConversion TryFromProtocol facts.IntegerType definition.TypeId range
                        |> Result.bind (fun conversion -> bindCall None methodName conversion arguments)
                        |> Some
                    | "TryFrom", { FiniteScalar = Some _ } ->
                        Some(Error(diagnostic "SEM039" bodyTree methodName.Range "type has no function 'TryFrom'"))
                    | _ -> None

                let bindStorageCreate (name: Token) ownerType payloadType names modes types arguments =
                    bindArguments name names [ Ordinary; StorageDestination ] modes types arguments
                    |> Result.bind (fun values ->
                        bindCallFailure "function 'Create'" (Some builtins.AllocError)
                        |> Result.map (fun failure ->
                            StorageBinding.create range ownerType payloadType (Option.get failure) values))

                let bindBoxCreate name boxType payloadType arguments =
                    bindStorageCreate
                        name
                        boxType
                        payloadType
                        [ "value"; "storage" ]
                        [ Take; Look ]
                        [ payloadType; builtins.Allocator ]
                        arguments

                let bindDischargeInterfaceAddress
                    owner
                    (provider: BoundExpression)
                    payloadType
                    (target: FunctionHeader)
                    =
                    let selected =
                        target.ConformanceId
                        |> Option.bind (fun conformanceId ->
                            ConformanceDeclarations.drafts declarationState.ConformanceDeclarations
                            |> Seq.tryFind (fun conformance -> conformance.ConformanceId = conformanceId)
                            |> Option.bind (fun conformance ->
                                InterfaceBinding.drafts declarationState.InterfaceCompletions
                                |> Seq.tryFind (fun interface' ->
                                    interface'.InterfaceId = conformance.Interface.InterfaceId)
                                |> Option.bind (InterfaceBinding.nominalDischargeMethod builtins)
                                |> Option.map (fun method' -> conformance.Interface.InterfaceId, method'.FunctionId)))
                        |> Option.orElseWith (fun () ->
                            (target.ConformanceId
                             |> Option.bind (fun conformanceId ->
                                 ConformanceDeclarations.completed declarationState.ConformanceDeclarations
                                 |> Seq.tryFind (fun conformance -> conformance.ConformanceId = conformanceId)
                                 |> Option.bind (fun conformance ->
                                     conformance.MethodBindings
                                     |> List.tryFind (fun binding -> binding.Target = target.FunctionId)
                                     |> Option.map (fun binding -> conformance.InterfaceId, binding.Slot)))))
                        |> Option.orElseWith (fun () ->
                            importedConformances
                            |> List.tryFind (fun conformance ->
                                conformance.TargetTypeId = provider.Type
                                && conformance.InterfaceArguments = [ payloadType ]
                                && conformance.MethodBindings
                                   |> List.exists (fun binding -> binding.Target = target.FunctionId))
                            |> Option.bind (fun conformance ->
                                conformance.MethodBindings
                                |> List.tryFind (fun binding -> binding.Target = target.FunctionId)
                                |> Option.map (fun binding -> conformance.InterfaceId, binding.Slot)))

                    match selected with
                    | Some(interfaceId, target) ->
                        Ok
                            { Kind = BoundInterfaceMethodAddress(provider.Type, interfaceId, target, [ payloadType ])
                              Type = builtins.USize
                              Origin = range }
                    | None -> Error(StorageBinding.dischargeProviderError bodyTree range owner)

                let bindGenericDischargeInterfaceAddress owner (provider: BoundExpression) payloadType =
                    let methodName =
                        { Kind = Identifier
                          Text = "Discharge"
                          Range = range }

                    resolveInterfaceMethod
                        Map.empty
                        (Some DischargeProtocol)
                        provider.Type
                        methodName
                        MemberBinding.NoMethodArguments
                    |> Result.bind
                        (fun (interfaceId, arguments, target, hasReceiver, _, roles, modes, types, result, failure) ->
                            if
                                not hasReceiver
                                && roles = [ Ordinary ]
                                && modes = [ Take ]
                                && types = [ payloadType ]
                                && result = builtins.Unit
                                && failure.IsNone
                            then
                                Ok
                                    { Kind = BoundInterfaceMethodAddress(provider.Type, interfaceId, target, arguments)
                                      Type = builtins.USize
                                      Origin = range }
                            else
                                Error(StorageBinding.dischargeProviderError bodyTree range owner))

                let bindDischargeProvider owner payloadType providerSyntax =
                    match providerSyntax with
                    | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                        bindWithoutExpected bindExpression providerSyntax
                        |> Result.bind (fun provider ->
                            let targets =
                                bodyDischargeCandidates provider.Type payloadType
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
                                |> StorageBinding.dischargeTargets builtins.Unit payloadType

                            match targets with
                            | [ _ ] when tryDefinition provider.Type |> StorageBinding.statelessProvider ->
                                match bindDischargeInterfaceAddress owner provider payloadType targets.Head with
                                | Ok value -> Ok value
                                | Error _ -> bindGenericDischargeInterfaceAddress owner provider payloadType
                            | [] ->
                                // Generic terminals carry the provider as a
                                // constrained type parameter. Resolve the
                                // authenticated slot now; generic
                                // specialization later selects its concrete
                                // stateless implementation.
                                bindGenericDischargeInterfaceAddress owner provider payloadType
                            | _ -> Error(StorageBinding.dischargeProviderError bodyTree range owner))
                    | _ ->
                        Error(
                            diagnostic
                                "SEM227"
                                bodyTree
                                (expressionRange providerSyntax)
                                $"{owner} discharge provider must be a lexical capability binding"
                        )

                let bindDischarge owner payloadType arguments =
                    match arguments with
                    | [] when not (payloadRequiresDischarge payloadType) ->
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

                        StorageBinding.selectDischarge bodyTree range owner candidates
                    | _ ->
                        Error(
                            diagnostic "SEM018" bodyTree range $"{owner} expects only discharge: for a resource payload"
                        )

                let bindListCreate name listType payloadType arguments =
                    let dischargeArguments, storageArguments =
                        StorageBinding.dischargeArguments arguments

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
                            StorageBinding.listCreate builtins.USize range discharge created))

                let bindOwnedArrayCreate name ownedArrayType payloadType arguments =
                    let dischargeArguments, arguments = StorageBinding.dischargeArguments arguments

                    match StorageBinding.ownedArrayInitializer arguments with
                    | None -> Error(diagnostic "SEM018" bodyTree range "OwnedArray.Create expects count and initialize")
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
                                    (StorageBinding.initializerCallback builtins.USize payloadType)
                                    [ initializer ]
                                |> Result.map (fun initialize ->
                                    StorageBinding.ownedArrayCreate builtins.USize range discharge initialize created)))

                match syntax with
                | ArmBlockExpression(statements, tail, range) ->
                    let before = localNames ()
                    let constants = BodyState.constantNames bodyState
                    let scope = BodyState.enterNestedScope bodyState
                    let firstProblem = bodyState.Errors.Count

                    try
                        let bound = bindStatementSequence bodyState.LoopOuterLocals.Length statements
                        let diverges = BoundFlow.sequenceDivergesWithFacts isNeverType bound

                        let value =
                            if diverges then
                                // An unreachable tail is still bound and checked, as unreachable
                                // statements are; the block's value is its divergence.
                                tail
                                |> Option.iter (fun tail ->
                                    match bindExpression tail with
                                    | Error problem -> bodyState.Errors.Add problem
                                    | Ok _ -> ())

                                Ok
                                    { Kind = BoundUnitConstant
                                      Type = builtins.Unit
                                      Origin = range }
                            else
                                match tail with
                                | Some tail ->
                                    bindExpression tail
                                    |> Result.bind (fun value ->
                                        if borrowedBound value then
                                            bindArmResult tail value
                                        else
                                            bindOrdinaryTransfer value.Type (Some value) tail)
                                | None ->
                                    Ok
                                        { Kind = BoundUnitConstant
                                          Type = builtins.Unit
                                          Origin = range }

                        value
                        |> Result.bind (fun tail ->
                            if bodyState.Errors.Count > firstProblem then
                                Error bodyState.Errors[firstProblem]
                            else
                                // Scope restoration removes names, not the provenance
                                // of aliases yielded through the block's result.
                                for KeyValue(name, binding) in bodyState.Locals do
                                    if not (before.Contains name) && binding.Borrowed then
                                        borrowedResultLocals.Add binding.Id |> ignore

                                Ok
                                    { Kind = BoundBlockValue(bound, tail)
                                      Type =
                                        if diverges then
                                            bodyState.ExpectedType
                                            |> Option.orElse (Map.tryFind NeverType authenticatedTypes)
                                            |> Option.defaultValue builtins.Unit
                                        else
                                            tail.Type
                                      Origin = range })
                    finally
                        BodyState.restoreConstants bodyState constants
                        BodyState.leaveNestedScope bodyState scope
                        restoreLocals before
                | IntegerExpression token ->
                    let typeId = bodyState.ExpectedType |> Option.defaultValue builtins.I32
                    NumericBinding.integerLiteral builtins bodyTree typeId token
                | FloatExpression token -> NumericBinding.floatLiteral builtins bodyTree bodyState.ExpectedType token
                | CharacterExpression token -> NumericBinding.characterLiteral builtins bodyTree token
                | StringExpression token ->
                    NumericBinding.stringLiteral builtins describeType bodyTree bodyState.ExpectedType token
                | InterpolationExpression(parts, _) ->
                    let product identity (values: BoundExpression list) origin =
                        let arity = (AuthenticatedTypeIdentity.shape identity).GenericParameters.Length

                        bodyRequestAuthenticatedGenericApplication
                            identity
                            (values |> List.take arity |> List.map _.Type)
                        |> Option.bind (fun typeId ->
                            tryDefinition typeId |> Option.map (fun definition -> typeId, definition))
                        |> function
                            | Some(typeId, definition) when definition.Fields.Length = values.Length ->
                                Ok
                                    { Kind =
                                        BoundProduct(typeId, List.zip (definition.Fields |> List.map _.FieldId) values)
                                      Type = typeId
                                      Origin = origin }
                            | Some(_, definition) ->
                                Error(
                                    diagnostic
                                        "SEM343"
                                        bodyTree
                                        origin
                                        $"canonical formatting type '{definition.Name}' has an invalid field shape"
                                )
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM343"
                                        bodyTree
                                        origin
                                        $"interpolation requires canonical formatting type '{AuthenticatedTypeIdentity.stableKey identity}'"
                                )

                    let capture (value: BoundExpression) =
                        match authenticatedProtocols |> Map.tryFind DisplayFormatProtocol with
                        | Some protocol when bodyDirectlyConforms value.Type protocol [] ->
                            mustDropTemporaryProblem value
                            |> Option.map Error
                            |> Option.defaultWith (fun () ->
                                let captured =
                                    if isCopy value.Type then
                                        value
                                    else
                                        { Kind = BoundUnary(BoundBorrowPlace, value)
                                          Type = bodyRequestBuiltinApplication BuiltinView value.Type
                                          Origin = value.Origin }

                                product FormatValueType [ captured ] value.Origin)
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM342"
                                    bodyTree
                                    value.Origin
                                    $"interpolation hole type '{describeType value.Type}' does not conform to DisplayFormat"
                            )

                    let rec passingMarker =
                        function
                        | PassingExpression _ -> true
                        | GroupedExpression(value, _) -> passingMarker value
                        | _ -> false

                    let bindPart =
                        function
                        | FormatText token ->
                            NumericBinding.stringLiteral
                                builtins
                                describeType
                                bodyTree
                                None
                                { token with
                                    Kind = String
                                    Text = "\"" + token.Text.Replace("{{", "{").Replace("}}", "}") + "\"" }
                            |> Result.bind capture
                        | FormatHole(value, _, origin) when passingMarker value ->
                            Error(
                                diagnostic
                                    "SEM121"
                                    bodyTree
                                    origin
                                    "interpolation holes observe values; a passing marker is not allowed"
                            )
                        | FormatHole(value, Some spec, _) ->
                            bindWithoutExpected bindExpression value
                            |> Result.bind (fun value ->
                                NumericBinding.formatSpecifier builtins value.Type bodyTree spec
                                |> Result.bind (fun (width, alignment, style, precision, radix) ->
                                    let constant typeId (bits: uint64) =
                                        { Kind = BoundUnsignedConstant bits
                                          Type = typeId
                                          Origin = spec.Range }

                                    product
                                        FormatSpecValueType
                                        [ value
                                          constant builtins.USize width
                                          constant builtins.U8 alignment
                                          constant builtins.U8 style
                                          constant builtins.USize precision
                                          constant builtins.U64 radix ]
                                        value.Origin))
                        | FormatHole(value, None, _) -> bindWithoutExpected bindExpression value |> Result.bind capture

                    let initial =
                        product
                            FormatValueType
                            [ { Kind = BoundStringConstant(ImmutableBytes.ofArray [||])
                                Type = builtins.StringView
                                Origin = range } ]
                            range

                    // Holes are evaluated left to right like call arguments, so the one
                    // ordering contract applies: an owned temporary lent inside a hole
                    // must follow every hole that can exit (SEM173).
                    parts
                    |> List.fold
                        (fun state part ->
                            state
                            |> Result.bind (fun bound -> bindPart part |> Result.map (fun next -> next :: bound)))
                        (Ok [])
                    |> Result.bind (fun reversed ->
                        let holes = List.rev reversed

                        if transferPrecedesExit holes then
                            Error(
                                diagnostic
                                    "SEM173"
                                    bodyTree
                                    range
                                    "an owned temporary lent in an interpolation hole must follow every hole that can exit"
                            )
                        else
                            holes
                            |> List.fold
                                (fun state next ->
                                    state
                                    |> Result.bind (fun prefix -> product FormatPairType [ prefix; next ] range))
                                initial)
                | BooleanExpression(token, value) -> NumericBinding.booleanLiteral builtins token value
                | RangeExpression(startSyntax, finishSyntax, inclusive, range) ->
                    let expectedPayload =
                        RangeBinding.endpointType
                            builtins
                            bodyAuthenticatedTypes
                            bodyApplications
                            tryDefinition
                            bodyState.ExpectedType
                        |> Option.orElseWith (fun () ->
                            bodyState.ExpectedType |> Option.filter (NumericBinding.isInteger builtins))

                    let bindPayload payload syntax =
                        bindExpected payload bindExpression syntax |> Result.map readCopyView

                    let start, finish =
                        match expectedPayload with
                        | Some payload -> bindPayload payload startSyntax, bindPayload payload finishSyntax
                        | None ->
                            match
                                NumericBinding.isIntegerSyntax startSyntax, NumericBinding.isIntegerSyntax finishSyntax
                            with
                            | true, false ->
                                let finish =
                                    bindWithoutExpected bindExpression finishSyntax |> Result.map readCopyView

                                match finish with
                                | Ok value ->
                                    match integerValueType value.Type with
                                    | Some typeId -> bindPayload typeId startSyntax, finish
                                    | None ->
                                        bindWithoutExpected bindExpression startSyntax |> Result.map readCopyView,
                                        finish
                                | _ -> bindWithoutExpected bindExpression startSyntax |> Result.map readCopyView, finish
                            | false, true ->
                                let start =
                                    bindWithoutExpected bindExpression startSyntax |> Result.map readCopyView

                                match start with
                                | Ok value ->
                                    match integerValueType value.Type with
                                    | Some typeId -> start, bindPayload typeId finishSyntax
                                    | None ->
                                        start,
                                        bindWithoutExpected bindExpression finishSyntax |> Result.map readCopyView
                                | _ -> start, bindWithoutExpected bindExpression finishSyntax |> Result.map readCopyView
                            | _ ->
                                let start =
                                    bindWithoutExpected bindExpression startSyntax |> Result.map readCopyView

                                match start with
                                | Ok value ->
                                    match integerValueType value.Type with
                                    | Some typeId when NumericBinding.isIntegerSyntax finishSyntax ->
                                        start, bindPayload typeId finishSyntax
                                    | _ ->
                                        start,
                                        bindWithoutExpected bindExpression finishSyntax |> Result.map readCopyView
                                | _ -> start, bindWithoutExpected bindExpression finishSyntax |> Result.map readCopyView

                    match start, finish with
                    | Ok start, Ok finish when
                        start.Type <> finish.Type
                        && NumericBinding.isInteger builtins start.Type
                        && NumericBinding.isInteger builtins finish.Type
                        ->
                        Error(
                            diagnostic "SEM345" bodyTree range "range endpoints must use the same admitted integer type"
                        )
                    | Ok start, Ok finish ->
                        let start, finish =
                            match integerValueType start.Type, integerValueType finish.Type with
                            | Some payload, Some finishPayload when payload = finishPayload ->
                                readCopyView start, readCopyView finish
                            | Some payload, None when NumericBinding.isIntegerSyntax finishSyntax ->
                                match bindPayload payload finishSyntax with
                                | Ok finish -> readCopyView start, finish
                                | Error _ -> start, finish
                            | None, Some payload when NumericBinding.isIntegerSyntax startSyntax ->
                                match bindPayload payload startSyntax with
                                | Ok start -> start, readCopyView finish
                                | Error _ -> start, finish
                            | _ -> start, finish

                        let start, finish =
                            if
                                start.Type = builtins.I32
                                && finish.Type = builtins.I32
                                && expectedPayload.IsNone
                            then
                                start, finish
                            elif
                                not (NumericBinding.isInteger builtins start.Type)
                                && NumericBinding.isIntegerSyntax startSyntax
                                && NumericBinding.isIntegerSyntax finishSyntax
                            then
                                match bindPayload builtins.I32 startSyntax, bindPayload builtins.I32 finishSyntax with
                                | Ok start, Ok finish -> start, finish
                                | _ -> start, finish
                            else
                                start, finish

                        completeRangeValue inclusive range start finish
                    | Error problem, _ -> Error problem
                    | _, Error problem -> Error problem
                | ClosureExpression _ ->
                    match bodyState.ExpectedType, bodyState.ExpectedType |> Option.bind tryDefinition with
                    | Some expected, Some { Kind = CallableType contract } ->
                        bindRepeatedCallback range (ClosureBinding.callableRequirements contract) [ syntax ]
                        |> Result.bind (fun callable ->
                            match callable.Kind with
                            | BoundClosedThunk(_, captures, _, _) when contract.Escaping && not captures.IsEmpty ->
                                Error(
                                    diagnostic
                                        "SEM299"
                                        bodyTree
                                        range
                                        "capturing closure cannot satisfy an escaping callable without explicit stable storage"
                                )
                            | BoundClosedThunk(functionId, _, resultType, failureType) ->
                                match
                                    closureEnvironmentProblem (describeType expected) contract.MustDrop functionId
                                with
                                | Some problem -> Error problem
                                | None ->
                                    Ok
                                        { callable with
                                            Type =
                                                bodyRequestCallableType
                                                    { contract with
                                                        ResultType = resultType
                                                        FailureType = failureType } }
                            | _ -> Ok callable)
                    | _ -> Error(diagnostic "SEM299" bodyTree range "closure requires an expected callable type")
                | AwaitExpression(operand, range) ->
                    if
                        (match ungroupPlace operand with
                         | TryExpression _ -> true
                         | _ -> false)
                    then
                        Error(diagnostic "SEM411" bodyTree range "await try is meaningless; write try await")
                    elif not bodyState.ActiveScratch.IsEmpty then
                        Error(
                            diagnostic "SEM330" bodyTree range "scratch region cannot remain active across suspension"
                        )
                    else
                        bindExpression operand
                        |> Result.map (fun value ->
                            recordSuspensionHolds range
                            recordCancellationEdge range

                            { Kind = BoundAwait(ExplicitAwait, value)
                              Type = value.Type
                              Origin = range })
                | CaseExpression(Some name, _) ->
                    match bodyState.ExpectedType with
                    | Some typeId -> bindEmptyCaseType typeId name
                    | None -> Error(diagnostic "SEM055" bodyTree range "case selection requires an expected sum type")
                | CallExpression(CaseExpression(Some name, _), arguments, _) ->
                    match bodyState.ExpectedType |> Option.bind tryDefinition with
                    | Some definition -> bindSumCase definition name arguments
                    | None -> Error(diagnostic "SEM055" bodyTree range "case selection requires an expected sum type")
                | CaseExpression(None, _) -> Error(diagnostic "SEM056" bodyTree range "case selection requires a name")
                | NameExpression token ->
                    match bodyState.Locals.TryGetValue token.Text with
                    | true, local when local.Available ->
                        let value =
                            { Kind = BoundLocal local.Id
                              Type = local.Type
                              Origin = token.Range }

                        Ok(fieldAliasUse local value)
                    | true, _ -> Error(BodyState.retiredUse bodyState bodyTree token)
                    | _ when BodyState.isPoisoned bodyState token.Text ->
                        Error(BodyState.poisonedUse bodyState bodyTree token.Range token.Text)
                    | _ ->
                        match bodyState.ExpectedType |> Option.bind tryDefinition, bodyFindFunctionHeader token with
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
                                    actual = expected
                                    || bodyState.InferenceTypes.Contains expected
                                    // A set with an open member is solved by the set shape.
                                    || (match tryDefinition expected with
                                        | Some { Kind = FailureSetType members } ->
                                            members |> List.exists bodyState.InferenceTypes.Contains
                                        | _ -> false)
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
                                bodyRequestCallableType
                                    { contract with
                                        ParameterTypes = target.ParameterTypes
                                        ResultType = target.ResultType
                                        FailureType = target.FailureType }

                            ForeignExpressionBinding.unsafeCallable
                                bodyTree
                                token.Range
                                $"address of unsafe function '{token.Text}'"
                                header.Name
                                contract.UnsafeCallerObligation
                                bodyState.ActiveUnsafeReason
                            |> Result.map (fun operation ->
                                operation |> Option.iter bodyRecordUnsafeOperation

                                { Kind = BoundFunctionAddress target.FunctionId
                                  Type = callableType
                                  Origin = token.Range })
                        | Some { Kind = CallableType _ }, Ok(Some _) ->
                            Error(
                                diagnostic
                                    "SEM299"
                                    bodyTree
                                    token.Range
                                    $"function '{token.Text}' does not satisfy the callable type"
                            )
                        | Some { Kind = CallableType _ }, Ok None ->
                            Error(diagnostic "SEM299" bodyTree token.Range $"unknown callable '{token.Text}'")
                        | Some { Kind = CFunctionPointerType(convention, parameterTypes, resultType) }, Ok(Some target) when
                            ForeignExpressionBinding.cCallbackMatches convention parameterTypes resultType target
                            ->
                            bindUnsafeOperation token.Range ExternCallback (fun () ->
                                { Kind = BoundFunctionAddress target.FunctionId
                                  Type = bodyState.ExpectedType.Value
                                  Origin = token.Range })
                        | Some { Kind = CFunctionPointerType _ }, Ok(Some _) ->
                            Error(
                                diagnostic
                                    "SEM261"
                                    bodyTree
                                    token.Range
                                    $"function '{token.Text}' does not match the capture-free C callback type"
                            )
                        | Some { Kind = CFunctionPointerType _ }, Ok None ->
                            Error(
                                diagnostic
                                    "SEM261"
                                    bodyTree
                                    token.Range
                                    $"no visible capture-free C export '{token.Text}' matches the callback type"
                            )
                        // A function name its module cannot see was rejected by the scope at this
                        // position (SEM373, SEM364, ...); the use reports that problem once.
                        | _ ->
                            ModuleScope.reportedAt declarationState.Scope token.Range.Start
                            |> Option.defaultWith (fun () ->
                                diagnostic "SEM015" bodyTree token.Range $"unknown value '{token.Text}'")
                            |> Error
                | UnsafeExpression(reason, value, _) ->
                    match reason with
                    | None -> Error(diagnostic "SEM241" bodyTree range "unsafe requires a reason")
                    | Some reason ->
                        match ForeignExpressionBinding.unsafeReason bodyTree reason with
                        | Error problem -> Error problem
                        | Ok text ->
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
                | WithUpdateExpression(Take, operand, updates, _) ->
                    bindWithoutExpected bindExpression operand
                    |> Result.bind (fun value ->
                        match tryDefinition value.Type with
                        | PrivateDefinition range problem -> Error problem
                        | Some definition when definition.Sealed && not (bodyIsLocalType value.Type) ->
                            Error(diagnostic "SEM190" bodyTree range "sealed aggregate with-update is module-owned")
                        | Some { Kind = OpaqueType _ } when not (bodyIsLocalType value.Type) ->
                            Error(diagnostic "SEM176" bodyTree range "opaque aggregate with-update is module-owned")
                        | Some definition when
                            (match definition.Kind with
                             | StructType
                             | ViewStructType
                             | OpaqueType _ -> true
                             | _ -> false)
                            ->
                            let named =
                                updates
                                |> List.choose (fun (name, value) -> name |> Option.map (fun name -> name.Text, value))

                            let duplicate =
                                named |> List.groupBy fst |> List.tryFind (fun (_, values) -> values.Length > 1)

                            let unknown =
                                named
                                |> List.tryFind (fun (name, _) ->
                                    definition.Fields |> List.exists (fun field -> field.Name = name) |> not)

                            match duplicate, unknown with
                            | Some(name, _), _ -> Error(diagnostic "SEM034" bodyTree range $"duplicate field '{name}'")
                            | _, Some(name, _) ->
                                Error(
                                    diagnostic "SEM035" bodyTree range $"unknown field '{name}' on '{definition.Name}'"
                                )
                            | None, None ->
                                let updateMap = named |> Map.ofList

                                // Replacements bind and evaluate in source order (types.md).
                                let rank (field: SemanticField) =
                                    named
                                    |> List.tryFindIndex (fst >> (=) field.Name)
                                    |> Option.defaultValue named.Length

                                let boundReplacements =
                                    definition.Fields
                                    |> List.filter (fun field -> Map.containsKey field.Name updateMap)
                                    |> List.sortBy rank
                                    |> List.map (fun field ->
                                        field.Name, bindTransfer field.Type updateMap[field.Name])
                                    |> Map.ofList

                                definition.Fields
                                |> List.map (fun field ->
                                    match Map.tryFind field.Name boundReplacements with
                                    | Some bound -> field, bound
                                    | None ->
                                        field,
                                        Ok
                                            { Kind = BoundField(value, field.FieldId)
                                              Type = field.Type
                                              Origin = value.Origin })
                                |> ConstructionBinding.collectFields
                                |> Result.bind (fun values ->
                                    let copy = isCopy value.Type

                                    if copy then
                                        ConstructionBinding.completeProduct
                                            describeType
                                            bodyTree
                                            range
                                            value.Type
                                            (values |> List.sortBy (fst >> rank))
                                            (transferPrecedesExit (values |> List.map snd))
                                    else
                                        match BindingModel.ungroupPlace operand with
                                        | NameExpression token when bodyState.Locals.ContainsKey token.Text ->
                                            let local = bodyState.Locals[token.Text]

                                            let replaced (field: SemanticField) = Map.containsKey field.Name updateMap

                                            let transfer () =
                                                StorageBinding.transferOwner
                                                    bodyTree
                                                    bodyState
                                                    token
                                                    range
                                                    value
                                                    local

                                            if not (values |> List.exists (fst >> replaced)) then
                                                Error(
                                                    diagnostic
                                                        "SEM118"
                                                        bodyTree
                                                        range
                                                        "aggregate with-update requires an unchanged source field"
                                                )
                                            elif ConstructionBinding.carriesWithUpdate isCopy replaced values then
                                                transfer ()
                                                |> Result.map (fun transferred ->
                                                    ConstructionBinding.completeWithUpdate
                                                        range
                                                        isCopy
                                                        value
                                                        transferred
                                                        replaced
                                                        rank
                                                        values)
                                            else
                                                let newLocal () =
                                                    let created, next = SemanticContext.addLocal bodyState.Context
                                                    bodyState.Context <- next
                                                    created

                                                let pattern, late, complete =
                                                    ConstructionBinding.rebuildWithUpdate
                                                        range
                                                        isCopy
                                                        newLocal
                                                        value.Type
                                                        replaced
                                                        rank
                                                        values

                                                // Late replacements run after `p` is destructured.
                                                let lateReadsSource =
                                                    late
                                                    |> List.exists (
                                                        BoundFlow.applicationExpressionLocals
                                                        >> List.contains local.Id
                                                    )

                                                // The old value of a replaced field is retired at the
                                                // end of the rebuild arm, as an assignment retires it:
                                                // only a value that can be retired implicitly.
                                                let explicitlyDisposed =
                                                    values
                                                    |> List.tryFind (fun (field, _) ->
                                                        replaced field
                                                        && not (isCopy field.Type)
                                                        && not (canImplicitlyRetire field.Type))

                                                let problem =
                                                    match explicitlyDisposed with
                                                    | Some(field, replacement) ->
                                                        Some(
                                                            diagnostic
                                                                "SEM118"
                                                                bodyTree
                                                                replacement.Origin
                                                                $"with-update cannot replace field '{field.Name}': its old value needs an explicit disposition; destructure the owner with a match"
                                                        )
                                                    | None when lateReadsSource ->
                                                        Some(
                                                            diagnostic
                                                                "SEM118"
                                                                bodyTree
                                                                range
                                                                "a with-update replacement written after a non-Copy replacement cannot read the updated source; bind it before the update"
                                                        )
                                                    | None when transferPrecedesExit late ->
                                                        Some(
                                                            diagnostic
                                                                "SEM173"
                                                                bodyTree
                                                                range
                                                                "owning aggregate transfer must follow every operation that can exit"
                                                        )
                                                    | None when consumesCompleteOwner true value.Type pattern -> None
                                                    | None ->
                                                        Some(
                                                            diagnostic
                                                                "SEM118"
                                                                bodyTree
                                                                range
                                                                "with-update of an exact cleanup owner keeps an unchanged field, moves at most one non-Copy field and replaces only Copy fields"
                                                        )

                                                // The source is transferred first: its own transfer
                                                // error wins, and a rejected update still consumes it,
                                                // so the source is not also reported live (SEM170).
                                                transfer ()
                                                |> Result.bind (fun transferred ->
                                                    match problem with
                                                    | Some problem -> Error problem
                                                    | None -> Ok(complete transferred))
                                        | _ ->
                                            Error(
                                                diagnostic
                                                    "SEM118"
                                                    bodyTree
                                                    range
                                                    "aggregate with-update requires an owned local source"
                                            ))
                        | _ -> Error(diagnostic "SEM118" bodyTree range "invalid aggregate with-update"))
                | WithUpdateExpression _ ->
                    Error(diagnostic "SEM118" bodyTree range "aggregate with-update requires take")
                | PassingExpression _ ->
                    Error(diagnostic "SEM118" bodyTree range "change/take is only valid on a call argument")
                | LabeledExpression _ ->
                    Error(diagnostic "SEM141" bodyTree range "argument label is only valid in a call")
                | PanicExpression _ ->
                    validateMustDropExit false range
                    recordClosureTakeCandidates AtOperation range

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
                    if not bodyState.HandlingFailure then
                        bodyState.PropagationEdges <- bodyState.PropagationEdges + 1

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
                        | BoundLocal localId when not (isCopy value.Type) ->
                            FailureBinding.transferFailure bodyTree range bodyState localId value
                        | _ -> Ok value)
                    |> Result.bind (fun value ->
                        let successType =
                            bodyState.ExpectedType |> Option.defaultValue bodyState.BodyResultType

                        let failureLocal, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next

                        if bodyState.CaptureFailure then
                            Ok(FailureBinding.fail range successType failureLocal value value.Type BoundCapture)
                        else
                            validateMustDropExit true range

                            match bodyState.AmbientFailureType with
                            | None ->
                                Error(diagnostic "SEM128" bodyTree range "fail requires a function with 'fails E'")
                            | Some ambient ->
                                bodyResolveFailureConversion value.Type ambient range
                                |> Result.map (fun conversion ->
                                    FailureBinding.fail
                                        range
                                        successType
                                        failureLocal
                                        value
                                        ambient
                                        (BoundPropagate conversion)))
                | CatchExpression(operandSyntax, arms, _) ->
                    let outer = localNames ()
                    // Whether a `try` around this catch already marks its propagation (CAN001).
                    let marked = bodyState.PropagationAllowed

                    // The operand's success value and the handler arms are one result join
                    // (delayed integer defaulting). When the operand has no type of its own
                    // before defaulting, such as a call solved only from an integer literal,
                    // the catch's discovered type (its first concretely typed arm, the one
                    // discovery rule for catch) anchors the operand.
                    let joinAnchor =
                        match bodyState.ExpectedType with
                        | Some _ -> None
                        | None ->
                            let queries = discoveryQueries ()
                            let locals = discoveryLocals ()

                            let discover syntax =
                                ExpressionInference.discoverExpressionWithoutIntegerDefaults queries locals None syntax
                                |> Result.toOption
                                |> Option.flatten

                            match discover operandSyntax with
                            | Some _ -> None
                            | None -> discover syntax

                    let operand, failureStates =
                        match joinAnchor with
                        | Some anchor -> bindCaptured (bindExpected anchor bindExpression) operandSyntax
                        | None -> bindCaptured bindExpression operandSyntax

                    operand
                    |> Result.bind (fun (operand: BoundExpression) ->
                        match bodyCapturedFailure operand with
                        | None -> Error(diagnostic "SEM129" bodyTree range "catch requires a native failure edge")
                        | Some failureType when
                            isMustDrop failureType
                            && (arms
                                |> List.forall (fun arm ->
                                    match arm.Pattern with
                                    | WildcardPattern _ -> true
                                    | _ -> false))
                            ->
                            Error(diagnostic "SEM175" bodyTree range "catch cannot discard a resource-bearing failure")
                        | Some failureType ->
                            let errorLocal, next = SemanticContext.addLocal bodyState.Context
                            bodyState.Context <- next

                            let internalName, token =
                                BodyState.addCatchLocal bodyState range errorLocal failureType

                            let remainingCases =
                                match tryDefinition failureType with
                                | Some { Kind = FailureSetType members
                                         Cases = cases } ->
                                    let covered =
                                        arms
                                        |> List.collect (fun arm ->
                                            if arm.Condition.IsSome then
                                                []
                                            else
                                                match arm.Pattern with
                                                | WildcardPattern _
                                                | BindingPattern _ -> members
                                                | TypeAscribedPattern(_, _, annotation, _) ->
                                                    bodyResolveType
                                                        (BodyState.constantScope bodyState)
                                                        (Some annotation)
                                                    |> Result.toOption
                                                    |> Option.toList
                                                | _ -> [])
                                        |> Set.ofList

                                    cases |> List.filter (fun case -> not (covered.Contains case.Fields.Head.Type))
                                | _ -> []

                            let residualType =
                                match remainingCases with
                                | [] -> None
                                | cases ->
                                    Some(
                                        synchronize (fun () ->
                                            DeclarationCompletion.requestFailureSet
                                                declarationState
                                                (cases |> List.map (fun case -> case.Fields.Head.Type)))
                                    )

                            let arms =
                                arms
                                @ FailureBinding.forwardingMemberArms range token (isCopy >> not) remainingCases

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
                                                bodyTree
                                                range
                                                "captured failure edges have different ownership"
                                        )

                                BodyState.enterCatchHandler bodyState afterOperand firstUses failureStates

                            let bindHandler () =
                                match bodyState.ExpectedType with
                                | Some expected ->
                                    bindExpected
                                        expected
                                        bindExpression
                                        (MatchExpression(NameExpression token, arms, range))
                                | None when not (BoundFlow.expressionDivergesWithFacts isNeverType operand) ->
                                    bindExpected
                                        operand.Type
                                        bindExpression
                                        (MatchExpression(NameExpression token, arms, range))
                                | None -> bindExpression (MatchExpression(NameExpression token, arms, range))

                            let handler =
                                match residualType with
                                | None -> bindHandler ()
                                | Some residual ->
                                    if not bodyState.HandlingFailure then
                                        bodyState.PropagationEdges <- bodyState.PropagationEdges + 1

                                    FailureBinding.prepareCallFailure
                                        bodyTree
                                        range
                                        "partial catch"
                                        (Some residual)
                                        (bodyState.HandlingFailure || bodyState.PropagationAllowed)
                                        (bodyState.BodyIsCleanup || bodyState.InDeferActions)
                                        bodyState.CaptureFailure
                                        bodyState.AmbientFailureType
                                        (Map.tryFind NeverType authenticatedTypes)
                                    |> Result.bind (fun _ -> bindHandler ())

                            let afterHandler = availability outer

                            let handlerDiverges =
                                handler
                                |> Result.toOption
                                |> Option.exists (BoundFlow.expressionDivergesWithFacts isNeverType)

                            BodyState.removeLocal bodyState internalName

                            let inconsistentOwner =
                                not handlerDiverges
                                && (afterOperand
                                    |> Map.exists (fun name _ ->
                                        requiresConsistentOwnership bodyState.Locals[name]
                                        && afterOperand[name] <> afterHandler[name]))

                            BodyState.finishCatch
                                bodyState
                                bodyTree
                                range
                                afterOperand
                                afterOperandUses
                                afterHandler
                                handlerDiverges
                                inconsistentOwner

                            handler
                            |> Result.bind (fun handler ->
                                let operand = FailureBinding.catchOperand bodyState.ExpectedType operand handler

                                // A diverging handler never introduces a second Box owner.
                                // Create's success value keeps its provenance through fail-only catch.
                                match FailureBinding.catchType describeType bodyTree range operand handler with
                                | Error problem -> Error problem
                                | Ok() when isBox operand.Type && not handlerDiverges ->
                                    Error(
                                        diagnostic
                                            "SEM152"
                                            bodyTree
                                            range
                                            $"{storageName operand.Type}-valued catch requires owner provenance"
                                    )
                                | Ok() ->
                                    let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next

                                    FailureBinding.forwardingCatchFix
                                        bodyTree
                                        bodyState.AmbientFailureType
                                        header.Name
                                        marked
                                        operandSyntax
                                        range
                                        errorLocal
                                        failureType
                                        handler
                                    |> Option.iter bodyRecordCanonicalFix

                                    Ok(FailureBinding.catchValue range operand errorLocal handler resultLocal)))
                | AttemptExpression(operandSyntax, _) ->
                    let operand, failureStates =
                        match bodyState.ExpectedType |> Option.bind resultShape with
                        | Some(_, okField, _, _) ->
                            bindCaptured (bindExpected okField.Type bindExpression) operandSyntax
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
                                        bodyTree
                                        range
                                        "attempt success and failure have different ownership"
                                )

                        match bodyCapturedFailure operand with
                        | None -> Error(diagnostic "SEM131" bodyTree range "attempt requires a native failure edge")
                        | Some failureType when isMustDrop failureType ->
                            Error(diagnostic "SEM175" bodyTree range "attempt cannot hide a resource-bearing failure")
                        | Some failureType ->
                            bodyRequestAuthenticatedGenericApplication ResultType [ operand.Type; failureType ]
                            |> Option.bind (fun resultType ->
                                resultShape resultType
                                |> Option.map (fun (ok, _, error, _) -> resultType, ok.CaseId, error.CaseId))
                            |> function
                                | Some(resultType, okCase, errorCase) ->
                                    let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next
                                    let errorLocal, next = SemanticContext.addLocal bodyState.Context
                                    bodyState.Context <- next

                                    Ok(
                                        FailureBinding.attempt
                                            range
                                            resultType
                                            operand
                                            okCase
                                            errorCase
                                            resultLocal
                                            errorLocal
                                    )
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM132"
                                            bodyTree
                                            range
                                            "attempt requires an ordinary Result[success,failure] union application"
                                    ))
                | TryExpression(operandSyntax, _) ->
                    match operandSyntax with
                    | PassingExpression(Take, _, _) ->
                        Error(diagnostic "SEM136" bodyTree range "try consumes Result data; remove 'take'")
                    | _ ->
                        let previousScope, previousEdges =
                            bodyState.PropagationAllowed, bodyState.PropagationEdges

                        bodyState.PropagationAllowed <- true
                        bodyState.PropagationEdges <- 0
                        let bound = bindExpression operandSyntax
                        let hasNativeEdge = bodyState.PropagationEdges > 0
                        bodyState.PropagationAllowed <- previousScope
                        bodyState.PropagationEdges <- previousEdges

                        bound
                        |> Result.bind (fun operand ->
                            match hasNativeEdge, resultShape operand.Type with
                            | true, _ -> Ok operand
                            | false, None ->
                                bodyRecordCanonicalFix
                                    { Id = "CAN020"
                                      Range = TextRange.create range.Start "try".Length
                                      Applicability = MachineApplicable
                                      Replacement = ""
                                      Message = "try has no native failure edge or Result transition"
                                      Facts = [ "proof", "visible-contract-infallible" ] }

                                Ok operand
                            | false, Some(ok, okField, error, errorField) ->
                                let retirement =
                                    match operandSyntax with
                                    | NameExpression _ when isCopy operand.Type -> Ok()
                                    | NameExpression token ->
                                        FailureBinding.retireResult bodyTree bodyState parameters token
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
                                                        bodyTree
                                                        range
                                                        "try requires a function with 'fails E'"
                                                )
                                            | Some ambient ->
                                                bodyResolveFailureConversion errorField.Type ambient range
                                                |> Result.map (fun conversion ->
                                                    validateMustDropExit true range
                                                    BoundPropagate conversion)

                                    failure
                                    |> Result.map (fun failure ->
                                        let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                        bodyState.Context <- next

                                        FailureBinding.tryResult
                                            range
                                            operand
                                            ok
                                            okField
                                            error
                                            errorField
                                            resultLocal
                                            failure)))
                | UnaryExpression(Negate, operand, _) ->
                    let typeId = bodyState.ExpectedType |> Option.defaultValue builtins.I32

                    let minimumLiteral = NumericBinding.minimumLiteral builtins typeId operand

                    match minimumLiteral with
                    | Some constant ->
                        Ok
                            { Kind = constant
                              Type = typeId
                              Origin = range }
                    | None ->
                        bindExpression operand
                        |> Result.map readCopyView
                        |> Result.bind (NumericBinding.negate builtins bodyTree range)
                | UnaryExpression(BitNot, operand, _) ->
                    bindExpression operand
                    |> Result.map readCopyView
                    |> Result.bind (fun value ->
                        match NumericBinding.bitNot builtins bodyTree range value with
                        | Ok result -> Ok result
                        | Error problem ->
                            match tryDefinition value.Type with
                            | Some { Kind = FlagsEnumType
                                     FiniteScalar = Some _ } ->
                                Ok
                                    { Kind = BoundUnary(BoundBitNot, value)
                                      Type = value.Type
                                      Origin = range }
                            | _ -> Error problem)
                | GroupedExpression(inner, _) -> bindExpression inner
                | UnaryExpression(Not, _, _)
                | BinaryExpression(_, (And | Or), _, _) ->
                    let before = localNames ()
                    let bound = bindCondition syntax

                    bound
                    |> Result.iter (fun value -> retireMatchedOwners false value.Origin value (matchedOwners value))

                    restoreLocals before
                    bound
                | BinaryExpression _ -> invalidOp "nonlogical binary expression bypassed its binding dispatcher"
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ pointer ], _) when
                    methodName.Text = "FromRaw"
                    && (match tryBuiltinQualifier typeName with
                        | Some(BuiltinTypeIdentity.View | BuiltinTypeIdentity.MutView) -> true
                        | _ -> false)
                    ->
                    bindWithoutExpected bindExpression pointer
                    |> Result.bind (fun pointer ->
                        ForeignExpressionBinding.viewReconstruction
                            bodyTree
                            range
                            (tryBuiltinQualifier typeName |> Option.get)
                            (tryDefinition pointer.Type)
                        |> Result.bind (fun (mutableView, payload) ->
                            bindUnsafeReconstruction range (fun evidence ->
                                let resultType =
                                    bodyRequestBuiltinApplication
                                        (if mutableView then BuiltinMutView else BuiltinView)
                                        payload

                                ForeignExpressionBinding.viewFromRaw mutableView range evidence pointer resultType)))
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ pointer; count ], _) when
                    methodName.Text = "FromRaw"
                    && (match tryBuiltinQualifier typeName with
                        | Some(BuiltinTypeIdentity.Span | BuiltinTypeIdentity.MutableSpan) -> true
                        | _ -> false)
                    ->
                    bindWithoutExpected bindExpression pointer
                    |> Result.bind (fun pointer ->
                        bindExpected builtins.USize bindExpression count
                        |> Result.bind (fun count ->
                            ForeignExpressionBinding.spanReconstruction
                                bodyTree
                                range
                                (tryBuiltinQualifier typeName |> Option.get)
                                (tryDefinition pointer.Type)
                            |> Result.bind (fun (mutableSpan, payload) ->
                                bindUnsafeReconstruction range (fun evidence ->
                                    let resultType =
                                        bodyRequestBuiltinApplication
                                            (if mutableSpan then BuiltinMutableSpan else BuiltinSpan)
                                            payload

                                    ForeignExpressionBinding.spanFromRaw
                                        mutableSpan
                                        range
                                        evidence
                                        pointer
                                        count
                                        resultType))))
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    tryBuiltinQualifier typeName = Some BuiltinTypeIdentity.StringView
                    && methodName.Text = "FromTrustedUtf8"
                    ->
                    bindExpression argument
                    |> Result.bind (fun value ->
                        ForeignExpressionBinding.trustedUtf8 bodyTree range builtins.U8 (tryDefinition value.Type)
                        |> Result.bind (fun () ->
                            bindUnsafeOperation range TrustedIntrinsic (fun () ->
                                { Kind = BoundUnary(BoundSpanUtf8View, value)
                                  Type = builtins.StringView
                                  Origin = range })))
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    tryBuiltinQualifier typeName = Some BuiltinTypeIdentity.Rune
                    && methodName.Text = "FromTrustedScalar"
                    ->
                    // The caller vouches that the u32 is a Unicode scalar value; the
                    // checked route is the Kernel's Rune.TryFrom(u32).
                    bindExpected builtins.U32 bindExpression argument
                    |> Result.bind (fun value ->
                        if value.Type <> builtins.U32 then
                            Error(
                                diagnostic
                                    "SEM019"
                                    bodyTree
                                    value.Origin
                                    $"Rune.FromTrustedScalar argument has the wrong type: {typeMismatch builtins.U32 value.Type}"
                            )
                        else
                            Ok value)
                    |> Result.bind (fun value ->
                        bindUnsafeOperation range TrustedIntrinsic (fun () ->
                            { Kind = BoundUnary(BoundIntegerConvert TruncatingIntegerConversion, value)
                              Type = builtins.Rune
                              Origin = range }))
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    tryOrdinaryInteger typeName |> Option.isSome && methodName.Text = "Truncate"
                    ->
                    bindWithoutExpected bindExpression argument
                    |> Result.bind (fun value ->
                        let target = tryOrdinaryInteger typeName |> Option.get

                        let value =
                            match target = builtins.USize, tryDefinition value.Type with
                            | true, Some { Kind = ViewType payload } ->
                                NumericBinding.usizeView builtins payload (isCopy payload) value
                            | _ -> value

                        NumericBinding.convert builtins bodyTree range TruncatingIntegerConversion target value)
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    (tryBuiltinQualifier typeName
                     |> Option.map (BuiltinTypes.id builtins)
                     |> Option.exists (NumericBinding.isFloat builtins))
                    && (methodName.Text = "FromBits" || methodName.Text = "RoundFrom")
                    ->
                    let target = tryBuiltinQualifier typeName |> Option.get |> BuiltinTypes.id builtins

                    let bound =
                        if methodName.Text = "FromBits" then
                            bindExpected (FloatOperation.bitsType builtins target) bindExpression argument
                        else
                            bindWithoutExpected bindExpression argument

                    bound
                    |> Result.bind (fun value ->
                        let operation =
                            if methodName.Text = "FromBits" then
                                FloatFromBits
                            else
                                FloatConvert

                        if FloatOperation.valid builtins operation target [ value.Type ] then
                            Ok
                                { Kind = BoundFloatOperation(operation, [ value ])
                                  Type = target
                                  Origin = range }
                        else
                            Error(
                                diagnostic "SEM205" bodyTree range "float conversion has an incompatible source type"
                            ))
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    tryOrdinaryInteger typeName |> Option.isSome
                    && methodName.Text = "FromTrustedIntegral"
                    ->
                    let target = tryOrdinaryInteger typeName |> Option.get

                    bindWithoutExpected bindExpression argument
                    |> Result.bind (fun value ->
                        if NumericBinding.isFloat builtins value.Type then
                            bindUnsafeOperation range TrustedIntrinsic (fun () ->
                                { Kind = BoundFloatOperation(FloatIntegralConvert, [ value ])
                                  Type = target
                                  Origin = range })
                        else
                            Error(diagnostic "SEM205" bodyTree range "FromTrustedIntegral requires a float"))
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    tryOrdinaryInteger typeName |> Option.isSome
                    && (methodName.Text = "FromLittleEndianBytes"
                        || methodName.Text = "FromBigEndianBytes")
                    ->
                    let target = tryOrdinaryInteger typeName |> Option.get

                    match NumericBinding.integerWidth builtins target with
                    | None ->
                        Error(diagnostic "SEM039" bodyTree methodName.Range $"type has no function '{methodName.Text}'")
                    | Some bits ->
                        let bytesType = bodyRequestFixedArray builtins.U8 (KnownExtent(uint64 (bits / 8)))

                        let operation =
                            if methodName.Text = "FromLittleEndianBytes" then
                                IntegerFromLittleEndianBytes
                            else
                                IntegerFromBigEndianBytes

                        bindExpected bytesType bindExpression argument
                        |> Result.map (fun bytes ->
                            { Kind = BoundIntegerNamed(operation, [ bytes ])
                              Type = target
                              Origin = range })
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    tryConversionScalar typeName |> Option.isSome
                    && methodName.Text = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.From
                    ->
                    let targetType = tryConversionScalar typeName |> Option.get
                    let queries = discoveryQueries ()
                    let locals = discoveryLocals ()

                    ExpressionInference.discoverExpression queries locals None argument
                    |> Result.bind (function
                        | Some sourceType ->
                            match targetType = builtins.USize, tryDefinition sourceType with
                            | true, Some { Kind = ViewType payload } ->
                                bindExpression argument
                                |> Result.bind (fun value ->
                                    NumericBinding.usizeView builtins payload (isCopy payload) value
                                    |> NumericBinding.convert builtins bodyTree range ExactIntegerConversion targetType)
                            | _, Some { FiniteScalar = Some facts } when facts.IntegerType = targetType ->
                                let primitive bindOperand =
                                    bindOperand
                                    |> Result.bind (fun value ->
                                        NumericBinding.convertWithFacts
                                            builtins
                                            bodyTree
                                            range
                                            ExactIntegerConversion
                                            targetType
                                            value
                                            (Some facts)
                                            false
                                            None)

                                if not (authenticatedProtocols.ContainsKey FromProtocol) then
                                    primitive (bindExpected sourceType bindExpression argument)
                                else
                                    bodyResolveNumericConversion FromProtocol sourceType targetType range
                                    |> Result.bind (fun conversion ->
                                        if conversion.FunctionId = header.FunctionId then
                                            primitive (bindExpression argument)
                                        else
                                            bindCall None methodName conversion [ argument ])
                            | _ when hasBoundScalarConversion FromProtocol targetType sourceType ->
                                bindBoundScalarConversion targetType methodName argument
                            | _ when not (authenticatedProtocols.ContainsKey FromProtocol) ->
                                bindExpected sourceType bindExpression argument
                                |> Result.bind (
                                    NumericBinding.convert builtins bodyTree range ExactIntegerConversion targetType
                                )
                            | _ ->
                                bodyResolveNumericConversion FromProtocol sourceType targetType range
                                |> Result.bind (fun conversion ->
                                    // The selected conformance body spells public From; lower its
                                    // self-call once as the primitive instead of recursively dispatching.
                                    if conversion.FunctionId = header.FunctionId then
                                        bindExpression argument
                                        |> Result.bind (
                                            NumericBinding.convert
                                                builtins
                                                bodyTree
                                                range
                                                ExactIntegerConversion
                                                targetType
                                        )
                                    else
                                        bindCall None methodName conversion [ argument ])
                        | None ->
                            // Built-in storage projections such as Out.Take are
                            // typed by the value binder rather than source-only
                            // discovery. Their integer result is Copy, so the
                            // already-bound value can enter the selected exact
                            // conformance without a second evaluation.
                            bindExpression argument
                            |> Result.bind (fun value ->
                                if NumericBinding.isNumeric builtins value.Type then
                                    if not (authenticatedProtocols.ContainsKey FromProtocol) then
                                        NumericBinding.convert
                                            builtins
                                            bodyTree
                                            range
                                            ExactIntegerConversion
                                            targetType
                                            value
                                    else
                                        bodyResolveNumericConversion FromProtocol value.Type targetType range
                                        |> Result.bind (fun conversion ->
                                            // The selected conformance body spells public From; lower its
                                            // self-call once as the primitive instead of recursively dispatching.
                                            if conversion.FunctionId = header.FunctionId then
                                                NumericBinding.convert
                                                    builtins
                                                    bodyTree
                                                    range
                                                    ExactIntegerConversion
                                                    targetType
                                                    value
                                            else
                                                value
                                                |> ArgumentBinding.pass bodyState 0 Take false argument
                                                |> List.singleton
                                                |> bindCallValues methodName conversion)
                                else
                                    Error(diagnostic "SEM083" bodyTree range "From requires a concrete source type")))
                | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                    tryConversionScalar typeName |> Option.isSome && methodName.Text = "TryFrom"
                    ->
                    let targetType = tryConversionScalar typeName |> Option.get
                    let queries = discoveryQueries ()
                    let locals = discoveryLocals ()

                    let sourceType =
                        ExpressionInference.discoverExpression queries locals None argument
                        |> Result.map (
                            Option.orElseWith (fun () ->
                                if NumericBinding.isIntegerSyntax argument then
                                    Some builtins.I32
                                elif NumericBinding.isFloatSyntax argument then
                                    Some builtins.F64
                                else
                                    None)
                        )

                    sourceType
                    |> Result.bind (function
                        | Some sourceType when hasBoundScalarConversion TryFromProtocol targetType sourceType ->
                            bindBoundScalarConversion targetType methodName argument
                        | Some sourceType ->
                            bodyResolveNumericConversion TryFromProtocol sourceType targetType range
                            |> Result.bind (fun conversion -> bindCall None methodName conversion [ argument ])
                        | None -> Error(diagnostic "SEM083" bodyTree range "TryFrom requires a concrete source type"))
                | CallExpression(MemberExpression(MemberExpression(NameExpression namespaceName, Some typeName, _),
                                                  Some methodName,
                                                  _),
                                 [ argument ],
                                 _) when
                    (tryBuiltinQualifiedName namespaceName typeName
                     |> Option.bind (
                         BuiltinTypes.id builtins
                         >> (fun target ->
                             IntegerConversion.cBridgeSource builtins target
                             |> Option.orElseWith (fun () -> FloatOperation.cBridgeSource builtins target))
                     )
                     |> Option.isSome)
                    && methodName.Text = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.From
                    ->
                    // Each bridged C scalar has exactly one exact integer source, which also
                    // anchors an integer literal argument.
                    let target =
                        tryBuiltinQualifiedName namespaceName typeName
                        |> Option.get
                        |> BuiltinTypes.id builtins

                    let source =
                        IntegerConversion.cBridgeSource builtins target
                        |> Option.orElseWith (fun () -> FloatOperation.cBridgeSource builtins target)
                        |> Option.get

                    if not (authenticatedProtocols.ContainsKey FromProtocol) then
                        bindExpected source bindExpression argument
                        |> Result.bind (NumericBinding.convert builtins bodyTree range ExactIntegerConversion target)
                    else
                        bodyResolveNumericConversion FromProtocol source target range
                        |> Result.bind (fun conversion ->
                            // The selected conformance body spells public From; lower its
                            // self-call once as the primitive instead of recursively dispatching.
                            if conversion.FunctionId = header.FunctionId then
                                bindExpected source bindExpression argument
                                |> Result.bind (
                                    NumericBinding.convert builtins bodyTree range ExactIntegerConversion target
                                )
                            else
                                bindCall None methodName conversion [ argument ])
                | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                                 [],
                                 _) when localReceiverRoute receiverName methodName.Text [] ->
                    let local = bodyState.Locals[receiverName.Text]

                    // A consuming receiver member retires the local it names.
                    let transferReceiver receiver =
                        BodyState.transferAuthority bodyTree bodyState receiverName.Range local
                        |> Result.map (fun () -> BodyState.transferStorageLocal bodyState local range receiver)

                    let sharedMember =
                        tryDefinition local.Type
                        |> Option.bind (fun definition ->
                            StorageBinding.trySharedMember definition.Kind methodName.Text)

                    let definition = tryDefinition local.Type

                    let pointerUnary =
                        ForeignExpressionBinding.tryPointerUnary bodyTree range builtins.Bool definition methodName.Text

                    let storageUnary =
                        StorageBinding.tryLocalUnary builtins bodyTree range local.Mutable definition methodName.Text

                    let storageNext =
                        StorageBinding.tryLocalNext bodyTree range local.Mutable definition methodName.Text

                    let storageTransfer =
                        let deferredName =
                            if bodyState.DeferredLocals.Contains local.Id then
                                Some receiverName.Text
                            else
                                None

                        StorageBinding.tryLocalTransfer
                            builtins.Unit
                            bodyTree
                            range
                            deferredName
                            definition
                            methodName.Text

                    let arrayUnary =
                        PlaceBinding.tryFixedArrayUnary bodyTree range local.Mutable methodName.Text

                    // A Box local reaches storageTransfer first; only a view of a Box remains.
                    let boxIntoInnerProblem =
                        StorageBinding.boxIntoInnerProblem
                            bodyTree
                            range
                            tryDefinition
                            (definition |> Option.map _.Kind)
                            methodName.Text

                    match definition, methodName.Text with
                    | Some { Kind = MutViewType payload }, "Get" ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (bindMutViewMethod range methodName [] payload)
                    | _ when pointerUnary.IsSome ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            pointerUnary.Value
                            |> Result.bind (fun contract ->
                                bindUnsafeOperation range contract.Category (fun () ->
                                    if contract.RetiresLocal then
                                        BodyState.retireInitializationState local

                                    { Kind = BoundUnary(contract.Operation, receiver)
                                      Type = pointerUnaryType contract
                                      Origin = range })))
                    | None, _ when arrayUnary.IsSome && (bodyTryFixedArray local.Type |> Option.isSome) ->
                        arrayUnary.Value
                        |> Result.bind (fun contract ->
                            let array = bodyTryFixedArray local.Type |> Option.get

                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.map (fun receiver ->
                                let resultType =
                                    match contract.ResultTemplate with
                                    | Some template -> bodyRequestBuiltinApplication template array.ElementTypeId
                                    | None -> builtins.USize

                                { Kind = BoundUnary(contract.Operation, receiver)
                                  Type = resultType
                                  Origin = range }))
                    | None, "IntoIter" when
                        bodyTryFixedArray local.Type |> Option.isSome
                        && bodyState.DeferredLocals.Contains local.Id
                        ->
                        Error(
                            diagnostic
                                "SEM155"
                                bodyTree
                                range
                                $"binding '{receiverName.Text}' is required by an active defer"
                        )
                    | None, "IntoIter" when bodyTryFixedArray local.Type |> Option.isSome ->
                        let array = bodyTryFixedArray local.Type |> Option.get

                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindDischarge "fixed-array IntoIter" array.ElementTypeId []
                            |> Result.bind (fun discharge ->
                                let iteratorType = bodyRequestFixedArrayIterator array.ElementTypeId local.Type

                                (if isCopy local.Type then
                                     Ok receiver
                                 else
                                     transferReceiver receiver)
                                |> Result.map (fun receiver ->
                                    { Kind = BoundBinary(receiver, BoundFixedArrayIntoIter, discharge)
                                      Type = iteratorType
                                      Origin = range })))
                    | _, _ when sharedMember.IsSome ->
                        match sharedMember.Value with
                        | StorageBinding.ReadShared(operation, result) ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.map (fun receiver ->
                                let resultType =
                                    match result with
                                    | StorageBinding.ReceiverResult -> local.Type
                                    | StorageBinding.ExactResult typeId -> typeId
                                    | StorageBinding.AppliedResult(template, payload) ->
                                        bodyRequestBuiltinApplication template payload

                                { Kind = BoundUnary(operation, receiver)
                                  Type = resultType
                                  Origin = range })
                        | StorageBinding.UpgradeWeak payloadType ->
                            match
                                bodyRequestAuthenticatedApplication
                                    OptionType
                                    (bodyRequestBuiltinApplication BuiltinShared payloadType)
                            with
                            | Some resultType ->
                                bindWithoutExpected bindExpression receiverSyntax
                                |> Result.map (fun receiver ->
                                    { Kind = BoundUnary(BoundWeakUpgrade, receiver)
                                      Type = resultType
                                      Origin = range })
                            | None ->
                                Error(diagnostic "SEM206" bodyTree range "Weak.Upgrade requires Option[Shared[T]]")
                        | StorageBinding.ReleaseClaim operation ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind transferReceiver
                            |> Result.map (fun transferred ->
                                { Kind = BoundUnary(operation, transferred)
                                  Type = builtins.Unit
                                  Origin = range })
                    | _, _ when storageUnary.IsSome ->
                        storageUnary.Value
                        |> Result.bind (fun contract ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver ->
                                let complete () =
                                    let resultType =
                                        match contract.Result with
                                        | StorageBinding.ReceiverResult -> receiver.Type
                                        | StorageBinding.ExactResult typeId -> typeId
                                        | StorageBinding.AppliedResult(template, payload) ->
                                            bodyRequestBuiltinApplication template payload

                                    StorageBinding.localUnary range contract resultType receiver

                                if contract.RequiresUnsafe then
                                    bindUnsafeOperation range PointerReinterpret complete
                                else
                                    Ok(complete ())))
                    | _, _ when storageNext.IsSome ->
                        storageNext.Value
                        |> Result.bind (fun contract ->
                            let payload =
                                match contract.ViewTemplate with
                                | Some template -> bodyRequestBuiltinApplication template contract.Payload
                                | None -> contract.Payload

                            match bodyRequestAuthenticatedApplication OptionType payload with
                            | Some resultType ->
                                bindWithoutExpected bindExpression receiverSyntax
                                |> Result.map (StorageBinding.localNext range contract resultType)
                            | None -> Error(diagnostic "SEM206" bodyTree range contract.MissingOption))
                    | _, _ when storageTransfer.IsSome ->
                        storageTransfer.Value
                        |> Result.bind (fun contract ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver ->
                                let resultType =
                                    match contract.Result with
                                    | StorageBinding.ReceiverResult -> receiver.Type
                                    | StorageBinding.ExactResult typeId -> typeId
                                    | StorageBinding.AppliedResult(template, payload) ->
                                        bodyRequestBuiltinApplication template payload

                                (if contract.CheckCopy && isCopy local.Type then
                                     Ok receiver
                                 else
                                     transferReceiver receiver)
                                |> Result.map (fun receiver ->
                                    { Kind = BoundUnary(contract.Operation, receiver)
                                      Type = resultType
                                      Origin = range })))
                    | _, _ when boxIntoInnerProblem.IsSome -> Error boxIntoInnerProblem.Value
                    | Some { Kind = SmallListIteratorType _ }, "Next" when not local.Mutable ->
                        Error(diagnostic "SEM202" bodyTree range "SmallList iterator Next requires a mutable iterator")
                    | Some { Kind = SmallListIteratorType representation }, "Next" ->
                        let payloadType =
                            tryDefinition representation |> StorageBinding.smallListIteratorPayload


                        match bodyRequestAuthenticatedApplication OptionType payloadType with
                        | Some resultType ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.map (fun receiver ->
                                StorageBinding.smallListNext builtins.USize range resultType receiver)
                        | None -> Error(diagnostic "SEM206" bodyTree range "SmallList.Next requires Option[T]")
                    | Some { Kind = SmallListType(_, _, _) }, "IsEmpty" ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.map (StorageBinding.isEmpty builtins range BoundSmallListCount)
                    | _ when (bodyRangeShape local.Type).IsSome || (bodyRangeIterShape local.Type).IsSome ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (bindRangeMember range methodName [] receiverSyntax)
                    | _ when
                        (FloatOperation.receiverOperation methodName.Text |> Option.isSome
                         && NumericBinding.isFloat builtins local.Type)
                        || (FiniteScalarBinding.integerNamed methodName.Text |> Option.isSome
                            && NumericBinding.isInteger builtins local.Type)
                        || (match definition, methodName.Text with
                            | Some { Kind = FlagsEnumType }, ("IsEmpty" | "Bits") -> true
                            | _ -> false)
                        ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            tryBindCompilerKnownReceiverMethod methodName [] receiver
                            |> Option.defaultWith (fun () ->
                                Error(
                                    diagnostic
                                        "SEM039"
                                        bodyTree
                                        methodName.Range
                                        $"type has no function '{methodName.Text}'"
                                )))
                    | _ ->
                        match resolveOwned true local.Type methodName with
                        | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                            let receiver =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindInferredCall
                                None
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

                            bindCall None methodName target [ receiver ]
                        | Ok None -> bindInterfaceReceiverCall None local.Type receiverSyntax methodName None []
                        | Error problem -> Error problem
                | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                                 arguments,
                                 _) when localReceiverRoute receiverName methodName.Text arguments ->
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
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind = BoundBinary(receiver, BoundMutableSpanSplitAt, index)
                                  Type = resultType
                                  Origin = range }))

                    let bindDisjointFrom receiver payloadType indices =
                        bindWithoutExpected bindExpression indices
                        |> Result.bind (fun indices ->
                            match bodyTryFixedArray indices.Type with
                            | Some { ElementTypeId = indexType
                                     Length = length } when indexType = builtins.USize ->
                                let itemType = bodyRequestBuiltinApplication BuiltinMutView payloadType
                                let resultType = bodyRequestFixedArray itemType length

                                if isCanonicalDisjointSource then
                                    bindCheckedCanonicalDisjoint receiver indices resultType
                                else
                                    bindCanonicalDisjointSourceCall methodName receiver indices length
                            | Some _ -> Error(diagnostic "SEM014" bodyTree range "GetDisjointMut requires [usize; K]")
                            | None ->
                                Error(diagnostic "SEM014" bodyTree range "GetDisjointMut requires a fixed index array"))

                    // Outside Std.Kernel, GetDisjointMut is the Std function that takes
                    // `change span`: the span must be a mutable place (a `var`, a Change
                    // parameter or a field of one), as for every Change pass.
                    let bindDisjoint payloadType indices =
                        if
                            not isCanonicalDisjointSource
                            && not (PlaceBinding.mutableSyntax bodyState receiverSyntax)
                        then
                            Error(
                                diagnostic
                                    "SEM202"
                                    bodyTree
                                    range
                                    "GetDisjointMut changes its span: the receiver must be a mutable place"
                            )
                        else
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver -> bindDisjointFrom receiver payloadType indices)

                    let bindDisjointCollection payloadType conversion indices =
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            let spanType = bodyRequestBuiltinApplication BuiltinMutableSpan payloadType

                            let span =
                                { Kind = BoundUnary(conversion, receiver)
                                  Type = spanType
                                  Origin = range }

                            bindDisjointFrom span payloadType indices)

                    let definition = tryDefinition receiverType

                    let pointerBinary =
                        ForeignExpressionBinding.tryPointerBinary builtins receiverType definition methodName.Text

                    let checkedAccess =
                        StorageBinding.tryLocalCheckedAccess
                            bodyTree
                            range
                            (bodyState.Locals[receiverName.Text].Mutable
                             || (definition
                                 |> Option.exists (fun definition ->
                                     match definition.Kind with
                                     | MutableSpanType _ -> true
                                     | _ -> false)))
                            definition
                            methodName.Text
                            arguments

                    let arrayChecked =
                        PlaceBinding.tryLocalFixedArrayChecked
                            bodyTree
                            range
                            bodyState.Locals[receiverName.Text].Mutable
                            methodName.Text
                            arguments

                    let mutationProblem =
                        StorageBinding.mutationProblem
                            bodyTree
                            range
                            true
                            (bodyState.Locals[receiverName.Text].Mutable
                             || (definition
                                 |> Option.exists (fun definition ->
                                     match definition.Kind with
                                     | MutableSpanType _ -> true
                                     | _ -> false)))
                            definition
                            methodName.Text

                    match definition, methodName.Text, arguments with
                    | Some { Kind = MutViewType payload }, ("Get" | "Set" | "Replace"), _ ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (bindMutViewMethod range methodName arguments payload)
                    | _, _, _ when mutationProblem.IsSome -> Error mutationProblem.Value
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
                                    bodyTree
                                    methodName.Range
                                    $"type has no function '{methodName.Text}'"
                            )
                    | _, _, [ argument ] when pointerBinary.IsSome ->
                        let contract = pointerBinary.Value

                        bindExpected contract.ArgumentType bindExpression argument
                        |> Result.bind (fun argument ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver ->
                                bindUnsafeOperation range contract.Category (fun () ->
                                    ForeignExpressionBinding.pointerBinary range contract receiver argument)))
                    | None, _, _ when arrayChecked.IsSome && (bodyTryFixedArray receiverType |> Option.isSome) ->
                        arrayChecked.Value
                        |> Result.bind (fun (index, contract) ->
                            let array = bodyTryFixedArray receiverType |> Option.get

                            let viewType =
                                bodyRequestBuiltinApplication contract.ViewTemplate array.ElementTypeId

                            match bodyRequestAuthenticatedApplication OptionType viewType with
                            | Some resultType -> bindSpanAccess contract.Operation resultType index
                            | None -> Error(diagnostic "SEM206" bodyTree range contract.MissingOption))
                    | None, "GetDisjointMut", [ indices ] when bodyTryFixedArray receiverType |> Option.isSome ->
                        let payloadType = (bodyTryFixedArray receiverType).Value.ElementTypeId
                        bindDisjointCollection payloadType BoundFixedArrayAsMutableSpan indices
                    | _, _, _ when checkedAccess.IsSome ->
                        checkedAccess.Value
                        |> Result.bind (fun (indexSyntax, contract) ->
                            let viewType = bodyRequestBuiltinApplication contract.ViewTemplate contract.Payload

                            match bodyRequestAuthenticatedApplication OptionType viewType with
                            | None -> Error(diagnostic "SEM206" bodyTree range contract.MissingOption)
                            | Some resultType ->
                                bindWithoutExpected bindExpression receiverSyntax
                                |> Result.bind (fun receiver ->
                                    bindExpected builtins.USize bindExpression indexSyntax
                                    |> Result.map (fun index ->
                                        let convertedType =
                                            contract.ReceiverConversion
                                            |> Option.map (fun (_, template) ->
                                                bodyRequestBuiltinApplication template contract.Payload)

                                        StorageBinding.checkedAccess
                                            range
                                            contract
                                            resultType
                                            convertedType
                                            receiver
                                            index)))
                    | _, _, _ when (bodyRangeShape receiverType).IsSome || (bodyRangeIterShape receiverType).IsSome ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (bindRangeMember range methodName arguments receiverSyntax)
                    | Some { Kind = SpanType _ }, "Prefix", [ count ] ->
                        bindSpanAccess BoundSpanPrefix receiverType count
                    | Some { Kind = SpanType _ }, "Suffix", [ start ] ->
                        bindSpanAccess BoundSpanSuffix receiverType start
                    | Some { Kind = MutableSpanType _ }, "SplitAtMut", [ index ] ->
                        bindSpanSplit (bodyRequestTupleType [ receiverType; receiverType ]) index
                    | Some { Kind = MutableSpanType payloadType }, "GetDisjointMut", [ indices ] ->
                        bindDisjoint payloadType indices
                    | Some { Kind = MutableSpanType _ }, "GetDisjointMut", _ ->
                        Error(diagnostic "SEM018" bodyTree range "function 'GetDisjointMut' expects one argument")
                    | Some { Kind = ListType payloadType }, "GetDisjointMut", [ indices ] ->
                        bindDisjointCollection payloadType BoundListAsMutableSpan indices
                    | Some { Kind = OwnedArrayType payloadType }, "GetDisjointMut", [ indices ] ->
                        bindDisjointCollection payloadType BoundListAsMutableSpan indices
                    | Some { Kind = SmallListType(payloadType, _, _) }, "GetDisjointMut", [ indices ] ->
                        bindDisjointCollection payloadType BoundSmallListAsMutableSpan indices
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Remove", [ index ] ->
                        match bodyRequestAuthenticatedApplication OptionType payloadType with
                        | Some resultType ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(receiver, BoundSmallListRemove, index)
                                      Type = resultType
                                      Origin = range }))
                        | None -> Error(diagnostic "SEM206" bodyTree range "SmallList.Remove requires Option[T]")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Drain", _ ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver -> bindSmallListDrain range payloadType receiver arguments)
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Set", [ index; value ]
                    | Some { Kind = OwnedArrayType payloadType }, "Set", [ index; value ] ->
                        match
                            Map.tryFind BoundsErrorType bodyAuthenticatedTypes
                            |> Option.bind (bodyRequestRejectedApplication payloadType)
                        with
                        | None -> Error(diagnostic "SEM206" bodyTree range "Set requires Rejected[T,BoundsError]")
                        | Some(rejectedType, valueField, errorField) ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.bind (fun index ->
                                    bindArguments
                                        methodName
                                        [ "value" ]
                                        [ Ordinary ]
                                        [ Take ]
                                        [ payloadType ]
                                        [ value ]
                                    |> Result.bind (fun values ->
                                        let failure =
                                            bindCallFailure "function 'Set'" (Some rejectedType)
                                            |> Result.map Option.get

                                        failure
                                        |> Result.map (fun failure ->
                                            (StorageBinding.set
                                                payloadType
                                                range
                                                receiver
                                                index
                                                values.Head
                                                (rejectedType, valueField, errorField)
                                                failure)))))
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Add", [ value ] ->
                        match
                            Map.tryFind CapacityErrorType bodyAuthenticatedTypes
                            |> Option.bind (bodyRequestRejectedApplication payloadType)
                        with
                        | None ->
                            Error(diagnostic "SEM206" bodyTree range "SmallList.Add requires Rejected[T,CapacityError]")
                        | Some(rejectedType, valueField, errorField) ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    let failure =
                                        bindCallFailure "function 'Add'" (Some rejectedType) |> Result.map Option.get

                                    failure
                                    |> Result.map (fun failure ->
                                        (StorageBinding.add
                                            builtins.Unit
                                            range
                                            true
                                            receiver
                                            values.Head
                                            (rejectedType, valueField, errorField)
                                            (failure)))))
                    | Some { Kind = ListType payloadType }, "Add", [ value ] ->
                        match bodyRequestRejectedApplication payloadType builtins.AllocError with
                        | None -> Error(diagnostic "SEM206" bodyTree range "List.Add requires Rejected[T,AllocError]")
                        | Some(rejectedType, valueField, errorField) ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.bind (fun receiver ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    bindCallFailure "function 'Add'" (Some rejectedType)
                                    |> Result.map (fun failure ->
                                        StorageBinding.add
                                            builtins.Unit
                                            range
                                            false
                                            receiver
                                            values.Head
                                            (rejectedType, valueField, errorField)
                                            (Option.get failure))))
                    | Some { Kind = ListType payloadType }, "AddReserved", [ value ] ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.map (fun values ->
                                { Kind = BoundBinary(receiver, BoundListAddReserved, values.Head)
                                  Type = builtins.Unit
                                  Origin = range }))
                    | Some { Kind = ListType _ }, "Reserve", [ additional ] ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression additional
                            |> Result.bind (fun additional ->
                                bindCallFailure "function 'Reserve'" (Some builtins.AllocError)
                                |> Result.map (fun failure ->
                                    StorageBinding.reserve
                                        builtins.Unit
                                        range
                                        receiver
                                        additional
                                        (Option.get failure))))
                    | Some _, "Join", [] ->
                        resolveOwned true receiverType methodName
                        |> Result.bind (function
                            | Some target when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                                bindWithoutExpected bindExpression (PassingExpression(Take, receiverSyntax, range))
                                |> Result.map (ConcurrencyBinding.retainedFinish range target)
                            | Some target ->
                                let receiver =
                                    match target.ParameterModes with
                                    | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                    | _ -> receiverSyntax

                                bindCall None methodName target [ receiver ]
                            | None ->
                                Error(diagnostic "SEM039" bodyTree range "missing trusted ThreadHandle.Join surface"))
                    | Some _, "Spawn", _ when
                        (bodyResolveOwnedFunction true receiverType methodName
                         |> Result.toOption
                         |> Option.flatten
                         |> Option.exists (fun target ->
                             target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                             || target.ConcurrencyPrimitive = Some StructuredChildStart))
                        && not bodyState.Locals[receiverName.Text].Mutable
                        ->
                        Error(diagnostic "SEM202" bodyTree range "Scope.Spawn requires a mutable scope")
                    | Some _, "Spawn", _ when
                        bodyResolveOwnedFunction true receiverType methodName
                        |> Result.toOption
                        |> Option.flatten
                        |> Option.exists (fun target ->
                            target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                            || target.ConcurrencyPrimitive = Some StructuredChildStart)
                        ->
                        let structured =
                            match bodyResolveOwnedFunction true receiverType methodName with
                            | Ok(Some target) when target.ConcurrencyPrimitive = Some StructuredChildStart ->
                                ConcurrencyBinding.structuredCallback bodyTree range receiverType tryDefinition target
                                |> Result.map (fun (requirements, expectedWork) ->
                                    Some(target, expectedWork), requirements)
                            | Ok _ -> Ok(None, ConcurrencyBinding.runtimeCallback bodyApplications receiverType)
                            | Error problem -> Error problem

                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            structured
                            |> Result.bind (fun (structuredTarget, requirements) ->
                                bindRepeatedCallback range requirements arguments
                                |> Result.bind (fun work ->
                                    let functionId, resultType, failureType =
                                        match work.Kind with
                                        | BoundClosedThunk(functionId, _, resultType, failureType) ->
                                            functionId, resultType, failureType
                                        | _ -> invalidOp "Scope.Spawn did not bind closed work"

                                    // Both children's outcomes cross to the scope's thread:
                                    // they must prove Send (a generic E cannot).
                                    requireThreadOutcomeSend "Scope.Spawn" range resultType failureType
                                    |> Result.bind (fun () ->
                                        match structuredTarget with
                                        | Some(target, expectedWork) ->
                                            admitClosedWork expectedWork functionId
                                            |> Result.bind (fun () ->
                                                ConcurrencyBinding.structuredSpawn
                                                    bodyTree
                                                    range
                                                    receiver
                                                    work
                                                    resultType
                                                    failureType
                                                    expectedWork
                                                    (tryDefinition expectedWork)
                                                    target)
                                        | None ->
                                            bodyResolveOwnedGenericApplication
                                                receiverType
                                                methodName
                                                [ resultType; work.Type ]
                                            |> Result.bind (
                                                ConcurrencyBinding.runtimeSpawn bodyTree range receiver work
                                            )))))
                    | _ when
                        (FloatOperation.receiverOperation methodName.Text |> Option.isSome
                         && NumericBinding.isFloat builtins receiverType)
                        || (FiniteScalarBinding.integerNamed methodName.Text |> Option.isSome
                            && NumericBinding.isInteger builtins receiverType)
                        || (match definition, methodName.Text with
                            | Some _, "Mix" when isHashState receiverType -> true
                            | Some { Kind = FlagsEnumType }, ("Has" | "IsEmpty" | "Bits") -> true
                            | _ -> false)
                        ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            tryBindCompilerKnownReceiverMethod methodName arguments receiver
                            |> Option.defaultWith (fun () ->
                                Error(
                                    diagnostic
                                        "SEM039"
                                        bodyTree
                                        methodName.Range
                                        $"type has no function '{methodName.Text}'"
                                )))
                    | _ ->
                        match resolveOwned true receiverType methodName with
                        | Ok(Some target) when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                            bindWithoutExpected bindExpression (PassingExpression(Take, receiverSyntax, range))
                            |> Result.map (ConcurrencyBinding.retainedFinish range target)
                        | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                            let receiver =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindInferredCall
                                None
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

                            bindCall None methodName target (receiver :: arguments)
                        | Ok None ->
                            bindInterfaceReceiverCall None receiverType receiverSyntax methodName None arguments
                        | Error problem -> Error problem
                | CallExpression(MemberExpression((NameExpression typeName as typeExpression), Some caseName, _),
                                 arguments,
                                 _) when bodyIsKnownType typeName.Text && BodyState.unshadowedName bodyState typeName ->
                    match
                        resolveConstructionType typeExpression
                        |> Result.bind (fun id ->
                            match tryDefinition id with
                            | Some definition -> Ok definition
                            | None -> Error(diagnostic "SEM055" bodyTree range "sum construction requires a sum type"))
                    with
                    | Error problem -> Error problem
                    | Ok definition ->
                        let selection = resolveOwnedSelection false definition.TypeId caseName

                        match selection |> Result.bind (ownedTarget false definition.TypeId caseName) with
                        | Ok None when selection = Ok MemberBinding.InterfaceRouteMember ->
                            bindStaticInterfaceSlot definition.TypeId caseName arguments
                        | Ok(Some target) when target.GenericParameters.IsEmpty ->
                            bindCall None caseName target arguments
                        | Ok(Some target) ->
                            bindInferredCall
                                None
                                caseName
                                target
                                (List.replicate target.GenericParameters.Length None)
                                None
                                arguments
                        | Ok None ->
                            match tryBindCompilerKnownStatic definition caseName arguments with
                            | Some result -> result
                            | None when definition.Cases.IsEmpty ->
                                // A type without cases has no case of this name: on another
                                // package's type it is a member that package does not export.
                                bindSumCase definition caseName arguments
                                |> Result.mapError (importedMemberProblem definition.TypeId caseName)
                            | None ->
                                bindSumCase definition caseName arguments
                                |> Result.mapError (importedCaseProblem definition.TypeId caseName)
                        | Error problem -> Error problem
                | CallExpression(MemberExpression((NameExpression typeName as typeExpression), Some caseName, _),
                                 arguments,
                                 _) when
                    BuiltinTypeIdentity.tryParse typeName.Text |> Option.isSome
                    && BodyState.unshadowedName bodyState typeName
                    ->
                    resolveConstructionType typeExpression
                    |> Result.bind (fun typeId ->
                        match tryDefinition typeId with
                        | Some { Kind = ListType payloadType } when caseName.Text = "Create" ->
                            bindListCreate caseName typeId payloadType arguments
                        | _ ->
                            // A receiverless conformance member of a builtin head (`i32.Make(7)`)
                            // is selected like any member (decision MR3).
                            let selection = resolveOwnedSelection false typeId caseName

                            match selection |> Result.bind (ownedTarget false typeId caseName) with
                            | Ok None when selection = Ok MemberBinding.InterfaceRouteMember ->
                                bindStaticInterfaceSlot typeId caseName arguments
                            | Ok(Some target) when target.GenericParameters.IsEmpty ->
                                bindCall None caseName target arguments
                            | Ok(Some target) ->
                                bindInferredCall
                                    None
                                    caseName
                                    target
                                    (List.replicate target.GenericParameters.Length None)
                                    None
                                    arguments
                            | Ok None ->
                                Error(diagnostic "SEM039" bodyTree range "selected type has no such static function")
                            | Error problem -> Error problem)
                | CallExpression(MemberExpression((BracketExpression(NameExpression typeName, _, _) as typeExpression),
                                                  Some caseName,
                                                  _),
                                 arguments,
                                 _) when BodyState.unshadowedName bodyState typeName ->
                    match
                        resolveConstructionType typeExpression
                        |> Result.bind (fun id ->
                            match tryDefinition id with
                            | Some definition -> Ok definition
                            | None -> Error(diagnostic "SEM055" bodyTree range "sum construction requires a sum type"))
                    with
                    | Error problem -> Error problem
                    | Ok definition ->
                        let selection = resolveOwnedSelection false definition.TypeId caseName

                        match selection |> Result.bind (ownedTarget false definition.TypeId caseName) with
                        | Ok None when selection = Ok MemberBinding.InterfaceRouteMember ->
                            bindStaticInterfaceSlot definition.TypeId caseName arguments
                        | Ok(Some target) when target.GenericParameters.IsEmpty ->
                            bindCall None caseName target arguments
                        | Ok(Some target) ->
                            bindInferredCall
                                None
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
                                Error(diagnostic "SEM039" bodyTree caseName.Range "Box has no such static function")
                            // Shared is a single-payload obligation carrier (ownership.md): its
                            // final strong cleanup discharges a MustDrop payload only through
                            // the payload's one exact @cleanup, so a payload without one has no
                            // discharge and is rejected at creation.
                            | SharedType payloadType when
                                caseName.Text = "Create"
                                && isMustDrop payloadType
                                && (match bodyResolveCleanup payloadType with
                                    | Ok(Some _) -> false
                                    | _ -> true)
                                ->
                                Error(
                                    diagnostic
                                        "SEM165"
                                        bodyTree
                                        caseName.Range
                                        "Shared of a MustDrop payload requires the payload's one exact @cleanup method"
                                )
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
                                Error(diagnostic "SEM039" bodyTree caseName.Range "Shared has no such static function")
                            | AtomicType payloadType when caseName.Text = "Create" ->
                                AtomicBinding.staticPayload builtins bodyTree range payloadType
                                |> Result.bind (fun () ->
                                    bindArguments caseName [ "value" ] [ Ordinary ] [ Look ] [ payloadType ] arguments
                                    |> Result.map (AtomicBinding.create range definition.TypeId))
                            | AtomicType payloadType when caseName.Text = "IsAlwaysLockFree" && arguments.IsEmpty ->
                                AtomicBinding.staticPayload builtins bodyTree range payloadType
                                |> Result.map (fun () -> AtomicBinding.isAlwaysLockFree builtins range)
                            | AtomicType _ ->
                                Error(diagnostic "SEM039" bodyTree caseName.Range "Atomic has no such static function")
                            | ListType payloadType when caseName.Text = "Create" ->
                                bindListCreate caseName definition.TypeId payloadType arguments
                            | ListType _ ->
                                Error(diagnostic "SEM039" bodyTree caseName.Range "List has no such static function")
                            | OwnedArrayType payloadType when caseName.Text = "Create" ->
                                bindOwnedArrayCreate caseName definition.TypeId payloadType arguments
                            | OwnedArrayType payloadType when caseName.Text = "FromList" ->
                                bindArguments
                                    caseName
                                    [ "values" ]
                                    [ Ordinary ]
                                    [ Take ]
                                    [ bodyRequestBuiltinApplication BuiltinList payloadType ]
                                    arguments
                                |> Result.map (fun values ->
                                    { Kind = BoundUnary(BoundOwnedArrayFromList, values.Head)
                                      Type = definition.TypeId
                                      Origin = range })
                            | OwnedArrayType _ ->
                                Error(
                                    diagnostic "SEM039" bodyTree caseName.Range "OwnedArray has no such static function"
                                )
                            | SmallListType(payloadType, _, _) when caseName.Text = "Create" ->
                                bindDischarge "SmallList.Create" payloadType arguments
                                |> Result.map (fun discharge ->
                                    { Kind = BoundUnary(BoundSmallListCreate, discharge)
                                      Type = definition.TypeId
                                      Origin = range })
                            | SmallListType _ ->
                                Error(
                                    diagnostic "SEM039" bodyTree caseName.Range "SmallList has no such static function"
                                )
                            | RawPointerType((OutValue | Uninitialized), _) when caseName.Text = "Create" ->
                                ForeignExpressionBinding.createInitializationStorage
                                    bodyTree
                                    range
                                    builtins.Unit
                                    definition.TypeId
                                    arguments
                            | RawPointerType((NullableReadPointer | NullableMutablePointer), _) when
                                caseName.Text = "Null" && arguments.IsEmpty
                                ->
                                Ok(ForeignExpressionBinding.nullPointer builtins.Unit range definition.TypeId)
                            | _ ->
                                bindSumCase definition caseName arguments
                                |> Result.mapError (
                                    if definition.Cases.IsEmpty then
                                        importedMemberProblem definition.TypeId caseName
                                    else
                                        importedCaseProblem definition.TypeId caseName
                                )
                        | Error problem -> Error problem
                | CallExpression(BracketExpression(MemberExpression((NameExpression typeName as subjectSyntax),
                                                                    Some methodName,
                                                                    _),
                                                   methodArguments,
                                                   _),
                                 arguments,
                                 _) when bodyIsKnownType typeName.Text && BodyState.unshadowedName bodyState typeName ->
                    bodyResolveTypeExpression (BodyState.constantScope bodyState) subjectSyntax
                    |> Result.bind (fun subjectType ->
                        bodyResolvePartialOwnedFunctionExpression
                            (BodyState.constantScope bodyState)
                            subjectType
                            methodName
                            methodArguments)
                    |> Result.bind (fun (target, explicitArguments) ->
                        bindInferredCall None methodName target explicitArguments None arguments)
                | CallExpression(BracketExpression(MemberExpression((NameExpression typeName as subjectSyntax),
                                                                    Some methodName,
                                                                    _),
                                                   methodArguments,
                                                   _),
                                 arguments,
                                 _) when
                    BodyState.unshadowedName bodyState typeName
                    && not (bodyState.Locals.ContainsKey typeName.Text)
                    ->
                    let subjectType =
                        match subjectSyntax with
                        | NameExpression name ->
                            header.GenericParameters
                            |> List.tryFind (_.Name >> (=) name.Text)
                            |> Option.map (_.TypeId >> Ok)
                            |> Option.defaultWith (fun () ->
                                bodyResolveTypeExpression (BodyState.constantScope bodyState) subjectSyntax)
                        | _ -> bodyResolveTypeExpression (BodyState.constantScope bodyState) subjectSyntax

                    match subjectType with
                    | Error problem -> Error problem
                    | Ok subjectType ->
                        bodyResolveInterfaceMethod
                            (BodyState.constantScope bodyState)
                            None
                            subjectType
                            methodName
                            (MemberBinding.SyntaxMethodArguments methodArguments)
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
                                    None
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
                // An interface-qualified call `I.M(receiver, ...)` calls the member M of the
                // receiver type's conformance to I (decision MR4). I is a source name of this
                // module; the receiver is the explicit first argument with its ownership marker, and
                // binds like any argument of the selected slot.
                | CallExpression(MemberExpression(NameExpression interfaceName, Some methodName, _), arguments, _) when
                    BodyState.unshadowedName bodyState interfaceName
                    && not (bodyState.Locals.ContainsKey interfaceName.Text)
                    && not (
                        header.GenericParameters
                        |> List.exists (fun parameter -> parameter.Name = interfaceName.Text)
                    )
                    && Map.containsKey
                        interfaceName.Text
                        (DeclarationIndex.interfacesAt declarationState.Names interfaceName.Range)
                    ->
                    ModuleScope.check declarationState.Scope interfaceName.Text interfaceName.Range

                    let reference =
                        (DeclarationIndex.interfacesAt declarationState.Names interfaceName.Range)[interfaceName.Text]

                    let slot =
                        Map.tryFind
                            reference.InterfaceId
                            (InterfaceBinding.definitions declarationState.InterfaceCompletions)
                        |> Option.bind (fun interface' ->
                            interface'.Methods
                            |> List.tryFind (fun method' -> method'.Name = methodName.Text))

                    let receiverSyntax =
                        match arguments with
                        | PassingExpression(_, inner, _) :: _ -> Some inner
                        | first :: _ -> Some first
                        | [] -> None

                    match slot, receiverSyntax with
                    | None, _ ->
                        Error(
                            diagnostic
                                "SEM396"
                                bodyTree
                                methodName.Range
                                $"interface '{interfaceName.Text}' has no member '{methodName.Text}'"
                        )
                    | Some method', _ when not method'.HasReceiver ->
                        Error(
                            diagnostic
                                "SEM395"
                                bodyTree
                                range
                                $"'{interfaceName.Text}.{methodName.Text}' has no receiver to select a conformance; call it on the type: Type.{methodName.Text}(...)"
                        )
                    | Some _, None ->
                        Error(
                            diagnostic
                                "SEM395"
                                bodyTree
                                range
                                $"an interface-qualified call names its receiver first: {interfaceName.Text}.{methodName.Text}(receiver, ...)"
                        )
                    | Some _, Some receiverSyntax ->
                        match
                            ExpressionInference.discoverExpression
                                (discoveryQueries ())
                                (discoveryLocals ())
                                None
                                receiverSyntax
                        with
                        | Error problem -> Error problem
                        | Ok None ->
                            Error(
                                diagnostic
                                    "SEM395"
                                    bodyTree
                                    (expressionRange receiverSyntax)
                                    $"the receiver of '{interfaceName.Text}.{methodName.Text}' has no known type"
                            )
                        | Ok(Some receiverType) ->
                            let subjectType =
                                match tryDefinition receiverType with
                                | Some { Kind = ViewType payload }
                                | Some { Kind = MutViewType payload } -> payload
                                | _ -> receiverType

                            if
                                not (
                                    synchronize (fun () ->
                                        DeclarationCompletion.hasNominalConformance
                                            declarationState
                                            bindInitializer
                                            header.Constraints
                                            subjectType
                                            reference.InterfaceId
                                            [])
                                )
                            then
                                Error(
                                    diagnostic
                                        "SEM394"
                                        bodyTree
                                        (expressionRange receiverSyntax)
                                        $"'{describeType subjectType}' has no conformance to '{interfaceName.Text}', so '{interfaceName.Text}.{methodName.Text}' selects nothing"
                                )
                            else
                                let resolve =
                                    bodyResolveQualifiedInterfaceSlot
                                        reference.InterfaceId
                                        (BodyState.constantScope bodyState)
                                        subjectType
                                        methodName

                                resolve MemberBinding.InferMethodArguments
                                |> Result.bind (
                                    bindSelectedInterfaceCall
                                        None
                                        methodName
                                        subjectType
                                        (MemberBinding.SolvedMethodArguments >> resolve >> Result.map fst)
                                        (fun _ _ -> arguments)
                                )
                // A static call on an associated type of a generic parameter (`C.Size.From(x)`,
                // decision D11): the parameter shadows a builtin qualifier, and the projection
                // is resolved as a type like the parameter itself.
                | CallExpression(MemberExpression((MemberExpression(NameExpression parameterName, Some _, _) as subjectSyntax),
                                                  Some methodName,
                                                  _),
                                 arguments,
                                 _) when
                    substitution.ContainsKey parameterName.Text
                    && BodyState.unshadowedName bodyState parameterName
                    ->
                    match bodyResolveTypeExpression (BodyState.constantScope bodyState) subjectSyntax with
                    | Error problem -> Error problem
                    | Ok subjectType ->
                        let resolve =
                            bodyResolveInterfaceSlot (BodyState.constantScope bodyState) None subjectType methodName

                        resolve MemberBinding.InferMethodArguments
                        |> Result.bind (
                            bindSelectedInterfaceCall
                                None
                                methodName
                                subjectType
                                (MemberBinding.SolvedMethodArguments >> resolve >> Result.map fst)
                                (fun _ _ -> arguments)
                        )
                | CallExpression(MemberExpression((NameExpression typeName as subjectSyntax), Some methodName, _),
                                 arguments,
                                 _) when
                    BodyState.unshadowedName bodyState typeName
                    && not (bodyConstantNames.Contains typeName.Text)
                    && (tryBindConstant bodyState subjectSyntax).IsNone
                    ->
                    let subjectType =
                        match subjectSyntax with
                        | NameExpression name ->
                            header.GenericParameters
                            |> List.tryFind (_.Name >> (=) name.Text)
                            |> Option.map (_.TypeId >> Ok)
                            |> Option.defaultWith (fun () ->
                                bodyResolveTypeExpression (BodyState.constantScope bodyState) subjectSyntax)
                        | _ -> bodyResolveTypeExpression (BodyState.constantScope bodyState) subjectSyntax

                    match subjectType with
                    | Error problem -> Error problem
                    | Ok subjectType ->
                        let resolve =
                            bodyResolveInterfaceSlot (BodyState.constantScope bodyState) None subjectType methodName

                        resolve MemberBinding.InferMethodArguments
                        |> Result.bind (
                            bindSelectedInterfaceCall
                                None
                                methodName
                                subjectType
                                (MemberBinding.SolvedMethodArguments >> resolve >> Result.map fst)
                                (fun _ _ -> arguments)
                        )
                | CallExpression(NameExpression name, arguments, _) ->
                    match bodyState.Locals.TryGetValue name.Text with
                    | true, local when local.Available ->
                        match tryDefinition local.Type with
                        | Some { Kind = CallableType contract } when
                            not (List.isEmpty (CallableContract.missingReading borrowClassifier contract))
                            && not (
                                adoptsKnownBody local
                                && CallableContract.missingReading borrowClassifier contract
                                   |> List.forall (function
                                       | AmbiguousExclusiveSources _ -> true
                                       | NoBackingSource _ -> false)
                            )
                            ->
                            Error(
                                callableReadingDiagnostic
                                    range
                                    (CallableContract.missingReading borrowClassifier contract)
                            )
                        | Some { Kind = CallableType contract } ->
                            if contract.UnsafeCallerObligation && bodyState.ActiveUnsafeReason.IsNone then
                                Error(
                                    diagnostic
                                        "SEM240"
                                        bodyTree
                                        range
                                        $"call to unsafe callable '{name.Text}' requires a reasoned unsafe block"
                                )
                            else
                                if contract.UnsafeCallerObligation then
                                    bodyRecordUnsafeOperation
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
                                        let failureType = inhabitedFailure contract.FailureType

                                        // The callee is the call's first operand: a Take
                                        // invocation consumes it, so it must follow every
                                        // argument that can exit, as a `take` argument
                                        // must (MP1, ERA1 A29).
                                        let finish failure =
                                            if transferPrecedesExit (target.Head :: values) then
                                                Error(
                                                    diagnostic
                                                        "SEM173"
                                                        bodyTree
                                                        range
                                                        "owning call transfer must follow every argument that can exit"
                                                )
                                            else
                                                Ok
                                                    { Kind =
                                                        BoundCallableCall(target.Head, failureType, failure, values)
                                                      Type = contract.ResultType
                                                      Origin = range }

                                        bindCallFailure $"callable '{name.Text}'" failureType |> Result.bind finish))
                        | _ -> Error(diagnostic "SEM031" bodyTree name.Range $"binding '{name.Text}' is not callable")
                    | true, _ -> Error(BodyState.retiredUse bodyState bodyTree name)
                    | _ when BodyState.isPoisoned bodyState name.Text ->
                        Error(BodyState.poisonedUse bodyState bodyTree name.Range name.Text)
                    | _ ->
                        match bodyFindFunctionHeader name with
                        | Error problem -> Error problem
                        | Ok None -> Error(diagnostic "SEM017" bodyTree name.Range $"unknown function '{name.Text}'")
                        | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                            bindInferredCall
                                None
                                name
                                target
                                (List.replicate target.GenericParameters.Length None)
                                None
                                arguments
                        | Ok(Some target) -> bindCall None name target arguments
                | CallExpression((BracketExpression(NameExpression name, _, targetRange) as targetSyntax), arguments, _) ->
                    bodyResolvePartialFunctionExpression (BodyState.constantScope bodyState) targetSyntax
                    |> Result.bind (fun (target, explicitArguments) ->
                        let suffix =
                            TextRange.create
                                (TextRange.finish name.Range)
                                (TextRange.finish targetRange - TextRange.finish name.Range)

                        bindInferredCall None name target explicitArguments (Some suffix) arguments)
                | CallExpression(MemberExpression(receiverSyntax, Some methodName, _), arguments, _) ->
                    // Borrowing members preserve an indexed receiver's address even
                    // when its payload is Copy. Ordinary reads still copy the value.
                    let bindReceiver =
                        match methodName.Text with
                        | "AsSpan"
                        | "Iter"
                        | "GetChecked" -> bindPlace false
                        | "AsMutableSpan"
                        | "Mut"
                        | "GetMutChecked" -> bindPlace true
                        | _ -> bindWithoutExpected bindExpression

                    bindReceiver receiverSyntax
                    |> Result.bind (fun receiver ->
                        let receiver, mutableReceiver =
                            match viewedStorageOwner receiver.Type methodName.Text arguments with
                            | Some owner -> PlaceBinding.readView receiver owner, false
                            // An indexed element bound as a mutable place view keeps the
                            // element's address for its exclusive borrowing members (A6).
                            | None when
                                (match tryDefinition receiver.Type |> Option.map _.Kind, methodName.Text with
                                 | Some(MutViewType payload), ("AsMutableSpan" | "Mut" | "GetMutChecked") ->
                                     (bodyTryFixedArray payload).IsSome
                                 | _ -> false)
                                ->
                                let payload = patternOwnerType receiver.Type

                                // A token reached through a field of its container is shared
                                // unless that access is mutable (language/ownership.md: a token
                                // reached through Look access cannot be upgraded); a directly
                                // held token or an indexed place view keeps exclusive authority.
                                let exclusive =
                                    match receiverSyntax with
                                    | MemberExpression(_, Some _, _) ->
                                        PlaceBinding.mutableReceiver bodyState tryDefinition receiverSyntax receiver
                                    | _ -> true

                                PlaceBinding.readView receiver payload, exclusive
                            | None ->
                                receiver, PlaceBinding.mutableReceiver bodyState tryDefinition receiverSyntax receiver

                        let unary operation resultType =
                            // Unary receiver reads cannot implicitly discharge a fresh MustDrop owner.
                            match mustDropTemporaryProblem receiver with
                            | Some problem -> Error problem
                            | None when arguments.IsEmpty ->
                                Ok
                                    { Kind = BoundUnary(operation, receiver)
                                      Type = resultType
                                      Origin = range }
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM018"
                                        bodyTree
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
                                        bodyTree
                                        range
                                        $"function '{methodName.Text}' expects one argument"
                                )

                        let splitMutableSpan resultType =
                            match arguments with
                            | [ index ] ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(receiver, BoundMutableSpanSplitAt, index)
                                      Type = resultType
                                      Origin = range })
                            | _ ->
                                Error(diagnostic "SEM018" bodyTree range "function 'SplitAtMut' expects one argument")

                        let disjointMutableSpan payloadType bindReceiver =
                            match arguments with
                            | [ indices ] ->
                                bindWithoutExpected bindExpression indices
                                |> Result.bind (fun indices ->
                                    match bodyTryFixedArray indices.Type with
                                    | Some { ElementTypeId = indexType
                                             Length = length } when indexType = builtins.USize ->
                                        let itemType = bodyRequestBuiltinApplication BuiltinMutView payloadType
                                        let resultType = bodyRequestFixedArray itemType length

                                        bindReceiver
                                        |> Result.bind (fun receiver ->
                                            if isCanonicalDisjointSource then
                                                bindCheckedCanonicalDisjoint receiver indices resultType
                                            else
                                                bindCanonicalDisjointSourceCall methodName receiver indices length)
                                    | Some _ ->
                                        Error(diagnostic "SEM014" bodyTree range "GetDisjointMut requires [usize; K]")
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM014"
                                                bodyTree
                                                range
                                                "GetDisjointMut requires a fixed index array"
                                        ))
                            | _ ->
                                Error(
                                    diagnostic "SEM018" bodyTree range "function 'GetDisjointMut' expects one argument"
                                )

                        let definition = tryDefinition receiver.Type

                        let pointerUnary =
                            ForeignExpressionBinding.tryPointerUnary
                                bodyTree
                                range
                                builtins.Bool
                                definition
                                methodName.Text

                        let pointerBinary =
                            ForeignExpressionBinding.tryPointerBinary builtins receiver.Type definition methodName.Text

                        let checkedAccess =
                            StorageBinding.tryGeneralCheckedAccess
                                bodyTree
                                range
                                mutableReceiver
                                definition
                                methodName.Text

                        let storageUnary =
                            StorageBinding.tryGeneralUnary
                                builtins
                                bodyTree
                                range
                                mutableReceiver
                                definition
                                methodName.Text

                        let sharedRead =
                            definition
                            |> Option.bind (fun definition ->
                                StorageBinding.trySharedRead definition.Kind methodName.Text)

                        let sharedUnary ownerType (operation, result) =
                            let resultType =
                                match result with
                                | StorageBinding.ReceiverResult -> ownerType
                                | StorageBinding.ExactResult typeId -> typeId
                                | StorageBinding.AppliedResult(template, payload) ->
                                    bodyRequestBuiltinApplication template payload

                            unary operation resultType

                        let arrayUnary =
                            if methodName.Text = "Count" then
                                None
                            else
                                PlaceBinding.tryFixedArrayUnary bodyTree range mutableReceiver methodName.Text

                        let arrayChecked =
                            PlaceBinding.tryFixedArrayChecked bodyTree range mutableReceiver methodName.Text

                        let mutationProblem =
                            StorageBinding.mutationProblem
                                bodyTree
                                range
                                false
                                mutableReceiver
                                definition
                                methodName.Text

                        let boxIntoInnerProblem =
                            StorageBinding.boxIntoInnerProblem
                                bodyTree
                                range
                                tryDefinition
                                (definition |> Option.map _.Kind)
                                methodName.Text

                        match definition, methodName.Text with
                        | Some { Kind = MutViewType payload }, ("Get" | "Set" | "Replace") ->
                            bindMutViewMethod range methodName arguments payload receiver
                        | _, _ when mutationProblem.IsSome -> Error mutationProblem.Value
                        | _, _ when boxIntoInnerProblem.IsSome -> Error boxIntoInnerProblem.Value
                        | Some { Kind = BoxType payload }, "IntoInner" when arguments.IsEmpty ->
                            // A computed owner enters the ordinary consuming path.
                            // Place receivers require their owning local's transfer.
                            if BoundFlow.placeRoot receiver |> Option.isSome then
                                Error(
                                    diagnostic
                                        "SEM207"
                                        bodyTree
                                        range
                                        "Box.IntoInner requires ownership of its receiver"
                                )
                            // A read through a local's view (a BA10 field alias of a borrowed
                            // match or `is` payload) lends its Box, as a View local does.
                            elif (PlaceBinding.viewReadOfLocal receiver).IsSome then
                                Error(
                                    diagnostic "SEM207" bodyTree range "Box.IntoInner cannot take a Box through a view"
                                )
                            else
                                Ok
                                    { Kind =
                                        BoundUnary(
                                            BoundBoxIntoInner,
                                            { receiver with
                                                Kind = BoundTransfer(false, None, receiver) }
                                        )
                                      Type = payload
                                      Origin = range }
                        | _ when sharedRead.IsSome -> sharedUnary receiver.Type sharedRead.Value
                        | Some { Kind = ViewType ownerType }, ("Get" | "Retain" | "Downgrade")
                        | Some { Kind = MutViewType ownerType }, ("Get" | "Retain" | "Downgrade") ->
                            match
                                tryDefinition ownerType
                                |> Option.bind (fun definition ->
                                    StorageBinding.trySharedRead definition.Kind methodName.Text)
                            with
                            | Some(operation, result) ->
                                let owner =
                                    { Kind = BoundUnary(BoundViewRead, receiver)
                                      Type = ownerType
                                      Origin = range }

                                sharedUnary ownerType (operation, result)
                                |> Result.map (fun value ->
                                    { value with
                                        Kind = BoundUnary(operation, owner) })
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM039"
                                        bodyTree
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
                        | _ when pointerUnary.IsSome ->
                            pointerUnary.Value
                            |> Result.bind (fun contract ->
                                unary contract.Operation (pointerUnaryType contract)
                                |> Result.bind (fun expression ->
                                    bindUnsafeOperation range contract.Category (fun () -> expression)))
                        | _ when pointerBinary.IsSome ->
                            let contract = pointerBinary.Value

                            match arguments with
                            | [ argument ] ->
                                bindExpected contract.ArgumentType bindExpression argument
                                |> Result.bind (fun argument ->
                                    bindUnsafeOperation range contract.Category (fun () ->
                                        ForeignExpressionBinding.pointerBinary range contract receiver argument))
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM018"
                                        bodyTree
                                        range
                                        $"function '{methodName.Text}' expects one argument"
                                )
                        | None, _ when arrayUnary.IsSome && (bodyTryFixedArray receiver.Type |> Option.isSome) ->
                            arrayUnary.Value
                            |> Result.bind (fun contract ->
                                let array = bodyTryFixedArray receiver.Type |> Option.get

                                let resultType =
                                    match contract.ResultTemplate with
                                    | Some template -> bodyRequestBuiltinApplication template array.ElementTypeId
                                    | None -> builtins.USize

                                // An indexed element read through its view (`a[i].AsSpan()` of a
                                // nested array) borrows the element's place, as a field of an
                                // indexed element does (FR25).
                                let placeRoot =
                                    match receiver.Kind with
                                    | BoundUnary(BoundViewRead,
                                                 ({ Kind = BoundBinary(_, BoundFixedArrayIndex, _) } as place)) ->
                                        BoundFlow.placeRoot place
                                    | _ -> BoundFlow.placeRoot receiver

                                if placeRoot |> Option.isNone then
                                    Error(
                                        diagnostic
                                            "SEM354"
                                            bodyTree
                                            range
                                            "a borrowed span outlives its computed array; bind the array to a local first"
                                    )
                                else
                                    unary contract.Operation resultType)
                        | None, _ when arrayChecked.IsSome && (bodyTryFixedArray receiver.Type |> Option.isSome) ->
                            arrayChecked.Value
                            |> Result.bind (fun contract ->
                                let array = bodyTryFixedArray receiver.Type |> Option.get

                                let viewType =
                                    bodyRequestBuiltinApplication contract.ViewTemplate array.ElementTypeId

                                match bodyRequestAuthenticatedApplication OptionType viewType with
                                | Some resultType -> indexed contract.Operation resultType
                                | None -> Error(diagnostic "SEM206" bodyTree range contract.MissingOption))
                        | _, _ when storageUnary.IsSome ->
                            storageUnary.Value
                            |> Result.bind (fun contract ->
                                let resultType =
                                    match contract.Result with
                                    | StorageBinding.ReceiverResult -> receiver.Type
                                    | StorageBinding.ExactResult typeId -> typeId
                                    | StorageBinding.AppliedResult(template, payload) ->
                                        bodyRequestBuiltinApplication template payload

                                unary contract.Operation resultType
                                |> Result.bind (fun expression ->
                                    if contract.RequiresUnsafe then
                                        bindUnsafeOperation range PointerReinterpret (fun () -> expression)
                                    else
                                        Ok expression))
                        | _, _ when
                            (bodyRangeShape receiver.Type).IsSome
                            || (bodyRangeIterShape receiver.Type).IsSome
                            ->
                            bindRangeMember range methodName arguments receiverSyntax receiver
                        | _, _ when checkedAccess.IsSome ->
                            checkedAccess.Value
                            |> Result.bind (fun contract ->
                                let viewType = bodyRequestBuiltinApplication contract.ViewTemplate contract.Payload

                                match bodyRequestAuthenticatedApplication OptionType viewType with
                                | None -> Error(diagnostic "SEM206" bodyTree range contract.MissingOption)
                                | Some resultType ->
                                    let convertedType =
                                        contract.ReceiverConversion
                                        |> Option.map (fun (_, template) ->
                                            bodyRequestBuiltinApplication template contract.Payload)

                                    match arguments with
                                    | [ index ] ->
                                        bindExpected builtins.USize bindExpression index
                                        |> Result.map (
                                            StorageBinding.checkedAccess
                                                range
                                                contract
                                                resultType
                                                convertedType
                                                receiver
                                        )
                                    | _ ->
                                        Error(
                                            diagnostic
                                                "SEM018"
                                                bodyTree
                                                range
                                                $"function '{methodName.Text}' expects one argument"
                                        ))
                        | Some { Kind = SpanType _ }, "Prefix" -> indexed BoundSpanPrefix receiver.Type
                        | Some { Kind = SpanType _ }, "Suffix" -> indexed BoundSpanSuffix receiver.Type
                        | Some { Kind = MutableSpanType _ }, "SplitAtMut" ->
                            splitMutableSpan (bodyRequestTupleType [ receiver.Type; receiver.Type ])
                        | Some { Kind = MutableSpanType payloadType }, "GetDisjointMut" ->
                            disjointMutableSpan payloadType (Ok receiver)
                        | Some { Kind = ListType payloadType }, "GetDisjointMut" ->
                            let spanType = bodyRequestBuiltinApplication BuiltinMutableSpan payloadType

                            let span =
                                { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                                  Type = spanType
                                  Origin = range }

                            disjointMutableSpan payloadType (Ok span)
                        | Some { Kind = OwnedArrayType payloadType }, "GetDisjointMut" ->
                            let spanType = bodyRequestBuiltinApplication BuiltinMutableSpan payloadType

                            let span =
                                { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                                  Type = spanType
                                  Origin = range }

                            disjointMutableSpan payloadType (Ok span)
                        | Some { Kind = SmallListType(payloadType, _, _) }, "GetDisjointMut" ->
                            let spanType = bodyRequestBuiltinApplication BuiltinMutableSpan payloadType

                            let span =
                                { Kind = BoundUnary(BoundSmallListAsMutableSpan, receiver)
                                  Type = spanType
                                  Origin = range }

                            disjointMutableSpan payloadType (Ok span)
                        | None, "GetDisjointMut" ->
                            match bodyTryFixedArray receiver.Type with
                            | Some array ->
                                let spanType = bodyRequestBuiltinApplication BuiltinMutableSpan array.ElementTypeId

                                let span =
                                    { Kind = BoundUnary(BoundFixedArrayAsMutableSpan, receiver)
                                      Type = spanType
                                      Origin = range }

                                disjointMutableSpan array.ElementTypeId (Ok span)
                            | None -> Error(diagnostic "SEM039" bodyTree range "type has no function 'GetDisjointMut'")
                        | Some { Kind = ListType _ }, "IsEmpty"
                        | Some { Kind = OwnedArrayType _ }, "IsEmpty" ->
                            Ok(StorageBinding.isEmpty builtins range BoundListCount receiver)
                        | Some { Kind = ListType _ }, "Reserve" ->
                            match arguments with
                            | [ additional ] ->
                                bindExpected builtins.USize bindExpression additional
                                |> Result.bind (fun additional ->
                                    bindCallFailure "function 'Reserve'" (Some builtins.AllocError)
                                    |> Result.map (fun failure ->
                                        StorageBinding.reserve
                                            builtins.Unit
                                            range
                                            receiver
                                            additional
                                            (Option.get failure)))
                            | _ -> Error(diagnostic "SEM018" bodyTree range "function 'Reserve' expects one argument")
                        | Some { Kind = SmallListType(payloadType, _, _) }, "Add" ->
                            let rejected =
                                Map.tryFind CapacityErrorType bodyAuthenticatedTypes
                                |> Option.bind (bodyRequestRejectedApplication payloadType)

                            match arguments, rejected with
                            | [ value ], Some(rejectedType, valueField, errorField) ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    let failure =
                                        bindCallFailure "function 'Add'" (Some rejectedType) |> Result.map Option.get

                                    failure
                                    |> Result.map (fun failure ->
                                        (StorageBinding.add
                                            builtins.Unit
                                            range
                                            true
                                            receiver
                                            values.Head
                                            (rejectedType, valueField, errorField)
                                            (failure))))
                            | [ _ ], None ->
                                Error(
                                    diagnostic
                                        "SEM206"
                                        bodyTree
                                        range
                                        "SmallList.Add requires Rejected[T,CapacityError]"
                                )
                            | _ -> Error(diagnostic "SEM018" bodyTree range "function 'Add' expects one argument")
                        | Some { Kind = ListType payloadType }, "Add" ->
                            match arguments, bodyRequestRejectedApplication payloadType builtins.AllocError with
                            | [ value ], Some(rejectedType, valueField, errorField) ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    bindCallFailure "function 'Add'" (Some rejectedType)
                                    |> Result.map (fun failure ->
                                        StorageBinding.add
                                            builtins.Unit
                                            range
                                            false
                                            receiver
                                            values.Head
                                            (rejectedType, valueField, errorField)
                                            (Option.get failure)))
                            | [ _ ], None ->
                                Error(diagnostic "SEM206" bodyTree range "List.Add requires Rejected[T,AllocError]")
                            | _ -> Error(diagnostic "SEM018" bodyTree range "function 'Add' expects one argument")
                        | Some { Kind = ListType payloadType }, "AddReserved" ->
                            match arguments with
                            | [ value ] ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.map (fun values ->
                                    { Kind = BoundBinary(receiver, BoundListAddReserved, values.Head)
                                      Type = builtins.Unit
                                      Origin = range })
                            | _ ->
                                Error(diagnostic "SEM018" bodyTree range "function 'AddReserved' expects one argument")
                        | Some { Kind = SmallListType(_, _, _) }, "IsEmpty" ->
                            match arguments with
                            | [] -> Ok(StorageBinding.isEmpty builtins range BoundSmallListCount receiver)
                            | _ -> Error(diagnostic "SEM018" bodyTree range "function 'IsEmpty' expects no arguments")
                        | Some { Kind = SmallListType(payloadType, _, _) }, "Drain" ->
                            bindSmallListDrain range payloadType receiver arguments
                        | Some { Kind = SmallListType(payloadType, _, _) }, "Set"
                        | Some { Kind = OwnedArrayType payloadType }, "Set" ->
                            let rejected =
                                Map.tryFind BoundsErrorType bodyAuthenticatedTypes
                                |> Option.bind (bodyRequestRejectedApplication payloadType)

                            match arguments, rejected with
                            | [ index; value ], Some(rejectedType, valueField, errorField) ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.bind (fun index ->
                                    bindArguments
                                        methodName
                                        [ "value" ]
                                        [ Ordinary ]
                                        [ Take ]
                                        [ payloadType ]
                                        [ value ]
                                    |> Result.bind (fun values ->
                                        let failure =
                                            bindCallFailure "function 'Set'" (Some rejectedType)
                                            |> Result.map Option.get

                                        failure
                                        |> Result.map (fun failure ->
                                            (StorageBinding.set
                                                payloadType
                                                range
                                                receiver
                                                index
                                                values.Head
                                                (rejectedType, valueField, errorField)
                                                failure))))
                            | [ _; _ ], None ->
                                Error(diagnostic "SEM206" bodyTree range "Set requires Rejected[T,BoundsError]")
                            | _ -> Error(diagnostic "SEM018" bodyTree range "function 'Set' expects two arguments")
                        | Some { Kind = SmallListType(payloadType, _, _) }, "Remove" ->
                            match bodyRequestAuthenticatedApplication OptionType payloadType with
                            | Some resultType ->
                                let index =
                                    match arguments with
                                    | [ index ] -> bindExpected builtins.USize bindExpression index
                                    | _ ->
                                        Error(
                                            diagnostic "SEM018" bodyTree range "function 'Remove' expects one argument"
                                        )

                                index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(receiver, BoundSmallListRemove, index)
                                      Type = resultType
                                      Origin = range })
                            | None -> Error(diagnostic "SEM206" bodyTree range "SmallList.Remove requires Option[T]")
                        | Some _, "Join" ->
                            if not arguments.IsEmpty then
                                Error(diagnostic "SEM018" bodyTree range "function 'Join' expects no arguments")
                            else
                                resolveOwned true receiver.Type methodName
                                |> Result.bind (function
                                    | Some target when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                                        // The authenticated body consumes its Take parameter.
                                        // A general receiver may instead be a fresh call/control-flow result.
                                        bindCall
                                            (Some receiver)
                                            methodName
                                            target
                                            [ PassingExpression(Take, receiverSyntax, range) ]
                                    | Some target ->
                                        let receiverSyntax =
                                            match target.ParameterModes with
                                            | mode :: _ when mode <> Look ->
                                                PassingExpression(mode, receiverSyntax, range)
                                            | _ -> receiverSyntax

                                        bindCall (Some receiver) methodName target (receiverSyntax :: arguments)
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM039"
                                                bodyTree
                                                range
                                                "missing trusted ThreadHandle.Join surface"
                                        ))
                        | Some _, "Spawn" when
                            (bodyResolveOwnedFunction true receiver.Type methodName
                             |> Result.toOption
                             |> Option.flatten
                             |> Option.exists (fun target -> target.ConcurrencyPrimitive = Some RuntimeScopeSpawn))
                            && not mutableReceiver
                            ->
                            Error(diagnostic "SEM202" bodyTree range "Scope.Spawn requires a mutable scope")
                        | Some _, "Spawn" when
                            bodyResolveOwnedFunction true receiver.Type methodName
                            |> Result.toOption
                            |> Option.flatten
                            |> Option.exists (fun target -> target.ConcurrencyPrimitive = Some RuntimeScopeSpawn)
                            ->
                            bindRepeatedCallback
                                range
                                (ConcurrencyBinding.runtimeCallback bodyApplications receiver.Type)
                                arguments
                            |> Result.bind (fun work ->
                                let resultType, failureType =
                                    match work.Kind with
                                    | BoundClosedThunk(_, _, resultType, failureType) -> resultType, failureType
                                    | _ -> invalidOp "Scope.Spawn did not bind closed work"

                                requireThreadOutcomeSend "Scope.Spawn" range resultType failureType
                                |> Result.bind (fun () ->
                                    bodyResolveOwnedGenericApplication
                                        receiver.Type
                                        methodName
                                        [ resultType; work.Type ])
                                |> Result.bind (ConcurrencyBinding.runtimeSpawn bodyTree range receiver work))
                        | _ ->
                            match tryBindCompilerKnownReceiverMethod methodName arguments receiver with
                            | Some result -> result
                            | None when bodyTryFixedArray receiver.Type |> Option.isSome && methodName.Text = "Count" ->
                                unary BoundFixedArrayCount builtins.USize
                            | None when bodyTryFixedArray receiver.Type |> Option.isSome && methodName.Text = "AsSpan" ->
                                let array = bodyTryFixedArray receiver.Type |> Option.get

                                unary
                                    BoundFixedArrayAsSpan
                                    (bodyRequestBuiltinApplication BuiltinSpan array.ElementTypeId)
                            | None ->
                                let methodOwner =
                                    match tryDefinition receiver.Type with
                                    | Some { Kind = ViewType payload }
                                    | Some { Kind = MutViewType payload } -> payload
                                    | _ -> receiver.Type

                                match resolveOwned true methodOwner methodName with
                                | Ok(Some target) when target.ConcurrencyPrimitive = Some RetainedCallbackFinish ->
                                    // Use the same Take call admission as other general receivers;
                                    // the primitive body owns the final local-handle retirement.
                                    bindCall
                                        (Some receiver)
                                        methodName
                                        target
                                        (PassingExpression(Take, receiverSyntax, range) :: arguments)
                                | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                                    let receiverSyntax =
                                        match target.ParameterModes with
                                        | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                        | _ -> receiverSyntax

                                    bindInferredCall
                                        (Some receiver)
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

                                    bindCall (Some receiver) methodName target (receiverSyntax :: arguments)
                                | Ok None ->
                                    bindInterfaceReceiverCall
                                        (Some receiver)
                                        methodOwner
                                        receiverSyntax
                                        methodName
                                        None
                                        arguments
                                | Error problem -> Error problem)
                | CallExpression(BracketExpression(MemberExpression(receiverSyntax, Some methodName, _),
                                                   methodArguments,
                                                   _),
                                 arguments,
                                 _) ->
                    match receiverSyntax with
                    | NameExpression typeName when bodyIsKnownType typeName.Text ->
                        Error(diagnostic "SEM031" bodyTree range "call target must be a function name")
                    | _ ->
                        bindWithoutExpected bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            let receiverDefinition = tryDefinition receiver.Type

                            match receiverDefinition with
                            | Some { Kind = RawPointerType(kind, _) } when methodName.Text = "Reinterpret" ->
                                // The resolved raw-pointer receiver owns Reinterpret. Initialization-state
                                // pointers reject before the target pointee resolves; unsafe admission is last.
                                ForeignExpressionBinding.reinterpretTemplate bodyTree range kind
                                |> Result.bind (fun template ->
                                    ForeignExpressionBinding.reinterpretTarget
                                        bodyTree
                                        range
                                        methodArguments
                                        arguments
                                    |> Result.bind (function
                                        | ForeignExpressionBinding.NamedPointee name ->
                                            bodyResolveTypeExpression
                                                (BodyState.constantScope bodyState)
                                                (NameExpression name)
                                        | ForeignExpressionBinding.AssociatedPointee syntax ->
                                            bodyResolveType (BodyState.constantScope bodyState) (Some syntax))
                                    |> Result.bind (fun payload ->
                                        bindUnsafeOperation range PointerReinterpret (fun () ->
                                            { Kind = BoundUnary(BoundPointerReinterpret, receiver)
                                              Type = bodyRequestBuiltinApplication template payload
                                              Origin = range })))
                            | _ ->
                                let methodOwner =
                                    match receiverDefinition with
                                    | Some { Kind = ViewType payload }
                                    | Some { Kind = MutViewType payload } -> payload
                                    | _ -> receiver.Type

                                match resolveOwned true methodOwner methodName with
                                | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                                    let typeArguments = stripListTargetAnnotations target.ResultType methodArguments

                                    DeclarationCompletion.resolvePartialParameterArgumentsWithConstraints
                                        declarationState
                                        bindInitializer
                                        header.Constraints
                                        (BodyState.constantScope bodyState)
                                        substitution
                                        methodName
                                        (FunctionSignatures.sourceGenericParameters target)
                                        target.GenericParameters.Length
                                        typeArguments
                                    |> Result.bind (fun explicitArguments ->
                                        let receiverSyntax =
                                            match target.ParameterModes with
                                            | mode :: _ when mode <> Look ->
                                                PassingExpression(mode, receiverSyntax, range)
                                            | _ -> receiverSyntax

                                        bindInferredCall
                                            (Some receiver)
                                            methodName
                                            target
                                            explicitArguments
                                            (Some range)
                                            (receiverSyntax :: arguments))
                                | Ok(Some _) ->
                                    Error(
                                        diagnostic
                                            "SEM075"
                                            bodyTree
                                            methodName.Range
                                            $"function '{methodName.Text}' is not generic"
                                    )
                                | Ok None ->
                                    bindInterfaceReceiverCall
                                        (Some receiver)
                                        methodOwner
                                        receiverSyntax
                                        methodName
                                        (Some methodArguments)
                                        arguments
                                | Error problem -> Error problem)
                | CallExpression(_, _, _) ->
                    Error(diagnostic "SEM031" bodyTree range "call target must be a function name")
                | FixedArrayExpression(values, _) ->
                    let finish typeId bound =
                        ConstructionBinding.collectValues bound
                        |> Result.bind (fun values ->
                            ConstructionBinding.completeArray
                                bodyTree
                                range
                                typeId
                                values
                                (transferPrecedesExit values))

                    let array = bodyState.ExpectedType |> Option.bind bodyTryFixedArray

                    match
                        ConstructionBinding.literalTarget
                            bodyTree
                            range
                            bodyState.ExpectedType.IsSome
                            array
                            values.Length
                    with
                    | Error problem -> Error problem
                    | Ok(Some array) -> values |> List.map (bindTransfer array.ElementTypeId) |> finish array.TypeId
                    | Ok None ->
                        let queries = discoveryQueries ()
                        let locals = discoveryLocals ()

                        let discover discoverExpression =
                            values
                            |> List.choose (fun value ->
                                discoverExpression queries locals None value
                                |> Result.toOption
                                |> Option.flatten)
                            |> List.distinct

                        let anchors =
                            match discover ExpressionInference.discoverExpressionWithoutIntegerDefaults with
                            | [] -> discover ExpressionInference.discoverExpression
                            | anchors -> anchors

                        match anchors with
                        | [] ->
                            match values with
                            | [] ->
                                let typeId = bodyRequestFixedArray builtins.I32 (KnownExtent 0UL)
                                finish typeId []
                            | firstSyntax :: remaining ->
                                bindWithoutExpected bindExpression firstSyntax
                                |> Result.bind (fun first ->
                                    ConstructionBinding.inferredArrayElement bodyTree range first (isCopy first.Type)
                                    |> Result.bind (fun first ->
                                        let typeId =
                                            bodyRequestFixedArray first.Type (KnownExtent(uint64 values.Length))

                                        Ok first :: (remaining |> List.map (bindTransfer first.Type)) |> finish typeId))
                        | [ elementType ] ->
                            let typeId = bodyRequestFixedArray elementType (KnownExtent(uint64 values.Length))
                            values |> List.map (bindTransfer elementType) |> finish typeId
                        | _ -> Error(diagnostic "SEM014" bodyTree range "array elements must have the same type")
                | FixedArrayRepeatExpression(valueSyntax, lengthSyntax, _) ->
                    let length =
                        bindExpected builtins.USize bindExpression lengthSyntax
                        |> Result.bind (fun value ->
                            if value.Type <> builtins.USize then
                                Error(
                                    diagnostic
                                        "SEM215"
                                        bodyTree
                                        value.Origin
                                        "fixed-array repeat length must have type usize"
                                )
                            else
                                Meta.constantTermOfExpression bodyState.ConstantBudget builtins bodyTree.FileId value
                                |> Result.bind (fun term ->
                                    synchronize (fun () ->
                                        SemanticTypeCatalog.requestConstantArgument
                                            declarationState.TypeCatalog
                                            declarationState.Context
                                            bodyState.ConstantBudget
                                            builtins
                                            bodyTree.FileId
                                            value.Origin
                                            Map.empty
                                            term
                                        |> Result.bind (fun (identity, context) ->
                                            declarationState.Context <- context

                                            match
                                                SemanticTypeCatalog.constantExtent
                                                    declarationState.TypeCatalog
                                                    builtins
                                                    identity
                                            with
                                            | Some extent -> Ok extent
                                            | None ->
                                                Error(
                                                    diagnostic
                                                        "SEM215"
                                                        bodyTree
                                                        value.Origin
                                                        "fixed-array repeat length must be an exact usize constant"
                                                )))))

                    length
                    |> Result.bind (fun length ->
                        let array = bodyState.ExpectedType |> Option.bind bodyTryFixedArray

                        ConstructionBinding.repeatTarget bodyTree range bodyState.ExpectedType.IsSome array length
                        |> Result.bind (fun array ->
                            let value =
                                match array with
                                | Some array -> bindTransfer array.ElementTypeId valueSyntax
                                | None -> bindWithoutExpected bindExpression valueSyntax

                            value
                            |> Result.bind (fun value ->
                                ConstructionBinding.repeatElement bodyTree range value (isCopy value.Type))
                            |> Result.map (fun value ->
                                let typeId =
                                    match array with
                                    | Some array -> array.TypeId
                                    | None -> bodyRequestFixedArray value.Type length

                                ConstructionBinding.repeat range typeId length value)))
                | TupleExpression(values, tupleRange) ->
                    let expectedElements =
                        bodyState.ExpectedType
                        |> Option.bind tryDefinition
                        |> ConstructionBinding.tupleElements values.Length

                    let bound =
                        values
                        |> List.mapi (fun index value ->
                            expectedElements
                            |> Option.bind (List.tryItem index)
                            |> Option.map (fun expected -> bindTransfer expected value)
                            |> Option.defaultWith (fun () ->
                                // Without an expected element type the element's own type is the
                                // transfer type, so a named non-Copy element still moves and retires.
                                ArgumentBinding.storageTransferOperand bodyTree value
                                |> Result.bind (fun (_, operand) -> bindWithoutExpected bindExpression operand)
                                |> Result.bind (fun bound -> bindOrdinaryTransfer bound.Type (Some bound) value)))

                    ConstructionBinding.collectValues bound
                    |> Result.bind (fun values ->
                        let typeId = bodyRequestTupleType (values |> List.map _.Type)

                        ConstructionBinding.admitTuple bodyTree builtins tupleRange values (tryDefinition typeId)
                        |> Result.bind (fun definition ->
                            ConstructionBinding.completeTuple
                                bodyTree
                                tupleRange
                                typeId
                                definition
                                values
                                (transferPrecedesExit values)))
                | ProductExpression(typeExpression, fields, _) ->
                    match resolveConstructionType typeExpression with
                    | Error problem -> Error problem
                    | Ok typeId when (bodyRangeIterShape typeId).IsSome ->
                        Error(diagnostic "SEM206" bodyTree range "RangeIter is produced by Iter, StepBy and Rev")
                    | Ok(PrivateRepresentation range problem) -> Error problem
                    | Ok typeId ->
                        let definition = tryDefinition typeId

                        let opaqueLocal =
                            match definition with
                            | Some { Kind = OpaqueType _ } -> bodyIsLocalType typeId
                            | Some definition when definition.Sealed -> bodyIsLocalType typeId
                            | _ -> true

                        ConstructionBinding.prepareProduct bodyTree range fields definition opaqueLocal
                        |> Result.bind (fun (_, fields) ->
                            fields
                            |> List.map (fun (field, syntax) ->
                                field,
                                withExpectedOrigin (fieldOrigin field) (fun () -> bindTransfer field.Type syntax))
                            |> ConstructionBinding.collectFields
                            |> Result.bind (fun values ->
                                ConstructionBinding.completeProduct
                                    describeType
                                    bodyTree
                                    range
                                    typeId
                                    values
                                    (transferPrecedesExit (values |> List.map snd))))
                        |> Result.bind (admitTypeBounds range)
                | BracketExpression(receiverSyntax, [ item ], _) ->
                    RangeBinding.classifyBracketItem bodyTree item
                    |> Result.bind (function
                        | Choice2Of2 bounds -> bindSlice range receiverSyntax bounds
                        | Choice1Of2 indexSyntax ->
                            bindWithoutExpected bindExpression receiverSyntax
                            |> Result.map fieldAliasPlace
                            |> Result.bind (fun receiver ->
                                let arrayType =
                                    match tryDefinition receiver.Type |> Option.map _.Kind with
                                    | Some(ViewType payload)
                                    | Some(MutViewType payload) -> payload
                                    | _ -> receiver.Type

                                PlaceBinding.indexReceiver
                                    bodyTree
                                    range
                                    (bodyTryFixedArray arrayType)
                                    (tryDefinition arrayType |> Option.map _.Kind)
                                |> Result.bind (fun (elementType, array) ->
                                    bindExpected builtins.USize bindExpression indexSyntax
                                    |> Result.bind (fun index ->
                                        PlaceBinding.validateIndex bodyTree builtins item.Range array index
                                        |> Result.map (fun () ->
                                            let resultType =
                                                if isCopy elementType then
                                                    elementType
                                                else
                                                    bodyRequestBuiltinApplication BuiltinView elementType

                                            PlaceBinding.index range resultType receiver index)))))
                | MemberExpression((NameExpression typeName as typeExpression), Some caseName, _) when
                    bodyIsKnownType typeName.Text && BodyState.unshadowedName bodyState typeName
                    ->
                    bindEmptyCase typeExpression caseName
                | MemberExpression((BracketExpression(NameExpression typeName, _, _) as typeExpression),
                                   Some caseName,
                                   _) when bodyIsKnownType typeName.Text && BodyState.unshadowedName bodyState typeName ->
                    bindEmptyCase typeExpression caseName
                | MemberExpression(receiverSyntax, name, _) ->
                    match name, bindWithoutExpected bindExpression receiverSyntax |> Result.map fieldAliasPlace with
                    | None, _ -> Error(diagnostic "SEM038" bodyTree range "member name is missing")
                    | _, Error problem -> Error problem
                    | Some _, Ok(PrivateField name problem) -> Error problem
                    | Some _, Ok receiver when (mustDropTemporaryProblem receiver).IsSome ->
                        mustDropTemporaryProblem receiver |> Option.get |> Error
                    | Some name, Ok receiver ->
                        let receiverKind =
                            tryDefinition receiver.Type
                            |> Option.map _.Kind
                            |> Option.orElseWith (fun () ->
                                bodyResolveBuiltinApplication receiver.Type |> Option.map fst)

                        match
                            receiverKind
                            |> Option.filter (fun definition ->
                                match definition with
                                | OpaqueType _ -> bodyIsLocalType receiver.Type
                                | _ -> true)
                            |> Option.bind (fun definition ->
                                match definition with
                                | ViewType payload
                                | MutViewType payload ->
                                    match tryDefinition payload with
                                    | Some { Kind = OpaqueType _ } when not (bodyIsLocalType payload) -> None
                                    | definition -> definition
                                | _ -> tryDefinition receiver.Type)
                            |> PlaceBinding.field bodyTree name
                        with
                        | Error problem -> Error problem
                        | Ok field ->
                            let resultType =
                                match bodyState.ExpectedType |> Option.bind tryDefinition with
                                | Some { Kind = ViewType payload } when payload = field.Type ->
                                    bodyState.ExpectedType.Value
                                | Some { Kind = MutViewType payload } when
                                    payload = field.Type && PlaceBinding.mutableSyntax bodyState receiverSyntax
                                    ->
                                    bodyState.ExpectedType.Value
                                | _ when
                                    isCopy field.Type
                                    || (match tryDefinition field.Type |> Option.map _.Kind with
                                        | Some(ViewType _)
                                        | Some(MutViewType _)
                                        | Some(MutableSpanType _) -> true
                                        | _ -> false)
                                    ->
                                    field.Type
                                | _ ->
                                    match receiverKind with
                                    | Some(ViewType _) -> bodyRequestBuiltinApplication BuiltinView field.Type
                                    | Some(MutViewType _) -> bodyRequestBuiltinApplication BuiltinMutView field.Type
                                    | _ -> field.Type

                            Ok(
                                PlaceBinding.project range resultType receiver field.FieldId
                                |> fieldAliasStep field.Type
                            )
                | BracketExpression(_, _, _) ->
                    Error(
                        diagnostic
                            "SEM079"
                            bodyTree
                            range
                            "bracket suffix is neither a generic application nor an index"
                    )
                | IsExpression(subject, negated, pattern, _) ->
                    let before = localNames ()

                    match bindWithoutExpected bindExpression subject with
                    | Error problem -> Error problem
                    | Ok subject when isBox subject.Type ->
                        Error(
                            diagnostic
                                "SEM153"
                                bodyTree
                                range
                                $"{storageName subject.Type} pattern subject requires owner provenance"
                        )
                    | Ok subject ->
                        (if externalSealedPattern subject.Type && patternExtractsPayloadTake pattern then
                             Error(
                                 diagnostic
                                     "SEM190"
                                     bodyTree
                                     range
                                     "sealed aggregate pattern extraction is module-owned"
                             )
                         else
                             bindPattern subject.Type false pattern
                             |> Result.bind (fun bound ->
                                 if externalSealedPattern subject.Type && patternExtractsNonCopyPayload bound then
                                     Error(
                                         diagnostic
                                             "SEM190"
                                             bodyTree
                                             range
                                             "sealed aggregate pattern extraction is module-owned"
                                     )
                                 else
                                     match patternTemporaryProblem true negated subject [ bound ] with
                                     | Some problem -> Error problem
                                     | None ->
                                         unreachableAlternativeMembers subject.Type [] pattern bound
                                         |> bodyState.Errors.AddRange

                                         Ok bound))
                        |> Result.bind (fun pattern ->
                            if negated && (BoundFlow.patternLocals pattern |> List.isEmpty |> not) then
                                restoreLocals before

                                Error(
                                    diagnostic
                                        "SEM048"
                                        bodyTree
                                        range
                                        "negated is bindings require a standalone if without else"
                                )
                            else
                                let subjectLocal, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next
                                let resultLocal, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next

                                Ok
                                    { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal, negated)
                                      Type = builtins.Bool
                                      Origin = range })
                | MatchExpression(subjectSyntax, arms, _) ->
                    // A value `if` shares the match join; its diagnostics name the `if`.
                    let valueIf = ValueIfSyntax.isValueIf subjectSyntax
                    let construct = if valueIf then "if" else "match"
                    let branchNoun = if valueIf then "if branch" else "arm"

                    match
                        bindWithoutExpected bindExpression subjectSyntax
                        |> Result.bind (fun subject ->
                            match aliasSubject subject with
                            | Some alias -> Ok(alias, true)
                            | None when patternBorrowsField true subjectSyntax subject (arms |> List.map _.Pattern) ->
                                let exclusive = exclusiveFieldLoan subjectSyntax subject

                                bindExpected (fieldLoanType exclusive subject) bindExpression subjectSyntax
                                |> Result.map (fun view -> view, exclusive)
                            | None -> Ok(subject, false))
                    with
                    | Error problem -> Error problem
                    | Ok(subject, _) when isBox subject.Type ->
                        Error(
                            diagnostic
                                "SEM153"
                                bodyTree
                                range
                                $"{storageName subject.Type} match subject requires owner provenance"
                        )
                    | Ok(subject, exclusive) ->
                        let boundArms = ResizeArray<int * BoundMatchArm>()
                        // Every arm whose pattern bound, whatever its condition or value did:
                        // coverage is a property of the patterns, so a failed arm value never
                        // leaves its pattern uncovered (no SEM065 cascade).
                        let armPatterns = ResizeArray<int * BoundPattern * bool * TextRange>()
                        let armProblems = Dictionary<int, Diagnostic list>()
                        let mutable patternFailed = false
                        let mutable armFailed = false
                        let outer = localNames ()
                        let initial = availability outer
                        let initialUses = bodyState.ArmedUses
                        let armStates = ResizeArray<Map<string, bool>>()
                        let armUses = ResizeArray<Map<LocalId, CleanupId>>()
                        let armBorrowing = Dictionary<int, bool>()
                        let outerLocalIds = bodyState.Locals.Values |> Seq.map _.Id |> Set.ofSeq
                        let heldToken = heldTokenField subjectSyntax
                        let mutable heldTokenArms = heldToken

                        // Through an exclusive field loan the arm scope types each binding as
                        // the MutView it is stored as; a binding is named as its payload
                        // (fieldAliasUse), so its evidence is the payload type.
                        let aliasEvidence typeId =
                            match tryDefinition typeId |> Option.map _.Kind with
                            | Some(MutViewType payload) when exclusive -> payload
                            | _ -> typeId

                        let rec armEvidence allowIntegerDefault =
                            let queries = discoveryQueries ()
                            let locals = discoveryLocals ()

                            let discover =
                                if allowIntegerDefault then
                                    ExpressionInference.discoverExpression
                                else
                                    ExpressionInference.discoverExpressionWithoutIntegerDefaults

                            arms
                            |> List.map (fun arm ->
                                let scope =
                                    PatternBinding.armEvidence
                                        queries.CheckWork
                                        queries.Definition
                                        queries.View
                                        (queries.ResolveAnnotation queries.RuntimeNames Map.empty)
                                        locals
                                        subject.Type
                                        arm.Pattern

                                let queries =
                                    { queries with
                                        RuntimeNames =
                                            PatternBinding.foldBindings
                                                queries.CheckWork
                                                (fun names name -> Set.add name.Text names)
                                                queries.RuntimeNames
                                                arm.Pattern }

                                discover queries scope None arm.Value
                                |> Result.toOption
                                |> Option.flatten
                                // A Never arm never selects the result type.
                                |> Option.filter (isNeverType >> not)
                                |> Option.map aliasEvidence)
                            |> readCopyViewAnchors

                        // A view of a Copy payload joins a sibling that is not that view (a
                        // literal, a value) as its payload, the way an arm bound against the
                        // payload reads it (`adaptExpected`); when every result-producing arm
                        // is that view, the match stays a view.
                        and readCopyViewAnchors (evidence: TypeId option list) =
                            let producing =
                                List.zip arms evidence
                                |> List.filter (fun (arm, _) ->
                                    match arm.Value with
                                    | FailExpression _
                                    | PanicExpression _
                                    | TrapExpression _ -> false
                                    | _ -> true)
                                |> List.map (fun (arm, result) ->
                                    PatternBinding.joinProducer declarationState.CheckInferenceWork arm.Value result)

                            let adapt =
                                PatternBinding.copyViewJoinAdapter
                                    declarationState.CheckInferenceWork
                                    tryDefinition
                                    isCopy
                                    producing

                            evidence |> List.map (Option.bind adapt)

                        // Delayed integer defaulting: arm results are one join, like array
                        // elements. The expected type, else the first arm with a concrete type
                        // before any default (a typed local, call result or nominal value),
                        // anchors every arm, so an integer-literal arm adopts it in either
                        // source order and a conflicting typed arm is reported at that arm.
                        // Tuple components are gathered first: an unresolved literal in
                        // one position cannot hide fixed evidence in another position or
                        // let a later fully typed tuple change the first component anchor.
                        // Otherwise a nominal arm solved through the default batch anchors
                        // its contextual siblings. Without either, arms whose type discovery
                        // cannot see bind first, so their fixed type anchors the literal
                        // arms before those default to i32. Never arms anchor nothing.
                        // Diagnostics keep source order.
                        let inferredAnchor, bindingOrder =
                            let sourceOrder = List.indexed arms

                            match bodyState.ExpectedType with
                            | Some expected -> Some expected, sourceOrder
                            | None ->
                                let queries = discoveryQueries ()
                                let locals = discoveryLocals ()

                                let fixedAnchor =
                                    arms
                                    |> List.map (fun arm ->
                                        PatternBinding.armEvidence
                                            queries.CheckWork
                                            queries.Definition
                                            queries.View
                                            (queries.ResolveAnnotation queries.RuntimeNames Map.empty)
                                            locals
                                            subject.Type
                                            arm.Pattern,
                                        arm.Pattern,
                                        arm.Value)
                                    |> fun arms -> ExpressionInference.discoverTupleJoinAnchor queries arms range
                                    |> Result.toOption
                                    |> Option.flatten
                                    |> Option.orElseWith (fun () -> armEvidence false |> List.choose id |> List.tryHead)

                                match fixedAnchor with
                                | Some anchor -> Some anchor, sourceOrder
                                | None ->
                                    let defaulted = armEvidence true

                                    match
                                        defaulted
                                        |> List.choose id
                                        |> List.tryFind (
                                            PatternBinding.nominalAnchor queries.CheckWork queries.Definition
                                        )
                                    with
                                    | Some anchor -> Some anchor, sourceOrder
                                    | None ->
                                        let undiscovered = defaulted |> List.map Option.isNone
                                        None, sourceOrder |> List.sortBy (fun (index, _) -> not undiscovered[index])

                        let mutable inferredArmType = inferredAnchor
                        // Outer context is checked by its consumer, which may adapt an arm
                        // (a callable that satisfies the expected contract); only an anchor the
                        // arms supplied themselves makes a differing arm a conflict here.
                        let armAnchored = bodyState.ExpectedType.IsNone

                        let terminalRoot = PatternBinding.terminalRoot isNeverType

                        // A value `if` condition is an ordinary condition (PR67 review P4): it is
                        // bound once, before either branch whatever their binding order, and both
                        // branches start from its state; its is-bindings scope only the then
                        // branch. A match guard instead starts every arm from the subject state.
                        let valueIfCondition =
                            match arms with
                            | thenArm :: _ when valueIf && thenArm.Condition.IsSome ->
                                let beforeCondition = localNames ()
                                let bound = bindCondition thenArm.Condition.Value

                                bound
                                |> Result.iter (fun value ->
                                    retireMatchedOwners false value.Origin value (matchedOwners value))

                                let introduced =
                                    bodyState.Locals
                                    |> Seq.filter (fun pair -> not (beforeCondition.Contains pair.Key))
                                    |> Seq.map (fun pair -> pair.Key, pair.Value)
                                    |> List.ofSeq

                                restoreLocals beforeCondition
                                Some(bound, introduced, availability outer, bodyState.ArmedUses)
                            | _ -> None

                        let armStart, armStartUses =
                            match valueIfCondition with
                            | Some(_, _, state, uses) -> state, uses
                            | None -> initial, initialUses

                        for index, arm in bindingOrder do
                            let firstProblem = bodyState.Errors.Count
                            restoreAvailability armStart
                            bodyState.ArmedUses <- armStartUses

                            match
                                if externalSealedPattern subject.Type && patternExtractsPayloadTake arm.Pattern then
                                    Error(
                                        diagnostic
                                            "SEM190"
                                            bodyTree
                                            arm.Range
                                            "sealed aggregate pattern extraction is module-owned"
                                    )
                                elif
                                    (PlaceBinding.isView (tryDefinition subject.Type) || borrowedBound subject)
                                    && patternHasTake arm.Pattern
                                then
                                    // A borrowed subject lends its payloads (BA10); it has none to give.
                                    Error(
                                        diagnostic
                                            "SEM207"
                                            bodyTree
                                            arm.Range
                                            "explicit pattern take requires an owned scrutinee"
                                    )
                                else
                                    bindPattern subject.Type true arm.Pattern
                                    |> Result.bind (fun pattern ->
                                        if
                                            externalSealedPattern subject.Type && patternExtractsNonCopyPayload pattern
                                        then
                                            Error(
                                                diagnostic
                                                    "SEM190"
                                                    bodyTree
                                                    arm.Range
                                                    "sealed aggregate pattern extraction is module-owned"
                                            )
                                        else
                                            Ok pattern)
                            with
                            | Error problem ->
                                patternFailed <- true
                                armFailed <- true
                                bodyState.Errors.Add problem
                            | Ok pattern ->
                                armPatterns.Add(index, pattern, arm.Condition.IsSome, arm.Range)
                                // A borrowed subject lends every binding (PR70 typed arms); a held
                                // write-token subject reborrows its token bindings (PR69).
                                PatternBinding.borrowBindings
                                    bodyState
                                    outerLocalIds
                                    (borrowedBound subject, heldToken)
                                    isWriteToken

                                recordLentPatternLocals outerLocalIds (borrowedBound subject)

                                registerFieldAliases exclusive pattern

                                heldTokenArms <-
                                    heldTokenArms
                                    && not (patternHasTake arm.Pattern)
                                    && not (ownedPatternBinding pattern)

                                let previousPatternOwners = bodyState.PatternOwners
                                let previousPatternSubjects = bodyState.RepresentedPatternSubjects

                                bodyState.PatternOwners <-
                                    Set.union bodyState.PatternOwners (Set.ofList (BoundFlow.patternLocals pattern))

                                if consumesCompleteOwner true subject.Type pattern then
                                    match subject.Kind with
                                    | BoundLocal local
                                    | BoundTransfer(true, _, { Kind = BoundLocal local }) ->
                                        bodyState.RepresentedPatternSubjects <-
                                            Set.add local bodyState.RepresentedPatternSubjects
                                    | _ -> ()

                                let condition =
                                    match valueIfCondition with
                                    | Some(bound, introduced, _, _) when index = 0 ->
                                        for name, binding in introduced do
                                            BodyState.setLocal bodyState name binding

                                        Some bound
                                    | Some _ -> None
                                    | None ->
                                        let condition = arm.Condition |> Option.map bindCondition

                                        condition
                                        |> Option.iter (
                                            Result.iter (fun value ->
                                                retireMatchedOwners false value.Origin value (matchedOwners value))
                                        )

                                        condition

                                let afterCondition = availability outer

                                let negatedConditionBindings =
                                    condition
                                    |> Option.bind Result.toOption
                                    |> Option.exists (fun value ->
                                        not (negatedPatternLocals value |> List.distinct).IsEmpty)

                                let conditionOwners =
                                    bodyState.Locals
                                    |> Seq.choose (fun (KeyValue(name, local)) ->
                                        if outer.Contains name then None else Some local.Id)
                                    |> Set.ofSeq

                                bodyState.PatternOwners <- Set.union bodyState.PatternOwners conditionOwners

                                if
                                    BoundFlow.patternLocals pattern
                                    |> List.exists (fun local ->
                                        bodyState.Locals.Values
                                        |> Seq.exists (fun binding -> binding.Id = local && not binding.Available))
                                then
                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM126"
                                            bodyTree
                                            arm.Range
                                            $"{construct} condition cannot retire a pattern binding"
                                    )

                                if
                                    armStart
                                    |> Map.exists (fun name available -> available && not afterCondition[name])
                                then
                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM126"
                                            bodyTree
                                            arm.Range
                                            $"{construct} condition cannot retire an outer binding"
                                    )

                                let value =
                                    if negatedConditionBindings then
                                        restoreLocals outer

                                        Error(
                                            diagnostic
                                                "SEM048"
                                                bodyTree
                                                arm.Range
                                                "negated is bindings require a standalone if without else"
                                        )
                                    else
                                        (match inferredArmType with
                                         | Some expected -> bindExpected expected bindExpression arm.Value
                                         | None -> bindExpression arm.Value)
                                        |> Result.bind (bindArmResult arm.Value)

                                match condition with
                                | Some(Ok condition) when condition.Type <> builtins.Bool ->
                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM061"
                                            bodyTree
                                            condition.Origin
                                            (if valueIf then
                                                 "if condition must be bool"
                                             else
                                                 "match arm condition must be bool")
                                    )
                                | Some(Error problem) -> bodyState.Errors.Add problem
                                | _ -> ()

                                match value with
                                | Error problem ->
                                    armFailed <- true
                                    bodyState.Errors.Add problem
                                | Ok value when
                                    armAnchored
                                    && inferredArmType |> Option.exists ((<>) value.Type)
                                    && not (terminalRoot value)
                                    && not (BoundFlow.expressionDivergesWithFacts isNeverType value)
                                    ->
                                    // The one exact conflict of the join, at the conflicting arm.
                                    armFailed <- true

                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM064"
                                            bodyTree
                                            value.Origin
                                            $"{branchNoun} result has the wrong type: {typeMismatch inferredArmType.Value value.Type}"
                                    )
                                | Ok value ->
                                    if
                                        inferredArmType.IsNone
                                        && not (terminalRoot value)
                                        && not (isNeverType value.Type)
                                    then
                                        inferredArmType <- Some value.Type

                                    if
                                        not (BoundFlow.expressionDivergesWithFacts isNeverType value)
                                        && not (
                                            condition
                                            |> Option.exists (
                                                Result.toOption
                                                >> Option.exists (BoundFlow.expressionDivergesWithFacts isNeverType)
                                            )
                                        )
                                    then
                                        let outgoing =
                                            match value.Kind with
                                            | BoundLocal local
                                            | BoundTransfer(false, _, { Kind = BoundLocal local }) -> Some local
                                            | _ -> None

                                        let armOwners = Set.difference bodyState.PatternOwners previousPatternOwners

                                        validatePatternExit armOwners outgoing arm.Range

                                        armStates.Add(availability outer)
                                        armUses.Add bodyState.ArmedUses
                                        armBorrowing[index] <- not (isCopy value.Type) && borrowedBound value

                                    boundArms.Add(
                                        index,
                                        { Pattern = pattern
                                          Selection =
                                            match arm.Pattern with
                                            | TypeAscribedPattern(_, _, annotation, _) ->
                                                bodyResolveType (BodyState.constantScope bodyState) (Some annotation)
                                                |> Result.toOption
                                            | _ -> None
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
                            // Arms may bind out of source order; their diagnostics keep it.
                            armProblems[index] <-
                                List.ofSeq (
                                    bodyState.Errors.GetRange(firstProblem, bodyState.Errors.Count - firstProblem)
                                )

                            bodyState.Errors.RemoveRange(firstProblem, bodyState.Errors.Count - firstProblem)

                        for index in 0 .. arms.Length - 1 do
                            match armProblems.TryGetValue index with
                            | true, problems -> bodyState.Errors.AddRange problems
                            | false, _ -> ()

                        // Coverage in source order through the one coverage owner: an arm that
                        // earlier unconditioned arms leave unreachable is SEM062; conditioned
                        // arms are checked but never cover.
                        let coverageSpace =
                            PatternCoverage.definitionSpace builtins tryDefinition bodyIsLocalType

                        let coverageRows = ResizeArray<CoveragePattern>()
                        let unreachableArms = HashSet<int>()

                        for index, pattern, conditioned, armRange in
                            armPatterns |> Seq.sortBy (fun (index, _, _, _) -> index) do
                            unreachableAlternativeMembers
                                subject.Type
                                (List.ofSeq coverageRows)
                                arms[index].Pattern
                                pattern
                            |> bodyState.Errors.AddRange

                            let pattern = PatternCoverage.ofBound pattern

                            if
                                not (
                                    PatternCoverage.reachable
                                        declarationState.CheckInferenceWork
                                        coverageSpace
                                        subject.Type
                                        (List.ofSeq coverageRows)
                                        pattern
                                )
                            then
                                unreachableArms.Add index |> ignore
                                bodyState.Errors.Add(diagnostic "SEM062" bodyTree armRange "unreachable match arm")
                            elif not conditioned then
                                coverageRows.Add pattern

                        let boundArms =
                            boundArms
                            |> Seq.sortBy fst
                            |> Seq.filter (fst >> unreachableArms.Contains >> not)
                            |> Seq.map snd
                            |> ResizeArray

                        restoreAvailability initial
                        bodyState.ArmedUses <- initialUses

                        if armStates.Count > 0 then
                            if armUses |> Seq.exists ((<>) armUses[0]) then
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM169"
                                        bodyTree
                                        range
                                        $"resource ownership differs across {construct} join"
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
                                            bodyTree
                                            range
                                            $"incoming ownership differs across {construct} join"
                                    )

                                bodyState.Locals[name].Available <- armStates |> Seq.forall (fun state -> state[name]))

                        if boundArms.Count = 0 && armFailed then
                            // Every arm already failed with its own diagnostic; that is the error,
                            // not a cascading "no valid arm".
                            let problem = bodyState.Errors[bodyState.Errors.Count - 1]
                            bodyState.Errors.RemoveAt(bodyState.Errors.Count - 1)
                            Error problem
                        elif boundArms.Count = 0 then
                            Error(diagnostic "SEM063" bodyTree range "match must have at least one valid arm")
                        else
                            let resultType =
                                boundArms
                                |> Seq.tryFind (fun arm -> not (terminalRoot arm.Value))
                                |> Option.map (fun arm -> arm.Value.Type)
                                |> Option.defaultValue boundArms[0].Value.Type

                            let resultArms =
                                boundArms
                                |> Seq.map (fun arm ->
                                    if terminalRoot arm.Value && not (isNeverType arm.Value.Type) then
                                        { arm with
                                            Value = { arm.Value with Type = resultType } }
                                    else
                                        arm)
                                |> Seq.toList

                            let differing =
                                resultArms
                                |> List.tryFind (fun arm ->
                                    arm.Value.Type <> resultType && not (terminalRoot arm.Value))

                            if differing.IsSome then
                                let what = if valueIf then "if branches" else "match arms"

                                Error(
                                    diagnostic
                                        "SEM064"
                                        bodyTree
                                        range
                                        $"{what} must have the same result type: {typeMismatch resultType differing.Value.Value.Type}"
                                )
                            else
                                // A failed arm pattern might have covered the rest; its own
                                // diagnostic is the error, not a cascading SEM065.
                                let missing =
                                    if patternFailed then
                                        None
                                    else
                                        PatternCoverage.missing
                                            declarationState.CheckInferenceWork
                                            coverageSpace
                                            subject.Type
                                            (List.ofSeq coverageRows)

                                if missing.IsSome then
                                    Error(
                                        diagnostic
                                            "SEM065"
                                            bodyTree
                                            range
                                            $"match is not exhaustive: missing {missing.Value}"
                                    )
                                elif
                                    isBox resultType
                                    && (resultArms |> List.exists (fun arm -> not (terminalRoot arm.Value)))
                                then
                                    // Diverging arms never yield a second Box owner; fail-only catch
                                    // uses this match only to bind the error local.
                                    Error(
                                        diagnostic
                                            "SEM152"
                                            bodyTree
                                            range
                                            $"{storageName resultType}-valued match requires owner provenance"
                                    )
                                else
                                    let aggregateOwner =
                                        not (isCopy subject.Type)
                                        && not (borrowedBound subject)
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
                                            |> List.forall (fun arm ->
                                                consumesCompleteOwner false subject.Type arm.Pattern))

                                    let cleanupSafeOwner =
                                        completeOwner
                                        && (resultArms
                                            |> List.forall (fun arm ->
                                                consumesCompleteOwner true subject.Type arm.Pattern))

                                    let partialOwner =
                                        aggregateOwner
                                        && not completeOwner
                                        && (resultArms
                                            |> List.exists (fun arm -> PatternBinding.patternHasBinding arm.Pattern))

                                    let retire (local: LocalBinding) =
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

                                    let temporaryProblem =
                                        patternTemporaryProblem false false subject (resultArms |> List.map _.Pattern)

                                    let boundSubject =
                                        if heldTokenArms && not (PlaceBinding.isView (tryDefinition subject.Type)) then
                                            // The field stays with its holder; write tokens reborrow.
                                            Ok subject
                                        elif completeOwner && not cleanupSafeOwner then
                                            Error(
                                                diagnostic
                                                    "SEM170"
                                                    bodyTree
                                                    range
                                                    "aggregate pattern cannot bypass an exact cleanup owner"
                                            )
                                        elif partialOwner then
                                            Error(
                                                diagnostic
                                                    "SEM207"
                                                    bodyTree
                                                    range
                                                    "partial non-Copy aggregate decomposition has no residual owner"
                                            )
                                        elif temporaryProblem.IsSome then
                                            Error temporaryProblem.Value
                                        elif completeOwner then
                                            match subject.Kind with
                                            | BoundTransfer(true, _, { Kind = BoundLocal _ }) -> Ok subject
                                            | _ when ownsFreshResult subject -> Ok subject
                                            | _ ->
                                                match BindingModel.ungroupPlace subjectSyntax with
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
                                                                bodyTree
                                                                name.Range
                                                                "consuming aggregate match requires Take authority"
                                                        )
                                                    else
                                                        StorageBinding.transferOwner
                                                            bodyTree
                                                            bodyState
                                                            name
                                                            subject.Origin
                                                            subject
                                                            local
                                                | _ ->
                                                    Error(
                                                        diagnostic
                                                            "SEM207"
                                                            bodyTree
                                                            range
                                                            "consuming aggregate match requires an owned local subject"
                                                    )
                                        elif aggregateOwner then
                                            Ok subject
                                        else
                                            match subjectSyntax with
                                            | NameExpression name when
                                                bodyState.Locals.ContainsKey name.Text && not (isCopy subject.Type)
                                                ->
                                                let local = bodyState.Locals[name.Text]

                                                // A BA10 exclusive alias is matched in place
                                                // through its MutView (aliasSubject); it stays. A
                                                // borrowed subject (a Look parameter) lends its
                                                // payloads and is never retired by the match.
                                                if
                                                    local.Available
                                                    && not (bodyState.FieldAliases.Contains local.Id)
                                                    && not (borrowedBound subject)
                                                then
                                                    retire local |> ignore

                                                Ok subject
                                            | _ -> Ok subject

                                    boundSubject
                                    |> Result.bind (
                                        PatternBinding.publishMatchResult
                                            bodyState
                                            bodyTree
                                            range
                                            armBorrowing
                                            unreachableArms
                                            borrowedResultLocals
                                            resultType
                                            resultArms
                                    )
                | InvalidExpression _ -> Error(diagnostic "SEM020" bodyTree range "invalid expression")

            and bindTransfer expectedTransferType syntax : Result<BoundExpression, Diagnostic> =
                bindTransferInto ValueDestination expectedTransferType syntax

            and bindTransferInto destination expectedTransferType syntax : Result<BoundExpression, Diagnostic> =
                if bodyIsOpaqueReturn expectedTransferType then
                    match syntax with
                    | PassingExpression(_, _, range) ->
                        Error(
                            diagnostic
                                "SEM183"
                                bodyTree
                                range
                                "explicit transfer into an opaque return requires projected owner disposition"
                        )
                    | _ ->
                        bindWithoutExpected bindExpression syntax
                        |> Result.bind (bodyBindOpaqueReturn expectedTransferType)
                else
                    bindOrdinaryTransferInto destination expectedTransferType None syntax

            and bindOrdinaryTransfer expectedTransferType boundOperand syntax : Result<BoundExpression, Diagnostic> =
                bindOrdinaryTransferInto ValueDestination expectedTransferType boundOperand syntax

            // Arm results obey ordinary transfer rules for active use owners as well as
            // non-Copy projections. An unmarked active use needs explicit take (SEM120);
            // pattern-owned results keep their existing disposition. Field-owner retirement
            // cannot be placed in an arm (HIR048), while write-token projections reborrow.
            and bindArmResult syntax (value: BoundExpression) : Result<BoundExpression, Diagnostic> =
                let place = BindingModel.ungroupPlace syntax

                let activeUse =
                    value.Kind.IsBoundLocal
                    && (BoundFlow.expressionLocals value
                        |> List.exists (fun local -> Map.containsKey local bodyState.ArmedUses))

                if
                    isCopy value.Type
                    || (Seq.isEmpty (PlaceBinding.fieldReceivers value) && not activeUse)
                    || isWriteTokenFieldProjection value.Type place value
                then
                    Ok value
                else
                    let owner = wholeOwnerFieldRoot place |> Option.map snd
                    let availableBefore = owner |> Option.exists _.Available
                    let retirementsBefore = owner |> Option.map _.Retirements
                    let armedBefore = bodyState.ArmedUses

                    bindOrdinaryTransferInto ValueDestination value.Type (Some value) syntax
                    |> Result.bind (fun transferred ->
                        if availableBefore && not (owner |> Option.exists _.Available) then
                            owner.Value.Available <- true
                            owner.Value.Retirements <- retirementsBefore.Value
                            bodyState.ArmedUses <- armedBefore

                            Error(
                                diagnostic
                                    "SEM124"
                                    bodyTree
                                    (expressionRange syntax)
                                    "a match arm result cannot move a field out of its owner"
                            )
                        else
                            Ok transferred)

            and bindOrdinaryTransferInto
                destination
                expectedTransferType
                boundOperand
                syntax
                : Result<BoundExpression, Diagnostic> =
                // Visible transfer reads the value's own MustDrop classification (C6 C).
                let isMustDrop = transferIsMustDrop

                // An assignment statement stores into an existing place. TokenReach follows
                // these stores (as it follows a `let` or `var` of the projection), so only
                // they keep a write-token projection of a borrowed holder on the authority path.
                let placeStore =
                    match destination with
                    | ValueDestination
                    | ResultDestination
                    | BindingInitializer -> false
                    | LocalPlace _
                    | ProjectedPlace -> true

                // `take` names the move of a non-Copy value into a field or an element
                // (ownership.md). A local assignment moves without the marker, and a Copy
                // value is copied; a MustDrop value keeps its visible `take` in every store,
                // so it is the one local assignment operand that admits (and needs) the
                // marker, as when it restores a Change place (A41, ruling K64).
                let takeAdmitted =
                    match syntax with
                    | PassingExpression _ ->
                        match destination with
                        | ValueDestination
                        | ResultDestination
                        | BindingInitializer -> true
                        | LocalPlace _ -> isMustDrop expectedTransferType
                        | ProjectedPlace -> not (isCopy expectedTransferType)
                    // `take … with` and an unmarked operand are not this marker.
                    | _ -> true

                match ArgumentBinding.storageTransferOperand bodyTree syntax with
                | Error problem -> Error problem
                | Ok(true, _) when not takeAdmitted ->
                    Error(
                        diagnostic
                            "SEM118"
                            bodyTree
                            (expressionRange syntax)
                            "take is only valid on an assignment that stores a non-Copy value into a field or an element"
                    )
                | Ok(explicitTake, operand) ->
                    (match boundOperand with
                     | Some value -> Ok value
                     | None ->
                         match operand, tryDefinition expectedTransferType |> Option.map _.Kind with
                         | MemberExpression _, (Some(ViewType _) | Some(MutViewType _)) ->
                             bindExpected expectedTransferType bindExpression operand
                         | MemberExpression _, _ -> bindExpression operand
                         | _ -> bindExpected expectedTransferType bindExpression operand)
                    |> Result.bind (fun value ->
                        let value =
                            if
                                value.Type <> expectedTransferType
                                && callableTypeSatisfies expectedTransferType value.Type
                            then
                                ClosureBinding.refineValue callableTypeSatisfies expectedTransferType value
                            else
                                value

                        let externalFieldAuthority =
                            match value.Kind with
                            | BoundField(receiver, _) ->
                                let owner =
                                    match tryDefinition receiver.Type |> Option.map _.Kind with
                                    | Some(ViewType payload)
                                    | Some(MutViewType payload) -> payload
                                    | _ -> receiver.Type

                                tryDefinition owner
                                |> Option.bind (fun definition ->
                                    if not (bodyIsLocalType owner) then
                                        match definition.Kind with
                                        | OpaqueType _ ->
                                            Some("SEM176", "opaque representation extraction is module-owned")
                                        | _ when definition.Sealed ->
                                            Some("SEM190", "sealed aggregate field extraction is module-owned")
                                        | _ -> None
                                    else
                                        None)
                            | _ -> None

                        let storedOwner =
                            match operand with
                            | NameExpression token ->
                                match bodyState.Locals.TryGetValue token.Text with
                                | true, local -> Some(token, local)
                                | _ -> None
                            | _ -> None

                        let borrowedSource =
                            PlaceBinding.lookParameterRoot bodyState operand
                            || PlaceBinding.borrowedRoot bodyState operand

                        let borrowedJoin = borrowedJoinValue value

                        // A write-token projection in a value position or a whole-local store
                        // is a reborrow: it keeps its holder's authority and does not retire the
                        // holder. A field or element store takes no loan on its source, nor does
                        // a returned token of a holder the exit reclaims, so out of an owned
                        // holder (a Take parameter or a local) it is a move, as for any other
                        // non-Copy field (BF-G4A): it retires a complete owner or is SEM124. Out of a borrowed holder it is the shared downgrade TokenReach
                        // follows, and a Change parameter's token stays lent.
                        let writeTokenFieldProjection =
                            isWriteTokenFieldProjection expectedTransferType operand value
                            && (match destination with
                                | ProjectedPlace ->
                                    borrowedSource || PlaceBinding.changeParameterRoot bodyState operand
                                // A returned token of a holder whose storage the exit reclaims
                                // (its other fields own storage or cleanup) is a move.
                                | ResultDestination ->
                                    borrowedSource
                                    || PlaceBinding.changeParameterRoot bodyState operand
                                    || not (
                                        PlaceBinding.wholeOwnerCandidate bodyState operand
                                        |> Option.exists (fun (_, local, _) ->
                                            requiresOwnedDisposition true local.Type)
                                    )
                                | ValueDestination
                                | BindingInitializer
                                | LocalPlace _ -> true)

                        let wholeOwnerTransfer =
                            if
                                not explicitTake
                                && not writeTokenFieldProjection
                                && not (isFreshProjectedView expectedTransferType value)
                                && not (isCopy expectedTransferType)
                                && not (isMustDrop expectedTransferType)
                            then
                                wholeOwnerFieldRoot operand
                            else
                                None

                        if externalFieldAuthority.IsSome && explicitTake then
                            let diagnosticId, message = externalFieldAuthority.Value
                            Error(diagnostic diagnosticId bodyTree (expressionRange operand) message)
                        elif
                            explicitTake
                            && (match operand with
                                | MemberExpression _ ->
                                    wholeOwnerFieldRoot operand |> Option.isNone
                                    && not (BoundFlow.freshProjection isWriteToken isMustDrop value)
                                | _ -> false)
                        then
                            Error(
                                diagnostic
                                    "SEM124"
                                    bodyTree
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
                                    bodyTree
                                    (expressionRange operand)
                                    "non-Copy field observation through a View cannot transfer ownership"
                            )
                        elif value.Type <> expectedTransferType then
                            let diagnosticId, range, message =
                                match destination with
                                | LocalPlace(name, assignmentRange) ->
                                    "SEM025",
                                    assignmentRange,
                                    $"assignment to '{name}' has the wrong type: {typeMismatch expectedTransferType value.Type}"
                                | ValueDestination
                                | ResultDestination
                                | BindingInitializer
                                | ProjectedPlace ->
                                    "SEM019",
                                    expressionRange syntax,
                                    $"stored value has the wrong type: {typeMismatch expectedTransferType value.Type}"

                            Error
                                { diagnostic diagnosticId bodyTree range message with
                                    Fixes = []
                                    Notes = callablePermissionNotes expectedTransferType value.Type }
                        elif
                            not (isCopy expectedTransferType)
                            && (borrowedSource || borrowedJoin)
                            // A Look holder's token leaves only as a shared downgrade, and
                            // only into a place store, where TokenReach follows it.
                            && not (placeStore && not explicitTake && writeTokenFieldProjection)
                        then
                            Error(
                                diagnostic
                                    "SEM207"
                                    bodyTree
                                    (expressionRange operand)
                                    "borrowed value ownership cannot be transferred"
                            )
                        elif wholeOwnerTransfer.IsSome then
                            let token, local = wholeOwnerTransfer.Value

                            StorageBinding.transferOwner bodyTree bodyState token (expressionRange syntax) value local
                        elif
                            not explicitTake
                            && not (isCopy expectedTransferType)
                            && not (Seq.isEmpty (PlaceBinding.fieldReceivers value))
                            && not (isFreshProjectedView expectedTransferType value)
                            && not (BoundFlow.freshProjection isWriteToken isMustDrop value)
                            && not writeTokenFieldProjection
                        then
                            Error(
                                diagnostic
                                    "SEM124"
                                    bodyTree
                                    (expressionRange operand)
                                    "field or element projection cannot be transferred independently"
                            )
                        elif
                            not explicitTake
                            && not (isCopy expectedTransferType)
                            && not (isMustDrop expectedTransferType)
                            && storedOwner.IsSome
                        then
                            // Storing a named non-Copy value, including one of an unproven
                            // generic type, moves it: the binding retires here, so a later use
                            // is SEM117 at that use, as for an explicit `take`.
                            let token, local = storedOwner.Value

                            StorageBinding.transferOwner bodyTree bodyState token (expressionRange syntax) value local
                        elif not explicitTake && not (isMustDrop expectedTransferType) then
                            Ok value
                        elif isCopy expectedTransferType then
                            Ok value
                        else
                            match operand with
                            | MemberExpression _ when explicitTake ->
                                match wholeOwnerFieldRoot operand with
                                | Some(token, local) ->
                                    StorageBinding.transferOwner
                                        bodyTree
                                        bodyState
                                        token
                                        (expressionRange syntax)
                                        value
                                        local
                                | None when BoundFlow.freshProjection isWriteToken isMustDrop value ->
                                    Ok
                                        { value with
                                            Kind = BoundTransfer(false, None, value) }
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM124"
                                            bodyTree
                                            (expressionRange operand)
                                            "field transfer requires consuming its single-field owner"
                                    )
                            | NameExpression token ->
                                match bodyState.Locals.TryGetValue token.Text with
                                | true, local when not local.Available ->
                                    Error(BodyState.retiredUse bodyState bodyTree token)
                                | true, local when explicitTake ->
                                    StorageBinding.transferOwner
                                        bodyTree
                                        bodyState
                                        token
                                        (expressionRange syntax)
                                        value
                                        local
                                | true, local when not (isCopy local.Type) ->
                                    Error(
                                        diagnostic
                                            "SEM120"
                                            bodyTree
                                            token.Range
                                            $"storage transfer of '{token.Text}' requires explicit 'take'"
                                    )
                                | true, _ ->
                                    Ok
                                        { Kind = BoundTransfer(false, None, value)
                                          Type = value.Type
                                          Origin = expressionRange syntax }
                                | _ -> Error(diagnostic "SEM015" bodyTree token.Range $"unknown value '{token.Text}'")
                            // A `match` result transferred here (by an explicit `take`, or as an
                            // implicit MustDrop transfer; also the destructure-and-rebuild `match`
                            // of a with-update) is the value itself: its arms already transfer,
                            // so a second transfer would move it twice.
                            | _ when value.Kind.IsBoundMatch || value.Kind.IsBoundBlockValue -> Ok value
                            | _ ->
                                Ok
                                    { Kind = BoundTransfer(false, None, value)
                                      Type = value.Type
                                      Origin = expressionRange syntax })

            // The value that initializes a fresh local (a `let` or a discard's hidden local).
            // A non-Copy field projection is the ordinary field transfer of BF-G4A (a
            // complete-owner move, a write-token reborrow or a located SEM124), whatever
            // storage the field type owns; a moved whole local keeps the plain load (HIR048
            // admits no whole-local transfer here) and MIR lowering places the move.
            and bindLocalInitializer (boundValue: BoundExpression) (value: ExpressionSyntax) =
                if
                    not (isCopy boundValue.Type)
                    && not (borrowedBound boundValue)
                    && not (Seq.isEmpty (PlaceBinding.fieldReceivers boundValue))
                then
                    bindOrdinaryTransferInto BindingInitializer boundValue.Type (Some boundValue) value
                else
                    match movedInitializerLocal boundValue value with
                    | Some(token, local) ->
                        StorageBinding.transferOwner bodyTree bodyState token (expressionRange value) boundValue local
                        |> Result.map (fun _ -> boundValue)
                    | None -> Ok boundValue

            and bindStatements (loopDepth: int) (statements: StatementSyntax list) : BoundStatement list =
                let outerConstants = BodyState.constantNames bodyState

                try
                    bindStatementSequence loopDepth statements
                finally
                    BodyState.restoreConstants bodyState outerConstants

            and bindStatementSequence (loopDepth: int) (statements: StatementSyntax list) : BoundStatement list =
                let bound = ResizeArray<BoundStatement>()

                for statement in statements do
                    let beforeErrors = bodyState.Errors.Count
                    let next = bindStatement loopDepth statement

                    if
                        next.IsNone
                        && bodyState.Errors.Count > beforeErrors
                        && statementMayDiverge statement
                    then
                        bodyState.IncompleteFlow <- true

                    match statement, next with
                    | TupleBindingStatement _, Some(BoundBlock(declarations, _)) -> declarations |> List.iter bound.Add
                    // A partial move's split (PARTIAL-MOVE-RECLAIM-001) declares its locals in this scope.
                    | BindingStatement _, Some(BoundBlock(declarations, _)) -> declarations |> List.iter bound.Add
                    | _, Some declaration -> bound.Add declaration
                    | _, None -> ()

                bound |> Seq.toList

            and bindNestedStatements loopDepth statements =
                let scope = BodyState.enterNestedScope bodyState

                try
                    bindStatements loopDepth statements
                finally
                    BodyState.leaveNestedScope bodyState scope

            and bindScopedStatements loopDepth statements =
                let before = localNames ()
                let bound = bindNestedStatements loopDepth statements
                restoreLocals before
                bound

            and bindPatternStatements loopDepth isLoop reachable before statements range =
                let _, scope = BodyState.enterPatternScope bodyState isLoop reachable before

                let bound = bindNestedStatements loopDepth statements

                if reachable && not (BoundFlow.sequenceDivergesWithFacts isNeverType bound) then
                    let scopeOwners = Set.difference bodyState.PatternOwners (fst scope)
                    validatePatternExit scopeOwners None range

                BodyState.leavePatternScope bodyState scope
                bound

            and bindStatement (loopDepth: int) (statement: StatementSyntax) : BoundStatement option =
                let retainsOwnerLocal expression =
                    BoundFlow.retainedOwnerLocals isCopy expression
                    |> Seq.exists (fun localId ->
                        bodyState.Locals.Values
                        |> Seq.exists (fun local -> local.Id = localId && isMustDrop local.Type))

                let repeatableClosureGeneration = ClosureBinding.repeatableGeneration loopDepth

                // Source checks name only directly retained values. A completed call's
                // backing comes from its authenticated MIR relations, not every argument
                // evaluated by the call; otherwise an unrelated allocator taints its result.
                let rec scratchBacking (expression: BoundExpression) =
                    let retainsBacking =
                        not (isCopy expression.Type)
                        || (tryDefinition expression.Type
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | ViewType _
                                | MutViewType _
                                | ViewStructType
                                | CallableType _ -> true
                                | _ -> false))

                    if not retainsBacking then
                        None
                    else
                        match expression.Kind with
                        | BoundLocal local ->
                            if bodyState.ActiveScratch.Contains local then
                                Some local
                            else
                                match bodyState.ScratchBackings.TryGetValue local with
                                | true, scratch -> Some scratch
                                | _ -> None
                        | BoundCall _
                        | BoundCallableCall _
                        | BoundInterfaceCall _ -> None
                        // A closure's environment is frame-local: its escape, scratch-backed
                        // captures included, is the MIR export check's (BF-G12, SEM351).
                        | BoundClosedThunk _ -> None
                        | _ -> BoundFlow.expressionChildren expression |> List.tryPick scratchBacking

                let scratchEscapes local expression =
                    scratchBacking expression
                    |> Option.exists (fun scratch ->
                        match bodyState.ScratchRegions.TryGetValue local with
                        | true, regions -> not (regions.Contains scratch)
                        | _ -> true)

                let takeCallable typeId =
                    tryDefinition typeId
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | CallableType contract -> contract.Invocation = Take
                        | _ -> false)

                match statement with
                | ScratchStatement(capacitySyntax, name, body, range) ->
                    match name, bindExpected builtins.USize bindExpression capacitySyntax with
                    | None, _ ->
                        bodyState.Errors.Add(diagnostic "SEM328" bodyTree range "scratch allocator name is missing")
                        None
                    | _, Error problem ->
                        bodyState.Errors.Add problem
                        None
                    | Some name, Ok capacity ->
                        let extent =
                            synchronize (fun () ->
                                ConstantBinding.requestArgument
                                    declarationState.ConstantState
                                    declarationState.TypeCatalog
                                    declarationState.Context
                                    builtins
                                    bodyTree
                                    capacity
                                |> Result.bind (fun (typeId, context) ->
                                    declarationState.Context <- context

                                    match
                                        SemanticTypeCatalog.constantExtent
                                            declarationState.TypeCatalog
                                            builtins
                                            typeId
                                    with
                                    | Some extent -> Ok extent
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM328"
                                                bodyTree
                                                capacity.Origin
                                                "scratch capacity requires a constant usize expression"
                                        )))

                        match extent with
                        | Error problem ->
                            bodyState.Errors.Add problem
                            None
                        | Ok extent ->
                            let before = localNames ()

                            match addLocal name.Text builtins.Allocator false name.Range with
                            | None -> None
                            | Some local ->
                                // The scratch allocator is bound here, not through bindExpression,
                                // so its Panic edge (scratch exhaustion) is classified here by the
                                // same PrimitiveEffect table (BA4, MP1).
                                if
                                    BoundOperation.expressionEffect
                                        (fun typeId ->
                                            bodyTryFixedArray typeId
                                            |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                                        (BoundScratchAllocator(local, extent))
                                    |> Option.exists PrimitiveEffect.mayPanic
                                then
                                    exitEdgeDiagnostics PatternBinding.PanicEdge range
                                    |> List.iter bodyState.Errors.Add

                                    recordClosureTakeCandidates AtOperation range

                                let previousScratch = bodyState.ActiveScratch
                                bodyState.ActiveScratch <- Set.add local previousScratch

                                let statements = bindNestedStatements loopDepth body

                                bodyState.ActiveScratch <- previousScratch
                                restoreLocals before

                                Some(
                                    BoundBlock(
                                        BoundLocalDeclaration(
                                            local,
                                            false,
                                            { Kind = BoundScratchAllocator(local, extent)
                                              Type = builtins.Allocator
                                              Origin = range },
                                            range
                                        )
                                        :: statements,
                                        range
                                    )
                                )
                | UnsafeStatement(reason, body, range) ->
                    match reason with
                    | None -> None
                    | Some reason ->
                        match ForeignExpressionBinding.unsafeReason bodyTree reason with
                        | Error problem ->
                            bodyState.Errors.Add problem
                            None
                        | Ok text ->
                            let previous = bodyState.ActiveUnsafeReason
                            bodyState.ActiveUnsafeReason <- Some text

                            try
                                Some(BoundBlock(bindScopedStatements loopDepth body, range))
                            finally
                                bodyState.ActiveUnsafeReason <- previous
                | UseStatement(name, annotation, initializer, range) ->
                    // `use name: Type = expression;` gives the initializer its expected type,
                    // as `let` does (CE6); the binding then follows the unannotated rules.
                    let declared =
                        annotation
                        |> Option.map (fun syntax -> bodyResolveType (BodyState.constantScope bodyState) (Some syntax))

                    let bindInitial syntax =
                        match declared with
                        | Some(Ok type') ->
                            withExpectedOrigin (annotation |> Option.map _.Range) (fun () ->
                                bindExpected type' bindExpression syntax)
                        | _ -> bindExpression syntax

                    let boundInitializer =
                        match declared with
                        | Some(Error problem) -> Error problem
                        | _ ->
                            match initializer with
                            | PassingExpression(Take, operand, _) ->
                                bindInitial operand
                                |> Result.bind (fun value -> bindOrdinaryTransfer value.Type (Some value) initializer)
                            | _ -> bindInitial initializer
                            |> Result.bind (fun value ->
                                match declared, name with
                                | Some(Ok type'), Some name when type' <> value.Type ->
                                    Error(
                                        diagnostic
                                            "SEM022"
                                            bodyTree
                                            range
                                            $"binding '{name.Text}' initializer has the wrong type: {typeMismatch type' value.Type}"
                                    )
                                | _ -> Ok value)

                    // A rejected resource binding poisons its name; see BodyState.poison.
                    let reject problem =
                        bodyState.Errors.Add problem
                        name |> Option.iter (fun name -> BodyState.poison bodyState name.Text)
                        None

                    match name, boundInitializer with
                    | None, _ ->
                        bodyState.Errors.Add(diagnostic "SEM023" bodyTree range "resource binding name is missing")
                        None
                    | _, Error problem -> reject problem
                    | Some _, Ok value when
                        not (transferIsMustDrop value.Type)
                        && (tryDefinition value.Type
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | CallableType contract -> contract.Invocation = Take
                                | _ -> false)
                            |> not)
                        ->
                        reject (diagnostic "SEM164" bodyTree range "use requires a MustDrop initializer")
                    | Some _, Ok value when retainsOwnerLocal value ->
                        reject (diagnostic "SEM171" bodyTree range "use initializer must create a fresh owner")
                    | Some name, Ok value ->
                        let callable = takeCallable value.Type

                        match
                            if callable then
                                Ok None
                            else
                                bodyResolveCleanupAt (Some range) value.Type
                        with
                        | Error problem -> reject problem
                        | Ok None when not callable ->
                            reject (diagnostic "SEM165" bodyTree range "use requires one exact @cleanup method")
                        | Ok cleanup ->
                            let bound = BodyState.bindUse bodyTree bodyState name value range cleanup

                            // A `use` binding is immutable, so it records its initializer
                            // as a `let` does: the default-noop value proof and callable
                            // adoption follow a `must_drop` callable through `use` (CE5,
                            // CE6), the binding a `must_drop` callable local needs.
                            if bound.IsSome then
                                bodyState.Locals[name.Text].NoopEvidence <- Some value

                            bound
                | TupleBindingStatement(kind, names, valueSyntax, range) ->
                    // A rejected tuple binding poisons each element name; see BodyState.poison.
                    let reject problem =
                        bodyState.Errors.Add problem
                        names |> List.iter (fun name -> BodyState.poison bodyState name.Text)
                        None

                    match bindExpression valueSyntax with
                    | Error problem -> reject problem
                    | Ok value ->
                        match
                            ConstructionBinding.tupleBindingShape
                                bodyTree
                                range
                                kind
                                names.Length
                                value
                                (tryDefinition value.Type)
                        with
                        | Error problem -> reject problem
                        | Ok(elements, fields, mutableElements) ->
                            match letInitializerProblem range value with
                            | Some problem -> reject problem
                            | None ->
                                // A tuple bound from borrowed storage (a Look parameter or a
                                // borrowed binding) lends its elements, exactly as `let x = p`
                                // does: each non-Copy element binding is borrowed (a `take`
                                // of it is SEM207) and the source is not retired.
                                // Such a place is projected directly, without a hidden local.
                                let borrowed = not (isCopy value.Type) && borrowedBound value

                                let place expression =
                                    (BoundFlow.placeRoot expression).IsSome
                                    && not (BoundFlow.throughIndex expression)

                                // An owned non-Copy tuple local moves into the binding: the
                                // name is retired here, so a later use is SEM117.
                                let moved =
                                    match BindingModel.ungroupPlace valueSyntax, value.Kind with
                                    | NameExpression token, BoundLocal _ when
                                        not borrowed
                                        && not (isCopy value.Type)
                                        && bodyState.Locals.ContainsKey token.Text
                                        ->
                                        StorageBinding.transferOwner
                                            bodyTree
                                            bodyState
                                            token
                                            range
                                            value
                                            bodyState.Locals[token.Text]
                                        |> Result.map ignore
                                    // A move out of a field of an owned place needs place analysis
                                    // (as `take s.P` does): located SEM124.
                                    | _, BoundField _ when not borrowed && not (isCopy value.Type) ->
                                        Error(
                                            diagnostic
                                                "SEM124"
                                                bodyTree
                                                range
                                                "a tuple binding cannot move a tuple out of a field; destructure the owner with a match"
                                        )
                                    | _ -> Ok()

                                match moved with
                                | Error problem -> reject problem
                                | Ok() ->
                                    let tupleValue, declarations =
                                        BodyState.bindTupleLocals
                                            bodyTree
                                            bodyState
                                            range
                                            names
                                            elements
                                            fields
                                            mutableElements
                                            (borrowed && place value)
                                            value

                                    let elementLocals =
                                        declarations
                                        |> List.choose (function
                                            | BoundLocalDeclaration(local, _, _, _) -> Some local
                                            | _ -> None)

                                    if borrowed then
                                        bodyState.Locals.Values
                                        |> Seq.filter (fun binding ->
                                            List.contains binding.Id elementLocals && not (isCopy binding.Type))
                                        |> Seq.iter (fun binding -> binding.Borrowed <- true)

                                    Some(
                                        ConstructionBinding.completeTupleBinding
                                            range
                                            (isCopy value.Type || borrowed)
                                            tupleValue
                                            declarations
                                    )
                | ConstantStatement syntax ->
                    match syntax.Name with
                    | Some name when
                        bodyState.Locals.ContainsKey name.Text
                        || BodyState.isPoisoned bodyState name.Text
                        || bodyState.LocalConstants.ContainsKey name.Text
                        ->
                        bodyState.Errors.Add(
                            diagnostic "SEM011" bodyTree name.Range $"duplicate local binding '{name.Text}'"
                        )
                    | Some name ->
                        let declared =
                            match syntax.Type with
                            | Some annotation ->
                                bodyResolveType (BodyState.constantScope bodyState) (Some annotation)
                                |> Result.map Some
                            | None -> Ok None

                        declared
                        |> Result.bind (fun declared ->
                            (match declared with
                             | Some typeId -> bindExpected typeId bindExpression syntax.Value
                             | None -> bindExpression syntax.Value)
                            |> Result.bind (
                                ConstantBinding.evaluateLocalInitializer
                                    bodyState.ConstantBudget
                                    builtins
                                    describeType
                                    bodyTree
                                    syntax.Range
                                    declared
                            ))
                        |> function
                            | Ok value -> BodyState.addConstant bodyState name.Text value
                            | Error problem -> bodyState.Errors.Add problem
                    | None -> bodyState.Errors.Add(diagnostic "SEM326" bodyTree syntax.Range "constant name is missing")

                    None
                | BindingStatement(kind, Some name, None, valueSyntax, range) when (splitPlan valueSyntax).IsSome ->
                    // PARTIAL-MOVE-RECLAIM-001 (BB2): `let x = o.F;` moves `F` out of `o` while another
                    // field of `o` owns something. As a tuple binding does, `o` moves into a hidden
                    // holder whose fields become locals of this scope: `x` for the moved path and a
                    // hidden local per remaining field (`o.G` reads it), each an ordinary owned local
                    // with its own cleanup on every exit; the emptied holder is then retired, and `o`
                    // is retired whole (a whole use is SEM422).
                    let owner, local, path = (splitPlan valueSyntax).Value

                    let ownerValue =
                        { Kind = BoundLocal local.Id
                          Type = local.Type
                          Origin = owner.Range }

                    match StorageBinding.transferOwner bodyTree bodyState owner range ownerValue local with
                    | Error problem ->
                        bodyState.Errors.Add problem
                        BodyState.poison bodyState name.Text
                        None
                    | Ok _ ->
                        let declarations = ResizeArray<BoundStatement>()
                        let remaining = ResizeArray<string * string>()

                        let holderOf (value: BoundExpression) =
                            let holder, next = SemanticContext.addLocal bodyState.Context
                            bodyState.Context <- next
                            declarations.Add(BoundLocalDeclaration(holder, false, value, range))

                            { Kind = BoundLocal holder
                              Type = value.Type
                              Origin = range }

                        // Every field of a holder is declared, then the emptied holder is retired
                        // (the adjacent shape HIR's and MIR's aggregate retirement authenticate),
                        // and only then is the moved field's own holder split in turn.
                        let rec split (held: BoundExpression) prefix path =
                            match path with
                            | [] -> ()
                            | (definition: SemanticTypeDefinition, moved: SemanticField) :: rest ->
                                let mutable inner = None

                                for field in definition.Fields do
                                    let fieldValue =
                                        { Kind = BoundField(held, field.FieldId)
                                          Type = field.Type
                                          Origin = range }

                                    if field.FieldId = moved.FieldId then
                                        match rest with
                                        | [] ->
                                            addLocal name.Text field.Type (kind = Mutable) name.Range
                                            |> Option.iter (fun id ->
                                                declarations.Add(
                                                    BoundLocalDeclaration(id, (kind = Mutable), fieldValue, range)
                                                ))
                                        | _ -> inner <- Some(holderOf fieldValue, prefix + field.Name + ".", rest)
                                    else
                                        let hidden = splitHiddenName owner (prefix + field.Name)

                                        addLocal hidden field.Type local.Mutable range
                                        |> Option.iter (fun id ->
                                            remaining.Add(prefix + field.Name, hidden)

                                            declarations.Add(
                                                BoundLocalDeclaration(id, local.Mutable, fieldValue, range)
                                            ))

                                declarations.Add(
                                    BoundExpressionStatement(
                                        { Kind = BoundTransfer(true, None, held)
                                          Type = held.Type
                                          Origin = range },
                                        range
                                    )
                                )

                                inner |> Option.iter (fun (nested, prefix, rest) -> split nested prefix rest)

                        split (holderOf ownerValue) "" path

                        splitCount.Value <- splitCount.Value + 1

                        bodyState.Splits[local.Id] <-
                            { Moved = path |> List.map (snd >> _.Name) |> String.concat "."
                              Remaining = Map.ofSeq remaining }

                        Some(BoundBlock(List.ofSeq declarations, range))
                | BindingStatement(kind, name, annotation, value, range) ->
                    let declared =
                        annotation
                        |> Option.map (fun syntax -> bodyResolveType (BodyState.constantScope bodyState) (Some syntax))

                    let boundValue =
                        match declared with
                        | Some(Ok type') ->
                            withExpectedOrigin (annotation |> Option.map _.Range) (fun () ->
                                bindExpected type' bindExpression value)
                        | _ -> bindExpression value

                    let boundValue =
                        boundValue
                        |> Result.bind (fun boundValue -> bindLocalInitializer boundValue value)

                    // A rejected binding still claims its name so later uses do not
                    // cascade. A resolved Copy annotation carries no ownership or cleanup
                    // obligation, so the name is declared at that type and its uses stay
                    // checked; every other rejected binding poisons the name. An existing
                    // local or constant of that name keeps its own duplicate diagnostic.
                    let reject (name: Token) problem =
                        bodyState.Errors.Add problem

                        if
                            not (bodyState.Locals.ContainsKey name.Text)
                            && not (BodyState.isPoisoned bodyState name.Text)
                            && not (bodyState.LocalConstants.ContainsKey name.Text)
                        then
                            match declared with
                            | Some(Ok type') when isCopy type' ->
                                addLocal name.Text type' (kind = Mutable) name.Range |> ignore
                            | _ -> BodyState.poison bodyState name.Text

                        None

                    let initializerProblem =
                        boundValue |> Result.toOption |> Option.bind (letInitializerProblem range)

                    match name, boundValue with
                    | Some name, Ok value ->
                        match declared, initializerProblem with
                        | _, Some problem -> reject name problem
                        | _ when
                            isBox value.Type
                            && (match value.Kind with
                                | BoundLocal _ -> true
                                | _ -> false)
                            ->
                            diagnostic
                                "SEM149"
                                bodyTree
                                range
                                $"binding a '{describeType value.Type}' from a local would make a second owner of its storage: keep using the original local, or pass it on with `take` as a call argument"
                            |> reject name
                        | Some(Error problem), _ -> reject name problem
                        | Some(Ok type'), _ when type' <> value.Type ->
                            diagnostic
                                "SEM022"
                                bodyTree
                                range
                                $"binding '{name.Text}' initializer has the wrong type: {typeMismatch type' value.Type}"
                            |> reject name
                        | _ ->
                            addLocal name.Text value.Type (kind = Mutable) range
                            |> Option.map (fun id ->
                                scratchBacking value
                                |> Option.iter (fun scratch -> bodyState.ScratchBackings[id] <- scratch)

                                bodyState.Locals[name.Text].Borrowed <- not (isCopy value.Type) && borrowedBound value

                                if kind <> Mutable || (isCallableType value.Type && knownBody value) then
                                    bodyState.Locals[name.Text].NoopEvidence <- Some value

                                BoundLocalDeclaration(id, (kind = Mutable), value, range))
                    | None, _ ->
                        bodyState.Errors.Add(diagnostic "SEM023" bodyTree range "binding name is missing")
                        None
                    | Some name, Error problem -> reject name problem
                | AssignmentStatement(name, operator, value, range) ->
                    let local = bodyState.Locals.TryGetValue name.Text

                    // Assigning a local to itself stores nothing: its owner stays in place.
                    // This is the one rule for it; no later phase sees the assignment.
                    let selfAssignment =
                        operator = SimpleAssign
                        && (match ungroupPlace value with
                            | NameExpression source -> source.Text = name.Text
                            | _ -> false)

                    let boundValue =
                        match local with
                        | true, local ->
                            let rhsExpected =
                                match operator with
                                | ShiftLeftAssign
                                | ShiftRightAssign -> builtins.U32
                                | _ -> local.Type

                            // RE6: an adopted `var` callable takes only a value of its own contract.
                            // A closure literal or a named function takes the local's contract
                            // itself; any other value is bound as it is, so one of another contract
                            // is a mismatch (SEM025) rather than a coercion.
                            let natural =
                                match value with
                                | ClosureExpression _ -> None
                                | NameExpression token when not (bodyState.Locals.ContainsKey token.Text) -> None
                                | _ when local.Mutable && adoptsKnownBody local ->
                                    Some(bindWithoutExpected bindExpression value)
                                | _ -> None

                            (if selfAssignment then
                                 bindExpected rhsExpected bindExpression value
                             else
                                 match natural with
                                 | Some(Error problem) -> Error problem
                                 | Some(Ok bound) when bound.Type <> local.Type -> Ok bound
                                 | Some(Ok bound) ->
                                     bindOrdinaryTransferInto
                                         (LocalPlace(name.Text, range))
                                         rhsExpected
                                         (Some bound)
                                         value
                                 | None ->
                                     bindOrdinaryTransferInto (LocalPlace(name.Text, range)) rhsExpected None value)
                            |> Result.bind (fun rhs ->
                                NumericBinding.compoundAssignment
                                    builtins
                                    bodyTree
                                    range
                                    operator
                                    { Kind = BoundLocal local.Id
                                      Type = local.Type
                                      Origin = name.Range }
                                    rhs)
                        | _ -> bindExpression value

                    match local, boundValue with
                    // BA10: a whole assignment to an exclusive field alias is not admitted yet
                    // (fail closed); the alias's own view type is not the source's concern.
                    | (true, local), _ when bodyState.FieldAliases.Contains local.Id ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM024"
                                bodyTree
                                name.Range
                                $"cannot assign '{name.Text}' whole: it is an alias of a field of the matched place, and a whole assignment of an alias is not supported yet (assign its fields, or assign the field through its holder)"
                        )

                        None
                    | (true, local), Ok _ when not local.Mutable ->
                        bodyState.Errors.Add(
                            diagnostic "SEM024" bodyTree name.Range $"cannot assign immutable binding '{name.Text}'"
                        )

                        None
                    // A `use` owner is never replaced, armed or moved out (FR1 C3): a store
                    // into a moved-out one is no MustDrop restore (K64).
                    | (true, local), Ok _ when
                        bodyState.ArmedUses.ContainsKey local.Id
                        || bodyState.UseOwners.Contains local.Id
                        ->
                        bodyState.Errors.Add(diagnostic "SEM171" bodyTree range "use owner cannot be replaced")
                        None
                    | (true, local), Ok value when local.Type <> value.Type ->
                        bodyState.Errors.Add
                            { diagnostic
                                  "SEM025"
                                  bodyTree
                                  range
                                  $"assignment to '{name.Text}' has the wrong type: {typeMismatch local.Type value.Type}" with
                                Fixes = []
                                Notes = callablePermissionNotes local.Type value.Type }

                        None
                    | (true, _), Ok value when isNonCopyViewField value ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM206"
                                bodyTree
                                range
                                "non-Copy field observation through a View cannot transfer ownership"
                        )

                        None
                    | (true, local), Ok _ when not (canImplicitlyRetire local.Type) && local.Available ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM149"
                                bodyTree
                                range
                                $"assignment would discard the old {describeType local.Type} value, whose cleanup is a semantic or unproven obligation; move or dispose the old value first"
                        )

                        None
                    | (true, local), Ok value when takeCallable local.Type && repeatableClosureGeneration value ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM320"
                                bodyTree
                                range
                                "repeatable one-shot closure requires an explicit use binding"
                        )

                        None
                    | (true, _), Ok value when not (Set.isEmpty (armedLocals value)) ->
                        bodyState.Errors.Add(diagnostic "SEM171" bodyTree range "use owner cannot escape into storage")
                        None
                    | (true, local), Ok value when scratchEscapes local.Id value ->
                        bodyState.Errors.Add(
                            diagnostic "SEM329" bodyTree range "scratch-backed value cannot escape its lexical region"
                        )

                        None
                    | (true, _), Ok _ when selfAssignment -> Some(BoundBlock([], range))
                    // A binding that holds a borrowed value anywhere in the body never gives
                    // ownership away, on any path (the HIR and MIR verifiers decide it for the
                    // whole body): a transfer earlier in the source reaches this store through
                    // a loop or is its sibling branch.
                    | (true, local), Ok value when
                        not (isCopy value.Type)
                        && borrowedBound value
                        && (local.Transferred || local.Retirements > 0)
                        ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM207"
                                bodyTree
                                range
                                $"binding '{name.Text}' gives its ownership away in this body, so it cannot hold a borrowed value"
                        )

                        None
                    | (true, local), Ok value ->
                        local.Available <- true
                        // A whole new value ends the split (BORROW-CLOSEOUT-002 C6 review F1): `o.F`
                        // reads the new owner, and the hidden locals keep the old remaining fields.
                        if bodyState.Splits.Remove local.Id then
                            bodyState.SplitRestores.Add((local.Id, bodyState.SplitRoutes.Count))

                        // An adopted `var` stays adopted: its new value has the same contract.
                        local.NoopEvidence <-
                            if local.Mutable && adoptsKnownBody local then
                                (if knownBody value then Some value else local.NoopEvidence)
                            else
                                None
                        // Never cleared: a later owned store does not make the binding an owner.
                        local.Borrowed <- local.Borrowed || (not (isCopy value.Type) && borrowedBound value)

                        match scratchBacking value with
                        | Some scratch -> bodyState.ScratchBackings[local.Id] <- scratch
                        | None -> bodyState.ScratchBackings.Remove local.Id |> ignore

                        Some(BoundAssignment(local.Id, value, range))
                    | (false, _), _ when BodyState.isPoisoned bodyState name.Text ->
                        bodyState.Errors.Add(BodyState.poisonedUse bodyState bodyTree name.Range name.Text)
                        None
                    | (false, _), _ ->
                        bodyState.Errors.Add(diagnostic "SEM015" bodyTree name.Range $"unknown value '{name.Text}'")
                        None
                    | _, Error problem ->
                        bodyState.Errors.Add problem
                        None
                | FieldAssignmentStatement(target, operator, value, range) ->
                    let snapshots = ResizeArray<BoundStatement>()

                    let snapshot (value: BoundExpression) =
                        let local, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next
                        snapshots.Add(BoundLocalDeclaration(local, false, value, value.Origin))

                        { Kind = BoundLocal local
                          Type = value.Type
                          Origin = value.Origin }

                    // The descriptor and dynamic index are captured before the element
                    // read and RHS. Even an index local can change while the RHS runs.
                    let snapshotPlace (place: BoundExpression) =
                        match NumericBinding.compoundOperator operator, place.Kind with
                        | Some _, BoundBinary(receiver, BoundFixedArrayIndex, index) ->
                            let receiver =
                                if receiver.Kind.IsBoundLocal then
                                    receiver
                                else
                                    match tryDefinition receiver.Type |> Option.map _.Kind with
                                    | Some(MutableSpanType _ | MutViewType _) -> snapshot receiver
                                    | _ -> receiver

                            let index =
                                if
                                    index.Kind.IsBoundUnsignedConstant
                                    || index.Kind.IsBoundInt32Constant
                                    || index.Kind.IsBoundInt64Constant
                                then
                                    index
                                else
                                    snapshot index

                            { place with
                                Kind = BoundBinary(receiver, BoundFixedArrayIndex, index) }
                        | _ -> place

                    let readPlace (place: BoundExpression) =
                        match tryDefinition place.Type |> Option.map _.Kind with
                        | Some(MutViewType payload) ->
                            { Kind = BoundUnary(BoundViewRead, place)
                              Type = payload
                              Origin = place.Origin }
                        | _ -> place

                    let finish assignment =
                        if snapshots.Count = 0 then
                            assignment
                        else
                            BoundBlock(List.ofSeq snapshots @ [ assignment ], range)

                    let boundTarget = bindPlace true target |> Result.map snapshotPlace

                    let writesThroughMutView expression =
                        PlaceBinding.fieldReceivers expression
                        |> Seq.tryPick (fun receiver -> tryDefinition receiver.Type |> PlaceBinding.mutableViewBoundary)
                        |> Option.defaultValue false

                    let crossesSharedView expression =
                        PlaceBinding.fieldReceivers expression
                        |> Seq.exists (fun receiver -> tryDefinition receiver.Type |> PlaceBinding.sharedViewBoundary)

                    let writesRangeIterCursor expression =
                        let rec rangeIterOwner typeId =
                            match bodyRangeIterShape typeId with
                            | Some _ -> true
                            | None ->
                                match tryDefinition typeId |> Option.map _.Kind with
                                | Some(ViewType payload)
                                | Some(MutViewType payload) -> rangeIterOwner payload
                                | _ -> false

                        PlaceBinding.fieldReceivers expression
                        |> Seq.exists (fun receiver -> rangeIterOwner receiver.Type)

                    let boundValue =
                        match boundTarget with
                        | Ok target ->
                            let payload =
                                match target.Kind, tryDefinition target.Type |> Option.map _.Kind with
                                | BoundField _, _ -> projectedFieldType target |> Option.defaultValue target.Type
                                | BoundBinary(_, BoundFixedArrayIndex, _), Some(MutViewType payload) -> payload
                                | _ -> target.Type

                            let rhsExpected =
                                match operator with
                                | ShiftLeftAssign
                                | ShiftRightAssign -> builtins.U32
                                | _ -> payload

                            bindOrdinaryTransferInto ProjectedPlace rhsExpected None value
                            |> Result.bind (fun rhs ->
                                let left =
                                    if NumericBinding.compoundOperator operator |> Option.isSome then
                                        readPlace target
                                    else
                                        target

                                NumericBinding.compoundAssignment builtins bodyTree range operator left rhs)
                        | Error _ -> bindExpression value

                    match boundTarget, boundValue with
                    | Error problem, _
                    | _, Error problem ->
                        bodyState.Errors.Add problem
                        None
                    | Ok target, Ok value ->
                        match target.Kind, BoundFlow.placeRoot target with
                        | (BoundField _ | BoundBinary(_, BoundFixedArrayIndex, _)), _ when writesRangeIterCursor target ->
                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM206"
                                    bodyTree
                                    range
                                    "RangeIter cursor fields are produced by Iter, StepBy and Rev"
                            )

                            None
                        | (BoundField _ | BoundBinary(_, BoundFixedArrayIndex, _)), Some localId ->
                            match bodyState.Locals.Values |> Seq.tryFind (fun local -> local.Id = localId) with
                            | Some _ when crossesSharedView target ->
                                bodyState.Errors.Add(
                                    diagnostic "SEM202" bodyTree range "field assignment cannot cross a shared View"
                                )

                                None
                            | Some local when not local.Mutable && not (tokenRootedWrite target) ->
                                bodyState.Errors.Add(
                                    diagnostic "SEM202" bodyTree range "field assignment requires a mutable root"
                                )

                                None
                            | Some local when not local.Available ->
                                bodyState.Errors.Add(
                                    diagnostic "SEM117" bodyTree range "field assignment root was retired"
                                )

                                None
                            // Only a field's active case is tracked, so an empty-case
                            // replacement is admitted for field places, never for elements.
                            | Some _ when
                                not (canImplicitlyRetire value.Type)
                                && not (
                                    (match target.Kind with
                                     | BoundField _ -> true
                                     | _ -> false)
                                    && (tryDefinition value.Type
                                        |> Option.exists OwnershipObligations.semanticEmptyCaseUpdateEligible)
                                )
                                ->
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM203"
                                        bodyTree
                                        range
                                        $"assignment would discard the old {describeType value.Type} value, whose cleanup is a semantic or unproven obligation; move the old value out first, or use a replacement method that returns it"
                                )

                                None
                            | Some _ when not (Set.isEmpty (armedLocals value)) ->
                                bodyState.Errors.Add(
                                    diagnostic "SEM171" bodyTree range "use owner cannot escape into storage"
                                )

                                None
                            | Some _ when scratchEscapes localId value ->
                                bodyState.Errors.Add(
                                    diagnostic
                                        "SEM329"
                                        bodyTree
                                        range
                                        "scratch-backed value cannot escape its lexical region"
                                )

                                None
                            | Some _ -> Some(finish (BoundFieldAssignment(target, value, range)))
                            | None when
                                tokenRootedWrite target
                                && canImplicitlyRetire value.Type
                                && Set.isEmpty (armedLocals value)
                                ->
                                Some(finish (BoundFieldAssignment(target, value, range)))
                            | None ->
                                bodyState.Errors.Add(
                                    diagnostic "SEM202" bodyTree range "field assignment requires a local root"
                                )

                                None
                        | (BoundField _ | BoundBinary(_, BoundFixedArrayIndex, _)), None when
                            writesThroughMutView target
                            && not (crossesSharedView target)
                            && canImplicitlyRetire value.Type
                            && Set.isEmpty (armedLocals value)
                            ->
                            Some(finish (BoundFieldAssignment(target, value, range)))
                        | _ ->
                            bodyState.Errors.Add(
                                diagnostic "SEM202" bodyTree range "assignment target is not a field place"
                            )

                            None
                | DiscardStatement(syntax, range) ->
                    let reject message =
                        bodyState.Errors.Add(diagnostic "SEM167" bodyTree range message)
                        None

                    // The discard's hidden local holds the value until the statement ends,
                    // where its owner reclaims it (K58).
                    let declare (value: BoundExpression) =
                        let local, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next
                        Some(BoundBlock([ BoundLocalDeclaration(local, false, value, range) ], range))

                    // A named whole binding (`_ = name`), as opposed to a place under it or a
                    // computed value.
                    let wholeBinding (value: BoundExpression) =
                        ArgumentBinding.rootLocal (BindingModel.ungroupPlace syntax)
                        |> Option.bind (fun token ->
                            match bodyState.Locals.TryGetValue token.Text with
                            | true, local when value.Kind = BoundLocal local.Id -> Some(token, local)
                            | true, _
                            | false, _ -> None)

                    let changeParameter (local: LocalBinding) =
                        bodyState.BodyParameters
                        |> List.exists (fun parameter -> parameter.LocalId = local.Id && parameter.Mode = Change)

                    match bindExpression syntax with
                    | Error problem ->
                        bodyState.Errors.Add problem
                        None
                    | Ok value ->
                        // The one obligation owner (BF-G3): an unbounded T admits only
                        // arguments without cleanup obligations, so it may be discarded; a
                        // `requires T: MustDrop` parameter and a concrete MustDrop value may not.
                        if isMustDrop value.Type then
                            reject
                                $"discard of '{describeType value.Type}' would drop a MustDrop obligation; discharge the value explicitly"
                        else
                            // The one discard owner for a named binding (FR1 C1, C2). A borrowed
                            // binding (a Look or Change parameter, a generic Look `T`, a
                            // borrowed local) only stays borrowed (GC4): the discard reads it
                            // and binds nothing to reclaim. An owned binding (a `let`/`var`
                            // local, a Take parameter, a pattern owner) moves into the hidden
                            // local, which reclaims it where the statement ends (K58): it
                            // retires as `Eat(take name)` would, so a later use is SEM117 and
                            // no failure edge after it still holds it.
                            match wholeBinding value |> Option.filter (fun _ -> not (isCopy value.Type)) with
                            | Some(_, local) when borrowedBound value || changeParameter local ->
                                Some(BoundBlock([], range))
                            | Some(token, local) ->
                                match StorageBinding.transferOwner bodyTree bodyState token range value local with
                                | Error problem ->
                                    bodyState.Errors.Add problem
                                    None
                                | Ok moved -> declare moved
                            | None ->
                                match bindLocalInitializer value syntax with
                                | Error problem ->
                                    bodyState.Errors.Add problem
                                    None
                                | Ok value -> declare value
                | ExpressionStatement(value, range) ->
                    let rec statementArms =
                        function
                        | GroupedExpression(inner, _) -> statementArms inner
                        | MatchExpression(_, arms, _)
                        | CatchExpression(_, arms, _) ->
                            arms
                            |> List.iter (fun arm ->
                                match arm.Value with
                                | ArmBlockExpression(_, Some _, range) ->
                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM023"
                                            bodyTree
                                            range
                                            "statement-position arm blocks require semicolons; tail expressions are value-position only"
                                    )
                                | _ -> ())
                        | _ -> ()

                    statementArms value

                    match bindExpression value with
                    | Ok value ->
                        match value.Kind with
                        | BoundFail _ ->
                            validateMustDropExit false range
                            Some(BoundExpressionStatement(value, range))
                        // The `panic` expression already checked its Panic edge.
                        | BoundPanic
                        | BoundTrap -> Some(BoundExpressionStatement(value, range))
                        | _ when isMustDrop value.Type ->
                            bodyState.Errors.Add(
                                diagnostic "SEM167" bodyTree range "MustDrop result cannot be discarded"
                            )

                            None
                        // The advice names the spellings that reclaim the value (K58, FR1 S7).
                        | _ when isStorageOwnerRoot value.Type || ownsNestedStorage value.Type ->
                            let owns = if isStorageOwnerRoot value.Type then "owns" else "holds"

                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM149"
                                    bodyTree
                                    range
                                    $"result of type '{describeType value.Type}' {owns} storage, which an expression statement cannot drop: discard it with `_ =`, bind it with an owning `let`, or pass it on with `take`"
                            )

                            None
                        | _ -> Some(BoundExpressionStatement(value, range))
                    | Error problem ->
                        bodyState.Errors.Add problem
                        None
                | ReturnStatement(Some value, range) ->
                    let bound =
                        match bodyState.InferredReturnTypes with
                        | None ->
                            withExpectedOrigin bodyState.ResultOrigin (fun () ->
                                bindTransferInto ResultDestination bodyState.BodyResultType value)
                        | Some _ ->
                            let operand =
                                match value with
                                | PassingExpression(Take, operand, _) -> operand
                                | _ -> value

                            bindWithoutExpected bindExpression operand
                            |> Result.bind (fun bound ->
                                bindOrdinaryTransferInto ResultDestination bound.Type (Some bound) value)

                    match bound with
                    | Ok value when
                        bodyState.InferredReturnTypes.IsSome
                        && BoundFlow.expressionDivergesWithFacts isNeverType value
                        ->
                        let value =
                            match value.Kind with
                            | BoundTransfer(false, None, operand) -> operand
                            | _ -> value

                        Some(BoundExpressionStatement(value, range))
                    | Ok value when scratchBacking value |> Option.isSome ->
                        bodyState.Errors.Add(
                            diagnostic "SEM329" bodyTree range "scratch-backed value cannot escape its lexical region"
                        )

                        None
                    | Ok value when bodyState.InferredReturnTypes.IsSome || value.Type = bodyState.BodyResultType ->
                        bodyState.InferredReturnTypes
                        |> Option.iter (fun witnesses -> witnesses.Add value.Type)

                        if not (BoundFlow.expressionDivergesWithFacts isNeverType value) then
                            validateMustDropExit false range

                        let returnLocal, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next
                        Some(BoundReturn(returnLocal, value, range))
                    | Ok value ->
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM026"
                                bodyTree
                                range
                                $"return value has the wrong type: {typeMismatch bodyState.BodyResultType value.Type}"
                        )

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
                        bodyState.Errors.Add(diagnostic "SEM027" bodyTree range "return value is required")
                        None
                | IfStatement(condition, whenTrue, whenFalse, hasElse, range) ->
                    let before = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
                    let splitsBeforeCondition = BodyState.snapshotSplits bodyState

                    match bindCondition condition with
                    | Ok condition when condition.Type = builtins.Bool ->
                        let negatedPatternLocals = negatedPatternLocals condition |> List.distinct

                        let negatedBindings =
                            let ids = Set.ofList negatedPatternLocals

                            bodyState.Locals
                            |> Seq.choose (fun (KeyValue(name, local)) ->
                                if ids.Contains local.Id then Some(name, local) else None)
                            |> Seq.toList

                        let restoreNegatedBindings () =
                            negatedBindings
                            |> List.iter (fun (name, local) -> BodyState.setLocal bodyState name local)

                        if hasElse && not negatedPatternLocals.IsEmpty then
                            restoreLocals before

                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM048"
                                    bodyTree
                                    range
                                    "negated is bindings require an all-exiting if without else"
                            )

                            None
                        elif
                            negatedPatternLocals.Length > 0
                            && (match condition.Kind with
                                | BoundIs _ -> false
                                | _ -> true)
                        then
                            restoreLocals before

                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM048"
                                    bodyTree
                                    range
                                    "negated is bindings cannot be used in a compound condition"
                            )

                            None
                        else
                            let negativeBindings = not negatedPatternLocals.IsEmpty
                            let owners = matchedOwners condition

                            if negativeBindings then
                                restoreLocals before

                            // A sole positive `is` moves its owned subject only where it matches:
                            // in the guarded branch. Any other condition shape may leave the
                            // subject moved on either edge, so both branches see it retired.
                            let matchedOnly =
                                match PlaceBinding.conditionPattern condition with
                                | Choice1Of2(_, _, negated) -> not negated
                                | Choice2Of2 _ -> false

                            if not matchedOnly then
                                retireMatchedOwners false condition.Origin condition owners

                            let initial = availability before
                            let initialUses = bodyState.ArmedUses
                            let initialRetirements = retirements before
                            // A sole positive `is` splits its owner only where it matches.
                            let splitsWhenFalse =
                                if matchedOnly then
                                    splitsBeforeCondition
                                else
                                    BodyState.snapshotSplits bodyState

                            if matchedOnly then
                                retireMatchedOwners true condition.Origin condition owners

                            let boundTrue =
                                bindPatternStatements
                                    loopDepth
                                    false
                                    (BoundFlow.conditionCanReturn true condition)
                                    before
                                    whenTrue
                                    range

                            let afterTrue = availability before
                            let afterTrueUses = bodyState.ArmedUses
                            let afterTrueRetirements = retirements before
                            let afterTrueSplits = BodyState.snapshotSplits bodyState
                            restoreLocals before
                            restoreAvailability initial
                            BodyState.restoreSplits bodyState splitsWhenFalse
                            bodyState.ArmedUses <- initialUses
                            let boundFalse = bindNestedStatements loopDepth whenFalse
                            let afterFalse = availability before
                            let afterFalseUses = bodyState.ArmedUses
                            let afterFalseRetirements = retirements before
                            let afterFalseSplits = BodyState.snapshotSplits bodyState
                            restoreLocals before

                            let trueDiverges = BoundFlow.sequenceDivergesWithFacts isNeverType boundTrue
                            let falseDiverges = BoundFlow.sequenceDivergesWithFacts isNeverType boundFalse

                            BodyState.joinSplits
                                bodyState
                                (afterTrueSplits, trueDiverges)
                                (afterFalseSplits, falseDiverges)

                            // Retirements on a branch that leaves the function (return, failure,
                            // panic) reach neither the join nor the loop's backedge or exit, so
                            // they do not count for the loop rule.
                            let leaves diverges statements =
                                diverges && not (List.exists BoundFlow.staysInCurrentLoop statements)

                            initialRetirements
                            |> Map.map (fun name initialCount ->
                                let trueCount =
                                    if leaves trueDiverges boundTrue then
                                        0
                                    else
                                        afterTrueRetirements[name] - initialCount

                                let falseCount =
                                    if leaves falseDiverges boundFalse then
                                        0
                                    else
                                        afterFalseRetirements[name] - afterTrueRetirements[name]

                                initialCount + trueCount + falseCount)
                            |> restoreRetirements

                            if negativeBindings && trueDiverges then
                                restoreNegatedBindings ()

                                bodyState.PatternOwners <-
                                    Set.union bodyState.PatternOwners (Set.ofList negatedPatternLocals)

                            if not trueDiverges && not falseDiverges then
                                before
                                |> Seq.filter (fun name ->
                                    requiresConsistentOwnership bodyState.Locals[name]
                                    && afterTrue[name] <> afterFalse[name])
                                |> Seq.iter (fun _ ->
                                    bodyState.Errors.Add(
                                        diagnostic
                                            "SEM169"
                                            bodyTree
                                            range
                                            "MustDrop ownership differs across control-flow join"
                                    ))

                            BodyState.finishIf
                                bodyTree
                                range
                                bodyState
                                (initial, initialUses)
                                (afterTrue, afterTrueUses, trueDiverges)
                                (afterFalse, afterFalseUses, falseDiverges)

                            Some(BoundIf(condition, boundTrue, boundFalse, range))
                    | Ok condition ->
                        restoreLocals before
                        bodyState.Errors.Add(diagnostic "SEM021" bodyTree condition.Origin "condition must be bool")
                        None
                    | Error problem ->
                        restoreLocals before
                        bodyState.Errors.Add problem
                        None
                | AwaitForStatement(pattern, source, body, tryMarked, range) ->
                    // Every step awaits at the loop head, where the enclosing bindings have
                    // the availability they have after the loop (each iteration restores
                    // what it moves), with the source's consumed bindings retired.
                    bindStatement loopDepth (ForStatement(pattern, source, body, tryMarked, range))
                    |> Option.map (fun statement ->
                        recordSuspensionHolds range
                        recordCancellationEdge range
                        ConcurrencyBinding.awaitFor range canonicalFixCandidates statement)
                | ForStatement(pattern, source, body, tryMarked, range) ->
                    let isRangeOrIteratorType typeId =
                        bodyRangeShape typeId |> Option.isSome
                        || bodyRangeIterShape typeId |> Option.isSome

                    let rec trySourceType syntax =
                        match syntax with
                        | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                            Some bodyState.Locals[name.Text].Type
                        | GroupedExpression(inner, _)
                        | PassingExpression(_, inner, _) -> trySourceType inner
                        | MemberExpression(receiver, Some fieldName, _) ->
                            trySourceType receiver
                            |> Option.bind (fun receiverType ->
                                tryDefinition receiverType
                                |> Option.bind (fun definition ->
                                    definition.Fields
                                    |> List.tryFind (fun field -> field.Name = fieldName.Text)
                                    |> Option.map _.Type))
                        | CallExpression(NameExpression name, _, _) ->
                            bodyFindFunctionHeader name
                            |> Result.toOption
                            |> Option.flatten
                            |> Option.map _.ResultType
                        | CallExpression(MemberExpression(receiver, Some methodName, _), _, _) ->
                            trySourceType receiver
                            |> Option.bind (fun receiverType ->
                                bodyResolveOwnedFunction true receiverType methodName
                                |> Result.toOption
                                |> Option.flatten
                                |> Option.map _.ResultType)
                        | _ -> None

                    let isRangeIteratorSource =
                        RangeBinding.isIteratorSyntax isRangeOrIteratorType trySourceType

                    let alreadyIterator =
                        match source with
                        | CallExpression(MemberExpression(_, Some methodName, _), [], _) ->
                            methodName.Text = "Iter"
                            || methodName.Text = "Mut"
                            || methodName.Text = "IntoIter"
                            || isRangeIteratorSource source
                        | PassingExpression(Take, CallExpression(MemberExpression(_, Some methodName, _), [], _), _) ->
                            methodName.Text = "IntoIter"
                        | PassingExpression(_, inner, _) when isRangeIteratorSource inner -> true
                        | _ when isRangeIteratorSource source -> true
                        | NameExpression name when
                            bodyState.Locals.ContainsKey name.Text
                            && bodyTryFixedArray bodyState.Locals[name.Text].Type |> Option.isSome
                            ->
                            false
                        | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                            match tryDefinition bodyState.Locals[name.Text].Type with
                            | Some { Kind = SpanType _ }
                            | Some { Kind = MutableSpanType _ }
                            | Some { Kind = ListType _ }
                            | Some { Kind = OwnedArrayType _ }
                            | Some { Kind = SmallListType _ } -> false
                            | _ when (bodyRangeShape bodyState.Locals[name.Text].Type).IsSome -> false
                            | _ -> true
                        | _ -> false

                    let consumingMustDrop =
                        match StorageBinding.iterableSource source with
                        | NameExpression name when bodyState.Locals.ContainsKey name.Text ->
                            match tryDefinition bodyState.Locals[name.Text].Type with
                            | Some { Kind = ListType payload }
                            | Some { Kind = OwnedArrayType payload }
                            | Some { Kind = SmallListType(payload, _, _) } -> isMustDrop payload
                            | _ ->
                                bodyTryFixedArray bodyState.Locals[name.Text].Type
                                |> Option.exists (fun array -> isMustDrop array.ElementTypeId)
                        | _ -> false

                    let desugared =
                        StorageBinding.forStatements
                            bodyState.Locals
                            alreadyIterator
                            consumingMustDrop
                            pattern
                            source
                            body
                            tryMarked
                            range

                    Some(BoundBlock(bindScopedStatements loopDepth desugared, range))
                | WhileStatement(condition, body, range) ->
                    let splitMark = BodyState.markLoopSplits bodyState
                    let before = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
                    let beforeCondition = availability before
                    let beforeRetirements = retirements before
                    let beforeUses = bodyState.ArmedUses

                    let boundCondition =
                        withWhileConditionDepth loopDepth (fun () -> bindCondition condition)

                    match boundCondition with
                    | Ok condition when condition.Type = builtins.Bool ->
                        if not (negatedPatternLocals condition |> List.distinct).IsEmpty then
                            restoreLocals before

                            bodyState.Errors.Add(
                                diagnostic
                                    "SEM048"
                                    bodyTree
                                    range
                                    "negated is bindings require a standalone if without else"
                            )

                            None
                        else
                            let owners = matchedOwners condition
                            let afterConditionRetirements = retirements before

                            BodyState.checkLoopCondition
                                bodyTree
                                condition.Origin
                                bodyState
                                beforeUses
                                beforeRetirements
                                afterConditionRetirements

                            // The pattern matches only where the body runs: the owner is
                            // retired there, and the loop rule sees a body retirement.
                            retireMatchedOwners true condition.Origin condition owners

                            let continued = HashSet<string>()
                            bodyState.LoopContinueRetired <- continued :: bodyState.LoopContinueRetired

                            let boundBody =
                                bindPatternStatements
                                    (loopDepth + 1)
                                    true
                                    (BoundFlow.conditionCanReturn true condition)
                                    before
                                    body
                                    range

                            bodyState.LoopContinueRetired <- List.tail bodyState.LoopContinueRetired

                            // A body that always leaves the function never reaches the backedge,
                            // so the loop exits only where the condition first fails: neither its
                            // retirements nor its availability reach the code after the loop.
                            let bodyLeaves =
                                BoundFlow.sequenceDivergesWithFacts isNeverType boundBody
                                && not (List.exists BoundFlow.staysInCurrentLoop boundBody)

                            let afterBody = if bodyLeaves then beforeCondition else availability before

                            let afterBodyRetirements =
                                if bodyLeaves then
                                    afterConditionRetirements
                                else
                                    retirements before

                            BodyState.checkLoopSplits bodyTree bodyState splitMark

                            BodyState.finishLoop
                                bodyTree
                                range
                                bodyState
                                before
                                beforeCondition
                                beforeUses
                                afterConditionRetirements
                                afterBodyRetirements
                                afterBody
                                continued

                            Some(BoundWhile(condition, boundBody, range))
                    | Ok condition ->
                        restoreLocals before
                        bodyState.Errors.Add(diagnostic "SEM021" bodyTree condition.Origin "condition must be bool")
                        None
                    | Error problem ->
                        restoreLocals before
                        bodyState.Errors.Add problem
                        None
                | LoopStatement(body, range) ->
                    let splitMark = BodyState.markLoopSplits bodyState
                    let before = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
                    let initial = availability before
                    let beforeRetirements = retirements before
                    let beforeUses = bodyState.ArmedUses
                    let continued = HashSet<string>()
                    bodyState.LoopContinueRetired <- continued :: bodyState.LoopContinueRetired
                    let bound = bindPatternStatements (loopDepth + 1) true true before body range
                    bodyState.LoopContinueRetired <- List.tail bodyState.LoopContinueRetired
                    let afterBody = availability before

                    let afterRetirements =
                        if
                            BoundFlow.sequenceDivergesWithFacts isNeverType bound
                            && not (List.exists BoundFlow.staysInCurrentLoop bound)
                        then
                            beforeRetirements
                        else
                            retirements before

                    BodyState.checkLoopSplits bodyTree bodyState splitMark

                    BodyState.finishLoop
                        bodyTree
                        range
                        bodyState
                        before
                        initial
                        beforeUses
                        beforeRetirements
                        afterRetirements
                        afterBody
                        continued

                    Some(BoundLoop(bound, range))
                // One arm with nested decisions (decision HS6): guarded or-patterns compiled to a
                // match-failure node that embeds the checkout path.
                | BreakStatement range
                | ContinueStatement range ->
                    let isBreak =
                        match statement with
                        | BreakStatement _ -> true
                        | _ -> false

                    if loopDepth = whileConditionDepth.Value then
                        bodyState.Errors.Add(
                            diagnostic
                                "SEM398"
                                bodyTree
                                range
                                "break and continue cannot leave a loop from a while condition; move the exit into the loop body"
                        )

                        None
                    elif loopDepth > 0 then
                        let outer =
                            bodyState.LoopOuterLocals |> List.tryHead |> Option.defaultValue Set.empty

                        validatePatternExit (Set.difference bodyState.PatternOwners outer) None range
                        BodyState.recordLoopExit bodyState

                        if isBreak then
                            Some(BoundBreak range)
                        else
                            Some(BoundContinue range)
                    elif isBreak then
                        bodyState.Errors.Add(diagnostic "SEM028" bodyTree range "break is only valid inside a loop")
                        None
                    else
                        bodyState.Errors.Add(diagnostic "SEM029" bodyTree range "continue is only valid inside a loop")
                        None
                | DeferStatement(actions, range) ->
                    let outerNames = bodyState.Locals.Keys |> Seq.toList |> Set.ofList
                    // Outer identities are fixed before the actions bind, so an inner
                    // binding that shadows an outer name cannot hide its capture.
                    let outerIds = bodyState.Locals.Values |> Seq.map _.Id |> Set.ofSeq
                    let beforeActions = availability outerNames
                    let beforeUses = bodyState.ArmedUses
                    let beforeErrors = bodyState.Errors.Count
                    let outerDefer = bodyState.InDeferActions
                    let outerGenerated = bodyState.GeneratedBody
                    // The actions bind as the defer thunk's body (its unsafe evidence names it).
                    let deferSteps =
                        GeneratedNames.deferAt bodyState.GeneratedOrigins range
                        |> generatedSteps bodyState bodyTree range (DeferStep 0)

                    bodyState.InDeferActions <- true
                    bodyState.GeneratedBody <- Some deferSteps
                    let boundActions = bindNestedStatements loopDepth actions
                    bodyState.InDeferActions <- outerDefer
                    bodyState.GeneratedBody <- outerGenerated
                    let actionsFailed = bodyState.Errors.Count > beforeErrors

                    let demands =
                        ClosureBinding.captureDemands
                            isWriteToken
                            tokenRootedWrite
                            outerIds.Contains
                            bodyState.NestedTargets
                            boundActions

                    restoreLocals outerNames

                    match ClosureBinding.deferProblem bodyTree range actions boundActions demands actionsFailed with
                    | Some problem ->
                        bodyState.Errors.Add problem
                        restoreAvailability beforeActions
                        bodyState.ArmedUses <- beforeUses
                        None
                    // A dropped action reported its own diagnostic; never arm a partial defer.
                    | None when boundActions.Length <> actions.Length ->
                        restoreAvailability beforeActions
                        bodyState.ArmedUses <- beforeUses
                        None
                    | None ->
                        let cleanupId, next = SemanticContext.addCleanup bodyState.Context
                        bodyState.Context <- next
                        let functionId, bodyId = bodyAllocateFunctionBody ()

                        let captures =
                            demands
                            |> Seq.map (fun pair ->
                                let local = pair.Key
                                let mode, cleanup = pair.Value.Mode, pair.Value.Cleanup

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

                        let returnLocal, next = SemanticContext.addLocal bodyState.Context
                        bodyState.Context <- next

                        let statements =
                            (ClosureBinding.rewriteDefer demands captureParameters boundActions)
                            @ [ BoundReturn(
                                    returnLocal,
                                    { Kind = BoundUnitConstant
                                      Type = builtins.Unit
                                      Origin = range },
                                    range
                                ) ]

                        let generated =
                            { Declaration = header.FunctionId
                              Steps = deferSteps }

                        generatedFunctions.Add(functionId, generated)

                        let thunk, thunkHeader =
                            ClosureBinding.deferThunk
                                header
                                range
                                generated.Steps
                                builtins.Unit
                                functionId
                                bodyId
                                parameters
                                statements

                        BodyState.publishThunk bodyState header.GenericParameters thunk thunkHeader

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
                                    bodyTree
                                    value.Origin
                                    $"constant initializer does not match its declared type: {typeMismatch typeId value.Type}"
                            )
                        | _ -> Ok value)
                    |> Result.mapError List.singleton
                    |> Result.bind (fun value ->
                        if bodyState.Errors.Count > 0 then
                            Error(BodyState.reportableErrors bodyState)
                        else
                            Ok(
                                ConstantInitializerBinding value,
                                bodyState.DeferredThunks |> Seq.toList,
                                bodyState.Context
                            ))
                | None ->
                    let statements = bindStatements 0 header.Syntax.Body

                    // The authenticated host keeps the selected policy as a direct
                    // address. It owns pre-entry rejection; source needs no relay closure.
                    let statements =
                        if header.ConcurrencyPrimitive = Some RuntimeHostEntry then
                            match synchronize selectedBodyDischarge with
                            | Ok(Some discharge) ->
                                let local, next = SemanticContext.addLocal bodyState.Context
                                bodyState.Context <- next

                                BoundLocalDeclaration(local, false, discharge, header.Syntax.Range)
                                :: statements
                            | Ok None -> statements
                            | Error problem ->
                                bodyState.Errors.Add problem
                                statements
                        else
                            statements

                    match header.ResultType, header.Syntax.Body |> List.tryLast with
                    | resultType, Some(ReturnStatement(None, range)) when
                        resultType = builtins.Unit && bodyState.Errors.Count = 0
                        ->
                        bodyRecordCanonicalFix
                            { Id = "CAN002"
                              Range = range
                              Applicability = MachineApplicable
                              Replacement = ""
                              Message = "terminal Unit return is identical to lexical fallthrough"
                              Facts = [ "proof", "unit-fallthrough"; "function", header.Name ] }
                    | _ -> ()

                    // Fallthrough is decided before the implicit Unit return completes the
                    // body: that synthetic return carries no owner check of its own.
                    let fallsThrough = not (BoundFlow.sequenceDivergesWithFacts isNeverType statements)

                    if fallsThrough then
                        validateChangeRestoredAtEnd header.Syntax.Range

                    let statements =
                        completeBodyStatements header.Name header.ResultType header.Syntax.Range statements

                    if fallsThrough then
                        validatePatternOwners bodyState.PatternOwners None header.Syntax.Range

                        BodyState.validateFallthroughTakeParameters
                            bodyTree
                            bodyState
                            incomingRequiresDisposition
                            header.IsCleanup
                            parameters

                    BodyState.finishFunction bodyState header parameters statements

        let run =
            match header.CompilerPrimitive, header.ConcurrencyPrimitive, header.Syntax.DeclarationOnly with
            | Some ProcessArgumentCount, None, true
            | Some ProcessArgument, None, true
            | None, Some RetainedCallbackStart, true
            | None, Some RetainedCallbackFinish, true
            | None, Some StructuredCallbackScope, true
            | None, Some StructuredChildStart, true ->
                fun () ->
                    let discharge = selectedBodyDischarge ()

                    discharge
                    |> Result.mapError List.singleton
                    |> Result.bind (fun selected ->
                        ConcurrencyBinding.bindPrimitiveBody tree declarationState.Context header selected)
                    |> Result.map (fun (function', thunks, next) -> FunctionBodyBinding function', thunks, next)
            | _ -> prepareOrdinary ()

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


    let prepareFunction state bindInitializer header =
        prepareDefinition state bindInitializer false header None

    /// One inference round of a private bare-`fails` body: the escaping failures
    /// its marked edges capture under the current provisional callee contracts.
    /// The round publishes no facts: its caller runs it in a speculative frame
    /// (`LayerScope.Speculate`) that discards every layered store it wrote, and the
    /// final ordinary binding of the same body records the body's facts.
    let inferFailureMembers (state: ModuleState) bindInitializer (header: FunctionHeader) =
        match (prepareDefinition state bindInitializer true header None) () with
        | Ok(FunctionBodyBinding function', _, next) ->
            let builtins = SemanticContext.builtins next

            Ok(ClosureBinding.capturedFailureTypes builtins.AllocError function'.Body.Statements, next)
        | Ok(ConstantInitializerBinding _, _, _) -> invalidOp "function inference returned a constant initializer"
        | Error problems -> Error problems

    let prepareInitializer state bindInitializer (request: InitializerRequest) =
        prepareDefinition
            state
            bindInitializer
            false
            request.Header
            (Some(request.Value, request.Expected, request.TypeNames, request.Constants))
