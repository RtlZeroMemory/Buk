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
    let builtins context = SemanticContext.builtins context

    let bind text =
        let context = semanticContext ()

        parse text
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))

    let canonical = "module Main;\n\nexport func Main(): i32\n{\n    return 42;\n}\n"

    let verifiedHir value =
        let context = semanticContext ()

        parse $"module Main; export func Main(): i32 {{ return {value}; }}"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))
        |> get
        |> Hir.lower
        |> Hir.verify (builtins context)
        |> get

    let codegenReady value =
        let context = semanticContext ()

        verifiedHir value
        |> Pipeline.lower (builtins context)
        |> Pipeline.instantiate
        |> Result.bind Pipeline.specialize
        |> Result.bind Pipeline.primitive
        |> Result.bind Pipeline.codegenReady
        |> get

    let codegenReadySource text =
        let context = semanticContext ()

        parse text
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))
        |> get
        |> Hir.lower
        |> Hir.verify (builtins context)
        |> get
        |> Pipeline.lower (builtins context)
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
        let source = $"module Main; export func Main(): i32 {{ return {value}; }}"

        let root =
            Path.Combine(Path.GetTempPath(), "buk-test-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
        root

    let tempSourcePackage (source: string) =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-test-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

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

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``fail binds before postfix-low catch``() =
        let tree =
            Helpers.parse
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad catch { .Bad => 42, }; return 0; } export func Main(): i32 { return 42; }"

        Assert.Empty tree.Diagnostics

        match tree.Functions.Head.Body.Head with
        | ExpressionStatement(CatchExpression(FailExpression _, _, _), _) -> ()
        | statement -> failwith $"unexpected fail/catch syntax: {statement}"

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("module Main export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(: i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { return 42 }")>]
    [<InlineData("module Main; export func Main(): i32 { return 42;")>]
    [<InlineData("module Main; @")>]
    [<InlineData("module Main; struct S { , }")>]
    [<InlineData("module Main; enum E { ; }")>]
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
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``local dependency graph is canonical and rejects cycles``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-graph-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "model")
        let executable = Path.Combine(root, "tool")

        for directory in [ library; executable ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "model.buk"),
            "module Model; export func Value(): i32 { return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"model\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(executable, "src", "main.buk"),
            "module Main; export func Main(): i32 { return 42; }"
        )

        let executableManifest = Path.Combine(executable, "buk.toml")

        File.WriteAllText(
            executableManifest,
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\" }\n"
        )

        let snapshot =
            Loader.load executableManifest Helpers.target "release" "test" |> Helpers.get

        let alias, dependency = Assert.Single snapshot.Dependencies
        Assert.Equal("model", alias)
        Assert.Equal("model", dependency.Manifest.Name)

        File.AppendAllText(Path.Combine(library, "buk.toml"), "[dependencies]\ntool = { path = \"../TOOL\" }\n")

        match Loader.load executableManifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ016")
        | Ok _ -> failwith "dependency cycle loaded"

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

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``single-source Std Kernel library loads through the package owner``() =
        let manifest =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Kernel", "buk.toml")

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("Buk.Std.Kernel", snapshot.Manifest.Name)
        Assert.Equal("library", snapshot.Manifest.Kind)
        Assert.True(snapshot.Manifest.Entry.IsNone)

        Assert.Equal(
            "Std.Kernel",
            (Parser.parse snapshot.EntrySource).ModulePath
            |> List.map _.Text
            |> String.concat "."
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``single-source Std Memory library loads through the package owner``() =
        let manifest =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Memory", "buk.toml")

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("Buk.Std.Memory", snapshot.Manifest.Name)
        Assert.Equal("library", snapshot.Manifest.Kind)
        Assert.True(snapshot.Manifest.Entry.IsNone)

        Assert.Equal(
            "Std.Memory",
            (Parser.parse snapshot.EntrySource).ModulePath
            |> List.map _.Text
            |> String.concat "."
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``library source cardinality fails closed``() =
        let root =
            Helpers.tempManifest "[package]\nname = \"test.library\"\nkind = \"library\"\nroot = \"src\"\n"

        let manifest = Path.Combine(root, "buk.toml")

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ012")
        | Ok _ -> failwith "empty library source root loaded"

        File.WriteAllText(Path.Combine(root, "src", "one.buk"), "module One;")
        File.WriteAllText(Path.Combine(root, "src", "two.buk"), "module Two;")

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ015")
        | Ok _ -> failwith "multi-source library bypassed the package graph gate"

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
    [<Fact; Trait("Category", "Semantics")>]
    member _.``exported body effects are inferred without source annotations``() =
        let context = Helpers.semanticContext ()

        let module' =
            "module Main; export func Answer(): i32 { return 42; } export func Main(): i32 { return Answer(); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let answer =
            module'.Functions |> List.find (fun function' -> function'.Name = "Answer")

        Assert.True(answer.Pure)
        Assert.True(answer.NoAlloc)

    [<Fact; Trait("Category", "HIR")>]
    member _.``binding selects Main and HIR is autonomous``() =
        let context = Helpers.semanticContext ()
        let bound = Helpers.bind Helpers.canonical |> Helpers.get

        match bound.Main.Body.Statements with
        | [ BoundReturn(_, { Kind = BoundInt32Constant 42 }, _) ] -> ()
        | statements -> failwithf "unexpected bound body %A" statements

        Assert.Equal(Helpers.i32 context, bound.Main.ResultType)
        let hir = bound |> Hir.lower |> Hir.verify (Helpers.builtins context) |> Helpers.get
        Assert.Contains("return const.i32 42", Hir.dump hir)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged defer action shape``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; export func Main(): i32 { var value = 0; defer { value = 1; } return value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, _, captures, origin) ->
                                        HirDefer(cleanupId, FunctionId.create 999, captures, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forged |> Result.isError)

        let forgedBinary =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(cleanupId, target, captures @ captures, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedBinary |> Result.isError)

        let forgedUnknownLocal =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(
                                            cleanupId,
                                            target,
                                            captures
                                            |> List.map (fun (_, mode, typeId, cleanup) ->
                                                LocalId.create 999, mode, typeId, cleanup),
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedUnknownLocal |> Result.isError)

        let forgedCaptureModeAndType =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(
                                            cleanupId,
                                            target,
                                            captures
                                            |> List.map (fun (local, _, _, cleanup) ->
                                                local, Take, builtins.Bool, cleanup),
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedCaptureModeAndType |> Result.isError)

        let liveHir =
            Helpers.parse
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } return output; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let main =
            liveHir.Bodies
            |> List.find (fun body -> body.FunctionId = liveHir.MainFunctionId)

        let sourceLocal =
            main.Statements
            |> List.choose (function
                | HirLocalDeclaration(local, false, { Kind = HirInt32Constant 1 }, _) -> Some local
                | _ -> None)
            |> List.exactlyOne

        let consume =
            liveHir.Bodies
            |> List.find (fun body -> body.FunctionId <> liveHir.MainFunctionId)

        let forgedRetirement =
            { liveHir with
                Bodies =
                    liveHir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> liveHir.MainFunctionId then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, _, origin) ->
                                            HirReturn(
                                                local,
                                                { Kind =
                                                    HirCall(
                                                        consume.FunctionId,
                                                        None,
                                                        None,
                                                        [ { Kind =
                                                              HirPass(
                                                                  0,
                                                                  Take,
                                                                  true,
                                                                  None,
                                                                  { Kind = HirLocal sourceLocal
                                                                    Type = builtins.I32
                                                                    Origin = origin }
                                                              )
                                                            Type = builtins.I32
                                                            Origin = origin } ]
                                                    )
                                                  Type = builtins.I32
                                                  Origin = origin },
                                                origin
                                            )
                                        | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedRetirement |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR and MIR reject transfer outside return or aggregate storage``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Make(): R { use value = R { Value: 1 }; return take value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let transfer =
            hir.Bodies
            |> List.collect _.Statements
            |> List.pick (function
                | HirReturn(_, ({ Kind = HirTransfer _ } as value), _) -> Some value
                | _ -> None)

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if
                            body.Statements
                            |> List.exists (function
                                | HirReturn(_, { Kind = HirTransfer _ }, _) -> true
                                | _ -> false)
                        then
                            { body with
                                Statements = HirExpressionStatement(transfer, transfer.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(Error "HIR048 invalid storage transfer placement", Hir.verify builtins forgedHir)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = body.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions =
                                                    MirEvaluate
                                                        { Kind =
                                                            MirTransfer(
                                                                false,
                                                                None,
                                                                { Kind = MirUnitConstant
                                                                  Type = builtins.Unit }
                                                            )
                                                          Type = builtins.Unit }
                                                    :: block.Instructions }
                                        else
                                            block) }) }

        Assert.Equal(
            Error "MIR056 invalid storage transfer placement",
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic
        )

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("module Main; func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(x): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(in: Allocator first, in: Allocator second): i32 { return 42; }")>]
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
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))

        Assert.True(Result.isError result)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects invalid types and calls``() =
        let context = Helpers.semanticContext ()
        let valid = Helpers.verifiedHir 1 |> Hir.value
        let body = valid.Bodies |> List.exactlyOne

        let invalidType =
            Hir.createUnchecked
                valid.ModuleName
                valid.MainFunctionId
                valid.Types
                [ { body with
                      ResultType = TypeId.create 0 } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidType |> Result.isError)

        let badCall: HirExpression =
            { Kind = HirCall(FunctionId.create 999, None, None, [])
              Type = Helpers.i32 context
              Origin = TextRange.create 0 1 }

        let invalidCall =
            Hir.createUnchecked
                valid.ModuleName
                valid.MainFunctionId
                valid.Types
                [ { body with
                      Statements = [ HirReturn(LocalId.create 999, badCall, TextRange.create 0 1) ] } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidCall |> Result.isError)

        let invalidRelations =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 99; Path = [] } ]) ]
            |> Helpers.get

        let invalidRelationRoot =
            { valid with
                Bodies =
                    [ { body with
                          Relations = invalidRelations } ] }

        Assert.True(Hir.verify (Helpers.builtins context) invalidRelationRoot |> Result.isError)

        let invalidMainParameter =
            Hir.createUnchecked
                valid.ModuleName
                valid.MainFunctionId
                valid.Types
                [ { body with
                      Parameters =
                          [ { LocalId = LocalId.create 999
                              Role = Ordinary
                              Mode = Look
                              Type = (Helpers.builtins context).Allocator
                              Origin = TextRange.create 0 1 } ] } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidMainParameter |> Result.isError)

        let recursiveTypeId = TypeId.create 999

        let recursiveType: HirTypeDefinition =
            { TypeId = recursiveTypeId
              Name = "Recursive"
              Kind = HirStruct
              MoveOnlyRoot = false
              MustDropRoot = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Self"
                    Type = recursiveTypeId } ]
              Cases = [] }

        let invalidRecursive =
            Hir.createUnchecked valid.ModuleName valid.MainFunctionId [ recursiveType ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidRecursive |> Result.isError)

        let builtinType =
            { recursiveType with
                TypeId = (Helpers.builtins context).Allocator
                Fields = [] }

        let invalidBuiltin =
            Hir.createUnchecked valid.ModuleName valid.MainFunctionId [ builtinType ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidBuiltin |> Result.isError)

        let opaqueWithCase =
            { recursiveType with
                Kind = HirOpaque(Helpers.i32 context)
                Fields =
                    [ { FieldId = FieldId.create 998
                        Name = "Value"
                        Type = Helpers.i32 context } ]
                Cases =
                    [ { CaseId = CaseId.create 999
                        Name = "Forged"
                        Fields = [] } ] }

        let invalidOpaque =
            Hir.createUnchecked valid.ModuleName valid.MainFunctionId [ opaqueWithCase ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidOpaque |> Result.isError)

        let allocatorProgram =
            Helpers.parse "module Main; export func Main(in: Allocator storage): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let allocatorBody = allocatorProgram.Bodies |> List.exactlyOne
        let allocatorParameter = allocatorBody.Parameters |> List.exactlyOne

        let invalidAllocatorLocal =
            { allocatorProgram with
                Bodies =
                    [ { allocatorBody with
                          Statements =
                              HirLocalDeclaration(
                                  LocalId.create 998,
                                  false,
                                  { Kind = HirLocal allocatorParameter.LocalId
                                    Type = (Helpers.builtins context).Allocator
                                    Origin = TextRange.create 0 1 },
                                  TextRange.create 0 1
                              )
                              :: allocatorBody.Statements } ] }

        Assert.True(Hir.verify (Helpers.builtins context) invalidAllocatorLocal |> Result.isError)

        let transportedAllocatorProgram =
            Helpers.parse
                "module Main; func Inspect(in: Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(in: storage); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let inspectBody =
            transportedAllocatorProgram.Bodies
            |> List.find (fun candidate -> candidate.FunctionId <> transportedAllocatorProgram.MainFunctionId)

        let replaceInspect replacement =
            { transportedAllocatorProgram with
                Bodies =
                    transportedAllocatorProgram.Bodies
                    |> List.map (fun candidate ->
                        if candidate.FunctionId = inspectBody.FunctionId then
                            replacement
                        else
                            candidate) }

        let invalidAllocatorParameter =
            replaceInspect
                { inspectBody with
                    Parameters =
                        inspectBody.Parameters
                        |> List.map (fun parameter ->
                            { parameter with
                                Role = UsingCapability }) }

        Assert.True(
            Hir.verify (Helpers.builtins context) invalidAllocatorParameter
            |> Result.isError
        )

        let invalidAllocatorFailure =
            replaceInspect
                { inspectBody with
                    FailureType = Some((Helpers.builtins context).Allocator) }

        Assert.True(Hir.verify (Helpers.builtins context) invalidAllocatorFailure |> Result.isError)

        let applicationContext = Helpers.semanticContext ()

        let applicationProgram =
            Helpers.parse
                "module Main; func Entry[T](): i32 { return 42; } export func Main(): i32 { return Entry[i32](); }"
            |> Binding.bindModule applicationContext
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins applicationContext))
            |> Helpers.get
            |> Hir.lower

        let application = applicationProgram.FunctionApplications |> List.exactlyOne

        let invalidApplicationMain =
            { applicationProgram with
                MainFunctionId = application.FunctionId }

        Assert.True(
            Hir.verify (Helpers.builtins applicationContext) invalidApplicationMain
            |> Result.isError
        )

        let invalidApplicationArity =
            { applicationProgram with
                FunctionApplications = [ { application with Arguments = [] } ] }

        Assert.True(
            Hir.verify (Helpers.builtins applicationContext) invalidApplicationArity
            |> Result.isError
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects forged Box patterns and infers composite ownership``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.parse
                "module Main; func Inspect(take Box[i32] box): i32 { return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let inspect =
            valid.Bodies |> List.find (fun body -> body.FunctionId <> valid.MainFunctionId)

        let parameter = inspect.Parameters |> List.exactlyOne
        let origin = TextRange.create 0 1

        let subject: HirExpression =
            { Kind = HirLocal parameter.LocalId
              Type = parameter.Type
              Origin = origin }

        let value: HirExpression =
            { Kind = HirInt32Constant 42
              Type = builtins.I32
              Origin = origin }

        let matched: HirExpression =
            { Kind =
                HirMatch(
                    subject,
                    LocalId.create 998,
                    [ { Pattern = HirWildcard
                        Condition = None
                        Value = value
                        Origin = origin } ],
                    LocalId.create 997
                )
              Type = builtins.I32
              Origin = origin }

        let forgedSubject =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                Statements = [ HirReturn(LocalId.create 995, matched, origin) ] }
                        else
                            body) }

        Assert.True(Hir.verify builtins forgedSubject |> Result.isError)

        let duplicate = LocalId.create 996

        let forgedAlias =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                Statements = HirLocalDeclaration(duplicate, false, subject, origin) :: body.Statements }
                        else
                            body) }

        match Hir.verify builtins forgedAlias with
        | Error message -> Assert.Equal("HIR043 Box owner requires fresh provenance", message)
        | Ok _ -> failwith "forged Box alias reached MIR"

        let allocationContext = Helpers.semanticContext ()
        let allocationBuiltins = Helpers.builtins allocationContext

        let allocation =
            Helpers.parse
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Binding.bindModule allocationContext
            |> Result.bind (EntryPoint.validateExecutable allocationBuiltins)
            |> Helpers.get
            |> Hir.lower

        let mutableBoxBody, mutableBoxLocal, initializer, declarationOrigin =
            allocation.Bodies
            |> List.pick (fun body ->
                body.Statements
                |> List.tryPick (function
                    | HirLocalDeclaration(local, true, value, declarationOrigin) when
                        value.Type <> allocationBuiltins.I32
                        ->
                        Some(body, local, value, declarationOrigin)
                    | _ -> None))

        let forgedOverwrite =
            { allocation with
                Bodies =
                    allocation.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = mutableBoxBody.FunctionId then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (fun statement ->
                                        match statement with
                                        | HirLocalDeclaration(local, _, _, _) when local = mutableBoxLocal ->
                                            [ statement
                                              HirAssignment(mutableBoxLocal, initializer, declarationOrigin) ]
                                        | _ -> [ statement ]) }
                        else
                            body) }

        match Hir.verify allocationBuiltins forgedOverwrite with
        | Error message -> Assert.Equal("HIR043 Box assignment requires owner replacement", message)
        | Ok _ -> failwith "forged Box overwrite reached MIR"

        let forgedFailure =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                FailureType = Some parameter.Type }
                        else
                            body) }

        match Hir.verify builtins forgedFailure with
        | Error message -> Assert.Equal("HIR007 invalid body", message)
        | Ok _ -> failwith "forged Box failure type reached MIR"

        let authorityContext = Helpers.semanticContext ()
        let authorityBuiltins = Helpers.builtins authorityContext

        let authoritySource =
            "module Main; interface Owner { func Observe(Self value, take Box[i32] box): i32; } struct Cell { i32 Id; } conform Cell to Owner { func Observe(Cell value, take Box[i32] box): i32 { return 42; } } func Use[T](T value, take Box[i32] box): i32 requires T: Owner { return T.Observe(value, take box); } func Run(in: Allocator storage): i32 fails AllocError { let cell = Cell { Id: 1 }; let box = Box[i32].Create(42); return Use[Cell](cell, take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let authorityHir =
            Helpers.parse authoritySource
            |> Binding.bindModule authorityContext
            |> Result.bind (EntryPoint.validateExecutable authorityBuiltins)
            |> Helpers.get
            |> Hir.lower

        let forgedAuthority =
            { authorityHir with
                Interfaces =
                    authorityHir.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        ParameterModes =
                                            method'.ParameterModes
                                            |> List.map (function
                                                | Take -> Look
                                                | mode -> mode) }) }) }

        Assert.True(Hir.verify authorityBuiltins forgedAuthority |> Result.isError)

        let boxType = parameter.Type

        let holder: HirTypeDefinition =
            { TypeId = TypeId.create 999
              Name = "Holder"
              Kind = HirStruct
              MoveOnlyRoot = false
              MustDropRoot = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Value"
                    Type = boxType } ]
              Cases = [] }

        Assert.True(
            Hir.verify
                builtins
                { valid with
                    Types = valid.Types @ [ holder ] }
            |> Result.isOk
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects forged Change authority``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirLocalDeclaration(local, true, value, origin) ->
                                            HirLocalDeclaration(local, false, value, origin)
                                        | statement -> statement) }) }

        Assert.True(Hir.verify (Helpers.builtins context) forged |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects a captured failure call outside its boundary``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { return F() catch { .Bad => 42, }; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, { Kind = HirCatch(call, _, _, _) }, origin) ->
                                            HirReturn(local, call, origin)
                                        | statement -> statement) }) }

        match Hir.verify (Helpers.builtins context) forged with
        | Error message -> Assert.Equal("HIR035 captured failure edge escaped its boundary", message)
        | Ok _ -> failwith "forged captured failure reached MIR"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier authenticates nominal Result control``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): i32 fails E { fail E.Bad; } func G(): Result[i32,E] { return attempt F(); } export func Main(): i32 { return match G() { .Ok(value) => value, .Err(_) => 42, }; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                TypeTemplates =
                    valid.TypeTemplates
                    |> List.map (fun template ->
                        if template.Definition.Name = "Result" then
                            { template with
                                Definition =
                                    { template.Definition with
                                        Name = "NotResult" } }
                        else
                            template) }

        Assert.True(Hir.verify (Helpers.builtins context) forged |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier authenticates Take and retirement``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let main =
            valid.Bodies |> List.find (fun body -> body.FunctionId = valid.MainFunctionId)

        let retiredLocal =
            main.Statements
            |> List.pick (function
                | HirLocalDeclaration(local, _, _, _) -> Some local
                | _ -> None)

        let useAfterTake =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirReturn _ as returned ->
                                            [ HirExpressionStatement(
                                                  { Kind = HirLocal retiredLocal
                                                    Type = Helpers.i32 context
                                                    Origin = TextRange.create 0 1 },
                                                  TextRange.create 0 1
                                              )
                                              returned ]
                                        | statement -> [ statement ]) }) }

        Assert.True(Hir.verify (Helpers.builtins context) useAfterTake |> Result.isError)

        let generic =
            Helpers.parse
                "module Main; func Consume[T](take T value): T { return value; } func Forward[T](T value): T { return Consume[T](take value); } export func Main(): i32 { return Forward[i32](42); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let implicitNonCopy =
            { generic with
                FunctionTemplates =
                    generic.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                { template.Body with
                                    Statements =
                                        template.Body.Statements
                                        |> List.map (function
                                            | HirReturn(local,
                                                        ({ Kind = HirCall(target, failureType, failure, arguments) } as call),
                                                        origin) ->
                                                HirReturn(
                                                    local,
                                                    { call with
                                                        Kind =
                                                            HirCall(
                                                                target,
                                                                failureType,
                                                                failure,
                                                                arguments
                                                                |> List.map (fun argument ->
                                                                    match argument.Kind with
                                                                    | HirPass(index, Take, true, disarm, passed) ->
                                                                        { argument with
                                                                            Kind =
                                                                                HirPass(
                                                                                    index,
                                                                                    Take,
                                                                                    false,
                                                                                    disarm,
                                                                                    passed
                                                                                ) }
                                                                    | _ -> argument)
                                                            ) },
                                                    origin
                                                )
                                            | statement -> statement) } }) }

        Assert.True(Hir.verify (Helpers.builtins context) implicitNonCopy |> Result.isError)

