// What this file is:
// Per-module namespace and strict import visibility tests. `ModuleNamespaceTests` is one xUnit
// collection in the package domain, beside ModulePackageTests.
// What it does:
// Builds small dependency graphs (libraries with several modules, direct and transitive packages)
// and checks the MODULES-NAMESPACE-001 acceptance that needs more than one package: a named import
// binds the declaration it names by identity, a loaded but unimported declaration is not nameable
// (SEM373) while its identity stays usable, pattern qualifiers compare type identity, same-named
// declarations of two modules keep their own layouts, keys and conformances through source and
// source-free consumers, the published host resolves imports exactly as a build does, canonical
// fixes pair same-named interfaces by module and candidate repairs bind through the imports, and
// the projected module list is verified and part of the public contract.
// Why and how:
// Corpus package cases cover one package with lib/ dependencies only; these cases write their own
// libraries under a fresh artifact root, build them through Service.build and run the executables,
// and compile source-free consumers against the published bundles with real `import` lines.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "syntax")>]
type ModuleNamespaceTests() =
    static let directModuleScope imported files =
        let tree =
            files
            |> List.map (fun (file, text: string) -> $"C:/scope/src/{file}", $"src/{file}", Encoding.UTF8.GetBytes text)
            |> PackageSources.create "C:/scope/buk.toml" None
            |> Result.mapError string
            |> Helpers.get
            |> Parser.parsePackage

        Assert.Empty tree.Diagnostics
        let scope, problems = ModuleScope.create (LayerScope()) tree imported
        Assert.Empty problems

        let range name =
            let member' =
                tree.Modules |> List.find (fun value -> PackageModules.name value = name)

            member'.Path.Head.Range

        scope, range

    // Writes `text` at `relative` under `root`.
    static let write (root: string) (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    static let dependencyTable (dependencies: string list) =
        match dependencies with
        | [] -> ""
        | _ ->
            "[dependencies]\n"
            + (dependencies
               |> List.map (fun name -> $"{name} = {{ path = \"../{name}\", version = \"1.0.0\" }}\n")
               |> String.concat "")

    static let library (name: string) (dependencies: string list) =
        $"[package]\nname = \"{name}\"\nversion = \"1.0.0\"\nkind = \"library\"\nroot = \"src\"\n"
        + dependencyTable dependencies

    static let executable (name: string) (dependencies: string list) =
        $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        + dependencyTable dependencies

    // Writes a package named `name` (its manifest and member files) under `root`.
    static let package root (name: string) (manifest: string) (files: (string * string) list) =
        write root $"{name}/buk.toml" manifest

        for file, text in files do
            write root $"{name}/src/{file}" text

    static let build (root: string) (name: string) =
        Service.build (Path.Combine(root, name, "buk.toml")) (Path.Combine(root, "out-" + name))

    static let diagnostics result =
        match result with
        | Error(UserDiagnostics diagnostics) -> diagnostics
        | other -> failwithf "expected source diagnostics, got %A" other

    static let succeeds expected result =
        match result with
        | Ok(artifact: BuildArtifact) -> Assert.Equal(expected, Helpers.run artifact.ExecutablePath)
        | other -> failwithf "expected a program exiting %d, got %A" expected other

    static let hasId (id: string) (diagnostics: Diagnostic list) =
        Assert.True(
            diagnostics |> List.exists (fun diagnostic -> diagnostic.Id = id),
            $"expected {id}, got %A{diagnostics |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Message)}"
        )

    // The diagnostics are exactly `expected` (as a multiset of IDs).
    static let onlyIds (expected: string list) (diagnostics: Diagnostic list) =
        Assert.Equal<string list>(List.sort expected, diagnostics |> List.map _.Id |> List.sort)

    static let published (root: string) (name: string) (packages: (string * bool) list) (source: string) =
        Service.compilePublishedSourceFree
            (Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 1)
            (Encoding.UTF8.GetBytes source)
            [ for package, direct in packages ->
                  StableKey.create package |> Helpers.get, Path.Combine(root, "out-" + name, package + ".bki"), direct ]

    // Links a published consumer against the dependency objects of a build and runs it.
    static let runPublished (artifact: BuildArtifact) (compiled: SourceFreeConsumerCompilation) (directory: string) =
        NativeSupport.linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] directory
        |> Helpers.run

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``module views preserve unbound public choice raw fallback and ordered duplicates``() =
        let scope, range =
            directModuleScope
                ImportedNames.empty
                [ "a.buk",
                  "module Private; func Choice(): i32 { return 1; } internal func Order(): i32 { return 1; } func OnlyPrivate(): i32 { return 1; }"
                  "b.buk",
                  "module Public; internal func Choice(): i32 { return 2; } internal func Order(): i32 { return 2; }"
                  "c.buk", "module Use;" ]

        let entries =
            [ "Choice", range "Private", "private-first"
              "Choice", range "Public", "public"
              "Choice", range "Private", "private-duplicate"
              "Order", range "Public", "public-order"
              "Order", range "Private", "private-order"
              "OnlyPrivate", range "Private", "only-private"
              "Undeclared", range "Private", "undeclared" ]

        let observed = ResizeArray<string>()

        let table =
            ModuleScope.view
                scope
                (seq {
                    for name, range, value in entries do
                        observed.Add name
                        yield name, range, value
                })

        Assert.Equal<string list>(entries |> List.map (fun (name, _, _) -> name), List.ofSeq observed)

        let common =
            Map.ofList [ "OnlyPrivate", "only-private"; "Undeclared", "undeclared" ]

        Assert.Equal<Map<string, string>>(
            common |> Map.add "Choice" "private-first" |> Map.add "Order" "private-order",
            ModuleScope.at scope table (range "Private")
        )

        let publicView =
            common |> Map.add "Choice" "public" |> Map.add "Order" "public-order"

        Assert.Equal<Map<string, string>>(publicView, ModuleScope.at scope table (range "Public"))
        Assert.Equal<Map<string, string>>(publicView, ModuleScope.at scope table (range "Use"))

        let fallback =
            common |> Map.add "Choice" "private-first" |> Map.add "Order" "public-order"

        Assert.Equal<Map<string, string>>(fallback, ModuleScope.at scope table SyntheticOrigin.range)

        Assert.Equal<Map<string, string>>(
            fallback,
            ModuleScope.at scope table (TextRange.create System.Int32.MaxValue 1)
        )

        let reordered = ModuleScope.view scope (List.rev entries)
        Assert.Equal("private-duplicate", (ModuleScope.at scope reordered (range "Private"))["Choice"])
        Assert.Equal("private-order", (ModuleScope.at scope reordered (range "Use"))["Order"])
        Assert.Equal("public", (ModuleScope.at scope table (range "Use"))["Choice"])

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``module views retain all-kind claims and exact unresolved import precedence``() =
        let function' identity =
            ImportedName.Function(FunctionId.create identity)

        let type' identity =
            ImportedName.Type(TypeId.create identity)

        let imported =
            { ImportedNames.empty with
                Modules = Map.ofList [ "Using", Map.ofList [ "DepRight", function' 1; "DepWrong", type' 2 ] ]
                Prelude =
                    Map.ofList
                        [ "OwnFunction", function' 3
                          "OwnType", function' 3
                          "OwnAlias", function' 3
                          "OwnInterface", function' 3
                          "OwnConstant", function' 3
                          "WrongPackage", function' 3
                          "DepWrong", function' 3
                          "DepMissing", function' 3
                          "PreludeGood", function' 4
                          "PreludeWrong", type' 5 ] }

        let scope, range =
            directModuleScope
                imported
                [ "a.buk",
                  "module Own; func OwnFunction(): i32 { return 1; } struct OwnType { } type OwnAlias = i32; interface OwnInterface { } const OwnConstant: i32 = 1;"
                  "b.buk",
                  "module Provider; internal func ExactPackage(): i32 { return 1; } internal struct WrongPackage { }"
                  "c.buk",
                  "module Using; import Provider.{ExactPackage, WrongPackage}; import Ext.{DepRight, DepWrong, DepMissing};" ]

        let ownNames =
            [ "OwnFunction"; "OwnType"; "OwnAlias"; "OwnInterface"; "OwnConstant" ]

        let own =
            ModuleScope.view
                scope
                ([ for name in ownNames do
                       yield name, range "Provider", "unrelated" ]
                 @ [ "OwnFunction", range "Own", "own" ])

        Assert.Equal<Map<string, string>>(Map.ofList [ "OwnFunction", "own" ], ModuleScope.at scope own (range "Own"))

        let pick =
            function
            | ImportedName.Function identity -> Some $"function-{FunctionId.value identity}"
            | _ -> None

        let owned = ModuleScope.withImported scope pick own

        Assert.Equal<Map<string, string>>(
            Map.ofList
                [ "OwnFunction", "own"
                  "DepRight", "function-1"
                  "DepWrong", "function-3"
                  "DepMissing", "function-3"
                  "WrongPackage", "function-3"
                  "PreludeGood", "function-4" ],
            ModuleScope.at scope owned (range "Own")
        )

        let imports =
            ModuleScope.view
                scope
                [ "ExactPackage", range "Provider", "package"
                  "WrongPackage", range "Own", "wrong-kind"
                  "DepRight", range "Own", "unrelated"
                  "DepWrong", range "Own", "unrelated"
                  "DepMissing", range "Own", "unrelated"
                  "PreludeGood", range "Own", "unrelated"
                  "PreludeWrong", range "Own", "unrelated" ]

        Assert.Equal<Map<string, string>>(
            Map.ofList [ "ExactPackage", "package" ],
            ModuleScope.at scope imports (range "Using")
        )

        let resolved = ModuleScope.withImported scope pick imports

        Assert.Equal<Map<string, string>>(
            Map.ofList
                [ "ExactPackage", "package"
                  "DepRight", "function-1"
                  "PreludeGood", "function-4"
                  "OwnFunction", "function-3"
                  "OwnType", "function-3"
                  "OwnAlias", "function-3"
                  "OwnInterface", "function-3"
                  "OwnConstant", "function-3" ],
            ModuleScope.at scope resolved (range "Using")
        )

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``module views preserve unnamed filtering named bindings and single-module outside ranges``() =
        let function' identity =
            ImportedName.Function(FunctionId.create identity)

        let imported =
            { ImportedNames.empty with
                Modules = Map.ofList [ "Named", Map.ofList [ "Same", function' 2; "Filtered", function' 3 ] ]
                Prelude = Map.ofList [ "P", function' 4 ]
                Unnamed =
                    Map.ofList
                        [ "Same", function' 1
                          "Filtered", ImportedName.Type(TypeId.create 1)
                          "P", function' 5 ] }

        let scope, range =
            directModuleScope
                imported
                [ "a.buk", "module Named; import Ext.{Same, Filtered};"
                  "b.buk", "module Use;" ]

        let pick =
            function
            | ImportedName.Function identity -> Some(FunctionId.value identity)
            | _ -> None

        let table = ModuleScope.view scope Seq.empty |> ModuleScope.withImported scope pick
        let unbound = Map.ofList [ "Same", 1; "Filtered", 3; "P", 4 ]
        Assert.Equal<Map<string, int>>(unbound, ModuleScope.at scope table (range "Use"))
        Assert.Equal<Map<string, int>>(unbound, ModuleScope.at scope table SyntheticOrigin.range)

        Assert.Equal<Map<string, int>>(
            Map.ofList [ "Same", 2; "Filtered", 3; "P", 4 ],
            ModuleScope.at scope table (range "Named")
        )

        let single, singleRange =
            directModuleScope
                { ImportedNames.empty with
                    Modules = Map.ofList [ "Only", Map.ofList [ "Wrong", ImportedName.Type(TypeId.create 2) ] ] }
                [ "only.buk", "module Only; import Ext.{Wrong};" ]

        let singleTable =
            ModuleScope.view single [ "Wrong", singleRange "Only", "wrong-kind" ]

        Assert.Empty(ModuleScope.at single singleTable (TextRange.create System.Int32.MaxValue 1))
        Assert.Equal("wrong-kind", (ModuleScope.at single singleTable SyntheticOrigin.range)["Wrong"])

    [<Fact; Trait("Category", "Native")>]
    member _.``a named import binds the declaration it names, not a same-named one reached through a signature``() =
        let root = Helpers.testArtifactRoot "namespace-named-import"

        package
            root
            "g2"
            (library "g2" [])
            [ "a.buk", "module G2.A;\n\nexport struct Point\n{\n    value: i32;\n}\n"
              "b.buk",
              "module G2.B;\n\nexport struct Point\n{\n    value: i32;\n    scale: i32;\n}\n\nexport func Scaled(p: Point): i32\n{\n    return p.value * 10;\n}\n" ]

        let consumer name (source: string) =
            package root name (executable name [ "g2" ]) [ "main.buk", source ]
            build root name

        // G2.A's Point is not the Point that Scaled takes: an argument type mismatch (SEM019), and
        // G2.B's field `scale` is no field of the imported Point.
        consumer
            "g2-mismatch"
            "module Main;\n\nimport G2.A.{Point};\nimport G2.B.{Scaled};\n\nexport func Main(): i32\n{\n    return Scaled(Point { value: 4 });\n}\n"
        |> diagnostics
        |> hasId "SEM019"

        consumer
            "g2-fields"
            "module Main;\n\nimport G2.A.{Point};\nimport G2.B.{Scaled};\n\nexport func Main(): i32\n{\n    let point = Point { value: 4, scale: 2 };\n    return point.value;\n}\n"
        |> diagnostics
        |> List.exists (fun diagnostic -> diagnostic.Message.Contains "scale")
        |> Assert.True

        // Importing the declaration Scaled takes builds: 4 * 10 + 2.
        consumer
            "g2-matching"
            "module Main;\n\nimport G2.B.{Point, Scaled};\n\nexport func Main(): i32\n{\n    return Scaled(Point { value: 4, scale: 1 }) + 2;\n}\n"
        |> succeeds 42

        // The same holds for an interface and a generic type.
        package
            root
            "g"
            (library "g" [])
            [ "a.buk",
              "module G.A;\n\nexport interface Measure\n{\n    func Size(self): i32;\n}\n\nexport struct Crate[T]\n{\n    value: T;\n}\n"
              "b.buk",
              "module G.B;\n\nexport interface Measure\n{\n    func Size(self): i32;\n}\n\nexport struct Crate[T]\n{\n    value: T;\n}\n\nexport func Total[M](value: M): i32 requires M: Measure\n{\n    return value.Size();\n}\n\nexport func Open(c: Crate[i32]): i32\n{\n    return c.value;\n}\n" ]

        let generic name (imports: string) =
            package
                root
                name
                (executable name [ "g" ])
                [ "main.buk",
                  $"module Main;\n\n{imports}\n\nstruct Probe\n{{\n    v: i32;\n}}\n\nconform Probe to Measure\n{{\n    func Size(self): i32 {{ return self.v; }}\n}}\n\nexport func Main(): i32\n{{\n    return Total(Probe {{ v: 1 }}) + Open(Crate[i32] {{ value: 41 }});\n}}\n" ]

            build root name

        // G.A's Measure is not the bound of G.B's Total (SEM095), and G.A's Crate is not the Crate
        // that G.B's Open takes (SEM019).
        generic "g-measure" "import G.A.{Measure};\nimport G.B.{Crate, Total, Open};"
        |> diagnostics
        |> hasId "SEM095"

        generic "g-crate" "import G.A.{Crate};\nimport G.B.{Measure, Total, Open};"
        |> diagnostics
        |> hasId "SEM019"

        generic "g-matching" "import G.B.{Measure, Crate, Total, Open};" |> succeeds 42

        // Across two packages.
        package root "ga" (library "ga" []) [ "ga.buk", "module GA;\n\nexport struct Point\n{\n    value: i32;\n}\n" ]

        package
            root
            "gb"
            (library "gb" [])
            [ "gb.buk",
              "module GB;\n\nexport struct Point\n{\n    value: i32;\n}\n\nexport func Scaled(p: Point): i32\n{\n    return p.value * 10;\n}\n" ]

        package
            root
            "gab"
            (executable "gab" [ "ga"; "gb" ])
            [ "main.buk",
              "module Main;\n\nimport GA.{Point};\nimport GB.{Scaled};\n\nexport func Main(): i32\n{\n    return Scaled(Point { value: 4 });\n}\n" ]

        build root "gab" |> diagnostics |> hasId "SEM019"

        // A library whose Mid.A returns Geo.A.Point while Mid.B uses Geo.B's functions builds:
        // 40 + 2.
        package
            root
            "geo"
            (library "geo" [])
            [ "a.buk", "module Geo.A;\n\nexport struct Point\n{\n    value: i32;\n}\n"
              "b.buk",
              "module Geo.B;\n\nexport struct Point\n{\n    wide: i64;\n}\n\nexport func Narrow(p: Point): i32\n{\n    return i32.Truncate(p.wide);\n}\n" ]

        package
            root
            "mid"
            (library "mid" [ "geo" ])
            [ "a.buk",
              "module Mid.A;\n\nimport Geo.A.{Point};\n\nexport func MakeA(): Point\n{\n    return Point { value: 40 };\n}\n"
              "b.buk",
              "module Mid.B;\n\nimport Geo.B.{Point, Narrow};\n\nexport func UseB(): i32\n{\n    return Narrow(Point { wide: 2 });\n}\n" ]

        package
            root
            "midapp"
            (executable "midapp" [ "mid" ])
            [ "main.buk",
              "module Main;\n\nimport Mid.A.{MakeA};\nimport Mid.B.{UseB};\n\nexport func Main(): i32\n{\n    return MakeA().value + UseB();\n}\n" ]

        build root "midapp" |> succeeds 42

    // The regression that failed before strict import visibility: `Hidden` is Lib's private
    // function, loaded only because UseHidden's capsule calls it; naming it compiled and ran.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a declaration loaded only through a capsule or a transitive package confers no name``() =
        let root = Helpers.testArtifactRoot "namespace-capsule-leak"

        package
            root
            "lib"
            (library "lib" [])
            [ "lib.buk",
              "module Lib;\n\nfunc Hidden(): i32\n{\n    return 7;\n}\n\nstruct Crate\n{\n    v: i32;\n}\n\nenum Tag\n{\n    One,\n    Two\n}\n\ninterface Hi\n{\n    func Get(self): i32;\n}\n\nconform Crate to Hi\n{\n    func Get(self): i32 { return self.v; }\n}\n\nfunc Read[W](item: W): i32 requires W: Hi\n{\n    return W.Get(item);\n}\n\nexport func UseHidden[T](value: T): i32\n{\n    let tag = Tag.One;\n    if tag is Tag.Two { return 0; }\n    return Hidden() + Read(Crate { v: 0 });\n}\n" ]

        let app name (body: string) (declarations: string) =
            package
                root
                name
                (executable name [ "lib" ])
                [ "main.buk",
                  $"module Main;\n\nimport Lib.{{UseHidden}};\n{declarations}\nexport func Main(): i32\n{{\n{body}\n}}\n" ]

            build root name

        let leak =
            app "leak" "    return UseHidden[i32](1) + Hidden() + 28;" "" |> diagnostics

        hasId "SEM373" leak

        Assert.Contains(
            leak,
            fun diagnostic ->
                diagnostic.Id = "SEM373"
                && diagnostic.Message.Contains "private or internal to package 'lib'"
        )

        // Every kind the capsule reaches stays nameless: a private type, an enum case, an
        // interface used as a bound, and a function used as a value. Each use reports SEM373
        // once and nothing else.
        let privateUse name (body: string) (declarations: string) =
            let found = app name body declarations |> diagnostics
            onlyIds [ "SEM373" ] found

            Assert.Contains(found, fun diagnostic -> diagnostic.Message.Contains "private or internal to package 'lib'")

        privateUse "leak-type" "    let crate = Crate { v: 15 };\n    return UseHidden[i32](1) + 35;" ""
        privateUse "leak-enum" "    let tag = Tag.One;\n    return UseHidden[i32](1) + 35;" ""

        privateUse
            "leak-interface"
            "    return UseHidden[i32](1) + 35;"
            "\nfunc Bound[T](value: T): i32 requires T: Hi\n{\n    return 0;\n}\n"

        privateUse "leak-value" "    let f = Hidden;\n    return UseHidden[i32](1) + 35;" ""

        // The identity stays usable: UseHidden[i32] runs Hidden, 7 + 35, and a local Hidden of the
        // same name is no conflict.
        let artifact =
            app "identity" "    return UseHidden[i32](1) + Hidden();" "\nfunc Hidden(): i32\n{\n    return 35;\n}\n"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // The same consumer compiles source-free against the published bundle and runs natively.
        let compiled =
            published
                root
                "identity"
                [ "lib", true ]
                "module Main;\n\nimport Lib.{UseHidden};\n\nexport func Main(): i32\n{\n    return UseHidden[i32](1) + 35;\n}\n"
            |> Helpers.get

        Assert.Equal(42, runPublished artifact compiled (Path.Combine(root, "source-free")))

        // A transitive package's exported declaration is loaded (Mid's capsule reaches it) but the
        // consumer cannot import it: SEM373 says the package must be added.
        package
            root
            "mid"
            (library "mid" [ "lib" ])
            [ "mid.buk",
              "module Mid;\n\nimport Lib.{UseHidden};\n\nexport func Twice[T](value: T): i32\n{\n    return UseHidden[T](value) * 2;\n}\n" ]

        package
            root
            "top"
            (executable "top" [ "mid" ])
            [ "main.buk",
              "module Main;\n\nimport Mid.{Twice};\n\nexport func Main(): i32\n{\n    return Twice[i32](1) + UseHidden[i32](1) + 21;\n}\n" ]

        let transitive = build root "top" |> diagnostics

        Assert.Contains(
            transitive,
            fun diagnostic ->
                diagnostic.Id = "SEM373"
                && diagnostic.Message.Contains "not a dependency of this package"
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``a loaded but unimported dependency declaration is nameable only through an import``() =
        let root = Helpers.testArtifactRoot "namespace-loaded"

        package
            root
            "kern"
            (library "kern" [])
            [ "kern.buk",
              "module Kern;\n\nexport interface Sink\n{\n    func Put(change self, value: i32);\n}\n\nexport func Poke[W](change sink: W) requires W: Sink\n{\n    W.Put(change sink, 5);\n}\n" ]

        // Render2's capsule reaches Builder, so Builder is loaded into every consumer of Render2.
        package
            root
            "mem"
            (library "mem" [ "kern" ])
            [ "mem.buk",
              "module Mem;\n\nimport Kern.{Sink, Poke};\n\nexport struct Builder\n{\n    Total: i32;\n}\n\nconform Builder to Sink\n{\n    func Put(change self, value: i32) { self.Total = self.Total + value; }\n}\n\nexport func Render2[T](value: T): i32\n{\n    var builder = Builder { Total: 0 };\n    Poke(change builder);\n    return builder.Total;\n}\n" ]

        let app name (imports: string) (body: string) =
            package
                root
                name
                (executable name [ "mem" ])
                [ "main.buk", $"module Main;\n\nimport Mem.{{{imports}}};\n\nexport func Main(): i32\n{{\n{body}\n}}\n" ]

            build root name

        let unimported =
            app
                "unimported"
                "Render2"
                "    let builder = Builder { Total: 1 };\n    return Render2(4) + 36 + builder.Total;"
            |> diagnostics

        Assert.Contains(
            unimported,
            fun diagnostic ->
                diagnostic.Id = "SEM373"
                && diagnostic.Message.Contains "import Mem.{Builder};"
                && diagnostic.Message.Contains "module Main"
        )

        // Importing it makes the use valid: 5 + 36 + 1.
        app
            "imported"
            "Render2, Builder"
            "    let builder = Builder { Total: 1 };\n    return Render2(4) + 36 + builder.Total;"
        |> succeeds 42

        // Importing only Render2 and never naming Builder builds: its capsule still dispatches
        // through Builder's conformance to Kern's Sink.
        app "render-only" "Render2" "    return Render2(4) + 37;" |> succeeds 42

    [<Fact; Trait("Category", "Native")>]
    member _.``pattern qualifiers compare type identity across packages``() =
        let root = Helpers.testArtifactRoot "namespace-patterns"

        package
            root
            "mem"
            (library "mem" [])
            [ "mem.buk",
              "module Mem;\n\nexport enum Kind\n{\n    First,\n    Second\n}\n\nexport func Classify(value: i32): Kind\n{\n    if value == 1 { return Kind.First; }\n    return Kind.Second;\n}\n\nexport struct Builder\n{\n    Total: i32;\n}\n\nexport func MakeBuilder(): Builder\n{\n    return Builder { Total: 1 };\n}\n\nexport union Maybe[T] { Nothing, Just(T) }\n\nexport type IntMaybe = Maybe[i32];\n\nexport func MakeMaybe(): Maybe[i32]\n{\n    return .Just(20);\n}\n" ]

        let app name (source: string) =
            package root name (executable name [ "mem" ]) [ "main.buk", source ]
            build root name

        // Main's own Kind is not Mem.Kind, whatever the spelling.
        app
            "own-kind"
            "module Main;\n\nimport Mem.{Classify};\n\nenum Kind\n{\n    Second,\n    First\n}\n\nexport func Main(): i32\n{\n    if Classify(1) is Kind.First { return 42; }\n    return 0;\n}\n"
        |> diagnostics
        |> onlyIds [ "SEM052" ]

        app
            "own-builder"
            "module Main;\n\nimport Mem.{MakeBuilder};\n\nstruct Builder\n{\n    Total: i32;\n}\n\nexport func Main(): i32\n{\n    if MakeBuilder() is Builder { Total: 1 } { return 42; }\n    return 0;\n}\n"
        |> diagnostics
        |> onlyIds [ "SEM070" ]

        // Main's own generic Maybe and its alias of Maybe[i32] are not Mem's, although spelled alike.
        app
            "own-generic"
            "module Main;\n\nimport Mem.{MakeMaybe};\n\nunion Maybe[T] { Nothing, Just(T) }\n\ntype Mine = Maybe[i32];\n\nexport func Main(): i32\n{\n    let maybe = MakeMaybe();\n    if maybe is Maybe.Just(value) { return value; }\n    if maybe is Mine.Just(again) { return again; }\n    return 42;\n}\n"
        |> diagnostics
        |> onlyIds [ "SEM052"; "SEM052" ]

        // A qualifier the module never imports is an unimported dependency name.
        app
            "unimported-kind"
            "module Main;\n\nimport Mem.{Classify};\n\nexport func Main(): i32\n{\n    if Classify(1) is Kind.Second { return 0; }\n    return 42;\n}\n"
        |> diagnostics
        |> hasId "SEM373"

        // With the import, the qualifier names the matched type.
        app
            "imported-kind"
            "module Main;\n\nimport Mem.{Classify, Kind, MakeBuilder, Builder};\n\nexport func Main(): i32\n{\n    if Classify(1) is Kind.First and MakeBuilder() is Builder { Total: 1 } { return 42; }\n    return 0;\n}\n"
        |> succeeds 42

        // An imported generic type qualifies a value of its application, and an imported or local
        // alias qualifies a value of its target: 20 + 2 + 20 through `is` and match arms.
        app
            "imported-generic"
            "module Main;\n\nimport Mem.{Maybe, IntMaybe, MakeMaybe, Classify, Kind};\n\ntype K = Kind;\n\nexport func Main(): i32\n{\n    let maybe = MakeMaybe();\n    var total = 0;\n    if maybe is Maybe.Just(value) { total = total + value; }\n    if Classify(2) is K.Second { total = total + 2; }\n    let inner = match maybe\n    {\n        IntMaybe.Just(x) => x,\n        IntMaybe.Nothing => 0,\n    };\n    return total + inner;\n}\n"
        |> succeeds 42

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``same-named declarations of two library modules keep their own identities through every table``() =
        let root = Helpers.testArtifactRoot "namespace-tables"

        // Each module declares the same exported function, generic function, type, generic type,
        // constant, alias and interface with a conformance; only layouts and values differ.
        let model (path: string) (value: int) (limit: int) (extra: string) =
            let picked = if value = 40 then "first" else "second"

            $"module {path};\n\nexport type Count = i32;\n\nexport const Limit: Count = {limit};\n\nexport interface Sized\n{{\n    func Size(self): i32;\n}}\n\nexport struct Cell\n{{\n    value: i32;{extra}\n}}\n\nconform Cell to Sized\n{{\n    func Size(self): i32 {{ return {value}; }}\n}}\n\nexport struct Holder[T]\n{{\n    item: T;\n    tag: i32;\n}}\n\nexport func Pick[T](first: T, second: T): T requires T: Copy\n{{\n    return {picked};\n}}\n\nfunc Helper(): i32\n{{\n    return {value};\n}}\n\nexport func Value(): i32\n{{\n    return Helper();\n}}\n"

        package
            root
            "model"
            (library "model" [])
            [ "a.buk", model "Model.A" 40 1 ""
              "b.buk", model "Model.B" 2 20 "\n    extra: i64;" ]

        // Main uses Model.A's declarations and App.Other Model.B's, with the same names:
        // A: Value 40 + Size 40 + Pick(1, 9) 1 + Holder tag 0 = 81; B: Value 2 + Size 2 + Pick(9, 1) 1
        // + Limit 20 + extra 16 = 41; 81 - 41 + 2 = 42.
        let mainSource =
            "module Main;\n\nimport Model.A.{Value, Cell, Pick, Holder};\nimport App.Other.{Other};\n\nexport func Main(): i32\n{\n    let cell = Cell { value: 0 };\n    let holder = Holder[i32] { item: 5, tag: 0 };\n    let a = Value() + cell.Size() + Pick[i32](1, 9) + holder.tag;\n    return a - Other() + 2;\n}\n"

        let otherSource =
            "module App.Other;\n\nimport Model.B.{Value, Cell, Pick, Limit, Count};\n\ninternal func Other(): i32\n{\n    let cell = Cell { value: 0, extra: 16 };\n    let limit: Count = Limit;\n    return Value() + cell.Size() + Pick[i32](9, 1) + limit + i32.Truncate(cell.extra);\n}\n"

        package root "app" (executable "app" [ "model" ]) [ "main.buk", mainSource; "other.buk", otherSource ]
        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // The bundle carries distinct module-qualified keys for each module.
        let bundlePath = Path.Combine(root, "out-app", "model.bki")
        let text = Encoding.UTF8.GetString(File.ReadAllBytes bundlePath)

        for module' in [ "Model.A"; "Model.B" ] do
            for kind, name in
                [ "function", "Value"
                  "function", "Pick"
                  "type", "Cell"
                  "type", "Holder"
                  "const", "Limit"
                  "alias", "Count"
                  "interface", "Sized" ] do
                Assert.Contains($"model/{module'}/{kind}/{name}", text)

        Assert.DoesNotContain("function/Helper", text)

        // The same two-module consumer compiles source-free and runs natively.
        let sources =
            [ "main.buk", mainSource; "other.buk", otherSource ]
            |> List.map (fun (file, source: string) ->
                Path.Combine(root, "published", "src", file), "src/" + file, Encoding.UTF8.GetBytes source)
            |> PackageSources.create (Path.Combine(root, "published", "buk.toml")) (Some "src/main.buk")
            |> Result.mapError string
            |> Helpers.get

        let compiled =
            Service.compilePublishedPackageSourceFree
                (Target.admittedHost () |> Helpers.get)
                sources
                [ StableKey.create "model" |> Helpers.get, bundlePath, true ]
            |> Helpers.get

        Assert.Equal(42, runPublished artifact compiled (Path.Combine(root, "source-free")))

    [<Fact; Trait("Category", "Native")>]
    member _.``two modules import one name from two dependency packages source-free``() =
        let root = Helpers.testArtifactRoot "namespace-two-packages"

        for name, module', value in [ "p", "P", 40; "q", "Q", 2 ] do
            package
                root
                name
                (library name [])
                [ $"{name}.buk", $"module {module'};\n\nexport func Helper(): i32\n{{\n    return {value};\n}}\n" ]

        let mainSource =
            "module Main;\n\nimport P.{Helper};\nimport App.Other.{Two};\n\nexport func Main(): i32\n{\n    return Helper() + Two();\n}\n"

        let otherSource =
            "module App.Other;\n\nimport Q.{Helper};\n\ninternal func Two(): i32\n{\n    return Helper();\n}\n"

        package root "app" (executable "app" [ "p"; "q" ]) [ "main.buk", mainSource; "other.buk", otherSource ]
        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sources =
            [ "main.buk", mainSource; "other.buk", otherSource ]
            |> List.map (fun (file, source: string) ->
                Path.Combine(root, "published", "src", file), "src/" + file, Encoding.UTF8.GetBytes source)
            |> PackageSources.create (Path.Combine(root, "published", "buk.toml")) (Some "src/main.buk")
            |> Result.mapError string
            |> Helpers.get

        let compiled =
            Service.compilePublishedPackageSourceFree
                (Target.admittedHost () |> Helpers.get)
                sources
                [ for name in [ "p"; "q" ] ->
                      StableKey.create name |> Helpers.get, Path.Combine(root, "out-app", name + ".bki"), true ]
            |> Helpers.get

        Assert.Equal(42, runPublished artifact compiled (Path.Combine(root, "source-free")))

    // The published source-free host resolves imports through the one import owner, so it and a
    // build report the same problem at the same place (decision MD6).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``the published host and a build agree on import problems``() =
        let root = Helpers.testArtifactRoot "namespace-host-agreement"

        package
            root
            "model"
            (library "model" [])
            [ "a.buk", "module Model.A;\n\nexport func Seed(): i32\n{\n    return 40;\n}\n"
              "p.buk",
              "module Model.P;\n\nfunc Hidden(): i32\n{\n    return 1;\n}\n\nexport func Seen(): i32\n{\n    return Hidden();\n}\n\nexport func Twice[T](value: T): i32\n{\n    return Hidden() * 2;\n}\n"
              // A module that exports nothing: its path still resolves (decision MN9).
              "q.buk", "module Model.Q;\n\ninternal func Quiet(): i32\n{\n    return 2;\n}\n" ]

        // A build that publishes the model bundle.
        package
            root
            "seed"
            (executable "seed" [ "model" ])
            [ "main.buk",
              "module Main;\n\nimport Model.A.{Seed};\n\nexport func Main(): i32\n{\n    return Seed() + 2;\n}\n" ]

        build root "seed" |> succeeds 42

        let both name (files: (string * string) list) =
            package root name (executable name [ "model" ]) files

            let built =
                build root name
                |> diagnostics
                |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Range |> Option.map _.Start)

            let sources =
                files
                |> List.map (fun (file, source: string) ->
                    Path.Combine(root, name + "-published", "src", file), "src/" + file, Encoding.UTF8.GetBytes source)
                |> PackageSources.create (Path.Combine(root, name + "-published", "buk.toml")) (Some "src/main.buk")
                |> Result.mapError string
                |> Helpers.get

            let hosted =
                match
                    Service.compilePublishedPackageSourceFree
                        (Target.admittedHost () |> Helpers.get)
                        sources
                        [ StableKey.create "model" |> Helpers.get, Path.Combine(root, "out-seed", "model.bki"), true ]
                with
                | Error(ConsumerDiagnostics diagnostics) -> diagnostics
                | other -> failwithf "expected consumer diagnostics, got %A" other

            let hostedIds =
                hosted
                |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Range |> Option.map _.Start)

            Assert.Equal<(string * int option) list>(List.sort built, List.sort hostedIds)
            hosted

        // The consumer's own module Model.A beside the dependency's Model.A is ambiguous.
        both
            "own-module"
            [ "main.buk",
              "module Main;\n\nimport Model.A.{Seed};\n\nexport func Main(): i32\n{\n    return Seed();\n}\n"
              "a.buk", "module Model.A;\n\ninternal func Local(): i32\n{\n    return 1;\n}\n" ]
        |> hasId "SEM367"

        // A private declaration and a module without exports: SEM212 on both routes.
        both
            "private"
            [ "main.buk",
              "module Main;\n\nimport Model.P.{Hidden};\n\nexport func Main(): i32\n{\n    return Hidden();\n}\n" ]
        |> hasId "SEM212"

        both
            "exportless"
            [ "main.buk",
              "module Main;\n\nimport Model.Q.{Quiet};\n\nexport func Main(): i32\n{\n    return Quiet();\n}\n" ]
        |> hasId "SEM212"

        // An import path no module has: SEM211 on both routes.
        both
            "unknown"
            [ "main.buk",
              "module Main;\n\nimport Model.Z.{Seed};\n\nexport func Main(): i32\n{\n    return Seed();\n}\n" ]
        |> hasId "SEM211"

        // A private declaration loaded only through Twice's capsule: SEM373 on both routes.
        both
            "loaded"
            [ "main.buk",
              "module Main;\n\nimport Model.P.{Twice};\n\nexport func Main(): i32\n{\n    return Twice[i32](1) + Hidden();\n}\n" ]
        |> hasId "SEM373"

        // One name imported twice into one module, naming the member file.
        let twice =
            both
                "twice"
                [ "main.buk",
                  "module Main;\n\nimport Model.A.{Seed};\nimport Model.P.{Seen};\nimport App.Other.{Seed};\n\nexport func Main(): i32\n{\n    return Seed() + Seen();\n}\n"
                  "other.buk", "module App.Other;\n\ninternal func Seed(): i32\n{\n    return 1;\n}\n" ]

        Assert.Contains(
            twice,
            fun diagnostic ->
                diagnostic.Id = "SEM370"
                && diagnostic.Message.Contains "src/main.buk"
                && diagnostic.Message.Contains "src/other.buk"
        )

    // Canonical fixes pair an interface's syntax with its bound declaration by module: two modules
    // each declare `LegacyLens`, and each gets the relation fix for its own method.
    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``canonical fixes pair same-named interfaces by module``() =
        let root = Helpers.testArtifactRoot "namespace-canonical-fixes"

        package
            root
            "app"
            (executable "app" [])
            [ "a.buk",
              "module Parts.A;\n\ninterface LegacyLens\n{\n    func Shared(self): Self [borrows(result, self), backed_by(result, self)];\n}\n\ninternal func One(): i32\n{\n    return 1;\n}\n"
              "main.buk",
              "module Main;\n\nimport Parts.A.{One};\n\ninterface LegacyLens\n{\n    func Other(self): Self [borrows(result, self), backed_by(result, self)];\n}\n\nexport func Main(): i32\n{\n    return 41 + One();\n}\n" ]

        let report =
            Service.semanticReport "check" (Path.Combine(root, "app", "buk.toml"))
            |> Helpers.get

        let files =
            report.Fixes
            |> List.filter (fun fix -> fix.Id = "CAN007")
            |> List.map (fun fix -> fix.File |> Option.map (fun file -> file.Replace('\\', '/')))
            |> List.sort

        Assert.Equal<string option list>([ Some "src/a.buk"; Some "src/main.buk" ], files)

    // A candidate repair of a package with dependencies binds through the same import route as
    // the package itself: the body-relation fix is proven only when the candidate still resolves
    // `Seed` from its dependency.
    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``candidate repairs of a package with dependencies bind through its imports``() =
        let root = Helpers.testArtifactRoot "namespace-candidate"

        package
            root
            "seedlib"
            (library "seedlib" [])
            [ "seed.buk", "module Seed;\n\nexport func Seed(): i32\n{\n    return 41;\n}\n" ]

        package
            root
            "app"
            (executable "app" [ "seedlib" ])
            [ "main.buk",
              "module Main;\n\nimport Seed.{Seed};\n\nfunc Lend(values: Span[i32]): Span[i32] [borrows(result, values), backed_by(result, values)]\n{\n    return values.Prefix(1);\n}\n\nexport func Main(): i32\n{\n    return Seed() + 1;\n}\n" ]

        let report =
            Service.semanticReport "check" (Path.Combine(root, "app", "buk.toml"))
            |> Helpers.get

        Assert.Empty(report.Diagnostics)
        Assert.Contains(report.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN006")

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``an unimported name suggests the importable declaration among same-named ones``() =
        let root = Helpers.testArtifactRoot "namespace-suggest"

        package
            root
            "app"
            (executable "app" [])
            [ "main.buk", "module Main;\n\nexport func Main(): i32\n{\n    return Helper();\n}\n"
              "a.buk", "module Parts.A;\n\nfunc Helper(): i32\n{\n    return 1;\n}\n"
              "b.buk", "module Parts.B;\n\ninternal func Helper(): i32\n{\n    return 42;\n}\n" ]

        match build root "app" |> diagnostics with
        | [ diagnostic ] ->
            Assert.Equal("SEM363", diagnostic.Id)
            Assert.Contains("import Parts.B.{Helper};", diagnostic.Message)
        | other -> failwithf "expected one SEM363 suggesting Parts.B, got %A" other

    // The projected member-module list is part of the verified public contract (decision MN9).
    [<Fact; Trait("Category", "Projection")>]
    member _.``the projected module list is target-selected and verified``() =
        let root = Helpers.testArtifactRoot "namespace-module-list"
        let target = Target.admittedHost () |> Helpers.get

        let other =
            if target.Triple = "x86_64-pc-windows-msvc" then
                "x86_64-unknown-linux-gnu"
            else
                "x86_64-pc-windows-msvc"

        package
            root
            "targeted"
            (library "targeted" []
             + $"[source.targets.\"{target.Triple}\"]\npaths = [\"src/host.buk\"]\n\n[source.targets.\"{other}\"]\npaths = [\"src/other.buk\"]\n")
            [ "api.buk", "module Targeted.Api;\n\nexport func Value(): i32\n{\n    return 42;\n}\n"
              "empty.buk", "module Targeted.Empty;\n\nfunc Private(): i32\n{\n    return 1;\n}\n"
              "host.buk", "module Targeted.Host;\n\nfunc Private(): i32\n{\n    return 1;\n}\n"
              "other.buk", "module Targeted.Other;\n\nfunc Private(): i32\n{\n    return 1;\n}\n" ]

        package
            root
            "uses"
            (executable "uses" [ "targeted" ])
            [ "main.buk",
              "module Main;\n\nimport Targeted.Api.{Value};\n\nexport func Main(): i32\n{\n    return Value();\n}\n" ]

        build root "uses" |> succeeds 42

        let bundle =
            Projection.openBundle (Path.Combine(root, "out-uses", "targeted.bki"))
            |> Result.bind (
                Projection.authenticate
                    (CompilationHost.projectionTrust ())
                    (StableKey.create "targeted" |> Helpers.get)
                    CompilationHost.projectionCohort
            )
            |> Result.bind Projection.verify
            |> Helpers.get

        Assert.Equal<string list>(
            [ "targeted/Targeted.Api"; "targeted/Targeted.Empty"; "targeted/Targeted.Host" ],
            Projection.modules bundle |> List.map StableKey.value |> List.sort
        )

        // A list that misses the module of a declaration, or names another package's module, is
        // refused by verification even when the bundle is correctly signed.
        let forged name (modules: StableKey list) =
            let path = Path.Combine(root, name + ".bki")
            let input = ProjectionFixture.input ()

            Projection.emit ProjectionFixture.trust path { input with Modules = modules }
            |> ProjectionFixture.get
            |> ignore

            Projection.openBundle path
            |> Result.bind (
                Projection.authenticate ProjectionFixture.verifier ProjectionFixture.package ProjectionFixture.cohort
            )
            |> Result.bind Projection.verify

        match forged "missing" [] with
        | Error(VerificationFailed message) -> Assert.StartsWith("BKI246", message)
        | other -> failwithf "a module list missing a declaration's module was admitted: %A" other

        match forged "foreign" [ ProjectionFixture.moduleKey; StableKey.create "other/core" |> Helpers.get ] with
        | Error(VerificationFailed message) -> Assert.StartsWith("BKI245", message)
        | other -> failwithf "a module list naming another package's module was admitted: %A" other

        // A signed list that repeats a module is not canonical.
        match forged "repeated" [ ProjectionFixture.moduleKey; ProjectionFixture.moduleKey ] with
        | Error problem -> Assert.Contains("BKI161", $"%A{problem}")
        | Ok _ -> failwith "a noncanonical module list was admitted"

        // The list is part of the public contract: a module without exports added beside the same
        // declarations changes the contract hash, because it changes which import paths resolve.
        let contract name modules =
            forged name modules |> Helpers.get |> Projection.publicContract

        let extra = StableKey.create "model/extra" |> Helpers.get
        let before = contract "contract-before" [ ProjectionFixture.moduleKey ]
        Assert.Equal(before, contract "contract-same" [ ProjectionFixture.moduleKey ])
        Assert.NotEqual(before, contract "contract-after" [ ProjectionFixture.moduleKey; extra ])
