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
        |> Result.bind (EntryPoint.validateExecutable (i32 context))

    let canonical = "module Main;\n\nexport func Main(): i32\n{\n    return 42;\n}\n"

    let verifiedHir value =
        let context = semanticContext ()

        parse $"module Main; export func Main(): i32 {{ return {value}; }}"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (i32 context))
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
        |> Result.bind (EntryPoint.validateExecutable (i32 context))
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

        match bound.Main.Body.Statements with
        | [ BoundReturn({ Kind = BoundInt32Constant 42 }, _) ] -> ()
        | statements -> failwithf "unexpected bound body %A" statements

        Assert.Equal(Helpers.i32 context, bound.Main.ResultType)
        let hir = bound |> Hir.lower |> Hir.verify (Helpers.builtins context) |> Helpers.get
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
            { Kind = HirCall(FunctionId.create 999, [])
              Type = Helpers.i32 context
              Origin = TextRange.create 0 1 }

        let invalidCall =
            Hir.createUnchecked
                valid.ModuleName
                valid.MainFunctionId
                valid.Types
                [ { body with
                      Statements = [ HirReturn(badCall, TextRange.create 0 1) ] } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidCall |> Result.isError)

        let recursiveTypeId = TypeId.create 999

        let recursiveType: HirTypeDefinition =
            { TypeId = recursiveTypeId
              Kind = HirStruct
              Fields =
                [ { FieldId = FieldId.create 999
                    Type = recursiveTypeId } ]
              Cases = [] }

        let invalidRecursive =
            Hir.createUnchecked valid.ModuleName valid.MainFunctionId [ recursiveType ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidRecursive |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects forged Change authority``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.i32 context))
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
    member _.``HIR verifier authenticates Take and retirement``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.i32 context))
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
            |> Result.bind (EntryPoint.validateExecutable (Helpers.i32 context))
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
                                            | HirReturn(({ Kind = HirCall(target, arguments) } as call), origin) ->
                                                HirReturn(
                                                    { call with
                                                        Kind =
                                                            HirCall(
                                                                target,
                                                                arguments
                                                                |> List.map (fun argument ->
                                                                    match argument.Kind with
                                                                    | HirPass(Take, true, passed) ->
                                                                        { argument with
                                                                            Kind = HirPass(Take, false, passed) }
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
            + "struct Box { Maybe Value; bool Active; }\n"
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
            + "func Unbox(Box box): i32 {\n"
            + "  return match box {\n"
            + "    Box { Value: .Some(value), Active: true } => value,\n"
            + "    Box { .. } => 0,\n"
            + "  };\n"
            + "}\n"
            + "func UnboxIs(Box box): i32 {\n"
            + "  if box is Box { Value: .Some(value), Active: true } { return value; }\n"
            + "  return 0;\n"
            + "}\n"
            + "export func Main(): i32 {\n"
            + "  let input = Maybe.Some(Direct());\n"
            + "  let nested = Nested.Present(input);\n"
            + "  let box = Box { Value: input, Active: true };\n"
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
            "module Main; struct Box[T] { T Value; } func Unbox[T](Box[T] box): T { return box.Value; } export func Main(): i32 { return Unbox[i32](Box[i32] { Value: 42 }); }"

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
    member _.``nominal conformance dispatches named static method``() =
        let source =
            "module Main; interface Valued { type Item = i32; const Default: i32 = 1; func Value(Self input): i32; } struct Box { i32 Value; func Value(Box input): i32 { return input.Value; } } conform Box to Valued; func Read[T](T value): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return Read[Box](Box { Value: 42 }); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit conformance binds associated items and adaptation body``() =
        let source =
            "module Main; interface Valued { type Item; const Default: i32; func Value(Self input): Self.Item; } struct Box { i32 Value; } conform Box to Valued { type Item = i32; const Default: i32 = 42; func Value(Box input): i32 { return input.Value; } } func Keep[T](T value): T requires T: Valued { return value; } export func Main(): i32 { let box = Keep[Box](Box { Value: 42 }); return box.Value; }"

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
            "module Main; interface Bumpable { func Bump(change Self value): i32; } struct Box { i32 Value; func Bump(change Box value): i32 { value = Box { Value: value.Value + 1 }; return value.Value; } } conform Box to Bumpable; func Apply[T](change T value): i32 requires T: Bumpable { return T.Bump(change value); } export func Main(): i32 { var box = Box { Value: 41 }; let changed = Apply[Box](change box); return changed + box.Value - 42; }"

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
    [<InlineData("module Main; struct Box { i32 Value; } func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let box = Box { Value: 42 }; return Consume(box.Value); }",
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
    [<InlineData("module Main; interface Marker { } struct Box[T] { T Value; } conform[T] Box[T] to Marker; export func Main(): i32 { return 0; }",
                 "SEM111")>]
    [<InlineData("module Main; interface A { } interface B { } struct Box { } conform Box to A requires Box: B; export func Main(): i32 { return 0; }",
                 "SEM113")>]
    [<InlineData("module Main; interface A { func Value(Self input): i32 requires Self: A; } export func Main(): i32 { return 0; }",
                 "SEM116")>]
    [<InlineData("module Main; interface Valued { type Item; func Value(Self input): Self.Item; } struct Box { i32 Value; } conform Box to Valued { type Item = i32; func Value(Box input): i32 { return input.Value; } } func Read[T](T value): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { return 0; }",
                 "SEM105")>]
    member _.``unimplemented interface variants fail closed``(source: string, expected: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            Assert.True(diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = expected))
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
    [<InlineData("module Main; interface Marker { } struct Box { i32 Value; } func Keep[T](T value): T requires T: Marker { return value; } export func Main(): i32 { let box = Keep[Box](Box { Value: 42 }); return box.Value; }")>]
    [<InlineData("module Main; interface Valued { func Value(Self input): i32; } struct Box { func Value(Box input): bool { return true; } } conform Box to Valued; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface HasItem { type Item; } struct Box { i32 Value; } conform Box to HasItem; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface Marker { } struct Box { i32 Value; } conform Box to Marker; conform Box to Marker; export func Main(): i32 { return 0; }")>]
    member _.``invalid sum construction and matches fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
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
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn({ Kind = MirCall(target, [ argument ]) } as returned) ->
                                                    let passed =
                                                        match argument.Kind with
                                                        | MirPass(_, _, value) -> value
                                                        | _ -> argument

                                                    MirReturn
                                                        { returned with
                                                            Kind =
                                                                MirCall(
                                                                    target,
                                                                    [ { argument with
                                                                          Kind = MirPass(Take, false, passed) } ]
                                                                ) }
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
                | MirEvaluate { Kind = MirCall(_, [ { Kind = MirPass(Take, true, { Kind = MirLoadLocal local }) } ]) }
                | MirStoreLocal(_,
                                { Kind = MirCall(_, [ { Kind = MirPass(Take, true, { Kind = MirLoadLocal local }) } ]) }) ->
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
        Assert.Contains("MirInt32Constant 42", Pipeline.dump ready)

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
        Assert.True(Pipeline.verifyUnchecked Primitive builtins valid |> Result.isError)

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

        let recursiveTypeId = TypeId.create 999

        let invalidRecursive =
            { valid with
                Types =
                    [ { TypeId = recursiveTypeId
                        Kind = MirStruct
                        Fields =
                          [ { FieldId = FieldId.create 999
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
