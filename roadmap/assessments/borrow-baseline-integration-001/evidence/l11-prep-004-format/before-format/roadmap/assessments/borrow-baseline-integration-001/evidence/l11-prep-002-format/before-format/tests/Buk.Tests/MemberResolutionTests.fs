// What this file is:
// Cross-package member-call tests. `MemberResolutionTests` is one xUnit collection in the package
// domain, beside ModuleNamespaceTests.
// What it does:
// Builds small dependency graphs and checks the MEMBER-RESOLUTION-001 acceptance that needs more
// than one package: receiverless conformance members of imported types (including a builtin
// head) resolve from source and source-free, several imported candidates are ambiguous (SEM390),
// a non-public conformance offers no member, an interface-qualified call selects one imported
// conformance, a member another package does not export reports SEM363 naming it, its type and
// its package, module names equal to every identity-key keyword project and import (with
// sealed types read in a generic capsule), and a capsule's opaque-access rows are in key order.
// Why and how:
// Corpus package cases cover one package with lib/ dependencies only; these cases write their own
// libraries under a fresh artifact root, build them through Service.build, run the executables,
// and compile source-free consumers against the published bundles.
namespace Buk.Tests

open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "syntax")>]
type MemberResolutionTests() =
    static let write (root: string) (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    static let library (name: string) =
        $"[package]\nname = \"{name}\"\nversion = \"1.0.0\"\nkind = \"library\"\nroot = \"src\"\n"

    static let executable (name: string) (dependency: string) =
        $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n\n[dependencies]\n{dependency} = {{ path = \"../{dependency}\", version = \"1.0.0\" }}\n"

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

    static let onlyIds (expected: string list) (diagnostics: Diagnostic list) =
        Assert.Equal<string list>(List.sort expected, diagnostics |> List.map _.Id |> List.sort)

    static let succeeds expected result =
        match result with
        | Ok(artifact: BuildArtifact) -> Assert.Equal(expected, Helpers.run artifact.ExecutablePath)
        | other -> failwithf "expected a program exiting %d, got %A" expected other

    static let main (imports: string) (body: string) =
        $"module Main;\n\n{imports}\n\nexport func Main(): i32\n{{\n{body}\n}}\n"

    // Compiles `source` source-free against the bundle `library` published by the build `name`,
    // links it with that build's dependency objects and runs it.
    static let runPublished (root: string) (name: string) (library: string) (artifact: BuildArtifact) source =
        Service.compilePublishedSourceFree
            (Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 1)
            (Encoding.UTF8.GetBytes(source: string))
            [ StableKey.create library |> Helpers.get, Path.Combine(root, "out-" + name, library + ".bki"), true ]
        |> Helpers.get
        |> fun compiled ->
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, name + "-source-free"))
            |> Helpers.run

    // A manifest whose dependencies are the sibling packages `dependencies`.
    static let manifestWith (kind: string) (name: string) (dependencies: string list) =
        let entry =
            if kind = "executable" then
                "kind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
            else
                "version = \"1.0.0\"\nkind = \"library\"\nroot = \"src\"\n"

        let rows =
            dependencies
            |> List.map (fun dependency -> $"{dependency} = {{ path = \"../{dependency}\", version = \"1.0.0\" }}\n")
            |> String.concat ""

        $"[package]\nname = \"{name}\"\n{entry}\n[dependencies]\n{rows}"

    // Compiles `source` source-free against the bundles `libraries` published by the build `name`.
    static let compilePublished (root: string) (name: string) (libraries: string list) (source: string) =
        Service.compilePublishedSourceFree
            (Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 1)
            (Encoding.UTF8.GetBytes source)
            [ for library in libraries ->
                  StableKey.create library |> Helpers.get, Path.Combine(root, "out-" + name, library + ".bki"), true ]

    static let runPublishedAll root name libraries (artifact: BuildArtifact) source =
        compilePublished root name libraries source
        |> Helpers.get
        |> fun compiled ->
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, name + "-source-free"))
            |> Helpers.run

    static let publishedDiagnostics result =
        match result with
        | Error(ConsumerDiagnostics diagnostics) -> diagnostics
        | other -> failwithf "expected source-free diagnostics, got %A" other

    static let shapes =
        "module Lib;\n\n"
        + "export interface Maker\n{\n    func Make(value: i32): Self;\n}\n\n"
        + "export interface Twin\n{\n    func Make(value: i32): Self;\n}\n\n"
        + "interface Hidden\n{\n    func Build(value: i32): Self;\n}\n\n"
        + "export interface SA\n{\n    func Scale(self): i32;\n}\n\n"
        + "export interface SB\n{\n    func Scale(self): i32;\n}\n\n"
        + "export struct PointFmt\n{\n    x: i32;\n}\n\n"
        + "conform PointFmt to Maker\n{\n    func Make(value: i32): Self { return PointFmt { x: value * 6 }; }\n}\n\n"
        + "conform PointFmt to Hidden\n{\n    func Build(value: i32): Self { return PointFmt { x: value }; }\n}\n\n"
        + "export struct Pair\n{\n    x: i32;\n}\n\n"
        + "conform Pair to Maker\n{\n    func Make(value: i32): Self { return Pair { x: value }; }\n}\n\n"
        + "conform Pair to Twin\n{\n    func Make(value: i32): Self { return Pair { x: value * 2 }; }\n}\n\n"
        + "export struct Crate\n{\n    v: i32;\n}\n\n"
        + "conform Crate to SA\n{\n    func Scale(self): i32 { return self.v * 100; }\n}\n\n"
        + "conform Crate to SB\n{\n    func Scale(self): i32 { return self.v * 2; }\n}\n\n"
        + "conform i32 to Maker\n{\n    func Make(value: i32): Self { return value * 6; }\n}\n\n"
        + "export struct Holder\n{\n    v: i32;\n\n    func Count(self): i32 { return self.v; }\n\n    export func Total(self): i32 { return self.v; }\n}\n\n"
        + "export union Choice\n{\n    Some(i32),\n    Nothing\n\n    func Secret(value: i32): Choice { return Choice.Some(value); }\n}\n\n"
        + "export func MakeHolder(): Holder\n{\n    return Holder { v: 3 };\n}\n\n"
        + "export struct Boxed[T]\n{\n    item: T;\n\n    func Count(self): i32 { return 1; }\n}\n\n"
        + "export func MakeBoxed(): Boxed[i32]\n{\n    return Boxed[i32] { item: 3 };\n}\n\n"
        + "export interface I1\n{\n    func Write(self): i32;\n}\n\n"
        + "export interface I2\n{\n    func Write(self): i32;\n}\n\n"
        + "export struct Sinker\n{\n    v: i32;\n\n    export func Write(self): i32 { return self.v; }\n}\n\n"
        + "conform Sinker to I1;\n\n"
        + "conform Sinker to I2\n{\n    func Write(self): i32 { return 1000; }\n}\n\n"
        + "export interface Defaulted\n{\n    func Scale(self): i32 { return 5; }\n}\n\n"
        + "export struct Solo\n{\n    v: i32;\n}\n\n"
        + "conform Solo to SA\n{\n    func Scale(self): i32 { return self.v; }\n}\n\n"
        + "conform Solo to Defaulted;\n\n"
        + "export struct Fab\n{\n    v: i32;\n\n    func Secret(value: i32): Fab { return Fab { v: value }; }\n}\n\n"
        + "export union Pick[T]\n{\n    Some(T),\n    Nothing\n\n    func Secret(value: i32): i32 { return value; }\n}\n\n"
        + "export struct Gab[T]\n{\n    v: i32;\n\n    func Secret(value: i32): i32 { return value; }\n\n    func Hidden(self): i32 { return self.v; }\n}\n"

    static let boxes =
        "module Lib;