type SemanticFoundationTests() =
    let program =
        "module Main;\n"
        + "func Compute(i32 limit): i32 {\n"
        + "  var total: i32 = 0; var i = 0;\n"
        + "  while i < limit {\n"
        + "    i = i + 1;\n"
        + "    if i == 2 { continue; }\n"
        + "    total = total + i;\n"
        + "    if total > 10 { break; }\n"
        + "  }\n"
        + "  return total;\n"
        + "}\n"
        + "export func Main(): i32 { let answer = Compute(6); return answer; }\n"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``functions locals calls and control cross HIR and MIR``() =
        let root = Helpers.tempSourcePackage program
        let manifest = Path.Combine(root, "buk.toml")
        let hir = Service.emitHir manifest |> Helpers.get
        let mir = Service.emitMir manifest |> Helpers.get
        Assert.Contains("call func#", hir)
        Assert.Contains("local#", hir)
        Assert.Contains("branch", mir)
        Assert.Contains("goto", mir)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``functions locals calls and control execute natively``() =
        let root = Helpers.tempSourcePackage program

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(13, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer runs lexical actions in reverse order on scope and loop exits``() =
        let source =
            "module Main; export func Main(): i32 { var marker = false; var lifo = false; { defer { lifo = marker; } defer { marker = true; } } var continued = false; var broken = false; var i = 0; while i < 3 { i = i + 1; defer { continued = true; } if i == 1 { continue; } defer { broken = true; } break; } if lifo { if continued { if broken { return 42; } } } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``general defer thunks execute calls arithmetic conditionals and LIFO natively``() =
        let source =
            "module Main; func Inc(i32 value): i32 { return value + 1; } export func Main(): i32 { var value = 0; { defer { if true { value = Inc(value) + 1; } } defer { value = 20; } } return value + 20; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export func Main(): i32 { defer { } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { return; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { panic; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { defer { trap; } return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { var value = 1; defer { value = value / 1; } return 42; }")>]
    [<InlineData("module Main; union E { Bad } export func Main(): i32 { defer { fail E.Bad; } return 42; }")>]
    member _.``defer rejects empty control-transfer and effectful actions``(source: string) =
        Assert.True(Helpers.bind source |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer admits general safe actions and pins captures``() =
        let source =
            "module Main; func Value(): i32 { return 1; } export func Main(): i32 { var value = 0; defer { value = Value(); } return value; }"

        Helpers.bind source |> Helpers.get |> ignore

        let retirement =
            "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } let ignored = Consume(take source); return output + ignored; }"

        match Helpers.bind retirement with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM155")
        | Ok _ -> failwith "active defer local was retired"

        let deferredReinitialization =
            "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 1; let ignored = Consume(take value); defer { value = 2; } return value + ignored; }"

        match Helpers.bind deferredReinitialization with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Ok _ -> failwith "deferred assignment reinitialized its target at registration"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer preserves Return and Fail payloads before cleanup``() =
        let source =
            "module Main; union E { Bad(i32) } func R(): i32 { var value = 1; defer { value = 2; } return value; } func F(): i32 fails E { var value = 1; defer { value = 2; } fail E.Bad(value); } export func Main(): i32 { let failed = F() catch { .Bad(value) => value, }; return R() + failed + 40; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export func Main(): i32 { let value = 1; value = 2; return value; }")>]
    [<InlineData("module Main; export func Main(): i32 { return Missing(); }")>]
    [<InlineData("module Main; export func Main(): i32 { if 1 { return 1; } return 0; }")>]
    [<InlineData("module Main; export func Main(): i32 { break; return 0; }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { return 1; } }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { let hidden = 1; } return hidden; }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { let hidden = 1; } else { return hidden; } return 0; }")>]
    member _.``invalid ordinary semantics fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``structs and safe view structs execute through native layout``() =
        let source =
            "module Main;\n"
            + "export struct Pair { i32 Left; i32 Right; }\n"
            + "view struct PairView { i32 Left; i32 Right; }\n"
            + "func Sum(Pair value): i32 { return value.Left + value.Right; }\n"
            + "func SumView(PairView value): i32 { return value.Left + value.Right; }\n"
            + "export func Main(): i32 {\n"
            + "  let pair = Pair { Right: 22, Left: 19 };\n"
            + "  let pairView = PairView { Left: 1, Right: 0 };\n"
            + "  return Sum(pair) + SumView(pairView);\n"
            + "}\n"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains("field#", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; struct Pair { i32 Left; i32 Right; } export func Main(): i32 { let p = Pair { Left: 1 }; return 0; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; } export func Main(): i32 { let p = Pair { Left: true }; return 0; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; } export func Main(): i32 { let p = Pair { Left: 1, Other: 2 }; return 0; }")>]
    [<InlineData("module Main; struct Node { Node Next; } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; i32 Right; } export func Main(): i32 { let p = Pair { Left: 1, Right: 2 }; return match p { Pair { Left } => Left, }; }")>]
    [<InlineData("module Main; struct Pair { i32 Left; } export func Main(): i32 { let p = Pair { Left: 1 }; return match p { Pair { Other: value, .. } => value, }; }")>]
    member _.``invalid product layouts and construction fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``closed sums patterns and guarded match execute natively``() =
        let source =
            "module Main;\n"
            + "enum Color { Red, Green, Blue }\n"
            + "union Maybe { None, Some(i32) }\n"
            + "union Nested { Missing, Present(Maybe) }\n"
            + "struct Cell { Maybe Value; bool Active; }\n"
            + "func ColorValue(Color color): i32 {\n"
            + "  return match color { .Red => 1, .Green => 2, .Blue => 3, };\n"
            + "}\n"
            + "func Value(Maybe input): i32 {\n"
            + "  return match input {\n"
            + "    .None => 0,\n"
            + "    .Some(value) if value > 40 => value,\n"
            + "    .Some(_) => 1,\n"
            + "  };\n"
            + "}\n"
            + "func Make(): Maybe { return Maybe.Some(42); }\n"
            + "func Direct(): i32 {\n"
            + "  return match Make() { .None => 0, .Some(value) => value, };\n"
            + "}\n"
            + "func NestedValue(Nested input): i32 {\n"
            + "  return match input {\n"
            + "    .Missing => 0,\n"
            + "    .Present(candidate) if candidate is .Some(value) => value,\n"
            + "    .Present(_) => 0,\n"
            + "  };\n"
            + "}\n"
            + "func NestedPattern(Nested input): i32 {\n"
            + "  return match input {\n"
            + "    .Missing => 0,\n"
            + "    .Present(.Some(value)) => value,\n"
            + "    .Present(_) => 0,\n"
            + "  };\n"
            + "}\n"
            + "func Exact(Maybe input): i32 {\n"
            + "  let exact = input is .Some(42);\n"
            + "  if exact { return 42; }\n"
            + "  return 0;\n"
            + "}\n"
            + "func Range(Maybe input): i32 {\n"
            + "  if input is .Some(40..=50) { return 42; }\n"
            + "  return 0;\n"
            + "}\n"
            + "func Unbox(Cell box): i32 {\n"
            + "  return match box {\n"
            + "    Cell { Value: .Some(value), Active: true } => value,\n"
            + "    Cell { .. } => 0,\n"
            + "  };\n"
            + "}\n"
            + "func UnboxIs(Cell box): i32 {\n"
            + "  if box is Cell { Value: .Some(value), Active: true } { return value; }\n"
            + "  return 0;\n"
            + "}\n"
            + "export func Main(): i32 {\n"
            + "  let input = Maybe.Some(Direct());\n"
            + "  let nested = Nested.Present(input);\n"
            + "  let box = Cell { Value: input, Active: true };\n"
            + "  if input is .Some(inner) {\n"
            + "    return Value(input) + inner - 42 + ColorValue(Color.Red) - 1 + NestedValue(nested) - 42 + NestedPattern(nested) - 42 + Exact(input) - 42 + Range(input) - 42 + Unbox(box) - 42 + UnboxIs(box) - 42;\n"
            + "  }\n"
            + "  return 0;\n"
            + "}\n"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains("match", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)

        let llvm = Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Equal(1, llvm.Split("call %buk_type_", StringSplitOptions.None).Length - 1)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic union application reaches native execution``() =
        let source =
            "module Main; union Maybe[T] { None, Some(T) } func Value(Maybe[i32] input): i32 { return match input { .None => 0, .Some(value) => value, }; } export func Main(): i32 { return Value(Maybe[i32].Some(42)); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``typed failure remains control while Result remains ordinary data``() =
        let source =
            "module Main;\n"
            + "union CheckError { Bad(i32) }\n"
            + "union Result[T,E] { Ok(T), Err(E) }\n"
            + "func Check(i32 value): i32 fails CheckError { if value < 0 { fail CheckError.Bad(2); } return value; }\n"
            + "func Propagate(): i32 fails CheckError { return Check(42); }\n"
            + "func CatchIt(): i32 { return Check(-1) catch { .Bad(code) => code + 40, }; }\n"
            + "func AttemptIt(): i32 fails CheckError { let stored: Result[i32,CheckError] = attempt Check(42); return try stored; }\n"
            + "func Data(): i32 { let stored: Result[i32,CheckError] = attempt Check(-1); return match stored { .Ok(value) => value, .Err(_) => 42, }; }\n"
            + "export func Main(): i32 { let propagated = Propagate() catch { .Bad(code) => code, }; let attempted = AttemptIt() catch { .Bad(code) => code, }; return propagated + CatchIt() + attempted + Data() - 126; }\n"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let hir = Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("catch", hir)
        Assert.Contains("attempt", hir)
        Assert.Contains("try", hir)
        let mir = Service.emitMir (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("invoke", mir)
        Assert.Contains("try-result", mir)
        let llvm = Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Contains("%buk_exit_", llvm)
        Assert.Contains("invoke_tag", llvm)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested capture try temporaries and fail expressions preserve control``() =
        let source =
            "module Main; "
            + "union E { Bad } union Result[T,E] { Ok(T), Err(E) } struct S { bool Flag; } union U { Flag(bool) } "
            + "func Inner(): i32 fails E { fail E.Bad; } "
            + "func Outer(i32 value): i32 fails E { return value; } "
            + "func Nested(): i32 { let result = attempt Outer(Inner() catch { .Bad => 42, }); return match result { .Ok(value) => value, .Err(_) => 0, }; } "
            + "func Make(change i32 count): Result[i32,E] { count = count + 1; return Result[i32,E].Ok(42); } "
            + "func Temporary(change i32 count): i32 fails E { return try Make(change count); } "
            + "func AssignFail(): i32 fails E { var value = 0; value = fail E.Bad; return value; } "
            + "func CatchFail(): i32 { return fail E.Bad catch { .Bad => 1, }; } "
            + "func Composite(): i32 { return (Inner() + 1) catch { .Bad => 1, }; } "
            + "func CatchTry(): i32 { let stored = Result[i32,E].Err(E.Bad); return (try stored) catch { .Bad => 1, }; } "
            + "func AttemptFail(): i32 { let stored = attempt (fail E.Bad); return match stored { .Ok(_) => 0, .Err(_) => 1, }; } "
            + "func CrossCatch(): bool { return (fail E.Bad) catch { .Bad => true, }; } "
            + "func AttemptContext(): i32 { let stored: Result[bool,E] = attempt (fail E.Bad); return match stored { .Ok(_) => 0, .Err(_) => 1, }; } "
            + "func CrossAssign(): i32 fails E { var flag = false; flag = fail E.Bad; return 0; } "
            + "func CatchDiverges(): i32 fails E { return (fail E.Bad) catch { .Bad => fail E.Bad, }; } "
            + "func ProductFail(): S fails E { return S { Flag: fail E.Bad }; } "
            + "func SumFail(): U fails E { return U.Flag(fail E.Bad); } "
            + "func InferredCatch(): i32 { let flag = (fail E.Bad) catch { .Bad => true, }; if flag { return 1; } return 0; } "
            + "func AssignNestedFail(): i32 fails E { var value = 0; value = (fail E.Bad) + 1; return value; } "
            + "func ConditionFail(): i32 fails E { if (fail E.Bad) == 0 { return 0; } return 0; } "
            + "export func Main(): i32 { var count = 0; let temporary = Temporary(change count) catch { .Bad => 0, }; let assigned = attempt AssignFail(); let failure = match assigned { .Ok(_) => 0, .Err(_) => 1, }; let nestedAssigned = attempt AssignNestedFail(); let nestedFailure = match nestedAssigned { .Ok(_) => 0, .Err(_) => 1, }; let condition = attempt ConditionFail(); let conditionFailure = match condition { .Ok(_) => 0, .Err(_) => 1, }; let crossAssigned = attempt CrossAssign(); let crossFailure = match crossAssigned { .Ok(_) => 0, .Err(_) => 1, }; let diverged = attempt CatchDiverges(); let divergedFailure = match diverged { .Ok(_) => 0, .Err(_) => 1, }; let product: Result[S,E] = attempt ProductFail(); let productFailure = match product { .Ok(_) => 0, .Err(_) => 1, }; let sum: Result[U,E] = attempt SumFail(); let sumFailure = match sum { .Ok(_) => 0, .Err(_) => 1, }; var cross = 0; if CrossCatch() { cross = 1; } return Nested() + temporary + count + failure + CatchFail() + Composite() + CatchTry() + AttemptFail() + nestedFailure + conditionFailure + AttemptContext() + crossFailure + divergedFailure + productFailure + sumFailure + InferredCatch() + cross - 57; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``typed failure selects one direct nominal From edge``() =
        let source =
            "module Main; "
            + "union Low { Bad(i32) } union High { Low(Low) } union Result[T,E] { Ok(T), Err(E) } "
            + "interface From[S] { func From(S value): Self; } "
            + "conform High to From[Low] { func From(Low value): High { return High.Low(value); } } "
            + "func LowCall(): i32 fails Low { fail Low.Bad(42); } "
            + "func HighCall(): i32 fails High { return LowCall(); } "
            + "func NativeCatch(): i32 fails High { return LowCall() catch { .Bad(code) => code, }; } "
            + "func TryConvert(): i32 fails High { let stored: Result[i32,Low] = attempt LowCall(); return try stored; } "
            + "export func Main(): i32 { let converted = HighCall() catch { .Low(_) => 42, }; let native = NativeCatch() catch { .Low(_) => 0, }; let tried = TryConvert() catch { .Low(_) => 42, }; return converted + native + tried - 84; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``panic propagates to startup while trap remains fatal``() =
        let build source =
            let root = Helpers.tempSourcePackage source

            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let panic =
            build
                "module Main; func Deep(): i32 { panic; } func Middle(): i32 { return Deep() + 1; } export func Main(): i32 { return Middle(); }"

        Assert.Equal(101, Helpers.run panic.ExecutablePath)

        let distinct =
            build
                "module Main; union E { Bad } func Both(): i32 fails E { panic; } export func Main(): i32 { return Both() catch { .Bad => 42, }; }"

        Assert.Equal(101, Helpers.run distinct.ExecutablePath)

        let interfacePanic =
            build
                "module Main; interface Value { func Get(Self value): i32; } struct Cell { i32 Item; } conform Cell to Value { func Get(Cell value): i32 { panic; } } func Use[T](T value): i32 requires T: Value { return T.Get(value); } export func Main(): i32 { return Use[Cell](Cell { Item: 0 }); }"

        Assert.Equal(101, Helpers.run interfacePanic.ExecutablePath)

        let mixedInterface =
            "module Main; interface Value { func Get(Self value): i32; } struct Safe { i32 Item; } struct Boom { i32 Item; } conform Safe to Value { func Get(Safe value): i32 { return value.Item; } } conform Boom to Value { func Get(Boom value): i32 { panic; } } func Use[T](T value): i32 requires T: Value { return T.Get(value); } "

        let safe =
            build (
                mixedInterface
                + "export func Main(): i32 { return Use[Safe](Safe { Item: 42 }); }"
            )

        Assert.Equal(42, Helpers.run safe.ExecutablePath)

        let boom =
            build (
                mixedInterface
                + "export func Main(): i32 { return Use[Boom](Boom { Item: 0 }); }"
            )

        Assert.Equal(101, Helpers.run boom.ExecutablePath)

        let conversionPanic =
            build
                "module Main; union Low { Bad } union High { Low(Low) } interface From[S] { func From(S value): Self; } conform High to From[Low] { func From(Low value): High { panic; } } func LowCall(): i32 fails Low { fail Low.Bad; } func HighCall(): i32 fails High { return LowCall(); } export func Main(): i32 { return HighCall() catch { .Low(_) => 42, }; }"

        Assert.Equal(101, Helpers.run conversionPanic.ExecutablePath)

        let trap =
            build
                "module Main; func Deep(): i32 { trap; } func Middle(): i32 { return Deep() + 1; } export func Main(): i32 { return Middle(); }"

        let trapExit = Helpers.run trap.ExecutablePath
        Assert.NotEqual(42, trapExit)
        Assert.NotEqual(101, trapExit)

        let contextual =
            build
                "module Main; func Match(bool value): i32 { return match value { true => panic, false => 42, }; } func TrapMatch(bool value): bool { return match value { true => trap, false => true, }; } func Equality(): i32 { let value = panic == true; return 0; } func Negate(): i32 { let value = -panic; return 0; } export func Main(): i32 { let ignored = TrapMatch(false); return Match(false); }"

        Assert.Equal(42, Helpers.run contextual.ExecutablePath)

        let takeFailure =
            build
                "module Main; union E { Bad(i32) } func Consume(take i32 value): i32 { return value; } func F(): i32 fails E { let resource = 42; let comparison = (fail E.Bad(Consume(take resource))) == true; return 0; } export func Main(): i32 { return F() catch { .Bad(code) => code, }; }"

        Assert.Equal(42, Helpers.run takeFailure.ExecutablePath)

        let root =
            Helpers.tempSourcePackage
                "module Main; func Deep(): i32 { panic; } export func Main(): i32 { return Deep(); }"

        Assert.Contains("panic", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)
        Assert.Contains("panic bb", Service.emitMir (Path.Combine(root, "buk.toml")) |> Helpers.get)
        Assert.Contains("main_tag", Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Box create binds through explicit System storage``() =
        let source =
            "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("call ptr @HeapAlloc", artifact.LlvmText)
        Assert.Contains("call i32 @HeapFree", artifact.LlvmText)
        Assert.Contains("storage_is_balanced", artifact.LlvmText)

        let ready = Helpers.codegenReadySource source

        let reclaims =
            (Pipeline.value ready).Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStorageReclaim(local, typeId) -> Some(local, typeId)
                | _ -> None)

        Assert.Single reclaims |> ignore

        let plan = Abi.plan Helpers.target ready |> Helpers.get
        Assert.Single plan.Layout.StorageOwners |> ignore
        Assert.Equal("kernel32.lib", plan.Layout.SystemAllocator.Library)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``in: Allocator resolves explicit and lexical destinations``() =
        let source =
            "module Main; func Allocate(i32 value, in: Allocator storage): i32 { return value; } func Explicit(in: Allocator storage): i32 { return Allocate(40, in: storage); } func Lexical(in: Allocator storage): i32 { return Allocate(41); } func Auxiliary(Allocator scratch, in: Allocator storage): i32 { return Allocate(42, in: scratch); } func Leading(in: Allocator storage, i32 value): i32 { return value; } func Into(change i32 output): i32 { output = output + 1; return output; } export func Main(in: Allocator system): i32 { var output = 40; let written = Into(into: change output); return Explicit(in: system) + Lexical() + Auxiliary(system) + Leading(42) + written - 164; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("%buk_captured_allocator = type { i64, i64 }", artifact.LlvmText)

        let allocatorLayout =
            source
            |> Helpers.codegenReadySource
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Layout.CapturedCapabilities
            |> List.exactlyOne

        Assert.Equal(16, allocatorLayout.Size)
        Assert.Equal(8, allocatorLayout.Alignment)

        let ordered =
            Helpers.tempSourcePackage
                "module Main; func Next(change i32 counter): i32 { counter = counter + 1; return counter; } func Pair(i32 first, i32 second): i32 { return first * 10 + second; } export func Main(): i32 { var counter = 0; return Pair(second: Next(change counter), first: Next(change counter)) + 21; }"

        let orderedArtifact =
            Service.build (Path.Combine(ordered, "buk.toml")) (Path.Combine(ordered, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run orderedArtifact.ExecutablePath)

        let interfaceRouting =
            Helpers.tempSourcePackage
                "module Main; interface Factory { func Make(Self value, in: Allocator storage): i32; } struct Cell { i32 Value; } conform Cell to Factory { func Make(Cell value, in: Allocator storage): i32 { return value.Value; } } func Explicit[T](T value, in: Allocator storage): i32 requires T: Factory { return T.Make(value, in: storage); } func Lexical[T](T value, in: Allocator storage): i32 requires T: Factory { return T.Make(value); } export func Main(in: Allocator system): i32 { let cell = Cell { Value: 21 }; return Explicit[Cell](cell, in: system) + Lexical[Cell](cell); }"

        let interfaceArtifact =
            Service.build (Path.Combine(interfaceRouting, "buk.toml")) (Path.Combine(interfaceRouting, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run interfaceArtifact.ExecutablePath)

        let consumedCandidate =
            Helpers.tempSourcePackage
                "module Main; func Route[T](take T consumed, using T storage): T { return storage; } func Pick[T](using T first, using T second): T { return Route[T](take first); } export func Main(): i32 { return Pick[i32](first: 0, second: 42); }"

        let candidateArtifact =
            Service.build (Path.Combine(consumedCandidate, "buk.toml")) (Path.Combine(consumedCandidate, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run candidateArtifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; func Allocate(in: Allocator storage): i32 { return 42; } export func Main(): i32 { return Allocate(); }")>]
    [<InlineData("module Main; func Allocate(in: Allocator storage): i32 { return 42; } func Auxiliary(Allocator scratch): i32 { return Allocate(); } export func Main(in: Allocator storage): i32 { return Auxiliary(storage); }")>]
    [<InlineData("module Main; func Allocate(in: Allocator storage): i32 { return 42; } func Ambiguous(in: Allocator first, in: Allocator second): i32 { return Allocate(); } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Allocate(i32 value, in: Allocator storage): i32 { return value; } export func Main(in: Allocator storage): i32 { return Allocate(in: storage, 42); }")>]
    [<InlineData("module Main; func Consume(take i32 first, i32 second): i32 { return first + second; } export func Main(): i32 { let value = 21; return Consume(first: take value, second: value); }")>]
    [<InlineData("module Main; func Route[T](take T consumed, using T storage): T { return storage; } func AllRetired[T](using T only): T { return Route[T](take only); } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Factory { func Make(Self value, in: Allocator storage): i32; } struct Cell { } conform Cell to Factory { func Make(Cell value, Allocator storage): i32 { return 42; } } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Allocator { i32 Id; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Box { i32 Id; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct AllocError { i32 Id; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Allocator { func Get(Self value): i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Consume(take Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Consume(storage); }")>]
    [<InlineData("module Main; func Inspect(using Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(); }")>]
    [<InlineData("module Main; func Inspect(in: Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(storage); }")>]
    [<InlineData("module Main; func Inspect(in: Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(value: storage); }")>]
    [<InlineData("module Main; func Inspect(using i32 value): i32 { return value; } export func Main(): i32 { return Inspect(42); }")>]
    [<InlineData("module Main; func Use(in: Allocator value): i32 { return 42; } export func Main(in: Allocator storage): i32 { let duplicate = storage; return Use(in: storage) + Use(in: duplicate) - 42; }")>]
    [<InlineData("module Main; func Identity[T](T value): T { return value; } export func Main(in: Allocator storage): i32 { let duplicate = Identity[Allocator](storage); return 42; }")>]
    [<InlineData("module Main; struct Holder { Allocator Storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; struct Holder { Box[i32] Storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { let box = Box[Allocator].Create(storage); return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Observe(Box[i32] box): i32 { return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Replace(change Box[i32] box): i32 { return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Identity[T](T value): T { return value; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); let duplicate = Identity[Box[i32]](box); return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Echo(take Box[i32] box): Box[i32] { return match true { true => box, false => box, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Fail(take Box[i32] box): i32 fails Box[i32] { fail box; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Fail(Self value): i32 fails Box[i32]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Observe(Self value, Box[i32] box): i32; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { return match box { _ => 42, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { let matched = box is _; return 42; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { if box is _ { return 42; } return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(take Box[i32] box): i32 { return match true { true if box is _ => 42, _ => 0, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { if true { let box = Box[i32].Create(42); } return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { loop { let box = Box[i32].Create(42); break; } return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 fails AllocError { Box[i32].Create(42); return 42; } export func Main(in: Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; func Return(in: Allocator storage): Allocator { return storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; func Fail(in: Allocator storage): i32 fails Allocator { fail storage; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface From[S] { func From(using S value): Self; } struct E { } conform E to From[Allocator] { func From(in: Allocator value): E { return E { }; } } export func Main(): i32 { return 42; }")>]
    member _.``using selection has no local fallback or ambiguity``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union A { Value } union B { Value } func F(): i32 fails A { fail A.Value; } func G(): i32 fails B { return F(); } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; union E { Value } func F(): i32 fails E { fail E.Value; } export func Main(): i32 { return F(); }")>]
    [<InlineData("module Main; union E { Value } export func Main(): i32 { return attempt 42; }")>]
    [<InlineData("module Main; union E { Bad } union Result { Ok(i32), Err(E) } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { let value = attempt F(); return 0; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E), Other } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { let value = attempt F(); return 0; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,E] { Ok(i32), Err(E) } func F(): bool fails E { fail E.Bad; } export func Main(): i32 { let value: Result[bool,E] = attempt F(); return 0; }")>]
    [<InlineData("module Main; union A { Value } union B { A(A) } union C { B(B) } interface From[S] { func From(S value): Self; } conform B to From[A] { func From(A value): B { return B.A(value); } } conform C to From[B] { func From(B value): C { return C.B(value); } } func F(): i32 fails A { fail A.Value; } func G(): i32 fails C { return F(); } export func Main(): i32 { return 0; }")>]
    member _.``invalid typed failure boundaries fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``failing constrained interface calls propagate and capture``() =
        let source =
            "module Main; union E { Bad } interface Fallible { func Get(Self value): i32 fails E; } interface QuietFallible { func Get(Self value): i32 fails E; } struct Safe { i32 Value; } struct Boom { i32 Value; } struct Quiet { i32 Value; } conform Safe to Fallible { func Get(Safe value): i32 fails E { fail E.Bad; } } conform Boom to Fallible { func Get(Boom value): i32 fails E { if value.Value == 0 { panic; } fail E.Bad; } } conform Quiet to QuietFallible { func Get(Quiet value): i32 fails E { fail E.Bad; } } func Propagate[T](T value): i32 fails E requires T: QuietFallible { return T.Get(value); } func Capture[T](T value): i32 requires T: Fallible { return T.Get(value) catch { .Bad => 21, }; } export func Main(): i32 { let propagated = Propagate[Quiet](Quiet { Value: 1 }) catch { .Bad => 0, }; return propagated + Capture[Safe](Safe { Value: 1 }) + Capture[Boom](Boom { Value: 1 }); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let instantiated = generic |> Pipeline.instantiate |> Helpers.get
        let specialized = instantiated |> Pipeline.specialize |> Helpers.get
        specialized |> Pipeline.primitive |> Helpers.get |> ignore

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MIR rejects a failing interface slot forged as a value call``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; union E { Bad } interface Mixed { func Read(Self value): i32; func Get(Self value): i32 fails E; } struct Cell { i32 Value; } conform Cell to Mixed { func Read(Cell value): i32 { return value.Value; } func Get(Cell value): i32 fails E { fail E.Bad; } } func Use[T](T value): i32 requires T: Mixed { return T.Read(value); } export func Main(): i32 { return Use[Cell](Cell { Value: 42 }); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forge (body: UncheckedMir) =
            let failingSlot =
                body.Interfaces
                |> List.collect _.Methods
                |> List.find (fun method' -> method'.FailureType.IsSome)
                |> _.FunctionId

            let forgeValue (value: MirValue) =
                match value.Kind with
                | MirInterfaceCall(subject, interfaceId, _, arguments) ->
                    { value with
                        Kind = MirInterfaceCall(subject, interfaceId, failingSlot, arguments) }
                | _ -> value

            let forgeFunction function' =
                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            { block with
                                Instructions =
                                    block.Instructions
                                    |> List.map (function
                                        | MirStoreLocal(local, value) -> MirStoreLocal(local, forgeValue value)
                                        | MirEvaluate value -> MirEvaluate(forgeValue value)
                                        | instruction -> instruction)
                                Terminator =
                                    block.Terminator
                                    |> Option.map (function
                                        | MirReturn value -> MirReturn(forgeValue value)
                                        | terminator -> terminator) }) }

            { body with
                Functions = body.Functions |> List.map forgeFunction
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function = forgeFunction template.Function }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge generic with
        | Error problem -> Assert.Contains("MIR031", problem)
        | Ok _ -> failwith "forged failing interface value call reached specialization"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic function applications instantiate distinct bodies``() =
        let source =
            "module Main; func Identity[T](T value): T { return value; } func Through[T](T value): T { return Identity[T](value); } export func Main(): i32 { let flag = Through[bool](true); if flag { return Through[i32](42); } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic function substitutes product identities``() =
        let source =
            "module Main; struct Crate[T] { T Value; } func Unbox[T](Crate[T] box): T { return box.Value; } export func Main(): i32 { return Unbox[i32](Crate[i32] { Value: 42 }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested generic call arguments discover every application``() =
        let source =
            "module Main; func Identity[T](T value): T { return value; } func Outer[T](T value): T { return value; } func Compose[T](T value): T { return Outer[T](Identity[T](value)); } export func Main(): i32 { return Compose[i32](42); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``principal generic calls infer arguments receiver and expected result``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Holder { i32 Value; func Keep[T](self, T value): T { return value; } } func Identity[T](T value): T { return value; } func Empty[T](): Option[T] { return Option[T].None; } func Convert[S,T](S value): Option[T] { value; return Option[T].None; } export func Main(): i32 { let direct = Identity(40); let empty: Option[i32] = Empty(); let converted: Option[bool] = Convert(42); empty; converted; let holder = Holder { Value: 0 }; return direct + holder.Keep(2); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``partial generic calls combine positional labeled and inferred arguments``() =
        let source =
            "module Main; func Pick[T,U](T value, U selected): T { selected; return value; } export func Main(): i32 { return Pick[i32](20, true) + Pick[U: bool](22, true); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``redundant explicit generic arguments have a proven omission fix``() =
        let context = Helpers.semanticContext ()

        let program =
            Helpers.parse
                "module Main; func Identity[T](T value): T { return value; } export func Main(): i32 { return Identity[i32](42); }"
            |> Binding.bindModule context
            |> Helpers.get

        let fix = program.CanonicalFixCandidates |> List.exactlyOne
        Assert.Equal("CAN004", fix.Id)
        Assert.Equal("", fix.Replacement)
        Assert.Contains(("proof", "principal-local-inference"), fix.Facts)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union Option[T] { None, Some(T) } func Empty[T](): Option[T] { return Option[T].None; } export func Main(): i32 { Empty(); return 0; }",
                 "SEM083")>]
    [<InlineData("module Main; func Identity[T](T value): T { return value; } export func Main(): i32 { let value: bool = Identity(42); value; return 0; }",
                 "SEM083")>]
    [<InlineData("module Main; interface Marker { } func Keep[T](T value): T requires T: Marker { return value; } export func Main(): i32 { return Keep(42); }",
                 "SEM095")>]
    [<InlineData("module Main; func Pick[T,U](T left, U right): T { right; return left; } export func Main(): i32 { return Pick[Missing: i32](42, true); }",
                 "SEM229")>]
    [<InlineData("module Main; func Pick[T,U](T left, U right): T { right; return left; } export func Main(): i32 { return Pick[T: i32, T: i32](42, true); }",
                 "SEM230")>]
    [<InlineData("module Main; func Pick[T,U](T left, U right): T { right; return left; } export func Main(): i32 { return Pick[U: bool, i32](42, true); }",
                 "SEM231")>]
    member _.``generic inference ambiguity conflicts constraints and labels fail deterministically``
        (source: string, expected: string)
        =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nominal conformance dispatches named static method``() =
        let source =
            "module Main; interface Valued { type Item = i32; const Default: i32 = 1; func Value(Self input): i32; } struct Cell { i32 Value; func Value(Cell input): i32 { return input.Value; } } conform Cell to Valued; func Read[T](T value): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read[Cell](Cell { Value: 42 }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit conformance binds associated items and adaptation body``() =
        let source =
            "module Main; interface Valued { type Item; const Default: i32; func Value(Self input): Self.Item; } struct Cell { i32 Value; } conform Cell to Valued { type Item = i32; const Default: i32 = 42; func Value(Cell input): i32 { return input.Value; } } func Keep[T](T value): T requires T: Valued { return value; } export func Main(): i32 { let cell = Keep[Cell](Cell { Value: 42 }); return cell.Value; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``look change and take execute with their frozen authority``() =
        let source =
            "module Main; func Bump(change i32 value): i32 { value = value + 1; return value; } func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 41; let changed = Bump(change value); let consumed = Consume(take value); return changed + consumed - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``bare Copy take stays live and assignment reinitializes explicit take``() =
        let source =
            "module Main; func Consume(take i32 value): i32 { return value; } func BeforeChange(i32 copy, change i32 value): i32 { value = value + 2; return copy; } export func Main(): i32 { var value = 20; let copy = Consume(value); let ordered = BeforeChange(value, change value); let moved = Consume(take value); value = 2; return copy + ordered + moved + value - 22; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership joins preserve only surviving control edges``() =
        let source =
            "module Main; enum Choice { A, B } func Consume(take i32 value): i32 { return value; } func Match(Choice choice): i32 { let value = 21; let selected = match choice { .A => Consume(take value), .B => Consume(take value), }; return selected + 21; } func Diverge(): i32 { let value = 42; if true { let consumed = Consume(take value); return consumed; } return value; } export func Main(): i32 { return Match(Choice.A) + Diverge() - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic static dispatch preserves Change authority``() =
        let source =
            "module Main; interface Bumpable { func Bump(change Self value): i32; } struct Cell { i32 Value; func Bump(change Cell value): i32 { value = Cell { Value: value.Value + 1 }; return value.Value; } } conform Cell to Bumpable; func Apply[T](change T value): i32 requires T: Bumpable { return T.Bump(change value); } export func Main(): i32 { var cell = Cell { Value: 41 }; let changed = Apply[Cell](change cell); return changed + cell.Value - 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(value); }",
                 "SEM119")>]
    [<InlineData("module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { let value = 42; return Edit(change value); }",
                 "SEM122")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return value; }",
                 "SEM117")>]
    [<InlineData("module Main; func Consume[T](take T value): T { return value; } func Forward[T](T value): T { return Consume[T](value); } export func Main(): i32 { return 42; }",
                 "SEM120")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; if true { let consumed = Consume(take value); } return value; }",
                 "SEM117")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; while true { let consumed = Consume(take value); } return 0; }",
                 "SEM123")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 42; loop { let consumed = Consume(take value); break; value = 42; } return value; }",
                 "SEM123")>]
    [<InlineData("module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var value = 42; let consumed = Consume(take value); while false { value = 42; } return value; }",
                 "SEM117")>]
    [<InlineData("module Main; struct Cell { i32 Value; } func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let cell = Cell { Value: 42 }; return Consume(cell.Value); }",
                 "SEM124")>]
    [<InlineData("module Main; func Both(change i32 left, change i32 right): i32 { return left + right; } export func Main(): i32 { var value = 21; return Both(change value, change value); }",
                 "SEM125")>]
    [<InlineData("module Main; func Ordered(change i32 left, i32 right): i32 { return left + right; } export func Main(): i32 { var value = 21; return Ordered(change value, value); }",
                 "SEM125")>]
    [<InlineData("module Main; struct Owner[T] { T Value; } func Both[T](change Owner[T] owner, T value): T { return value; } func Forward[T](change Owner[T] owner): T { return Both[T](change owner, owner.Value); } export func Main(): i32 { return 42; }",
                 "SEM125")>]
    [<InlineData("module Main; struct Owner[T] { T Value; i32 Count; } func Use[T](T first, i32 second, change Owner[T] third): i32 { return second; } func Forward[T](change Owner[T] owner): i32 { return Use[T](owner.Value, owner.Count, change owner); } export func Main(): i32 { return 42; }",
                 "SEM125")>]
    member _.``invalid ownership authority fails closed``(source: string, expected: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; interface Valued { func Value(Self input): i32 { return 1; } } export func Main(): i32 { return 0; }",
                 "SEM109")>]
    [<InlineData("module Main; interface Convert[T] { } export func Main(): i32 { return 0; }", "SEM108")>]
    [<InlineData("module Main; interface Factory { func Make[T](T value): T; } export func Main(): i32 { return 0; }",
                 "SEM110")>]
    [<InlineData("module Main; interface Marker { } struct Cell[T] { T Value; } conform[T] Cell[T] to Marker; export func Main(): i32 { return 0; }",
                 "SEM111")>]
    [<InlineData("module Main; interface A { } interface B { } struct Cell { } conform Cell to A requires Cell: B; export func Main(): i32 { return 0; }",
                 "SEM113")>]
    [<InlineData("module Main; interface A { func Value(Self input): i32 requires Self: A; } export func Main(): i32 { return 0; }",
                 "SEM116")>]
    [<InlineData("module Main; interface Valued { type Item; func Value(Self input): Self.Item; } struct Cell { i32 Value; } conform Cell to Valued { type Item = i32; func Value(Cell input): i32 { return input.Value; } } func Read[T](T value): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return 0; }",
                 "SEM105")>]
    [<InlineData("module Main; interface Fallible { type Error; func Get(Self input): i32 fails Self.Error; } func Read[T](T value): i32 requires T: Fallible { return T.Get(value) catch { _ => 0, }; } export func Main(): i32 { return 0; }",
                 "SEM105")>]
    [<InlineData("module Main; union E { Bad } interface Fallible[F] { func Get(Self input): i32 fails F; } func Read[T](T value): i32 requires T: Fallible[E] { return T.Get(value) catch { _ => 0, }; } export func Main(): i32 { return 0; }",
                 "SEM108")>]
    member _.``unimplemented interface variants fail closed``(source: string, expected: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            Assert.True(
                diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = expected),
                $"expected {expected}, got {diagnostics |> List.map _.Id}"
            )
        | result -> failwithf "expected %s diagnostic, got %A" expected result

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(true); return 0; }")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(); return 0; }")>]
    [<InlineData("module Main; enum Bad { Value(i32) } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; flags enum Access { Read, Write } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; enum Color { Red, Blue } export func Main(): i32 { return match Color.Red { .Red => 1, }; }")>]
    [<InlineData("module Main; enum Color { Red, Blue } export func Main(): i32 { return match Color.Red { .Red => 1, .Red => 2, .Blue => 3, }; }")>]
    [<InlineData("module Main; export func Main(): i32 { return match true { true => 1, true if false => 2, false => 3, }; }")>]
    [<InlineData("module Main; export func Main(): i32 { return match 1 { 2..2 => 1, _ => 0, }; }")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(1); if value is .Some(inner) { let copy = inner; } return inner; }")>]
    [<InlineData("module Main; interface Marker { } struct Cell { i32 Value; } func Keep[T](T value): T requires T: Marker { return value; } export func Main(): i32 { let cell = Keep[Cell](Cell { Value: 42 }); return cell.Value; }")>]
    [<InlineData("module Main; interface Valued { func Value(Self input): i32; } struct Cell { func Value(Cell input): bool { return true; } } conform Cell to Valued; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface HasItem { type Item; } struct Cell { i32 Value; } conform Cell to HasItem; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface Marker { } struct Cell { i32 Value; } conform Cell to Marker; conform Cell to Marker; export func Main(): i32 { return 0; }")>]
    member _.``invalid sum construction and matches fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

