namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Category", "Async")>]
type AsyncExecutionTests() =
    [<Fact>]
    member _.``DriveExecution header contract is exact``() =
        let typeId value = TypeId.create value

        let canonical =
            { GenericArity = 3
              OwnerType = None
              IsCleanup = false
              HasReceiver = false
              UnsafeCallerObligation = false
              CExported = false
              ParameterRoles = [ Ordinary; Ordinary; Ordinary; Ordinary; StorageDestination ]
              ParameterModes = [ Look; Look; Take; Look; Look ]
              ParameterTypes = [ 1..5 ] |> List.map typeId
              ResultType = typeId 6
              FailureType = Some(typeId 7)
              Pure = false
              NoAlloc = false
              NonBlocking = false
              Effects = EffectDomain.all |> List.map fst |> Set.ofList
              Blocking = BlockingUnknown
              ActualExecution = Direct
              PublishedExecution = Selectable
              HasBody = true }

        Assert.True(CompilerPrimitiveContract.validDriveExecution canonical)
        Assert.False(CompilerPrimitiveContract.validDriveExecution { canonical with GenericArity = 4 })
        Assert.False(CompilerPrimitiveContract.validDriveExecution { canonical with Pure = true })

        Assert.False(
            CompilerPrimitiveContract.validDriveExecution
                { canonical with
                    ParameterRoles = [ Ordinary; Ordinary; Ordinary; Ordinary; Ordinary ] }
        )

        Assert.False(CompilerPrimitiveContract.validDriveExecution { canonical with HasBody = false })

    [<Fact>]
    member _.``DriveExecution rejects a malformed trusted source contract``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let authorityKey = Ffi.trustedFunctionKey "model" "Main" "Drive"

        let authority =
            Ffi.grantTrusted
                true
                "model"
                (Map.ofList [ authorityKey, TrustedDriveExecution ])
                "hostile DriveExecution contract test"
            |> Helpers.get

        let bound =
            Text.admit
                (SourceFileId.create 817)
                (System.Text.Encoding.UTF8.GetBytes
                    "module Main; @trusted(drive-execution) func Drive[T](i32 value): i32 suspends { return value; } export func Main(): i32 { return 42; }")
            |> Helpers.get
            |> Parser.parse
            |> Binding.bindPackageModule "model" None (Some authority) context

        match bound with
        | Error diagnostics -> Assert.NotEmpty diagnostics
        | Ok bound ->
            let hir = EntryPoint.validateExecutable builtins bound |> Helpers.get |> Hir.lower

            match Hir.verify builtins hir with
            | Error problem -> Assert.StartsWith("HIR055", problem)
            | Ok _ -> failwith "malformed DriveExecution trusted source reached verified HIR"

    [<Fact>]
    member _.``execution inference is deterministic across recursion and imports``() =
        let direct, recursive, imported =
            FunctionId.create 3, FunctionId.create 1, FunctionId.create 9

        let imports = Dictionary<FunctionId, ExecutionKind>()
        imports[imported] <- Suspending

        let equations =
            [ { FunctionId = direct
                Ceiling = Inferred
                Calls = [ recursive ]
                Intrinsic = Direct }
              { FunctionId = recursive
                Ceiling = AdmitsSelectable
                Calls = [ direct; imported ]
                Intrinsic = Direct } ]

        let inferred =
            Execution.infer imports equations
            |> List.map (fun (id, actual, _) -> FunctionId.value id, actual)

        Assert.Equal<(int * ExecutionKind) list>([ 1, Suspending; 3, Suspending ], inferred)
        Assert.True(Execution.satisfies AdmitsSelectable Suspending)
        Assert.False(Execution.satisfies RequiresSuspending Direct)
        Assert.Equal(AwaitRetained, Execution.awaitViability Selectable)

    [<Fact>]
    member _.``source execution inference requires await and erases direct selectable calls``() =
        let source =
            "module Main; func Value(): i32 suspends { return 42; } export func Main(): i32 { return await Value(); }"

        let program = Helpers.bind source |> Helpers.get

        let value =
            program.Module.Functions
            |> List.find (fun function' -> function'.Name = "Value")

        let main =
            program.Module.Functions |> List.find (fun function' -> function'.Name = "Main")

        Assert.Equal(Direct, value.ActualExecution)
        Assert.Equal(Selectable, value.PublishedExecution)
        Assert.Equal(Direct, main.ActualExecution)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.DoesNotContain("SwitchToThread", artifact.LlvmText)
        Assert.False(File.Exists(Path.Combine(root, "out", "Buk.Std.Runtime.obj")))
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``genuinely suspending Main requires an explicit RuntimeHost``() =
        let context = Helpers.semanticContext ()

        let bound =
            Helpers.parse "module Main; export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get

        let suspending =
            { bound with
                Functions =
                    bound.Functions
                    |> List.map (fun function' ->
                        if function'.Name = "Main" then
                            { function' with
                                ActualExecution = Suspending }
                        else
                            function') }

        match EntryPoint.validateExecutable (Helpers.builtins context) suspending with
        | Error diagnostics ->
            Assert.True(
                diagnostics
                |> List.exists (fun (diagnostic: Diagnostic) -> diagnostic.Id = "SEM316")
            )
        | Ok _ -> failwith "suspending Main bypassed RuntimeHost"

        match
            Helpers.bind
                "module Main; func Value(): i32 suspends { return 42; } export func Main(): i32 { return Value(); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM230")
        | Ok _ -> failwith "selectable call without await was admitted"

        match
            Helpers.bind
                "module Main; func Value(): i32 { return 42; } export func Main(): i32 { return await Value(); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM231")
        | Ok _ -> failwith "known Direct call accepted await"

    [<Fact>]
    member _.``interface suspension participates in fixed point and ceilings``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always; } func Run[T](T value): i32 requires T: Waiter { return await value.Wait(); } export func Main(): i32 { return 42; }"

        let program = Helpers.bind source |> Helpers.get

        let run =
            program.Module.FunctionTemplates
            |> List.find (fun template -> template.Function.Name = "Run")

        Assert.Equal(Suspending, run.Function.ActualExecution)
        Assert.Equal(Suspending, run.Function.PublishedExecution)

        match
            Helpers.bind
                "module Main; func Wrong(): i32 suspends always { return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM308")
        | Ok _ -> failwith "Direct body satisfied suspends always"

    [<Fact>]
    member _.``HIR rejects forged execution metadata``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always; } func Run[T](T value): i32 requires T: Waiter { let dead = 1; let live = 2; return live + await value.Wait(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forged =
            { hir with
                FunctionTemplates =
                    hir.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                { template.Body with
                                    ActualExecution = Direct } }) }

        match Hir.verify builtins forged with
        | Error problem -> Assert.StartsWith("HIR054 invalid execution metadata", problem)
        | Ok _ -> failwith "forged execution metadata reached verified HIR"

    [<Fact>]
    member _.``HIR rejects a forged await-for protocol marker outside its loop``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; func Value(): i32 { return 42; } export func Main(): i32 { return Value(); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let target =
            hir.Bodies
            |> List.find (fun function' -> function'.FunctionId <> hir.MainFunctionId.Value)
            |> _.FunctionId

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun function' ->
                        if function'.FunctionId <> hir.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Statements =
                                    function'.Statements
                                    |> List.map (function
                                        | HirReturn(local, value, origin) ->
                                            HirReturn(
                                                local,
                                                { value with
                                                    Kind = HirAwait(AwaitForProtocol target, value) },
                                                origin
                                            )
                                        | statement -> statement) }) }

        Assert.Equal(Error "HIR082 invalid await execution contract", Hir.verify builtins forged)

    [<Fact>]
    member _.``generic Selectable call specializes to Direct without suspension machinery``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends; } struct Ready { i32 Value; } conform Ready to Waiter { func Wait(self): i32 { return self.Value; } } func Read[T](T value): i32 requires T: Waiter { return await value.Wait(); } export func Main(): i32 { return await Read[Ready](Ready { Value: 42 }); }"

        let ready = Helpers.codegenReadySource source |> Pipeline.value
        Assert.All(ready.Functions, fun function' -> Assert.Equal(Direct, function'.Execution))
        Assert.All(ready.Functions, fun function' -> Assert.Null(function'.Frame |> Option.toObj))

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``callable execution inference fails closed for function-address ingress``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; type Work = scoped func(): i32 suspends; type Runner = scoped func(Work): i32 suspends; func Value(): i32 suspends { return 42; } func Apply(Work action): i32 { return await action(); } export func Main(): i32 { let indirect: Runner = Apply; let work: Work = Value; return await indirect(work); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match generic |> Pipeline.instantiate |> Result.bind Pipeline.specialize with
        | Error message -> Assert.StartsWith("MIR051 unresolved Selectable execution", message)
        | Ok _ -> failwith "function-address ingress fabricated an exact callable execution"

    [<Fact>]
    member _.``CodegenReady rejects unresolved Selectable dispatch after runtime erasure``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Value(): i32 { return 42; } export func Main(): i32 { return Value(); }"

        let body = Pipeline.value ready

        let target =
            body.Functions
            |> List.find (fun function' -> function'.FunctionId <> body.MainFunctionId.Value)

        let forged =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = target.FunctionId then
                            { function' with
                                Execution = Selectable
                                PublishedExecution = Selectable }
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Equal("MIR051 invalid async phase metadata", problem)
        | Ok _ -> failwith "unresolved Selectable dispatch reached runtime-erased codegen"

    [<Fact>]
    member _.``NoSuspend value live across await is rejected``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { i32 Value; } func Cross(Guard guard, erased Waiter waiter): i32 { return guard.Value + await waiter.Wait(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let result = generic |> Pipeline.instantiate |> Result.bind Pipeline.specialize

        match result with
        | Error message -> Assert.StartsWith("MIR052 local #", message)
        | Ok _ -> failwith "NoSuspend local crossed await"

    [<Fact>]
    member _.``CodegenReady rejects forged async frame metadata``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(erased Waiter waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let forged =
            let body = Pipeline.value ready

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        match function'.Frame with
                        | Some frame when not frame.AwaitPoints.IsEmpty ->
                            { function' with
                                Frame =
                                    Some
                                        { frame with
                                            AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point -> { point with InvokeBlockId = None }) } }
                        | _ -> function') }

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Equal("MIR051 invalid async phase metadata", problem)
        | Ok _ -> failwith "forged async frame metadata reached LLVM"

    [<Fact>]
    member _.``CodegenReady rejects missing duplicate and stale suspension snapshots``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Pause(erased Waiter waiter): i32 { use resource = Resource { Value: 42 }; let resumed = await waiter.Wait(); resource.Close(); return resumed; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target =
            body.Functions
            |> List.find (fun function' ->
                function'.Frame |> Option.exists (fun frame -> not frame.AwaitPoints.IsEmpty))

        let rewriteTarget rewrite =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> target.FunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions = rewrite block.Instructions }) }) }

        let reject expected description forged =
            match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
            | Error problem -> Assert.StartsWith(expected, problem)
            | Ok _ -> failwith $"CodegenReady admitted {description} suspension snapshot metadata"

        reject
            "MIR051"
            "missing"
            (rewriteTarget (
                List.filter (function
                    | MirSuspendPoint _ -> false
                    | _ -> true)
            ))

        reject
            "MIR051"
            "duplicate"
            (rewriteTarget (
                List.collect (function
                    | MirSuspendPoint _ as point -> [ point; point ]
                    | instruction -> [ instruction ])
            ))

        reject
            "MIR051"
            "stale"
            (rewriteTarget (
                List.collect (function
                    | MirSuspendPoint(point, invoke, live, pending, cancellation, invokeCancellation) ->
                        [ MirSuspendPoint(
                              point,
                              invoke,
                              live,
                              pending,
                              { cancellation with
                                  Origins = []
                                  Actions = [] },
                              invokeCancellation
                          ) ]
                    | instruction -> [ instruction ])
            ))

    [<Fact>]
    member _.``CodegenReady rejects duplicated async frame locals``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(erased Waiter waiter): i32 { let live = 1; let resumed = await waiter.Wait(); return live + resumed; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target =
            body.Functions
            |> List.find (fun function' ->
                function'.Frame |> Option.exists (fun frame -> not frame.AwaitPoints.IsEmpty))

        let point = target.Frame.Value.AwaitPoints.Head
        let local = point.LiveLocals.Head

        let forged =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> target.FunctionId then
                            function'
                        else
                            { function' with
                                Frame =
                                    function'.Frame
                                    |> Option.map (fun frame ->
                                        { AwaitPoints =
                                            frame.AwaitPoints
                                            |> List.map (fun current ->
                                                if current.Point = point.Point then
                                                    { current with
                                                        LiveLocals = local :: current.LiveLocals }
                                                else
                                                    current) })
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | MirSuspendPoint(id,
                                                                      invoke,
                                                                      live,
                                                                      pending,
                                                                      cancellation,
                                                                      invokeCancellation) when id = point.Point ->
                                                        MirSuspendPoint(
                                                            id,
                                                            invoke,
                                                            local :: live,
                                                            pending,
                                                            cancellation,
                                                            invokeCancellation
                                                        )
                                                    | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Equal("MIR051 invalid async phase metadata", problem)
        | Ok _ -> failwith "duplicated async frame local reached LLVM"

    [<Fact>]
    member _.``await for uses Iterator Next and erases for Direct producers``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values: [i32; 1] = [42]; var answer = 0; await for value in values { answer = value; } return answer; }"

        let ready = Helpers.codegenReadySource source |> Pipeline.value
        Assert.All(ready.Functions, fun function' -> Assert.Equal(Direct, function'.Execution))
        Assert.All(ready.Functions, fun function' -> Assert.Null(function'.Frame |> Option.toObj))

        let root = Helpers.tempSourcePackage source

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``await for does not authorize an unrelated Direct call named Next``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } func Next(): i32 { return 7; } export func Main(): i32 { let values: [i32; 1] = [42]; var answer = 0; await for value in values { answer = await Next(); } return answer; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM231")
        | Ok _ -> failwith "await-for authorized an unrelated Direct function by name"

    [<Fact>]
    member _.``NoSuspend fixed-array payload live across await is rejected``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { i32 Value; } func Cross([Guard; 1] guards, erased Waiter waiter): i32 { return guards[0].Value + await waiter.Wait(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match generic |> Pipeline.instantiate |> Result.bind Pipeline.specialize with
        | Error message -> Assert.StartsWith("MIR052 local #", message)
        | Ok _ -> failwith "NoSuspend fixed-array payload crossed await"

    [<Fact; Trait("Category", "Async"); Trait("Category", "Projection"); Trait("Category", "SourceErgonomics")>]
    member _.``generative call sites remint private domains through projection``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "buk-generative-chain-" + Guid.NewGuid().ToString("N"))

        let first = Path.Combine(root, "first")
        let second = Path.Combine(root, "second")
        Directory.CreateDirectory(Path.Combine(first, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(second, "src")) |> ignore

        let runtime =
            Path.GetRelativePath(first, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        File.WriteAllText(
            Path.Combine(first, "buk.toml"),
            $"[package]\nname = \"generative-first\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(first, "src", "main.buk"),
            "module Generative.First; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Body[C](Runtime[C] runtime): i32 fails i32 { return 42; } export func Hosted(in: Allocator storage): i32 { let config = Config(); return RuntimeHost.Run[_,i32,i32](config, |runtime| Body(runtime), in: storage) catch { _ => 0, }; }"
        )

        File.WriteAllText(
            Path.Combine(second, "buk.toml"),
            "[package]\nname = \"generative-second\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nfirst = { path = \"../first\" }\n"
        )

        File.WriteAllText(
            Path.Combine(second, "src", "main.buk"),
            "module Main; import Generative.First.{Hosted}; export func Main(in: Allocator storage): i32 { return Hosted(in: storage); }"
        )

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(second, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(second, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``Std Runtime resumes repeatedly across native queue wrap``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "buk-runtime-" + System.Guid.NewGuid().ToString("N"))

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"runtime-test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, }; } func Step[C](Runtime[C] runtime, i32 value): i32 { await runtime.Yield(); return value; } func Serve[C](Runtime[C] runtime): i32 fails i32 { let first = await Step(runtime, 1); let second = await Step(runtime, 2); let third = await Step(runtime, 3); let fourth = await Step(runtime, 4); let fifth = await Step(runtime, 5); let sixth = await Step(runtime, 6); let seventh = await Step(runtime, 7); let eighth = await Step(runtime, 14); return first + second + third + fourth + fifth + sixth + seventh + eighth; } export func Main(in: Allocator storage): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Serve(runtime), in: storage) catch { _ => 0, }; }"
        )

        let artifact =
            Buk.Compiler.Service.grantResolvedAuthority
                (Path.Combine(root, "buk.toml"))
                Helpers.runtimeAuthorityPackages
            |> Helpers.get
            |> ignore

            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact>]
    member _.``Std Runtime reports exact frame exhaustion before queue wrap``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(
                repository,
                "artifacts",
                "tests",
                "buk-runtime-capacity-" + System.Guid.NewGuid().ToString("N")
            )

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"runtime-capacity-test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeRunError}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Step[C](Runtime[C] runtime): i32 { await runtime.Yield(); return 0; } func Serve[C](Runtime[C] runtime): i32 fails i32 { return await Step(runtime); } func Recover(take RuntimeRunError[i32] error): i32 { return match error { .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 42, _ => 0, }, _ => 0, }; } export func Main(in: Allocator storage): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Serve(runtime), in: storage) catch { error => Recover(take error), }; }"
        )

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