"
        + "export struct Boxed[T]
{
    item: T;

    export func Count(self): i32 { return 40; }
}

"
        + "export interface Counting
{
    func Count(self): i32;
}

"
        + "export interface C2
{
    func Count(self): i32;
}

"
        + "conform[T] Boxed[T] to Counting
{
    func Count(self): i32 { return 1000; }
}

"
        + "conform Boxed[i32] to C2
{
    func Count(self): i32 { return 7; }
}

"
        + "export interface Taking
{
    func Take(self): i32;
}

"
        + "export interface Taking2
{
    func Take(self): i32;
}

"
        + "conform[T] Boxed[T] to Taking
{
    func Take(self): i32 { return 1; }
}

"
        + "conform[T] Boxed[T] to Taking2
{
    func Take(self): i32 { return 2; }
}

"
        + "export interface Reading
{
    func Read(self): i32;
}

"
        + "conform[T] Boxed[T] to Reading
{
    func Read(self): i32 { return 1000; }
}

"
        + "conform Boxed[i32] to Reading
{
    func Read(self): i32 { return 42; }
}

"
        + "export interface Zeroing
{
    func Zero(): i32 { return 42; }
}

"
        + "conform[T] Boxed[T] to Zeroing;
"

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``receiverless conformance members of imported types resolve from source and source-free``() =
        let root = Helpers.testArtifactRoot "members-imported-static"
        package root "lib" (library "lib") [ "lib.buk", shapes ]

        let app name (source: string) =
            package root name (executable name "lib") [ "main.buk", source ]
            build root name

        let staticSource =
            main "import Lib.{PointFmt};" "    let point = PointFmt.Make(7);\n    return point.x;"

        let artifact = app "static" staticSource |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "static" "lib" artifact staticSource)

        // A builtin head: Lib's conformance of i32 to Maker.
        app "builtin" (main "import Lib.{Maker};" "    return i32.Make(7);")
        |> succeeds 42

        // Two public conformances of Pair provide Make: ambiguous, listing both.
        let twins =
            app "twins" (main "import Lib.{Pair};" "    let pair = Pair.Make(7);\n    return pair.x;")
            |> diagnostics

        onlyIds [ "SEM390" ] twins
        Assert.Contains("Maker, Twin", twins.Head.Message)

        // A conformance to a non-exported interface is not projected: it offers no member, so the
        // call names a member the package does not export (SEM363).
        app "hidden" (main "import Lib.{PointFmt};" "    let point = PointFmt.Build(7);\n    return point.x;")
        |> diagnostics
        |> onlyIds [ "SEM363" ]

        // On an imported union, a name that is no case is an unknown case whether or not the
        // package declares a member of that name it does not export: private members are not
        // contract, so the importer cannot tell them apart. The note names the package. From
        // source and source-free alike.
        for name, caseName in [ "secret-member", "Secret"; "unknown-case", "Nope" ] do
            let source =
                main "import Lib.{Choice};" $"    let choice = Choice.{caseName}(7);\n    return 42;"

            let check (diagnostic: Diagnostic) =
                Assert.Equal("SEM056", diagnostic.Id)
                Assert.Contains($"'{caseName}'", diagnostic.Message)
                Assert.Equal<string list>([ "or a member that package 'lib' does not export" ], diagnostic.Notes)

            match app name source |> diagnostics with
            | [ diagnostic ] -> check diagnostic
            | other -> failwithf "expected one SEM056 for %s, got %A" caseName other

            match
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes source)
                    [ StableKey.create "lib" |> Helpers.get, Path.Combine(root, "out-static", "lib.bki"), true ]
            with
            | Error(ConsumerDiagnostics [ diagnostic ]) -> check diagnostic
            | other -> failwithf "expected one source-free SEM056 for %s, got %A" caseName other

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``imported conformance members are selected like local ones``() =
        let root = Helpers.testArtifactRoot "members-imported-methods"
        package root "lib" (library "lib") [ "lib.buk", shapes ]

        let app name (source: string) =
            package root name (executable name "lib") [ "main.buk", source ]
            build root name

        // Crate's conformances to SA and SB both provide Scale.
        let ambiguous =
            app "ambiguous" (main "import Lib.{Crate};" "    let crate = Crate { v: 21 };\n    return crate.Scale();")
            |> diagnostics

        onlyIds [ "SEM390" ] ambiguous
        Assert.Contains("SA, SB", ambiguous.Head.Message)
        Assert.Contains(ambiguous.Head.Notes, fun note -> note.Contains "SB.Scale(receiver, ...)")

        // The interface-qualified form selects one, from source and source-free.
        let qualifiedSource =
            main "import Lib.{Crate, SB};" "    let crate = Crate { v: 21 };\n    return SB.Scale(crate);"

        let artifact = app "qualified" qualifiedSource |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "qualified" "lib" artifact qualifiedSource)

        // The interface of a qualified call is a source name: without its import it is not bound.
        app "unimported" (main "import Lib.{Crate};" "    let crate = Crate { v: 21 };\n    return SB.Scale(crate);")
        |> diagnostics
        |> List.map _.Id
        |> fun ids -> Assert.Contains("SEM373", ids)

    // Selection counts one identity once: Sinker's inherent Write, bound to I1's slot, shadows I2's
    // member across packages exactly as within one package (decision MR3).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported inherent member bound to a conformance slot keeps its inherent tier``() =
        let root = Helpers.testArtifactRoot "members-imported-bound-inherent"
        package root "lib" (library "lib") [ "lib.buk", shapes ]

        let source =
            main "import Lib.{Sinker};" "    let sinker = Sinker { v: 42 };\n    return sinker.Write();"

        package root "sink" (executable "sink" "lib") [ "main.buk", source ]
        let artifact = build root "sink" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "sink" "lib" artifact source)

        // An explicit and a default-fulfilled conformance member of one name are ambiguous.
        package
            root
            "solo"
            (executable "solo" "lib")
            [ "main.buk", main "import Lib.{Solo};" "    let solo = Solo { v: 42 };\n    return solo.Scale();" ]

        match build root "solo" |> diagnostics with
        | [ diagnostic ] ->
            Assert.Equal("SEM390", diagnostic.Id)
            Assert.Contains("Defaulted, SA", diagnostic.Message)
        | other -> failwithf "expected one SEM390, got %A" other

    // MEMBER-RESOLUTION-002: an application of an imported generic type selects under MR3 like a
    // local one. Boxed[i32].Read() reaches the specializing child (the round-2 attempt ran the
    // parent silently), also from a generic body; the exported inherent Count shadows the
    // generic-head and concrete-application Count members; a default-fulfilled generic-head
    // Zero is called on the application; two generic-head Take members are SEM390 naming both
    // interfaces. From source and source-free.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``applications of an imported generic type select members like local ones``() =
        let root = Helpers.testArtifactRoot "members-imported-applications"
        package root "lib" (library "lib") [ "lib.buk", boxes ]

        let source =
            "module Main;