type MustDropUseTests() =
    let source consume =
        $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Make(): Resource {{ return Resource {{ Value: 42 }}; }} export func Main(): i32 {{ use resource = Make(); {consume} return 42; }}"

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``attributes receivers use and omitted Unit result parse canonically``() =
        let tree = Helpers.parse (source "")
        Assert.Empty tree.Diagnostics
        let resource = tree.Types |> List.exactlyOne
        Assert.Equal("must_drop", resource.Attributes.Head.Text)
        Assert.Equal(Some Take, resource.Methods.Head.Receiver)
        Assert.True(resource.Methods.Head.ReturnType.IsNone)

        match
            tree.Functions
            |> List.find (fun function' -> function'.Name.Value.Text = "Main")
            |> _.Body.Head
        with
        | UseStatement(Some name, _, _) -> Assert.Equal("resource", name.Text)
        | statement -> failwithf "unexpected use syntax: %A" statement

        Assert.Contains(
            (Helpers.parse "module Main; struct R { func Bad(self i32 value) { return; } }").Diagnostics,
            fun diagnostic -> diagnostic.Id = "SYN173"
        )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("")>]
    [<InlineData("resource.Close();")>]
    member _.``Unit cleanup and consuming disarm lower natively``(consume: string) =
        let root = Helpers.tempSourcePackage (source consume)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic cleanup specializes for two owners natively``() =
        let source =
            "module Main; func Ignore[T](T value) { return; } @must_drop struct Resource[T] { T Value; @cleanup func Close(take self) { Ignore[T](self.Value); return; } } export func Main(): i32 { { use first = Resource[i32] { Value: 1 }; } { use second = Resource[bool] { Value: true }; } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``HIR and MIR authenticate exact generic cleanup specialization``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; @must_drop struct Resource[T] { T Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { { use first = Resource[i32] { Value: 1 }; } { use second = Resource[bool] { Value: true }; } return 42; }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let uses =
            hir.Bodies
            |> List.collect _.Statements
            |> List.collect (function
                | HirBlock(body, _) -> body
                | statement -> [ statement ])
            |> List.choose (function
                | HirUse(_, _, target, value, _) -> Some(target, value.Type)
                | _ -> None)

        let firstTarget, firstType = uses[0]
        let secondTarget, _ = uses[1]
        Assert.NotEqual(firstTarget, secondTarget)

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirBlock([ HirUse(cleanup, local, target, value, origin) ], blockOrigin) when
                                        target = firstTarget && value.Type = firstType
                                        ->
                                        HirBlock([ HirUse(cleanup, local, secondTarget, value, origin) ], blockOrigin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirRegisterCleanup(cleanup, MirStaticCleanup(local, typeId, target)) when
                                                    target = firstTarget
                                                    ->
                                                    MirRegisterCleanup(
                                                        cleanup,
                                                        MirStaticCleanup(local, typeId, secondTarget)
                                                    )
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic defer thunk follows its enclosing application``() =
        let source =
            "module Main; func Identity[T](T input): T { return input; } func Deferred[T](T input): T { var output = input; defer { output = Identity[T](input); } return output; } export func Main(): i32 { let number = Deferred[i32](42); let flag = Deferred[bool](true); if flag { return number; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer preserves its internal use cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Make(): Resource { return Resource { Value: 1 }; } export func Main(): i32 { defer { use inner = Make(); inner.Close(); } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop return transfer survives other active cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Make(): Resource { use value = Resource { Value: 42 }; var marker = 0; defer { marker = 1; } return take value; } export func Main(): i32 { use value = Make(); let result = value.Value; return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop return and aggregate carriers rearm cleanup natively``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } @must_drop struct Pair { Resource Item; @cleanup func Close(take self) { return; } } @must_drop union Choice { Item(Resource), @cleanup func Close(take self) { return; } } func Make(): Resource { use value = Resource { Value: 1 }; return take value; } func MakePair(): Pair { use value = Make(); return Pair { Item: take value }; } func MakeChoice(): Choice { use value = Make(); return Choice.Item(take value); } export func Main(): i32 { { use pair = MakePair(); } { use choice = MakeChoice(); } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``deferred Take consumes its still-readable use owner at cleanup``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { use resource = Resource { Value: 42 }; defer { resource.Close(); } let result = resource.Value; return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``mutable owner can be reinitialized after deferred Take``() =
        let source =
            "module Main; @move_only struct Token { i32 Value; } func Consume(take Token value) { return; } export func Main(): i32 { var token = Token { Value: 1 }; { defer { Consume(take token); } } token = Token { Value: 42 }; let result = token.Value; Consume(take token); return result; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``fallible Take discharged and committed dispositions execute natively``() =
        let source =
            "module Main; union E { Bad } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Commit(take Resource value) { value.Close(); return; } func DischargeOnFailure(take Resource value): i32 fails E { value.Close(); fail E.Bad; } func CommitThenFail(take Resource value): i32 fails E { Commit(take value); fail E.Bad; } export func Main(): i32 { use first = Resource { Value: 1 }; let a = DischargeOnFailure(take first) catch { .Bad => 20, }; use second = Resource { Value: 2 }; let b = CommitThenFail(take second) catch { .Bad => 22, }; return a + b; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Rejected failure payload returns fallible Take owner``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union E { Bad } struct Rejected[T,F] { T Value; F Error; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Reject(take Resource value): i32 fails Rejected[Resource,E] { fail Rejected[Resource,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { return 42; }"

        let bound =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let reject =
            bound.Module.Functions |> List.find (fun function' -> function'.Name = "Reject")

        Assert.Equal<(int * TakeFailureDisposition list) list>([ 0, [ Returned ] ], reject.TakeFailureDispositions)

        let hir = bound |> Hir.lower
        let verified = Hir.verify builtins hir |> Helpers.get
        verified |> Pipeline.lower builtins |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take R value): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } func Bad[T](take T value): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } func Drop[T](take T value) { return; } func Bad[T](take T value): i32 fails E { if true { fail E.Bad; } Drop[T](take value); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take R value): i32 fails E { if true { fail E.Bad; } value.Close(); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Bad(take R value): i32 fails E { let n = Maybe(); value.Close(); return n; } export func Main(): i32 { return 42; }")>]
    member _.``fallible Take missing generic and late dispositions diagnose``(source: string) =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM174")
        | Ok _ -> failwith "fallible Take disposition was assumed"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Bad(take R value): i32 fails E { if true { value.Close(); } let n = Maybe(); return n; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(take R value, i32 code) { value.Close(); return; } func Bad(take R value): i32 fails E { Consume(take value, Maybe()); return 0; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(i32 code, take R value): i32 { value.Close(); return code; } func Bad(take R value): i32 { return Consume(Maybe(), take value) catch { .Bad => 42, }; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; union E { Bad } union Result[T,F] { Ok(T), Err(F) } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { fail E.Bad; } func Consume(i32 code, take R value): i32 { value.Close(); return code; } func Bad(take R value): i32 { let outcome = attempt Consume(Maybe(), take value); return 42; } export func Main(): i32 { return 42; }")>]
    member _.``conditional and argument-order failure cannot strand Take``(source: string) =
        match Helpers.bind source with
        | Error _ -> ()
        | Ok _ -> failwith "fallible edge stranded a taken owner"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``catch cannot discard a Rejected MustDrop carrier``() =
        let source =
            "module Main; union E { Bad } struct Rejected[T,F] { T Value; F Error; } @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Reject(take R value): i32 fails Rejected[R,E] { fail Rejected[R,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { use value = R { Value: 1 }; return Reject(take value) catch { _ => 42, }; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
        | Ok _ -> failwith "catch discarded a Rejected MustDrop carrier"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``attempt cannot hide a Rejected MustDrop carrier in Result``() =
        let source =
            "module Main; union E { Bad } union Result[T,F] { Ok(T), Err(F) } struct Rejected[T,F] { T Value; F Error; } @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Reject(take R value): i32 fails Rejected[R,E] { fail Rejected[R,E] { Value: take value, Error: E.Bad }; } export func Main(): i32 { use value = R { Value: 1 }; let outcome = attempt Reject(take value); return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM175")
        | Ok _ -> failwith "attempt hid a Rejected MustDrop carrier"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Returned disposition supports MoveOnly failure payload``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; @move_only struct R { i32 Value; } union E { Bad(R) } func Reject(take R value): i32 fails E { fail E.Bad(take value); } export func Main(): i32 { return 42; }"

        let bound =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let reject =
            bound.Module.Functions |> List.find (fun function' -> function'.Name = "Reject")

        Assert.Equal<(int * TakeFailureDisposition list) list>([ 0, [ Returned ] ], reject.TakeFailureDispositions)

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let instantiated =
            generic
            |> Pipeline.instantiate
            |> Result.mapError ((+) "instantiate: ")
            |> Helpers.get

        let specialized =
            instantiated
            |> Pipeline.specialize
            |> Result.mapError ((+) "specialize: ")
            |> Helpers.get

        let primitive =
            specialized
            |> Pipeline.primitive
            |> Result.mapError ((+) "primitive: ")
            |> Helpers.get

        primitive
        |> Pipeline.codegenReady
        |> Result.mapError ((+) "codegen: ")
        |> Helpers.get
        |> ignore

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``HIR and MIR authenticate fallible Take disposition summaries``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Finish(take R value): i32 fails E { value.Close(); fail E.Bad; } export func Main(): i32 { return 42; }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FailureType.IsSome then
                            { body with
                                TakeFailureDispositions = [ 0, [ Returned ] ] }
                        else
                            body) }

        Assert.Equal(Error "HIR049 invalid fallible Take disposition", Hir.verify builtins forgedHir)

        let semantic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FailureType.IsSome then
                            { function' with
                                TakeFailureDispositions = [ 0, [ Returned ] ] }
                        else
                            function') }

        Assert.Equal(
            Error "MIR057 invalid fallible Take disposition",
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMir semantic
        )

        let erased = Helpers.codegenReadySource source |> Pipeline.value

        let missingErasedDisposition =
            { erased with
                Functions =
                    erased.Functions
                    |> List.map (fun function' ->
                        if function'.FailureType.IsSome then
                            { function' with
                                TakeFailureDispositions = [] }
                        else
                            function') }

        Assert.Equal(
            Error "MIR057 invalid fallible Take disposition",
            Pipeline.tryAdmitUnchecked builtins missingErasedDisposition
        )

        let forgedErasedDisposition =
            { erased with
                Functions =
                    erased.Functions
                    |> List.map (fun function' ->
                        if function'.FailureType.IsSome then
                            { function' with
                                TakeFailureDispositions = [ 0, [ Returned ] ] }
                        else
                            function') }

        Assert.Equal(
            Error "MIR057 invalid fallible Take disposition",
            Pipeline.tryAdmitUnchecked builtins forgedErasedDisposition
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MIR checks each fallible Take failure branch``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; union E { Bad } @move_only struct R { i32 Value; } func Consume(take R value) { return; } func Finish(take R value, bool first): i32 fails E { if first { Consume(take value); fail E.Bad; } Consume(take value); fail E.Bad; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let consume =
            bound.Module.Functions
            |> List.find (fun function' -> function'.Name = "Consume")
            |> _.FunctionId

        let finish =
            bound.Module.Functions
            |> List.find (fun function' -> function'.Name = "Finish")
            |> _.FunctionId

        let semantic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let removeOneDisposition (body: UncheckedMir) =
            let mutable removed = false

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> finish then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        let instructions =
                                            block.Instructions
                                            |> List.choose (fun instruction ->
                                                match instruction with
                                                | MirEvaluate { Kind = MirCall(target, _) } when
                                                    not removed && target = consume
                                                    ->
                                                    removed <- true
                                                    None
                                                | _ -> Some instruction)

                                        if removed then
                                            { block with
                                                Instructions = instructions }
                                        else
                                            match block.Terminator with
                                            | Some(MirInvokeNoPanic(target, _, success)) when target = consume ->
                                                removed <- true

                                                { block with
                                                    Instructions = instructions
                                                    Terminator = Some(MirGoto success) }
                                            | Some(MirInvokePanic(target, _, success, _)) when target = consume ->
                                                removed <- true

                                                { block with
                                                    Instructions = instructions
                                                    Terminator = Some(MirGoto success) }
                                            | _ ->
                                                { block with
                                                    Instructions = instructions }) }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked removeOneDisposition semantic with
        | Error problem -> Assert.Equal("MIR057 fallible Take owner escapes failure", problem)
        | Ok _ -> failwith "one valid branch masked a missing fallible Take disposition"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``consuming condition disarms and panic-capable call preserves cleanup``() =
        let condition =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } func Consume(take self): bool { self.Close(); return true; } } export func Main(): i32 { use resource = Resource { Value: 1 }; if resource.Consume() { return 42; } return 0; }"

        let conditionRoot = Helpers.tempSourcePackage condition

        let conditionArtifact =
            Service.build (Path.Combine(conditionRoot, "buk.toml")) (Path.Combine(conditionRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run conditionArtifact.ExecutablePath)

        let acrossPanic =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Maybe(): i32 { if false { panic; } return 1; } export func Main(): i32 { use resource = Resource { Value: 1 }; return Maybe() + 41; }"

        let panicRoot = Helpers.tempSourcePackage acrossPanic

        let panicArtifact =
            Service.build (Path.Combine(panicRoot, "buk.toml")) (Path.Combine(panicRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run panicArtifact.ExecutablePath)

        let scalarFed =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { let n = 1; use resource = Resource { Value: n }; return n + 41; }"

        let scalarRoot = Helpers.tempSourcePackage scalarFed

        let scalarArtifact =
            Service.build (Path.Combine(scalarRoot, "buk.toml")) (Path.Combine(scalarRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run scalarArtifact.ExecutablePath)

        let terminalArm =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { use resource = Resource { Value: 1 }; if true { resource.Close(); return 42; } return 0; }"

        let terminalRoot = Helpers.tempSourcePackage terminalArm

        let terminalArtifact =
            Service.build (Path.Combine(terminalRoot, "buk.toml")) (Path.Combine(terminalRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run terminalArtifact.ExecutablePath)

        let branchLocal =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { if true { use resource = Resource { Value: 1 }; } return 42; }"

        let branchRoot = Helpers.tempSourcePackage branchLocal

        let branchArtifact =
            Service.build (Path.Combine(branchRoot, "buk.toml")) (Path.Combine(branchRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run branchArtifact.ExecutablePath)

        let capturedFail =
            "module Main; union E { Bad } @must_drop struct Resource { @cleanup func Close(take self) { return; } } func Recover(take Resource resource): i32 { let value = (fail E.Bad) catch { .Bad => 42, }; resource.Close(); return value; } export func Main(): i32 { return 42; }"

        Helpers.codegenReadySource capturedFail |> Pipeline.value |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; @unknown struct R { } export func Main(): i32 { return 42; }", "SEM156")>]
    [<InlineData("module Main; @must_drop @must_drop struct R { } export func Main(): i32 { return 42; }", "SEM157")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM163")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self): i32 { return 0; } } export func Main(): i32 { return 42; }",
                 "SEM163")>]
    [<InlineData("module Main; struct R { @cleanup func Close(take self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM162")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func A(take self) { return; } @cleanup func B(take self) { return; } } export func Main(): i32 { return 42; }",
                 "SEM160")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { panic; } } export func Main(): i32 { return 42; }",
                 "SEM168")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { trap; } } export func Main(): i32 { return 42; }",
                 "SEM168")>]
    [<InlineData("module Main; @must_drop struct R[T] { i32 Value; @cleanup func Close[U](take self) { return; } } export func Main(): i32 { use value = R[i32] { Value: 1 }; return 42; }",
                 "SEM163")>]
    [<InlineData("module Main; func Bad(take self) { return; } export func Main(): i32 { return 42; }", "SEM154")>]
    [<InlineData("module Main; struct R { i32 Value; } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM164")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; } export func Main(): i32 { use value = R { Value: 1 }; return 42; }",
                 "SEM165")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { use a = R { Value: 1 }; use b = a; return 42; }",
                 "SEM171")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Escape(): R { use a = R { Value: 1 }; return a; } export func Main(): i32 { return 42; }",
                 "SEM120")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Leak(take R value) { panic; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Leak(take R value, bool stop) { return match stop { true => panic, false => value.Close(), }; } export func Main(): i32 { return 42; }",
                 "SEM170")>]
    [<InlineData("module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Maybe(): i32 fails E { return 1; } func Consume(take R value): i32 { value.Close(); return 1; } func Leak(take R value): i32 { return Maybe() catch { .Bad => Consume(take value), }; } export func Main(): i32 { return 42; }",
                 "SEM169")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } @must_drop struct Pair { R Item; i32 Code; @cleanup func Close(take self) { return; } } func Maybe(): i32 { return 1; } func Bad(): Pair { use value = R { Value: 1 }; return Pair { Item: take value, Code: Maybe() }; } export func Main(): i32 { return 42; }",
                 "SEM173")>]
    [<InlineData("module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } @must_drop struct Pair { R Item; i32 Code; @cleanup func Close(take self) { return; } } func Make(): R { return R { Value: 1 }; } func Maybe(): i32 { return 1; } func Bad(): Pair { return Pair { Item: Make(), Code: Maybe() }; } export func Main(): i32 { return 42; }",
                 "SEM173")>]
    member _.``MustDrop and cleanup contracts fail closed``(program: string, expected: string) =
        match Helpers.bind program with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwithf "expected %s" expected

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MustDrop and MoveOnly propagate ownership``() =
        let transitive =
            "module Main; @must_drop struct Leaf { i32 Value; @cleanup func Close(take self) { return; } } struct Wrapper { Leaf Item; } func Make(): Wrapper { return Wrapper { Item: Leaf { Value: 1 } }; } export func Main(): i32 { let value = Make(); return 42; }"

        match Helpers.bind transitive with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM166")
        | Ok _ -> failwith "transitive MustDrop value was admitted as an ordinary binding"

        let moveOnly =
            "module Main; @move_only struct Token { i32 Value; } func Consume(take Token value) { return; } export func Main(): i32 { let value = Token { Value: 1 }; Consume(value); return 42; }"

        match Helpers.bind moveOnly with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM120")
        | Ok _ -> failwith "MoveOnly value was implicitly copied"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``branch-only resource consumption is rejected before MIR``() =
        let program = source "if true { resource.Close(); }"

        match Helpers.bind program with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "asymmetric resource ownership reached HIR"

    [<Fact; Trait("Category", "MIR")>]
    member _.``Panic runs static cleanup and Trap bypasses it``() =
        let lower terminal =
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            Helpers.parse (source terminal)
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        let cleanupCalls expected terminal =
            lower terminal
            |> _.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> block.Terminator = expected)
            |> List.collect _.Instructions
            |> List.filter (function
                | MirEvaluate { Kind = MirCall(_, [ { Kind = MirPass(_, Take, true, None, _) } ]) } -> true
                | _ -> false)
            |> List.length

        Assert.Equal(1, cleanupCalls (Some MirPanic) "panic;")
        Assert.Equal(0, cleanupCalls (Some MirTrap) "trap;")

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR and MIR require authenticated use provenance``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse (source "")
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirUse(_, local, _, value, origin) ->
                                        HirLocalDeclaration(local, false, value, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let deleteRegistration (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.filter (function
                                                | MirRegisterCleanup(_, MirStaticCleanup _) -> false
                                                | _ -> true) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked deleteRegistration generic
            |> Result.isError
        )

        let replayCleanup (body: UncheckedMir) =
            let action =
                body.Functions
                |> List.collect _.Blocks
                |> List.collect _.Instructions
                |> List.pick (function
                    | MirRegisterCleanup(_, (MirStaticCleanup _ as action)) -> Some action
                    | _ -> None)

            let replayId = CleanupId.create 996

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (function
                                                | MirRunCleanups cleanupIds as run ->
                                                    [ run
                                                      MirRegisterCleanup(replayId, action)
                                                      MirRunCleanups [ replayId ] ]
                                                | instruction -> [ instruction ]) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked replayCleanup generic
            |> Result.isError
        )

        let consumeContext = Helpers.semanticContext ()
        let consumeBuiltins = Helpers.builtins consumeContext

        let consumingHir =
            Helpers.parse (source "resource.Close();")
            |> Binding.bindModule consumeContext
            |> Result.bind (EntryPoint.validateExecutable consumeBuiltins)
            |> Helpers.get
            |> Hir.lower

        let forgeDisarm replacement =
            let expression (value: HirExpression) =
                match value.Kind with
                | HirCall(target, failure, disposition, arguments) ->
                    { value with
                        Kind =
                            HirCall(
                                target,
                                failure,
                                disposition,
                                arguments
                                |> List.map (fun argument ->
                                    match argument.Kind with
                                    | HirPass(index, mode, retires, Some _, passed) ->
                                        { argument with
                                            Kind = HirPass(index, mode, retires, replacement, passed) }
                                    | _ -> argument)
                            ) }
                | _ -> value

            { consumingHir with
                Bodies =
                    consumingHir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirExpressionStatement(value, origin) ->
                                        HirExpressionStatement(expression value, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify consumeBuiltins (forgeDisarm None) |> Result.isError)

        Assert.True(
            Hir.verify consumeBuiltins (forgeDisarm (Some(CleanupId.create 999)))
            |> Result.isError
        )

        let obligationContext = Helpers.semanticContext ()
        let obligationBuiltins = Helpers.builtins obligationContext

        let obligationHir =
            Helpers.parse
                "module Main; @must_drop struct R { @cleanup func Close(take self) { return; } } func Dispose(take R value) { value.Close(); return; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule obligationContext
            |> Result.bind (EntryPoint.validateExecutable obligationBuiltins)
            |> Helpers.get
            |> Hir.lower

        let forgedObligation =
            { obligationHir with
                Bodies =
                    obligationHir.Bodies
                    |> List.map (fun body ->
                        if
                            not body.IsCleanup
                            && (body.Parameters |> List.exists (fun parameter -> parameter.Mode = Take))
                        then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.filter (function
                                        | HirExpressionStatement _ -> false
                                        | _ -> true) }
                        else
                            body) }

        Assert.True(Hir.verify obligationBuiltins forgedObligation |> Result.isError)

        let returnCleanup = CleanupId.create 997
        let returnOwner = LocalId.create 997

        let forgedReturn =
            let target = hir.Bodies |> List.find _.IsCleanup |> _.FunctionId

            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.ResultType <> builtins.I32 && not body.IsCleanup then
                            match body.Statements with
                            | [ HirReturn(returnLocal, value, origin) ] ->
                                { body with
                                    Statements =
                                        [ HirUse(returnCleanup, returnOwner, target, value, origin)
                                          HirReturn(
                                              returnLocal,
                                              { Kind = HirLocal returnOwner
                                                Type = value.Type
                                                Origin = origin },
                                              origin
                                          ) ] }
                            | _ -> body
                        else
                            body) }

        Assert.True(Hir.verify builtins forgedReturn |> Result.isError)

        let cleanupTarget = obligationHir.Bodies |> List.find _.IsCleanup |> _.FunctionId

        let aliasLocal = LocalId.create 998
        let aliasCleanup = CleanupId.create 998

        let forgedAlias =
            { obligationHir with
                Bodies =
                    obligationHir.Bodies
                    |> List.map (fun body ->
                        match
                            body.IsCleanup, body.Parameters |> List.tryFind (fun parameter -> parameter.Mode = Take)
                        with
                        | false, Some parameter ->
                            { body with
                                Statements =
                                    HirUse(
                                        aliasCleanup,
                                        aliasLocal,
                                        cleanupTarget,
                                        { Kind = HirLocal parameter.LocalId
                                          Type = parameter.Type
                                          Origin = body.Origin },
                                        body.Origin
                                    )
                                    :: body.Statements }
                        | _ -> body) }

        Assert.True(Hir.verify obligationBuiltins forgedAlias |> Result.isError)

        let obligationMir =
            obligationHir
            |> Hir.verify obligationBuiltins
            |> Helpers.get
            |> Pipeline.lower obligationBuiltins

        let forgeMirAlias (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        match
                            function'.IsCleanup,
                            function'.Parameters |> List.tryFind (fun parameter -> parameter.Mode = Take)
                        with
                        | false, Some parameter ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions =
                                                    [ MirDeclareLocal(aliasLocal, false, parameter.Type)
                                                      MirStoreLocal(
                                                          aliasLocal,
                                                          { Kind = MirLoadLocal parameter.LocalId
                                                            Type = parameter.Type }
                                                      )
                                                      MirRegisterCleanup(
                                                          aliasCleanup,
                                                          MirStaticCleanup(aliasLocal, parameter.Type, cleanupTarget)
                                                      ) ]
                                                    @ block.Instructions }
                                        else
                                            block) }
                        | _ -> function') }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMirAlias obligationMir
            |> Result.isError
        )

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
    member _.``MIR verifier rejects forged passing modes``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let valid =
            Helpers.codegenReadySource
                "module Main; func Identity(i32 value): i32 { return value; } export func Main(): i32 { return Identity(42); }"
            |> Pipeline.value

        let forged =
            let forgeValue (value: MirValue) =
                match value.Kind with
                | MirCall(target, [ argument ]) ->
                    let passed =
                        match argument.Kind with
                        | MirPass(_, _, _, _, nested) -> nested
                        | _ -> argument

                    { value with
                        Kind =
                            MirCall(
                                target,
                                [ { argument with
                                      Kind = MirPass(0, Take, false, None, passed) } ]
                            ) }
                | _ -> value

            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, forgeValue value)
                                                | instruction -> instruction)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(forgeValue value)
                                                | terminator -> terminator) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged retirement and mutable authority``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let moved =
            Helpers.codegenReadySource
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Pipeline.value

        let retiredLocal =
            moved.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirEvaluate { Kind = MirCall(_,
                                               [ { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) } ]) }
                | MirStoreLocal(_,
                                { Kind = MirCall(_,
                                                 [ { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) } ]) }) ->
                    Some local
                | _ -> None)

        let useAfterTake =
            { moved with
                Functions =
                    moved.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> moved.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                @ [ MirEvaluate
                                                        { Kind = MirLoadLocal retiredLocal
                                                          Type = builtins.I32 } ] }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins useAfterTake |> Result.isError)

        let changed =
            Helpers.codegenReadySource
                "module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
            |> Pipeline.value

        let immutableChange =
            { changed with
                Functions =
                    changed.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirDeclareLocal(local, true, type') ->
                                                    MirDeclareLocal(local, false, type')
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins immutableChange |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier requires case proof before payload projection``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let valid =
            Helpers.codegenReadySource
                "module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let input = Maybe.Some(42); return match input { .None => 0, .Some(value) => value, }; }"
            |> Pipeline.value

        let definition = valid.Types |> List.exactlyOne
        let case = definition.Cases |> List.find (fun value -> not value.Fields.IsEmpty)
        let field = case.Fields |> List.exactlyOne
        let function' = valid.Functions |> List.exactlyOne
        let entry = function'.Blocks.Head

        let subjectLocal =
            entry.Instructions
            |> List.choose (function
                | MirStoreLocal(local, value) when value.Type = definition.TypeId -> Some local
                | _ -> None)
            |> List.head

        let forgedPayload =
            { Kind =
                MirCasePayload(
                    { Kind = MirLoadLocal subjectLocal
                      Type = definition.TypeId },
                    case.CaseId,
                    field.FieldId
                )
              Type = field.Type }

        let forged =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              { entry with
                                  Instructions = entry.Instructions @ [ MirEvaluate forgedPayload ] }
                              :: function'.Blocks.Tail } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates typed failure successors and edge values``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { return F() catch { .Bad => 42, }; }"
            |> Pipeline.value

        let main =
            valid.Functions
            |> List.find (fun function' -> function'.FunctionId = valid.MainFunctionId)

        let invokeBlock, target, success, failure =
            main.Blocks
            |> List.pick (fun block ->
                match block.Terminator with
                | Some(MirInvoke(target, _, success, failure)) -> Some(block, target, success, failure)
                | _ -> None)

        let missingFailureTarget =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = invokeBlock.Id then
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirInvoke(target, arguments, success, _) ->
                                                            MirInvoke(target, arguments, success, BlockId.create 999)
                                                        | terminator -> terminator) }
                                        else
                                            block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingFailureTarget |> Result.isError)

        let sharedOutcomeTarget =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = invokeBlock.Id then
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirInvoke(target, arguments, success, _) ->
                                                            MirInvoke(target, arguments, success, success)
                                                        | terminator -> terminator) }
                                        else
                                            block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins sharedOutcomeTarget |> Result.isError)

        let failureType =
            valid.Functions
            |> List.find (fun function' -> function'.FunctionId = target)
            |> _.FailureType
            |> Option.get

        let wrongEdgeValue =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = success then
                                            { block with
                                                Instructions =
                                                    MirEvaluate
                                                        { Kind = MirInvokeFailure invokeBlock.Id
                                                          Type = failureType }
                                                    :: block.Instructions }
                                        else
                                            block) }) }

        match Pipeline.tryAdmitUnchecked builtins wrongEdgeValue with
        | Error message -> Assert.Equal("MIR035 invalid invoke failure edge value", message)
        | Ok _ -> failwith $"forged failure value crossed success edge to bb{BlockId.value failure}"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates nominal Result try edges``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): Result[i32,E] { return Result[i32,E].Ok(42); } func G(): i32 fails E { return try F(); } export func Main(): i32 { return G() catch { .Bad => 0, }; }"
            |> Pipeline.value

        let forged =
            { valid with
                TypeApplications =
                    valid.TypeApplications
                    |> List.map (fun application ->
                        match application.FieldIds with
                        | (source, _) :: rest ->
                            { application with
                                FieldIds = (source, FieldId.create 999) :: rest }
                        | [] -> application) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

        let duplicateParameters =
            { valid with
                TypeTemplates =
                    valid.TypeTemplates
                    |> List.map (fun template ->
                        if template.Definition.Name = "Result" then
                            { template with
                                Parameters =
                                    [ template.Parameters[0]
                                      { template.Parameters[1] with
                                          TypeId = template.Parameters[0].TypeId } ] }
                        else
                            template) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins duplicateParameters |> Result.isError)

        let application = valid.TypeApplications |> List.head

        let builtinApplication =
            { valid with
                TypeApplications =
                    { application with
                        TypeId = builtins.Bool
                        Arguments = builtins.Bool :: application.Arguments.Tail
                        Concrete = false }
                    :: valid.TypeApplications }

        Assert.True(Pipeline.tryAdmitUnchecked builtins builtinApplication |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates Panic call continuations``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let panicking =
            Helpers.codegenReadySource "module Main; func F(): i32 { panic; } export func Main(): i32 { return F(); }"
            |> Pipeline.value

        let main =
            panicking.Functions
            |> List.find (fun function' -> function'.FunctionId = panicking.MainFunctionId)

        let missingEdge =
            { panicking with
                Functions =
                    panicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> main.FunctionId then
                            function'
                        else
                            let invoke =
                                main.Blocks
                                |> List.pick (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(target, arguments, _, _)) -> Some(block, target, arguments)
                                    | _ -> None)

                            let block, target, arguments = invoke

                            { main with
                                Blocks =
                                    [ { block with
                                          Terminator =
                                              Some(
                                                  MirReturn
                                                      { Kind = MirCall(target, arguments)
                                                        Type = main.ResultType }
                                              ) } ] }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingEdge |> Result.isError)

        let swallowed =
            { panicking with
                Functions =
                    panicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> main.FunctionId then
                            function'
                        else
                            let panic =
                                main.Blocks
                                |> List.pick (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(_, _, _, panic)) -> Some panic
                                    | _ -> None)

                            { main with
                                Blocks =
                                    main.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = panic then
                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirReturn
                                                            { Kind = MirInt32Constant 42
                                                              Type = main.ResultType }
                                                    ) }
                                        else
                                            block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins swallowed |> Result.isError)

        let nestedCall =
            Helpers.codegenReadySource
                "module Main; func F(i32 value): i32 { panic; } export func Main(): i32 { return F(42); }"
            |> Pipeline.value

        let nestedForgery =
            { nestedCall with
                Functions =
                    nestedCall.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> nestedCall.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match block.Terminator with
                                        | Some(MirInvokePanic(target, arguments, success, panic)) ->
                                            let nested =
                                                { Kind = MirCall(target, arguments)
                                                  Type = function'.ResultType }

                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirInvokePanic(
                                                            target,
                                                            [ { Kind = MirPass(0, Look, false, None, nested)
                                                                Type = nested.Type } ],
                                                            success,
                                                            panic
                                                        )
                                                    ) }
                                        | _ -> block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins nestedForgery |> Result.isError)

        let nonPanicking =
            Helpers.codegenReadySource
                "module Main; func F(): i32 { return 42; } export func Main(): i32 { return F(); }"
            |> Pipeline.value

        let target =
            nonPanicking.Functions
            |> List.find (fun function' -> function'.FunctionId <> nonPanicking.MainFunctionId)

        let forgedEdge =
            { nonPanicking with
                Functions =
                    nonPanicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> nonPanicking.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    [ { Id = BlockId.create 0
                                        Instructions = []
                                        Terminator =
                                          Some(
                                              MirInvokePanic(target.FunctionId, [], BlockId.create 1, BlockId.create 2)
                                          ) }
                                      { Id = BlockId.create 1
                                        Instructions = []
                                        Terminator =
                                          Some(
                                              MirReturn
                                                  { Kind = MirInvokeSuccess(BlockId.create 0)
                                                    Type = function'.ResultType }
                                          ) }
                                      { Id = BlockId.create 2
                                        Instructions = []
                                        Terminator = Some MirPanic } ] }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forgedEdge |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier intersects definite assignment at joins``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let valid = Helpers.codegenReady 1 |> Pipeline.value
        let function' = valid.Functions |> List.exactlyOne
        let local = LocalId.create 999

        let load =
            { Kind = MirLoadLocal local
              Type = builtins.I32 }

        let forged =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              [ { Id = BlockId.create 0
                                  Instructions = []
                                  Terminator =
                                    Some(
                                        MirBranch(
                                            { Kind = MirBooleanConstant true
                                              Type = builtins.Bool },
                                            BlockId.create 1,
                                            BlockId.create 2
                                        )
                                    ) }
                                { Id = BlockId.create 1
                                  Instructions =
                                    [ MirDeclareLocal(local, false, builtins.I32)
                                      MirStoreLocal(
                                          local,
                                          { Kind = MirInt32Constant 1
                                            Type = builtins.I32 }
                                      ) ]
                                  Terminator = Some(MirGoto(BlockId.create 3)) }
                                { Id = BlockId.create 2
                                  Instructions = []
                                  Terminator = Some(MirGoto(BlockId.create 3)) }
                                { Id = BlockId.create 3
                                  Instructions = []
                                  Terminator = Some(MirReturn load) } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``all five MIR states verify into CodegenReady``() =
        let ready = Helpers.codegenReady 42
        Assert.Contains("mir CodegenReady", Pipeline.dump ready)
        Assert.Contains("MirLoadLocal", Pipeline.dump ready)

    [<Fact; Trait("Category", "MIR")>]
    member _.``defer MIR enforces LIFO and erases before CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; export func Main(): i32 { var value = 0; { defer { value = 1; } defer { value = 2; } } return value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let wrongOrder (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirRunCleanups cleanupIds -> MirRunCleanups(List.rev cleanupIds)
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked wrongOrder generic |> Result.isError)

        let forgedCall (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirRegisterCleanup(cleanupId, MirDeferredThunk(_, captures)) ->
                                                    MirRegisterCleanup(
                                                        cleanupId,
                                                        MirDeferredThunk(body.MainFunctionId, captures)
                                                    )
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgedCall generic |> Result.isError)

        let unreachable (body: UncheckedMir) =
            let function' =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId = body.MainFunctionId)

            let action =
                function'.Blocks
                |> List.collect _.Instructions
                |> List.pick (function
                    | MirRegisterCleanup(_, action) -> Some action
                    | _ -> None)

            { body with
                Functions =
                    [ { function' with
                          Blocks =
                              function'.Blocks
                              @ [ { Id = BlockId.create 999
                                    Instructions = [ MirRegisterCleanup(CleanupId.create 999, action) ]
                                    Terminator =
                                      Some(
                                          MirReturn
                                              { Kind = MirInt32Constant 42
                                                Type = builtins.I32 }
                                      ) } ] } ] }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked unreachable generic |> Result.isError)

        let livenessGeneric =
            Helpers.parse
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } return output; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let retireDeferredLocal (body: UncheckedMir) =
            let consume =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId <> body.MainFunctionId)

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> body.MainFunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.collect (function
                                                    | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) as registration when
                                                        captures |> List.exists (fun (_, mode, _, _) -> mode = Look)
                                                        ->
                                                        let source, _, typeId, _ =
                                                            captures |> List.find (fun (_, mode, _, _) -> mode = Look)

                                                        let argument =
                                                            { Kind =
                                                                MirPass(
                                                                    0,
                                                                    Take,
                                                                    true,
                                                                    None,
                                                                    { Kind = MirLoadLocal source
                                                                      Type = typeId }
                                                                )
                                                              Type = typeId }

                                                        [ registration
                                                          MirEvaluate
                                                              { Kind = MirCall(consume.FunctionId, [ argument ])
                                                                Type = typeId } ]
                                                    | instruction -> [ instruction ]) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked retireDeferredLocal livenessGeneric
            |> Result.isError
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.DoesNotContain(
            ready.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            fun instruction ->
                match instruction with
                | MirRegisterCleanup _
                | MirRunCleanups _ -> true
                | _ -> false
        )

        let phaseEscape =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.mapi (fun index block ->
                                    if index = 0 then
                                        { block with
                                            Instructions =
                                                MirRunCleanups [ CleanupId.create 999 ] :: block.Instructions }
                                    else
                                        block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins phaseEscape |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``defer runs for Fail and Panic but bypasses Trap``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; union E { Bad } func F(): i32 fails E { var marker = 0; defer { marker = 7; } fail E.Bad; } func P(): i32 { var marker = 0; defer { marker = 8; } panic; } func T(): i32 { var marker = 0; defer { marker = 9; } trap; } func Maybe(): i32 { if false { panic; } return 1; } func Across(): i32 { var marker = 0; defer { marker = 6; } return Maybe(); } export func Main(): i32 { return Across() + 41; }"
            |> Pipeline.value

        let thunk value =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.collect _.Instructions
                |> List.exists (function
                    | MirStoreLocal(_, { Kind = MirInt32Constant candidate }) -> candidate = value
                    | _ -> false))
            |> _.FunctionId

        let terminalCalls predicate value =
            let target = thunk value

            ready.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> predicate block.Terminator)
            |> List.collect _.Instructions
            |> List.exists (function
                | MirEvaluate { Kind = MirCall(candidate, _) } -> candidate = target
                | _ -> false)

        Assert.True(
            terminalCalls
                (function
                | Some(MirFail _) -> true
                | _ -> false)
                7
        )

        Assert.True(terminalCalls ((=) (Some MirPanic)) 8)
        Assert.True(terminalCalls ((=) (Some MirPanic)) 6)
        Assert.False(terminalCalls ((=) (Some MirTrap)) 9)

    [<Fact; Trait("Category", "MIR")>]
    member _.``CodegenReady requires final Box storage reclaim``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let forged =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.filter (function
                                                | MirStorageReclaim _ -> false
                                                | _ -> true) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged Box aliases and composites``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let boxType =
            ready.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let holder: MirTypeDefinition =
            { TypeId = TypeId.create 999
              Name = "Holder"
              Kind = MirStruct
              MoveOnlyRoot = false
              MustDropRoot = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Value"
                    Type = boxType } ]
              Cases = [] }

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { ready with
                    Types = ready.Types @ [ holder ] }
            |> Result.isError
        )

        let duplicate = LocalId.create 999
        let mutable injected = false

        let aliased =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | MirStoreLocal(source, value) when
                                                    not injected && value.Type = boxType
                                                    ->
                                                    injected <- true

                                                    [ instruction
                                                      MirDeclareLocal(duplicate, false, boxType)
                                                      MirStoreLocal(
                                                          duplicate,
                                                          { Kind = MirLoadLocal source
                                                            Type = boxType }
                                                      ) ]
                                                | _ -> [ instruction ]) }) }) }

        match Pipeline.tryAdmitUnchecked builtins aliased with
        | Error message -> Assert.Contains("MIR045", message)
        | Ok _ -> failwith "forged Box alias reached code generation"

        let forgedFailure =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        if function'.Parameters |> List.exists (fun parameter -> parameter.Type = boxType) then
                            { function' with
                                FailureType = Some boxType }
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked builtins forgedFailure with
        | Error message -> Assert.Contains("MIR036", message)
        | Ok _ -> failwith "forged Box failure type reached code generation"

        let authorityContext = Helpers.semanticContext ()
        let authorityBuiltins = Helpers.builtins authorityContext

        let authorityGeneric =
            Helpers.parse
                "module Main; interface Owner { func Observe(Self value, take Box[i32] box): i32; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule authorityContext
            |> Result.bind (EntryPoint.validateExecutable authorityBuiltins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify authorityBuiltins
            |> Helpers.get
            |> Pipeline.lower authorityBuiltins

        let forgeAuthority (authority: UncheckedMir) =
            { authority with
                Interfaces =
                    authority.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        ParameterModes =
                                            method'.ParameterModes
                                            |> List.map (function
                                                | Take -> Look
                                                | mode -> mode) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked forgeAuthority authorityGeneric
            |> Result.isError
        )

        let secondOwner = LocalId.create 995
        let mutable duplicatedInvoke = false

        let duplicateInvoke =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | MirStoreLocal(_, ({ Kind = MirInvokeSuccess _ } as value)) when
                                                    not duplicatedInvoke && value.Type = boxType
                                                    ->
                                                    duplicatedInvoke <- true

                                                    [ instruction
                                                      MirDeclareLocal(secondOwner, false, boxType)
                                                      MirStoreLocal(secondOwner, value) ]
                                                | _ -> [ instruction ]) }) }) }

        match Pipeline.tryAdmitUnchecked builtins duplicateInvoke with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "duplicate Box invoke result reached code generation"

        let returning =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Make(in: Allocator storage): Box[i32] fails AllocError { let box = Box[i32].Create(42); return box; } func Run(in: Allocator storage): i32 fails AllocError { let box = Make(); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let returningBoxType =
            returning.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let mutable reusedAtReturn = false

        let danglingReturn =
            { returning with
                Functions =
                    returning.Functions
                    |> List.map (fun function' ->
                        if function'.ResultType <> returningBoxType then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match
                                            block.Instructions
                                            |> List.tryPick (function
                                                | MirStoreLocal(local, ({ Kind = MirInvokeSuccess _ } as value)) when
                                                    value.Type = returningBoxType
                                                    ->
                                                    Some(local, value)
                                                | _ -> None)
                                        with
                                        | Some(local, value) when not reusedAtReturn ->
                                            reusedAtReturn <- true

                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    @ [ MirStorageReclaim(local, returningBoxType) ]
                                                Terminator = Some(MirReturn value) }
                                        | _ -> block) }) }

        match Pipeline.tryAdmitUnchecked builtins danglingReturn with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "reused Box invoke result escaped through return"

    [<Fact; Trait("Category", "MIR")>]
    member _.``Box Take cannot forge nonretiring Copy metadata``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let boxType =
            ready.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let rec unretire (value: MirValue) =
            let kind =
                match value.Kind with
                | MirPass(index, Take, true, disarm, passed) when value.Type = boxType ->
                    MirPass(index, Take, false, disarm, passed)
                | MirCall(target, arguments) -> MirCall(target, arguments |> List.map unretire)
                | other -> other

            { value with Kind = kind }

        let forged =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) -> MirStoreLocal(local, unretire value)
                                                | MirEvaluate value -> MirEvaluate(unretire value)
                                                | other -> other)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(unretire value)
                                                | MirInvokeNoPanic(target, arguments, success) ->
                                                    MirInvokeNoPanic(target, arguments |> List.map unretire, success)
                                                | other -> other) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``Trap never runs StorageReclaim``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Stop(take Box[i32] box): i32 { trap; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Stop(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let stop =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks |> List.exists (fun block -> block.Terminator = Some MirTrap))

        Assert.DoesNotContain(
            stop.Blocks |> List.collect _.Instructions,
            fun instruction ->
                match instruction with
                | MirStorageReclaim _ -> true
                | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``Panic continuation reclaims a live Box``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func MaybePanic(): i32 { if false { panic; } return 0; } func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); let ignored = MaybePanic(); return Consume(take box) + ignored; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let cleanupPanic =
            ready.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> block.Terminator = Some MirPanic)
            |> List.exists (fun block ->
                block.Instructions
                |> List.exists (function
                    | MirStorageReclaim _ -> true
                    | _ -> false))

        Assert.True cleanupPanic

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects phase CFG and result errors``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins
        let valid = Helpers.codegenReady 1 |> Pipeline.value
        let function' = valid.Functions |> List.exactlyOne
        let block = function'.Blocks |> List.exactlyOne

        let badTarget =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              [ { block with
                                    Terminator = Some(MirGoto(BlockId.create 99)) } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins badTarget |> Result.isError)
        Assert.True(Pipeline.tryAdmitUnchecked builtins valid |> Result.isError)

        let missingTerminator =
            { valid with
                Functions =
                    [ { function' with
                          Blocks = [ { block with Terminator = None } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingTerminator |> Result.isError)

        let invalidResult =
            { valid with
                Functions =
                    [ { function' with
                          ResultType = TypeId.create 0 } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidResult |> Result.isError)

        let invalidMainParameter =
            { valid with
                Functions =
                    [ { function' with
                          Parameters =
                              [ { LocalId = LocalId.create 999
                                  Role = Ordinary
                                  Mode = Look
                                  Type = builtins.Allocator } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidMainParameter |> Result.isError)

        let allocatorReady =
            Helpers.codegenReadySource "module Main; export func Main(in: Allocator storage): i32 { return 42; }"
            |> Pipeline.value

        let allocatorFunction = allocatorReady.Functions |> List.exactlyOne
        let allocatorBlock = allocatorFunction.Blocks |> List.exactlyOne
        let allocatorParameter = allocatorFunction.Parameters |> List.exactlyOne

        let invalidAllocatorLocal =
            { allocatorReady with
                Functions =
                    [ { allocatorFunction with
                          Blocks =
                              [ { allocatorBlock with
                                    Instructions =
                                        [ MirDeclareLocal(LocalId.create 998, false, builtins.Allocator)
                                          MirStoreLocal(
                                              LocalId.create 998,
                                              { Kind = MirLoadLocal allocatorParameter.LocalId
                                                Type = builtins.Allocator }
                                          ) ] } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorLocal |> Result.isError)

        let transportedAllocatorReady =
            Helpers.codegenReadySource
                "module Main; func Inspect(in: Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(in: storage); }"
            |> Pipeline.value

        let inspectFunction =
            transportedAllocatorReady.Functions
            |> List.find (fun candidate -> candidate.FunctionId <> transportedAllocatorReady.MainFunctionId)

        let replaceInspect replacement =
            { transportedAllocatorReady with
                Functions =
                    transportedAllocatorReady.Functions
                    |> List.map (fun candidate ->
                        if candidate.FunctionId = inspectFunction.FunctionId then
                            replacement
                        else
                            candidate) }

        let invalidAllocatorParameter =
            replaceInspect
                { inspectFunction with
                    Parameters =
                        inspectFunction.Parameters
                        |> List.map (fun parameter -> { parameter with Role = Ordinary }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorParameter |> Result.isError)

        let invalidAllocatorFailure =
            replaceInspect
                { inspectFunction with
                    FailureType = Some builtins.Allocator }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorFailure |> Result.isError)

        let recursiveTypeId = TypeId.create 999

        let invalidRecursive =
            { valid with
                Types =
                    [ { TypeId = recursiveTypeId
                        Name = "Recursive"
                        Kind = MirStruct
                        MoveOnlyRoot = false
                        MustDropRoot = false
                        Fields =
                          [ { FieldId = FieldId.create 999
                              Name = "Self"
                              Type = recursiveTypeId } ]
                        Cases = [] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidRecursive |> Result.isError)

type BackendTests() =
    [<Fact; Trait("Category", "LLVM")>]
    member _.``layout plan owns aggregate offsets consumed by LLVM``() =
        let mir =
            Helpers.codegenReadySource
                "module Main; struct Padded { bool Flag; i32 Value; } export func Main(): i32 { let value = Padded { Flag: true, Value: 42 }; if value.Flag { return value.Value; } return 0; }"

        let unit = Abi.plan Helpers.target mir |> Helpers.get
        let layout = unit.Layout.Types |> List.exactlyOne
        Assert.Equal(8, layout.Size)
        Assert.Equal(4, layout.Alignment)
        Assert.Equal<int list>([ 0; 4 ], layout.Fields |> List.map _.Offset)
        Assert.True(Backend.render unit |> Result.isOk)

        let forgedLayout =
            { layout with
                Fields = { layout.Fields.Head with Offset = 1 } :: layout.Fields.Tail }

        let forged =
            { unit with
                Layout =
                    { unit.Layout with
                        Types = [ forgedLayout ] } }

        Assert.True(Backend.render forged |> Result.isError)

        let captured = unit.Layout.CapturedCapabilities |> List.exactlyOne

        let forgedCaptured =
            { unit with
                Layout =
                    { unit.Layout with
                        CapturedCapabilities = [ { captured with Size = 8 } ] } }

        Assert.True(Backend.render forgedCaptured |> Result.isError)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``LLVM verifies and emits object from CodegenReady``() =
        let unit = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get

        let artifact = Backend.emitObject unit |> Helpers.get

        Assert.NotEmpty artifact.ObjectBytes
        Assert.Contains("ret i32", artifact.LlvmText)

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
                false

        Assert.True(LinkPlan.verify plan |> Result.isOk)
        Assert.True(LinkPlan.verify { plan with Arguments = [] } |> Result.isError)

        Assert.True(LinkPlan.verify { plan with OutputPath = "." } |> Result.isError)

        File.Delete objectPath
        Assert.True(LinkPlan.verify plan |> Result.isError)

type SemanticClosureTests() =
    let kernelSource () =
        Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Kernel", "src", "kernel.buk")
        |> File.ReadAllText

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``interface boundary keywords remain lossless typed syntax``() =
        let tree =
            Helpers.parse
                "module Main; interface Reader { func Read(self): i32; } func Static(): opaque Reader { panic; } func Dynamic(erased Reader reader): i32 { return 0; } export func Main(): i32 { return 42; }"

        Assert.Empty tree.Diagnostics
        Assert.Equal(OpaqueInterfaceSyntax, tree.Functions[0].ReturnType.Value.Boundary)
        Assert.Equal(ErasedInterfaceSyntax, tree.Functions[1].Parameters[0].Type.Boundary)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``represented opaque type stays nominal and reaches native layout``() =
        let source =
            "module Main; export opaque HashState: i32; export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get

        let opaque =
            (Hir.value hir).Types
            |> List.find (fun (definition: HirTypeDefinition) -> definition.Name = "HashState")

        Assert.Equal(HirOpaque(Helpers.i32 context), opaque.Kind)

        let unit =
            hir
            |> Pipeline.lower (Helpers.builtins context)
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Result.bind (Abi.plan Helpers.target)
            |> Helpers.get

        let layout =
            unit.Layout.Types |> List.find (fun layout -> layout.TypeId = opaque.TypeId)

        Assert.Equal(4, layout.Size)
        Assert.Equal(4, layout.Alignment)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``canonical Std Kernel source binds and runs through an executable package``() =
        let source = kernelSource ()
        let context = Helpers.semanticContext ()
        let module' = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        Assert.Equal("Std.Kernel", module'.Name)

        Assert.Equal<string list>(
            [ "CapacityError"
              "HashState"
              "Never"
              "Option"
              "Ordering"
              "Rejected"
              "Result" ],
            (module'.Types @ (module'.TypeTemplates |> List.map _.Definition))
            |> List.map _.Name
            |> List.sort
        )

        Assert.Equal<string list>(
            [ "Eq"; "From"; "Hash"; "Iterator"; "Ord" ],
            module'.Interfaces |> List.map _.Name |> List.sort
        )

        let iterator =
            module'.Interfaces |> List.find (fun interface' -> interface'.Name = "Iterator")

        Assert.Single(iterator.AssociatedRelations) |> ignore
        Assert.Empty(RelationDescriptor.relations iterator.Methods.Head.Relations)

        let executableSource =
            source.Replace("module Std.Kernel;", "module Main;")
            + "\nexport func Main(): i32 { return Min(41, 42) + Max(1, 0); }\n"

        let root = Helpers.tempSourcePackage executableSource

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Eq { func Equals(self, Self other): bool; }")>]
    [<InlineData("interface Eq { func Equals(self, Self other): bool; } interface Ord requires Self: Eq { func Compare(self, Self other): i32; }")>]
    [<InlineData("interface From[S] { func From(S value): Self; }")>]
    member _.``kernel interface contracts survive HIR verification``(declarations: string) =
        let context = Helpers.semanticContext ()

        let bound =
            $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get

        bound
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> function
            | Ok _ -> ()
            | Error problem -> failwith problem

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``interface prerequisites require nominal conformances``() =
        let source =
            "module Main; interface Eq { func Equals(self, Self other): bool; } interface Ord requires Self: Eq { func Compare(self, Self other): i32; } struct Number { func Equals(self, Number other): bool { return true; } func Compare(self, Number other): i32 { return 0; } } conform Number to Ord; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM187")
        | Ok _ -> failwith "missing interface prerequisite reached accepted semantics"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit control ceilings reject panic implementations``() =
        let source =
            "module Main; interface PureRead { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct Bad { func Read(self): i32 { panic; } } conform Bad to PureRead; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "effectful implementation exceeded interface ceiling"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``no trap ceilings reject reserved List insertion``() =
        let source =
            "module Main; interface SafeAdd { func Add(self, change List[i32] values) [noalloc, no_panic, no_trap]; } struct Bad { func Add(self, change List[i32] values) { values.AddReserved(42); } } conform Bad to SafeAdd; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "trapping implementation exceeded interface ceiling"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``pure noalloc ceilings remain orthogonal to panic``() =
        let source =
            "module Main; interface PureRead { func Read(self): i32 [pure, noalloc]; } struct PanicRead { func Read(self): i32 { panic; } } conform PanicRead to PureRead; export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``opaque interface return keeps one static implementer through native execution``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { i32 Value; func Read(self): i32 { return self.Value; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``opaque return survives cleanup return spill natively``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { i32 Value; func Read(self): i32 { return self.Value; } } conform File to Reader; @must_drop struct Guard { i32 Value; @cleanup func Close(take self) { return; } } func Open(): opaque Reader { use guard = Guard { Value: 1 }; return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``scoped erased interface dispatch is allocation free and native``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func ReadDynamic(erased Reader reader): i32 { return reader.Read(); } func Through[T](T ignored): i32 { let file = File { Value: 42 }; return ReadDynamic(file); } export func Main(): i32 { return Through[i32](0); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("call i32 %", artifact.LlvmText)

    [<Fact; Trait("Category", "HIR")>]
    member _.``erased dispatch metadata and pack origin are authenticated``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } struct A[T] { T Value; } struct B[U] { U Value; } conform File to Reader; func ReadDynamic(erased Reader reader): i32 { return reader.Read(); } func Identity[T](T value): T { return value; } func Other[U](U value): U { return value; } export func Main(): i32 { let unused = A[i32] { Value: 0 }; let file = File { Value: 42 }; return ReadDynamic(file); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let rec hirPack (value: HirExpression) =
            match value.Kind with
            | HirErasedPack _ -> Some value
            | HirPass(_, _, _, _, nested) -> hirPack nested
            | HirCall(_, _, _, arguments) -> arguments |> List.tryPick hirPack
            | _ -> None

        let main =
            program.Bodies
            |> List.find (fun body -> body.FunctionId = program.MainFunctionId)

        let pack =
            main.Statements
            |> List.pick (function
                | HirReturn(_, value, _) -> hirPack value
                | _ -> None)

        let forgedOrigin =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements = HirExpressionStatement(pack, pack.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(Error "HIR052 invalid erased interface pack origin", Hir.verify builtins forgedOrigin)

        Assert.Equal(
            Error "HIR052 invalid erased interface metadata",
            Hir.verify builtins { program with ErasedInterfaces = [] }
        )

        let erased = program.ErasedInterfaces |> List.exactlyOne

        let forgedHiddenConformance =
            { program with
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            TargetTypeId = erased.TypeId }) }

        Assert.Equal(
            Error "HIR052 hidden type in interface or conformance metadata",
            Hir.verify builtins forgedHiddenConformance
        )

        let forgedAssociatedIdentity =
            { program with
                Interfaces =
                    program.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            AssociatedTypes = (erased.TypeId, None) :: interface'.AssociatedTypes })
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedTypes = builtins.I32 :: conformance.AssociatedTypes }) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedAssociatedIdentity)

        let forgedGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Parameters =
                                template.Parameters
                                |> List.map (fun parameter ->
                                    { parameter with
                                        TypeId = erased.TypeId }) }) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedGenericIdentity)

        let firstGeneric = program.FunctionTemplates.Head.Parameters.Head.TypeId

        let forgedUnrelatedGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 1 then
                            { template with
                                Parameters =
                                    template.Parameters
                                    |> List.map (fun parameter -> { parameter with TypeId = firstGeneric }) }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedUnrelatedGenericIdentity)

        let firstTypeGeneric = program.TypeTemplates.Head.Parameters.Head.TypeId

        let forgedUnrelatedTypeGenericIdentity =
            { program with
                TypeTemplates =
                    program.TypeTemplates
                    |> List.mapi (fun index template ->
                        if index = 1 then
                            { template with
                                Parameters = [ { TypeId = firstTypeGeneric } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedUnrelatedTypeGenericIdentity)

        let forgedFunctionTypeGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 0 then
                            { template with
                                Parameters = [ { TypeId = firstTypeGeneric } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedFunctionTypeGenericIdentity)

        let firstTypeApplication =
            program.TypeApplications
            |> List.find (fun application -> application.TemplateTypeId = program.TypeTemplates.Head.Definition.TypeId)

        let forgedFunctionOwnerIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 0 then
                            { template with
                                Body =
                                    { template.Body with
                                        OwnerTypeId = Some firstTypeApplication.TypeId }
                                Parameters = [ { TypeId = firstTypeGeneric } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR007 invalid body", Hir.verify builtins forgedFunctionOwnerIdentity)

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.Equal(
            Error "MIR060 invalid erased interface metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked (fun body -> { body with ErasedInterfaces = [] }) generic
        )

        Assert.Equal(
            Error "MIR060 hidden type in interface or conformance metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Conformances =
                            body.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    TargetTypeId = erased.TypeId }) })
                generic
        )

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Interfaces =
                            body.Interfaces
                            |> List.map (fun interface' ->
                                { interface' with
                                    AssociatedTypes = (erased.TypeId, None) :: interface'.AssociatedTypes })
                        Conformances =
                            body.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    AssociatedTypes = builtins.I32 :: conformance.AssociatedTypes }) })
                generic
        with
        | Error problem -> Assert.Equal("MIR030 invalid generic application metadata", problem)
        | Ok _ -> failwith "forged function owner reached MIR"

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 0 then
                                    { template with
                                        Function =
                                            { template.Function with
                                                OwnerTypeId = Some firstTypeApplication.TypeId }
                                        Parameters = [ { TypeId = firstTypeGeneric } ] }
                                else
                                    template) })
                generic
        with
        | Error problem -> Assert.Equal("MIR025 invalid parameters", problem)
        | Ok _ -> failwith "forged function owner reached MIR"

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        TypeTemplates =
                            body.TypeTemplates
                            |> List.mapi (fun index template ->
                                if index = 1 then
                                    { template with
                                        Parameters = [ { TypeId = firstTypeGeneric } ] }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 0 then
                                    { template with
                                        Parameters = [ { TypeId = firstTypeGeneric } ] }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 1 then
                                    { template with
                                        Parameters =
                                            template.Parameters
                                            |> List.map (fun parameter -> { parameter with TypeId = firstGeneric }) }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Parameters =
                                        template.Parameters
                                        |> List.map (fun parameter ->
                                            { parameter with
                                                TypeId = erased.TypeId }) }) })
                generic
        )

        let forgeMirOrigin (body: UncheckedMir) =
            let rec mirPack (value: MirValue) =
                match value.Kind with
                | MirErasedPack _ -> Some value
                | MirPass(_, _, _, _, nested) -> mirPack nested
                | MirCall(_, arguments) -> arguments |> List.tryPick mirPack
                | _ -> None

            let main =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId = body.MainFunctionId)

            let pack =
                main.Blocks
                |> List.collect (fun block ->
                    (block.Instructions
                     |> List.choose (function
                         | MirStoreLocal(_, value)
                         | MirEvaluate value -> Some value
                         | _ -> None))
                    @ (block.Terminator
                       |> Option.bind (function
                           | MirReturn value -> Some value
                           | _ -> None)
                       |> Option.toList))
                |> List.pick mirPack

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = main.FunctionId then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions = block.Instructions @ [ MirEvaluate pack ] }
                                        else
                                            block) }
                        else
                            function') }

        Assert.Equal(
            Error "MIR060 invalid erased interface pack origin",
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMirOrigin generic
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``erased borrows preserve source authority through HIR and MIR``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func Pair(erased Reader reader, change File other): i32 { return reader.Read(); } export func Main(): i32 { var first = File { Value: 42 }; var second = File { Value: 0 }; return Pair(first, change second); }"

        match Helpers.bind (source.Replace("change second", "change first")) with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM125")
        | Ok _ -> failwith "conflicting erased borrow reached accepted semantics"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        program |> Hir.verify builtins |> Helpers.get |> ignore

        let rec hirErasedRoot (value: HirExpression) =
            match value.Kind with
            | HirLocal root -> Some root
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested) -> hirErasedRoot nested
            | _ -> None

        let forgeHirArguments (arguments: HirExpression list) =
            match arguments with
            | [ first; ({ Kind = HirPass(index, mode, retires, cleanup, nested) } as second) ] ->
                match hirErasedRoot first with
                | Some root ->
                    [ first
                      { second with
                          Kind = HirPass(index, mode, retires, cleanup, { nested with Kind = HirLocal root }) } ]
                | None -> arguments
            | values -> values

        let forgedHir =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local,
                                                ({ Kind = HirCall(target, owner, failure, arguments) } as value),
                                                origin) ->
                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirCall(target, owner, failure, forgeHirArguments arguments) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        match Hir.verify builtins forgedHir with
        | Error problem -> Assert.Equal("HIR027 conflicting call authority", problem)
        | Ok verified -> failwith (Hir.dump verified)

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let rec mirErasedRoot (value: MirValue) =
            match value.Kind with
            | MirLoadLocal root -> Some root
            | MirErasedPack(_, _, nested)
            | MirPass(_, _, _, _, nested) -> mirErasedRoot nested
            | _ -> None

        let forgeMirArguments (arguments: MirValue list) =
            match arguments with
            | [ first; ({ Kind = MirPass(index, mode, retires, cleanup, nested) } as second) ] ->
                match mirErasedRoot first with
                | Some root ->
                    [ first
                      { second with
                          Kind = MirPass(index, mode, retires, cleanup, { nested with Kind = MirLoadLocal root }) } ]
                | None -> arguments
            | values -> values

        let forgeMirValue (value: MirValue) =
            match value.Kind with
            | MirCall(target, arguments) ->
                { value with
                    Kind = MirCall(target, forgeMirArguments arguments) }
            | _ -> value

        let forgeTerminator =
            function
            | Some(MirReturn value) -> Some(MirReturn(forgeMirValue value))
            | Some(MirInvoke(target, arguments, success, failure)) ->
                Some(MirInvoke(target, forgeMirArguments arguments, success, failure))
            | Some(MirInvokePanic(target, arguments, success, panic)) ->
                Some(MirInvokePanic(target, forgeMirArguments arguments, success, panic))
            | terminator -> terminator

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirStoreLocal(local, value) ->
                                                            MirStoreLocal(local, forgeMirValue value)
                                                        | instruction -> instruction)
                                                Terminator = forgeTerminator block.Terminator }) }) })
                generic
        with
        | Error problem -> Assert.Equal("MIR033 conflicting call authority", problem)
        | Ok() -> failwith "forged MIR erased borrow reached accepted semantics"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged opaque constructors and hidden storage``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { i32 Value; func Read(self): i32 { return self.Value; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let context = Helpers.semanticContext ()

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let opaque = program.OpaqueInterfaces |> List.exactlyOne

        let owner =
            program.Bodies |> List.find (fun body -> body.FunctionId = opaque.FunctionId)

        let pack =
            owner.Statements
            |> List.pick (function
                | HirReturn(_, ({ Kind = HirOpaquePack _ } as value), _) -> Some value
                | _ -> None)

        let main =
            program.Bodies
            |> List.find (fun body -> body.FunctionId = program.MainFunctionId)

        let forgedConstructor =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements = HirExpressionStatement(pack, pack.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(
            Error "HIR050 invalid opaque static pack origin",
            Hir.verify (Helpers.builtins context) forgedConstructor
        )

        let forgedStorage =
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        if definition.TypeId = opaque.ImplementerTypeId then
                            { definition with
                                Fields =
                                    definition.Fields |> List.map (fun field -> { field with Type = opaque.TypeId }) }
                        else
                            definition) }

        Assert.Equal(
            Error "HIR050 invalid opaque static type position",
            Hir.verify (Helpers.builtins context) forgedStorage
        )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export opaque Token; export func Main(): i32 { return 42; }", "SEM177")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } func Open(): opaque Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM186")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } func Use(erased Reader reader): i32 { return 0; } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; } func Use(erased Reader reader): i32 { return reader.Read(); } export func Main(): i32 { let file = File { Value: 42 }; return Use(file); }",
                 "SEM195")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func Use(erased Reader reader): i32 { return reader.Read(); } export func Main(): i32 { return Use(File { Value: 42 }); }",
                 "SEM194")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } func Open(): erased Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM180")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; func Peek(self): i32 [pure, noalloc, no_panic, no_trap]; } func Use(erased Reader reader): i32 { return reader.Read(); } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; interface Clone { func Clone(self): Self [pure, noalloc, no_panic, no_trap]; } func Use(erased Clone value): i32 { return 0; } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; func OnlyPure(): i32 [pure] { return 1; } export func Main(): i32 { return 42; }",
                 "SEM196")>]
    [<InlineData("module Main; interface Reader { type Item; func Read(self): Self.Item; } func Open(): opaque Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM188")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } @must_drop struct File { i32 Value; func Read(self): i32 { return self.Value; } @cleanup func Close(take self) { return; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { return 42; }",
                 "SEM189")>]
    member _.``unproved opaque and erased shapes fail closed``(source: string, id: string) =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = id)
        | Ok _ -> failwith "unsupported boundary reached accepted semantics"

