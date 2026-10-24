// What this file is:
// FunctionSignatures owns signature preparation and signature/extern results.
// What it does:
// Admits capability witnesses, prepares type/effect/relation headers, adapts extern
// and imported headers, classifies declaration type demands, checks declaration forms,
// combines diagnostics, caches results and guards active demand chains.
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
    open SignatureBinding

    type State =
        private
            { Results: LayerMap<FunctionId, Result<FunctionHeader, Diagnostic list>>
              Active: HashSet<FunctionId> }

    type ExternState =
        private
            { Results: LayerMap<FunctionId, Result<ImportedFunction, Diagnostic list>>
              Active: HashSet<FunctionId> }

    let create scope : State =
        { Results = LayerMap(scope, Dictionary<FunctionId, Result<FunctionHeader, Diagnostic list>>())
          Active = HashSet<FunctionId>() }

    let createExtern scope : ExternState =
        { Results = LayerMap(scope, Dictionary<FunctionId, Result<ImportedFunction, Diagnostic list>>())
          Active = HashSet<FunctionId>() }

    /// The worker-private signature-completion state (T5.2).
    let fork (scope: LayerScope) (state: State) : State =
        { Results = scope.Forked state.Results
          Active = HashSet(state.Active) }

    /// The worker-private extern-completion state (T5.2).
    let forkExtern (scope: LayerScope) (state: ExternState) : ExternState =
        { Results = scope.Forked state.Results
          Active = HashSet(state.Active) }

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

    // IT4: bare `fails` infers a private body's normalized failure set. Public
    // (internal or exported), bodyless, interface/conformance, trusted, foreign
    // and unsafe boundaries spell their failure type.
    let inferredFailureProblem tree (conformanceId: ConformanceId option) (syntax: FunctionSyntax) =
        syntax.InferredFailure
        |> Option.bind (fun range ->
            let attribute name =
                syntax.Attributes
                |> List.exists (fun attribute ->
                    attribute.Text = name
                    || attribute.Text.StartsWith(name + "(", StringComparison.Ordinal))

            let boundary =
                if attribute "extern" then
                    Some "a foreign function"
                elif attribute "trusted" then
                    Some "a trusted function"
                elif attribute "unsafe" then
                    Some "an unsafe function"
                elif syntax.Visibility.IsSome then
                    Some "a public or exported function"
                elif conformanceId.IsSome then
                    Some "a conformance method"
                elif syntax.DeclarationOnly then
                    Some "a bodyless function"
                else
                    None

            boundary
            |> Option.map (fun boundary ->
                diagnostic
                    "SEM412"
                    tree
                    range
                    $"bare 'fails' is only admitted on private body-bearing functions; {boundary} spells its failure type"))

    /// Publishes a private bare-`fails` function's inferred failure contract.
    let replaceInferredFailure (state: State) (header: FunctionHeader) =
        state.Results[header.FunctionId] <- Ok header

    // Local errors precede diagnostics captured from dependent declarations.
    let finishDeclaration draft completedHeader dependencyProblems =
        draft.Problems.AddRange dependencyProblems

        match completedHeader with
        | Some header when draft.Problems.Count = 0 -> Ok header
        | _ when draft.Problems.Count > 0 -> Error(draft.Problems |> Seq.toList)
        | _ -> invalidOp "signature binding omitted its result and diagnostics"

    // Header preparation stops before allocation and before relation-path demands.
    // The driver alone chooses reserved declaration IDs versus fresh conformance IDs.
    type HeaderTypes =
        private
            { Tree: SyntaxTree
              I32Type: TypeId
              Syntax: FunctionSyntax
              Name: Token
              TrustedPrimitive: TrustedPrimitive option
              OwnerTypeId: TypeId option
              ConformanceId: ConformanceId option
              GenericParameters: SemanticGenericParameter list
              Constraints: SemanticConstraint list
              ReceiverTypes: TypeId list
              ParameterTypes: TypeId list
              ResultType: TypeId
              FailureType: Result<TypeId, Diagnostic> option }

    type HeaderEffects =
        private
            { Types: HeaderTypes
              FunctionId: FunctionId
              BodyId: BodyId
              Trusted: TrustedPrimitive option
              Effects: Set<string>
              DeclaredEffects: DeclaredEffects }

    let headerName tree (syntax: FunctionSyntax) =
        match syntax.Name with
        | None -> Error(diagnostic "SEM008" tree syntax.Range "function name is missing")
        | Some name -> Ok name

    let prepareHeaderTypes
        tree
        i32Type
        trustedPrimitive
        ownerTypeId
        conformanceId
        genericParameters
        constraints
        (syntax: FunctionSyntax)
        name
        parameterTypes
        resultType
        failureType
        =
        let receiverType =
            match syntax.Receiver, ownerTypeId with
            | None, _ -> Ok []
            | Some _, Some owner -> Ok [ owner ]
            | Some _, None -> Error(diagnostic "SEM154" tree syntax.Range "receiver requires an owning type")

        let errors =
            (parameterTypes
             |> List.choose (function
                 | Error problem -> Some problem
                 | Ok _ -> None))
            @ (syntax.Parameters
               |> List.choose (fun parameter ->
                   if parameter.Role <> Ordinary && parameter.Mode <> Look then
                       Some(
                           diagnostic
                               "SEM146"
                               tree
                               parameter.Range
                               "using and storage-destination parameters must use Look authority"
                       )
                   else
                       None))

        match errors, receiverType, resultType, failureType with
        | problem :: _, _, _, _ -> Error problem
        | [], Error problem, _, _ -> Error problem
        | [], _, Error problem, _ -> Error problem
        | [], _, _, Some(Error problem) -> Error problem
        | [], Ok receiverTypes, Ok resultType, failureType ->
            Ok
                { Tree = tree
                  I32Type = i32Type
                  Syntax = syntax
                  Name = name
                  TrustedPrimitive = trustedPrimitive
                  OwnerTypeId = ownerTypeId
                  ConformanceId = conformanceId
                  GenericParameters = genericParameters
                  Constraints = constraints
                  ReceiverTypes = receiverTypes
                  ParameterTypes = parameterTypes |> List.choose Result.toOption
                  ResultType = resultType
                  FailureType = failureType }

    // IDs are already supplied even when a later effect check rejects the header.
    let prepareHeaderEffects types functionId bodyId =
        let tree, syntax, trustedPrimitive =
            types.Tree, types.Syntax, types.TrustedPrimitive

        let trusted =
            if
                syntax.Attributes
                |> List.exists (fun attribute ->
                    attribute.Text = "trusted"
                    || attribute.Text.StartsWith("trusted(", StringComparison.Ordinal))
            then
                trustedPrimitive
            else
                None

        let effects = bindEffectNames syntax.Effects

        let pureEffect, noAlloc = effects.Contains "pure", effects.Contains "noalloc"
        let noPanic, noTrap = effects.Contains "no_panic", effects.Contains "no_trap"

        if (pureEffect && not noAlloc) || ((noPanic || noTrap) && not noAlloc) then
            Error(diagnostic "SEM196" tree syntax.Range "pure, no_panic, and no_trap require noalloc")
        else
            bindDeclaredEffects syntax.Effects
            |> Result.mapError (fun message -> diagnostic "SEM310" tree syntax.Range message)
            |> Result.bind (fun declaredEffects ->
                if pureEffect && not (Set.isEmpty declaredEffects.Domains) then
                    Error(diagnostic "SEM310" tree syntax.Range "pure cannot declare effect domains")
                else
                    let declaredEffects =
                        { declaredEffects with
                            DomainsSpecified = declaredEffects.DomainsSpecified || pureEffect }

                    Ok
                        { Types = types
                          FunctionId = functionId
                          BodyId = bodyId
                          Trusted = trusted
                          Effects = effects
                          DeclaredEffects = declaredEffects })

    let headerBoundaryTypes header =
        header.Types.ReceiverTypes, header.Types.ParameterTypes, header.Types.ResultType

    let finishHeader header relationResult =
        let types = header.Types
        let tree, syntax, name = types.Tree, types.Syntax, types.Name

        let i32Type, ownerTypeId, conformanceId =
            types.I32Type, types.OwnerTypeId, types.ConformanceId

        let genericParameters, constraints = types.GenericParameters, types.Constraints
        let receiverTypes, parameterTypes = types.ReceiverTypes, types.ParameterTypes
        let resultType, failureType = types.ResultType, types.FailureType
        let functionId, bodyId = header.FunctionId, header.BodyId

        let trusted, effects, declaredEffects =
            header.Trusted, header.Effects, header.DeclaredEffects

        let pureEffect, noAlloc = effects.Contains "pure", effects.Contains "noalloc"
        let noPanic, noTrap = effects.Contains "no_panic", effects.Contains "no_trap"

        relationResult
        |> Result.mapError (fun message -> diagnostic "SEM201" tree syntax.Range message)
        |> Result.map (fun (relations, _, accessSummary) ->
            { Syntax = syntax
              FunctionId = functionId
              BodyId = bodyId
              Name = name.Text
              Exported = Visibility.exported syntax.Visibility
              CExported =
                syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "export(.C)" || attribute.Text = "export(C)")
              ConcurrencyPrimitive =
                trusted
                |> Option.bind (function
                    | TrustedRuntimeHostEntry -> Some RuntimeHostEntry
                    | TrustedRuntimeScopeSpawn -> Some RuntimeScopeSpawn
                    | TrustedMutexAcquire -> Some MutexAcquire
                    | TrustedMutexScopedAcquire -> Some MutexScopedAcquire
                    | TrustedRwLockReadAcquire -> Some RwLockReadAcquire
                    | TrustedRwLockWriteAcquire -> Some RwLockWriteAcquire
                    | TrustedRwLockScopedReadAcquire -> Some RwLockScopedReadAcquire
                    | TrustedRwLockScopedWriteAcquire -> Some RwLockScopedWriteAcquire
                    | TrustedLockGuardRelease -> Some LockGuardRelease
                    | TrustedRetainedCallbackStart -> Some RetainedCallbackStart
                    | TrustedRetainedCallbackFinish -> Some RetainedCallbackFinish
                    | TrustedStructuredCallbackScope -> Some StructuredCallbackScope
                    | TrustedStructuredChildStart -> Some StructuredChildStart
                    | TrustedSuspendExecution
                    | TrustedProcessArgumentCount
                    | TrustedProcessArgument
                    | TrustedForeignThreadStartSupport
                    | TrustedForeignThreadJoinSupport -> None)
              RuntimeLinkRole =
                trusted
                |> Option.bind (function
                    | TrustedForeignThreadStartSupport -> Some ForeignThreadStartSupport
                    | TrustedForeignThreadJoinSupport -> Some ForeignThreadJoinSupport
                    | _ -> None)
              CompilerPrimitive =
                trusted
                |> Option.bind (function
                    | TrustedSuspendExecution -> Some SuspendExecution
                    | TrustedProcessArgumentCount -> Some ProcessArgumentCount
                    | TrustedProcessArgument -> Some ProcessArgument
                    | _ -> None)
              OwnerTypeId = ownerTypeId
              ConformanceId = conformanceId
              HasReceiver = syntax.Receiver.IsSome
              IsCleanup = syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "cleanup")
              GenericParameters = genericParameters
              GenerativeParameter =
                syntax.Attributes
                |> List.tryPick (fun attribute -> ScopedRuntimeDomain.tryMarkerName attribute.Text)
                |> Option.bind (fun name ->
                    genericParameters
                    |> List.tryFind (fun parameter -> parameter.Name = name)
                    |> Option.map _.TypeId)
              Constraints = constraints
              ParameterNames =
                (syntax.Receiver |> Option.map (fun _ -> [ "self" ]) |> Option.defaultValue [])
                @ (syntax.Parameters
                   |> List.map (fun parameter -> parameter.Name |> Option.map _.Text |> Option.defaultValue ""))
              ParameterRoles =
                (syntax.Receiver |> Option.map (fun _ -> [ Ordinary ]) |> Option.defaultValue [])
                @ (syntax.Parameters |> List.map _.Role)
              ParameterModes =
                (syntax.Receiver |> Option.map List.singleton |> Option.defaultValue [])
                @ (syntax.Parameters |> List.map _.Mode)
              ParameterTypes = receiverTypes @ parameterTypes
              ResultType = resultType
              FailureType = failureType |> Option.bind Result.toOption
              Pure = pureEffect
              NoAlloc = noAlloc
              NonBlocking = effects.Contains "nonblocking"
              NoPanic = noPanic
              NoTrap = noTrap
              DeclaredEffects = declaredEffects
              ExecutionCeiling =
                (match syntax.Execution with
                 | None -> Inferred
                 | Some SelectableExecutionSyntax -> AdmitsSelectable
                 | Some SuspendingExecutionSyntax -> RequiresSuspending)
              Relations = relations
              AccessSummary = accessSummary })
        |> Result.bind (DeclarationContracts.validatePrimitiveHeader tree i32Type)

    // Construct the existing imported header even when extern diagnostics exist;
    // the driver decides success after this pure adaptation, as in source binding.
    let externHeader moduleName moduleLink rawFfiAuthorized (header: FunctionHeader) =
        let bound: ImportedFunction =
            { FunctionId = header.FunctionId
              BodyId = header.BodyId
              Name = header.Name
              DeclarationKey = $"ffi/{moduleName}/{header.Name}"
              LinkName =
                DeclarationContracts.attributeArgument "extern_name" header.Syntax.Attributes
                |> Option.defaultValue header.Name
              Ffi =
                Some
                    { Convention =
                        match DeclarationContracts.attributeArgument "callconv" header.Syntax.Attributes with
                        | Some "WinApi"
                        | Some ".WinApi" -> WinApi
                        | _ -> C
                      NativeDependency = moduleLink |> Option.defaultValue ""
                      RawFfiAuthenticated = rawFfiAuthorized
                      Blocking = header.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown
                      TreatyIdentity = None
                      ResultProvenance = None }
              UnsafeCallerObligation = true
              OwnerTypeId = None
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              IsCleanup = false
              HasReceiver = false
              ParameterNames = header.ParameterNames
              ParameterRoles = header.ParameterRoles
              ParameterModes = header.ParameterModes
              ParameterTypes = header.ParameterTypes
              TakeFailureDispositions = []
              TakeRetentions = []
              ResultType = header.ResultType
              FailureType = None
              Pure = false
              NoAlloc = header.NoAlloc
              NonBlocking = header.DeclaredEffects.Blocking = Some BlockingPolicy.NonBlocking
              Effects = Set.add EffectDomain.Ffi header.DeclaredEffects.Domains
              Blocking = header.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown
              MayPanic = false
              MayTrap = false
              ActualExecution = Direct
              Execution = Direct
              EntersRuntimeHost = false
              AsyncAbiDigest = None
              Relations = header.Relations
              LockOrder = LockOrderSummary.empty
              AccessSummary = header.AccessSummary
              OpaqueAccess = None
              // A foreign function's relations are its declaration's.
              StatedRelations = true }

        bound

    let emptySyntax () : FunctionSyntax =
        { Attributes = []
          Visibility = None
          Name = None
          GenericParameters = []
          Receiver = None
          Parameters = []
          ReturnType = None
          FailureType = None
          InferredFailure = None
          Execution = None
          Effects = []
          Constraints = []
          DeclarationOnly = true
          Body = []
          Range = SyntheticOrigin.range }

    // Imported templates keep their own header metadata and suppress the ordinary
    // row with the same ID. Only ordinary imports synthesize the unsafe attribute.
    let importedHeaders (importedFunctions: ImportedFunction list) (importedTemplates: ImportedGenericFunction list) =
        let importedTemplateFunctionIds =
            importedTemplates |> List.map _.Function.FunctionId |> Set.ofList

        importedFunctions
        |> List.filter (fun imported -> not (importedTemplateFunctionIds.Contains imported.FunctionId))
        |> List.map (fun (imported: ImportedFunction) ->
            ({ Syntax =
                { emptySyntax () with
                    Attributes =
                        if imported.UnsafeCallerObligation then
                            [ { Kind = UnsafeKeyword
                                Text = "unsafe"
                                Range = SyntheticOrigin.range } ]
                        else
                            []
                    Receiver =
                        if imported.HasReceiver then
                            imported.ParameterModes |> List.tryHead
                        else
                            None }
               FunctionId = imported.FunctionId
               BodyId = imported.BodyId
               Name = imported.Name
               Exported = true
               CExported = false
               ConcurrencyPrimitive = imported.ConcurrencyPrimitive
               RuntimeLinkRole = imported.RuntimeLinkRole
               CompilerPrimitive = None
               OwnerTypeId = imported.OwnerTypeId
               ConformanceId = None
               IsCleanup = imported.IsCleanup
               HasReceiver = imported.HasReceiver
               GenericParameters = []
               GenerativeParameter = None
               Constraints = []
               ParameterNames = imported.ParameterNames
               ParameterRoles = imported.ParameterRoles
               ParameterModes = imported.ParameterModes
               ParameterTypes = imported.ParameterTypes
               ResultType = imported.ResultType
               FailureType = imported.FailureType
               Pure = imported.Pure
               NoAlloc = imported.NoAlloc
               NonBlocking = imported.NonBlocking
               NoPanic = not imported.MayPanic
               NoTrap = not imported.MayTrap
               DeclaredEffects =
                 { Domains = imported.Effects
                   DomainsSpecified = true
                   Blocking = Some imported.Blocking }
               ExecutionCeiling =
                 match imported.Execution with
                 | Direct -> Inferred
                 | Selectable -> AdmitsSelectable
                 | Suspending -> RequiresSuspending
               Relations = imported.Relations
               AccessSummary = imported.AccessSummary }
            : FunctionHeader))

    let importedTemplateHeaders (importedTemplates: ImportedGenericFunction list) =
        importedTemplates
        |> List.map (fun template ->
            let function' = template.Function

            ({ Syntax =
                { emptySyntax () with
                    Receiver =
                        if function'.HasReceiver then
                            function'.ParameterModes |> List.tryHead
                        else
                            None }
               FunctionId = function'.FunctionId
               BodyId = function'.BodyId
               Name = function'.Name
               Exported = true
               CExported = false
               ConcurrencyPrimitive = function'.ConcurrencyPrimitive
               RuntimeLinkRole = function'.RuntimeLinkRole
               CompilerPrimitive = None
               OwnerTypeId = function'.OwnerTypeId
               ConformanceId = None
               IsCleanup = function'.IsCleanup
               HasReceiver = function'.HasReceiver
               GenericParameters = template.GenericParameters
               GenerativeParameter = template.GenerativeParameter
               Constraints = template.Constraints
               ParameterNames = function'.ParameterNames
               ParameterRoles = function'.ParameterRoles
               ParameterModes = function'.ParameterModes
               ParameterTypes = function'.ParameterTypes
               ResultType = function'.ResultType
               FailureType = function'.FailureType
               Pure = template.Pure
               NoAlloc = template.NoAlloc
               NonBlocking = template.NonBlocking
               NoPanic = not function'.MayPanic
               NoTrap = not function'.MayTrap
               DeclaredEffects =
                 { Domains = template.Effects
                   DomainsSpecified = true
                   Blocking = Some template.Blocking }
               ExecutionCeiling =
                 match function'.Execution with
                 | Direct -> Inferred
                 | Selectable -> AdmitsSelectable
                 | Suspending -> RequiresSuspending
               Relations = function'.Relations
               AccessSummary = function'.AccessSummary }
            : FunctionHeader))

    // Declaration type preparation classifies syntax without resolving dependencies.
    // A parameter witness wins before erased-boundary admission; generic restrictions
    // fail before interface lookup. The driver performs the selected demand and
    // adopts any opaque/erased identity in the original signature order.
    type DeclarationTypeDemand =
        | ResolvedDeclarationType of TypeId
        | OrdinaryDeclarationType of TypeSyntax option
        | InterfaceDeclarationType of TypeSyntax

    let isCapabilityWitness (interfaces: Map<string, InterfaceReference>) (parameter: ParameterSyntax) =
        parameter.Role = UsingCapability
        && parameter.Type.Boundary = NamedTypeSyntax
        && (parameter.Type.Name
            |> Option.exists (fun name -> interfaces.ContainsKey name.Text))

    let prepareResultType tree noGenericParameters (syntax: TypeSyntax option) =
        match syntax with
        | Some { Boundary = OpaqueInterfaceSyntax } as boundary ->
            if not noGenericParameters then
                Error(
                    diagnostic
                        "SEM182"
                        tree
                        boundary.Value.Range
                        "generic opaque interface returns require projected generic capsules"
                )
            else
                Ok(
                    InterfaceDeclarationType
                        { boundary.Value with
                            Boundary = NamedTypeSyntax }
                )
        | Some { Boundary = ErasedInterfaceSyntax } ->
            Error(
                diagnostic
                    "SEM180"
                    tree
                    syntax.Value.Range
                    "erased interface type requires a verified runtime dispatch representation"
            )
        | _ -> Ok(OrdinaryDeclarationType syntax)

    let prepareParameterType tree noGenericParameters (capabilityTypes: Map<int, TypeId>) (syntax: TypeSyntax option) =
        match syntax with
        | Some syntax when capabilityTypes.ContainsKey syntax.Range.Start ->
            Ok(ResolvedDeclarationType capabilityTypes[syntax.Range.Start])
        | Some { Boundary = ErasedInterfaceSyntax } as boundary ->
            if not noGenericParameters then
                Error(
                    diagnostic
                        "SEM192"
                        tree
                        boundary.Value.Range
                        "generic erased parameters require projected dispatch capsules"
                )
            else
                Ok(
                    InterfaceDeclarationType
                        { boundary.Value with
                            Boundary = NamedTypeSyntax }
                )
        | _ -> Ok(OrdinaryDeclarationType syntax)
