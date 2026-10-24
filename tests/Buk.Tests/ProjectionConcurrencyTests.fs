// What this file is:
// Concurrency and lock-order executable tests. `ProjectionConcurrencyTests` is one xUnit collection in that domain.
// What it does:
// Exercises mutex/rwlock/once/atomic and projected lock-order capsules.
// Why and how:
// These tests spawn real threads or inspect lock graphs; unique artifact roots keep parallel runs isolated. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Buffers.Binary
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open Buk.Base
open Buk.Backend.Llvm
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "concurrency")>]
type ProjectionConcurrencyTests() =

    [<Fact;
      Trait("Category", "Projection");
      Trait("Category", "AdvancedConcurrency");
      HostileTestId("PROJ-SUSPEND-FORGERY");
      HostileTestId("PROJ-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("suspend-execution", "projection-forgery-denial", "PROJ-SUSPEND-FORGERY");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "projection-forgery-denial", "PROJ-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("retained-foreign-callbacks", "projection-forgery-denial", "PROJ-TRUSTED-FORGERY")>]
    member _.``authenticated primitive contracts round-trip and generic mismatches fail closed``() =
        let input = ProjectionFixture.input ()

        let nextContract =
            input.Declarations
            |> List.find (_.DeclarationKey >> (=) ProjectionFixture.next)
            |> _.Shape
            |> function
                | FunctionDeclaration contract -> contract
                | _ -> failwith "expected callable contract"

        let parkKey = ProjectionFixture.key "model/core/function/park"
        let acquireKey = ProjectionFixture.key "model/core/type/cell/member/Acquire"

        let input =
            { input with
                Targets =
                    [ Projection.targetOverlayWithAsyncAbis
                          "x86_64-pc-windows-msvc"
                          64
                          [ ProjectionFixture.cell, { Size = 4; Alignment = 4 } ]
                          [ Projection.codeSymbol parkKey, String.replicate 64 "a" ] ] }

        let park =
            { DeclarationKey = parkKey
              ConstantParameters = []
              ConstructorParameters = []
              ModuleKey = ProjectionFixture.moduleKey
              Name = "Park"
              Shape =
                FunctionDeclaration
                    { nextContract with
                        HasReceiver = false
                        Parameters =
                            [ { Name = "value"
                                Role = Ordinary
                                Mode = Look
                                TypeKey = ProjectionFixture.key "buk.builtin/i32" } ]
                        ResultType = ProjectionFixture.key "buk.builtin/i32"
                        FailureType = None
                        Pure = true
                        NoAlloc = true
                        NonBlocking = true
                        Effects = { Domains = []; Blocking = NonBlocking }
                        MayPanic = false
                        MayTrap = false
                        ActualExecution = SuspendingContract
                        Execution = SuspendingContract
                        CompilerPrimitive = Some SuspendExecution
                        ConcurrencyPrimitive = None }
              Relations = []
              GenericCapsule = None
              CodeSymbol = Some(Projection.codeSymbol parkKey) }

        let lockKey = ProjectionFixture.key "model/core/type/cell/member/GenericLock"

        let acquire =
            { DeclarationKey = acquireKey
              ConstantParameters = []
              ConstructorParameters = []
              ModuleKey = ProjectionFixture.moduleKey
              Name = "Acquire"
              Shape =
                FunctionDeclaration
                    { nextContract with
                        CompilerPrimitive = None
                        ConcurrencyPrimitive = Some MutexAcquire }
              Relations = []
              GenericCapsule = None
              CodeSymbol = Some(Projection.codeSymbol acquireKey) }

        let lockDefinition primitive =
            { DefinitionKey = lockKey
              GenericParameters = []
              GenerativeParameter = None
              Constraints = []
              Parameters = nextContract.Parameters
              ResultType = nextContract.ResultType
              FailureType = None
              IsCleanup = false
              UnsafeCallerObligation = false
              CompilerPrimitive = None
              ConcurrencyPrimitive = Some primitive
              RuntimeLinkRole = None
              Pure = false
              NoAlloc = false
              NonBlocking = false
              Effects =
                { Domains = []
                  Blocking = BlockingUnknown }
              MayPanic = false
              MayTrap = false
              ActualExecution = DirectContract
              Execution = DirectContract
              EntersRuntimeHost = false
              Relations = []
              Accesses = []
              OpaqueAccess = None
              LockOrder = LockOrderSummary.empty
              TakeFailureDispositions = []
              TakeRetentions = []
              Body = ProjectionFixture.genericReturn 0 }

        let lockCapsule primitive =
            Projection.executableGenericCapsule
                lockKey
                (ProjectionFixture.key "model/core/type/cell/member/GenericLock.body")
                []
                []
                ProjectionFixture.cohort
                [ lockDefinition primitive ]
                []

        let capsule = lockCapsule MutexAcquire

        let lock =
            { DeclarationKey = lockKey
              ConstantParameters = []
              ConstructorParameters = []
              ModuleKey = ProjectionFixture.moduleKey
              Name = "GenericLock"
              Shape =
                FunctionDeclaration
                    { nextContract with
                        CompilerPrimitive = None
                        ConcurrencyPrimitive = Some MutexAcquire }
              Relations = []
              GenericCapsule = Some capsule.Hash
              CodeSymbol = None }

        let declarations = input.Declarations @ [ park; acquire; lock ]

        let root =
            Path.Combine(Path.GetTempPath(), "buk-primitive-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let path = Path.Combine(root, "primitive.bki")

            Projection.emit
                ProjectionFixture.trust
                path
                { input with
                    Declarations = declarations
                    Generics = input.Generics @ [ capsule ] }
            |> ProjectionFixture.get
            |> ignore

            let compilation =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> ProjectionFixture.get
                |> Service.compileSourceFree [ parkKey; acquireKey; lockKey ]
                |> ProjectionFixture.get

            let functionContract key =
                compilation.Contracts
                |> List.find (_.DeclarationKey >> (=) key)
                |> _.Shape
                |> function
                    | FunctionDeclaration contract -> contract
                    | _ -> failwith "expected callable contract"

            Assert.Equal(Some SuspendExecution, (functionContract parkKey).CompilerPrimitive)
            Assert.Equal(Some MutexAcquire, (functionContract acquireKey).ConcurrencyPrimitive)

            let rejectMalformedPark name mutate =
                let forgedDeclarations =
                    declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = parkKey then
                            match declaration.Shape with
                            | FunctionDeclaration contract ->
                                { declaration with
                                    Shape = FunctionDeclaration(mutate contract) }
                            | _ -> failwith "expected suspension primitive contract"
                        else
                            declaration)

                let forgedPath = Path.Combine(root, name + ".bki")

                match
                    Projection.emit
                        ProjectionFixture.trust
                        forgedPath
                        { input with
                            Declarations = forgedDeclarations
                            Generics = input.Generics @ [ capsule ] }
                with
                | Error message -> Assert.Contains("BKI", string message)
                | Ok _ ->
                    match
                        Service.loadSourceFreeDependency
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                            forgedPath
                    with
                    | Error(VerificationFailed message) -> Assert.Contains("BKI", message)
                    | other -> failwithf "expected malformed suspension contract rejection, got %A" other

            rejectMalformedPark "suspend-arity" (fun contract -> { contract with Parameters = [] })

            rejectMalformedPark "suspend-mode" (fun contract ->
                { contract with
                    Parameters =
                        contract.Parameters
                        |> List.map (fun parameter -> { parameter with Mode = Take }) })

            rejectMalformedPark "suspend-result" (fun contract ->
                { contract with
                    ResultType = ProjectionFixture.key "buk.builtin/u32" })

            rejectMalformedPark "suspend-failure" (fun contract ->
                { contract with
                    FailureType = Some(ProjectionFixture.key "buk.builtin/i32") })

            rejectMalformedPark "suspend-effects" (fun contract ->
                { contract with
                    Effects =
                        { Domains = [ EffectDomain.Io ]
                          Blocking = NonBlocking } })

            rejectMalformedPark "suspend-execution" (fun contract ->
                { contract with
                    ActualExecution = DirectContract })

            Assert.Equal(
                Some MutexAcquire,
                compilation.Generics
                |> List.find (_.DefinitionKey >> (=) lockKey)
                |> _.Definitions
                |> List.exactlyOne
                |> _.ConcurrencyPrimitive
            )

            let bridgePrimitives =
                [ RuntimeScopeSpawn
                  MutexAcquire
                  MutexScopedAcquire
                  RwLockReadAcquire
                  RwLockWriteAcquire
                  RwLockScopedReadAcquire
                  RwLockScopedWriteAcquire
                  LockGuardRelease
                  RetainedCallbackStart
                  RetainedCallbackFinish
                  StructuredChildStart ]

            for index, primitive in bridgePrimitives |> List.indexed do
                let mismatched = lockCapsule primitive

                let mismatchedDeclarations =
                    declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = lockKey then
                            { declaration with
                                GenericCapsule = Some mismatched.Hash }
                        else
                            declaration)

                let mismatchedPath = Path.Combine(root, $"mismatched-{index}.bki")

                Projection.emit
                    ProjectionFixture.trust
                    mismatchedPath
                    { input with
                        Declarations = mismatchedDeclarations
                        Generics = input.Generics @ [ mismatched ] }
                |> ProjectionFixture.get
                |> ignore

                let loaded =
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        mismatchedPath
                    |> Result.bind (Service.compileSourceFree [ lockKey ])

                if primitive = MutexAcquire then
                    loaded |> ProjectionFixture.get |> ignore
                else
                    match loaded with
                    | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
                    | other -> failwithf "expected %A primitive mismatch rejection, got %A" primitive other

            let rejectAuthorityMismatch name update =
                let forged =
                    { capsule with
                        Definitions = capsule.Definitions |> List.map update }
                    |> Projection.rehashGenericCapsule

                let forgedDeclarations =
                    declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = lockKey then
                            { declaration with
                                GenericCapsule = Some forged.Hash }
                        else
                            declaration)

                let forgedPath = Path.Combine(root, name + ".bki")

                Projection.emit
                    ProjectionFixture.trust
                    forgedPath
                    { input with
                        Declarations = forgedDeclarations
                        Generics = input.Generics @ [ forged ] }
                |> ProjectionFixture.get
                |> ignore

                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        forgedPath
                    |> Result.bind (Service.compileSourceFree [ lockKey ])
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
                | other -> failwithf "expected %s authority mismatch rejection, got %A" name other

            rejectAuthorityMismatch "compiler-primitive-mismatch" (fun definition ->
                { definition with
                    CompilerPrimitive = Some SuspendExecution })

            for index, role in [ ForeignThreadStartSupport; ForeignThreadJoinSupport ] |> List.indexed do
                rejectAuthorityMismatch $"runtime-link-mismatch-{index}" (fun definition ->
                    { definition with
                        RuntimeLinkRole = Some role })

            let rejectUndeclaredNestedAuthority name update =
                let source = ProjectionFixture.input ()

                let forgedCapsule =
                    { ProjectionFixture.generic with
                        Definitions =
                            ProjectionFixture.generic.Definitions
                            |> List.map (fun definition ->
                                if definition.DefinitionKey = ProjectionFixture.privateMap then
                                    update definition
                                else
                                    definition) }
                    |> Projection.rehashGenericCapsule

                let forgedInput =
                    { source with
                        Declarations =
                            source.Declarations
                            |> List.map (fun declaration ->
                                if declaration.DeclarationKey = ProjectionFixture.map then
                                    { declaration with
                                        GenericCapsule = Some forgedCapsule.Hash }
                                else
                                    declaration)
                        Generics = [ forgedCapsule ] }

                let forgedPath = Path.Combine(root, name + ".bki")

                match Projection.emit ProjectionFixture.trust forgedPath forgedInput with
                | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
                | Error other -> failwithf "expected BKI229 for %s, got %A" name other
                | Ok _ ->
                    match
                        Service.loadSourceFreeDependency
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                            forgedPath
                        |> Result.bind (Service.compileSourceFree [ ProjectionFixture.map ])
                    with
                    | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
                    | other -> failwithf "expected BKI229 for %s, got %A" name other

            rejectUndeclaredNestedAuthority "nested-concurrency-role" (fun definition ->
                { definition with
                    ConcurrencyPrimitive = Some MutexAcquire })

            rejectUndeclaredNestedAuthority "nested-runtime-link-role" (fun definition ->
                { definition with
                    RuntimeLinkRole = Some ForeignThreadStartSupport })

            rejectUndeclaredNestedAuthority "nested-runtime-host-entry" (fun definition ->
                { definition with
                    EntersRuntimeHost = true })

            let source = ProjectionFixture.input ()

            let mismatchedRuntimeHost =
                { ProjectionFixture.generic with
                    Definitions =
                        ProjectionFixture.generic.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = ProjectionFixture.map then
                                { definition with
                                    EntersRuntimeHost = not definition.EntersRuntimeHost }
                            else
                                definition) }
                |> Projection.rehashGenericCapsule

            let mismatchedRuntimeHostInput =
                { source with
                    Declarations =
                        source.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = ProjectionFixture.map then
                                { declaration with
                                    GenericCapsule = Some mismatchedRuntimeHost.Hash }
                            else
                                declaration)
                    Generics = [ mismatchedRuntimeHost ] }

            let mismatchedRuntimeHostPath =
                Path.Combine(root, "declared-runtime-host-mismatch.bki")

            match Projection.emit ProjectionFixture.trust mismatchedRuntimeHostPath mismatchedRuntimeHostInput with
            | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
            | Error other -> failwithf "expected BKI229 for declared runtime-host mismatch, got %A" other
            | Ok _ ->
                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        mismatchedRuntimeHostPath
                    |> Result.bind (Service.compileSourceFree [ ProjectionFixture.map ])
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
                | other -> failwithf "expected declared runtime-host mismatch rejection, got %A" other

            let unsafeTargetKey = ProjectionFixture.key "model/core/function/unsafe-target"

            let unsafeTarget =
                { park with
                    DeclarationKey = unsafeTargetKey
                    Name = "UnsafeTarget"
                    Shape =
                        FunctionDeclaration
                            { nextContract with
                                HasReceiver = false
                                Parameters = []
                                ResultType = ProjectionFixture.key "buk.builtin/i32"
                                UnsafeCallerObligation = true
                                CompilerPrimitive = None
                                ConcurrencyPrimitive = None }
                    CodeSymbol = Some(Projection.codeSymbol unsafeTargetKey) }

            let forgedUnsafeCall =
                { ProjectionFixture.generic with
                    Definitions =
                        ProjectionFixture.generic.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = ProjectionFixture.privateMap then
                                { definition with
                                    Body = ProjectionFixture.genericCallReturn unsafeTargetKey }
                            else
                                definition) }
                |> Projection.rehashGenericCapsule

            let unsafeCallInput =
                let source = ProjectionFixture.input ()

                { source with
                    Declarations =
                        unsafeTarget
                        :: (source.Declarations
                            |> List.map (fun declaration ->
                                if declaration.DeclarationKey = ProjectionFixture.map then
                                    { declaration with
                                        GenericCapsule = Some forgedUnsafeCall.Hash }
                                else
                                    declaration))
                    Generics = [ forgedUnsafeCall ] }

            let unsafeCallPath = Path.Combine(root, "generic-unsafe-call-without-evidence.bki")

            Projection.emit ProjectionFixture.trust unsafeCallPath unsafeCallInput
            |> ProjectionFixture.get
            |> ignore

            match
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    unsafeCallPath
                |> Result.bind (Service.compileSourceFree [ ProjectionFixture.map ])
            with
            | Error(VerificationFailed message) -> Assert.StartsWith("BKI229", message)
            | other -> failwithf "expected generic unsafe-call evidence rejection, got %A" other
        finally
            Directory.Delete(root, true)

    [<Fact;
      Trait("Category", "Projection");
      Trait("Category", "AdvancedConcurrency");
      HostileTestId("PROJ-RUNTIME-HOST-FORGERY");
      PrimitiveFamilyEvidence("runtime-host-entry", "projection-forgery-denial", "PROJ-RUNTIME-HOST-FORGERY")>]
    member _.``generative contracts reject forged public scope metadata``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let package = "Buk.Std.Kernel"
        let projectionPackage = ProjectionFixture.key package
        let invokeAuthority = Ffi.trustedMemberKey package "Std.Kernel" "RuntimeHost" "Run"

        let authority =
            Ffi.grantTrusted
                true
                package
                (Map.ofList [ invokeAuthority, TrustedRuntimeHostEntry ])
                "projection generativity receipt"
            |> ProjectionFixture.get

        let source =
            "module Std.Kernel; @default_noop export interface Discharge[T] { func Discharge(take value: T) [noalloc, no_panic, no_trap]; } struct RuntimeConfigStorage { Workers: usize; QueueCapacity: usize; FrameCapacity: usize; FrameBytes: usize; } export opaque RuntimeConfig: RuntimeConfigStorage { } export opaque Runtime[C]: RuntimeConfig { } export enum RuntimeCapacityError { FrameSlotsExhausted, FrameTooLarge } export union RuntimeRunError[E] { Start(AllocError), Body(E), Capacity(RuntimeCapacityError), Panicked(i32) } export type RuntimeHostBody[C,R,E] = scoped must_drop func take(Runtime[C]): R fails E suspends; export struct RuntimeHost { @trusted(runtime-host-entry) @generative(C) export func Run[C,R,E](config: RuntimeConfig, must_drop func take body(Runtime[C]): R fails E suspends, using bodyDischarge: Discharge[RuntimeHostBody[C,R,E]], in storage: Allocator): R fails RuntimeRunError[E] { let runtime = Runtime[C] { Value: config }; return (await body(runtime)) catch { error => fail RuntimeRunError[E].Body(error), }; } } export func Exercise[R](in storage: Allocator): i32 { let config = RuntimeConfig { Value: RuntimeConfigStorage { Workers: 1, QueueCapacity: 1, FrameCapacity: 1, FrameBytes: 64 } }; return RuntimeHost.Run[_,i32,i32](config, |runtime| 42, in: storage) catch { _ => 0, }; } export func Exercise2[R](in storage: Allocator): bool { let config = RuntimeConfig { Value: RuntimeConfigStorage { Workers: 1, QueueCapacity: 1, FrameCapacity: 1, FrameBytes: 64 } }; return RuntimeHost.Run[_,bool,i32](config, |runtime| true, in: storage) catch { _ => false, }; }"

        let bound =
            Text.admit (SourceFileId.create 702) (Encoding.UTF8.GetBytes source)
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindPackageModule package None (Some authority) (Helpers.canonicalStdAuthority package) context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface projectionPackage ProjectionFixture.cohort builtins bound [] None None
            |> ProjectionFixture.get

        let invoke = projected.Declarations |> List.find (_.Name >> (=) "Run")
        let exercise = projected.Declarations |> List.find (_.Name >> (=) "Exercise")
        let exercise2 = projected.Declarations |> List.find (_.Name >> (=) "Exercise2")

        let invokeContract =
            match invoke.Shape with
            | FunctionDeclaration contract -> contract
            | _ -> failwith "expected Invoke function contract"

        let marker = invokeContract.GenerativeParameter |> Option.get

        let carrier =
            invokeContract.Parameters
            |> List.filter (fun parameter -> parameter.Role = Ordinary && parameter.Mode = Take)
            |> List.exactlyOne

        let root =
            Path.Combine(Path.GetTempPath(), "buk-generative-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let validPath = Path.Combine(root, "valid.bki")

            Projection.emit ProjectionFixture.trust validPath projected
            |> ProjectionFixture.get
            |> ignore

            Service.loadSourceFreeDependency
                ProjectionFixture.verifier
                projectionPackage
                ProjectionFixture.cohort
                validPath
            |> ProjectionFixture.get
            |> Service.compileSourceFree [ invoke.DeclarationKey; exercise.DeclarationKey; exercise2.DeclarationKey ]
            |> ProjectionFixture.get
            |> ignore

            let builtinKey identity =
                BuiltinTypeIdentity.stableKey identity |> ProjectionFixture.key

            let exerciseCapsule =
                projected.Generics
                |> List.find (_.Hash >> (=) (exercise.GenericCapsule |> Option.get))

            let generativeApplication =
                Assert.Single(exerciseCapsule.Applications |> List.filter _.GenerativeDomain.IsSome)

            let exercise2Capsule =
                projected.Generics
                |> List.find (_.Hash >> (=) (exercise2.GenericCapsule |> Option.get))

            let exercise2Application =
                Assert.Single(exercise2Capsule.Applications |> List.filter _.GenerativeDomain.IsSome)

            let domain = generativeApplication.GenerativeDomain |> Option.get

            let runtime = projected.Declarations |> List.find (_.Name >> (=) "Runtime")

            let assertIsolatedBodyClosure
                (capsule: GenericCapsule)
                (ownApplication: GenericFunctionApplication)
                (siblingApplication: GenericFunctionApplication)
                expectedResult
                =
                let ownDomain = ownApplication.GenerativeDomain |> Option.get
                let siblingDomain = siblingApplication.GenerativeDomain |> Option.get

                Assert.DoesNotContain(
                    capsule.Applications,
                    fun application ->
                        application.ApplicationKey = siblingApplication.ApplicationKey
                        || application.GenerativeDomain = Some siblingDomain
                )

                Assert.DoesNotContain(
                    capsule.PrivateTypeApplications,
                    fun application -> application.ArgumentKeys |> List.contains siblingDomain
                )

                Assert.DoesNotContain(siblingApplication.ApplicationKey, capsule.PrivateClosure)
                Assert.DoesNotContain(siblingDomain, capsule.PrivateClosure)

                let i32Key = builtinKey BuiltinTypeIdentity.I32

                let runtimeApplication =
                    Assert.Single(
                        capsule.PrivateTypeApplications
                        |> List.filter (fun application ->
                            application.TemplateKey = runtime.DeclarationKey
                            && application.ArgumentKeys = [ ownDomain ])
                    )

                Assert.Equal(
                    Projection.typeApplicationKey runtimeApplication.TemplateKey runtimeApplication.ArgumentKeys,
                    runtimeApplication.TypeKey
                )

                Assert.Empty runtimeApplication.HoleIndexes

                let bodyCallable =
                    Assert.Single(
                        capsule.PrivateDeclarations
                        |> List.filter (fun declaration ->
                            match declaration.Shape with
                            | TypeDeclaration { Kind = CallableTypeContract callable } when
                                not callable.UnsafeCallerObligation
                                && callable.Scoped
                                && not callable.Escaping
                                && callable.MustDrop
                                && not callable.NoAlloc
                                && not callable.NonBlocking
                                && not callable.NoPanic
                                && not callable.NoTrap
                                && callable.Invocation = Take
                                && callable.ParameterModes = [ Look ]
                                && callable.Execution = SelectableContract
                                ->
                                match callable.ParameterKeys, callable.FailureKey with
                                | [ parameter ], Some failure ->
                                    let result = callable.ResultKey
                                    let effects = callable.Effects

                                    StableKey.value declaration.ModuleKey = "buk.structural"
                                    && parameter = runtimeApplication.TypeKey
                                    && result = expectedResult
                                    && failure = i32Key
                                    && effects.Domains = (EffectDomain.all |> List.map fst)
                                    && effects.Blocking = BlockingUnknown
                                | _ -> false
                            | _ -> false)
                    )

                Assert.StartsWith("buk.structural/type/callable/", StableKey.value bodyCallable.DeclarationKey)
                Assert.Contains(bodyCallable.DeclarationKey, capsule.PrivateClosure)
                Assert.Contains(runtimeApplication.TypeKey, capsule.PrivateClosure)

            assertIsolatedBodyClosure
                exerciseCapsule
                generativeApplication
                exercise2Application
                (builtinKey BuiltinTypeIdentity.I32)

            assertIsolatedBodyClosure
                exercise2Capsule
                exercise2Application
                generativeApplication
                (builtinKey BuiltinTypeIdentity.Bool)

            Assert.Empty exerciseCapsule.PrivateFixedArrays
            Assert.Empty exerciseCapsule.PrivateConformances

            for sharedApplication, expected in
                [ generativeApplication, "BKI217"
                  { generativeApplication with
                      GenerativeDomain =
                          Some(ProjectionFixture.key (StableKey.value exercise2.DeclarationKey + "/generative/1")) },
                  "BKI229" ] do
                let sharedApplicationCapsule =
                    { exercise2Capsule with
                        Applications = sharedApplication :: exercise2Capsule.Applications }
                    |> Projection.rehashGenericCapsule

                let sharedApplicationInput =
                    { projected with
                        Declarations =
                            projected.Declarations
                            |> List.map (fun declaration ->
                                if declaration.DeclarationKey = exercise2.DeclarationKey then
                                    { declaration with
                                        GenericCapsule = Some sharedApplicationCapsule.Hash }
                                else
                                    declaration)
                        Generics =
                            projected.Generics
                            |> List.map (fun capsule ->
                                if capsule.Hash = exercise2Capsule.Hash then
                                    sharedApplicationCapsule
                                else
                                    capsule) }

                let sharedApplicationPath =
                    Path.Combine(root, $"shared-generative-application-{expected}.bki")

                Projection.emit ProjectionFixture.trust sharedApplicationPath sharedApplicationInput
                |> ProjectionFixture.get
                |> ignore

                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        projectionPackage
                        ProjectionFixture.cohort
                        sharedApplicationPath
                    |> Result.bind (Service.compileSourceFree [ exercise2.DeclarationKey ])
                with
                // A domain keyed below Exercise is not a definition of this capsule (decision ID1): the
                // identity check refuses it (BKI217); keyed in this capsule, the unrelated application is BKI229.
                | Error(VerificationFailed message) -> Assert.Contains(expected, message)
                | other -> failwithf "expected unrelated generative application rejection, got %A" other

            let markerIndex =
                invokeContract.GenericParameters |> List.map snd |> List.findIndex ((=) marker)

            let withDomain replacement application =
                let arguments =
                    application.ArgumentKeys
                    |> List.mapi (fun index argument -> if index = markerIndex then replacement else argument)

                { application with
                    ApplicationKey = FunctionKeys.applicationKey application.TemplateKey arguments
                    ArgumentKeys = arguments
                    GenerativeDomain = Some replacement }

            let withExerciseCapsule capsule =
                let forged = Projection.rehashGenericCapsule capsule

                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = exercise.DeclarationKey then
                                { declaration with
                                    GenericCapsule = Some forged.Hash }
                            else
                                declaration)
                    Generics =
                        projected.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = exerciseCapsule.Hash then
                                forged
                            else
                                capsule) }

            let rejectCapsule (name: string) (expected: string) rewrite =
                let path = Path.Combine(root, name + ".bki")

                rewrite exerciseCapsule
                |> withExerciseCapsule
                |> Projection.emit ProjectionFixture.trust path
                |> ProjectionFixture.get
                |> ignore

                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        projectionPackage
                        ProjectionFixture.cohort
                        path
                    |> Result.bind (Service.compileSourceFree [ exercise.DeclarationKey ])
                with
                | Error(VerificationFailed message) when message.Contains(expected, StringComparison.Ordinal) -> ()
                | Error(VerificationFailed message) ->
                    failwithf "expected %s rejection for %s, got %s" expected name message
                | other -> failwithf "expected forged generative capsule rejection, got %A" other

            let nestedDefinition =
                exerciseCapsule.Definitions
                |> List.find (fun definition -> definition.DefinitionKey <> exerciseCapsule.DefinitionKey)

            rejectCapsule "forged-nested-disposition" "BKI229" (fun capsule ->
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = nestedDefinition.DefinitionKey then
                                { definition with
                                    FailureType = Some(builtinKey BuiltinTypeIdentity.I32)
                                    TakeFailureDispositions =
                                        [ 999, [ InvokedContract(builtinKey BuiltinTypeIdentity.I32) ] ] }
                            else
                                definition) })

            let replaceNestedDispositions name disposition =
                rejectCapsule name "BKI229" (fun capsule ->
                    { capsule with
                        Definitions =
                            capsule.Definitions
                            |> List.map (fun definition ->
                                if definition.DefinitionKey = nestedDefinition.DefinitionKey then
                                    { definition with
                                        TakeFailureDispositions =
                                            definition.TakeFailureDispositions
                                            |> List.map (fun (index, _) -> index, [ disposition ]) }
                                else
                                    definition) })

            replaceNestedDispositions "forged-nested-transferred-category" (TransferredContract invoke.DeclarationKey)

            replaceNestedDispositions "forged-nested-discharged-category" (DischargedContract runtime.DeclarationKey)

            let mapGenerativeApplication rewrite capsule =
                let application = rewrite generativeApplication

                let replace key =
                    if key = generativeApplication.ApplicationKey then
                        application.ApplicationKey
                    else
                        key

                let rec rewriteNode node =
                    { node with
                        Keys = node.Keys |> List.map replace
                        Children = node.Children |> List.map rewriteNode }

                { capsule with
                    PrivateClosure = capsule.PrivateClosure |> List.map replace
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map rewriteNode })
                    Applications =
                        capsule.Applications
                        |> List.map (fun application ->
                            if application.ApplicationKey = generativeApplication.ApplicationKey then
                                rewrite application
                            else
                                application) }

            rejectCapsule "forged-application-key" "BKI229" (fun capsule ->
                let forged = ProjectionFixture.key "model/Main/forged/application/identity"

                let replace key =
                    if key = generativeApplication.ApplicationKey then
                        forged
                    else
                        key

                let rec rewriteNode node =
                    { node with
                        Keys = node.Keys |> List.map replace
                        Children = node.Children |> List.map rewriteNode }

                { capsule with
                    PrivateClosure = capsule.PrivateClosure |> List.map replace
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map rewriteNode })
                    Applications =
                        capsule.Applications
                        |> List.map (fun application ->
                            if application.ApplicationKey = generativeApplication.ApplicationKey then
                                { application with
                                    ApplicationKey = forged }
                            else
                                application) })

            rejectCapsule
                "missing-application-domain"
                "BKI229"
                (mapGenerativeApplication (fun application ->
                    { application with
                        GenerativeDomain = None }))

            rejectCapsule
                "mismatched-application-domain"
                "BKI229"
                (mapGenerativeApplication (fun application ->
                    { application with
                        GenerativeDomain = Some(ProjectionFixture.key "model/Main/generative/99") }))

            for name, replacement, expected in
                [ "external-application-domain", ProjectionFixture.key "other/Type", "BKI217"
                  "builtin-application-domain", ProjectionFixture.key "buk.builtin/Unit", "BKI229"
                  "colliding-application-domain", generativeApplication.ApplicationKey, "BKI217" ] do
                rejectCapsule name expected (mapGenerativeApplication (withDomain replacement))

            rejectCapsule "reused-application-domain" "BKI229" (fun capsule ->
                { capsule with
                    Applications =
                        capsule.Applications
                        @ [ { generativeApplication with
                                ApplicationKey =
                                    ProjectionFixture.key "model/Main/function/Exercise/application/reused" } ] })

            rejectCapsule "captured-application-domain" "BKI229" (fun capsule ->
                let capture =
                    { Kind = "closed-thunk.capture"
                      NodeTypeKey = ProjectionFixture.key "buk.builtin/Unit"
                      Keys = []
                      Numbers = []
                      Flags = []
                      Texts = []
                      Children =
                        [ { Kind = "i32"
                            NodeTypeKey = domain
                            Keys = []
                            Numbers = [ 0L ]
                            Flags = []
                            Texts = []
                            Children = [] } ] }

                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = exercise.DeclarationKey then
                                { definition with
                                    Body = capture :: definition.Body }
                            else
                                definition) })

            rejectCapsule "substituted-captured-application-domain" "BKI229" (fun capsule ->
                let definition =
                    capsule.Definitions
                    |> List.find (_.DefinitionKey >> (=) exercise.DeclarationKey)

                let parameter = Assert.Single definition.GenericParameters

                let capture =
                    { Kind = "closed-thunk.capture"
                      NodeTypeKey = ProjectionFixture.key "buk.builtin/Unit"
                      Keys = []
                      Numbers = []
                      Flags = []
                      Texts = []
                      Children =
                        [ { Kind = "i32"
                            NodeTypeKey = parameter
                            Keys = []
                            Numbers = [ 0L ]
                            Flags = []
                            Texts = []
                            Children = [] } ] }

                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun candidate ->
                            if candidate.DefinitionKey = definition.DefinitionKey then
                                { candidate with
                                    Body = capture :: candidate.Body }
                            else
                                candidate)
                    Applications =
                        capsule.Applications
                        @ [ { ApplicationKey =
                                ProjectionFixture.key "model/Main/function/Exercise/application/substituted-capture"
                              TemplateKey = definition.DefinitionKey
                              ArgumentKeys = [ domain ]
                              GenerativeDomain = None
                              Concrete = true } ] })

            rejectCapsule "foreign-pointer-application-domain" "BKI229" (fun capsule ->
                let pointer =
                    { DeclarationKey = ProjectionFixture.key "model/Main/type/forged-generative-foreign-pointer"
                      ConstantParameters = []
                      ConstructorParameters = []
                      ModuleKey = invoke.ModuleKey
                      Name = "<forged-generative-foreign-pointer>"
                      Shape =
                        TypeDeclaration
                            { Kind = CFunctionPointerContract(C, [ domain ], ProjectionFixture.key "buk.builtin/i32")
                              GenericParameters = []
                              Constraints = []
                              Representation = None
                              Sealed = false
                              InlineOpaque = false
                              MoveOnlyRoot = false
                              MustDropRoot = false
                              NoSendRoot = false
                              NoSuspendRoot = false
                              Fields = []
                              Cases = []
                              IntegerRepresentation = None }
                      Relations = []
                      GenericCapsule = None
                      CodeSymbol = None }

                { capsule with
                    PrivateDeclarations = pointer :: capsule.PrivateDeclarations })

            let reject name input =
                match Projection.emit ProjectionFixture.trust (Path.Combine(root, name + ".bki")) input with
                | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
                | other -> failwithf "expected forged generative contract rejection, got %A" other

            let withInvoke rewrite =
                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = invoke.DeclarationKey then
                                { declaration with
                                    Shape = FunctionDeclaration(rewrite invokeContract) }
                            else
                                declaration) }

            reject
                "missing-marker"
                (withInvoke (fun contract ->
                    { contract with
                        GenerativeParameter = None }))

            reject
                "missing-role"
                (withInvoke (fun contract ->
                    { contract with
                        ConcurrencyPrimitive = None }))

            reject
                "look-carrier"
                (withInvoke (fun contract ->
                    { contract with
                        Parameters = [ { carrier with Mode = Look } ] }))

            reject
                "capability-carrier"
                (withInvoke (fun contract ->
                    { contract with
                        Parameters = [ { carrier with Role = UsingCapability } ] }))

            reject
                "second-carrier"
                (withInvoke (fun contract ->
                    { contract with
                        Parameters = carrier :: [ { carrier with Name = "other" } ] }))

            reject "result-escape" (withInvoke (fun contract -> { contract with ResultType = marker }))

            reject
                "returned-carrier-on-failure"
                (withInvoke (fun contract ->
                    { contract with
                        FailureType = Some(ProjectionFixture.key "buk.builtin/i32")
                        TakeFailureDispositions = [ 0, [ ReturnedContract ] ] }))

            reject
                "orphan-owner"
                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = invoke.DeclarationKey then
                                { declaration with
                                    DeclarationKey = ProjectionFixture.key "model/Main/type/orphan/member/Invoke" }
                            else
                                declaration) }

            let exercise2Domain = exercise2Application.GenerativeDomain |> Option.get

            let exercise2TypeApplication =
                Assert.Single(
                    exercise2Capsule.PrivateTypeApplications
                    |> List.filter (fun application -> application.ArgumentKeys |> List.contains exercise2Domain)
                )

            Assert.Contains(exercise2Domain, exercise2TypeApplication.ArgumentKeys)
            Assert.Empty exercise2Capsule.PrivateFixedArrays
            Assert.Empty exercise2Capsule.PrivateConformances

            for reusedDomain, expected in
                [ domain, "BKI217"
                  ProjectionFixture.key (StableKey.value exercise2.DeclarationKey + "/generative/1"), "BKI201" ] do
                let reusedTypeArguments =
                    exercise2TypeApplication.ArgumentKeys
                    |> List.map (fun key -> if key = exercise2Domain then reusedDomain else key)

                let reusedTypeKey =
                    Projection.typeApplicationKey exercise2TypeApplication.TemplateKey reusedTypeArguments

                let reusedApplication = withDomain reusedDomain exercise2Application

                let rewriteReusedKey key =
                    if key = exercise2Domain then
                        reusedDomain
                    elif key = exercise2TypeApplication.TypeKey then
                        reusedTypeKey
                    elif key = exercise2Application.ApplicationKey then
                        reusedApplication.ApplicationKey
                    else
                        key

                let rec rewriteReusedNode node =
                    { node with
                        NodeTypeKey = rewriteReusedKey node.NodeTypeKey
                        Keys = node.Keys |> List.map rewriteReusedKey
                        Children = node.Children |> List.map rewriteReusedNode }

                let reusedCapsule =
                    { exercise2Capsule with
                        PrivateClosure = exercise2Capsule.PrivateClosure |> List.map rewriteReusedKey
                        Definitions =
                            exercise2Capsule.Definitions
                            |> List.map (fun definition ->
                                { definition with
                                    GenericParameters = definition.GenericParameters |> List.map rewriteReusedKey
                                    GenerativeParameter = definition.GenerativeParameter |> Option.map rewriteReusedKey
                                    Constraints =
                                        definition.Constraints
                                        |> List.map (fun constraint' ->
                                            { constraint' with
                                                SubjectTypeKey = rewriteReusedKey constraint'.SubjectTypeKey
                                                InterfaceKey = rewriteReusedKey constraint'.InterfaceKey
                                                ArgumentTypeKeys =
                                                    constraint'.ArgumentTypeKeys |> List.map rewriteReusedKey })
                                    Parameters =
                                        definition.Parameters
                                        |> List.map (fun parameter ->
                                            { parameter with
                                                TypeKey = rewriteReusedKey parameter.TypeKey })
                                    ResultType = rewriteReusedKey definition.ResultType
                                    FailureType = definition.FailureType |> Option.map rewriteReusedKey
                                    TakeFailureDispositions =
                                        definition.TakeFailureDispositions
                                        |> List.map (fun (index, dispositions) ->
                                            index,
                                            dispositions
                                            |> List.map (function
                                                | TransferredContract key -> TransferredContract(rewriteReusedKey key)
                                                | DischargedContract key -> DischargedContract(rewriteReusedKey key)
                                                | EnvironmentDischargedContract key ->
                                                    EnvironmentDischargedContract(rewriteReusedKey key)
                                                | CommittedContract key -> CommittedContract(rewriteReusedKey key)
                                                | InvokedContract key -> InvokedContract(rewriteReusedKey key)
                                                | ReclaimedContract key -> ReclaimedContract(rewriteReusedKey key)
                                                | ReturnedContract -> ReturnedContract))
                                    Body = definition.Body |> List.map rewriteReusedNode })
                        Applications =
                            exercise2Capsule.Applications
                            |> List.map (fun application ->
                                if application.ApplicationKey = exercise2Application.ApplicationKey then
                                    reusedApplication
                                else
                                    application)
                        PrivateTypeApplications =
                            exercise2Capsule.PrivateTypeApplications
                            |> List.map (fun application ->
                                if application.TypeKey = exercise2TypeApplication.TypeKey then
                                    { application with
                                        TypeKey = reusedTypeKey
                                        ArgumentKeys = reusedTypeArguments }
                                else
                                    application) }
                    |> Projection.rehashGenericCapsule

                let reusedInput =
                    { projected with
                        Declarations =
                            projected.Declarations
                            |> List.map (fun declaration ->
                                if declaration.DeclarationKey = exercise2.DeclarationKey then
                                    { declaration with
                                        GenericCapsule = Some reusedCapsule.Hash }
                                else
                                    declaration)
                        Generics =
                            projected.Generics
                            |> List.map (fun capsule ->
                                if capsule.Hash = exercise2Capsule.Hash then
                                    reusedCapsule
                                else
                                    capsule) }

                let reusedPath = Path.Combine(root, $"reused-cross-capsule-domain-{expected}.bki")

                Projection.emit ProjectionFixture.trust reusedPath reusedInput
                |> ProjectionFixture.get
                |> ignore

                let reusedDependency =
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        projectionPackage
                        ProjectionFixture.cohort
                        reusedPath
                    |> ProjectionFixture.get

                match Service.compileSourceFree [ exercise2.DeclarationKey ] reusedDependency with
                // A domain keyed below Exercise is not a definition of this capsule (decision ID1), so the
                // identity check refuses it (BKI217); an in-namespace rekey reaches the rekey check (BKI201).
                | Error(VerificationFailed message) -> Assert.Contains(expected, message)
                | other -> failwithf "expected cross-capsule domain rejection, got %A" other

            let validDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    projectionPackage
                    ProjectionFixture.cohort
                    validPath
                |> ProjectionFixture.get

            let first =
                Service.compileSourceFree [ exercise.DeclarationKey ] validDependency
                |> ProjectionFixture.get

            let second =
                Service.compileSourceFree [ exercise2.DeclarationKey ] validDependency
                |> ProjectionFixture.get

            let forgedSecond =
                { second with
                    Generics =
                        second.Generics
                        |> List.map (fun capsule ->
                            { capsule with
                                Applications =
                                    capsule.Applications
                                    |> List.map (fun application ->
                                        if application.GenerativeDomain = Some exercise2Domain then
                                            withDomain domain application
                                        else
                                            application) }) }

            match Service.combineSourceFreeCompilations [ first; forgedSecond ] with
            | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
            | other -> failwithf "expected cross-capsule generative-domain rejection, got %A" other
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``source-free dependency aggregate rejects cross-bundle identity aliases``() =
        let compilation label : SourceFreeCompilation =
            { Contracts = []
              TypeApplications = []
              FixedArrays = []
              Conformances = []
              Relations = []
              Generics = []
              GenericAuthorities = []
              PublicContract = ContentHash.ofString label }

        let reject name inputs =
            match Service.combineSourceFreeCompilations inputs with
            | Error(VerificationFailed message) -> Assert.Contains("BKI217", message)
            | other -> failwithf "expected %s identity rejection, got %A" name other

        let input = ProjectionFixture.input ()

        let cell =
            input.Declarations |> List.find (_.DeclarationKey >> (=) ProjectionFixture.cell)

        let iterator =
            input.Declarations
            |> List.find (_.DeclarationKey >> (=) ProjectionFixture.iterator)

        let argument = ProjectionFixture.key "buk.builtin/i32"
        let template = ProjectionFixture.key "aggregate/Box"

        let typeApplication =
            { TypeKey = Projection.typeApplicationKey template [ argument ]
              TemplateKey = template
              ArgumentKeys = [ argument ]
              HoleIndexes = [] }

        reject
            "declaration/type-application"
            [ { compilation "declaration" with
                  Contracts =
                      [ { cell with
                            DeclarationKey = typeApplication.TypeKey
                            ModuleKey = ProjectionFixture.key "aggregate" } ] }
              { compilation "application" with
                  TypeApplications = [ typeApplication ] } ]

        let divergent =
            { ProjectionFixture.generic with
                Definitions =
                    ProjectionFixture.generic.Definitions
                    |> List.map (fun definition ->
                        if definition.DefinitionKey = ProjectionFixture.privateMap then
                            { definition with
                                Body = ProjectionFixture.genericReturn 1 }
                        else
                            definition) }
            |> Projection.rehashGenericCapsule

        reject
            "generic-definition"
            [ { compilation "generic-a" with
                  Generics = [ ProjectionFixture.generic ] }
              { compilation "generic-b" with
                  Generics = [ divergent ] } ]

        let generativeApplication =
            { ApplicationKey = FunctionKeys.applicationKey ProjectionFixture.map [ ProjectionFixture.cell ]
              TemplateKey = ProjectionFixture.map
              ArgumentKeys = [ ProjectionFixture.cell ]
              GenerativeDomain = Some ProjectionFixture.iteratorSelf
              Concrete = true }

        let generativeCapsule =
            { ProjectionFixture.generic with
                Applications = [ generativeApplication ] }
            |> Projection.rehashGenericCapsule

        reject
            "domain/nested-interface-identity"
            [ { compilation "nested" with
                  Contracts = [ iterator ] }
              { compilation "domain" with
                  Generics = [ generativeCapsule ] } ]

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``source-free dependency aggregate preserves authenticated callable aliases``() =
        let compilation label : SourceFreeCompilation =
            { Contracts = []
              TypeApplications = []
              FixedArrays = []
              Conformances = []
              Relations = []
              Generics = []
              GenericAuthorities = []
              PublicContract = ContentHash.ofString label }

        let input = ProjectionFixture.input ()

        let byKey key =
            input.Declarations |> List.find (_.DeclarationKey >> (=) key)

        let genericDeclaration =
            { compilation "generic-declaration" with
                Contracts = [ byKey ProjectionFixture.map ] }

        let genericDefinition =
            { compilation "generic-definition" with
                Generics = [ ProjectionFixture.generic ] }

        let forward =
            Service.combineSourceFreeCompilations [ genericDeclaration; genericDefinition ]
            |> ProjectionFixture.get

        let reverse =
            Service.combineSourceFreeCompilations [ genericDefinition; genericDeclaration ]
            |> ProjectionFixture.get

        Assert.Equal(forward, reverse)

        Service.combineSourceFreeCompilations
            [ { compilation "interface" with
                  Contracts = [ byKey ProjectionFixture.iterator ]
                  Relations = [ ProjectionFixture.relation ] }
              { compilation "implementation" with
                  Contracts = [ byKey ProjectionFixture.cell; byKey ProjectionFixture.next ]
                  Conformances = input.Conformances } ]
        |> ProjectionFixture.get
        |> ignore

        let nextDeclaration = byKey ProjectionFixture.next

        let nextDefinition =
            match nextDeclaration.Shape with
            | FunctionDeclaration function' ->
                { DefinitionKey = nextDeclaration.DeclarationKey
                  GenericParameters = function'.GenericParameters |> List.map snd
                  GenerativeParameter = function'.GenerativeParameter
                  Constraints = function'.Constraints
                  Parameters = function'.Parameters
                  ResultType = function'.ResultType
                  FailureType = function'.FailureType
                  IsCleanup = function'.IsCleanup
                  UnsafeCallerObligation = function'.UnsafeCallerObligation
                  CompilerPrimitive = function'.CompilerPrimitive
                  ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                  RuntimeLinkRole = function'.RuntimeLinkRole
                  Pure = function'.Pure
                  NoAlloc = function'.NoAlloc
                  NonBlocking = function'.NonBlocking
                  Effects = function'.Effects
                  MayPanic = function'.MayPanic
                  MayTrap = function'.MayTrap
                  ActualExecution = function'.ActualExecution
                  Execution = function'.Execution
                  EntersRuntimeHost = function'.EntersRuntimeHost
                  Relations = nextDeclaration.Relations
                  Accesses = function'.Accesses
                  OpaqueAccess = function'.OpaqueAccess
                  LockOrder = function'.LockOrder
                  TakeFailureDispositions = function'.TakeFailureDispositions
                  TakeRetentions = function'.TakeRetentions
                  Body = ProjectionFixture.genericReturn 0 }
            | _ -> failwith "expected function declaration"

        let nextCapsule =
            { ProjectionFixture.generic with
                PrivateClosure = ProjectionFixture.next :: ProjectionFixture.generic.PrivateClosure
                Definitions = nextDefinition :: ProjectionFixture.generic.Definitions
                PrivateConformances = input.Conformances }
            |> Projection.rehashGenericCapsule

        let mapDeclaration =
            { byKey ProjectionFixture.map with
                GenericCapsule = Some nextCapsule.Hash }

        Service.combineSourceFreeCompilations
            [ { compilation "interface-definition" with
                  Contracts = [ byKey ProjectionFixture.iterator ]
                  Relations = [ ProjectionFixture.relation ] }
              { compilation "generic-implementation" with
                  Contracts = [ byKey ProjectionFixture.cell; mapDeclaration ]
                  Generics = [ nextCapsule ] } ]
        |> ProjectionFixture.get
        |> ignore

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``projection rejects forged lock-order boundary roots``() =
        ProjectionFixture.withBundle (fun root _ ->
            let input = ProjectionFixture.input ()
            let forgedPlace = { Root = ResultRoot; Path = [] }

            let declarations =
                input.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | FunctionDeclaration function' when declaration.Name = "Next" ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { function' with
                                        LockOrder = LockOrderSummary.create [ forgedPlace ] [] false } }
                    | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-lock-order.bki"))
                    { input with
                        Declarations = declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("callable contract", message)
            | other -> failwithf "expected forged lock-order rejection, got %A" other)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``projection rejects forged lock-order field paths``() =
        ProjectionFixture.withBundle (fun root _ ->
            let input = ProjectionFixture.input ()

            let forgedPlace =
                { Root = ReceiverRoot
                  Path = [ "Missing" ] }

            let declarations =
                input.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | FunctionDeclaration function' when declaration.Name = "Next" ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { function' with
                                        LockOrder = LockOrderSummary.create [ forgedPlace ] [] false } }
                    | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-lock-field.bki"))
                    { input with
                        Declarations = declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("callable contract", message)
            | other -> failwithf "expected forged lock path rejection, got %A" other)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``projection validates deep boundary and alias chains without recursion``() =
        let input = ProjectionFixture.input ()
        let prototype = input.Declarations.Head
        let depth = 12000

        let keys =
            [| for index in 0..depth -> ProjectionFixture.key $"model/core/type/deep-{index}" |]

        let declarations =
            [ for index in 0..depth do
                  let fields =
                      if index = depth then
                          [ { Name = "Value"
                              TypeKey = ProjectionFixture.key "buk.builtin/i32" } ]
                      else
                          [ { Name = "Next"
                              TypeKey = keys[index + 1] } ]

                  yield
                      { prototype with
                          DeclarationKey = keys[index]
                          Name = $"Deep{index}"
                          Shape =
                              TypeDeclaration
                                  { Kind = StructContract
                                    GenericParameters = []
                                    Constraints = []
                                    Representation = None
                                    Sealed = false
                                    InlineOpaque = false
                                    MoveOnlyRoot = false
                                    MustDropRoot = false
                                    NoSendRoot = false
                                    NoSuspendRoot = false
                                    Fields = fields
                                    Cases = []
                                    IntegerRepresentation = None } } ]

        let parameter =
            { Name = "value"
              Role = Ordinary
              Mode = Look
              TypeKey = keys[0] }

        let place =
            { Root = ParameterRoot 0
              Path = (List.replicate depth "Next") @ [ "Value" ] }

        Assert.True(Projection.validBoundaryPlacePaths declarations [] false [ parameter ] [ place ])

        let broadParameters =
            [ for index in 0 .. depth - 1 ->
                  { parameter with
                      Name = $"value{index}"
                      TypeKey = ProjectionFixture.key "buk.builtin/i32" } ]

        let broadPlaces =
            [ for index in 0 .. depth - 1 ->
                  { Root = ParameterRoot index
                    Path = [] } ]

        Assert.True(Projection.validBoundaryPlacePaths [] [] false broadParameters broadPlaces)

        let aliasKeys =
            [| for index in 0..depth -> ProjectionFixture.key $"model/core/alias/alias-{index}" |]

        let aliases =
            [ for index in 0 .. depth - 1 do
                  yield
                      { prototype with
                          DeclarationKey = aliasKeys[index]
                          Name = $"Alias{index}"
                          Shape =
                              TypeAliasDeclaration
                                  { GenericParameters = []
                                    TargetTypeKey = aliasKeys[index + 1] } }
              yield
                  { List.last declarations with
                      DeclarationKey = aliasKeys[depth]
                      Name = "AliasTarget" } ]

        Assert.True(Projection.tryResolvedTypeShape aliases [] aliasKeys[0] |> Option.isSome)