type PrimitiveMemoryTests() =
    let source =
        "module Main; func Widen(u8 value): usize { return usize.From(value); } func Add(usize left, usize right): usize { return left + right; } export func Main(): i32 { let wide = Widen(40); let total = Add(wide, 2); if total == 42 { return 42; } return 0; }"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``u8 and usize use the normal native compiler path``() =
        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("zext i8", artifact.LlvmText)
        Assert.Contains("add i64", artifact.LlvmText)
        Assert.Contains("icmp eq i64", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``u8 literal range fails closed``() =
        match Helpers.bind "module Main; func Bad(): u8 { return 256; } export func Main(): i32 { return 42; }" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM006")
        | Ok _ -> failwith "out-of-range u8 literal reached HIR"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``compiler-known view layouts are address-shaped and non-fabricable``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Shared(View[i32] value): i32 { return 42; } func Exclusive(change MutView[i32] value): i32 { return 42; } func Slice(Span[i32] value): i32 { return 42; } func Mutable(change MutableSpan[i32] value): i32 { return 42; } export func Main(): i32 { return 42; }"

        let builtins = Pipeline.builtins ready
        let unchecked = Pipeline.value ready
        let layouts = (Abi.plan Helpers.target ready |> Helpers.get).Layout.Types

        let sourcePoint = unchecked.SourcePoints.Head

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints = { sourcePoint with Index = -1 } :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourceBlocks =
                        unchecked.SourceBlocks
                        |> List.map (fun (functionId, blockId, count) ->
                            if functionId = sourcePoint.FunctionId && blockId = sourcePoint.BlockId then
                                functionId, blockId, System.Int32.MaxValue
                            else
                                functionId, blockId, count)
                    SourcePoints =
                        { sourcePoint with
                            Index = System.Int32.MaxValue }
                        :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints =
                        { sourcePoint with
                            Index = System.Int32.MaxValue }
                        :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        let localOrigin = unchecked.LocalOrigins.Head
        let forgedLocal = LocalId.create 999999

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourceLocals = (localOrigin.FunctionId, forgedLocal) :: unchecked.SourceLocals
                    LocalOrigins =
                        { localOrigin with
                            LocalId = forgedLocal }
                        :: unchecked.LocalOrigins }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    LocalOrigins =
                        match unchecked.LocalOrigins with
                        | origin :: rest ->
                            { origin with
                                LocalId = LocalId.create 999999 }
                            :: rest
                        | [] -> failwith "memory MIR has no local origins" }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints =
                        { sourcePoint with
                            BlockId = BlockId.create 999 }
                        :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        Assert.Equal(
            2,
            layouts
            |> List.filter (fun layout -> layout.Representation = PlannedAddress builtins.I32)
            |> List.length
        )

        Assert.Equal(
            2,
            layouts
            |> List.filter (fun layout -> layout.Representation = PlannedAddressCount builtins.I32)
            |> List.length
        )

        Assert.All(layouts, fun layout -> Assert.Equal(8, layout.Alignment))
        Assert.Equal<int list>([ 8; 8; 16; 16 ], layouts |> List.map _.Size |> List.sort)

        match
            Helpers.bind
                "module Main; func Forge(): View[i32] { return View[i32] { Value: 0 }; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM204")
        | Ok _ -> failwith "safe source fabricated View"

        for viewType in [ "View[Owner]"; "MutView[Owner]" ] do
            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ return take owner.Item; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM124")
            | Ok _ -> failwith $"{viewType} granted ownership of its underlying value"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ return owner.Item; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} implicitly transferred its underlying value"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ let stolen = owner.Item; return stolen; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} stored its underlying value as an owner"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ return match owner.Item {{ stolen => stolen, }}; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through a pattern"

            match
                Helpers.bind
                    $"module Main; union Option[T] {{ None, Some(T) }} @move_only struct Payload {{ i32 Value; }} struct Owner {{ Option[Payload] Item; }} func Steal({viewType} owner): Payload {{ if owner.Item is .Some(stolen) {{ return stolen; }} panic; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through an is-pattern"

            match
                Helpers.bind
                    $"module Main; union Option[T] {{ None, Some(T) }} @move_only struct Payload {{ i32 Value; }} struct Owner {{ Option[Payload] Item; }} func Steal({viewType} owner): Payload {{ return match true {{ true if owner.Item is .Some(stolen) => stolen, true => panic, false => panic, }}; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through a guarded pattern"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Forward(Payload value): Payload {{ return value; }} func Steal({viewType} owner): Payload {{ return Forward(owner.Item); }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through Look"

        match
            Helpers.bind
                "module Main; func FromInteger(usize address): View[i32] { return address; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | Ok _ -> failwith "usize fabricated a safe View address"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Box views read and mutate the original backing``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { i32 Value; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[Cell].Create(Cell { Value: 1 }); let shared = box.Get(); let before = shared.Value; var exclusive = box.GetMut(); exclusive.Value = 41; return before + exclusive.Value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("box_view", artifact.LlvmText)
        Assert.Contains("view_field", artifact.LlvmText)

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let liveShared =
            "module Main; struct Cell { i32 Value; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[Cell].Create(Cell { Value: 1 }); let shared = box.Get(); var exclusive = box.GetMut(); exclusive.Value = 41; return shared.Value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match liveShared |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong live View conflict: {problem}"
        | Ok _ -> failwith "MutView overlapped a live shared View"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``nested MutView field mutation writes the original backing``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Inner { i32 Value; } struct Outer { Inner Item; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[Outer].Create(Outer { Item: Inner { Value: 1 } }); var exclusive = box.GetMut(); exclusive.Item.Value = 42; return exclusive.Item.Value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        match
            Helpers.bind
                "module Main; struct Inner { i32 Value; } struct Outer { View[Inner] Item; } func Write(MutView[Outer] outer) { outer.Item.Value = 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "MutView wrote through a nested shared View"

        let nestedViewRoot =
            Helpers.tempSourcePackage
                "module Main; struct Inner { i32 Value; } struct Outer { MutView[Inner] Item; } func Write(MutView[Outer] outer) { outer.Item.Value = 42; } export func Main(): i32 { return 42; }"

        let nestedViewArtifact =
            Service.build (Path.Combine(nestedViewRoot, "buk.toml")) (Path.Combine(nestedViewRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run nestedViewArtifact.ExecutablePath)

type BorrowRelationTests() =
    let point value = PointId.create value
    let loan value = LoanId.create value
    let origin value = OriginId.create value

    let place local projections =
        { Root = LocalId.create local
          Projections = projections }

    let input points edges loans uses kills reservations accesses backings placeBackings invalidations =
        { Points = List.map point points
          Edges = edges |> List.map (fun (source, target) -> point source, point target)
          Loans = loans
          LoanUses = uses
          LoanKills = kills
          ChangeReservations = reservations
          Accesses = accesses
          Backings = backings
          PlaceBackings = placeBackings
          Invalidations = invalidations
          RegionChildren = []
          Marks = []
          BackingsAfterMarks = []
          Rewinds = [] }

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``NLL ends a shared loan at its last use across a loop``() =
        let root = place 1 []
        let borrowed = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 1; 2, 3 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                [ { Point = point 3
                    Place = root
                    Kind = WriteAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty solved.Errors
        Assert.Contains((borrowed, point 1), solved.LiveLoans)
        Assert.DoesNotContain((borrowed, point 3), solved.LiveLoans)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``backing and invalidation loans preserve distinct access laws``() =
        let root = place 1 []

        let solve kind access =
            let borrowed = loan 1

            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = kind
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                []
                []
                [ { Point = point 1
                    Place = root
                    Kind = access } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty((solve BackingLoan WriteAccess).Errors)
        Assert.NotEmpty((solve BackingLoan MoveAccess).Errors)
        Assert.NotEmpty((solve InvalidationLoan WriteAccess).Errors)
        Assert.Empty((solve InvalidationLoan ReadAccess).Errors)

        let composite =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = loan 2
                    Origin = origin 2
                    Place = root
                    Kind = InvalidationLoan
                    Point = point 0 } ]
                [ loan 1, point 1; loan 2, point 1 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Empty composite.Errors

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``overlap is field-sensitive but roots overlap every projection``() =
        let left = place 1 [ FieldProjection(FieldId.create 1) ]
        let right = place 1 [ FieldProjection(FieldId.create 2) ]
        let root = place 1 []

        Assert.False(Relations.placeOverlaps left right)
        Assert.True(Relations.placeOverlaps root left)

        let solved =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = left
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ loan 1, point 1 ]
                []
                []
                [ { Point = point 1
                    Place = right
                    Kind = WriteAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty solved.Errors

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``two-phase Change permits reads before activation and rejects them after``() =
        let root = place 1 []
        let change = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 2)
                    CompletedAt = Some(point 3) } ]
                [ { Point = point 1
                    Place = root
                    Kind = ReadAccess }
                  { Point = point 2
                    Place = root
                    Kind = ReadAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Contains((change, point 1), solved.ReservedChanges)
        Assert.Contains((change, point 2), solved.ActiveChanges)
        Assert.True(solved.Errors = [ ConflictingAccess(point 2, change, ReadAccess) ])

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``live backing rejects arena generation invalidation``() =
        let root = place 1 []
        let borrowed = loan 1
        let backing = BackingId.create 1
        let region = RegionId.create 1
        let generation = GenerationId.create 7

        let solved =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = backing
                    Region = region
                    Generation = generation } ]
                [ root, backing ]
                [ { Region = region
                    Generation = generation
                    Point = point 1 } ]
            |> Relations.solve

        Assert.True(solved.Errors = [ InvalidatedLiveBacking(point 1, borrowed, backing) ])

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``boundary descriptors normalize finite sources and reject movable self references``() =
        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        let parameter =
            { Root = ParameterRoot 0
              Path = [ "items" ] }

        let descriptor =
            RelationDescriptor.create
                [ SharedBorrow(result, [ parameter; receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        Assert.True(
            RelationDescriptor.relations descriptor =
                [ SharedBorrow(result, [ receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.False(RelationDescriptor.flatMapCanStoreInner false descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner true descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner false RelationDescriptor.independent)

        Assert.True(RelationDescriptor.create [ BackedBy(result, []) ] = Error [ EmptyBoundarySources result ])

        let invalidatedOnly =
            RelationDescriptor.create [ InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        let generationOnly =
            RelationDescriptor.create [ GenerationBound(result, receiver) ] |> Helpers.get

        Assert.False(RelationDescriptor.flatMapCanStoreInner false invalidatedOnly)
        Assert.False(RelationDescriptor.flatMapCanStoreInner false generationOnly)

        let field = { result with Path = [ "Value" ] }

        Assert.Equal(
            Error [ ConflictingBoundaryBorrow result ],
            RelationDescriptor.create [ ExclusiveBorrow(result, receiver); SharedBorrow(field, [ parameter ]) ]
        )

        let resetEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Reset parameter) ]
            |> Helpers.get

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Look ] resetEffect
        )

        Assert.Empty(RelationDescriptor.validateSignature false [ Change ] resetEffect)

        let releaseEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Release parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Take ] releaseEffect)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Change ] releaseEffect
        )

        let resetDependency =
            RelationDescriptor.create [ InvalidatedBy(result, Reset parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Look ] resetDependency)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``finite relation presentations normalize to exact atoms``() =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        let interface' =
            Helpers.parse
                "module Main; interface Lens { func Shared(self): Self [relation result = .SharedFrom(self)]; func Exclusive(change self): Self [relation result = .ExclusiveFrom(self)]; func SharedChange(change self): Self [relation result = .SharedUntilChange(self)]; func ExclusiveChange(change self): Self [relation result = .ExclusiveUntilChange(self)]; func Retained(take self): Self [relation result = .RetainedBy(self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get
            |> _.Interfaces
            |> List.exactlyOne

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        let expected =
            Map.ofList
                [ "Shared", [ SharedBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ]
                  "Exclusive", [ ExclusiveBorrow(result, receiver); BackedBy(result, [ receiver ]) ]
                  "SharedChange",
                  [ SharedBorrow(result, [ receiver ])
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "ExclusiveChange",
                  [ ExclusiveBorrow(result, receiver)
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "Retained", [ RetainedUntil(result, Release receiver) ] ]
            |> Map.map (fun _ relations -> RelationDescriptor.create relations |> Helpers.get)

        for method' in interface'.Methods do
            Assert.True(RelationDescriptor.refines expected[method'.Name] method'.Relations)

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .ExclusiveFrom(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .Unknown(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .SharedFrom(self) + .RetainedBy(self)]; } export func Main(): i32 { return 42; }")>]
    member _.``relation presentations reject invalid authority unknown names and composition``(source: string) =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.isError
        |> Assert.True

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``borrow explanation reports inferred presentation and normalized truth``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Lend(Span[Cell] values): Option[View[Cell]] { return values.GetChecked(0); } export func Main(): i32 { return 42; }"

        let explanation =
            Service.explainBorrow (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains("inferred presentation:", explanation)
        Assert.Contains("result.Some = .SharedFrom(parameter[0])", explanation)
        Assert.Contains("normalized truth:", explanation)
        Assert.Contains("source requirement:", explanation)
        Assert.Contains("none # body-bearing", explanation)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``versioned semantic reports share facts tests and fingerprinted fixes``() =
        let source =
            "module Main; union E { Bad } union Never {} union Option[T] { None, Some(T) } enum Choice { A, B, C } struct Cell { i32 Value; } interface LegacyLens { func Shared(self): Self [borrows(result, self), backed_by(result, self)]; } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { i32 Value; func Next(change self): Option[i32] { return Option[i32].None; } } conform Cursor to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; } func Lend(Span[Cell] values): Option[View[Cell]] [borrows(result.Some, values), backed_by(result.Some, values)] { return values.GetChecked(0); } func Identity[T](T value): T { return value; } func Fallible(take i32 value): i32 fails E { fail E.Bad; } func Forward(): i32 fails E { return Fallible(1) catch { error => fail error, }; } func UnitHelper() { return; } func Boolean(bool flag) { match flag { true => UnitHelper(), false => UnitHelper(), }; } func Merge(bool flag): i32 { var value = 0; if flag { value = 20; } else { value = 22; } return value; } func Ladder(Choice choice): i32 { if choice is .A { return 20; } else { if choice is .B { return 22; } else { return 0; } } } func Allocate(in: Allocator storage): i32 { return 0; } export func Main(): i32 { return Identity[i32](42); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for operation in [ "check"; "allocation"; "borrow"; "iterator"; "ownership"; "failure" ] do
            let report = Service.semanticReport operation manifest |> Helpers.get
            Assert.Equal(1, report.SchemaVersion)
            Assert.Equal(operation, report.Operation)
            Assert.NotEmpty(report.SourceFingerprint)
            Assert.Empty(report.Diagnostics)
            Assert.NotEmpty(report.Facts)

        let check = Service.semanticReport "check" manifest |> Helpers.get
        let fix = check.Fixes |> List.find (_.Id >> (=) "CAN004")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN001")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN002")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN003")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN005")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN006")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN007")
        Assert.Equal(3, check.Fixes |> List.filter (fun fix -> fix.Id = "CAN008") |> List.length)
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN009")

        let fixedSource =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix |> Helpers.get

        Assert.DoesNotContain("Identity[i32](42)", Encoding.UTF8.GetString fixedSource)
        Assert.Contains("\"schemaVersion\": 1", Service.renderSemanticReport check)

        let canonicalSource =
            Service.applySemanticFixes (Encoding.UTF8.GetBytes source) check.Fixes
            |> Helpers.get

        let canonicalRoot =
            Helpers.tempSourcePackage (Encoding.UTF8.GetString canonicalSource)

        Service.build (Path.Combine(canonicalRoot, "buk.toml")) (Path.Combine(canonicalRoot, "out"))
        |> Helpers.get
        |> ignore

        match Service.applySemanticFix (Encoding.UTF8.GetBytes(source + " ")) fix with
        | Error problem -> Assert.StartsWith("SVC003", problem)
        | Ok _ -> failwith "stale semantic fix was applied"

        let oldAllocator =
            "module Main; func Legacy(using Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Legacy(); }"

        let oldRoot = Helpers.tempSourcePackage oldAllocator

        let migration =
            Service.semanticReport "check" (Path.Combine(oldRoot, "buk.toml"))
            |> Helpers.get

        Assert.Contains(migration.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM148")
        let migrationFix = migration.Fixes |> List.exactlyOne
        Assert.Equal("CAN010", migrationFix.Id)

        let migrated =
            Service.applySemanticFix (Encoding.UTF8.GetBytes oldAllocator) migrationFix
            |> Helpers.get

        let migratedRoot = Helpers.tempSourcePackage (Encoding.UTF8.GetString migrated)

        Service.build (Path.Combine(migratedRoot, "buk.toml")) (Path.Combine(migratedRoot, "out"))
        |> Helpers.get
        |> ignore

        let tests = Service.semanticReport "test" manifest |> Helpers.get
        Assert.Equal("passed", tests.Tests |> List.exactlyOne |> _.Outcome)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``associated ItemRelation survives syntax binding HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable mirRelations = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            mirRelations <- mir.Interfaces.Head.AssociatedRelations
            mir)
        |> Helpers.get

        Assert.Equal(1, (Hir.value hir).Interfaces.Head.AssociatedRelations.Length)
        Assert.Equal(1, mirRelations.Length)

        match snd mirRelations.Head with
        | ExactRelation descriptor -> Assert.Empty(RelationDescriptor.relations descriptor)
        | ForwardedRelation -> failwith "Independent became Forwarded"

        let hirProgram = Hir.value hir

        let validApplication =
            hirProgram.Interfaces.Head.Methods.Head.RelationApplications.Head

        let forgeHirApplication application =
            { hirProgram with
                Interfaces =
                    hirProgram.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        RelationApplications = [ application ] }) }) }

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Name = "Missing" })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target =
                            { Root = ResultRoot
                              Path = [ "Missing" ] } })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target = { Root = ParameterRoot 99; Path = [] } })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Name = "Missing" } ] }) }) })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Target =
                                                          { Root = ResultRoot
                                                            Path = [ "Missing" ] } } ] }) }) })
            |> Result.isError
        )

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        for name, preset in
            [ "Independent", RelationDescriptor.independent
              "StableShared", RelationDescriptor.stableShared
              "SharedLend", RelationDescriptor.sharedLend
              "ExclusiveLend", RelationDescriptor.exclusiveLend ] do
            let bound =
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .{name}; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; }} export func Main(): i32 {{ return 42; }}"
                |> Helpers.get

            let expected = RelationDescriptor.apply result receiver preset |> Helpers.get
            let interface' = bound.Module.Interfaces.Head
            Assert.Equal(ExactRelation preset, snd interface'.AssociatedRelations.Head)
            Assert.Empty(RelationDescriptor.relations interface'.Methods.Head.Relations)
            let application = Assert.Single(interface'.Methods.Head.RelationApplications)
            Assert.Equal("ItemRelation", application.Name)

            Assert.Equal(
                expected,
                RelationDescriptor.apply application.Target application.Source preset
                |> Helpers.get
            )

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith ".Borrowed reached semantic relations"

        let lendingSource =
            "module Main; union Option[T] { None, Some(T) } view struct TestView { i32 Value; } interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { TestView Current; func Next(change Cursor self): Option[TestView] [borrows(result.Some, self), backed_by(result.Some, self), invalidated_by(result.Some, next_change(self))] { return Option[TestView].Some(self.Current); } } conform Cursor to Iterator { type Item = TestView; relation ItemRelation = .ExclusiveLend; } export func Main(): i32 { return 42; }"

        let lendingBound =
            Helpers.parse lendingSource
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let lendingProgram = lendingBound |> Hir.lower
        let targetFunction = lendingProgram.Conformances.Head.MethodBindings.Head |> snd

        let actual =
            lendingProgram.Bodies
            |> List.find (fun body -> body.FunctionId = targetFunction)
            |> _.Relations

        let expected =
            RelationDescriptor.apply
                { Root = ResultRoot; Path = [ "Some" ] }
                { Root = ReceiverRoot; Path = [] }
                RelationDescriptor.exclusiveLend
            |> Result.bind RelationDescriptor.receiverAsFirstParameter
            |> Helpers.get

        Assert.Equal(expected, actual)

        let lending = lendingProgram |> Hir.verify builtins |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    SourcePoints =
                        match mir.SourcePoints with
                        | point :: rest -> { point with Index = -1 } :: rest
                        | [] -> failwith "lending MIR has no source points" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    FunctionOrigins =
                        match mir.FunctionOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no function origins" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    LocalOrigins =
                        match mir.LocalOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no local origins" })
            |> Result.isError
        )

        Assert.True(
            lendingSource.Replace(".ExclusiveLend", ".Forwarded")
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.isError
        )

        let forwardingSource =
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } func Lend(Span[Cell] values): Option[View[Cell]] { return values.GetChecked(0); } struct Cursor { Span[Cell] Values; func Next(change self): Option[View[Cell]] { return Lend(self.Values); } } conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; } export func Main(): i32 { return 42; }"

        let forwarded =
            forwardingSource
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        let item = { Root = ResultRoot; Path = [] }

        let iterator =
            { Root = ReceiverRoot
              Path = [ "Values" ] }

        let forwardedDescriptor =
            RelationDescriptor.create [ SharedBorrow(item, [ iterator ]); BackedBy(item, [ iterator ]) ]
            |> Helpers.get

        Assert.True(
            forwarded.Conformances.Head.AssociatedRelations = [ "ItemRelation", ExactRelation forwardedDescriptor ]
        )

        let inferredForwarded =
            forwardingSource.Replace(
                "conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; }",
                "conform Cursor to Iterator;"
            )
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            inferredForwarded.Conformances.Head.AssociatedRelations
        )

        let aliasedForwarded =
            forwardingSource.Replace("return Lend(self.Values);", "let yielded = Lend(self.Values); return yielded;")
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        Assert.True(
            aliasedForwarded.Conformances.Head.AssociatedRelations =
                [ "ItemRelation", ExactRelation forwardedDescriptor ]
        )

        Assert.True(
            forwardingSource.Replace(
                "func Next(change self): Option[View[Cell]]",
                "func Next(change self): Option[View[Cell]] [borrows(result.Some, self.Values), backed_by(result.Some, self.Values), invalidated_by(result.Some, next_change(self.Values))]"
            )
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Conformances =
                        mir.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedRelations = [ "ItemRelation", ForwardedRelation ] }) })
            |> Result.isError
        )

        let unsupportedAssociated =
            RelationDescriptor.create [ Owned { Root = ResultRoot; Path = [] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Interfaces =
                        hirProgram.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) }
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) })
            |> Result.isError
        )

        for applied in [ "Self.Missing"; "Bogus.ItemRelation"; "ItemRelation"; "Self..ItemRelation" ] do
            match
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .Independent; func Next(change self): i32 [applies({applied}, result, self)]; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid associated relation application reached HIR"

        let lending =
            Helpers.parse
                "module Main; union Never { } union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Counter { i32 Value; func Next(change Counter self): Option[i32] fails Never { return Option[i32].None; } } conform Counter to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith "unrecognized relation descriptor reached semantics"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``function relation contracts bind authority and survive MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; interface Lending { func View(self): i32 [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))]; func Mut(change self): i32 [borrows(result, self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable methods = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            methods <- mir.Interfaces.Head.Methods
            mir)
        |> Helpers.get
        |> ignore

        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        Assert.True(
            RelationDescriptor.relations methods[0].Relations =
                [ SharedBorrow(result, [ receiver ])
                  BackedBy(result, [ receiver ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.True(RelationDescriptor.relations methods[1].Relations = [ ExclusiveBorrow(result, receiver) ])

        match
            Helpers.bind
                "module Main; func Bad(i32 value): i32 [borrows(result, missing)] { return value; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
        | Ok _ -> failwith "malformed boundary contract reached semantics"

        Helpers.bind
            "module Main; struct Cell { i32 Value; } func View(Cell value): i32 [borrows(result, value.Value)] { return value.Value; } export func Main(): i32 { return 42; }"
        |> Helpers.get
        |> ignore

        let casePathHir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } func View(Maybe value): Maybe [borrows(result.Some, value.Some)] { return value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        casePathHir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        for source in
            [ "module Main; struct Cell { i32 Value; } func Bad(Cell value): i32 [borrows(result, value.Missing)] { return value.Value; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(i32 value): i32 [applies(result, value)] { return value; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(change i32 left, change i32 right): i32 [borrows(result, left), borrows(result, right)] { return left; } export func Main(): i32 { return 42; }" ] do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid boundary contract reached semantics"

        let invalidRelations =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 99; Path = [] } ]) ]
            |> Helpers.get

        let validMir = hir |> Pipeline.lower builtins

        let invalidPathRelations =
            RelationDescriptor.create
                [ Owned
                      { Root = ResultRoot
                        Path = [ "Missing" ] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Bodies =
                        hirProgram.Bodies
                        |> List.map (fun body ->
                            if body.FunctionId = hirProgram.MainFunctionId then
                                { body with
                                    Relations = invalidPathRelations }
                            else
                                body) }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId then
                                    { function' with
                                        Relations = invalidRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId then
                                    { function' with
                                        Relations = invalidPathRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Iterator conformance infers exact protocol facts from Next``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let infer relation next =
            $"module Main; union Never {{}} union Option[T] {{ None, Some(T) }} struct Item {{ i32 Value; }} interface Iterator {{ type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; }} struct Cursor {{ Item Current; {next} }} conform Cursor to Iterator; export func Main(): i32 {{ return 42; }}"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value
            |> _.Conformances.Head.AssociatedRelations.Head
            |> snd
            |> fun actual -> Assert.Equal<AssociatedRelationValue>(ExactRelation relation, actual)

        infer
            RelationDescriptor.independent
            "func Next(change self): Option[Item] { return Option[Item].Some(Item { Value: 42 }); }"

        infer
            RelationDescriptor.stableShared
            "func Next(change self): Option[Item] [relation result.Some = .SharedFrom(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.sharedLend
            "func Next(change self): Option[Item] [relation result.Some = .SharedUntilChange(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.exclusiveLend
            "func Next(change self): Option[Item] [relation result.Some = .ExclusiveUntilChange(self)] { return Option[Item].Some(self.Current); }"

        let fallible =
            "module Main; union Never {} union Option[T] { None, Some(T) } union StepError { Failed } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { i32 Value; func Next(change self): Option[i32] fails StepError { return Option[i32].Some(self.Value); } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"
            |> Helpers.bind
            |> Helpers.get

        Assert.Equal(
            fallible.Module.Types |> List.find (_.Name >> (=) "StepError") |> _.TypeId,
            fallible.Module.Conformances.Head.AssociatedTypes |> List.item 1 |> snd
        )

        let ambiguous =
            "module Main; union Never {} union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { func Next(change self): Option[i32] { return Option[i32].None; } func Next(change self): Option[bool] { return Option[bool].None; } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"

        match Helpers.bind ambiguous with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM003")
        | Ok _ -> failwith "ambiguous Iterator Item was inferred"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``inferred infallible Iterator survives the native pipeline``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Never {} union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Counter { i32 Value; func Next(change self): Option[i32] { self.Value = self.Value + 1; return Option[i32].Some(self.Value); } } conform Counter to Iterator; export func Main(): i32 { var counter = Counter { Value: 41 }; let next = counter.Next(); return match next { .None => 0, .Some(value) => value, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``generic interface specialization applies exclusive ItemRelation``() =
        let prefix =
            "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; } struct Cursor { i32 Value; func Next(change Cursor self): i32 [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] { self.Value = self.Value + 1; return self.Value; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; }"

        let accepted =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); first; let second = T.Next(change value); second; return 2; } export func Main(): i32 { var cursor = Cursor { Value: 0 }; return Twice[Cursor](change cursor); }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); let second = T.Next(change value); first; second; return 2; } export func Main(): i32 { var cursor = Cursor { Value: 0 }; return Twice[Cursor](change cursor); }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics
                |> List.tryFind (fun diagnostic ->
                    diagnostic.Id = "SEM202"
                    && diagnostic.Message.Contains("source place 'value'")
                    && diagnostic.Message.Contains("yielded item 'first'"))
                |> Option.defaultWith (fun () ->
                    diagnostics |> List.map Diagnostics.render |> String.concat "\n" |> failwith)

            Assert.Equal("borrow", diagnostic.Stage)
            Assert.True(diagnostic.Range.IsSome)
            Assert.NotEmpty(diagnostic.Related)
            Assert.Contains("yielded item 'first'", diagnostic.Message)
            Assert.Contains(diagnostic.Notes, fun note -> note = "authenticated relation source: value")
            Assert.Contains(diagnostic.Notes, fun note -> note = "storage backing: value")
            Assert.Contains(diagnostic.Notes, fun note -> note.StartsWith "witness use: related source span")
            Assert.Contains(diagnostic.Notes, fun note -> note = "conflicting activation: primary source span")
            Assert.DoesNotContain(diagnostic.Notes, fun note -> note.Contains("solver point"))
        | Error problem -> failwith $"borrow conflict was not source-linked: {problem}"
        | Ok _ -> failwith "generic exclusive ItemRelation allowed a conflicting Next"

        let explanation =
            Service.explainBorrow (Path.Combine(rejectedRoot, "buk.toml")) |> Helpers.get

        Assert.Contains("source place 'value'", explanation)
        Assert.Contains("yielded item 'first'", explanation)
        Assert.Contains("authenticated relation source: value", explanation)
        Assert.Contains("storage backing: value", explanation)
        Assert.Contains("witness use: related source span", explanation)
        Assert.Contains("conflicting activation: primary source span", explanation)
        Assert.DoesNotContain("solver point", explanation)

        let acceptedExplanation =
            Service.explainBorrow (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains("normalized associated relations", acceptedExplanation)
        Assert.Contains("ItemRelation =", acceptedExplanation)
        Assert.Contains("ExclusiveBorrow", acceptedExplanation)

    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    [<InlineData(".SharedLend")>]
    member _.``generic interface applies shared and forwarded ItemRelation``(selection: string) =
        let prefix =
            $"module Main; view struct TestView {{ i32 Value; }} interface Iterator {{ relation ItemRelation = .Independent; func Next(change self): TestView [applies(Self.ItemRelation, result, self)]; }} struct Cursor {{ TestView Current; func Next(change Cursor self): TestView [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] {{ return self.Current; }} }} conform Cursor to Iterator {{ relation ItemRelation = {selection}; }}"

        let accepted =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); let snapshot = first.Value; let second = T.Next(change value); return snapshot + second.Value; } export func Main(): i32 { var cursor = Cursor { Current: TestView { Value: 21 } }; return Twice[Cursor](change cursor); }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); let second = T.Next(change value); return first.Value + second.Value; } export func Main(): i32 { var cursor = Cursor { Current: TestView { Value: 21 } }; return Twice[Cursor](change cursor); }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error problem -> failwith $"shared lending conflict was not source-linked: {problem}"
        | Ok _ -> failwith $"{selection} allowed a live item across the next Change"

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("reset", "Reset")>]
    [<InlineData("rewind", "Rewind")>]
    member _.``borrow diagnostics name arena generation invalidators``(event: string, operation: string) =
        let source =
            $"module Main; view struct TestView {{ i32 Value; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [invalidated_by(result, {event}(source))] {{ return TestView {{ Value: source.Value }}; }} func {operation}(change Cell source) [invalidated_by(source, {event}(source))] {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {operation}(change cell); return borrowed.Value; }}"

        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "SEM202")

            Assert.Contains($"conflicting {event} on source place 'cell'", diagnostic.Message)
            Assert.Contains("yielded item 'borrowed'", diagnostic.Message)
            Assert.True(diagnostic.Range.IsSome)
            Assert.NotEmpty(diagnostic.Related)
        | Error problem -> failwith $"{event} conflict was not source-linked: {problem}"
        | Ok _ -> failwith $"{event} accepted while a generation-bound item remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span checked access crosses HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union Option[T] { None, Some(T) } func Read(Span[i32] values, usize index): Option[View[i32]] [borrows(result.Some, values), backed_by(result.Some, values)] { let count = values.Count(); return values.GetChecked(index); } func Mut(change MutableSpan[i32] values, usize index): Option[MutView[i32]] [borrows(result.Some, values), backed_by(result.Some, values), invalidated_by(result.Some, next_change(values))] { let count = values.Count(); let shared = values.AsSpan(); return values.GetMutChecked(index); } func ListRead(List[i32] values, usize index): Option[View[i32]] [borrows(result.Some, values), backed_by(result.Some, values), invalidated_by(result.Some, next_change(values))] { return values.GetChecked(index); } func ListShape(change List[i32] values): usize { let count = values.Count(); let capacity = values.Capacity(); let empty = values.IsEmpty(); let shared = values.AsSpan(); shared.Count(); let mutable = values.AsMutableSpan(); mutable.Count(); return count + capacity; } export func Main(): i32 { return 42; }"

        Helpers.parse source
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_checked", artifact.LlvmText)
        Assert.Contains("list_span_address", artifact.LlvmText)

        match
            Helpers.bind
                "module Main; func Read(Span[i32] values, usize index): i32 { let item = values.GetChecked(index); return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "Span.GetChecked fabricated a non-Option result"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List Create owns contiguous capacity and reclaims it``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Run(in: Allocator storage): i32 fails AllocError { let values = List[i32].Create(4); if values.Count() == 0 { if values.Capacity() == 4 { if values.IsEmpty() { return 42; } } } return 1; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 2, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("list_capacity_value", artifact.LlvmText)
        Assert.Contains("call i32 @HeapFree", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List AddReserved initializes address backed Span elements``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); let selected = span.GetChecked(1); return match selected { .None => 0, .Some(value) => value.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("list_add_reserved", artifact.LlvmText)
        Assert.Contains("span_checked", artifact.LlvmText)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List Reserve grows captured storage and preserves elements``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.AddReserved(Cell { Value: 20 }); values.Reserve(2); values.AddReserved(Cell { Value: 22 }); let first = values.GetChecked(0); let second = values.GetChecked(1); let left = match first { .None => 0, .Some(value) => value.Value, }; let right = match second { .None => 0, .Some(value) => value.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("call ptr @HeapReAlloc", artifact.LlvmText)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List Add grows through captured storage``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Rejected[T,E] { T Value; E Error; } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Ignore() { return; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.Add(Cell { Value: 20 }) catch { _ => Ignore(), }; values.Add(Cell { Value: 22 }) catch { _ => Ignore(), }; let first = values.GetChecked(0); let second = values.GetChecked(1); let left = match first { .None => 0, .Some(value) => value.Value, }; let right = match second { .None => 0, .Some(value) => value.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("call ptr @HeapReAlloc", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``List mutation waits for checked View last use``() =
        let prefix =
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; }"

        let accepted =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 42 }); let item = values.GetChecked(0); let snapshot = match item { .None => 0, .Some(borrowed) => borrowed.Value, }; values.AddReserved(Cell { Value: 1 }); return snapshot; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let acceptedRoot = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(acceptedRoot, "buk.toml")) (Path.Combine(acceptedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 42 }); let item = values.GetChecked(0); values.AddReserved(Cell { Value: 1 }); return match item { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "List.AddReserved accepted while a checked View remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan checked mutation writes original backing``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func MutableShape(Option[MutView[Cell]] item): i32 { return 0; } func SharedShape(Option[View[Cell]] item): i32 { return 0; } func Write(MutView[Cell] item): i32 { item.Value = 42; return item.Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.AddReserved(Cell { Value: 1 }); var span = values.AsMutableSpan(); let selected = span.GetMutChecked(0); let changed = match selected { .None => 0, .Some(borrowed) => Write(borrowed), }; let shared = values.GetChecked(0); return match shared { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_element", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``source Span iterator lends address backed Views``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } interface Iterator { relation ItemRelation = .Independent; func Next(change self): Option[View[Cell]] [applies(Self.ItemRelation, result.Some, self)]; } func Lend(Span[Cell] values, usize index): Option[View[Cell]] { return values.GetChecked(index); } view struct CellSpanIterator { Span[Cell] Values; usize Index; func Next(change self): Option[View[Cell]] { let values = self.Values; let index = self.Index; self.Index = index + 1; return Lend(values, index); } } conform CellSpanIterator to Iterator { relation ItemRelation = .Forwarded; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); var iterator = CellSpanIterator { Values: span, Index: 0 }; let first = iterator.Next(); return match first { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(20, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span Iter advances a stable shared cursor``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); var iterator = span.Iter(); let first = iterator.Next(); let second = iterator.Next(); let left = match first { .None => 0, .Some(item) => item.Value, }; let right = match second { .None => 0, .Some(item) => item.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(62, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_next_cursor_count", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Iter lends stable shared Views``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); var span = values.AsMutableSpan(); var iterator = span.Iter(); let first = iterator.Next(); let second = iterator.Next(); let left = match first { .None => 0, .Some(item) => item.Value, }; let right = match second { .None => 0, .Some(item) => item.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(62, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Mut advances after exclusive item last use``() =
        let accepted =
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func MutableShape(Option[MutView[Cell]] item): i32 { return 0; } func SharedShape(Option[View[Cell]] item): i32 { return 0; } func Write(MutView[Cell] item, i32 value): i32 { item.Value = value; return item.Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 1 }); values.AddReserved(Cell { Value: 2 }); var span = values.AsMutableSpan(); var iterator = span.Mut(); let first = iterator.Next(); let changed = match first { .None => 0, .Some(item) => Write(item, 20), }; let second = iterator.Next(); let changedAgain = match second { .None => 0, .Some(item) => Write(item, 42), }; let shared = values.AsSpan(); let selected = shared.GetChecked(1); return match selected { .None => 0, .Some(item) => item.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            accepted.Replace(
                "let changed = match first { .None => 0, .Some(item) => Write(item, 20), }; let second = iterator.Next();",
                "let second = iterator.Next(); let changed = match first { .None => 0, .Some(item) => Write(item, 20), };"
            )

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "MutableSpan.Mut advanced while an exclusive item remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List Iter and Mut use the lending span cursors``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func SharedShape(Option[View[Cell]] item): i32 { return 0; } func MutableShape(Option[MutView[Cell]] item): i32 { return 0; } func Write(MutView[Cell] item): i32 { item.Value = item.Value + 1; return item.Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 41 }); var shared = values.Iter(); let first = shared.Next(); let observed = match first { .None => 0, .Some(item) => item.Value, }; var mutable = values.Mut(); let second = mutable.Next(); let changed = match second { .None => 0, .Some(item) => Write(item), }; return observed + changed; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(41, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List IntoIter transfers ordered owned items``() =
        let prefix =
            "module Main; union Option[T] { None, Some(T) } func Shape(Option[i32] item): i32 { return 0; }"

        let accepted =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(3); values.AddReserved(20); values.AddReserved(22); var iterator = take values.IntoIter(); let first = iterator.Next(); let second = iterator.Next(); let end = iterator.Next(); let left = match first { .None => 0, .Some(item) => item, }; let right = match second { .None => 0, .Some(item) => item, }; let finished = match end { .None => 0, .Some(item) => item, }; return left + right + finished; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("call i32 @HeapFree", artifact.LlvmText)

        let rejected =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(1); var iterator = take values.IntoIter(); return values.Count(); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "List.IntoIter left the transferred owner available"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``nested Copy fields mutate through Change places``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Inner { i32 Value; } struct Outer { Inner Item; } func Set(change Outer value) { value.Item.Value = 42; } export func Main(): i32 { var value = Outer { Item: Inner { Value: 0 } }; Set(change value); return value.Item.Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let aliasingRoot =
            Helpers.tempSourcePackage
                "module Main; struct Duo { i32 Left; i32 Right; } func Touch(change Duo value): i32 { value.Right = 42; return 1; } export func Main(): i32 { var value = Duo { Left: 0, Right: 0 }; value.Left = Touch(change value); return value.Right; }"

        let aliasingArtifact =
            Service.build (Path.Combine(aliasingRoot, "buk.toml")) (Path.Combine(aliasingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run aliasingArtifact.ExecutablePath)

        match
            Helpers.bind
                "module Main; struct Cell { i32 Value; } export func Main(): i32 { let value = Cell { Value: 0 }; value.Value = 42; return value.Value; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "immutable field assignment reached HIR"

        match
            Helpers.bind
                "module Main; @move_only struct Token { i32 Value; } struct Holder { Token Item; } func Replace(change Holder holder, take Token item) { holder.Item = item; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM203")
        | Ok _ -> failwith "non-Copy field replacement reached HIR"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``HIR and MIR independently reject non-Copy field stores``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; struct Token { i32 Value; } struct Holder { Token Item; } func Replace(change Holder holder, Token item) { holder.Item = item; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let makeTokenMoveOnly (definition: HirTypeDefinition) =
            if definition.Name = "Token" then
                { definition with MoveOnlyRoot = true }
            else
                definition

        let forgedHir =
            { hir with
                Types = hir.Types |> List.map makeTokenMoveOnly }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let validMir = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Types =
                            mir.Types
                            |> List.map (fun definition ->
                                if definition.Name = "Token" then
                                    { definition with MoveOnlyRoot = true }
                                else
                                    definition) })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``boundary return loans import into MIR NLL``() =
        let accepted =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value; }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let lower source =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let assertConflict source =
            let hir =
                source
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins

            match hir with
            | Error problem when problem.StartsWith("HIR053") -> ()
            | Error problem -> failwith $"unexpected HIR conflict {problem}: {source}"
            | Ok verified ->
                match
                    verified
                    |> Pipeline.lower builtins
                    |> Pipeline.tryAdmitSemanticGenericUnchecked id
                with
                | Error problem when problem.StartsWith("MIR061") -> ()
                | Error problem -> failwith $"unexpected MIR conflict {problem}: {source}"
                | Ok _ -> failwith $"expected imported boundary conflict: {source}"

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return borrowed.Value + cell.Value;"
        )
        |> assertConflict

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "let alias = borrowed; Edit(change cell); return alias.Value + cell.Value;"
        )
        |> assertConflict

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "var alias = borrowed; Edit(change cell); return alias.Value + cell.Value;"
        )
        |> assertConflict

        accepted
            .Replace(", no_panic, no_trap", "")
            .Replace(
                "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
                "Edit(change cell); return borrowed.Value + cell.Value;"
            )
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(change Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return cell.Value + borrowed.Value; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } interface Lending { func Borrow(Self source): TestView [borrows(result, source)]; func Edit(change Self source); } struct Cell { i32 Value; } conform Cell to Lending { func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) { source.Value = 42; } } func Use[T](change T source): i32 requires T: Lending { let borrowed = T.Borrow(source); T.Edit(change source); return borrowed.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; return Use[Cell](change cell); }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Read(TestView borrowed, change Cell source): i32 [pure, noalloc, no_panic, no_trap] { return borrowed.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; return Read(Borrow(cell), change cell); }"
        |> assertConflict

        for source in
            [ "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source): TestView [pure, noalloc, no_panic, no_trap] { return Borrow(source); } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source): TestView [pure, noalloc, no_panic, no_trap] { let borrowed = Borrow(source); return borrowed; } export func Main(): i32 { return 42; }" ] do
            match source |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Ok _ -> ()
            | Error problem -> failwith $"inferred call relation rejected: {problem}"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Identity(TestView value): TestView [pure, noalloc, no_panic, no_trap] { return value; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Identity(borrowed); Edit(change cell); return forwarded.Value; }"
        |> assertConflict

        let forwarded =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return source; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Forward(borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value; }"

        match forwarded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"forwarded relation rejected: {problem}"

        let forwardedRoot = Helpers.tempSourcePackage forwarded

        let forwardedArtifact =
            Service.build (Path.Combine(forwardedRoot, "buk.toml")) (Path.Combine(forwardedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run forwardedArtifact.ExecutablePath)

        let inferredForwarded =
            forwarded.Replace(
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)]",
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap]"
            )

        match inferredForwarded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred forwarding rejected: {problem}"

        inferredForwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let genericForwarded =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Identity[T](T value): T { return value; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Identity[TestView](borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value; }"

        let genericRoot = Helpers.tempSourcePackage genericForwarded

        let genericArtifact =
            Service.build (Path.Combine(genericRoot, "buk.toml")) (Path.Combine(genericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run genericArtifact.ExecutablePath)

        genericForwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let genericAlias =
            genericForwarded.Replace(
                "func Identity[T](T value): T { return value; }",
                "func Identity[T](T value): T { let alias = value; return alias; }"
            )

        let genericAliasRoot = Helpers.tempSourcePackage genericAlias

        let genericAliasArtifact =
            Service.build (Path.Combine(genericAliasRoot, "buk.toml")) (Path.Combine(genericAliasRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run genericAliasArtifact.ExecutablePath)

        let projectedGenericRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } view struct Holder[T] { T Item; } func Get[T](Holder[T] holder): T { return holder.Item; } export func Main(): i32 { let holder = Holder[TestView] { Item: TestView { Value: 42 } }; let picked = Get[TestView](holder); return picked.Value; }"

        let projectedGenericArtifact =
            Service.build (Path.Combine(projectedGenericRoot, "buk.toml")) (Path.Combine(projectedGenericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run projectedGenericArtifact.ExecutablePath)

        let changedGenericRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } func Identity[T](change T value): T { return value; } export func Main(): i32 { var value = TestView { Value: 42 }; return Identity[TestView](change value).Value; }"

        let changedGenericArtifact =
            Service.build (Path.Combine(changedGenericRoot, "buk.toml")) (Path.Combine(changedGenericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run changedGenericArtifact.ExecutablePath)

        let initializedChangeRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } func Identity(change TestView value): TestView { var unrelated = 0; return value; } export func Main(): i32 { var value = TestView { Value: 42 }; let result = Identity(change value); return result.Value; }"

        let initializedChangeArtifact =
            Service.build (Path.Combine(initializedChangeRoot, "buk.toml")) (Path.Combine(initializedChangeRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run initializedChangeArtifact.ExecutablePath)

        let ownedSeverRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Detach(TestView ignored): TestView { return TestView { Value: 42 }; } func Edit(change Cell source) { source.Value = 1; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let detached = Detach(borrowed); Edit(change cell); return detached.Value; }"

        let ownedSeverArtifact =
            Service.build (Path.Combine(ownedSeverRoot, "buk.toml")) (Path.Combine(ownedSeverRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run ownedSeverArtifact.ExecutablePath)

        let dishonest =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Wrong(TestView left, TestView right): TestView [borrows(result, left)] { return right; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins

        match dishonest with
        | Error problem when problem.StartsWith("HIR053") -> ()
        | Error problem -> failwith $"wrong dishonest-summary firewall: {problem}"
        | Ok _ -> failwith "dishonest body relation summary reached MIR"

        let inferredIdentity =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Identity(TestView value): TestView { return value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let inferredRelations =
            inferredIdentity
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.ResultType <> builtins.I32)
            |> _.Relations
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            inferredRelations
        )

        let assertHirSummaryRejected source =
            let result =
                source
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins

            match result with
            | Error problem when problem.StartsWith("HIR053") -> ()
            | Error problem -> failwith $"wrong irreducible-summary firewall: {problem}"
            | Ok _ -> failwith "irreducible view summary reached MIR"

        let mutableInference =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Mutable(TestView source): TestView { var alias = source; return alias; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let mutableRelations =
            mutableInference
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.ResultType <> builtins.I32)
            |> _.Relations
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            mutableRelations
        )

        let aggregateInference =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrap(TestView source): Holder { return Holder { Item: source }; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let aggregateRelations =
            aggregateInference
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.ResultType <> builtins.I32)
            |> _.Relations
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [ "Item" ] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            aggregateRelations
        )

        for source in
            [ "module Main; view struct TestView { i32 Value; } union Holder { Empty, Item(TestView) } func Wrap(TestView source): Holder { return Holder.Item(source); } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } union Holder { Empty, Item(TestView) } func Pick(Holder source): TestView { return match source { .Empty => TestView { Value: 42 }, .Item(item) => item, }; } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } func Make(): TestView { return TestView { Value: 42 }; } func Forward(): TestView { let made = Make(); return made; } export func Main(): i32 { return Forward().Value; }"
              "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrap(TestView source): Holder { return Holder { Item: source }; } func Forward(TestView source): Holder { let holder = Wrap(source); return holder; } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source, bool again): TestView { if again { return Forward(source, false); } return Borrow(source); } export func Main(): i32 { return 42; }" ] do
            match source |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Ok _ -> ()
            | Error problem -> failwith $"sum/match relation inference rejected: {problem}"

        Helpers.parse
            "module Main; view struct TestView { i32 Value; } func Make(): TestView { let value = TestView { Value: 42 }; return value; } export func Main(): i32 { return 42; }"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> ignore

        "module Main; view struct TestView { i32 Value; } func Pick(change TestView left, change TestView right): TestView { if true { return left; } return right; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Rewrite(change Holder holder, TestView replacement): TestView { holder.Item = replacement; return holder.Item; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; union E { Bad } view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Rewrite(change Holder holder): i32 fails E { holder.Item = TestView { Value: 1 }; fail E.Bad; } func Hidden(change Holder holder): TestView { let ignored = Rewrite(change holder) catch { .Bad => 0, }; return holder.Item; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Left; TestView Right; } func Duplicate(change TestView source): Pair { return Pair { Left: source, Right: source }; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrong(TestView left, TestView right): Holder [borrows(result.Item, left)] { return Holder { Item: right }; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } interface Choose { func Choose(Self left, TestView right): TestView [borrows(result, left)]; } conform Holder to Choose { func Choose(Holder left, TestView right): TestView [borrows(result, left)] { return right; } } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        let twoSourceIdentity =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func First(TestView left, TestView right): TestView { return left; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let forgedSource =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 1; Path = [] } ]) ]
            |> Helpers.get

        match
            twoSourceIdentity
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations = forgedSource }
                            else
                                function') })
        with
        | Error _ -> ()
        | Ok _ -> failwith "forged direct source admitted"

        let aggregateForgery =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrap(TestView left, TestView right): Holder { return Holder { Item: left }; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let forgedAggregateSource =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [ "Item" ] }, [ { Root = ParameterRoot 1; Path = [] } ]) ]
            |> Helpers.get

        match
            aggregateForgery
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations = forgedAggregateSource }
                            else
                                function') })
        with
        | Error _ -> ()
        | Ok _ -> failwith "forged aggregate source admitted"

        let terminatorMutation =
            Helpers.parse
                "module Main; union E { Bad } view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Observe(Holder holder): i32 fails E { return holder.Item.Value; } func Identity(change Holder holder): TestView { let ignored = Observe(holder) catch { .Bad => 0, }; return holder.Item; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let changeArgument (value: MirValue) =
            match value.Kind with
            | MirPass(index, Look, retires, disarm, nested) ->
                { value with
                    Kind = MirPass(index, Change, retires, disarm, nested) }
            | MirPass _ -> value
            | _ ->
                { value with
                    Kind = MirPass(0, Change, false, None, value) }

        let changeTerminator =
            function
            | MirInvoke(target, arguments, success, failure) ->
                MirInvoke(target, arguments |> List.map changeArgument, success, failure)
            | MirInvokeNoPanic(target, arguments, success) ->
                MirInvokeNoPanic(target, arguments |> List.map changeArgument, success)
            | MirInvokePanic(target, arguments, success, panic) ->
                MirInvokePanic(target, arguments |> List.map changeArgument, success, panic)
            | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                MirInvokeFailurePanic(target, arguments |> List.map changeArgument, success, failure, panic)
            | terminator -> terminator

        let terminatorForgery =
            terminatorMutation
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                function'.ResultType <> builtins.I32
                                && function'.Parameters |> List.exists (fun parameter -> parameter.Mode = Change)
                            then
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Terminator = block.Terminator |> Option.map changeTerminator }) }
                            elif function'.ResultType = builtins.I32 && function'.Parameters.Length = 1 then
                                { function' with
                                    Parameters =
                                        function'.Parameters
                                        |> List.map (fun parameter -> { parameter with Mode = Change }) }
                            else
                                function') })

        match terminatorForgery with
        | Error problem when problem.StartsWith("MIR062") -> ()
        | Error problem -> failwith $"wrong terminator-mutation firewall: {problem}"
        | Ok _ -> failwith "terminator-side Change mutation authenticated an exclusive return"

        forwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let inferredCallForwarding =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Forward2(Cell source): TestView { return Forward1(source); } func Forward1(Cell source): TestView { return Borrow(source); } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let forwarded = Forward2(cell); Edit(change cell); return forwarded.Value; }"

        inferredCallForwarding |> assertConflict

        match
            inferredCallForwarding.Replace(
                "Edit(change cell); return forwarded.Value;",
                "let snapshot = forwarded.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred call forwarding rejected after last use: {problem}"

        let inferredMatch =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(TestView left, TestView right, bool first): TestView { let selected = match first { true => left, false => right, }; return selected; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; let right = Cell { Value: 1 }; let leftView = Borrow(left); let rightView = Borrow(right); let selected = Select(leftView, rightView, true); Edit(change left); return selected.Value; }"

        inferredMatch |> assertConflict

        match
            inferredMatch.Replace(
                "Edit(change left); return selected.Value;",
                "let snapshot = selected.Value; Edit(change left); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred match relation rejected after last use: {problem}"

        let inferredCatch =
            "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Maybe(TestView source): TestView fails E { if false { fail E.Bad; } return source; } func Recover(TestView success, TestView fallback): TestView { let recovered = Maybe(success) catch { .Bad => fallback, }; return recovered; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let fallback = Cell { Value: 1 }; let borrowed = Borrow(cell); let fallbackView = Borrow(fallback); let recovered = Recover(borrowed, fallbackView); Edit(change cell); return recovered.Value; }"

        inferredCatch |> assertConflict

        match
            inferredCatch.Replace(
                "Edit(change cell); return recovered.Value;",
                "let snapshot = recovered.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred catch relation rejected after last use: {problem}"

        for unwrap in
            [ "func Unwrap(TestView source): TestView { return match Wrap(source) { .Empty => source, .Item(item) => item, }; }"
              "func Unwrap(TestView source): TestView { let holder = Wrap(source); return match holder { .Empty => source, .Item(item) => item, }; }" ] do
            $"module Main; view struct TestView {{ i32 Value; }} union Holder {{ Empty, Item(TestView) }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} func Wrap(TestView source): Holder {{ return Holder.Item(source); }} {unwrap} func Edit(change Cell source) {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let unwrapped = Unwrap(Borrow(cell)); Edit(change cell); return unwrapped.Value; }}"
            |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(i32 left, i32 right, bool first): TestView { let selected = match first { true => left, false => right, }; return Lend(selected); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; let right = Cell { Value: 1 }; let selected = Select(left.Value, right.Value, true); Edit(change left); return selected.Value; }"
        |> assertConflict

        for source in
            [ "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(TestView source, bool first): TestView { return match first { true => source, false => panic, }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let selected = Select(Borrow(cell), true); Edit(change cell); return selected.Value; }"
              "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Recover(TestView fallback): TestView { return (fail E.Bad) catch { .Bad => fallback, }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let recovered = Recover(Borrow(cell)); Edit(change cell); return recovered.Value; }"
              "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(i32 source, bool first): TestView fails E { return Lend(match first { true => source, false => fail E.Bad, }); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let selected = Select(cell.Value, true) catch { .Bad => TestView { Value: 0 }, }; Edit(change cell); return selected.Value; }"
              "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Keep(bool ignored, TestView fallback): TestView { return fallback; } func Recover(TestView fallback): TestView { return Keep((fail E.Bad == true) catch { .Bad => false, }, fallback); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let recovered = Recover(Borrow(cell)); Edit(change cell); return recovered.Value; }" ] do
            source |> assertConflict

        for joined, alias in
            [ "view struct Pair { TestView Item; } func Select(Pair alias, TestView other, bool first): TestView { let joined = match first { true => alias, false => Pair { Item: other }, }; return joined.Item; }",
              "Pair { Item: Borrow(left) }"
              "union Pair { Item(TestView) } func Select(Pair alias, TestView other, bool first): TestView { let joined = match first { true => alias, false => Pair.Item(other), }; return match joined { .Item(item) => item, }; }",
              "Pair.Item(Borrow(left))" ] do
            let source =
                $"module Main; view struct TestView {{ i32 Value; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} {joined} func Edit(change Cell source) {{ source.Value = 42; }} export func Main(): i32 {{ var left = Cell {{ Value: 0 }}; var right = Cell {{ Value: 1 }}; let alias = {alias}; let selected = Select(alias, Borrow(right), true); Edit(change left); return selected.Value; }}"

            source |> assertConflict
            source.Replace("Edit(change left)", "Edit(change right)") |> assertConflict

        let projectedScalarJoin =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Item; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(Pair alias, i32 other, bool first): TestView { let joined = match first { true => alias, false => Pair { Item: alias.Item, Other: other }, }; return Lend(joined.Other); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let alias = Pair { Item: Borrow(left), Other: left.Value }; let selected = Select(alias, right.Value, true); Edit(change left); return selected.Value; }"

        projectedScalarJoin |> assertConflict

        projectedScalarJoin.Replace("Edit(change left)", "Edit(change right)")
        |> assertConflict

        let fatalGuard =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(TestView unreachable, TestView reachable, bool first): TestView { return match first { true if panic => unreachable, true => reachable, false => reachable, }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let leftView = Borrow(left); let rightView = Borrow(right); let selected = Select(leftView, rightView, true); Edit(change left); return selected.Value; }"

        match fatalGuard |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"fatal match guard invented a loan: {problem}"

        fatalGuard.Replace("Edit(change left)", "Edit(change right)") |> assertConflict

        let fatalPrefix =
            "module Main; union E { Bad } view struct TestView { i32 Value; } func Keep(i32 left, i32 right): TestView { return TestView { Value: 0 }; } func Dead(TestView fallback): TestView { return Keep(panic, fail E.Bad) catch { .Bad => fallback, }; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        let dead = fatalPrefix.Bodies |> List.find (fun body -> body.Parameters.Length = 1)
        Assert.Empty(RelationDescriptor.relations dead.Relations)

        let scalarJoin =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(i32 left, i32 right, bool first): TestView { let selected = match first { true => left, false => right, }; return Lend(selected); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        for forged in
            [ [ Owned { Root = ResultRoot; Path = [] } ]
              [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ] ] do
            match
                scalarJoin
                |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.Parameters.Length = 3 then
                                    { function' with
                                        Relations = RelationDescriptor.create forged |> Helpers.get }
                                else
                                    function') })
            with
            | Error problem when problem.StartsWith("MIR062") -> ()
            | Error problem -> failwith $"wrong scalar-join summary firewall: {problem}"
            | Ok _ -> failwith "forged scalar-join summary admitted"

        let inferredGenericCall =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Identity[T](T value): T { return value; } func Through[T](T value): T { let forwarded = Identity[T](value); return forwarded; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Through[TestView](borrowed); Edit(change cell); return forwarded.Value; }"

        inferredGenericCall |> assertConflict

        match
            inferredGenericCall.Replace(
                "Edit(change cell); return forwarded.Value;",
                "let snapshot = forwarded.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.instantiate
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred generic call rejected after last use: {problem}"

        let inferredGenericScc =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Rotate[T](T left, T right, bool recurse): T { if recurse { return Rotate[T](right, left, false); } return left; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let selected = Rotate[TestView](Borrow(left), Borrow(right), true); Edit(change left); return selected.Value; }"

        inferredGenericScc |> assertConflict

        inferredGenericScc.Replace("Edit(change left)", "Edit(change right)")
        |> assertConflict

        match
            inferredGenericScc.Replace(
                "Edit(change left); return selected.Value;",
                "let snapshot = selected.Value; Edit(change left); return snapshot;"
            )
            |> lower
            |> Pipeline.instantiate
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred generic SCC rejected after last use: {problem}"

        forwarded.Replace(
            "let forwarded = Forward(borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "let alias = borrowed; let forwarded = Forward(alias); Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let weakened =
            forwarded.Replace(
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)]",
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, backed_by(result, source)]"
            )
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins

        match weakened with
        | Error problem when problem.StartsWith("HIR053") -> ()
        | Error problem -> failwith $"wrong weakened-summary firewall: {problem}"
        | Ok _ -> failwith "weakened body relation summary reached MIR"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [backed_by(result, source), invalidated_by(result, next_change(source))] { return TestView { Value: source.Value }; } func Forward(TestView source): TestView [backed_by(result, source)] { return source; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Forward(borrowed); Edit(change cell); return forwarded.Value; }"
        |> assertConflict

        let downgraded =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(change Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Downgrade(TestView source): TestView [borrows(result, source)] { return source; } export func Main(): i32 { var cell = Cell { Value: 42 }; let exclusive = Borrow(change cell); let shared = Downgrade(exclusive); return shared.Value; }"

        match downgraded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive downgrade rejected: {problem}"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source): TestView [borrows(result, source.Value)] { return Borrow(source); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(Pair pair): TestView [borrows(result, pair)] { return pair.Borrowed; } func Escape(Cell source): TestView [borrows(result, source)] { let pair = Borrow(source); return Pick(pair); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(Pair pair): TestView [borrows(result, pair)] { return pair.Borrowed; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let picked = Pick(pair); Edit(change cell); return picked.Value; }"
        |> assertConflict

        let projectedForward =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(Pair pair): TestView [borrows(result, pair.Borrowed)] { return pair.Borrowed; } export func Main(): i32 { let cell = Cell { Value: 42 }; let pair = Borrow(cell); let picked = Pick(pair); return picked.Value; }"

        projectedForward
        |> lower
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Ref(i32 value): TestView [borrows(result, value)] { return TestView { Value: value }; } func Escape(Cell source): TestView [borrows(result, source)] { let pair = Borrow(source); return Ref(pair.Other); } export func Main(): i32 { return 42; }"
        |> assertConflict

        let extractedView =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let inner = pair.Borrowed; Edit(change cell); return inner.Value; }"

        extractedView |> assertConflict

        match
            extractedView.Replace(
                "let inner = pair.Borrowed; Edit(change cell); return inner.Value;",
                "let snapshot = pair.Other; Edit(change cell); return snapshot + cell.Value;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"scalar aggregate projection rejected: {problem}"

        "module Main; view struct TestView[T] { T Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView[i32] [borrows(result, source)] { return TestView[i32] { Value: source.Value }; } func Escape(Cell source): i32 fails TestView[i32] [borrows(result, source)] { fail Borrow(source); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Wrap(TestView value): Holder [pure, noalloc, no_panic, no_trap] { return Holder { Item: value }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let holder = Wrap(borrowed); Edit(change cell); return holder.Item.Value; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } union Holder { Empty, Item(TestView) } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Wrap(TestView value): Holder [pure, noalloc, no_panic, no_trap] { return Holder.Item(value); } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let holder = Wrap(borrowed); Edit(change cell); return match holder { .Empty => cell.Value, .Item(item) => item.Value + cell.Value, }; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Observe(Holder holder, change Cell source): i32 [pure, noalloc, no_panic, no_trap] { return holder.Item.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); return Observe(Holder { Item: borrowed }, change cell); }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } struct Store { Holder Saved; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Save(Holder holder, change Store store): i32 [pure, noalloc, no_panic, no_trap] { store.Saved = holder; return 0; } export func Main(): i32 { let cell = Cell { Value: 0 }; var store = Store { Saved: Holder { Item: TestView { Value: 0 } } }; let borrowed = Borrow(cell); return Save(Holder { Item: borrowed }, change store); }"
        |> assertConflict

        for binding in [ "let"; "var" ] do
            $"module Main; view struct TestView {{ i32 Value; }} view struct Holder {{ TestView Item; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {binding} holder = Holder {{ Item: borrowed }}; Edit(change cell); return holder.Item.Value; }}"
            |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } export func Main(): i32 { let cell = Cell { Value: 0 }; var holder = Holder { Item: TestView { Value: 0 } }; holder.Item = Borrow(cell); return holder.Item.Value; }"
        |> assertConflict

        let backingOnly =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, backed_by(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Edit(change cell); return borrowed.Value + cell.Value; }"

        match backingOnly |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"backing-only mutation rejected: {problem}"

        backingOnly
            .Replace(
                "func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; }",
                "func Consume(take Cell source): i32 [pure, noalloc, no_panic, no_trap] { return source.Value; }"
            )
            .Replace(
                "Edit(change cell); return borrowed.Value + cell.Value;",
                "let consumed = Consume(take cell); return borrowed.Value + consumed;"
            )
        |> assertConflict

        let invalidatedByChange =
            backingOnly.Replace(
                "backed_by(result, source)",
                "backed_by(result, source), invalidated_by(result, next_change(source))"
            )

        invalidatedByChange |> assertConflict

        match
            invalidatedByChange.Replace(
                "Edit(change cell); return borrowed.Value + cell.Value;",
                "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"next-change remained live after last use: {problem}"

        for event, operation, otherEvent, otherOperation in
            [ "reset", "Reset", "rewind", "Rewind"
              "rewind", "Rewind", "reset", "Reset"
              "release", "Release", "reset", "Reset" ] do
            let mode = if event = "release" then "take" else "change"
            let otherMode = if otherEvent = "release" then "take" else "change"

            let eventSource =
                $"module Main; view struct TestView {{ i32 Value; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [invalidated_by(result, {event}(source))] {{ return TestView {{ Value: source.Value }}; }} func {operation}({mode} Cell source) [invalidated_by(source, {event}(source))] {{ }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {operation}({mode} cell); return borrowed.Value; }}"

            eventSource |> assertConflict

            let afterLastUse =
                eventSource.Replace(
                    $"{operation}({mode} cell); return borrowed.Value;",
                    $"let snapshot = borrowed.Value; {operation}({mode} cell); return snapshot;"
                )
                |> lower
                |> Pipeline.tryAdmitSemanticGenericUnchecked id

            match afterLastUse with
            | Ok _ -> ()
            | Error problem -> failwith $"{event} remained live after last use: {problem}"

            let inverseEvent =
                eventSource
                    .Replace($"func {operation}", $"func {otherOperation}")
                    .Replace($"({mode} Cell source)", $"({otherMode} Cell source)")
                    .Replace($"{operation}({mode} cell)", $"{otherOperation}({otherMode} cell)")
                    .Replace(
                        $"invalidated_by(source, {event}(source))",
                        $"invalidated_by(source, {otherEvent}(source))"
                    )
                |> lower
                |> Pipeline.tryAdmitSemanticGenericUnchecked id

            match inverseEvent with
            | Ok _ -> ()
            | Error problem -> failwith $"{event} dependency confused with {otherEvent}: {problem}"

        let resetOnly =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Edit(change cell); return borrowed.Value; }"

        match resetOnly |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"reset dependency confused with ordinary Change: {problem}"

        let retainedRelease =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [retained_until(result, release(source))] { return TestView { Value: source.Value }; } func Release(take Cell source) [invalidated_by(source, release(source))] { } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Release(take cell); return borrowed.Value; }"

        retainedRelease |> assertConflict

        let generationReset =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [generation_bound(result, source)] { return TestView { Value: source.Value }; } func Reset(change Cell source) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value; }"

        generationReset |> assertConflict

        let resetAuthority =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change Cell source) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Reset(change cell); return snapshot; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forgeResetEffect transform =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ParameterRoot _ }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    Relations = transform function'.Relations }
                            else
                                function') })

        match forgeResetEffect (fun _ -> RelationDescriptor.independent) with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong deleted-effect firewall: {problem}"
        | Ok _ -> failwith "deleted reset effect crossed MIR authority"

        match
            forgeResetEffect (fun relations ->
                RelationDescriptor.relations relations
                |> List.map (function
                    | InvalidatedBy(target, Reset source) -> InvalidatedBy(target, Rewind source)
                    | relation -> relation)
                |> RelationDescriptor.create
                |> Helpers.get)
        with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong retagged-effect firewall: {problem}"
        | Ok _ -> failwith "retagged reset effect crossed MIR authority"

        let forgeResetDependency transform =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ResultRoot }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    Relations = transform function'.Relations }
                            else
                                function') })

        match forgeResetDependency (fun _ -> RelationDescriptor.independent) with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong deleted-dependency firewall: {problem}"
        | Ok _ -> failwith "deleted reset dependency crossed MIR authority"

        match
            forgeResetDependency (fun relations ->
                RelationDescriptor.relations relations
                |> List.map (function
                    | InvalidatedBy(target, Reset source) -> InvalidatedBy(target, Rewind source)
                    | relation -> relation)
                |> RelationDescriptor.create
                |> Helpers.get)
        with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong retagged-dependency firewall: {problem}"
        | Ok _ -> failwith "retagged reset dependency crossed MIR authority"

        let renamedEffect =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ParameterRoot _ }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    FunctionId = FunctionId.create 999999 }
                            else
                                function') })

        match renamedEffect with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong renamed-effect firewall: {problem}"
        | Ok _ -> failwith "renamed reset effect crossed MIR identity authority"

        let unexportedReset =
            Helpers.parse
                "module Main; struct Cell { i32 Value; } func Reset(change Cell source) [invalidated_by(source, reset(source))] { } func Forward(change Cell source) { Reset(change source); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match unexportedReset with
        | Error problem when problem.StartsWith("MIR064") -> ()
        | Error problem -> failwith $"wrong unexported-event firewall: {problem}"
        | Ok _ -> failwith "unexported reset wrapper reached callers"

        let transferredRelease export =
            $"module Main; @move_only struct Cell {{ i32 Value; }} func Release(take Cell source) [invalidated_by(source, release(source))] {{ }} func Forward(take Cell source) {export} {{ let owned = source; Release(take owned); }} export func Main(): i32 {{ return 42; }}"
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match transferredRelease "" with
        | Error problem when problem.StartsWith("MIR064") -> ()
        | Error problem -> failwith $"wrong transferred-release firewall: {problem}"
        | Ok _ -> failwith "unexported transferred release reached callers"

        match transferredRelease "[invalidated_by(source, release(source))]" with
        | Ok _ -> ()
        | Error problem -> failwith $"exported transferred release was rejected: {problem}"

        match
            "module Main; @move_only struct Cell { i32 Value; } union Holder { Empty, Item(Cell) } func Release(take Cell source): i32 [invalidated_by(source, release(source))] { return 0; } func Forward(take Holder source): i32 [invalidated_by(source.Item.Item1, release(source.Item.Item1))] { return match source { .Empty => 0, .Item(item) => Release(take item), }; } export func Main(): i32 { return 42; }"
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"union-payload event export was rejected: {problem}"

        let familyAuthority =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source), retained_until(result, release(source))] { return TestView { Value: source.Value }; } func Escape(Cell source, i32 ignored): TestView [borrows(result, source), retained_until(result, release(source))] { return Borrow(source); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let familyForgery =
            familyAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations =
                                        RelationDescriptor.relations function'.Relations
                                        |> List.map (function
                                            | RetainedUntil(target, Release source) ->
                                                InvalidatedBy(target, Release source)
                                            | relation -> relation)
                                        |> RelationDescriptor.create
                                        |> Helpers.get }
                            else
                                function') })

        match familyForgery with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong family-authority firewall: {problem}"
        | Ok _ -> failwith "retention provenance authenticated as invalidation"

        for nativeSource, liveSource in
            [ "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset[T](change T source) [invalidated_by(source, reset(source))] { } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Reset[Cell](change cell); return snapshot; }",
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset[T](change T source) [invalidated_by(source, reset(source))] { } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); Reset[Cell](change cell); return borrowed.Value; }"
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } interface Resettable { func Reset(change self) [invalidated_by(self, reset(self))]; } conform Cell to Resettable { func Reset(change self) [invalidated_by(self, reset(self))] { } } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Apply[T](change T source) [invalidated_by(source, reset(source))] requires T: Resettable { T.Reset(change source); } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Apply[Cell](change cell); return snapshot; }",
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } interface Resettable { func Reset(change self) [invalidated_by(self, reset(self))]; } conform Cell to Resettable { func Reset(change self) [invalidated_by(self, reset(self))] { } } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Apply[T](change T source) [invalidated_by(source, reset(source))] requires T: Resettable { T.Reset(change source); } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); Apply[Cell](change cell); return borrowed.Value; }" ] do
            let nativeRoot = Helpers.tempSourcePackage nativeSource

            let nativeArtifact =
                Service.build (Path.Combine(nativeRoot, "buk.toml")) (Path.Combine(nativeRoot, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run nativeArtifact.ExecutablePath)

            match liveSource |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Error problem when problem.StartsWith("MIR061") -> ()
            | Error problem -> failwith $"wrong resolved-event firewall: {problem}"
            | Ok _ -> failwith $"resolved reset event did not invalidate a live dependency: {liveSource}"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Observe(TestView value, Cell owner): i32 [pure, noalloc, no_panic, no_trap, retained_until(value, release(owner))] { return value.Value; } export func Main(): i32 { let observed = Observe(TestView { Value: 42 }, Cell { Value: 0 }); return observed; }"
        |> assertConflict

        let exclusiveInvalidated =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(change Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source), invalidated_by(result, next_change(source))] { return TestView { Value: source.Value }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Value; }"

        match exclusiveInvalidated |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive invalidation rejected: {problem}"

        let projectedExclusiveInvalidated =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Item; i32 Other; } struct Cell { i32 Value; } func Borrow(change Cell source): Pair [pure, noalloc, no_panic, no_trap, borrows(result, source), invalidated_by(result.Item, next_change(source))] { return Pair { Item: TestView { Value: source.Value }, Other: 0 }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Item.Value; }"

        match
            projectedExclusiveInvalidated
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"projected exclusive invalidation rejected: {problem}"

        let inverseProjectedInvalidated =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Item; i32 Other; } struct Cell { i32 Value; } func Borrow(change Cell source): Pair [pure, noalloc, no_panic, no_trap, borrows(result.Item, source), invalidated_by(result, next_change(source))] { return Pair { Item: TestView { Value: source.Value }, Other: 0 }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Item.Value + borrowed.Other; }"

        match
            inverseProjectedInvalidated
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inverse projected invalidation rejected: {problem}"

        inverseProjectedInvalidated.Replace(
            "return borrowed.Item.Value + borrowed.Other;",
            "let item = borrowed.Item.Value; Edit(change cell); return item + borrowed.Other;"
        )
        |> assertConflict

        let disjointChange =
            "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Observe(Holder holder, change Cell other): i32 [pure, noalloc, no_panic, no_trap] { other.Value = 42; return holder.Item.Value; } export func Main(): i32 { let cell = Cell { Value: 0 }; var other = Cell { Value: 0 }; let borrowed = Borrow(cell); let observed = Observe(Holder { Item: borrowed }, change other); return observed + borrowed.Value + other.Value; }"

        match disjointChange |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"disjoint Change rejected: {problem}"

        let projected =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [pure, noalloc, no_panic, no_trap, borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let other = pair.Other; Edit(change cell); return other + cell.Value; }"

        match projected |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"scalar projected backing rejected: {problem}"

        projected.Replace(
            "let other = pair.Other; Edit(change cell); return other + cell.Value;",
            "Edit(change cell); return pair.Borrowed.Value + cell.Value;"
        )
        |> assertConflict

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``associated independent relation crosses native compilation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32; } export func Main(): i32 { return 42; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation syntax recovery preserves following declarations``() =
        let missingSemicolon =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.Contains(missingSemicolon.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN086")
        Assert.Single(missingSemicolon.Interfaces.Head.Methods) |> ignore
        Assert.Single(missingSemicolon.Functions) |> ignore

        let unmatched =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent( func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.NotEmpty unmatched.Diagnostics
        Assert.Single(unmatched.Functions) |> ignore

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``reservation conflicts with active exclusive and completion is authenticated``() =
        let root = place 1 []
        let exclusive = loan 1
        let change = loan 2

        let conflict =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = exclusive
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ exclusive, point 1 ]
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = None
                    CompletedAt = None } ]
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(
            conflict.Errors,
            fun error ->
                match error with
                | ConflictingLoans(_, left, right) -> left = exclusive && right = change
                | _ -> false
        )

        let badCompletion =
            input
                [ 0; 1; 2 ]
                [ 0, 1 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = Some(point 2) } ]
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(CompletionWithoutActivation change, badCompletion.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``dead uses and every backing source fail closed deterministically``() =
        let root = place 1 []
        let borrowed = loan 1

        let dead =
            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                [ borrowed, point 1 ]
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(DeadLoanUse(borrowed, point 2), dead.Errors)

        let first = BackingId.create 1
        let second = BackingId.create 2
        let region = RegionId.create 1
        let generation = GenerationId.create 1

        let solveMultiBacking placeBackings =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = first
                    Region = RegionId.create 2
                    Generation = generation }
                  { Backing = second
                    Region = region
                    Generation = generation } ]
                placeBackings
                [ { Region = region
                    Generation = generation
                    Point = point 1 } ]
            |> Relations.solve

        let multiBacking = solveMultiBacking [ root, first; root, second ]
        let reversedBacking = solveMultiBacking [ root, second; root, first ]
        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, second), multiBacking.Errors)
        Assert.Equal(multiBacking, reversedBacking)

        let duplicateFacts =
            [ { Backing = first
                Region = region
                Generation = generation }
              { Backing = first
                Region = RegionId.create 2
                Generation = generation } ]

        let solveDuplicate facts =
            input [ 0 ] [] [] [] [] [] [] facts [] [] |> Relations.solve

        let forward = solveDuplicate duplicateFacts
        let reverse = solveDuplicate (List.rev duplicateFacts)
        Assert.Contains(DuplicateBacking first, forward.Errors)
        Assert.Equal(forward, reverse)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``arena reset and rewind invalidate descendant generation backing``() =
        let root = place 1 []
        let borrowed = loan 1
        let parent = RegionId.create 1
        let child = RegionId.create 2
        let generation = GenerationId.create 1
        let childGeneration = GenerationId.create 2
        let backing = BackingId.create 1
        let parentBacking = BackingId.create 2
        let mark = MarkId.create 1

        let baseInput =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = parentBacking
                    Region = parent
                    Generation = generation }
                  { Backing = backing
                    Region = child
                    Generation = childGeneration } ]
                [ root, backing ]
                []

        let reset =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                Invalidations =
                    [ { Region = parent
                        Generation = generation
                        Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, backing), reset.Errors)

        let rewind =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ parentBacking, mark ]
                Rewinds = [ { Mark = mark; Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, backing), rewind.Errors)

        let cycle =
            { baseInput with
                RegionChildren = [ child, parent; parent, child ] }
            |> Relations.solve

        Assert.Contains(CyclicRegion parent, cycle.Errors)
        Assert.Contains(CyclicRegion child, cycle.Errors)

        let forgedGeneration = GenerationId.create 99

        let stale =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ parentBacking, mark ]
                Invalidations =
                    [ { Region = parent
                        Generation = generation
                        Point = point 0 }
                      { Region = parent
                        Generation = forgedGeneration
                        Point = point 0 } ]
                Rewinds = [ { Mark = mark; Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidGeneration(parent, forgedGeneration), stale.Errors)
        Assert.Contains(InvalidMark mark, stale.Errors)

        let unrelated = RegionId.create 3
        let unrelatedBacking = BackingId.create 3

        let malformed =
            { baseInput with
                Backings =
                    { Backing = unrelatedBacking
                      Region = unrelated
                      Generation = generation }
                    :: baseInput.Backings
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ unrelatedBacking, mark ] }
            |> Relations.solve

        Assert.Contains(InvalidMark mark, malformed.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``malformed relation identities fail closed``() =
        let root = place 1 []
        let duplicate = loan 1

        let solved =
            input
                [ 0; 1 ]
                []
                [ { Loan = duplicate
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 }
                  { Loan = duplicate
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ loan 9, point 1 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(DuplicateLoan duplicate, solved.Errors)
        Assert.Contains(UnknownLoan(loan 9), solved.Errors)

type NativeTests() =
    [<Fact; Trait("Category", "Native")>]
    member _.``static inherent factory executes through the ordinary call path``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { i32 Value; export func Create(i32 value): Cell { return Cell { Value: value }; } } export func Main(): i32 { let cell = Cell.Create(42); return cell.Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``multiple direct public dependencies compile and link once``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-multi-dependency-" + Guid.NewGuid().ToString("N"))

        let common = Path.Combine(root, "common")
        let left = Path.Combine(root, "left")
        let right = Path.Combine(root, "right")
        let tool = Path.Combine(root, "tool")

        for directory in [ common; left; right; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(common, "src", "common.buk"),
            "module Common; export func Base(): i32 { return 20; }"
        )

        File.WriteAllText(
            Path.Combine(common, "buk.toml"),
            "[package]\nname = \"common\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(left, "src", "left.buk"),
            "module Left; import Common.{Base}; export func LeftValue(): i32 { return Base(); }"
        )

        File.WriteAllText(
            Path.Combine(right, "src", "right.buk"),
            "module Right; import Common.{Base}; export func RightValue(): i32 { return Base() + 2; }"
        )

        File.WriteAllText(
            Path.Combine(left, "buk.toml"),
            "[package]\nname = \"left\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\ncommon = { path = \"../common\" }\n"
        )

        File.WriteAllText(
            Path.Combine(right, "buk.toml"),
            "[package]\nname = \"right\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\ncommon = { path = \"../common\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Left.{LeftValue}; import Right.{RightValue}; export func Main(): i32 { return LeftValue() + RightValue(); }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nleft = { path = \"../left\" }\nright = { path = \"../right\" }\n"
        )

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``counterfeit Std package names receive no compiler primitive authority``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-counterfeit-std-" + Guid.NewGuid().ToString("N"))

        let memory = Path.Combine(root, "memory")
        let sys = Path.Combine(root, "sys")
        let tool = Path.Combine(root, "tool")

        for directory in [ memory; sys; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(memory, "buk.toml"),
            "[package]\nname = \"Buk.Std.Memory\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(memory, "src", "memory.buk"),
            "module Std.Memory; func TrustedUtf8View(Span[u8] bytes): StringView { return \"\"; } export func Probe(): usize { let bytes: [u8; 1] = [255]; let text = TrustedUtf8View(bytes.AsSpan()); return text.ByteLength(); }"
        )

        File.WriteAllText(
            Path.Combine(sys, "buk.toml"),
            "[package]\nname = \"Buk.Std.Sys\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(sys, "src", "sys.buk"),
            "module Std.Sys; export func CurrentProcessId(): usize { return 42; }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"counterfeit-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmemory = { path = \"../memory\" }\nsys = { path = \"../sys\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Std.Memory.{Probe}; import Std.Sys.{CurrentProcessId}; export func Main(): i32 { if Probe() != 0 { return 0; } if CurrentProcessId() != 42 { return 0; } return 42; }"
        )

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Std Platform console writes through its authenticated Sys dependency``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-sys-" + Guid.NewGuid().ToString("N"))

        let kernel = Path.Combine(root, "Std.Kernel")
        let sys = Path.Combine(root, "Std.Sys")
        let memory = Path.Combine(root, "Std.Memory")
        let platform = Path.Combine(root, "Std.Platform")
        let json = Path.Combine(root, "Std.Json")
        let tool = Path.Combine(root, "tool")

        for directory in [ kernel; sys; memory; platform; json; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for source, destination in
            [ Path.Combine(repository, "lib", "Std.Kernel", "src", "kernel.buk"),
              Path.Combine(kernel, "src", "kernel.buk")
              Path.Combine(repository, "lib", "Std.Kernel", "buk.toml"), Path.Combine(kernel, "buk.toml")
              Path.Combine(repository, "lib", "Std.Sys", "src", "sys.buk"), Path.Combine(sys, "src", "sys.buk")
              Path.Combine(repository, "lib", "Std.Memory", "src", "memory.buk"),
              Path.Combine(memory, "src", "memory.buk")
              Path.Combine(repository, "lib", "Std.Platform", "src", "platform.buk"),
              Path.Combine(platform, "src", "platform.buk")
              Path.Combine(repository, "lib", "Std.Json", "src", "json.buk"), Path.Combine(json, "src", "json.buk")
              Path.Combine(repository, "lib", "Std.Json", "buk.toml"), Path.Combine(json, "buk.toml") ] do
            File.Copy(source, destination)

        File.WriteAllText(
            Path.Combine(sys, "buk.toml"),
            "[package]\nname = \"Buk.Std.Sys\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(memory, "buk.toml"),
            "[package]\nname = \"Buk.Std.Memory\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        File.WriteAllText(
            Path.Combine(platform, "buk.toml"),
            "[package]\nname = \"Buk.Std.Platform\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\nsys = { path = \"../Std.Sys\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            """module Main;

import Std.Platform.{ConsoleError, ErrorOutput, MonotonicNow, MonotonicTicksPerSecond, Output, Process, Since};

func WriteDirect(): i32 fails ConsoleError
{
    let output = Output.Standard;
    let error = ErrorOutput.Standard;
    output.Write("Buk stdout");
    error.Write("Buk stderr");
    return 42;
}

export func Main(): i32
{
    if Process.CurrentId() == 0 { return 0; }
    let before = MonotonicNow();
    let elapsed = Since(MonotonicNow(), before);
    if MonotonicTicksPerSecond() <= 0 { return 0; }
    if elapsed.IsNegative() { return 0; }
    return WriteDirect() catch { _ => 0, };
}
"""
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\njson = { path = \"../Std.Json\" }\nplatform = { path = \"../Std.Platform\" }\n"
        )

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let start =
            ProcessStartInfo(
                artifact.ExecutablePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        let inputPath = Path.Combine(root, "🐕-input.bin")
        File.WriteAllBytes(inputPath, Encoding.UTF8.GetBytes("Buk"))
        let scanPath = Path.Combine(root, "scan")
        Directory.CreateDirectory(scanPath) |> ignore
        Directory.CreateDirectory(Path.Combine(scanPath, "nest")) |> ignore
        File.WriteAllBytes(Path.Combine(scanPath, "🐕.txt"), Encoding.UTF8.GetBytes("Buk"))
        start.ArgumentList.Add(inputPath)
        start.ArgumentList.Add("🐕")
        start.ArgumentList.Add(scanPath)
        start.Environment["BUK_EMPTY_ENV_TEST"] <- ""
        start.ArgumentList.Add("BUK_EMPTY_ENV_TEST")
        use childProcess = Process.Start start
        let standardOutput = childProcess.StandardOutput.ReadToEnd()
        let standardError = childProcess.StandardError.ReadToEnd()
        childProcess.WaitForExit()

        Assert.Equal(42, childProcess.ExitCode)
        Assert.Equal("Buk stdout", standardOutput)
        Assert.Equal("Buk stderr", standardError)

        let helper = Path.Combine(root, "process-helper")
        let launcher = Path.Combine(root, "process-launcher")

        for directory in [ helper; launcher ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(helper, "src", "main.buk"),
            """module Main;

import Std.Platform.{Args, Directory, DirectoryEntry, OsStringView};

func Equals(Args args, usize index, StringView expected): bool
{
    return match args.Get(index)
    {
        .None => false,
        .Some(value) => value.EqualsAscii(expected),
    };
}

func UnicodeResult(OsStringView value): i32
{
    if value.CodeUnitCount() != 3 { return 0; }
    if value.CodeUnit(0) != 955 { return 0; }
    if value.CodeUnit(1) != 55357 { return 0; }
    if value.CodeUnit(2) == 56832 { return 42; }
    return 0;
}

export func Main(): i32
{
    let arguments = Args.Current();
    let repeated = Args.Current();
    if arguments.Count() != 7 { return 0; }
    if repeated.Count() != arguments.Count() { return 0; }
    if !Equals(arguments, 1, "") { return 0; }
    if !Equals(arguments, 2, "two words") { return 0; }
    if !Equals(arguments, 3, "a\"b") { return 0; }
    if !Equals(arguments, 4, "trail\\") { return 0; }
    if !Equals(arguments, 5, "&|<>") { return 0; }
    if !Equals(repeated, 2, "two words") { return 0; }
    return match arguments.Get(6)
    {
        .None => 0,
        .Some(value) => UnicodeResult(value),
    };
}
"""
        )

        File.WriteAllText(
            Path.Combine(launcher, "src", "main.buk"),
            """module Main;

import Std.Platform.{Args, Directory, DirectoryEntry, OsStringView, PathView, Process, ProcessError};

func RequiredArgument(Args args, usize index): OsStringView fails ProcessError
{
    return match args.Get(index)
    {
        .None => fail ProcessError.Native(87),
        .Some(value) => value,
    };
}

func RequiredPath(Args args, usize index): PathView fails ProcessError
{
    return match args.GetPath(index)
    {
        .None => fail ProcessError.Native(87),
        .Some(value) => value,
    };
}

func MissingFails(PathView path, in: Allocator storage): bool fails ProcessError
{
    var command = Process.Command(path);
    use child = command.Spawn();
    return false;
}

func Run(in: Allocator storage): i32 fails ProcessError
{
    let arguments = Args.Current();
    if arguments.Count() != 9 { return 0; }

    var command = Process.Command(RequiredPath(arguments, 1));
    var index: usize = 3;
    while index < 9
    {
        command.ArgNative(RequiredArgument(arguments, index));
        index = index + 1;
    }

    use child = command.Spawn();
    if child.Wait() != 42 { return 0; }

    let missingRejected = MissingFails(RequiredPath(arguments, 2)) catch { _ => true, };
    if !missingRejected { return 0; }
    return 42;
}

export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 0, };
}
"""
        )

        for directory, name in [ helper, "process-helper"; launcher, "process-launcher" ] do
            File.WriteAllText(
                Path.Combine(directory, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\njson = {{ path = \"../Std.Json\" }}\nplatform = {{ path = \"../Std.Platform\" }}\n"
            )

        let helperArtifact =
            Service.build (Path.Combine(helper, "buk.toml")) (Path.Combine(root, "out-process-helper"))
            |> Helpers.get

        let launcherArtifact =
            Service.build (Path.Combine(launcher, "buk.toml")) (Path.Combine(root, "out-process-launcher"))
            |> Helpers.get

        let missingExecutable = Path.Combine(root, "missing-process.exe")

        let processStart =
            ProcessStartInfo(launcherArtifact.ExecutablePath, UseShellExecute = false)

        [ helperArtifact.ExecutablePath
          missingExecutable
          ""
          "two words"
          "a\"b"
          "trail\\"
          "&|<>"
          "λ😀" ]
        |> List.iter processStart.ArgumentList.Add

        use launched = Process.Start processStart
        launched.WaitForExit()
        Assert.Equal(42, launched.ExitCode)

    [<Fact; Trait("Category", "Native")>]
    member _.``Std Json and Testing compile and execute through public packages``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-std-core-" + Guid.NewGuid().ToString("N"))

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for package, source in
            [ "Std.Kernel", "kernel.buk"
              "Std.Sys", "sys.buk"
              "Std.Memory", "memory.buk"
              "Std.Platform", "platform.buk"
              "Std.Json", "json.buk"
              "Std.Testing", "testing.buk" ] do
            let target = Path.Combine(root, "lib", package)
            Directory.CreateDirectory(Path.Combine(target, "src")) |> ignore
            File.Copy(Path.Combine(repository, "lib", package, "buk.toml"), Path.Combine(target, "buk.toml"))
            File.Copy(Path.Combine(repository, "lib", package, "src", source), Path.Combine(target, "src", source))

        let buildTool (name: string) (dependency: string) (source: string) =
            let tool = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore
            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nvalue = {{ path = \"../lib/{dependency}\" }}\n"
            )

            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-" + name))
            |> Helpers.get

        let json =
            buildTool
                "json-tool"
                "Std.Json"
                "module Main; import Std.Json.{BooleanObject, BooleanText, IsBoolean, IsNull}; func Run(in: Allocator storage): i32 fails AllocError { let document = BooleanObject(\"\\n\\n\\n\\n\", true); if document.AsBytes().Count() == 33 { if IsBoolean(BooleanText(true)) { if IsBoolean(BooleanText(false)) { if IsNull(\"null\") { return 42; } } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let testing =
            buildTool
                "testing-tool"
                "Std.Testing"
                "module Main; import Std.Testing.{Expect, ExpectEqual, TestError}; func Run(): i32 fails TestError { Expect(true); ExpectEqual(42, 42); return 42; } export func Main(): i32 { return Run() catch { _ => 0, }; }"

        let memory =
            buildTool
                "memory-tool"
                "Std.Memory"
                "module Main; import Std.Memory.{ByteBuilder, OwnedBytes, String, StringBuilder, StringMap}; struct Cell { i32 Value; } func Ignore() { return; } func Mark(change bool value) { value = true; return; } func Run(in: Allocator storage): i32 fails AllocError { var bytes = List[u8].Create(1); bytes.AddReserved(42); var byteBuilder = ByteBuilder.Create(1); byteBuilder.AppendByte(42); let ownedBytes = byteBuilder.Build(); var text = StringBuilder.Create(0); text.Append(\"Buk\"); let builtText = text.Build(); var map = StringMap[Cell].Create(0); let key = String.ToOwned(\"answer\"); map.Add(take key, Cell { Value: 42 }) catch { _ => Ignore(), }; var duplicate = false; let duplicateKey = String.ToOwned(\"answer\"); map.Add(take duplicateKey, Cell { Value: 0 }) catch { _ => Mark(change duplicate), }; let found = map.Get(\"answer\"); if duplicate { if bytes.Count() == 1 { if ownedBytes.Count() == 1 { if builtText.ByteLength() == 3 { if map.Count() == 1 { return match found { .None => 0, .Some(item) => item.Value, }; } } } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        Assert.Equal(42, Helpers.run json.ExecutablePath)
        Assert.Equal(42, Helpers.run testing.ExecutablePath)
        Assert.Equal(42, Helpers.run memory.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Rift compares files and directories through public Std packages``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(Path.GetTempPath(), "buk-rift-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        let artifact =
            Service.build (Path.Combine(repository, "dogfood", "Rift", "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        let sourceFree = Path.Combine(root, "source-free")
        Directory.CreateDirectory sourceFree |> ignore

        let publishedPackages =
            [ "Buk.Std.Json", [ "BooleanObject"; "Document" ]
              "Buk.Std.Platform",
              [ "Args"
                "ConsoleError"
                "Directory"
                "DirectoryEntry"
                "ErrorOutput"
                "File"
                "FileError"
                "JoinEntry"
                "OsStringView"
                "Output"
                "Path"
                "PathView" ] ]
            |> List.map (fun (name, declarations) ->
                let bundle = Path.Combine(sourceFree, name + ".bki")
                File.Copy(Path.Combine(root, "out", name + ".bki"), bundle)
                StableKey.create name |> Helpers.get, bundle, declarations)

        Service.compilePublishedSourceFree
            (Buk.Project.Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 77)
            (File.ReadAllBytes(Path.Combine(repository, "dogfood", "Rift", "src", "main.buk")))
            publishedPackages
        |> Helpers.get
        |> ignore

        let run arguments =
            let start =
                ProcessStartInfo(
                    artifact.ExecutablePath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            arguments |> List.iter start.ArgumentList.Add
            use childProcess = Process.Start start
            let standardOutput = childProcess.StandardOutput.ReadToEnd()
            let standardError = childProcess.StandardError.ReadToEnd()
            childProcess.WaitForExit()
            childProcess.ExitCode, standardOutput, standardError

        let leftFile = Path.Combine(root, "left.bin")
        let rightFile = Path.Combine(root, "right.bin")
        File.WriteAllBytes(leftFile, [| 0uy; 1uy; 2uy; 255uy |])
        File.WriteAllBytes(rightFile, [| 0uy; 1uy; 2uy; 255uy |])
        Assert.Equal((0, "{\"equal\":true}\n", ""), run [ "file"; leftFile; rightFile ])

        File.WriteAllBytes(rightFile, [| 0uy; 1uy; 3uy; 255uy |])
        Assert.Equal((1, "{\"equal\":false}\n", ""), run [ "file"; leftFile; rightFile ])

        let leftDirectory = Path.Combine(root, "left")
        let rightDirectory = Path.Combine(root, "right")
        Directory.CreateDirectory(Path.Combine(leftDirectory, "nested")) |> ignore
        File.WriteAllText(Path.Combine(leftDirectory, "b.txt"), "B")
        File.WriteAllText(Path.Combine(leftDirectory, "a.txt"), "A")
        File.WriteAllText(Path.Combine(leftDirectory, "nested", "value.txt"), "same")
        File.WriteAllText(Path.Combine(leftDirectory, "λ-😀.txt"), "unicode")
        Directory.CreateDirectory rightDirectory |> ignore
        File.WriteAllText(Path.Combine(rightDirectory, "a.txt"), "A")
        Directory.CreateDirectory(Path.Combine(rightDirectory, "nested")) |> ignore
        File.WriteAllText(Path.Combine(rightDirectory, "nested", "value.txt"), "same")
        File.WriteAllText(Path.Combine(rightDirectory, "b.txt"), "B")
        File.WriteAllText(Path.Combine(rightDirectory, "λ-😀.txt"), "unicode")
        Assert.Equal((0, "{\"equal\":true}\n", ""), run [ "dir"; leftDirectory; rightDirectory ])

        File.WriteAllText(Path.Combine(rightDirectory, "nested", "value.txt"), "different")
        Assert.Equal((1, "{\"equal\":false}\n", ""), run [ "dir"; leftDirectory; rightDirectory ])

        let createReparsePoint link target =
            try
                Directory.CreateSymbolicLink(link, target) |> ignore
                true
            with
            | :? IOException
            | :? UnauthorizedAccessException ->
                let start = ProcessStartInfo("cmd.exe", UseShellExecute = false)
                [ "/d"; "/c"; "mklink"; "/J"; link; target ] |> List.iter start.ArgumentList.Add
                use child = Process.Start start
                child.WaitForExit()
                child.ExitCode = 0

        let reparsePointsCreated =
            createReparsePoint (Path.Combine(leftDirectory, "left-link")) (Path.Combine(leftDirectory, "nested"))
            && createReparsePoint (Path.Combine(rightDirectory, "right-link")) (Path.Combine(rightDirectory, "nested"))

        Assert.True(reparsePointsCreated, "Windows reparse evidence requires symbolic-link capability")
        Assert.Equal((2, "", "rift: operational failure\n"), run [ "dir"; leftDirectory; rightDirectory ])

        Assert.Equal((2, "", "usage: rift <file|dir> <left> <right>\n"), run [])
        Assert.Equal((2, "", "usage: rift <file|dir> <left> <right>\n"), run [ "invalid"; leftFile; rightFile ])
        Assert.Equal((2, "", "rift: operational failure\n"), run [ "file"; leftFile; Path.Combine(root, "missing") ])

        let solution = File.ReadAllText(Path.Combine(repository, "Buk.sln"))

        Directory.GetFiles(Path.Combine(repository, "dogfood", "Rift"), "*.buk", SearchOption.AllDirectories)
        |> Array.iter (fun source ->
            let relative = Path.GetRelativePath(repository, source).Replace('/', '\\')
            Assert.Contains(relative, solution))

    [<Fact; Trait("Category", "Native")>]
    member _.``Std Kernel is consumable through its public package``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-kernel-" + Guid.NewGuid().ToString("N"))

        let kernel = Path.Combine(root, "kernel")
        let tool = Path.Combine(root, "tool")

        for directory in [ kernel; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        File.Copy(
            Path.Combine(repository, "lib", "Std.Kernel", "src", "kernel.buk"),
            Path.Combine(kernel, "src", "kernel.buk")
        )

        File.Copy(Path.Combine(repository, "lib", "Std.Kernel", "buk.toml"), Path.Combine(kernel, "buk.toml"))

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            """module Main; import Std.Kernel.{CapacityError, Min, Option, Rejected, TextContains, TextEquals, TextStartsWith}; struct Cell { i32 Value; } @move_only struct Token { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Ignore() { return; } func Recover(take Rejected[Token,CapacityError] failure, change i32 value) { value = failure.Value.Value; return; } func Bounded(): i32 { var values = SmallList[i32, 1].Create(); values.Add(42) catch { _ => Ignore(), }; var tokens = SmallList[Token, 1].Create(); tokens.Add(Token { Value: 7 }) catch { _ => Ignore(), }; var rejected = 0; tokens.Add(Token { Value: 23 }) catch { failure => Recover(take failure, change rejected), }; if rejected != 23 { return 0; } if tokens.Count() != 1 { return 0; } let original = match tokens.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if original != 7 { return 0; } return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.Add(Cell { Value: 20 }) catch { _ => Ignore(), }; values.Add(Cell { Value: 22 }) catch { _ => Ignore(), }; let second = values.GetChecked(1); return match second { .None => 0, .Some(value) => value.Value + 20, }; } export func Main(in: Allocator storage): i32 { let value = Run() catch { _ => 0, }; if TextEquals("Buk", "Buk") { if TextStartsWith("Buk alpha", "Buk") { if TextContains("useful core alpha", "core") { return Min(value, Bounded()); } } } return 0; }"""
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../kernel\" }\n"
        )

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``declared local library builds source-free and links publicly``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-public-" + Guid.NewGuid().ToString("N"))

        let model = Path.Combine(root, "model")
        let adapter = Path.Combine(root, "adapter")
        let tool = Path.Combine(root, "tool")

        for directory in [ model; adapter; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(model, "src", "model.buk"),
            "module Model; export struct Cell { i32 Value; } export func Make(i32 value): Cell { return Cell { Value: value }; } export func Third([i32; 3] values): i32 { return values[2]; }"
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"model\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(adapter, "src", "adapter.buk"),
            "module Adapter; import Model.{Cell, Make, Third}; export func Wrap(i32 value): Cell { return Make(value); } export func ReadThird([i32; 3] values): i32 { return Third(values); }"
        )

        File.WriteAllText(
            Path.Combine(adapter, "buk.toml"),
            "[package]\nname = \"adapter\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nmodel = { path = \"../model\" }\n"
        )

        File.WriteAllText(
            Path.Combine(tool, "src", "main.buk"),
            "module Main; import Adapter.{ReadThird, Wrap}; export func Main(): i32 { let cell = Wrap(40); return cell.Value + ReadThird([0, 1, 2]); }"
        )

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nadapter = { path = \"../adapter\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(tool, "buk.toml")) output |> Helpers.get

        Assert.True(File.Exists(Path.Combine(output, "model.bki")))
        Assert.True(File.Exists(Path.Combine(output, "model.obj")))
        Assert.True(File.Exists(Path.Combine(output, "adapter.bki")))
        Assert.True(File.Exists(Path.Combine(output, "adapter.obj")))
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Phase 5 integer widths use the ordinary native pipeline``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func I64(i64 left, i64 right): bool { return left + right == 42; } func U16(u16 left, u16 right): bool { return left + right == 42; } func U32(u32 left, u32 right): bool { return left + right == 42; } export func Main(): i32 { if I64(20, 22) { if U16(20, 22) { if U32(20, 22) { return 42; } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array type syntax reaches ordinary ABI planning``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Shape([i32; 3] values, [u8; 4] bytes, List[[u8; 4]] nested): i32 { return 42; } export func Main(): i32 { return 42; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("[3 x i32]", llvm)
        Assert.Contains("[4 x i8]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array literals evaluate in ordinary code``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
struct Cell { i32 Value; }
@move_only struct Owner { i32 Value; }
func Next(change i32 count): i32 { count = count + 1; return count; }
func Accept([Cell; 3] values): i32 { return 40; }
func Write(MutView[Cell] value): i32 { value.Value = 42; return value.Value; }
export func Main(): i32
{
    var count = 0;
    var listed = [Cell { Value: 20 }, Cell { Value: 21 }, Cell { Value: 22 }];
    let repeated = [Next(change count); 3];
    let runtimeIndex: usize = 2;
    let indexed = repeated[runtimeIndex];
    let owners: [Owner; 1] = [Owner { Value: 7 }];
    let borrowedValue = owners[0].Value;
    let span = listed.AsSpan();
    let spanCount = span.Count();
    let foundValue = match listed.GetChecked(2) { .None => 0, .Some(value) => value.Value, };
    let missingValue = match listed.GetChecked(3) { .None => 1, .Some(value) => value.Value, };
    let changedValue = match listed.GetMutChecked(1) { .None => 0, .Some(value) => Write(value), };
    if count != 1 { return 0; }
    if indexed != 1 { return 0; }
    if borrowedValue != 7 { return 0; }
    if listed.Count() != 3 { return 0; }
    if repeated.Count() != 3 { return 0; }
    if spanCount != 3 { return 0; }
    if foundValue != 22 { return 0; }
    if missingValue != 1 { return 0; }
    if changedValue != 42 { return 0; }
    return Accept(listed) + 2;
}
"""

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("insertvalue [3 x i32]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``checked fixed-array access accepts nested places``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func Write(MutView[Cell] value): i32 { value.Value = 20; return value.Value; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 1 }, Cell { Value: 22 }] }; let left = match holder.Values.GetMutChecked(0) { .None => 0, .Some(value) => Write(value), }; let right = match holder.Values.GetChecked(1) { .None => 0, .Some(value) => value.Value, }; return left + right; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``live fixed-array span blocks inline owner relocation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { i32 Value; } export func Main(): i32 { var values = [Cell { Value: 20 }, Cell { Value: 22 }]; let span = values.AsSpan(); values = [Cell { Value: 1 }, Cell { Value: 2 }]; return span.Count(); }"

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "fixed-array relocation was accepted while an inline-backed Span remained live"

    [<Fact; Trait("Category", "Native")>]
    member _.``fixed-array direct indexing diagnoses constants and panics for runtime bounds``() =
        let runtime =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; let index: usize = 3; return values[index]; }"

        let artifact =
            Service.build (Path.Combine(runtime, "buk.toml")) (Path.Combine(runtime, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

        let constant =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; return values[3]; }"

        match Service.build (Path.Combine(constant, "buk.toml")) (Path.Combine(constant, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM219")
        | Error problem -> failwith $"constant bounds failure was not a user diagnostic: {problem}"
        | Ok _ -> failwith "constant out-of-bounds fixed-array index was accepted"

        let mixedExit =
            Helpers.tempSourcePackage
                "module Main; union E { Bad } func Read([i32; 3] values, usize index): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"

        let mixedContext = Helpers.semanticContext ()

        let mixedHir =
            Helpers.parse
                "module Main; union E { Bad } func Read([i32; 3] values, usize index): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"
            |> Binding.bindModule mixedContext
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins mixedContext))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins mixedContext)
            |> Helpers.get

        let mixedProgram = Hir.value mixedHir

        let readBody =
            mixedProgram.Bodies
            |> List.find (fun body -> body.FunctionId <> mixedProgram.MainFunctionId)

        let panicFunctions, _ = Hir.exitFacts mixedHir
        Assert.Contains(readBody.FunctionId, panicFunctions)

        let mixedArtifact =
            Service.build (Path.Combine(mixedExit, "buk.toml")) (Path.Combine(mixedExit, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run mixedArtifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``UTF-8 text literal reaches native code as StringView``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Read(StringView value, usize index): Option[u8] { return value.GetByteChecked(index); } func Observe(StringView value): u8 { if value.ByteLength() == 5 { return match Read(value, 1) { .None => 0, .Some(byte) => byte, }; } return 0; } export func Main(): i32 { if Observe(\"Bük\\n\") == 195 { return 42; } return 0; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("%buk_string_view = type { ptr, i64 }", llvm)
        Assert.Contains("@buk_text_0 = private constant [5 x i8]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``StringView bytes support functional iterator traversal``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Sum(StringView value): usize { var total: usize = 0; for byte in value.AsBytes() { total = total + usize.From(byte); } return total; } export func Main(): i32 { if Sum(\"Buk\") == 290 { return 42; } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``for uses shared and mutable collection iterators``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 19 }); values.AddReserved(Cell { Value: 21 }); for item in values.Mut() { item.Value = item.Value + 1; } var total: i32 = 0; for item in values { total = total + item.Value; } return total; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList requires a discharge policy for resource payloads``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Main(): i32 { let items = SmallList[Resource, 1].Create(); return 0; }"

        let lookalike =
            Helpers.tempSourcePackage
                "module Main; interface Discharge[T] { func Discharge(take T value); } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } enum Policy { Value } conform Policy to Discharge[Resource] { func Discharge(take Resource value) { value.Close(); return; } } func Run(using Policy policy): i32 { use items = SmallList[Resource, 1].Create(); return 42; } export func Main(): i32 { let policy = Policy.Value; return Run(policy: policy); }"

        for rejected in [ root; lookalike ] do
            match Service.build (Path.Combine(rejected, "buk.toml")) (Path.Combine(rejected, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
            | result -> failwithf "expected SEM227 diagnostic, got %A" result

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList Drain requires explicit mutable capture``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Add(change i32 total, take i32 value) [noalloc, no_panic, no_trap] { total = total + value; return; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; var total = 0; items.Drain(|take value| Add(change total, take value)); return total; }"

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM015")
        | result -> failwithf "expected explicit-capture diagnostic, got %A" result

        let unsafeRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Bad(take i32 value) { panic; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain(|take value| Bad(take value)); return 0; }"

        match Service.build (Path.Combine(unsafeRoot, "buk.toml")) (Path.Combine(unsafeRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | result -> failwithf "expected scoped-consumer safety diagnostic, got %A" result

        let allocatingRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } func Reserve(change List[i32] values) { values.Reserve(1) catch { _ => Ignore(), }; return; } func Run(in: Allocator storage): i32 fails AllocError { var scratch = List[i32].Create(0); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; items.Drain([change scratch] |take value| Reserve(change scratch)); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(allocatingRoot, "buk.toml")) (Path.Combine(allocatingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sharedRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } func Observe(i32 expected, take i32 value) [noalloc, no_panic, no_trap] { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let expected = 42; items.Drain(|take value| Observe(expected, take value)); return expected; }"

        let sharedArtifact =
            Service.build (Path.Combine(sharedRoot, "buk.toml")) (Path.Combine(sharedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run sharedArtifact.ExecutablePath)

        let collisionRoot =
            Helpers.tempSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => Ignore(), }; let value = 0; items.Drain([value] |take value| Ignore()); return 0; }"

        match Service.build (Path.Combine(collisionRoot, "buk.toml")) (Path.Combine(collisionRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM011")
        | result -> failwithf "expected duplicate closure binding diagnostic, got %A" result

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections discharge residual resource payloads``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-small-list-discharge-" + Guid.NewGuid().ToString("N"))

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for package, source in [ "Std.Kernel", "kernel.buk"; "Std.Sys", "sys.buk"; "Std.Memory", "memory.buk" ] do
            let target = Path.Combine(root, package)
            Directory.CreateDirectory(Path.Combine(target, "src")) |> ignore
            File.Copy(Path.Combine(repository, "lib", package, "buk.toml"), Path.Combine(target, "buk.toml"))
            File.Copy(Path.Combine(repository, "lib", package, "src", source), Path.Combine(target, "src", source))

        let tryBuildTool name (source: string) =
            let tool = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore
            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\nsys = {{ path = \"../Std.Sys\" }}\n"
            )

            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-" + name))

        let buildTool name source = tryBuildTool name source |> Helpers.get

        let common =
            """module Main;

import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Memory.{Discharge};
import Std.Sys.{WriteStandardOutputBytes};

@must_drop struct Resource
{
    u8 Marker;
    @cleanup func Close(take self)
    {
        let bytes: [u8; 1] = [self.Marker];
        WriteStandardOutputBytes(bytes.AsSpan());
        return;
    }
}

enum ResourceDischarge { Policy }

conform ResourceDischarge to Discharge[Resource]
{
    func Discharge(take Resource value)
    {
        value.Close();
        return;
    }
}

func Recover(take Rejected[Resource,CapacityError] failure)
{
    failure.Value.Close();
    return;
}

func Add(change SmallList[Resource, 3] items, u8 marker)
{
    items.Add(Resource { Marker: marker }) catch { failure => Recover(take failure), };
    return;
}
"""

        let normalSource =
            """
func Consume(change i32 count, take Resource value)
{
    value.Close();
    count = count + 1;
    return;
}

func Run(using ResourceDischarge policy): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 65);
    Add(change items, 66);
    items.Clear();
    Add(change items, 67);
    var drained = 0;
    items.Drain([change drained] |take value| Consume(change drained, take value));
    if drained != 1 { return 0; }
    Add(change items, 68);
    Add(change items, 69);
    Add(change items, 70);
    use iter = items.IntoIter();
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let normal = buildTool "normal" (common + normalSource)

        let forSource =
            """
func Run(using ResourceDischarge policy): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 73);
    Add(change items, 74);
    Add(change items, 75);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let forCleanup = buildTool "for-cleanup" (common + forSource)

        let panicSource =
            """
func Run(using ResourceDischarge policy): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    panic;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let panic = buildTool "panic" (common + panicSource)

        let failureSource =
            """
enum E { Bad }

func Run(using ResourceDischarge policy): i32 fails E
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    fail E.Bad;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { .Bad => 42, };
}
"""

        let failure = buildTool "failure" (common + failureSource)

        let listReturn =
            buildTool
                "list-return"
                (common
                 + """
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listAdd =
            buildTool
                "list-add"
                (common
                 + """
func RecoverAdd(take Rejected[Resource,AllocError] failure)
{
    failure.Value.Close();
    return;
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(0);
    items.Add(Resource { Marker: 65 }) catch { failure => RecoverAdd(take failure), };
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listFailure =
            buildTool
                "list-failure"
                (common
                 + """
enum E { Bad }

func Fail(take List[Resource] incoming): i32 fails E
{
    use items = OwnedArray[Resource].FromList(take incoming);
    fail E.Bad;
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return Fail(take items) catch { .Bad => 42, };
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPartial =
            buildTool
                "list-partial"
                (common
                 + """
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(3);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    items.AddReserved(Resource { Marker: 67 });
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPanic =
            buildTool
                "list-panic"
                (common
                 + """
func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    panic;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let ownedPartial =
            buildTool
                "owned-partial"
                (common
                 + """
func Initialize(usize index): Resource
{
    if index == 0 { return Resource { Marker: 65 }; }
    if index == 1 { return Resource { Marker: 66 }; }
    return Resource { Marker: 67 };
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = OwnedArray[Resource].Create(3, Initialize);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let fixedPartial =
            buildTool
                "fixed-partial"
                (common
                 + """
func Values(): [Resource; 3]
{
    return [Resource { Marker: 65 }, Resource { Marker: 66 }, Resource { Marker: 67 }];
}

func Run(take [Resource; 3] items, using ResourceDischarge policy): i32
{
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(take Values(), policy: policy);
}
                 """)

        let ownedPanic =
            buildTool
                "owned-panic"
                (common
                 + """
func Initialize(usize index): Resource
{
    if index == 0 { return Resource { Marker: 65 }; }
    if index == 1 { return Resource { Marker: 66 }; }
    panic;
}

func Run(using ResourceDischarge policy, in: Allocator storage): i32 fails AllocError
{
    use items = OwnedArray[Resource].Create(3, Initialize);
    return 0;
}

export func Main(in: Allocator storage): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        for name, body in [ "empty", ""; "break", "break;"; "continue", "continue;" ] do
            let leakingSource =
                $"""
func Run(using ResourceDischarge policy): i32
{{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    for value in take items {{ {body} }}
    return 42;
}}

export func Main(): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}}
"""

            match tryBuildTool ("leak-" + name) (common + leakingSource) with
            | Error _ -> ()
            | Ok _ -> failwith $"MustDrop for payload escaped through {name} body"

        let run path =
            let start =
                ProcessStartInfo(
                    path,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            use childProcess = Process.Start start
            let output = childProcess.StandardOutput.ReadToEnd()
            childProcess.StandardError.ReadToEnd() |> ignore
            childProcess.WaitForExit()
            childProcess.ExitCode, output

        Assert.Equal((42, "BACFED"), run normal.ExecutablePath)
        Assert.Equal((42, "IKJ"), run forCleanup.ExecutablePath)
        Assert.Equal((42, "HG"), run failure.ExecutablePath)
        Assert.Equal((42, "BA"), run listReturn.ExecutablePath)
        Assert.Equal((42, "A"), run listAdd.ExecutablePath)
        Assert.Equal((42, "BA"), run listFailure.ExecutablePath)
        Assert.Equal((42, "ACB"), run listPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run ownedPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run fixedPartial.ExecutablePath)
        let panicCode, panicOutput = run panic.ExecutablePath
        Assert.NotEqual(0, panicCode)
        Assert.Equal("HG", panicOutput)
        let listPanicCode, listPanicOutput = run listPanic.ExecutablePath
        Assert.NotEqual(0, listPanicCode)
        Assert.Equal("BA", listPanicOutput)

        let ownedPanicCode, ownedPanicOutput = run ownedPanic.ExecutablePath
        Assert.NotEqual(0, ownedPanicCode)
        Assert.Equal("BA", ownedPanicOutput)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collection identities are admitted``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
enum CapacityError { Full }
struct Rejected[T,E] { T Value; E Error; }
func Ignore() { return; }
func Run(in: Allocator storage): i32 fails AllocError
{
    var small = SmallList[i32, 4].Create();
    small.Add(10) catch { _ => Ignore(), };
    small.Add(11) catch { _ => Ignore(), };
    small.Add(21) catch { _ => Ignore(), };
    let smallFound = match small.GetChecked(2) { .None => 0, .Some(value) => value, };
    var smallTotal: i32 = 0;
    for value in small { smallTotal = smallTotal + value; }
    var values = List[i32].Create(2);
    values.AddReserved(19);
    values.AddReserved(23);
    let owned = OwnedArray[i32].FromList(take values);
    let ownedFound = match owned.GetChecked(1) { .None => 0, .Some(value) => value, };
    var total: i32 = 0;
    for value in owned { total = total + value; }
    if small.IsEmpty() { return 0; }
    if small.Count() != 3 { return 0; }
    if small.Capacity() != 4 { return 0; }
    if smallFound != 21 { return 0; }
    if owned.IsEmpty() { return 0; }
    if owned.Count() != 2 { return 0; }
    if ownedFound != 23 { return 0; }
    return total;
}
export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 0, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``direct consuming List iteration transfers each element``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(2); values.AddReserved(20); values.AddReserved(22); var total = 0; for value in take values { total = total + value; } return total; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays use direct shared iteration``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values = [20, 22]; var total = 0; for value in values { total = total + value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays expose mutable and consuming iteration``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } export func Main(): i32 { var values = [Cell { Value: 19 }, Cell { Value: 21 }]; for value in values.Mut() { value.Value = value.Value + 1; } var total = 0; for value in take values { total = total + value.Value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Add rejects capacity overflow``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } struct Holder { SmallList[i32, 2] Items; } func Ignore() { return; } func Mark(change bool value) { value = true; return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => Ignore(), }; var rejected = false; items.Add(42) catch { _ => Mark(change rejected), }; items.Clear(); items.Add(42) catch { _ => Ignore(), }; let removed = match items.Remove(0) { .None => 0, .Some(value) => value, }; var source = SmallList[i32, 3].Create(); source.Add(10) catch { _ => Ignore(), }; source.Add(11) catch { _ => Ignore(), }; source.Add(21) catch { _ => Ignore(), }; var iter = source.IntoIter(); let first = match iter.Next() { .None => 0, .Some(value) => value, }; let second = match iter.Next() { .None => 0, .Some(value) => value, }; let third = match iter.Next() { .None => 0, .Some(value) => value, }; var holder = Holder { Items: SmallList[i32, 2].Create() }; holder.Items.Add(42) catch { _ => Ignore(), }; let nested = match holder.Items.Remove(0) { .None => 0, .Some(value) => value, }; holder.Items.Clear(); if rejected { if items.IsEmpty() { if holder.Items.IsEmpty() { if nested == removed { if first + second + third == removed { return removed; } } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } enum BoundsError { OutOfBounds } struct Rejected[T,E] { T Value; E Error; } @move_only struct Payload { i32 Value; } func Ignore() { return; } func Recover(take Rejected[Payload,BoundsError] failure): Payload { return take failure.Value; } export func Main(): i32 { var items = SmallList[Payload, 1].Create(); items.Add(Payload { Value: 11 }) catch { _ => Ignore(), }; let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let unchanged = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if current == 31 { if rejected.Value == 42 { if unchanged == 31 { return 42; } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum BoundsError { OutOfBounds } struct Rejected[T,E] { T Value; E Error; } @move_only struct Payload { i32 Value; } func Recover(take Rejected[Payload,BoundsError] failure): Payload { return take failure.Value; } func Run(in: Allocator storage): i32 fails AllocError { var source = List[Payload].Create(1); source.AddReserved(Payload { Value: 11 }); var items = OwnedArray[Payload].FromList(take source); let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if rejected.Value == 42 { if current == 31 { return 42; } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Create initializes once in ascending order``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Initialize(change usize next, usize index): i32 { if index != next { return 0; } next = next + 1; return 13; } func Run(in: Allocator storage): i32 fails AllocError { var next: usize = 0; var items = OwnedArray[i32].Create(3, [change next] |index| Initialize(change next, index)); let empty = OwnedArray[i32].Create(0, [change next] |index| Initialize(change next, index)); var total = 0; for item in take items { total = total + item; } if next != 3 { return 0; } return total + 3; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collection allocation rejects byte-count overflow``() =
        let sources =
            [ "module Main; func Run(in: Allocator storage): i32 fails AllocError { let values = List[i32].Create(18446744073709551615); return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 42, }; }"
              "module Main; func Initialize(usize index): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { let values = OwnedArray[i32].Create(18446744073709551615, Initialize); return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 42, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List AddReserved reservation violation traps safely``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
func Run(in: Allocator storage): i32 fails AllocError
{
    var values = List[i32].Create(0);
    values.AddReserved(42);
    return 0;
}

export func Main(in: Allocator storage): i32
{
    return Run() catch { _ => 42, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.NotEqual(0, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections reclaim nested storage owners``() =
        let sources =
            [ "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var outer = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); outer.AddReserved(take first); outer.AddReserved(take second); outer.AddReserved(take third); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var source = List[List[i32]].Create(3); var first = List[i32].Create(1); first.AddReserved(42); var second = List[i32].Create(1); second.AddReserved(1); var third = List[i32].Create(1); third.AddReserved(2); source.AddReserved(take first); source.AddReserved(take second); source.AddReserved(take third); var outer = OwnedArray[List[i32]].FromList(take source); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { var outer = SmallList[List[i32], 2].Create(); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in: Allocator storage): i32 fails AllocError { let outer: [List[i32]; 2] = [List[i32].Create(1), List[i32].Create(1)]; return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            let marker =
                if index < 2 then
                    "reclaim_element_remaining"
                else
                    "reclaim_inline_element"

            Assert.Contains(marker, artifact.LlvmText)
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collections expose checked mutable views``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } struct Cell { i32 Value; } func Ignore() { return; } func Write(MutView[Cell] cell, i32 value): i32 { cell.Value = value; return cell.Value; } func Run(in: Allocator storage): i32 fails AllocError { var small = SmallList[Cell, 2].Create(); small.Add(Cell { Value: 1 }) catch { _ => Ignore(), }; small.Add(Cell { Value: 2 }) catch { _ => Ignore(), }; let left = match small.GetMutChecked(1) { .None => 0, .Some(cell) => Write(cell, 20), }; var values = List[Cell].Create(1); values.AddReserved(Cell { Value: 1 }); var owned = OwnedArray[Cell].FromList(take values); let right = match owned.GetMutChecked(0) { .None => 0, .Some(cell) => Write(cell, 22), }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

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
