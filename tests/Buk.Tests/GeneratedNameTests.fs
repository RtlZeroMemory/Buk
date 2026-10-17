// What this file is:
// GeneratedNameTests owns the origin names and stable keys of closures and defers (decision ID1).
// What it does:
// Pins the steps the binder records for nested, deferred and out-of-order closures and defers in
// functions, methods, conformance members and interface defaults; proves that an insertion
// before a declaration changes none of them, nor the `.bki` rows that carry them; and checks the
// key grammar, display names, length caps and the duplicate-key invariant.
// Why and how:
// Names derive from the enclosing declaration's stable key and per-kind ordinals in depth-first
// source order (PERF-IDENTITY-001 T4.3, rulings R7/R55/R58/R59/R62), never from offsets or IDs,
// so every product keyed by them survives unrelated edits. The `.bki` checks read the archive's
// section text directly, so they see exactly what a consumer admits.
namespace Buk.Tests

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module internal GeneratedNameFixture =
    /// (declaration name, steps, generated function name) of every closure and defer, sorted.
    let origins (program: ExecutableProgram) =
        let functions =
            program.Module.Functions
            @ (program.Module.FunctionTemplates |> List.map _.Function)
            |> List.map (fun value -> value.FunctionId, value)
            |> Map.ofList

        program.Module.Modules.GeneratedFunctions
        |> Map.toList
        |> List.map (fun (functionId, origin) ->
            functions[origin.Declaration].Name, origin.Steps, functions[functionId].Name)
        |> List.sort

    /// (declaration name, steps, type name) of every closure environment type, sorted.
    let environments (program: ExecutableProgram) =
        let functions =
            program.Module.Functions
            @ (program.Module.FunctionTemplates |> List.map _.Function)
            |> List.map (fun value -> value.FunctionId, value.Name)
            |> Map.ofList

        let types =
            program.Module.Types @ (program.Module.TypeTemplates |> List.map _.Definition)
            |> List.map (fun value -> value.TypeId, value.Name)
            |> Map.ofList

        program.Module.Modules.ClosureEnvironments
        |> Map.toList
        |> List.map (fun (typeId, origin) -> functions[origin.Declaration], origin.Steps, types[typeId])
        |> List.sort

    let bind source = Helpers.bind source |> Helpers.get

    /// One line per entry, so a failed comparison shows every entry.
    let render values =
        values |> List.map (sprintf "%A") |> String.concat Environment.NewLine

    /// The text of every section of a `.bki` archive (magic, count, directory, sections).
    let archiveText (path: string) =
        let bytes = File.ReadAllBytes path
        let magic = 8
        let count = BinaryPrimitives.ReadInt32LittleEndian(ReadOnlySpan(bytes, magic, 4))
        let mutable cursor = magic + 4
        let text = StringBuilder()

        for _ in 1..count do
            let nameLength =
                int (BinaryPrimitives.ReadUInt16LittleEndian(ReadOnlySpan(bytes, cursor, 2)))

            cursor <- cursor + 2 + nameLength
            let offset = BinaryPrimitives.ReadInt64LittleEndian(ReadOnlySpan(bytes, cursor, 8))

            let length =
                BinaryPrimitives.ReadInt32LittleEndian(ReadOnlySpan(bytes, cursor + 8, 4))

            cursor <- cursor + 8 + 4 + 64

            text.Append(Encoding.UTF8.GetString(bytes, int offset, length)).Append('\n')
            |> ignore

        text.ToString()

    let library =
        "module Lib;\n"
        + "func Apply(func action(): i32): i32 { return action(); }\n"
        + "export func Make[T](value: T): i32 { return Apply(|| Apply(|| 42)); }\n"

    /// Builds an executable over library `Lib` with `source` and returns the library's `.bki` text.
    let libraryInterface name (source: string) =
        let root = Helpers.testArtifactRoot name
        let lib = Path.Combine(root, "Lib")
        Directory.CreateDirectory(Path.Combine(lib, "src")) |> ignore
        File.WriteAllText(Path.Combine(lib, "src", "lib.buk"), source)

        File.WriteAllText(
            Path.Combine(lib, "buk.toml"),
            "[package]\nname = \"Lib\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main;\nimport Lib.{Make};\nexport func Main(): i32 { return Make[i32](1); }\n"
        )

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"Lib\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        archiveText (Path.Combine(output, "Lib.bki"))

    /// Builds a one-module executable whose raw reconstruction sits in a closure or defer and
    /// expects the user's SEM397, never the infrastructure HIR083 (CLOSURE-RAW-VIEW-EVIDENCE-001).
    let rejectsRawReconstructionWithSem397 name (source: string) =
        let root = Helpers.testArtifactRoot name
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok _ -> failwith "a closure or defer raw reconstruction without a caller obligation was admitted"
        | Error failure ->
            let text = sprintf "%A" failure
            Assert.Contains("SEM397", text)
            Assert.DoesNotContain("HIR083", text)
            Assert.DoesNotContain("ConsumerVerification", text)

    /// The same check across a package boundary: the reconstruction sits in a closure of a
    /// library generic, so the site is authenticated where the library's template is checked and
    /// the SEM397 names the library source (TV-2c).
    let rejectsLibraryRawReconstructionWithSem397 name (librarySource: string) (mainSource: string) =
        let root = Helpers.testArtifactRoot name
        let lib = Path.Combine(root, "Lib")
        Directory.CreateDirectory(Path.Combine(lib, "src")) |> ignore
        File.WriteAllText(Path.Combine(lib, "src", "lib.buk"), librarySource)

        File.WriteAllText(
            Path.Combine(lib, "buk.toml"),
            "[package]\nname = \"Lib\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), mainSource)

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"Lib\" }\n"
        )

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok _ -> failwith "a library closure raw reconstruction without a caller obligation was admitted"
        | Error failure ->
            let text = sprintf "%A" failure
            Assert.Contains("SEM397", text)
            Assert.Contains("lib.buk", text)
            Assert.DoesNotContain("HIR083", text)
            Assert.DoesNotContain("ConsumerVerification", text)

