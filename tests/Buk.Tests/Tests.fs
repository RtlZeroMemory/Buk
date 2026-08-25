namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

module private Helpers =
    let get =
        function
        | Ok value -> value
        | Error problem -> failwithf "expected success, got %A" problem

    let source (text: string) =
        Text.admit (SourceFileId.create 1) (Encoding.UTF8.GetBytes text) |> get

    let parse text = text |> source |> Parser.parse

    let semanticContext () = SemanticContext.create ()

    let i32 context = (SemanticContext.builtins context).I32

    let bind text =
        let context = semanticContext ()

        parse text
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (i32 context))

    let canonical = "module Main;\n\nexport func Main(): i32\n{\n    return 42;\n}\n"

    let verifiedHir value =
        let context = semanticContext ()

        parse $"module Main; export func Main(): i32 {{ return {value}; }}"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (i32 context))
        |> get
        |> Hir.lower
        |> Hir.verify (i32 context)
        |> get

    let codegenReady value =
        verifiedHir value
        |> Pipeline.lower
        |> Pipeline.instantiate
        |> Result.bind Pipeline.specialize
        |> Result.bind Pipeline.primitive
        |> Result.bind Pipeline.codegenReady
        |> get

    let target = Target.admittedHost () |> get

    let rec repositoryRoot directory =
        if File.Exists(Path.Combine(directory, "Buk.sln")) then
            directory
        else
            let parent = Directory.GetParent directory

            if isNull parent then
                failwith "repository root not found"
            else
                repositoryRoot parent.FullName

    let tempPackage value =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-test-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            $"module Main; export func Main(): i32 {{ return {value}; }}"
        )

        root

    let tempManifest (text: string) =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-manifest-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.WriteAllText(Path.Combine(root, "buk.toml"), text)
        root

    let run executable =
        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        childProcess.ExitCode

    let executableOnPath name =
        Environment.GetEnvironmentVariable("PATH").Split(Path.PathSeparator)
        |> Array.map (fun directory -> Path.Combine(directory, name))
        |> Array.find File.Exists

type SourceSyntaxTests() =
    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``UTF-8 identity lines and lossless trivia are deterministic``() =
        let text =
            "module Main; // hi π\n/* block */ export func Main(): i32 { return 42; }"

        let source = Helpers.source text
        let lexemes, diagnostics = Lexer.lex source
        Assert.Empty diagnostics
        Assert.Equal(text, Lexer.reconstruct lexemes)
        Assert.Equal(ContentHash.value (Text.hash source), ContentHash.value (Text.hash (Helpers.source text)))
        Assert.Equal((2, 1), Text.lineAndColumn (text.IndexOf("/*", StringComparison.Ordinal)) source)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``canonical parse is stable``() =
        let first = Helpers.parse Helpers.canonical
        let second = Helpers.parse Helpers.canonical
        Assert.Empty first.Diagnostics
        Assert.Equal(Parser.dump first, Parser.dump second)
        Assert.Equal(Helpers.canonical, Lexer.reconstruct first.Lexemes)

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("module Main export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(: i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { return 42 }")>]
    [<InlineData("module Main; export func Main(): i32 { return 42;")>]
    [<InlineData("module Main; @")>]
    member _.``malformed syntax diagnoses and terminates``(text: string) =
        let tree = Helpers.parse text
        Assert.NotEmpty tree.Diagnostics
        Assert.True(tree.Diagnostics.Length < 32)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``parser diagnostics own stable identity and range``() =
        let tree = Helpers.parse "module Main export func Main(): i32 { return 42; }"
        let diagnostic = Assert.Single tree.Diagnostics
        Assert.Equal("SYN003", diagnostic.Id)
        Assert.Equal(TextRange.create 12 0, diagnostic.Range)