import Lib.{Boxed};

func Use[U](boxed: Boxed[U]): i32
{
    return boxed.Read();
}

"
            + "export func Main(): i32
{
    let boxed = Boxed[i32] { item: 1 };
    let other = Boxed[bool] { item: true };
"
            + "    let read = boxed.Read() + other.Read() - 1000 + Use(boxed) - 42 + Use(other) - 1000;
"
            + "    return read + boxed.Count() - 40 + Boxed[i32].Zero() - 42;
}
"

        package root "app" (executable "app" "lib") [ "main.buk", source ]
        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "app" "lib" artifact source)

        let ambiguous =
            main
                "import Lib.{Boxed};"
                "    let boxed = Boxed[bool] { item: true };
    return boxed.Take();"

        package root "take" (executable "take" "lib") [ "main.buk", ambiguous ]

        match build root "take" |> diagnostics with
        | [ diagnostic ] ->
            Assert.Equal("SEM390", diagnostic.Id)
            Assert.Contains("provided by Taking, Taking2", diagnostic.Message)
        | other -> failwithf "expected one SEM390, got %A" other

        let published =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes ambiguous)
                [ StableKey.create "lib" |> Helpers.get, Path.Combine(root, "out-app", "lib.bki"), true ]

        match published with
        | Error(ConsumerDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM390", diagnostic.Id)
            Assert.Contains("provided by Taking, Taking2", diagnostic.Message)
        | other -> failwithf "expected one source-free SEM390, got %A" other

    // Decision MR5: a dependency's conformances are candidates whatever the consumer imports.
    // Lib conforms i32 to Tripler and Tripler2, both with Triple: `x.Triple()` is SEM390 whether
    // the consumer imports neither interface, one, or (in a sibling module) the other, from
    // source and source-free; the interface-qualified call selects one and runs.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``conformances of a builtin head are candidates whatever the package imports``() =
        let root = Helpers.testArtifactRoot "members-admission-imports"

        package
            root
            "lib"
            (library "lib")
            [ "lib.buk",
              "module Lib;\n\nexport interface Tripler\n{\n    func Triple(self): i32;\n}\n\n"
              + "export interface Tripler2\n{\n    func Triple(self): i32;\n}\n\n"
              + "conform i32 to Tripler\n{\n    func Triple(self): i32 { return self * 3; }\n}\n\n"
              + "conform i32 to Tripler2\n{\n    func Triple(self): i32 { return self * 30; }\n}\n\n"
              + "export interface Zeroing\n{\n    func Zero(): Self;\n}\n\n"
              + "conform i32 to Zeroing\n{\n    func Zero(): i32 { return 42; }\n}\n\n"
              + "export func Seven(): i32\n{\n    return 7;\n}\n" ]

        let call = "    let x: i32 = 14;\n    return x.Triple();"

        let ambiguous (diagnostics: Diagnostic list) =
            match diagnostics with
            | [ diagnostic ] ->
                Assert.Equal("SEM390", diagnostic.Id)
                Assert.Contains("provided by Tripler, Tripler2", diagnostic.Message)
            | other -> failwithf "expected one SEM390, got %A" other

        let qualified =
            main "import Lib.{Tripler};" "    let x: i32 = 14;\n    return Tripler.Triple(x);"

        package root "qualified" (executable "qualified" "lib") [ "main.buk", qualified ]
        let artifact = build root "qualified" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "qualified" "lib" artifact qualified)

        for name, imports in [ "none", "import Lib.{Seven};"; "one", "import Lib.{Tripler};" ] do
            let source = main imports call
            package root name (executable name "lib") [ "main.buk", source ]
            build root name |> diagnostics |> ambiguous

            compilePublished root "qualified" [ "lib" ] source
            |> publishedDiagnostics
            |> ambiguous

        package
            root
            "sibling"
            (executable "sibling" "lib")
            [ "main.buk", main "import Lib.{Tripler};" call
              "other.buk",
              "module Other;\n\nimport Lib.{Tripler2};\n\nfunc Unused(value: i32): i32\n{\n    return Tripler2.Triple(value);\n}\n" ]

        build root "sibling" |> diagnostics |> ambiguous

        // A static call on a builtin type names its head in the demand: `i32.Zero()` reaches Lib's
        // `conform i32 to Zeroing` without importing Zeroing.
        let staticCall = main "import Lib.{Seven};" "    return i32.Zero() + Seven() - 7;"
        package root "static" (executable "static" "lib") [ "main.buk", staticCall ]
        let staticArtifact = build root "static" |> Helpers.get
        Assert.Equal(42, Helpers.run staticArtifact.ExecutablePath)
        Assert.Equal(42, runPublished root "static" "lib" staticArtifact staticCall)

    // Decision MR6: the member demand is the names written after a dot in the package's tokens,
    // so a name only in a comment or a string never widens it.
    [<Fact; Trait("Category", "Projection")>]
    member _.``the member demand is read from member positions only``() =
        let tree =
            "module Main;\n\n// x.Commented()\nexport func Main(): i32\n{\n    let text = \"a.Quoted()\";\n    return value.Called() + Lib.Path.Static() + u64.From(1);\n}\n"
            |> Encoding.UTF8.GetBytes
            |> Text.admit (SourceFileId.create 1)
            |> Helpers.get
            |> Parser.parse

        let demand = DependencyImports.memberDemand tree
        Assert.Equal<Set<string>>(set [ "Called"; "Path"; "Static" ], demand.Names)
        Assert.Equal<Set<BuiltinTypeIdentity * string>>(set [ BuiltinTypeIdentity.U64, "From" ], demand.BuiltinStatic)

    // Decision MR6: a conformance is admitted only when the consumer names one of its members (or
    // reaches its interface). A program whose only use of Lib's conformances is `x.Quad()` admits
    // exactly `conform i32 to Quad`; one that never names a member admits none of them. The facts
    // route (the semantic services' session imports) and the published source-free route admit
    // the same set, and the build runs.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a consumer admits exactly the conformances whose members it names``() =
        let root = Helpers.testArtifactRoot "members-admission-demand"

        package
            root
            "lib"
            (library "lib")
            [ "lib.buk",
              "module Lib;\n\nexport interface Tripler\n{\n    func Triple(self): i32;\n}\n\n"
              + "export interface Quad\n{\n    func Quad(self): i32;\n}\n\n"
              + "conform i32 to Tripler\n{\n    func Triple(self): i32 { return self * 3; }\n}\n\n"
              + "conform i32 to Quad\n{\n    func Quad(self): i32 { return self * 6; }\n}\n\n"
              + "export func Seven(): i32\n{\n    return 7;\n}\n" ]

        let admitted name source expected =
            package root name (executable name "lib") [ "main.buk", source ]
            let artifact = build root name |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            let session, _ =
                PackageCompilation.createSession (Path.Combine(root, name, "buk.toml"))
                |> Helpers.get

            let prepared =
                PackageCompilation.consumerImports
                    LibraryCompilationMemo.shared
                    (BuildRequest.ofProcess ())
                    session.Queries.Limits
                    session.Queries
                    session.Snapshot
                    (FfiBindgen.captureAuthorities (BuildRequest.ofProcess ()) session.Queries.Limits session.Snapshot)
                |> Helpers.get
                |> snd
                |> _.Prepared
                |> ImportedGenericHir.imports

            let names =
                prepared.Conformances
                |> List.filter (fun conformance ->
                    conformance.DeclarationKey |> Option.exists (fun key -> key.StartsWith "lib/"))
                |> List.map (fun conformance ->
                    (prepared.Interfaces |> List.find (_.InterfaceId >> (=) conformance.InterfaceId)).Name)
                |> List.sort

            Assert.Equal<string list>(expected, names)

            let keys (conformances: SemanticConformance list) =
                conformances
                |> List.choose _.DeclarationKey
                |> List.filter (fun key -> key.StartsWith "lib/")
                |> Set.ofList

            let published = compilePublished root name [ "lib" ] source |> Helpers.get
            Assert.Equal<Set<string>>(keys prepared.Conformances, keys published.Bound.Conformances)

        admitted "method" (main "import Lib.{Seven};" "    let x: i32 = Seven();\n    return x.Quad();") [ "Quad" ]

        admitted "silent" (main "import Lib.{Seven};" "    return Seven() + 35;") []

    // CP5 still serves capsules: an imported generic that calls a member through a bound on a
    // builtin head (`Apply[T] requires T: Tripler`, instantiated at i32) reaches Lib's
    // `conform i32 to Tripler` through the capsule's reach, although the consumer never names
    // the member or the interface, from source and source-free.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported generic reaches a builtin-head conformance through its bound``() =
        let root = Helpers.testArtifactRoot "members-admission-capsule"

        package
            root
            "lib"
            (library "lib")
            [ "lib.buk",
              "module Lib;\n\nexport interface Tripler\n{\n    func Triple(self): i32;\n}\n\n"
              + "conform i32 to Tripler\n{\n    func Triple(self): i32 { return self * 3; }\n}\n\n"
              + "export func Apply[T](value: T): i32 requires T: Tripler\n{\n    return value.Triple();\n}\n" ]

        let source = main "import Lib.{Apply};" "    return Apply(14);"
        package root "app" (executable "app" "lib") [ "main.buk", source ]
        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "app" "lib" artifact source)

    // Decision MR6: a `for` loop's expansion calls IntoIter and Next although the source never
    // writes them, so they are part of the member demand. Lib's `conform Bag to Draining` (a
    // foreign head) and `conform i32 to Draining` (a builtin head) supply IntoIter without the
    // consumer importing Draining, from source and source-free. The base reported SEM363 and
    // SEM105.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a for loop reaches a dependency conformance it never names``() =
        let root = Helpers.testArtifactRoot "members-admission-for"
        Helpers.copyStdPackage "Std.Kernel" (Path.Combine(root, "Std.Kernel"))
        let kernel = "kernel = { path = \"../Std.Kernel\", version = \"0.1.0\" }\n"

        package
            root
            "base"
            (library "base")
            [ "base.buk",
              "module Base;\n\nexport struct Bag\n{\n    Count: i32;\n}\n\nexport func MakeBag(): Bag\n{\n    return Bag { Count: 3 };\n}\n" ]

        package
            root
            "lib"
            (manifestWith "library" "lib" [ "base" ] + kernel)
            [ "lib.buk",
              "module Lib;\n\nimport Base.{Bag};\nimport Std.Kernel.{Iterator};\n\n"
              + "export struct Counter\n{\n    Left: i32;\n\n    func Next(change self): Option[i32]\n    {\n        if self.Left <= 0 { return .None; }\n        self.Left = self.Left - 1;\n        return .Some(7);\n    }\n}\n\n"
              + "conform Counter to Iterator;\n\n"
              + "export interface Draining\n{\n    func IntoIter(take self): Counter;\n}\n\n"
              + "conform Bag to Draining\n{\n    func IntoIter(take self): Counter { return Counter { Left: self.Count }; }\n}\n\n"
              + "conform i32 to Draining\n{\n    func IntoIter(take self): Counter { return Counter { Left: self }; }\n}\n" ]

        let source =
            main
                "import Base.{MakeBag};"
                "    let bag = MakeBag();\n    var total = 0;\n    for value in take bag { total = total + value; }\n    let n: i32 = 3;\n    for value in take n { total = total + value; }\n    return total;"

        package root "app" (manifestWith "executable" "app" [ "base"; "lib" ] + kernel) [ "main.buk", source ]

        Service.grantResolvedAuthority (Path.Combine(root, "app", "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublishedAll root "app" [ "base"; "lib"; "Buk.Std.Kernel" ] artifact source)

    // The index names a conformance's associated constants with its members, so `i32.Width` reaches
    // Lib's `conform i32 to Sized` without the consumer importing Sized, as within one package,
    // from source and source-free.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an associated constant of a dependency conformance is reachable``() =
        let root = Helpers.testArtifactRoot "members-admission-const"

        package
            root
            "lib"
            (library "lib")
            [ "lib.buk",
              "module Lib;\n\nexport interface Sized\n{\n    const Width: i32;\n}\n\n"
              + "conform i32 to Sized\n{\n    const Width: i32 = 42;\n}\n\n"
              + "export func Seven(): i32\n{\n    return 7;\n}\n" ]

        let source = main "import Lib.{Seven};" "    return i32.Width + Seven() - 7;"
        package root "app" (executable "app" "lib") [ "main.buk", source ]
        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "app" "lib" artifact source)

    // A dependency's conformance of a third package's type (Lib declares `conform Base.Pt to
    // Lib.Doubler`) is projected by Lib and reachable by the method, interface-qualified and bound
    // forms, from source and source-free, and without importing the interface.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a dependency's conformance of a third package's type is reachable``() =
        let root = Helpers.testArtifactRoot "members-foreign-head"

        package
            root
            "base"
            (library "base")
            [ "base.buk",
              "module Base;\n\nexport struct Pt\n{\n    v: i32;\n}\n\nexport func MakePt(): Pt\n{\n    return Pt { v: 21 };\n}\n\nexport interface Shown\n{\n    func Show(self): i32;\n}\n" ]

        package
            root
            "lib"
            (manifestWith "library" "lib" [ "base" ])
            [ "lib.buk",
              "module Lib;\n\nimport Base.{Pt};\n\nexport interface Doubler\n{\n    func Double(self): i32;\n}\n\n"
              + "conform Pt to Doubler\n{\n    func Double(self): i32 { return self.v * 2; }\n}\n\n"
              + "export func Twice[T](value: T): i32 requires T: Doubler\n{\n    return value.Double();\n}\n" ]

        let forms =
            main
                "import Base.{MakePt};\nimport Lib.{Doubler, Twice};"
                "    return MakePt().Double() + Doubler.Double(MakePt()) - 42 + Twice(MakePt()) - 42;"

        package root "app" (manifestWith "executable" "app" [ "base"; "lib" ]) [ "main.buk", forms ]
        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublishedAll root "app" [ "base"; "lib" ] artifact forms)

        // An orphan (Lib declares a conformance of Base's type to Base's interface, which Lib may not
        // declare) is not published: the consumer cannot reach it and Lib's bundle does not index
        // it (COHERENCE-OWNERSHIP-001 owns rejecting it at source).
        package
            root
            "orphan"
            (manifestWith "library" "orphan" [ "base" ])
            [ "orphan.buk",
              "module Orphan;\n\nimport Base.{Pt, Shown};\n\nconform Pt to Shown\n{\n    func Show(self): i32 { return 42; }\n}\n\nexport func Seven(): i32\n{\n    return 7;\n}\n" ]

        let orphanUse =
            main "import Base.{MakePt};\nimport Orphan.{Seven};" "    return MakePt().Show() + Seven() - 7;"

        package
            root
            "orphan-app"
            (manifestWith "executable" "orphan-app" [ "base"; "orphan" ])
            [ "main.buk", orphanUse ]

        match build root "orphan-app" |> diagnostics with
        | [ diagnostic ] ->
            Assert.Equal("SEM363", diagnostic.Id)
            Assert.Contains("exports no member 'Show'", diagnostic.Message)
        | other -> failwithf "expected the orphan to stay unpublished, got %A" other

        // The method form needs no import of the interface or of Lib.
        let method = main "import Base.{MakePt};" "    return MakePt().Double();"
        package root "method" (manifestWith "executable" "method" [ "base"; "lib" ]) [ "main.buk", method ]
        let methodArtifact = build root "method" |> Helpers.get
        Assert.Equal(42, Helpers.run methodArtifact.ExecutablePath)
        Assert.Equal(42, runPublishedAll root "method" [ "base"; "lib" ] methodArtifact method)

    // A generic capsule that reads the fields of two sealed types, declared in an order that
    // differs from their key order, builds and runs: its opaque-access rows are emitted in key
    // order, the order the capsule verifier recomputes (it was refused with BKI229).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a generic capsule reading two sealed types projects its opaque access in key order``() =
        let root = Helpers.testArtifactRoot "members-opaque-order"

        package
            root
            "lib"
            (library "lib")
            [ "lib.buk",
              "module Lib;\n\nexport sealed struct Zeta\n{\n    Value: i32;\n}\n\nexport sealed struct Alpha\n{\n    Value: i32;\n}\n\nexport func Sum[T](value: T): i32\n{\n    let zeta = Zeta { Value: 40 };\n    let alpha = Alpha { Value: 2 };\n    return zeta.Value + alpha.Value;\n}\n" ]

        let source = main "import Lib.{Sum};" "    return Sum[i32](1);"
        package root "app" (executable "app" "lib") [ "main.buk", source ]
        let artifact = build root "app" |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Equal(42, runPublished root "app" "lib" artifact source)

    // DIAG-003 item 24: a member another package does not export is reported like a private
    // member within a package, naming the member, its type and its package.
    [<Fact; Trait("Category", "Native")>]
    member _.``a member another package does not export reports SEM363 naming it``() =
        let root = Helpers.testArtifactRoot "members-unexported"
        package root "lib" (library "lib") [ "lib.buk", shapes ]

        package
            root
            "app"
            (executable "app" "lib")
            [ "main.buk",
              main "import Lib.{MakeHolder};" "    let holder = MakeHolder();\n    return holder.Count() + 39;" ]

        match build root "app" |> diagnostics with
        | [ diagnostic ] ->
            Assert.Equal("SEM363", diagnostic.Id)
            Assert.Contains("'Count'", diagnostic.Message)
            Assert.Contains("'Holder'", diagnostic.Message)
            Assert.Contains("package 'lib'", diagnostic.Message)
        | other -> failwithf "expected one SEM363, got %A" other

        // The same for a member of an imported generic type's application.
        package
            root
            "generic"
            (executable "generic" "lib")
            [ "main.buk", main "import Lib.{MakeBoxed};" "    let boxed = MakeBoxed();\n    return boxed.Count() + 41;" ]

        match build root "generic" |> diagnostics with
        | [ diagnostic ] ->
            Assert.Equal("SEM363", diagnostic.Id)
            Assert.Contains("'Count'", diagnostic.Message)
            Assert.Contains("package 'lib'", diagnostic.Message)
        | other -> failwithf "expected one SEM363 for the generic application, got %A" other

        // A static member it does not export reports the same, not an unknown case.
        package
            root
            "static"
            (executable "static" "lib")
            [ "main.buk", main "import Lib.{Fab};" "    return Fab.Secret(7).v;" ]

        match build root "static" |> diagnostics with
        | [ diagnostic ] ->
            Assert.Equal("SEM363", diagnostic.Id)
            Assert.Contains("package 'lib' exports no member 'Secret' of 'Fab'", diagnostic.Message)
        | other -> failwithf "expected one SEM363 for the static member, got %A" other

        // Decision MR7: the text holds whether or not a private member of the name exists, and
        // an application the consumer instantiates is reported like its template: without cases
        // SEM363 (static and receiver), with cases SEM056 and the package note.
        let expectOne name imports body (id: string) (text: string) (notes: string list) =
            package root name (executable name "lib") [ "main.buk", main imports body ]

            match build root name |> diagnostics with
            | [ diagnostic ] ->
                Assert.Equal(id, diagnostic.Id)
                Assert.Contains(text, diagnostic.Message)
                Assert.Equal<string list>(notes, diagnostic.Notes)
            | other -> failwithf "expected one %s for %s, got %A" id name other

        let note = [ "or a member that package 'lib' does not export" ]

        expectOne
            "absent"
            "import Lib.{Fab};"
            "    return Fab.Nope(7).v;"
            "SEM363"
            "exports no member 'Nope' of 'Fab'"
            []

        expectOne
            "gab-secret"
            "import Lib.{Gab};"
            "    return Gab[i32].Secret(7);"
            "SEM363"
            "exports no member 'Secret'"
            []

        expectOne "gab-nope" "import Lib.{Gab};" "    return Gab[i32].Nope(7);" "SEM363" "exports no member 'Nope'" []

        expectOne
            "gab-hidden"
            "import Lib.{Gab};"
            "    let gab = Gab[i32] { v: 1 };\n    return gab.Hidden();"
            "SEM363"
            "exports no member 'Hidden'"
            []

        expectOne
            "pick-secret"
            "import Lib.{Pick};"
            "    let pick = Pick[i32].Secret(7);\n    return 42;"
            "SEM056"
            "'Secret'"
            note

        expectOne
            "pick-nope"
            "import Lib.{Pick};"
            "    let pick = Pick[i32].Nope(7);\n    return 42;"
            "SEM056"
            "'Nope'"
            note

        // The exported member is callable.
        package
            root
            "exported"
            (executable "exported" "lib")
            [ "main.buk",
              main "import Lib.{MakeHolder};" "    let holder = MakeHolder();\n    return holder.Total() + 39;" ]

        build root "exported" |> succeeds 42

    // Decision MR9: the root `buk.` is reserved for compiler-owned identities, so a package may not
    // take it as its name (PRJ008).
    [<Fact; Trait("Category", "Projection")>]
    member _.``a package name may not take the compiler-owned buk root``() =
        let root =
            Helpers.tempManifest "[package]\nname = \"buk.probe\"\nkind = \"library\"\nroot = \"src\"\n"

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems ->
            Assert.Contains(problems, fun problem -> problem.Id = "PRJ008" && problem.Message.Contains "'buk.'")
        | Ok _ -> failwith "a buk-rooted package loaded"

    // Keys are read by position: package and module segments are never steps, whatever they spell.
    [<Fact; Trait("Category", "Projection")>]
    member _.``stable keys are read by position, not by keyword substring``() =
        let key value = StableKey.create value |> Helpers.get

        Assert.Equal(None, StableKey.memberOf (key "member/member/function/Answer"))
        Assert.False(StableKey.isMember (key "lib/member/type/Parcel"))

        Assert.Equal(
            Some(key "lib/member/type/Parcel", "Get"),
            StableKey.memberOf (key "lib/member/type/Parcel/member/Get")
        )

        // A member named like a step keyword is still the member's name.
        Assert.Equal(
            Some(key "lib/Core/type/Parcel", "member"),
            StableKey.memberOf (key "lib/Core/type/Parcel/member/member")
        )

        Assert.False(StableKey.hasStep "conformance" (key "lib/conformance/function/Answer"))
        Assert.True(StableKey.hasStep "conformance" (key "lib/Core/conformance/abc/member/Make"))
        Assert.Equal(None, StableKey.ownerOfLeaf "Self" (key "lib/Self"))
        Assert.Equal(Some(key "lib/Core/interface/I"), StableKey.ownerOfLeaf "Self" (key "lib/Core/interface/I/Self"))

        // Declaration, member, field and case names equal to kinds are names, never kinds.
        Assert.Equal(None, StableKey.memberOf (key "lib/Core/type/member/field/v"))
        Assert.False(StableKey.isMember (key "lib/Core/type/member/case/A"))

        Assert.Equal(
            Some(key "lib/Core/type/member"),
            StableKey.firstStepOf [ "field" ] (key "lib/Core/type/member/field/v")
            |> Option.map (fun (owner, _, _) -> owner)
        )

        Assert.Equal(
            Some(key "lib/Core/type/application"),
            StableKey.firstStepOf [ "application" ] (key "lib/Core/type/application/application/abc")
            |> Option.map (fun (owner, _, _) -> owner)
        )

        Assert.Equal(
            Some(key "lib/Core/interface/parameter"),
            StableKey.ownerOfLeaf "Self" (key "lib/Core/interface/parameter/Self")
        )

        Assert.Equal(None, StableKey.lastStep [ "parameter" ] (key "lib/Core/interface/parameter/Self"))
        Assert.False(StableKey.hasStep "conformance" (key "other/Core/type/conformance/member/Get"))

        // memberOf is parity-strict: the last step, not the last two segments. A Self leaf of an
        // interface named `member` and a malformed `function/member/Get` are not members.
        Assert.Equal(None, StableKey.memberOf (key "lib/Core/interface/member/Self"))
        Assert.Equal(None, StableKey.memberOf (key "lib/Core/function/member/Get"))
        Assert.Equal(None, StableKey.memberOf (key "model/core/cell/member/Answer"))

        Assert.Equal(
            Some(key "lib/Core/conformance/abc", "Make"),
            StableKey.memberOf (key "lib/Core/conformance/abc/member/Make")
        )

        // Declaration keys follow `<package>/<module>/<kind>/<name>` with member or default steps.
        for valid in
            [ "lib/Core/type/Parcel"
              "lib/Core/type/member/member/member"
              "lib/Core/interface/I/default/Make"
              "lib/Core/const/Answer"
              "lib/Core/ffi/GetStdHandle"
              "lib/Core/conformance/abc/member/Make"
              "buk.structural/type-application/abc/member/Get" ] do
            Assert.True(StableKey.isDeclarationKey (key valid), valid)

        for invalid in
            [ "model/core/cell"
              "model/core/cell/member/Answer"
              "lib/Core/interface/I/Self"
              "lib/Core/type/Parcel/field/v"
              "lib/Core/member/Get"
              "lib/Core" ] do
            Assert.False(StableKey.isDeclarationKey (key invalid), invalid)

        // A compiler-owned root has no module segment.
        Assert.Equal(
            Some(key "buk.structural/type-application/abc"),
            StableKey.memberOf (key "buk.structural/type-application/abc/member/Get")
            |> Option.map fst
        )

    // Identity keys are read by position: a module named like any key keyword projects, imports and
    // runs, from source and source-free. `module member;` failed with BKI201.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``module names equal to identity key keywords project and import``() =
        let root = Helpers.testArtifactRoot "members-keyword-modules"

        let keywords =
            [ "member"
              "field"
              "case"
              "function"
              "alias"
              "constant"
              "parameter"
              "associated"
              "conformance"
              "case"
              "field"
              "application"
              "native"
              "generic"
              "Self"
              "default"
              "ffi" ]

        package
            root
            "kw"
            (library "kw")
            [ for keyword in keywords ->
                  $"{keyword}.buk",
                  $"module {keyword};\n\nexport struct Parcel\n{{\n    v: i32;\n\n    export func Get(self): i32 {{ return self.v; }}\n}}\n\nexport interface Sized\n{{\n    func Size(self): i32;\n}}\n\nconform Parcel to Sized\n{{\n    func Size(self): i32 {{ return self.v; }}\n}}\n\nexport sealed struct Sealed\n{{\n    Value: i32;\n}}\n\nexport sealed union Choice\n{{\n    Some(i32),\n    Nothing\n}}\n\nexport sealed struct field\n{{\n    member: i32;\n}}\n\nexport func Answer[T](value: T): i32\n{{\n    let boxed = Sealed {{ Value: 40 }};\n    let choice = Choice.Some(2);\n    let named = field {{ member: 0 }};\n    let picked = match choice {{ Choice.Some(inner) => inner, Choice.Nothing => 0, }};\n    return Parcel {{ v: 40 }}.Get() + Parcel {{ v: 2 }}.Size() - 42 + boxed.Value + picked + named.member - 42;\n}}\n" ]

        for keyword in keywords do
            let name = "app-" + keyword.ToLowerInvariant()

            let consumer =
                $"module Main;\n\nimport {keyword}.{{Answer}};\n\nexport func Main(): i32\n{{\n    return Answer[i32](1) + 42;\n}}\n"

            package root name (executable name "kw") [ "main.buk", consumer ]
            let artifact = build root name |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            if keyword = "member" || keyword = "field" || keyword = "case" then
                Assert.Equal(42, runPublished root name "kw" artifact consumer)