[<Trait("Slice", "projection")>]
[<Trait("Category", "Projection")>]
type GeneratedNameTests() =
    static let source prefix =
        "module Main;\n"
        + prefix
        + "func Apply(func action(): i32): i32 { return action(); }\n"
        + "func Touch() { return; }\n"
        + "func Hold(seed: i32): i32 { let keep: func(): i32 = || seed; return keep(); }\n"
        + "func Keep(seed: i32): i32 { let keep: func(): i32 = || seed + 1; return keep(); }\n"
        + "interface Shape { func Area(self): i32; func Twice(self): i32 { return Apply(|| 2); } }\n"
        + "struct Square { Side: i32; func Side2(self): i32 { return self.Side + Apply(|| 5); } }\n"
        + "conform Square to Shape { func Area(self): i32 { return Apply(|| Apply(|| 3)); } }\n"
        + "export func Main(): i32 {\n"
        + "    let total = 0;\n"
        + "    defer { let one: func(): i32 = || 1; Touch(); }\n"
        + "    let a = Apply(|| Apply(|| 2));\n"
        + "    let b = Apply(|| { defer { Touch(); } return 3; });\n"
        + "    let c = match a { 4 => Apply(|| 10), _ => Apply(|| 20), };\n"
        + "    let seed = 1;\n"
        + "    let work: func(): i32 = || 7 + seed;\n"
        + "    return a + b + c + total + work() + Square { Side: 1 }.Area();\n"
        + "}\n"

    [<Fact>]
    member _.``closures and defers are numbered per kind in source order within their parent``() =
        let program = GeneratedNameFixture.bind (source "")

        let expected =
            [ "Area", [ ClosureStep 0 ], "closure_0"
              "Area", [ ClosureStep 0; ClosureStep 0 ], "closure_0"
              "Hold", [ ClosureStep 0 ], "closure_0"
              "Keep", [ ClosureStep 0 ], "closure_0"
              "Main", [ ClosureStep 0 ], "closure_0"
              "Main", [ ClosureStep 0; ClosureStep 0 ], "closure_0"
              "Main", [ ClosureStep 1 ], "closure_1"
              "Main", [ ClosureStep 1; DeferStep 0 ], "defer_0"
              "Main", [ ClosureStep 2 ], "closure_2"
              "Main", [ ClosureStep 3 ], "closure_3"
              "Main", [ ClosureStep 4 ], "closure_4"
              "Main", [ DeferStep 0 ], "defer_0"
              "Main", [ DeferStep 0; ClosureStep 0 ], "closure_0"
              "Side2", [ ClosureStep 0 ], "closure_0"
              "Shape.Twice.default", [ ClosureStep 0 ], "closure_0" ]
            |> List.sort

        Assert.Equal(
            GeneratedNameFixture.render expected,
            GeneratedNameFixture.render (GeneratedNameFixture.origins program)
        )

        // Every environment belongs to a closure and is named from it; environments of one module
        // share names (Hold's and Keep's), each named within its closure.
        let environments = GeneratedNameFixture.environments program

        let closures =
            GeneratedNameFixture.origins program
            |> List.filter (fun (_, steps, _) ->
                match List.last steps with
                | ClosureStep _ -> true
                | DeferStep _ -> false)
            |> List.map (fun (declaration, steps, _) -> declaration, steps)

        for declaration, steps, name in environments do
            Assert.Contains((declaration, steps), closures)
            Assert.Equal(StableKey.generatedEnvironmentName steps, name)

        Assert.Subset(
            HashSet environments,
            HashSet
                [ "Hold", [ ClosureStep 0 ], "closure_0_environment"
                  "Keep", [ ClosureStep 0 ], "closure_0_environment"
                  "Main", [ ClosureStep 4 ], "closure_4_environment" ]
        )

    // A declaration inserted before every other one moves every offset of the module and allocates
    // a new function ID first; no origin, name or environment name changes.
    [<Fact>]
    member _.``an insertion before the declarations changes no generated name``() =
        let before = GeneratedNameFixture.bind (source "")

        let after =
            GeneratedNameFixture.bind (source "func Shift(): i32 { return Apply(|| 0) + Apply(|| 1); }\n")

        let withoutShift =
            GeneratedNameFixture.origins after
            |> List.filter (fun (declaration, _, _) -> declaration <> "Shift")

        Assert.Equal(
            GeneratedNameFixture.render (GeneratedNameFixture.origins before),
            GeneratedNameFixture.render withoutShift
        )

        Assert.Equal(
            GeneratedNameFixture.render (GeneratedNameFixture.environments before),
            GeneratedNameFixture.render (
                GeneratedNameFixture.environments after
                |> List.filter (fun (declaration, _, _) -> declaration <> "Shift")
            )
        )

    // The capsule of a generic function carries its closures under the function's key; an
    // insertion before it leaves every closure row of the interface unchanged.
    [<Fact; Trait("Category", "Native")>]
    member _.``closure keys in the interface survive an insertion before their declaration``() =
        let closureRows (text: string) =
            text.Split('\n')
            |> Array.filter (fun row -> row.Contains("/closure/", StringComparison.Ordinal))
            |> Array.sort

        let before =
            GeneratedNameFixture.libraryInterface "generated-name-before" GeneratedNameFixture.library

        let after =
            GeneratedNameFixture.libraryInterface
                "generated-name-after"
                (GeneratedNameFixture.library.Replace(
                    "module Lib;\n",
                    "module Lib;\nfunc Shift(): i32 { return Apply(|| 0); }\n"
                ))

        Assert.Contains("Lib/Lib/function/Make/closure/0/closure/0", before)
        Assert.DoesNotContain("closure_at_", before)
        Assert.NotEmpty(closureRows before)
        Assert.Equal<string array>(closureRows before, closureRows after)

    [<Fact>]
    member _.``generated keys extend declaration keys by closure and defer steps``() =
        let key value = StableKey.create value |> Helpers.get
        let owner = "app/Main/type/Square/member/Side2"

        let generated =
            StableKey.generated owner [ ClosureStep 1; DeferStep 0; ClosureStep 2 ]

        Assert.Equal("app/Main/type/Square/member/Side2/closure/1/defer/0/closure/2", generated)
        Assert.True(StableKey.isDeclarationKey (key generated))
        Assert.True(StableKey.isDeclarationKey (key (StableKey.environment generated)))
        Assert.Equal("closure_2", StableKey.name (key generated))
        Assert.Equal("closure_2_environment", StableKey.name (key (StableKey.environment generated)))
        Assert.Equal("defer_0", StableKey.name (key (StableKey.generated owner [ DeferStep 0 ])))
        Assert.Equal("Side2", StableKey.name (key owner))
        // A generated key is not a member, and nothing but generated steps follows one.
        Assert.False(StableKey.isMember (key generated))
        Assert.False(StableKey.isDeclarationKey (key (generated + "/member/Area")))
        Assert.False(StableKey.isDeclarationKey (key (owner + "/closure/first")))
        Assert.False(StableKey.isDeclarationKey (key (StableKey.generated owner [ DeferStep 0 ] + "/environment")))
        Assert.False(StableKey.isDeclarationKey (key (owner + "/environment")))

    // Declaration keys keep their 240-character cap; generated keys have their own documented cap
    // of 1024 (ruling R62), reported as BKI101 at creation, never thrown.
    [<Fact>]
    member _.``generated keys have their own length cap``() =
        let declaration = "app/Main/function/" + String('F', 222)
        Assert.Equal(240, declaration.Length)
        Assert.True(StableKey.create declaration |> Result.isOk)
        Assert.True(StableKey.create (declaration + "G") |> Result.isError)
        let nested = StableKey.generated declaration [ for _ in 1..70 -> ClosureStep 0 ]
        Assert.True(nested.Length > 240 && nested.Length <= 1024)
        Assert.True(StableKey.create nested |> Result.isOk)
        let deep = StableKey.generated declaration [ for _ in 1..80 -> ClosureStep 0 ]
        Assert.True(deep.Length > 1024)

        match StableKey.create deep with
        | Error problem -> Assert.StartsWith("BKI101", problem)
        | Ok _ -> failwith "a generated key over 1024 characters was admitted"

    // A key over 240 characters takes the generated cap only when its generated steps follow a
    // declaration key (or a compiler-owned structural member, which owns thunks); a generated kind
    // anywhere else gives no exemption (review r1 F5).
    [<Fact>]
    member _.``only generated steps after a declaration key take the generated cap``() =
        let long = String('F', 230)
        let admitted value = StableKey.create value |> Result.isOk

        Assert.True(admitted ("app/Main/function/" + long + "/closure/0"))
        Assert.True(admitted ("app/Main/type/T/member/" + long + "/defer/0/closure/1/environment"))
        Assert.True(admitted ("buk.structural/type-application/h/member/" + long + "/defer/0"))
        Assert.False(admitted ("buk.structural/" + long + "/closure/0"))
        Assert.False(admitted ("buk.structural/type/" + long + "/closure/0"))
        Assert.False(admitted ("app/Main/closure/" + long + "/defer/0"))
        Assert.False(admitted ("app/Main/function/F/field/" + long + "/closure/0"))
        Assert.False(admitted ("app/Main/parameter/" + long + "/closure/0"))

    // Index brackets keep raw tokens the binder parses later (`PlaceBinding.indexSyntax`). The walk
    // parses them the same way, so closures in an index expression, an index place and nested
    // brackets are numbered in source order with the closures around them (review r1 F1).
    [<Fact>]
    member _.``closures inside index brackets are numbered in source position``() =
        let text =
            "module Main;\n"
            + "func Pick(func choose(): usize): usize { return choose(); }\n"
            + "export func Main(): i32 {\n"
            + "    let zero: usize = 0;\n"
            + "    let one: usize = 1;\n"
            + "    var values = [0, 0, 0];\n"
            + "    let first = Pick(|| zero);\n"
            + "    values[Pick(|| one)] = 42;\n"
            + "    let indexes = [one, zero];\n"
            + "    let after: func(): usize = || first;\n"
            + "    return values[indexes[Pick(|| Pick(|| after()))]];\n"
            + "}\n"

        let tree = Buk.SourceSyntax.Parser.parse (Helpers.source text)
        Assert.Empty(tree.Diagnostics)

        let main =
            tree.Functions
            |> List.find (fun value -> value.Name |> Option.exists (fun name -> name.Text = "Main"))

        let origins = GeneratedNames.ofBody tree.FileId main.Body

        let numbered =
            origins.Closures
            |> Seq.map (fun (KeyValue(range, steps)) -> steps, text.Substring(range.Start, range.Length))
            |> Seq.sort
            |> Seq.toList

        Assert.Equal<(GeneratedStep list * string) list>(
            [ [ ClosureStep 0 ], "|| zero"
              [ ClosureStep 1 ], "|| one"
              [ ClosureStep 2 ], "|| first"
              [ ClosureStep 3 ], "|| Pick(|| after())"
              [ ClosureStep 3; ClosureStep 0 ], "|| after()" ],
            numbered
        )

        // The binder asks for every one of them: the program binds, and each thunk has its origin.
        let program = GeneratedNameFixture.bind text

        Assert.Equal<(string * GeneratedStep list * string) list>(
            [ "Main", [ ClosureStep 0 ], "closure_0"
              "Main", [ ClosureStep 1 ], "closure_1"
              "Main", [ ClosureStep 2 ], "closure_2"
              "Main", [ ClosureStep 3 ], "closure_3"
              "Main", [ ClosureStep 3; ClosureStep 0 ], "closure_0" ],
            GeneratedNameFixture.origins program
        )

    // A private bare-`fails` body is bound once per inference round and once finally. A round
    // publishes no closure environment, so a library ships exactly the final bind's environments
    // and no stray `type/closure_<n>_environment` row (review r1 F2).
    [<Fact; Trait("Category", "Native")>]
    member _.``inference rounds of a bare fails body publish no closure environment``() =
        let text =
            GeneratedNameFixture.libraryInterface
                "generated-name-bare-fails"
                ("module Lib;\n"
                 + "enum ReadError { Missing }\n"
                 + "func ReadA(code: i32): i32 fails ReadError { if code < 0 { fail ReadError.Missing; } return code; }\n"
                 + "func Apply(func action(): i32): i32 { return action(); }\n"
                 + "func First(code: i32): i32 fails { let seed = code; let value = Apply(|| seed + 1); return try ReadA(value); }\n"
                 + "func Second(code: i32): i32 fails { let offset = 2; let base = Apply(|| code - offset); return try First(base + offset); }\n"
                 + "export func Make[T](value: T): i32 { return Second(41) catch { error: ReadError => 0, }; }\n")

        Assert.DoesNotContain("/type/closure_", text)
        Assert.DoesNotContain("closure_at_", text)

    // Pre-existing (R59 confirmation): a generic application key of a declaration whose key is near
    // 240 characters exceeds the declaration cap and is refused by invalidOp, not reported.
    [<Fact>]
    member _.``an application key over 240 characters is refused by invalidOp today``() =
        let template =
            StableKey.create ("app/Main/function/" + String('F', 200)) |> Helpers.get

        Assert.Throws<InvalidOperationException>(fun () -> FunctionKeys.applicationKey template [ template ] |> ignore)
        |> ignore

    // Two projected functions with one key are an invariant failure (BKI252), never resolved by
    // keeping either; the smallest duplicated key is reported.
    [<Fact>]
    member _.``a duplicate function key is reported``() =
        let key value = StableKey.create value |> Helpers.get
        let one = key "app/Main/function/F/closure/0"
        let two = key "app/Main/function/E/closure/0"

        match
            ProjectionSourceIndex.uniqueFunctionKeys
                [ FunctionId.create 1, one
                  FunctionId.create 2, one
                  FunctionId.create 3, two
                  FunctionId.create 4, two
                  FunctionId.create 5, key "app/Main/function/F" ]
        with
        | Error(Malformed problem) ->
            Assert.Equal("BKI252 two functions have the stable key 'app/Main/function/E/closure/0'", problem)
        | other -> failwithf "expected BKI252, got %A" other

        Assert.True(
            ProjectionSourceIndex.uniqueFunctionKeys [ FunctionId.create 1, one; FunctionId.create 1, one ]
            |> Result.isOk
        )

    // A constant initializer never retains a generated callable body (SEM322, unchanged from the
    // parent): the walk numbers its closures, nested ones too, and binding still refuses them.
    [<Theory>]
    [<InlineData("|| 1")>]
    [<InlineData("|| { let inner: func(): i32 = || 2; return inner(); }")>]
    member _.``a closure in a constant initializer is still refused with SEM322``(initializer: string) =
        let source =
            "module Main;\nconst Pick: func(): i32 = "
            + initializer
            + ";\nexport func Main(): i32 { return Pick(); }\n"

        match Helpers.bind source with
        | Ok _ -> failwith "a constant initializer retained a closure"
        | Error diagnostics ->
            Assert.Equal<(string * string) list>(
                [ "SEM322", "constant initializer cannot retain generated callable bodies" ],
                diagnostics |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Message)
            )

    // CLOSURE-RAW-VIEW-EVIDENCE-001 (ruling BP-R62): a raw reconstruction inside a closure or defer
    // is recorded under the generated thunk that holds it, with the thunk's caller obligation
    // (none: a closure body is not implicitly unsafe, language/unsafe-ffi.md). HIR verification
    // authenticates the site, and the missing proof is the user's SEM397, never the infrastructure
    // HIR083 that the former known-defect pin recorded.
    [<Fact>]
    member _.``a raw view reconstructed inside a nested closure of an unsafe function is SEM397, not HIR083``() =
        GeneratedNameFixture.rejectsRawReconstructionWithSem397
            "generated-name-raw-view"
            ("module Main;\n"
             + "unsafe func Rebuild(values: Span[i32]): i32\n"
             + "{\n"
             + "    let outer: func(): i32 = || {\n"
             + "        let callback: func(View[i32]): i32 = |value| value;\n"
             + "        unsafe \"the pointer comes from this live initialized aligned span\"\n"
             + "        {\n"
             + "            return callback(View.FromRaw(values.AsPointer()));\n"
             + "        }\n"
             + "    };\n"
             + "    return outer();\n"
             + "}\n"
             + "export func Main(): i32 { var values = [42, 0]; return unsafe \"the span holds two live initialized aligned elements\" { Rebuild(values.AsSpan()) }; }\n")

    // TV-2c: a closure owned by a method names its thunk under the method's key, and a closure of
    // a library generic is authenticated where the library checks its template. Neither reaches
    // HIR083; the missing proof is the user's SEM397. (A capsule round trip of an admitted closure
    // site is unreachable: a closure body cannot assert extent, and derived extent needs FFI
    // result provenance.)
    [<Fact>]
    member _.``a raw view reconstructed inside a closure of an unsafe method is SEM397, not HIR083``() =
        GeneratedNameFixture.rejectsRawReconstructionWithSem397
            "generated-name-raw-view-method"
            ("module Main;\n"
             + "struct Holder\n"
             + "{\n"
             + "    Seed: i32;\n"
             + "    unsafe func Rebuild(self, values: Span[i32]): i32\n"
             + "    {\n"
             + "        let outer: func(): i32 = || {\n"
             + "            unsafe \"the pointer comes from this live initialized aligned span\"\n"
             + "            {\n"
             + "                let value = View.FromRaw(values.AsPointer());\n"
             + "                return value;\n"
             + "            }\n"
             + "        };\n"
             + "        return outer();\n"
             + "    }\n"
             + "}\n"
             + "export func Main(): i32 { var values = [42, 0]; let holder = Holder { Seed: 1 }; return unsafe \"the span holds two live initialized aligned elements\" { holder.Rebuild(values.AsSpan()) }; }\n")

    [<Fact>]
    member _.``a raw view reconstructed inside a closure of a library generic is SEM397 in the library``() =
        GeneratedNameFixture.rejectsLibraryRawReconstructionWithSem397
            "generated-name-raw-view-library"
            ("module Lib;\n"
             + "export unsafe func Rebuild[T](values: Span[T]): i32\n"
             + "{\n"
             + "    let outer: func(): i32 = || {\n"
             + "        unsafe \"the pointer comes from this live initialized aligned span\"\n"
             + "        {\n"
             + "            let value = View.FromRaw(values.AsPointer());\n"
             + "            return 42;\n"
             + "        }\n"
             + "    };\n"
             + "    return outer();\n"
             + "}\n")
            ("module Main;\n"
             + "import Lib.{Rebuild};\n"
             + "export func Main(): i32 { var values = [42, 0]; return unsafe \"the span holds two live initialized aligned elements\" { Rebuild[i32](values.AsSpan()) }; }\n")

    [<Fact>]
    member _.``a raw view reconstructed inside a defer of an unsafe function is SEM397, not HIR083``() =
        GeneratedNameFixture.rejectsRawReconstructionWithSem397
            "generated-name-raw-view-defer"
            ("module Main;\n"
             + "unsafe func Rebuild(values: Span[i32]): i32\n"
             + "{\n"
             + "    defer { unsafe \"the pointer comes from this live initialized aligned span\" { let value = View.FromRaw(values.AsPointer()); } }\n"
             + "    return 42;\n"
             + "}\n"
             + "export func Main(): i32 { var values = [42, 0]; return unsafe \"the span holds two live initialized aligned elements\" { Rebuild(values.AsSpan()) }; }\n")

    // The site names its thunk and asserts the thunk's (empty) caller obligation, so HIR
    // verification admits it; evidence naming the enclosing declaration or the sibling thunk, or
    // asserting the declaration's proof classes, is a forgery HIR083 refuses.
    [<Fact>]
    member _.``closure and defer reconstruction evidence names its thunk and forged owners stay HIR083``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let hir =
            "module Main; unsafe func Rebuild(values: Span[i32]): i32 { defer { unsafe \"the caller proves one element\" { let kept = View.FromRaw(values.AsPointer()); } } let read: func(): i32 = || { unsafe \"the caller proves one element\" { let value = View.FromRaw(values.AsPointer()); return value; } }; return read(); } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let rec evidenceIn statements =
            statements
            |> List.collect (function
                | HirLocalDeclaration(_, _, { Kind = HirUnary(HirViewFromRaw evidence, _) }, _) -> [ evidence ]
                | HirIf(_, yes, no, _) -> evidenceIn yes @ evidenceIn no
                | HirWhile(_, body, _)
                | HirLoop(body, _)
                | HirAwaitFor(body, _)
                | HirBlock(body, _) -> evidenceIn body
                | _ -> [])

        let sites =
            hir.Bodies
            |> List.collect (fun body -> evidenceIn body.Statements |> List.map (fun evidence -> body, evidence))

        Assert.Equal(2, sites.Length)

        for body, evidence in sites do
            Assert.NotEqual<string>("Rebuild", body.Name)
            Assert.Equal(body.Name, UnsafeSiteId.declarationName evidence.Site)
            Assert.True(evidence.AssertedProofClasses.IsEmpty)

        Assert.True(Hir.verify builtins hir |> Result.isOk, "thunk-named evidence authenticates")

        let forge (target: HirBody) replacement =
            let rec rewrite statements =
                statements
                |> List.map (function
                    | HirLocalDeclaration(local,
                                          mutable',
                                          ({ Kind = HirUnary(HirViewFromRaw current, operand) } as value),
                                          origin) ->
                        HirLocalDeclaration(
                            local,
                            mutable',
                            { value with
                                Kind = HirUnary(HirViewFromRaw(replacement current), operand) },
                            origin
                        )
                    | HirIf(condition, yes, no, origin) -> HirIf(condition, rewrite yes, rewrite no, origin)
                    | HirWhile(condition, body, origin) -> HirWhile(condition, rewrite body, origin)
                    | HirLoop(body, origin) -> HirLoop(rewrite body, origin)
                    | HirAwaitFor(body, origin) -> HirAwaitFor(rewrite body, origin)
                    | HirBlock(body, origin) -> HirBlock(rewrite body, origin)
                    | statement -> statement)

            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = target.FunctionId then
                            { body with
                                Statements = rewrite body.Statements }
                        else
                            body) }

        let refuses forged =
            match Hir.verify builtins forged with
            | Error problem -> Assert.Contains("HIR083", problem)
            | Ok _ -> Assert.Fail("forged raw reconstruction evidence authenticated")

        let renamed owner (current: UnsafeReconstructionEvidence) =
            { current with
                Site =
                    UnsafeSiteId.create
                        (UnsafeSiteId.moduleName current.Site)
                        owner
                        (UnsafeSiteId.category current.Site)
                        (UnsafeSiteId.range current.Site) }

        for body, _ in sites do
            refuses (forge body (renamed "Rebuild"))

            for other, _ in sites do
                if other.FunctionId <> body.FunctionId then
                    refuses (forge body (renamed other.Name))

            refuses (
                forge body (fun current ->
                    { current with
                        AssertedProofClasses =
                            Set.ofList [ ProvenanceProof; AlignmentProof; ExtentProof; InitializationProof ] })
            )

    // R86: a closure the origin walk did not see (the missing-origin path) is a compiler
    // invariant, never a user diagnostic: the binder reports it with category `Invariant`, and
    // the driver classifies any failed binding holding one as `CompilerInvariantFailure`.
    [<Fact>]
    member _.``a closure without a generated origin is a compiler invariant failure``() =
        let tree = Helpers.parse "module Main; export func Main(): i32 { return 42; }"
        let range = TextRange.create 7 3

        let problem =
            match GeneratedNames.closure (GeneratedNames.ofBody tree.FileId []) range with
            | Error problem -> problem
            | Ok _ -> failwith "an empty body has no closure origin"

        let invariant = BindingModel.invariantDiagnostic tree range problem
        let user = BindingModel.diagnostic "SEM001" tree range "a user problem"

        match DriverBindFailure.classify id [ user; invariant ] with
        | CompilerInvariantFailure message ->
            Assert.Contains("has no generated origin", message)
            Assert.DoesNotContain("SEM", message)
        | other -> failwith $"classified as {other}"

        // Classification precedes localization (CompilerFailure.localize gives the boundary
        // shape), so the driver-internal failure is the unlocalized user diagnostic itself.
        Assert.Equal(UserDiagnostics [ user ], DriverBindFailure.classify id [ user ])