type PackageTests() =
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``canonical manifest loads through package owner``() =
        let manifest =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                "tests",
                "fixtures",
                "native-spine",
                "basic",
                "buk.toml"
            )

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("native-spine-basic", snapshot.Manifest.Name)
        Assert.Equal("Main", (Parser.parse snapshot.EntrySource).ModulePath |> List.exactlyOne |> _.Text)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``entry traversal is rejected``() =
        let root = Helpers.tempPackage 42

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"../outside.buk\"\n"
        )

        Assert.True(
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
            |> Result.isError
        )

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("name = \"bad\"")>]
    [<InlineData("[package]\nname")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\nextra = \"no\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"library\"\nroot = \"src\"\nentry = \"src/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nentry = \"src/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"../outside\"\nentry = \"../outside/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/missing.buk\"")>]
    [<InlineData("[package]\nname = \"../escape\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"")>]
    member _.``manifest failures are typed and bounded``(manifest: string) =
        let root = Helpers.tempManifest manifest

        Assert.True(
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
            |> Result.isError
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``manifest control characters cannot escape as path exceptions``() =
        let root =
            Helpers.tempManifest
                "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\u0000\"\nentry = \"src/main.buk\""

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ003")
        | result -> failwithf "expected one typed manifest error, got %A" result

type BindingHirTests() =
    [<Fact; Trait("Category", "HIR")>]
    member _.``binding selects Main and HIR is autonomous``() =
        let context = Helpers.semanticContext ()
        let bound = Helpers.bind Helpers.canonical |> Helpers.get
        Assert.Equal(Int32Constant 42, bound.Main.Body.ReturnExpression)
        Assert.Equal(Helpers.i32 context, bound.Main.ResultType)
        let hir = bound |> Hir.lower |> Hir.verify (Helpers.i32 context) |> Helpers.get
        Assert.Contains("return const.i32 42", Hir.dump hir)

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("module Main; func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(x): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(): nope { return 42; }")>]
    [<InlineData("module Main;")>]
    member _.``invalid entry contracts fail closed``(text: string) =
        Assert.True(Helpers.bind text |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``duplicate Main is rejected at entry policy``() =
        let result =
            let context = Helpers.semanticContext ()

            Helpers.parse "module Main; export func Main(): i32 { return 1; } export func Main(): i32 { return 2; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.i32 context))

        Assert.True(Result.isError result)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects invalid type and terminator``() =
        let context = Helpers.semanticContext ()
        let i32 = Helpers.i32 context

        let invalidType =
            Hir.createUnchecked
                (BodyId.create 1)
                (FunctionId.create 1)
                (TypeId.create 0)
                (Some(HirTerminator.ReturnI32 1))
                (TextRange.create 0 1)

        let noTerminator =
            Hir.createUnchecked (BodyId.create 1) (FunctionId.create 1) i32 None (TextRange.create 0 1)

        Assert.True(Hir.verify i32 invalidType |> Result.isError)
        Assert.True(Hir.verify i32 noTerminator |> Result.isError)

        let invalidOrigin =
            Hir.createUnchecked
                (BodyId.create 1)
                (FunctionId.create 1)
                i32
                (Some(HirTerminator.ReturnI32 1))
                (TextRange.create -1 1)

        Assert.True(Hir.verify i32 invalidOrigin |> Result.isError)

type QueryTests() =
    [<Fact; Trait("Category", "Query")>]
    member _.``query records edges hits and cutoff``() =
        let executor = QueryExecutor()
        let parent = QueryKey.create "parent"
        let child = QueryKey.create "child"
        let hash value = ContentHash.ofString (string value)

        let computeParent () =
            executor.Evaluate(child, CancellationToken.None, (fun () -> Ok 7), hash)
            |> Result.mapError string

        Assert.Equal(
            7,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        Assert.Contains("child", executor.Dependencies parent)

        Assert.Equal(
            Hit,
            (executor.Evaluate(parent, CancellationToken.None, computeParent, hash) |> ignore
             executor.Record parent)
                .Value.Disposition
        )

        executor.Invalidate parent

        Assert.Equal(
            7,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        Assert.Equal(Cutoff, (executor.Record parent).Value.Disposition)

    [<Fact; Trait("Category", "Query")>]
    member _.``cycle cancellation and failure never publish success``() =
        let executor = QueryExecutor()
        let key = QueryKey.create "cycle"
        let mutable observedCycle = false

        let compute () =
            match executor.Evaluate(key, CancellationToken.None, (fun () -> Ok 1), ContentHash.ofString << string) with
            | Error(QueryError.Cycle _) ->
                observedCycle <- true
                Error "cycle"
            | _ -> Error "missing cycle"

        Assert.True(
            executor.Evaluate(key, CancellationToken.None, compute, ContentHash.ofString << string)
            |> Result.isError
        )

        Assert.True observedCycle
        use cancelled = new CancellationTokenSource()
        cancelled.Cancel()

        Assert.Equal(
            Error QueryError.Cancelled,
            executor.Evaluate(
                QueryKey.create "cancel",
                cancelled.Token,
                (fun () -> Ok 1),
                ContentHash.ofString << string
            )
        )

        Assert.Equal(CancelledRun, (executor.Record(QueryKey.create "cancel")).Value.Disposition)

        let mutable calls = 0

        let retry () =
            calls <- calls + 1
            if calls = 1 then Error "failed" else Ok 9

        Assert.True(
            executor.Evaluate(QueryKey.create "retry", CancellationToken.None, retry, ContentHash.ofString << string)
            |> Result.isError
        )

        Assert.Equal(FailedRun, (executor.Record(QueryKey.create "retry")).Value.Disposition)

        Assert.Equal(
            9,
            executor.Evaluate(QueryKey.create "retry", CancellationToken.None, retry, ContentHash.ofString << string)
            |> Helpers.get
        )

    [<Fact; Trait("Category", "Query")>]
    member _.``production query route records native spine dependencies``() =
        let root = Helpers.tempPackage 42

        let records = Service.queryTrace (Path.Combine(root, "buk.toml")) |> Helpers.get

        let byKey = records |> List.map (fun record -> record.Key, record) |> Map.ofList

        for key in
            [ "Manifest:package"
              "SourceText:entry"
              "ParseFile:entry"
              "ModuleHeader:entry"
              "TypecheckBody:Main"
              "Diagnostics:entry"
              "HirBody:Main"
              "VerifyHir:Main"
              "MirGeneric:Main"
              "InstantiateMir:Main"
              "SpecializeMir:Main"
              "PrimitiveMir:Main"
              "CodegenReadyMir:Main"
              "CodegenUnit:Main" ] do
            Assert.True(byKey.ContainsKey key, $"missing production query record {key}")

        Assert.Contains("Manifest:package", byKey["SourceText:entry"].Dependencies)
        Assert.Contains("TypecheckBody:Main", byKey["Diagnostics:entry"].Dependencies)
        Assert.Contains("VerifyHir:Main", byKey["MirGeneric:Main"].Dependencies)
        Assert.Contains("PrimitiveMir:Main", byKey["CodegenReadyMir:Main"].Dependencies)

    [<Fact; Trait("Category", "Query")>]
    member _.``dependency changes invalidate consumers and unchanged results cut off``() =
        let executor = QueryExecutor()
        let parent = QueryKey.create "parent"
        let child = QueryKey.create "child"
        let hash value = ContentHash.ofString (string value)
        let mutable childValue = 7

        let computeChild () = Ok childValue

        let computeParent () =
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Result.map ((+) 1)
            |> Result.mapError string

        Assert.Equal(
            8,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        executor.Invalidate child

        Assert.Equal(
            7,
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Helpers.get
        )

        Assert.Equal(
            Hit,
            (executor.Evaluate(parent, CancellationToken.None, computeParent, hash) |> ignore
             executor.Record parent)
                .Value.Disposition
        )

        childValue <- 9
        executor.Invalidate child

        Assert.Equal(
            9,
            executor.Evaluate(child, CancellationToken.None, computeChild, hash)
            |> Helpers.get
        )

        Assert.Equal(
            10,
            executor.Evaluate(parent, CancellationToken.None, computeParent, hash)
            |> Helpers.get
        )

        let alternate = QueryKey.create "alternate"
        let mutable useAlternate = false

        let computeSwitchingParent () =
            let dependency = if useAlternate then alternate else child

            executor.Evaluate(dependency, CancellationToken.None, (fun () -> Ok 1), hash)
            |> Result.mapError string

        executor.Invalidate parent

        executor.Evaluate(parent, CancellationToken.None, computeSwitchingParent, hash)
        |> ignore

        useAlternate <- true
        executor.Invalidate parent

        executor.Evaluate(parent, CancellationToken.None, computeSwitchingParent, hash)
        |> ignore

        Assert.Equal<string list>([ "alternate" ], executor.Dependencies parent)

type MirTests() =
    [<Fact; Trait("Category", "MIR")>]
    member _.``all five MIR states verify into CodegenReady``() =
        let ready = Helpers.codegenReady 42
        Assert.Contains("mir CodegenReady", Pipeline.dump ready)
        Assert.Contains("return const.i32 42", Pipeline.dump ready)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects phase CFG and result errors``() =
        let i32 = Helpers.semanticContext () |> Helpers.i32

        let block =
            { Id = BlockId.create 0
              Terminators = [ MirTerminator.Goto(BlockId.create 2) ] }

        let invalid =
            { Phase = CodegenReady
              BodyId = BodyId.create 1
              ResultType = i32
              Blocks = [ block ] }

        Assert.True(Pipeline.tryAdmitUnchecked i32 invalid |> Result.isError)

        Assert.True(
            Pipeline.verifyUnchecked Primitive i32 { invalid with Phase = SemanticGeneric }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                i32
                { invalid with
                    ResultType = TypeId.create 0 }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                i32
                { invalid with
                    ResultType = TypeId.create 2 }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                i32
                { invalid with
                    Blocks =
                        [ { Id = BlockId.create 0
                            Terminators = [ MirTerminator.Goto(BlockId.create 0) ] } ] }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                i32
                { invalid with
                    Blocks =
                        [ { Id = BlockId.create 0
                            Terminators = [ MirTerminator.ReturnI32 1 ] }
                          { Id = BlockId.create 1
                            Terminators = [ MirTerminator.ReturnI32 1 ] } ] }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                i32
                { invalid with
                    Blocks = [ { block with Terminators = [] } ] }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                i32
                { invalid with
                    Blocks =
                        [ { block with
                              Terminators = [ MirTerminator.ReturnI32 1; MirTerminator.ReturnI32 2 ] } ] }
            |> Result.isError
        )

type BackendTests() =
    [<Fact; Trait("Category", "LLVM")>]
    member _.``LLVM verifies and emits object from CodegenReady``() =
        let unit = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get

        let artifact = Backend.emitObject unit |> Helpers.get

        Assert.NotEmpty artifact.ObjectBytes
        Assert.Contains("ret i32 42", artifact.LlvmText)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``ABI target policy fails closed``() =
        let unsupported =
            { Helpers.target with
                Triple = "unsupported" }

        Assert.True(Abi.plan unsupported (Helpers.codegenReady 42) |> Result.isError)

        let wrongLayout =
            { Helpers.target with
                DataLayout = "wrong" }

        Assert.True(Abi.plan wrongLayout (Helpers.codegenReady 42) |> Result.isError)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``backend rejects forged ABI before LLVM emission``() =
        let unit = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get

        let forged =
            { unit with
                Abi = { unit.Abi with ReturnType = "i64" } }

        match Backend.render forged with
        | Error message -> Assert.StartsWith("LLVM001", message)
        | Ok _ -> failwith "forged ABI reached LLVM emission"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``link plan rejects argument mutation and missing object``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-link-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let objectPath = Path.Combine(root, "main.obj")
        File.WriteAllBytes(objectPath, [| 0uy |])

        let plan =
            LinkPlan.create
                Helpers.target
                (Helpers.executableOnPath "lld-link.exe")
                objectPath
                (Path.Combine(root, "main.exe"))

        Assert.True(LinkPlan.verify plan |> Result.isOk)
        Assert.True(LinkPlan.verify { plan with Arguments = [] } |> Result.isError)

        Assert.True(LinkPlan.verify { plan with OutputPath = "." } |> Result.isError)

        File.Delete objectPath
        Assert.True(LinkPlan.verify plan |> Result.isError)

type NativeTests() =
    [<Theory; Trait("Category", "Native")>]
    [<InlineData(0)>]
    [<InlineData(7)>]
    [<InlineData(42)>]
    member _.``source literal controls native process exit``(value: int) =
        let root = Helpers.tempPackage value

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.True(File.Exists artifact.ObjectPath)
        Assert.True(File.Exists artifact.ExecutablePath)
        Assert.Equal(value, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``semantic failure emits no object or executable``() =
        let root = Helpers.tempPackage 42
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; func Main(): i32 { return 42; }")
        let output = Path.Combine(root, "out")
        Assert.True(Service.build (Path.Combine(root, "buk.toml")) output |> Result.isError)
        Assert.False(Directory.Exists output)

        match Service.build (Path.Combine(root, "buk.toml")) output with
        | Error(UserDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM002", diagnostic.Id)
            Assert.Equal(Semantic, diagnostic.Category)
            Assert.Equal("entry-point", diagnostic.Stage)
            Assert.True(diagnostic.Range.IsSome)
        | result -> failwithf "expected one structured semantic diagnostic, got %A" result

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``CLI renders source diagnostics and exits nonzero``() =
        let root = Helpers.tempPackage 42
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; func Main(): i32 { return 42; }")

        let compiler =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                "src",
                "Buk.Compiler",
                "bin",
                "Release",
                "net10.0",
                "win-x64",
                "bukc.exe"
            )

        let start =
            ProcessStartInfo(compiler, UseShellExecute = false, RedirectStandardError = true)

        start.ArgumentList.Add "build"
        start.ArgumentList.Add(Path.Combine(root, "buk.toml"))
        start.ArgumentList.Add "--out"
        start.ArgumentList.Add(Path.Combine(root, "out"))
        use childProcess = Process.Start start
        let error = childProcess.StandardError.ReadToEnd()
        childProcess.WaitForExit()
        Assert.Equal(1, childProcess.ExitCode)
        Assert.Contains("SEM002 [entry-point]", error)
        Assert.DoesNotContain("Exception", error)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``HIR MIR and LLVM inspection are byte stable``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        Assert.Equal(Service.emitHir manifest |> Helpers.get, Service.emitHir manifest |> Helpers.get)
        Assert.Equal(Service.emitMir manifest |> Helpers.get, Service.emitMir manifest |> Helpers.get)
        Assert.Equal(Service.emitLlvm manifest |> Helpers.get, Service.emitLlvm manifest |> Helpers.get)
