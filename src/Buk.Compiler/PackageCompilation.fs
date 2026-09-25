// What this file is:
// PackageCompilation.
// What it does:
// Dependency package composition and projection production, with opt-in nested phase timing.
// Why and how:
// A build-local dictionary owns materialized libraries; checked physical output is adapted into projection and link inputs without a second ABI policy.
// Each library compiles through LibraryCompilationMemo, which either replays a retained in-process compilation or runs the leaf/dependent compiler once; every build still writes its own staged bundle/object and consumers admit bundles from those files.
// Measurement spans name repeated HIR, ABI, parse and projection work. Leaf emission reuses admitted HIR; dependent emission reuses the source-free CodegenUnit. Public raw-input admission is unchanged.
// A library's diagnostics index its own entry source, so its compile failure carries that source (PackageDiagnostics), with PRJ032 replacing a cascade caused by missing authority; the memo never retains a failure, so this attribution runs on every failing request.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Json
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax


module internal PackageCompilation =
    open CompilationHost
    open SourceFreeDependencies
    open SourceFreeCompilationHost

    let projectPackageInterfaceFromAdmitted
        package
        cohort
        builtins
        (boundModule: BoundModule)
        (verified: VerifiedHir)
        targets
        tooling
        native
        =
        Projection.projectModule package cohort builtins boundModule verified targets tooling native

    let projectPackageInterface package cohort builtins (boundModule: BoundModule) targets tooling native =
        Hir.lower { Module = boundModule; Main = None }
        |> Hir.verifyLibrary builtins
        |> Result.mapError VerificationFailed
        |> Result.bind (fun verified ->
            projectPackageInterfaceFromAdmitted package cohort builtins boundModule verified targets tooling native)

    let emitPackageInterfaceFromAdmitted
        trustKey
        path
        package
        cohort
        builtins
        boundModule
        verified
        targets
        tooling
        native
        =
        projectPackageInterfaceFromAdmitted package cohort builtins boundModule verified targets tooling native
        |> Result.bind (fun input -> Projection.emit trustKey path input)

    let emitPackageInterface trustKey path package cohort builtins boundModule targets tooling native =
        projectPackageInterface package cohort builtins boundModule targets tooling native
        |> Result.bind (fun input -> Projection.emit trustKey path input)

    let ffiNativeCompanionWithContracts package (boundModule: BoundModule) contracts =
        let localRequirements =
            boundModule.NativeDependencies
            |> List.choose (fun dependency ->
                StableKey.create $"{StableKey.value package}/native/{dependency}"
                |> Result.toOption)

        let importedRequirements =
            contracts
            |> List.choose (fun contract ->
                match contract.Shape with
                | FunctionDeclaration { Ffi = Some ffi } ->
                    let owner = StableKey.value contract.ModuleKey |> fun value -> value.Split('/')[0]
                    StableKey.create $"{owner}/native/{ffi.NativeDependency}" |> Result.toOption
                | _ -> None)

        let requirements = (localRequirements @ importedRequirements) |> List.distinct

        if List.isEmpty requirements then
            None
        else
            Some(Projection.nativeCompanion requirements)

    let ffiNativeCompanion package boundModule =
        ffiNativeCompanionWithContracts package boundModule []

    let projectionTarget
        (snapshot: WorkspaceSnapshot)
        (builtins: BuiltinTypes)
        (bound: BoundModule)
        (unit: CodegenUnit)
        (symbols: Map<FunctionId, string>)
        (projection: ProjectionInput)
        =
        let keys = Dictionary<TypeId, StableKey>()

        BuiltinTypeIdentity.all
        |> List.iter (fun (identity, _) ->
            let typeId = BuiltinTypes.id builtins identity
            let value = BuiltinTypeIdentity.stableKey identity

            keys[typeId] <-
                StableKey.create value
                |> Result.defaultWith (fun _ -> invalidOp "invalid builtin key"))

        let declarationKeys =
            projection.Declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration _ -> Some(declaration.Name, declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let declarationsByKey =
            projection.Declarations
            |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
            |> Map.ofList

        for definition in bound.Types do
            Map.tryFind definition.Name declarationKeys
            |> Option.iter (fun key ->
                keys[definition.TypeId] <- key

                match definition.Kind with
                | OpaqueType representation ->
                    Map.tryFind key declarationsByKey
                    |> Option.bind (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration { Kind = OpaqueContract representationKey } -> Some representationKey
                        | _ -> None)
                    |> Option.iter (fun representationKey -> keys[representation] <- representationKey)
                | _ -> ())

        for template in bound.TypeTemplates do
            Map.tryFind template.Definition.Name declarationKeys
            |> Option.iter (fun key -> keys[template.Definition.TypeId] <- key)

        let applicationKeys =
            projection.TypeApplications
            |> List.map (fun contract -> (contract.TemplateKey, contract.ArgumentKeys), contract.TypeKey)
            |> Map.ofList

        let arrayKeys =
            projection.FixedArrays
            |> List.map (fun contract -> (contract.ElementTypeKey, contract.Length), contract.TypeKey)
            |> Map.ofList

        let functionPointerKeys =
            projection.Declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration { Kind = CFunctionPointerContract(convention, parameters, result) } ->
                    Some((convention, parameters, result), declaration.DeclarationKey)
                | _ -> None)
            |> Map.ofList

        let nodes = ResizeArray<TypeId * TypeId list * (unit -> StableKey option)>()

        // Target layout needs concrete application identities only. Dependent
        // scalar recipes remain in generic projection metadata.
        for argument in bound.ConstantArguments do
            let literal =
                match argument.Term.Expression with
                | ScalarValue(ScalarInt32 value) -> Some(Int32ConstantContract value)
                | ScalarValue(ScalarInt64 value) -> Some(Int64ConstantContract value)
                | ScalarValue(ScalarUnsigned value) -> Some(UnsignedConstantContract value)
                | ScalarValue(ScalarBoolean value) -> Some(BooleanConstantContract value)
                | _ -> None

            match literal, keys.TryGetValue argument.Term.ValueType with
            | Some value, (true, valueType) ->
                keys[argument.TypeId] <-
                    Projection.scalarConstantKey
                        { ValueTypeKey = valueType
                          Kind = ScalarValueContract value }
            | _ -> ()

        for application in bound.TypeApplications do
            if not (keys.ContainsKey application.TypeId) then
                nodes.Add(
                    application.TypeId,
                    application.TemplateTypeId :: application.Arguments,
                    fun () ->
                        let arguments = application.Arguments |> List.map keys.TryGetValue

                        if keys.ContainsKey application.TemplateTypeId && arguments |> List.forall fst then
                            Map.tryFind (keys[application.TemplateTypeId], arguments |> List.map snd) applicationKeys
                        else
                            None
                )

        for array in bound.FixedArrays do
            if not (keys.ContainsKey array.TypeId) then
                nodes.Add(
                    array.TypeId,
                    array.ElementTypeId :: ConstantExtent.dependencies array.Length,
                    fun () ->
                        if keys.ContainsKey array.ElementTypeId then
                            match array.Length with
                            | KnownExtent length ->
                                Map.tryFind (keys[array.ElementTypeId], KnownExtentContract length) arrayKeys
                            | DependentExtent identity when keys.ContainsKey identity ->
                                Map.tryFind
                                    (keys[array.ElementTypeId], DependentExtentContract keys[identity])
                                    arrayKeys
                            | DependentExtent _ -> None
                        else
                            None
                )

        for definition in bound.Types do
            match definition.Kind with
            | CFunctionPointerType(convention, parameters, result) when not (keys.ContainsKey definition.TypeId) ->
                nodes.Add(
                    definition.TypeId,
                    result :: parameters,
                    fun () ->
                        let parameterKeys = parameters |> List.map keys.TryGetValue

                        if keys.ContainsKey result && parameterKeys |> List.forall fst then
                            Map.tryFind (convention, parameterKeys |> List.map snd, keys[result]) functionPointerKeys
                        else
                            None
                )
            | _ -> ()

        let maxNodes = 16384
        let maxEdges = 65536

        let edgeCount =
            nodes
            |> Seq.sumBy (fun (_, dependencies, _) -> dependencies |> List.distinct |> List.length |> int64)

        let mutable targetPairingProblem = None

        if nodes.Count > maxNodes || edgeCount > int64 maxEdges then
            targetPairingProblem <- Some "BKI504 target type graph exceeds the bounded pairing budget"
        else
            let waiting = Dictionary<TypeId, ResizeArray<int>>()
            let remaining = Array.zeroCreate nodes.Count
            let attempted = Array.zeroCreate nodes.Count

            nodes
            |> Seq.iteri (fun index (_, dependencies, _) ->
                let dependencies = dependencies |> List.distinct
                remaining[index] <- dependencies |> List.filter (keys.ContainsKey >> not) |> List.length

                dependencies
                |> List.iter (fun dependency ->
                    let values =
                        match waiting.TryGetValue dependency with
                        | true, values -> values
                        | _ ->
                            let values = ResizeArray<int>()
                            waiting[dependency] <- values
                            values

                    values.Add index))

            let ready = Queue<int>()

            remaining
            |> Array.iteri (fun index count ->
                if count = 0 then
                    ready.Enqueue index)

            while ready.Count > 0 do
                let index = ready.Dequeue()

                if not attempted[index] then
                    attempted[index] <- true
                    let target, _, resolve = nodes[index]

                    match resolve () with
                    | Some key ->
                        keys[target] <- key

                        match waiting.TryGetValue target with
                        | true, values ->
                            values
                            |> Seq.iter (fun dependent ->
                                remaining[dependent] <- remaining[dependent] - 1

                                if remaining[dependent] = 0 then
                                    ready.Enqueue dependent)
                        | _ -> ()
                    | None -> ()

        Projection.tryPublicAbiTypeKeys projection.Declarations projection.TypeApplications projection.FixedArrays
        |> Result.mapError (fun problem -> InfrastructureFailure $"{problem}")
        |> Result.bind (fun required ->

            let concreteLayouts =
                (unit.Layout.Types
                 |> List.choose (fun layout ->
                     match keys.TryGetValue layout.TypeId with
                     | true, key when required.Contains key ->
                         Some(
                             key,
                             { Size = layout.Size
                               Alignment = layout.Alignment }
                         )
                     | _ -> None))
                @ (projection.Declarations
                   |> List.choose (fun declaration ->
                       match declaration.Shape with
                       | TypeDeclaration { Kind = CFunctionPointerContract _ } when
                           required.Contains declaration.DeclarationKey
                           ->
                           Some(declaration.DeclarationKey, { Size = 8; Alignment = 8 })
                       | TypeDeclaration { Kind = CallableTypeContract _ } when
                           required.Contains declaration.DeclarationKey
                           ->
                           let size, alignment = ValueLayout.callable
                           Some(declaration.DeclarationKey, { Size = size; Alignment = alignment })
                       | _ -> None))
                @ (bound.Types
                   |> List.choose (fun definition ->
                       match definition.Kind, keys.TryGetValue definition.TypeId with
                       | OpaqueType _, (true, key) ->
                           Map.tryFind key declarationsByKey
                           |> Option.bind (fun declaration ->
                               match declaration.Shape with
                               | TypeDeclaration { Kind = OpaqueContract representationKey } when
                                   required.Contains representationKey
                                   ->
                                   Some representationKey
                               | TypeDeclaration { Kind = OpaqueInlineContract } when required.Contains key ->
                                   Some key
                               | _ -> None)
                           |> Option.bind (fun layoutKey ->
                               unit.Layout.Types
                               |> List.tryFind (fun layout -> layout.TypeId = definition.TypeId)
                               |> Option.map (fun layout ->
                                   layoutKey,
                                   { Size = layout.Size
                                     Alignment = layout.Alignment }))
                       | _ -> None))
                |> List.distinctBy fst

            let concreteKeys = concreteLayouts |> List.map fst |> Set.ofList

            let symbolicLayouts =
                (projection.Declarations
                 |> List.choose (fun declaration ->
                     match declaration.Shape with
                     | TypeDeclaration { Kind = OpaqueContract _ } -> None
                     | TypeDeclaration type' when
                         not type'.GenericParameters.IsEmpty
                         && not (concreteKeys.Contains declaration.DeclarationKey)
                         ->
                         Some declaration.DeclarationKey
                     | _ -> None))
                @ (bound.TypeApplications
                   |> List.choose (fun application ->
                       match keys.TryGetValue application.TypeId with
                       | true, key when
                           required.Contains key
                           && not application.Concrete
                           && not (concreteKeys.Contains key)
                           ->
                           Some key
                       | _ -> None))
                @ (projection.TypeApplications
                   |> List.choose (fun application ->
                       if
                           not (required.Contains application.TypeKey)
                           || concreteKeys.Contains application.TypeKey
                       then
                           None
                       else
                           Some application.TypeKey))
                |> List.distinct
                |> List.map (fun key -> key, { Size = 0; Alignment = 1 })

            let layouts = concreteLayouts @ symbolicLayouts

            if targetPairingProblem.IsSome then
                Error(InfrastructureFailure targetPairingProblem.Value)
            elif layouts |> List.map fst |> Set.ofList <> required then
                let missing =
                    Set.difference required (layouts |> List.map fst |> Set.ofList)
                    |> Set.toList
                    |> List.map StableKey.value
                    |> String.concat ", "

                Error(InfrastructureFailure $"BKI504 target layout coverage is incomplete: {missing}")
            else
                let projectedAsyncSymbols =
                    Seq.append projection.Declarations (projection.Generics |> Seq.collect _.PrivateDeclarations)
                    |> Seq.choose (fun declaration ->
                        match declaration.Shape, declaration.CodeSymbol with
                        | FunctionDeclaration function', Some symbol when
                            function'.ActualExecution = SuspendingContract
                            ->
                            Some symbol
                        | _ -> None)
                    |> Set.ofSeq

                let asyncAbis =
                    [ yield!
                          unit.Runtime.AsyncFunctions
                          |> Map.toList
                          |> List.choose (fun (functionId, plan) ->
                              Map.tryFind functionId symbols
                              |> Option.bind (fun symbol ->
                                  if projectedAsyncSymbols.Contains symbol then
                                      Some(symbol, plan.AsyncAbiDigest)
                                  else
                                      None))
                      yield!
                          (Pipeline.value unit.Mir).ImportedFunctions
                          |> List.choose (fun imported ->
                              if projectedAsyncSymbols.Contains imported.LinkName then
                                  imported.AsyncAbiDigest |> Option.map (fun digest -> imported.LinkName, digest)
                              else
                                  None) ]
                    |> List.distinct

                let abiAnchors =
                    [ yield Projection.asyncAbiAnchor projection.Package unit.Runtime.AsyncAbiDigest
                      match unit.Abi.NativeThread with
                      | Some native -> yield Projection.nativeThreadAbiAnchor native.AbiDigest
                      | None -> () ]

                Ok(Projection.targetOverlayWithAsyncContracts snapshot.Target.Triple 64 layouts asyncAbis abiAnchors))

    // A build places each dependency's package interface and object side by side in its
    // private staging directory; the linker receives the object path from this pair.
    let libraryPaths outputRoot (snapshot: WorkspaceSnapshot) =
        Path.Combine(outputRoot, snapshot.Manifest.Name + ".bki"),
        Path.Combine(
            outputRoot,
            snapshot.Manifest.Name
            + if snapshot.Target.Triple = "x86_64-pc-windows-msvc" then
                  ".obj"
              else
                  ".o"
        )

    // The producer re-admits its emitted interface through the ordinary consumer route
    // before the bytes may be retained. Bytes are read on both sides of that check and
    // must agree, so the retained copy is exactly what was authenticated and verified.
    let private verifiedBundleBytes work trust package cohort bundlePath =
        let emitted = File.ReadAllBytes bundlePath

        loadLibraryDependency work trust package cohort bundlePath (SemanticContext.create ())
        |> Result.bind (fun _ ->
            let current = File.ReadAllBytes bundlePath

            if MemoryExtensions.SequenceEqual(ReadOnlySpan<byte> current, ReadOnlySpan<byte> emitted) then
                Ok emitted
            else
                Error(InfrastructureFailure "BKI406 staged package interface changed during producer verification"))

    let compileLeafLibrary work root signer trust cohort outputRoot (snapshot: WorkspaceSnapshot) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let package =
            StableKey.create snapshot.Manifest.Name |> Result.mapError InfrastructureFailure

        package
        |> Result.bind (fun package ->
            work.Queries.Measure(
                "leaf-parse-bind",
                fun () ->
                    Parser.parsePackageWithCancellation work.Cancellation snapshot.Sources
                    |> Binding.bindPackageModuleWithWork
                        (checkInferenceWork work)
                        snapshot.Manifest.Name
                        (FfiBindgen.authenticateIn root snapshot)
                        (FfiBindgen.authenticateTrustedIn root snapshot)
                        (FfiBindgen.authenticateCanonicalStdIn root snapshot)
                        context
                    |> Result.mapError (Diagnostics.order >> UserDiagnostics)
            )
            |> Result.bind (fun bound ->
                let program = { Module = bound; Main = None }

                work.Queries.Measure(
                    "leaf-hir-lower-verify",
                    fun () ->
                        Hir.lower program
                        |> Hir.verifyLibrary builtins
                        |> Result.mapError InfrastructureFailure
                )
                |> Result.bind (fun hir ->
                    work.Queries.Measure(
                        "leaf-mir",
                        fun () ->
                            let generic = Pipeline.lower builtins hir

                            Pipeline.instantiateWithWork (checkMirWork work) generic
                            |> Result.bind (Pipeline.specializeWithWork (checkMirWork work))
                            |> Result.bind (Pipeline.primitiveWithWork (checkMirWork work))
                            |> Result.bind (Pipeline.codegenReadyWithWork (checkMirWork work))
                            |> Result.mapError (
                                MirSourceDiagnostics.failure (PackageSources.text snapshot.Sources) generic
                                >> CompilerFailure.localize snapshot.Sources
                            )
                    )
                    |> Result.bind (fun mir ->
                        work.Queries.Measure(
                            "leaf-abi-plan",
                            fun () ->
                                Abi.planForLoaderProfile
                                    snapshot.Profile
                                    snapshot.Target
                                    (ToolchainObservation.create snapshot.ToolchainIdentity)
                                    mir
                        )
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun unit ->
                            work.Queries.Measure(
                                "preliminary-projection",
                                fun () ->
                                    Projection.projectModuleWithClosureAndSymbols
                                        []
                                        []
                                        []
                                        []
                                        package
                                        cohort
                                        builtins
                                        bound
                                        hir
                                        []
                                        None
                                        (ffiNativeCompanion package bound)
                                    |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                            )
                            |> Result.bind (fun (preliminary, symbols) ->
                                work.Queries.Measure(
                                    "llvm-emit",
                                    fun () ->
                                        Backend.emitLibraryObjectWithAsyncAbiAnchors
                                            symbols
                                            (Projection.asyncAbiAnchor package unit.Runtime.AsyncAbiDigest)
                                            []
                                            unit
                                        |> Result.mapError InfrastructureFailure
                                )
                                |> Result.bind (fun artifact ->
                                    let native = ffiNativeCompanion package bound

                                    projectionTarget snapshot builtins bound unit symbols preliminary
                                    |> Result.bind (fun target ->
                                        let bundlePath, _ = libraryPaths outputRoot snapshot

                                        work.Queries.Measure(
                                            "package-interface-emit",
                                            fun () ->
                                                emitPackageInterfaceFromAdmitted
                                                    signer
                                                    bundlePath
                                                    package
                                                    cohort
                                                    builtins
                                                    bound
                                                    hir
                                                    [ target ]
                                                    None
                                                    native
                                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                        )
                                        |> Result.bind (fun _ ->
                                            verifiedBundleBytes work trust package cohort bundlePath
                                            |> Result.map (fun bundle ->
                                                { LibraryCompilationMemo.Bundle = bundle
                                                  LibraryCompilationMemo.Object = artifact.ObjectBytes }))))))))))

    let private modulePathText (module': ModuleSyntax) =
        module'.Path |> List.map _.Text |> String.concat "."

    let private importPathText (import': ImportSyntax) =
        import'.Path |> List.map _.Text |> String.concat "."

    // `owners` maps each import path to the one package that owns it (sourceFreeImports builds it
    // once); this dependency serves exactly the imports whose path it owns.
    let importedDeclarations
        work
        (root: WorkspaceSnapshot)
        (snapshot: WorkspaceSnapshot)
        (owners: Map<string, string>)
        (dependencySnapshot: WorkspaceSnapshot)
        dependency
        =
        let imports =
            work.Queries.Measure("import-parse", fun () -> Parser.parsePackage snapshot.Sources)
            |> _.Imports

        let contracts = Projection.declarations dependency.Bundle

        let dependencyTree =
            work.Queries.Measure("import-parse", fun () -> Parser.parsePackage dependencySnapshot.Sources)

        // A named import selects an exported declaration of exactly the imported module. A name
        // the dependency declares without `export` is reported with its declaring file.
        let unexported (path: string) (member': Token) =
            let declaring =
                dependencyTree.Modules
                |> List.tryFind (fun module' -> modulePathText module' = path)
                |> Option.bind (fun module' ->
                    let inside (range: TextRange) =
                        range.Start >= module'.Extent.Start
                        && range.Start <= TextRange.finish module'.Extent

                    let declared =
                        [ for function' in dependencyTree.Functions do
                              yield function'.Name, function'.Visibility
                          for type' in dependencyTree.Types do
                              yield type'.Name, type'.Visibility
                          for alias in dependencyTree.TypeAliases do
                              yield alias.Name, alias.Visibility
                          for interface' in dependencyTree.Interfaces do
                              yield interface'.Name, interface'.Visibility
                          for constant in dependencyTree.Constants do
                              yield constant.Name, constant.Visibility ]

                    declared
                    |> List.tryPick (fun (name, visibility) ->
                        match name with
                        | Some name when name.Text = member'.Text && inside name.Range ->
                            let file =
                                PackageSources.tryMemberAt name.Range.Start dependencySnapshot.Sources
                                |> Option.map _.RelativePath
                                |> Option.defaultValue "buk.toml"

                            Some(Visibility.ofKeyword visibility, file)
                        | _ -> None))

            match declaring with
            | Some(InternalVisibility, file) ->
                $"'{member'.Text}' is internal to package '{dependencySnapshot.Manifest.Name}' (declared in {file}) and is not exported"
            | Some(PrivateVisibility, file) ->
                $"'{member'.Text}' is private to module {path} of package '{dependencySnapshot.Manifest.Name}' (declared in {file}) and is not exported"
            | _ -> $"module {path} of package '{dependencySnapshot.Manifest.Name}' does not export '{member'.Text}'"

        let moduleKey path =
            $"{dependencySnapshot.Manifest.Name}/{path}"

        let explicit =
            imports
            |> List.filter (fun import' ->
                Map.tryFind (importPathText import') owners = Some dependencySnapshot.Manifest.Name)
            |> List.collect (fun import' ->
                let path = importPathText import'

                import'.Members
                |> List.map (fun member' ->
                    contracts
                    |> List.tryFind (fun contract ->
                        contract.Name = member'.Text
                        && StableKey.value contract.ModuleKey = moduleKey path
                        && not (
                            (StableKey.value contract.DeclarationKey).Contains("/member/", StringComparison.Ordinal)
                        ))
                    |> Option.map (_.DeclarationKey >> Ok)
                    |> Option.defaultValue (
                        Error
                            { Id = "SEM212"
                              Category = Semantic
                              Stage = "import"
                              FileId = Some(Text.fileId (PackageSources.text snapshot.Sources))
                              Range = Some member'.Range
                              Message = unexported path member'
                              Related = []
                              Notes = [] }
                    )))

        let compilerOwned =
            contracts
            |> List.map (fun contract -> contract.Name, contract.DeclarationKey)
            |> FfiBindgen.authenticateBuiltinProtocolIn root dependencySnapshot BuiltinProtocolIdentity.Option
            |> Option.map (Ok >> List.singleton)
            |> Option.defaultValue []

        explicit @ compilerOwned
        |> List.distinct
        |> List.fold
            (fun state item ->
                state
                |> Result.bind (fun values ->
                    item
                    |> Result.mapError (List.singleton >> UserDiagnostics)
                    |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.map List.rev

    let sourceFreeImports work (root: WorkspaceSnapshot) (snapshot: WorkspaceSnapshot) dependencies =
        let canonicalTypeKeys (dependency: WorkspaceSnapshot) =
            let pending = Stack<WorkspaceSnapshot>()
            let visited = HashSet<string>(StringComparer.Ordinal)
            let mutable keys = Set.empty
            pending.Push dependency

            while pending.Count > 0 do
                let current = pending.Pop()

                if visited.Add(ContentHash.value current.Identity) then
                    FfiBindgen.authenticateCanonicalStdIn root current
                    |> Option.bind (Ffi.canonicalSemantics current.Manifest.Name)
                    |> Option.iter (fun semantics ->
                        keys <-
                            semantics
                            |> Set.filter (fun key ->
                                AuthenticatedTypeIdentity.tryStableKey key |> Option.isSome
                                || AuthenticatedProtocolIdentity.tryStableKey key |> Option.isSome
                                || key = "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut")
                            |> Set.toList
                            |> List.choose (StableKey.create >> Result.toOption)
                            |> Set.ofList
                            |> Set.union keys)

                    current.Dependencies |> List.iter (snd >> pending.Push)

            keys

        // Import paths resolve exactly among this package's modules and its direct dependencies'
        // exported modules (those whose bundle projects a declaration); a path that names more
        // than one of them is ambiguous. A dependency module without exports is still a module,
        // so importing from it reports what it does not export.
        let tree =
            work.Queries.Measure("import-parse", fun () -> Parser.parsePackage snapshot.Sources)

        // Only direct dependencies serve import paths; the transitive ones are loaded for the
        // capsules they own and contribute no required declaration.
        let isDirect (library: WorkspaceSnapshot) =
            snapshot.Dependencies
            |> List.exists (fun (_, dependency) -> dependency.ManifestPath = library.ManifestPath)

        let directDependencies =
            dependencies
            |> List.filter (fun ((library: WorkspaceSnapshot), _) -> isDirect library)

        let exported =
            directDependencies
            |> List.collect (fun ((library: WorkspaceSnapshot), dependency) ->
                let prefix = library.Manifest.Name + "/"

                Projection.declarations dependency.Bundle
                |> List.choose (fun contract ->
                    let key = StableKey.value contract.ModuleKey

                    if key.StartsWith(prefix, StringComparison.Ordinal) then
                        Some(key.Substring prefix.Length, library.Manifest.Name)
                    else
                        None))

        let candidates entries =
            entries
            |> List.distinct
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ values -> values |> List.map snd)

        let visible =
            exported
            @ (tree.Modules
               |> List.map (fun module' -> modulePathText module', snapshot.Manifest.Name))
            |> candidates

        // A dependency module without exports is still a module: an import of it that no other
        // module claims is served by that dependency, which reports what it does not export.
        let unexported =
            directDependencies
            |> List.collect (fun ((library: WorkspaceSnapshot), _) ->
                work.Queries.Measure("import-parse", fun () -> Parser.parsePackage library.Sources)
                |> _.Modules
                |> List.map (fun module' -> modulePathText module', library.Manifest.Name))
            |> candidates

        // The one path -> owning package table for every import of this package.
        let owning path =
            match Map.tryFind path visible with
            | Some owners -> owners
            | None -> Map.tryFind path unexported |> Option.defaultValue []

        let owners =
            tree.Imports
            |> List.choose (fun import' ->
                let path = importPathText import'

                match owning path with
                | [ owner ] -> Some(path, owner)
                | _ -> None)
            |> Map.ofList

        let importProblem (import': ImportSyntax) =
            let path = importPathText import'

            let problem id message =
                Some
                    { Id = id
                      Category = Semantic
                      Stage = "import"
                      FileId = Some(Text.fileId (PackageSources.text snapshot.Sources))
                      Range = Some import'.Range
                      Message = message
                      Related = []
                      Notes = [] }

            match owning path with
            | [] -> problem "SEM211" "import path does not name a module of this package or a declared dependency"
            | [ _ ] -> None
            | packages ->
                let names = packages |> List.map (sprintf "'%s'") |> String.concat ", "
                problem "SEM367" $"import path '{path}' is ambiguous: it names a module of packages {names}"

        // Dependency imports share one package namespace: a name imported from two different
        // dependency modules, by one module or by two, is rejected at each later import that
        // names it. Importing the same declaration in several modules stays valid.
        let dependencyNameProblems =
            let memberFile (token: Token) =
                PackageSources.tryMemberAt token.Range.Start snapshot.Sources
                |> Option.map _.RelativePath
                |> Option.defaultValue "buk.toml"

            tree.Modules
            |> List.collect (fun module' ->
                module'.Imports
                |> List.choose (fun import' ->
                    let path = importPathText import'

                    match Map.tryFind path owners with
                    | Some owner when owner <> snapshot.Manifest.Name -> Some(path, import')
                    | _ -> None)
                |> List.collect (fun (path, import') -> import'.Members |> List.map (fun member' -> path, member')))
            |> List.sortBy (fun (_, member') -> member'.Range.Start)
            |> List.groupBy (fun (_, member') -> member'.Text)
            |> List.collect (fun (name, uses) ->
                match uses with
                | (firstPath, firstMember) :: rest ->
                    rest
                    |> List.filter (fun (path, _) -> path <> firstPath)
                    |> List.map (fun (path, member') ->
                        { Id = "SEM371"
                          Category = Semantic
                          Stage = "import"
                          FileId = Some(Text.fileId (PackageSources.text snapshot.Sources))
                          Range = Some member'.Range
                          Message =
                            $"'{name}' is imported from dependency module {firstPath} ({memberFile firstMember}) and from dependency module {path} ({memberFile member'}); a package imports each dependency name from one module"
                          Related = []
                          Notes = [] })
                | [] -> [])

        match (tree.Imports |> List.choose importProblem) @ dependencyNameProblems with
        | _ :: _ as problems -> Error(UserDiagnostics problems)
        | [] ->
            dependencies
            |> List.map (fun (library, dependency) ->
                (if isDirect library then
                     importedDeclarations work root snapshot owners library dependency
                 else
                     Ok [])
                |> Result.map (fun required ->
                    let authenticatedKeys = canonicalTypeKeys library

                    let authenticatedKeys =
                        match SourceFreeCompilationHost.canonicalDisjointFunctionKey with
                        | Some key when
                            Set.contains key authenticatedKeys
                            && SourceFreeCompilationHost.canonicalDisjointFunctionDeclaration dependency
                            ->
                            authenticatedKeys
                        | Some key -> Set.remove key authenticatedKeys
                        | None -> authenticatedKeys

                    required,
                    { dependency with
                        AuthenticatedTypeKeys = authenticatedKeys
                        Direct = isDirect library }))
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun import' -> import' :: accumulated)))
                (Ok [])
            |> Result.map List.rev

    let resolveNativePlan (snapshot: WorkspaceSnapshot) =
        let snapshots =
            let rec flatten (value: WorkspaceSnapshot) =
                value
                :: (value.Dependencies
                    |> List.map snd
                    |> List.sortBy (fun dependency -> ContentHash.value dependency.Identity)
                    |> List.collect flatten)

            flatten snapshot

        let kind =
            function
            | ManifestSystemLibrary -> SystemLibrary
            | ManifestStaticArchive -> StaticArchive
            | ManifestImportLibrary -> ImportLibrary
            | ManifestDynamicLibrary -> DynamicLibrary
            | ManifestObjectFile -> ObjectFile
            | ManifestAppleFramework -> AppleFramework

        Ok(
            snapshots
            |> List.collect (fun package ->
                package.NativeInputs
                |> List.map (fun (input: ResolvedNativeInput) ->
                    ({ Dependency = input.Dependency
                       Id = input.Id
                       Kind = kind input.Kind
                       Path = input.Path
                       SdkName = input.SdkName
                       Identity = input.Identity }
                    : NativeLinkInput))),
            snapshots
            |> List.collect (fun package ->
                package.NativeOrder
                |> List.map (function
                    | ResolvedInput id -> NativeInput id
                    | ResolvedGroup ids -> NativeGroup ids
                    | ResolvedWholeArchive id -> NativeWholeArchive id)),
            { Payloads =
                snapshots
                |> List.collect (fun package ->
                    package.RuntimePayloads
                    |> List.map (fun (payload: ResolvedRuntimePayload) ->
                        ({ Id = payload.Id
                           SourcePath = payload.SourcePath
                           Destination = payload.Destination
                           Loader = payload.Loader
                           Identity = payload.Identity }
                        : RuntimePayload))) }
        )

    let compileDependentLibrary work root signer trust cohort outputRoot (snapshot: WorkspaceSnapshot) dependencies =
        StableKey.create snapshot.Manifest.Name
        |> Result.mapError InfrastructureFailure
        |> Result.bind (fun package ->
            sourceFreeImports work root snapshot dependencies
            |> Result.bind (fun imports ->
                work.Queries.Measure(
                    "source-free-compile",
                    fun () ->
                        compileSourceFreeModules
                            work
                            snapshot.Manifest.Name
                            (FfiBindgen.authenticateIn root snapshot)
                            (FfiBindgen.authenticateTrustedIn root snapshot)
                            (FfiBindgen.authenticateCanonicalStdIn root snapshot)
                            root.Profile
                            (ToolchainObservation.create root.ToolchainIdentity)
                            false
                            (Some package)
                            snapshot.Target
                            snapshot.Sources
                            imports
                )
                |> Result.mapError sourceFreeFailure
                |> Result.bind (fun compilation ->
                    let native =
                        ffiNativeCompanionWithContracts
                            package
                            compilation.ProjectionBound
                            compilation.ProjectionDeclarations

                    work.Queries.Measure(
                        "preliminary-projection",
                        fun () ->
                            Projection.projectModuleWithClosure
                                compilation.ProjectionDeclarations
                                compilation.ProjectionGenerics
                                compilation.ProjectionRelations
                                compilation.ProjectionTypeApplications
                                package
                                cohort
                                (SemanticContext.builtins compilation.Bound.Context)
                                compilation.ProjectionBound
                                compilation.Hir
                                []
                                None
                                native
                            |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                    )
                    |> Result.bind (fun preliminary ->
                        let unit = work.Queries.Measure("dependent-abi-plan", fun () -> compilation.Abi)

                        projectionTarget
                            snapshot
                            (SemanticContext.builtins compilation.Bound.Context)
                            compilation.Bound
                            unit
                            compilation.FunctionSymbols
                            preliminary
                        |> Result.bind (fun target ->
                            let bundlePath, _ = libraryPaths outputRoot snapshot

                            work.Queries.Measure(
                                "final-projection",
                                fun () ->
                                    Projection.projectModuleWithClosure
                                        compilation.ProjectionDeclarations
                                        compilation.ProjectionGenerics
                                        compilation.ProjectionRelations
                                        compilation.ProjectionTypeApplications
                                        package
                                        cohort
                                        (SemanticContext.builtins compilation.Bound.Context)
                                        compilation.ProjectionBound
                                        compilation.Hir
                                        [ target ]
                                        None
                                        native
                                    |> Result.bind (Projection.emit signer bundlePath)
                                    |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                            )
                            |> Result.bind (fun _ ->
                                verifiedBundleBytes work trust package cohort bundlePath
                                |> Result.map (fun bundle ->
                                    { LibraryCompilationMemo.Bundle = bundle
                                      LibraryCompilationMemo.Object = compilation.Artifact.ObjectBytes })))))))

    /// One dependency materialized into a build's staging directory. Key is its memo
    /// content address, which a dependent library's key includes.
    type CompiledLibrary =
        { BundlePath: string
          ObjectPath: string
          Key: LibraryCompilationMemo.LibraryKey }

    let libraryCompiler memo work (root: WorkspaceSnapshot) staging =
        let cohort = projectionCohort

        let signer, trust = localProjectionSigner, localProjectionTrust

        // The package loader has already admitted an acyclic dependency graph.
        // This build-local table publishes only materialized libraries, so recursion
        // shares a dependency once without serving a partially compiled library.
        let compiled =
            Collections.Generic.Dictionary<string, CompiledLibrary>(
                if OperatingSystem.IsWindows() then
                    StringComparer.OrdinalIgnoreCase
                else
                    StringComparer.Ordinal
            )

        // A package loads its direct dependencies and, after them, every transitive one: a
        // capsule is shared by its owner (decision CP2), so a direct dependency's capsule may
        // reference a capsule only its own dependency publishes. Transitive dependencies
        // serve no import path. Allocate each dependency after the preceding one in a single
        // context. Rebase every catalog onto the final allocation frontier so later imports
        // cannot allocate IDs that another dependency already owns.
        let loadDependencyClosure (dependencies: (string * WorkspaceSnapshot) list) =
            let seen =
                HashSet<string>(
                    if OperatingSystem.IsWindows() then
                        StringComparer.OrdinalIgnoreCase
                    else
                        StringComparer.Ordinal
                )

            let closure = ResizeArray<string * WorkspaceSnapshot>()

            for alias, snapshot in dependencies do
                if seen.Add snapshot.ManifestPath then
                    closure.Add((alias, snapshot))

            let pending = Queue<WorkspaceSnapshot>(dependencies |> List.map snd)

            while pending.Count > 0 do
                let current = pending.Dequeue()

                for alias, dependency in current.Dependencies do
                    if seen.Add dependency.ManifestPath then
                        closure.Add((alias, dependency))
                        pending.Enqueue dependency

            let dependencies = closure |> Seq.toList

            let rec load context values remaining =
                match remaining with
                | [] ->
                    Ok(
                        values
                        |> List.rev
                        |> List.map (fun (snapshot, dependency: SourceFreeDependency) ->
                            snapshot,
                            { dependency with
                                Catalog = ImportedTypeCatalog.withContext context dependency.Catalog })
                    )
                | (_, snapshot: WorkspaceSnapshot) :: rest ->
                    let bundlePath = compiled[snapshot.ManifestPath].BundlePath

                    StableKey.create snapshot.Manifest.Name
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun package -> loadLibraryDependency work trust package cohort bundlePath context)
                    |> Result.bind (fun dependency ->
                        load (ImportedTypeCatalog.context dependency.Catalog) ((snapshot, dependency) :: values) rest)

            load (SemanticContext.create ()) [] dependencies

        // The compiler rereads grant and receipt files while binding. Their content identities
        // bracket key derivation and compilation, so a retained library was compiled under the
        // grant scope its key records; a concurrent authority change fails closed instead.
        let authorityInputs () =
            FfiBindgen.authorityInputs work.Cancellation work.Queries.Limits root

        // Dependencies materialize first because a library's memo key contains their keys.
        // The memo either replays a retained compilation or runs the ordinary leaf/dependent
        // compiler once; either way this build writes its own staged copies, and consumers
        // admit them through loadDependencyClosure.
        let rec compileDependency (snapshot: WorkspaceSnapshot) =
            work.Cancellation.ThrowIfCancellationRequested()

            match compiled.TryGetValue snapshot.ManifestPath with
            | true, library -> Ok library
            | false, _ ->
                snapshot.Dependencies
                |> List.fold
                    (fun state (alias, dependency) ->
                        state
                        |> Result.bind (fun keys ->
                            compileDependency dependency
                            |> Result.map (fun library -> (alias, library.Key) :: keys)))
                    (Ok [])
                |> Result.bind (fun keys -> authorityInputs () |> Result.map (fun authority -> keys, authority))
                |> Result.bind (fun (keys, authority) ->
                    let key =
                        work.Queries.Measure(
                            "library-cache-key",
                            fun () -> LibraryCompilationMemo.key root work snapshot (List.rev keys)
                        )

                    // This library's file ids index its own entry source, not the request
                    // root's. Attribute its diagnostics here (or the authority gap that caused
                    // them); failures of its dependencies were already attributed by their
                    // own compileDependency call.
                    let attribute =
                        function
                        | UserDiagnostics diagnostics ->
                            PackageDiagnostics(
                                Diagnostics.packageSources snapshot.Sources,
                                FfiBindgen.explainMissingAuthority root snapshot diagnostics
                            )
                            |> CompilerFailure.localize snapshot.Sources
                        | failure -> failure

                    let compileLibrary () =
                        let product =
                            match snapshot.Dependencies with
                            | [] -> compileLeafLibrary work root signer trust cohort staging snapshot
                            | dependencies ->
                                loadDependencyClosure dependencies
                                |> Result.bind (compileDependentLibrary work root signer trust cohort staging snapshot)

                        product |> Result.mapError attribute

                    // The memo never retains a failure, so every failing request compiles on
                    // the miss path and receives this attribution, including PRJ032. A hit is a
                    // retained success whose key records the authority scope it bound under;
                    // a missing or stale grant changes that scope and therefore misses.
                    LibraryCompilationMemo.obtain memo work key (fun () ->
                        compileLibrary ()
                        |> Result.bind (fun product ->
                            authorityInputs ()
                            |> Result.bind (fun current ->
                                if current = authority then
                                    Ok product
                                else
                                    Error(
                                        InfrastructureFailure "authority inputs changed during library compilation"
                                    ))))
                    |> Result.map (fun artifact ->
                        let bundlePath, objectPath = libraryPaths staging snapshot
                        LibraryCompilationMemo.materialize artifact bundlePath objectPath

                        let library =
                            { BundlePath = bundlePath
                              ObjectPath = objectPath
                              Key = key }

                        compiled.Add(snapshot.ManifestPath, library)
                        library))

        let compile (snapshot: WorkspaceSnapshot) =
            work.Queries.Evaluate(
                QueryKey.create
                    $"LibraryCompilation:{root.ManifestPath}:{ContentHash.value root.Identity}:{snapshot.ManifestPath}",
                work.Cancellation,
                (fun () -> compileDependency snapshot),
                (fun _ -> snapshot.Identity)
            )
            |> CompilerFailure.ofQueryResult

        let load dependencies =
            work.Queries.Evaluate(
                QueryKey.create $"LibraryImports:{root.ManifestPath}:{ContentHash.value root.Identity}",
                work.Cancellation,
                (fun () -> loadDependencyClosure dependencies),
                (fun _ -> root.Identity)
            )
            |> CompilerFailure.ofQueryResult

        compiled, load, compile

    /// Prepares a package's dependency imports through the build's own route: its dependency
    /// libraries compile (or replay from `libraries`), load with their closure, the package's
    /// imports select their declarations, and the result is prepared for binding. A session given
    /// this provider (the semantic services) binds exactly as a build does.
    let consumerImports libraries (session: CompilerSession) () =
        let snapshot = session.Snapshot
        let work = compilationWork session.Cancellation session.Queries.Limits

        let staging =
            Path.Combine(Path.GetTempPath(), "buk-imports-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory staging |> ignore

        try
            let _, loadDependencyClosure, compileDependency =
                libraryCompiler libraries work snapshot staging

            snapshot.Dependencies
            |> List.fold
                (fun state (_, dependency) ->
                    state
                    |> Result.bind (fun () -> compileDependency dependency |> Result.map ignore))
                (Ok())
            |> Result.bind (fun () -> loadDependencyClosure snapshot.Dependencies)
            |> Result.bind (sourceFreeImports work snapshot snapshot)
            |> Result.bind (fun imports ->
                prepareConsumerImports snapshot.Target imports
                |> Result.map _.Prepared
                |> Result.mapError sourceFreeFailure)
            |> Result.mapError (function
                | UserDiagnostics diagnostics ->
                    UserDiagnostics(FfiBindgen.explainMissingAuthority snapshot snapshot diagnostics)
                | failure -> failure)
        finally
            try
                Directory.Delete(staging, true)
            with _ ->
                ()

    /// The session of `resolved` binding its dependencies through consumerImports; a package
    /// without dependencies keeps its session.
    let withDependencyImports libraries ((session: CompilerSession), linker) =
        if session.Snapshot.Dependencies.IsEmpty then
            session, linker
        else
            CompilerSession(session.Snapshot, session.Queries, session.Cancellation, consumerImports libraries session),
            linker
