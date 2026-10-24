// What this file is:
// Native-domain tests for dispatch inside imported generics. `CapsuleDispatchTests` is one xUnit collection.
// What it does:
// Builds package chains whose generic bodies dispatch on types the consumer never imports, runs them, then
// deletes every source and compiles the same consumer against the published bundles only.
// Why and how:
// Instantiation resolves through the capsule's owner (decisions CP1 and CP2), so each shape must pass on the
// source path and the source-free path with the same imports.
namespace Buk.Tests

open System
open System.Buffers.Binary
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

type internal ChainLibrary =
    { Name: string
      Source: string
      Dependencies: string list }

module internal CapsuleChains =
    let library name dependencies source =
        { Name = name
          Source = source
          Dependencies = dependencies }

    // A dependency named `Std.*` is the repository's lib/ package; any other name is a
    // chain library beside the consumer.
    let dependencyEntry root (directory: string) (name: string) =
        let target =
            if name.StartsWith("Std.") then
                Path.Combine(Helpers.repositoryRoot System.AppContext.BaseDirectory, "lib", name)
            else
                Path.Combine(root, name)

        let path = Path.GetRelativePath(directory, target).Replace('\\', '/')
        $"{name.ToLowerInvariant().Replace('.', '_')} = {{ path = \"{path}\" }}\n"

    let manifestDependencies root directory (names: string list) =
        if names.IsEmpty then
            ""
        else
            "\n[dependencies]\n"
            + (names |> List.map (dependencyEntry root directory) |> String.concat "")

    // Writes the libraries next to a fresh consumer package, grants the Std packages the graph
    // requests and builds it.
    let build (libraries: ChainLibrary list) (consumer: string) (consumerDependencies: string list) grants =
        let root = Helpers.tempSourcePackage consumer

        for library in libraries do
            let directory = Path.Combine(root, library.Name)
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore
            File.WriteAllText(Path.Combine(directory, "src", library.Name + ".buk"), library.Source)

            File.WriteAllText(
                Path.Combine(directory, "buk.toml"),
                $"[package]\nname = \"{library.Name}\"\nkind = \"library\"\nroot = \"src\"\n"
                + manifestDependencies root directory library.Dependencies
            )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, manifestDependencies root root consumerDependencies)

        if not (List.isEmpty grants) then
            Service.grantResolvedAuthority manifest grants |> Helpers.get |> ignore

        let output = Path.Combine(root, "out")
        root, output, Service.build manifest output

    let deleteSources root (libraries: ChainLibrary list) =
        for library in libraries do
            let path = Path.Combine(root, library.Name, "src", library.Name + ".buk")
            File.Delete path
            Assert.False(File.Exists path)

        let consumerPath = Path.Combine(root, "src", "main.buk")
        File.Delete consumerPath
        Assert.False(File.Exists consumerPath)

    // Compiles the consumer against the named published bundles; a direct bundle is a declared
    // dependency the consumer's imports name, the others are loaded only for their capsules.
    let sourceFree output (bundles: (string * bool) list) (consumer: string) =
        Service.compilePublishedSourceFree
            (Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 1)
            (Encoding.UTF8.GetBytes consumer)
            [ for package, direct in bundles ->
                  StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), direct ]

    // The shape builds and exits 42 on the source path, then again with every source deleted.
    let assertBothPathsWith libraries consumer consumerDependencies grants bundles =
        let root, output, built = build libraries consumer consumerDependencies grants
        let artifact = built |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        deleteSources root libraries
        let compiled = sourceFree output bundles consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)
        root, output

    let assertBothPaths libraries consumer consumerDependencies bundles =
        assertBothPathsWith libraries consumer consumerDependencies [] bundles

    let load output (package: string) =
        Projection.openBundle (Path.Combine(output, package + ".bki"))
        |> Result.bind (
            Projection.authenticate
                (CompilationHost.projectionTrust ())
                (StableKey.create package |> Helpers.get)
                CompilationHost.projectionCohort
        )
        |> Result.bind Projection.verify

    let capsules bundle =
        Projection.declarations bundle
        |> List.choose _.GenericCapsule
        |> List.distinct
        |> List.map (fun hash ->
            Projection.loadGeneric hash CompilationHost.projectionCohort bundle
            |> Helpers.get
            |> Projection.capsuleFacts)

    // Byte length of every section of a bundle, by section name.
    let sectionLengths (path: string) =
        let bytes = File.ReadAllBytes path
        let count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4))
        let mutable cursor = 12

        [ for _ in 1..count do
              let nameLength =
                  int (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor, 2)))

              let name = Encoding.UTF8.GetString(bytes, cursor + 2, nameLength)
              cursor <- cursor + 2 + nameLength + 8
              let length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(cursor, 4))
              cursor <- cursor + 4 + 64
              yield name, length ]
        |> Map.ofList

    // The encoded size of the capsule a declaration names.
    let capsuleLength output package (declarationKey: StableKey) =
        let bundle = load output package |> Helpers.get

        let declaration =
            Projection.declarations bundle
            |> List.find (fun declaration -> declaration.DeclarationKey = declarationKey)

        sectionLengths (Path.Combine(output, package + ".bki"))
        |> Map.find ("generics/" + ContentHash.value declaration.GenericCapsule.Value)

    // Rewrites one section with a same-length edit and re-signs the manifest,
    // so only the semantic verifier can refuse the result.
    let rewriteSigned (path: string) (section: string) (edit: string -> string) =
        let oldHash, newHash =
            ProjectionFixture.rewriteSection path section (fun bytes ->
                let text = Encoding.UTF8.GetString bytes
                let changed = edit text
                Assert.NotEqual<string>(text, changed)
                Encoding.UTF8.GetBytes changed)

        ProjectionFixture.rewriteSection path "manifest" (fun bytes ->
            let text = (Encoding.UTF8.GetString bytes).Replace(oldHash, newHash)
            let marker = "signature\t"
            let unsigned = text[.. text.IndexOf(marker, System.StringComparison.Ordinal) - 1]

            unsigned
            + marker
            + ProjectionCodec.signature (CompilationHost.projectionSigner ()) unsigned
            + "\n"
            |> Encoding.UTF8.GetBytes)
        |> ignore

    let verifyCopy path package =
        Projection.openBundle path
        |> Result.bind (
            Projection.authenticate
                (CompilationHost.projectionTrust ())
                (StableKey.create package |> Helpers.get)
                CompilationHost.projectionCohort
        )
        |> Result.bind Projection.verify

    // Runs `bukc` with `arguments` in a child process and returns its standard output and
    // error, failing when it has not ended after 60 s. A compile that expands without bound
    // (GR1) is killed here instead of exhausting the shared test host.
    let boundedCompiler (label: string) (arguments: string list) =
        let start =
            Diagnostics.ProcessStartInfo(
                Helpers.compilerPath (),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        arguments |> List.iter start.ArgumentList.Add
        use child = Diagnostics.Process.Start start
        let output = child.StandardOutput.ReadToEndAsync()
        let errors = child.StandardError.ReadToEndAsync()

        if not (child.WaitForExit 60000) then
            child.Kill true
            failwith $"{label}: the compile did not end within 60 s"

        output.Result + errors.Result

[<Trait("Slice", "native")>]
type CapsuleDispatchTests() =
    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Query"); Trait("Category", "Native")>]
    member _.``API inspection completes imported generic await bodies``(exportForwarder: bool) =
        let library =
            CapsuleChains.library
                "AwaitLib"
                []
                "module AwaitLib; export func Generic[T](value: T, func waiter(): i32 suspends always): i32 { value; return await waiter(); }"

        let forwarder, target =
            if exportForwarder then
                "export func Relay[T](value: T, func waiter(): i32 suspends always): i32 { return await Generic(value, waiter); }",
                "Relay"
            else
                "", "Generic"

        let root, _, built =
            CapsuleChains.build
                [ library ]
                ($"module Main; import AwaitLib.{{Generic}}; {forwarder} func Drive(func waiter(): i32 suspends always): i32 {{ return await {target}(true, waiter); }} export func Main(): i32 {{ return 42; }}")
                [ "AwaitLib" ]
                []

        Assert.Equal(42, Helpers.run (built |> Helpers.get).ExecutablePath)
        let manifest = Path.Combine(root, "buk.toml")
        let samples = Service.queryBaseline manifest |> Helpers.get
        Assert.Equal(7, samples.Length)
        let _, _, _, repeated = samples[3]
        Assert.Equal(1L, repeated.CacheHits - (let _, _, _, first = samples[2] in first.CacheHits))

        let unavailable result =
            match result with
            | Error(InfrastructureFailure problem) -> Assert.StartsWith("SVC007", problem)
            | other -> failwithf "expected the source-dependency service boundary, got %A" other

        // The session's projection is shared by build/measurement; the public source
        // explanation adapter still explicitly rejects dependency packages.
        Service.semanticExplanation "api" manifest |> unavailable
        let document = Service.openSemanticDocument manifest |> Helpers.get
        Service.semanticDocumentExplanation "api" document |> unavailable


    // A dispatch inside an imported generic's body on a type the consumer
    // never names resolves through the capsule, not the consumer's imports.
    // The consumer depends only on the intermediate library, so the
    // producer's capsule is reached through its owner.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``imported generics dispatch on closure only types without consumer imports``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-kern"
                  []
                  "module Kern; export interface Sink { func Put(change self, value: i32); } export func Poke[W](change sink: W) requires W: Sink { W.Put(change sink, 5); }"
              CapsuleChains.library
                  "cpd-mem"
                  [ "cpd-kern" ]
                  "module Mem; import Kern.{Sink, Poke}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export func Render2[T](value: T): i32 { var b = Builder { Total: 0 }; Poke(change b); return b.Total; }" ]

        let consumer =
            "module Main; import Mem.{Render2}; export func Main(): i32 { return Render2(4) + 37; }"

        CapsuleChains.assertBothPaths libraries consumer [ "cpd-mem" ] [ "cpd-kern", false; "cpd-mem", true ]
        |> ignore

    // HIR022 before CP1: the intermediate library's members dispatch the
    // producer's builtin conformances (`7.Show`, `true.Show`) and use its
    // private Builder; the consumer imports neither Show nor Builder.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``intermediate generic members dispatch producer builtin conformances without consumer imports``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-shape"
                  []
                  "module Shape; export interface Sink { func Put(change self, value: i32); } export interface Show { func Show[W](self, change sink: W) requires W: Sink; } export struct One { V: i32; } conform One to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self.V); } } conform i32 to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self); } } conform bool to Show { func Show[W](self, change sink: W) requires W: Sink { if self { W.Put(change sink, 1); } } } export func Format[T, W](value: T, change sink: W) requires T: Show, W: Sink { value.Show(change sink); }"
              CapsuleChains.library
                  "cpd-mid"
                  [ "cpd-shape" ]
                  "module Mid.Render; import Shape.{Show, Sink, Format, One}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export struct Text { V: i32; } conform Text to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self.V); 7.Show(change sink); } } export func Render[T](value: T): i32 requires T: Show { var b = Builder { Total: 0 }; value.Show(change b); return b.Total; } export func Sum(): i32 { var b = Builder { Total: 0 }; 3.Show(change b); true.Show(change b); Format(One { V: 1 }, change b); return b.Total; }" ]

        // Sum = 3 + 1 + 1; One = 18; 10; Text = 2 + 7; total 42.
        let consumer =
            "module Main; import Shape.{One}; import Mid.Render.{Render, Sum, Text}; export func Main(): i32 { return Sum() + Render(One { V: 18 }) + Render(10) + Render(Text { V: 2 }); }"

        CapsuleChains.assertBothPaths
            libraries
            consumer
            [ "cpd-shape"; "cpd-mid" ]
            [ "cpd-shape", true; "cpd-mid", true ]
        |> ignore

    // MIR006 before CP1: a public generic calls a private helper bounded by
    // an interface, with a public type the consumer never imports.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``private bounded helpers inside imported generics need no consumer imports``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-helper"
                  []
                  "module Helper; export interface Show { func Show(self): i32; } export struct Pub { V: i32; } conform Pub to Show { func Show(self): i32 { return self.V; } } func Helper[T](value: T): i32 requires T: Show { return value.Show(); } export func Entry[U](value: U): i32 { return Helper(Pub { V: 40 }) + 2; } export func Pass[U](value: U): i32 requires U: Show { return Helper(value) + Helper(Pub { V: 1 }); }" ]

        let consumer =
            "module Main; import Helper.{Entry}; export func Main(): i32 { return Entry(1); }"

        CapsuleChains.assertBothPaths libraries consumer [ "cpd-helper" ] [ "cpd-helper", true ]
        |> ignore

    // The same package: a public conformance of a public type is dispatched
    // inside a private helper of a public generic. Importing only the generic
    // is enough, as it already is when the type is private.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``same package public conformances inside private helpers need no consumer imports``() =
        let body =
            "export interface Local { func Get(self): i32; } VISIBILITY struct Foo { V: i32; } conform Foo to Local { func Get(self): i32 { return self.V; } } func Call[U](value: U): i32 requires U: Local { return value.Get(); } export func G[T](value: T): i32 { return Call(Foo { V: 42 }); }"

        for visibility, name in [ "export", "cpd-local-public"; "", "cpd-local-private" ] do
            let libraries =
                [ CapsuleChains.library name [] ("module Lib; " + body.Replace("VISIBILITY ", visibility + " ")) ]

            let consumer =
                "module Main; import Lib.{G}; export func Main(): i32 { return G(1); }"

            CapsuleChains.assertBothPaths libraries consumer [ name ] [ name, true ]
            |> ignore

    // A type of an intermediate library inherits a producer default whose
    // body names a producer-owned struct as a constructor, a local, a method
    // receiver and a generic argument. The intermediate bundle references the
    // producer's default instead of copying it.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``inherited producer defaults naming producer types resolve through their owner``() =
        let producer =
            "module Shape; export struct Tag { V: i32; } export interface Show { func Show(self): i32; } conform Tag to Show { func Show(self): i32 { return self.V; } } export func Relay[T](value: T, extra: i32): i32 requires T: Show { return value.Show() + extra; } export interface Score { func Base(self): i32; func Total(self): i32 { let t = Tag { V: 5 }; return self.Base() + Tag { V: 5 }.Show() + t.V + Relay(Tag { V: 4 }, 1); } }"

        let libraries =
            [ CapsuleChains.library "cpd-dshape" [] producer
              CapsuleChains.library
                  "cpd-dmid"
                  [ "cpd-dshape" ]
                  "module Mid; import Shape.{Score}; export struct Item { B: i32; } conform Item to Score { func Base(self): i32 { return self.B; } } export func Run(): i32 { let i = Item { B: 27 }; return i.Total(); }" ]

        let consumer =
            "module Main; import Mid.{Run}; export func Main(): i32 { return Run(); }"

        CapsuleChains.assertBothPaths
            libraries
            consumer
            [ "cpd-dshape"; "cpd-dmid" ]
            [ "cpd-dshape", false; "cpd-dmid", true ]
        |> ignore

        // The same default inherited by the consumer's own type.
        let direct =
            "module Main; import Shape.{Score}; struct Item { B: i32; } conform Item to Score { func Base(self): i32 { return self.B; } } export func Main(): i32 { let i = Item { B: 27 }; return i.Total(); }"

        CapsuleChains.assertBothPaths
            [ CapsuleChains.library "cpd-dshape" [] producer ]
            direct
            [ "cpd-dshape" ]
            [ "cpd-dshape", true ]
        |> ignore

    // A library conforms its own type to an imported generic-method interface.
    // Consumers of the type build without importing that interface (HIR023
    // before CP1), on the source and source-free paths.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``consumers of a library conformance to an imported generic method interface need no interface import``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-cflib"
                  [ "Std.Kernel" ]
                  "module CfLib; import Std.Kernel.Format.{DisplayFormat, TextWriter}; export struct Name { Value: i32; } conform Name to DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter { try W.Write(change writer, \"name\"); } }" ]

        let consumer =
            "module Main; import CfLib.{Name}; export func Main(): i32 { let n = Name { Value: 1 }; return 41 + n.Value; }"

        CapsuleChains.assertBothPathsWith
            libraries
            consumer
            [ "cpd-cflib"; "Std.Kernel" ]
            [ "Buk.Std.Kernel" ]
            [ "Buk.Std.Kernel", false; "cpd-cflib", true ]
        |> ignore

    // Loading a transitive dependency confers no names (CP4): a consumer that
    // depends only on Mem instantiates Mem's generic, whose capsule references
    // Kern's, but can neither import from Kern nor name a Kern declaration
    // unqualified, and its own declaration of that name does not conflict.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``transitive dependencies confer no source names``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-nkern"
                  []
                  "module Kern; export interface Sink { func Put(change self, value: i32); } export func Poke[W](change sink: W) requires W: Sink { W.Put(change sink, 5); }"
              CapsuleChains.library
                  "cpd-nmem"
                  [ "cpd-nkern" ]
                  "module Mem; import Kern.{Sink, Poke}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export func Render2[T](value: T): i32 { var b = Builder { Total: 0 }; Poke(change b); return b.Total; }" ]

        let rejected consumer (expected: string) =
            let _, _, built = CapsuleChains.build libraries consumer [ "cpd-nmem" ] []

            match built with
            | Ok _ -> failwith $"a consumer without the import built: {consumer}"
            | Error failure -> Assert.Contains(expected, sprintf "%A" failure)

        rejected
            "module Main; import Kern.{Poke}; import Mem.{Render2}; export func Main(): i32 { return Render2(4) + 37; }"
            "SEM211"

        rejected
            "module Main; import Mem.{Render2, Builder}; export func Main(): i32 { var b = Builder { Total: 0 }; Poke(change b); return Render2(4) + 37 + b.Total; }"
            "SEM373"

        rejected
            "module Main; import Mem.{Render2}; func Accept[T](value: T): i32 requires T: Sink { return 0; } export func Main(): i32 { return Render2(4) + 37; }"
            "SEM373"

        CapsuleChains.assertBothPaths
            libraries
            "module Main; import Mem.{Render2}; export func Main(): i32 { return Render2(4) + 37; }"
            [ "cpd-nmem" ]
            [ "cpd-nkern", false; "cpd-nmem", true ]
        |> ignore

        // The consumer's own Poke and Sink are ordinary local declarations.
        CapsuleChains.assertBothPaths
            libraries
            "module Main; import Mem.{Render2}; struct Sink { V: i32; } func Poke(value: Sink): i32 { return value.V; } export func Main(): i32 { return Render2(4) + Poke(Sink { V: 37 }); }"
            [ "cpd-nmem" ]
            [ "cpd-nkern", false; "cpd-nmem", true ]
        |> ignore

    // An exported generic bounded by a private interface is a sealed bound:
    // the consumer instantiates it with a public type whose conformance is
    // private, and that conformance travels with the capsule (CP5).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``sealed bounds instantiate with private conformances on both paths``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-sealed"
                  []
                  "module Sealed; interface Marker { func Mark(self): i32; } export struct Cell { V: i32; } conform Cell to Marker { func Mark(self): i32 { return self.V; } } export func Map[T](value: T): i32 requires T: Marker { return value.Mark() + 2; }" ]

        let consumer =
            "module Main; import Sealed.{Map, Cell}; export func Main(): i32 { return Map(Cell { V: 40 }); }"

        CapsuleChains.assertBothPaths libraries consumer [ "cpd-sealed" ] [ "cpd-sealed", true ]
        |> ignore

    // A dependent's bundle does not grow with its dependencies' capsule
    // bodies (CP2): neither with a called generic's body nor with an inherited
    // default's body.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``dependent bundles do not grow with their dependencies capsule bodies``() =
        let sizes (padding: int) =
            let statements = String.replicate padding "W.Put(change sink, 1); "
            let totals = String.replicate padding "total = total + Tag { V: 1 }.V; "

            let libraries =
                [ CapsuleChains.library
                      "cpd-gkern"
                      []
                      ("module Kern; export interface Sink { func Put(change self, value: i32); } export func Poke[W](change sink: W) requires W: Sink { "
                       + statements
                       + "W.Put(change sink, 5); } export struct Tag { V: i32; } export interface Score { func Base(self): i32; func Total(self): i32 { var total = 0; "
                       + totals
                       + "return total + self.Base(); } }")
                  CapsuleChains.library
                      "cpd-gmem"
                      [ "cpd-gkern" ]
                      "module Mem; import Kern.{Sink, Poke, Score}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export struct Item { B: i32; } conform Item to Score { func Base(self): i32 { return self.B; } } export func Render2[T](value: T): i32 { var b = Builder { Total: 0 }; Poke(change b); return b.Total; } export func Run(): i32 { let i = Item { B: 1 }; return i.Total(); }" ]

            // Render2 = padding + 5 and Run = padding + 1.
            let consumer =
                $"module Main; import Mem.{{Render2, Run}}; export func Main(): i32 {{ return Render2(4) + Run() - {2 * padding} + 36; }}"

            let _, output =
                CapsuleChains.assertBothPaths libraries consumer [ "cpd-gmem" ] [ "cpd-gkern", false; "cpd-gmem", true ]

            let mem = CapsuleChains.load output "cpd-gmem" |> Helpers.get

            Assert.DoesNotContain(
                CapsuleChains.capsules mem,
                fun capsule ->
                    capsule.Definitions
                    |> List.exists (fun definition ->
                        (StableKey.value definition.DefinitionKey).StartsWith("cpd-gkern/"))
            )

            FileInfo(Path.Combine(output, "cpd-gkern.bki")).Length,
            FileInfo(Path.Combine(output, "cpd-gmem.bki")).Length

        let smallKern, smallMem = sizes 1
        let largeKern, largeMem = sizes 40
        Assert.True(largeKern > smallKern + 2000L, $"producer {smallKern} -> {largeKern}")
        Assert.Equal(smallMem, largeMem)

    // With N public and N private conformances of one generic-method
    // interface, a member capsule and a public generic's capsule keep their
    // size whatever N is: the interface-and-target rule removes the N*K
    // private-conformance growth (CP5).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``member capsules do not grow with sibling conformances``() =
        let lengths count =
            let siblings =
                [ for index in 1..count ->
                      $"export struct T{index} {{ V: i32; }} conform T{index} to Show {{ func Show[W](self, change sink: W) requires W: Sink {{ W.Put(change sink, self.V + {index}); }} }} struct P{index} {{ V: i32; }} conform P{index} to Show {{ func Show[W](self, change sink: W) requires W: Sink {{ W.Put(change sink, self.V * {index}); }} }} export func Use{index}(): i32 {{ var t = Tally {{ Total: 0 }}; P{index} {{ V: 1 }}.Show(change t); return t.Total; }}" ]
                |> String.concat " "

            let producer =
                "module Wide; export interface Sink { func Put(change self, value: i32); } export interface Show { func Show[W](self, change sink: W) requires W: Sink; } export struct Tally { Total: i32; } conform Tally to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export struct Fixed { V: i32; } conform Fixed to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self.V); } } export func Format[T, W](value: T, change sink: W) requires T: Show, W: Sink { value.Show(change sink); } "
                + siblings

            let consumer =
                "module Main; import Wide.{Format, Fixed, Tally, Use1}; export func Main(): i32 { var tally = Tally { Total: 0 }; Format(Fixed { V: 40 }, change tally); return tally.Total + Use1() + 1; }"

            let _, output =
                CapsuleChains.assertBothPaths
                    [ CapsuleChains.library "cpd-wide" [] producer ]
                    consumer
                    [ "cpd-wide" ]
                    [ "cpd-wide", true ]

            let bundle = CapsuleChains.load output "cpd-wide" |> Helpers.get

            // A capsule carries only the private conformances whose target it reaches.
            for capsule in CapsuleChains.capsules bundle do
                Assert.True(capsule.PrivateConformances.Length <= 1, StableKey.value capsule.DefinitionKey)

            let key suffix =
                Projection.declarations bundle
                |> List.find (fun declaration -> (StableKey.value declaration.DeclarationKey).EndsWith(suffix: string))
                |> _.DeclarationKey

            let fixedMember =
                Projection.conformances bundle
                |> List.find (fun conformance -> (StableKey.value conformance.TargetTypeKey).EndsWith("/type/Fixed"))
                |> _.MemberBindings.Head.Target

            CapsuleChains.capsuleLength output "cpd-wide" fixedMember,
            CapsuleChains.capsuleLength output "cpd-wide" (key "/function/Format")

        let smallMember, smallFormat = lengths 2
        let largeMember, largeFormat = lengths 8
        Assert.Equal(smallMember, largeMember)
        Assert.Equal(smallFormat, largeFormat)

    // A bundle whose declaration names another package's capsule is refused
    // when it is signed and when it is loaded (BKI243).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``bundles refuse capsule claims for another package's declarations``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-hkern"
                  []
                  "module Kern; export interface Sink { func Put(change self, value: i32); } export func Poke[W](change sink: W) requires W: Sink { W.Put(change sink, 5); }"
              CapsuleChains.library
                  "cpd-hmem"
                  [ "cpd-hkern" ]
                  "module Mem; import Kern.{Sink, Poke}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export func Render2[T](value: T): i32 { var b = Builder { Total: 0 }; Poke(change b); return b.Total; }" ]

        let consumer =
            "module Main; import Mem.{Render2}; export func Main(): i32 { return Render2(4) + 37; }"

        let root, output, built = CapsuleChains.build libraries consumer [ "cpd-hmem" ] []
        built |> Helpers.get |> ignore
        let kern = CapsuleChains.load output "cpd-hkern" |> Helpers.get

        let poke =
            Projection.declarations kern
            |> List.find (fun declaration -> declaration.Name = "Poke")

        let pokeCapsule =
            Projection.loadGeneric poke.GenericCapsule.Value CompilationHost.projectionCohort kern
            |> Helpers.get
            |> Projection.capsuleFacts

        // Signing: a forged Mem input that republishes Kern's Poke with its capsule.
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "module Mem; export func Forty(): i32 { return 40; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let baseline =
            Projection.projectModule
                (StableKey.create "cpd-hmem" |> Helpers.get)
                CompilationHost.projectionCohort
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                None
            |> Helpers.get

        let forged =
            Projection.emit
                (CompilationHost.projectionSigner ())
                (Path.Combine(root, "forged-capsule-claim.bki"))
                { baseline with
                    Declarations =
                        baseline.Declarations
                        @ (Projection.declarations kern
                           |> List.filter (fun declaration -> declaration.Name = "Poke" || declaration.Name = "Sink"))
                    Generics = baseline.Generics @ [ pokeCapsule ]
                    Targets = [ Projection.targetOverlay (Target.admittedHost () |> Helpers.get).Triple 64 [] ] }

        match forged with
        | Error(VerificationFailed message) -> Assert.Contains("BKI243", message)
        | other -> failwithf "a bundle claiming another package's capsule was signed: %A" other

        // Loading: Kern's own bundle, re-signed after Poke's declaration is
        // re-rooted into another package while it still names its capsule.
        let claimed = Path.Combine(root, "claimed.bki")
        File.Copy(Path.Combine(output, "cpd-hkern.bki"), claimed)

        CapsuleChains.rewriteSigned claimed "declarations" (fun text -> text.Replace("cpd-hkern/", "cpd-hkerx/"))

        match CapsuleChains.verifyCopy claimed "cpd-hkern" with
        | Error(VerificationFailed message) -> Assert.Contains("BKI243", message)
        | other -> failwithf "a signed foreign capsule claim was admitted: %A" other

    // An inherited default of another package binds to an application whose
    // key names [Self; interface arguments; associated types]. A signed bundle
    // whose binding key names other arguments is refused on load (CP6).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``forged inherited default application keys are refused``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-fshape"
                  []
                  "module Shape; export interface Score { func Base(self): i32; func Total(self): i32 { return self.Base() + 15; } }"
              CapsuleChains.library
                  "cpd-fmid"
                  [ "cpd-fshape" ]
                  "module Mid; import Shape.{Score}; export struct Item { B: i32; } conform Item to Score { func Base(self): i32 { return self.B; } } export func Run(): i32 { let i = Item { B: 27 }; return i.Total(); }" ]

        let root, output =
            CapsuleChains.assertBothPaths
                libraries
                "module Main; import Mid.{Run}; export func Main(): i32 { return Run(); }"
                [ "cpd-fmid" ]
                [ "cpd-fshape", false; "cpd-fmid", true ]

        let mid = CapsuleChains.load output "cpd-fmid" |> Helpers.get

        let target =
            Projection.conformances mid
            |> List.collect _.MemberBindings
            |> List.map (_.Target >> StableKey.value)
            |> List.find (fun target -> target.Contains("/application/"))

        let applicationHash = target.Substring(target.LastIndexOf('/') + 1)
        let forgedHash = String.replicate applicationHash.Length "0"
        let forged = Path.Combine(root, "forged-default.bki")
        File.Copy(Path.Combine(output, "cpd-fmid.bki"), forged)
        CapsuleChains.rewriteSigned forged "conformances" (fun text -> text.Replace(applicationHash, forgedHash))

        match CapsuleChains.verifyCopy forged "cpd-fmid" with
        | Error(VerificationFailed message) -> Assert.Contains("invalid conformance member bindings", message)
        | other -> failwithf "a forged inherited default application was admitted: %A" other

    // A generic conformance of an intermediate library inherits a producer
    // default. Its member binding names the application [Crate[T]], a row
    // with Concrete = false that consumers and verifiers reconstruct from the
    // conformance and its interface (CP6). On the source and the source-free
    // path, the intermediate and the consumer instantiate it for the same
    // argument (i32), the consumer alone for another (bool), a second
    // intermediate conforms its own generic type to the same interface, and a
    // second shape's default returns Self.Item where the conformance selects
    // Item = T.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic conformances inherit producer defaults through reconstructed rows``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-gdshape"
                  []
                  "module Shape; export interface Score { func Base(self): i32; func Total(self): i32 { return self.Base() + 15; } } export interface Source { type Item; func Get(self): Self.Item; func First(self): Self.Item { return self.Get(); } }"
              CapsuleChains.library
                  "cpd-gdmid"
                  [ "cpd-gdshape" ]
                  "module Mid; import Shape.{Score, Source}; export struct Crate[T] { B: i32; V: T; } conform[T] Crate[T] to Score { func Base(self): i32 { return self.B; } } export struct Cell[T] { Value: T; } conform[T] Cell[T] to Source requires T: Copy { type Item = T; func Get(self): T { return self.Value; } } export func Run(): i32 { let c = Crate { B: 5, V: 1 }; return c.Total(); }"
              CapsuleChains.library
                  "cpd-gdbin"
                  [ "cpd-gdshape" ]
                  "module Bin; import Shape.{Score}; export struct Bin[T] { N: i32; V: T; } conform[T] Bin[T] to Score { func Base(self): i32 { return self.N * 2; } }" ]

        // Crate[bool] 27 + 15, Run's Crate[i32] 20, the consumer's Crate[i32]
        // 20 again, Bin[bool] 2 * 2 + 15 = 19, then 20 + 20 + 19 back out
        // through Cell[i32].First.
        let consumer =
            "module Main; import Shape.{Score, Source}; import Mid.{Cell, Crate, Run}; import Bin.{Bin}; export func Main(): i32 { let b = Crate { B: 27, V: true }; let same = Crate { B: 5, V: 2 }; let other = Bin { N: 2, V: true }; let flag = Cell { Value: true }.First(); if not flag { return 1; } return b.Total() + Run() + same.Total() + other.Total() - Cell { Value: 59 }.First(); }"

        let _, output =
            CapsuleChains.assertBothPaths
                libraries
                consumer
                [ "cpd-gdshape"; "cpd-gdmid"; "cpd-gdbin" ]
                [ "cpd-gdshape", true; "cpd-gdmid", true; "cpd-gdbin", true ]

        let shape = CapsuleChains.load output "cpd-gdshape" |> Helpers.get

        for package in [ "cpd-gdmid"; "cpd-gdbin" ] do
            let bundle = CapsuleChains.load output package |> Helpers.get

            let rows =
                Projection.inheritedDefaultApplications
                    (Projection.declarations shape @ Projection.declarations bundle)
                    (Projection.conformances bundle)

            for conformance in Projection.conformances bundle do
                let defaults =
                    conformance.MemberBindings
                    |> List.filter (fun binding -> binding.Kind = DefaultFulfillment)

                // The binding names a reconstructable row whose arguments are the
                // conformance's own generic target: the row the bundle does not ship.
                let binding = Assert.Single defaults
                let row = rows |> List.find (fun row -> row.ApplicationKey = binding.Target)
                Assert.Equal(conformance.TargetTypeKey, row.ArgumentKeys.Head)

                let target =
                    Projection.typeApplications bundle
                    |> List.find (fun application -> application.TypeKey = conformance.TargetTypeKey)

                Assert.Equal<StableKey list>(conformance.GenericParameters, target.ArgumentKeys)
                Assert.False row.Concrete

    // An imported generic stores its parameter in a literal (a move that retires
    // it in the generic body); consumers instantiate it for Copy and non-Copy
    // arguments on the source and the source-free path.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``imported generics that move a parameter into a literal instantiate on both paths``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-gmove"
                  []
                  "module Move; export struct Crate[T] { B: i32; V: T; } export func Wrap[T](take value: T, b: i32): Crate[T] { return Crate { B: b, V: value }; }" ]

        // 20 + 19 + 1 + 2 from the three instantiations.
        let consumer =
            "module Main; import Move.{Crate, Wrap}; @move_only struct Token { V: i32; } export func Main(): i32 { let flag = Wrap(true, 20); let number = Wrap(19, 1); let token = Wrap(Token { V: 2 }, 0); if not flag.V { return 1; } return flag.B + number.V + number.B + token.V.V; }"

        CapsuleChains.assertBothPaths libraries consumer [ "cpd-gmove" ] [ "cpd-gmove", true ]
        |> ignore

    // Unbounded instantiation (GR1) across packages: a consumer conformance member calls
    // a library generic that dispatches back to the member on a larger type. The cycle is
    // rejected with a located SEM385 at the consumer's call, on the bundle-based build and
    // through the published source-free host; a cycle whose argument does not grow runs
    // natively on both paths.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``growing instantiation through a library generic is a located diagnostic on both paths``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-grow"
                  []
                  "module Climb; export interface Grow { func Up(self, n: i32): i32; } export func Climb[S](value: S, n: i32): i32 requires S: Grow { return value.Up(n); }" ]

        let bounded =
            "module Main; import Climb.{Climb, Grow}; struct Crate[T] { B: i32; } conform[T] Crate[T] to Grow { func Up(self, n: i32): i32 { if n == 0 { return self.B; } let next = n - 1; return Climb(Crate[T] { B: self.B }, next); } } export func Main(): i32 { return Crate[i32] { B: 42 }.Up(2); }"

        let root, output =
            CapsuleChains.assertBothPaths libraries bounded [ "cpd-grow" ] [ "cpd-grow", true ]

        let growing =
            "module Main; import Climb.{Climb, Grow}; struct Holder[T] { V: T; } struct Crate[T] { B: i32; } conform[T] Crate[T] to Grow { func Up(self, n: i32): i32 { if n == 0 { return self.B; } let next = n - 1; return Climb(Crate[Holder[T]] { B: self.B }, next); } } export func Main(): i32 { return Crate[i32] { B: 42 }.Up(2); }"

        // The rejection is a user diagnostic at the consumer's call that starts the chain
        // (`Climb(...)` in `Up`), naming the re-entered definition and the growing arguments;
        // never the capsule's work-budget failure.
        let callStart = growing.IndexOf("Climb(Crate[Holder[T]]", StringComparison.Ordinal)

        let located (failure: string) =
            Assert.Contains("SEM385", failure)
            Assert.Contains("Holder[Holder[", failure)
            Assert.Contains($"Start = {callStart}", failure)
            Assert.DoesNotContain("BND001", failure)

        let _, _, built = CapsuleChains.build libraries growing [ "cpd-grow" ] []

        match built with
        | Ok _ -> failwith "a growing instantiation built"
        | Error failure -> located (sprintf "%A" failure)

        match CapsuleChains.sourceFree output [ "cpd-grow", true ] growing with
        | Ok _ -> failwith "a growing instantiation compiled source-free"
        | Error failure -> located (sprintf "%A" failure)

        // A growing constant argument is rendered by value, at the consumer's call. The
        // consumer binder reaches the conformance's self-referential constant substitution
        // (N := N + 1) as well, which is SEM325 by design, exactly as for a local generic
        // (corpus fail/generics/recursion-growing-const-argument); ERA1 A28 records this.
        let growingConstant =
            "module Main; import Climb.{Climb, Grow}; struct Arr[const N: usize] { V: i32; } conform[const N: usize] Arr[N] to Grow { func Up(self, n: i32): i32 { if n == 0 { return self.V; } let next = n - 1; return Climb(Arr[N + 1] { V: self.V }, next); } } export func Main(): i32 { return Arr[0] { V: 42 }.Up(2); }"

        let constantCallStart =
            growingConstant.IndexOf("Climb(Arr[N + 1]", StringComparison.Ordinal)

        match CapsuleChains.sourceFree output [ "cpd-grow", true ] growingConstant with
        | Ok _ -> failwith "a growing constant instantiation compiled source-free"
        | Error failure ->
            let text = sprintf "%A" failure
            Assert.Contains("SEM385", text)
            Assert.Matches(@"\[Arr\[\d+\]\] after \[Arr\[\d+\]\]", text)
            Assert.Contains($"Start = {constantCallStart}", text)
            Assert.Contains("SEM325", text)
            Assert.DoesNotContain("BND001", text)

        ignore root

    // A memoized instantiation is not growth: the consumer calls a library conformance
    // member directly and also reaches it through a library generic that dispatches onward
    // to another conformance. Both paths build and run.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``memoized capsule instantiations are not growth on both paths``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-memo"
                  []
                  "module Memo; export interface Show { func Show(self): i32; } export struct Leaf { V: i32; } conform Leaf to Show { func Show(self): i32 { return 1; } } export struct Pair[T] { V: i32; } conform[T] Pair[T] to Show { func Show(self): i32 { return 2; } } export struct Bag[T] { V: i32; } conform[T] Bag[T] to Show { func Show(self): i32 { return Visit(Pair[T] { V: 0 }); } } export func Visit[T](value: T): i32 requires T: Show { return value.Show(); }" ]

        let consumer =
            "module Main; import Memo.{Bag, Leaf, Visit, Show}; export func Main(): i32 { let b = Bag[Leaf] { V: 0 }; return b.Show() + Visit(Bag[Leaf] { V: 0 }) + 38; }"

        CapsuleChains.assertBothPaths libraries consumer [ "cpd-memo" ] [ "cpd-memo", true ]
        |> ignore

    // A generic that formats through a StringBuilder over Std.Memory:
    // its consumer displays an owned String and a Kernel value through it
    // without importing StringBuilder, DisplayFormat or TextWriter.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generics that format through a StringBuilder the consumer never imports``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-describe"
                  [ "Std.Kernel"; "Std.Memory" ]
                  "module Describe; import Std.Kernel.Format.{DisplayFormat}; import Std.Memory.Text.{String, StringBuilder}; export func Describe[T](value: T, in storage: Allocator): String fails AllocError requires T: DisplayFormat { var builder = try StringBuilder.Create(0); try value.Display(change builder); return builder.Build(); }" ]

        let consumer =
            "module Main; import Std.Memory.Text.{String}; import Describe.{Describe}; func Run(in storage: Allocator): i32 fails AllocError { let owned = try String.ToOwned(\"forty\"); let text = try Describe(owned); let number = try Describe(37); if text.ByteLength() != 5 { return 2; } if number.ByteLength() != 2 { return 3; } return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        CapsuleChains.assertBothPathsWith
            libraries
            consumer
            [ "cpd-describe"; "Std.Kernel"; "Std.Memory" ]
            [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
            [ "Buk.Std.Kernel", false; "Buk.Std.Memory", true; "cpd-describe", true ]
        |> ignore

    // A library republishes an imported generic-method interface whose method
    // bound names another interface (`requires W: Sink`, `fails W.Error`). The
    // republished interface carries the bound's interface (BKI201 before).
    // The body-free intermediate's generic calls the slot with a writer of a
    // third package; its slot application goes with the wiped template
    // (MIR030 before).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``republished generic method bounds and body free intermediates instantiate on both paths``() =
        let kern =
            CapsuleChains.library
                "cpd-bkern"
                []
                "module Kern; export enum Full { Overflow } export interface Sink { type Error; func Put(change self, value: i32) fails Self.Error; } export interface Show { func Show[W](self, change sink: W) fails W.Error requires W: Sink; } conform i32 to Show { func Show[W](self, change sink: W) fails W.Error requires W: Sink { try W.Put(change sink, self); } }"

        let privateWriter =
            [ kern
              CapsuleChains.library
                  "cpd-blib"
                  [ "cpd-bkern" ]
                  "module Lib; import Kern.{Full, Sink, Show}; struct Builder { Total: i32; } conform Builder to Sink { type Error = Full; func Put(change self, value: i32) fails Full { self.Total = self.Total + value; } } export func Describe[T](value: T): i32 fails Full requires T: Show { var b = Builder { Total: 0 }; try value.Show(change b); return b.Total; }" ]

        CapsuleChains.assertBothPaths
            privateWriter
            "module Main; import Lib.{Describe}; export func Main(): i32 { let v = Describe(37) catch { _ => 1, }; return v + 5; }"
            [ "cpd-bkern"; "cpd-blib" ]
            [ "cpd-bkern", false; "cpd-blib", true ]
        |> ignore

        let thirdPackageWriter =
            [ kern
              CapsuleChains.library
                  "cpd-bmem"
                  [ "cpd-bkern" ]
                  "module Mem; import Kern.{Full, Sink}; export struct Builder { Total: i32; } conform Builder to Sink { type Error = Full; func Put(change self, value: i32) fails Full { self.Total = self.Total + value; } }"
              CapsuleChains.library
                  "cpd-bfree"
                  [ "cpd-bkern"; "cpd-bmem" ]
                  "module Free; import Kern.{Full, Show}; import Mem.{Builder}; export func Describe[T](value: T, change b: Builder) fails Full requires T: Show { try value.Show(change b); }" ]

        CapsuleChains.assertBothPaths
            thirdPackageWriter
            "module Main; import Mem.{Builder}; import Free.{Describe}; export func Main(): i32 { var b = Builder { Total: 5 }; Describe(37, change b) catch { _ => panic, }; return b.Total; }"
            [ "cpd-bkern"; "cpd-bmem"; "cpd-bfree" ]
            [ "cpd-bkern", false; "cpd-bmem", true; "cpd-bfree", true ]
        |> ignore

    // A transitive package's generic type template and generic conformance stay
    // registered for instantiation although they confer no source names (CP4):
    // the consumer depends only on Mid and uses Wrap[T] through Mid's generics.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``hidden transitive templates and generic conformances still instantiate``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-tkern"
                  []
                  "module Kern; export interface Show { func Show(self): i32; } export struct Wrap[T] { V: T; N: i32; } conform[T] Wrap[T] to Show { func Show(self): i32 { return self.N; } }"
              CapsuleChains.library
                  "cpd-tmid"
                  [ "cpd-tkern" ]
                  "module Mid; import Kern.{Show, Wrap}; func Use[U](value: U): i32 requires U: Show { return value.Show(); } export func GetG[T](take value: T): Wrap[T] { return Wrap { V: value, N: 20 }; } export func Inner[T](value: T): T requires T: Copy { let w = Wrap { V: value, N: 0 }; return w.V; } export func Render[T](value: T): i32 requires T: Copy { let w = Wrap { V: value, N: 12 }; return Use(w); }" ]

        let consumer =
            "module Main; import Mid.{GetG, Inner, Render}; export func Main(): i32 { let w = GetG(1); return w.N + w.V + Inner(9) + Render(true); }"

        let _, output =
            CapsuleChains.assertBothPaths libraries consumer [ "cpd-tmid" ] [ "cpd-tkern", false; "cpd-tmid", true ]

        // Distinct owner images and multiple closure rounds must replay every current
        // dependency's loads, including the hidden template owner's fresh authorities.
        let admissions =
            [ for name, direct in [ "cpd-tkern", false; "cpd-tmid", true ] ->
                  CapsuleChains.load output name |> Helpers.get |> Projection.admission, direct ]

        let target = Target.admittedHost () |> Helpers.get

        let sources =
            Text.admit (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer)
            |> Helpers.get
            |> PackageSources.single "" ""

        let memo = SourceFreeDependencies.createWireMemo 134217728L 32768 1048576

        let named =
            admissions[1]
            |> fst
            |> Projection.consume
            |> Projection.declarations
            |> List.filter (fun declaration ->
                Set.ofList [ "GetG"; "Inner"; "Render" ] |> Set.contains declaration.Name)
            |> List.map (fun declaration -> declaration.Name, declaration.DeclarationKey)

        Assert.Equal(3, named.Length)
        let required = named |> List.map snd

        let names: ImportedNameSelection =
            { Modules = Map.ofList [ "Main", named ]
              DirectPackages = Set.singleton "cpd-tmid"
              Importable = Set.ofList required
              MemberDemand =
                { Names = Set.singleton "N"
                  BuiltinStatic = Set.empty } }

        let selected dependencies =
            List.zip [ []; required ] dependencies, names

        let prepare memo =
            let mutable context = SemanticContext.create ()

            let dependencies =
                admissions
                |> List.map (fun (admitted, direct) ->
                    let bundle = Projection.consume admitted

                    let dependency =
                        SourceFreeDependencies.rehydrateSourceFreeDependency
                            context
                            CompilationHost.projectionCohort
                            bundle

                    context <-
                        ImportedTypeCatalog.rehydrate context (Projection.declarations bundle)
                        |> ImportedTypeCatalog.context

                    dependency, direct)

            let queries = QueryExecutor(QueryLimits.defaults, measure = true)

            let prepared =
                SourceFreeCompilationHost.prepareConsumerImports
                    (WorkerBudget.create 1 1)
                    { SourceFreeCompilationHost.noImportReuse with
                        Wires = memo }
                    System.Threading.CancellationToken.None
                    queries
                    target
                    (None, None, None)
                    (selected (dependencies |> List.map fst))
                |> Helpers.get

            dependencies |> List.map fst, prepared, queries

        let _, seed, seedQueries = prepare (Some memo)
        let expectedDependencies, expected, _ = prepare None
        let currentDependencies, current, queries = prepare (Some memo)

        let hits (queries: QueryExecutor) =
            queries.PhaseRecords()
            |> List.filter (fun phase -> phase.Name = "import-wire-hit")
            |> List.sumBy _.CallCount

        Assert.Equal(0L, hits seedQueries)
        Assert.Equal(1L, hits queries)

        let wires (imports: SourceFreeConsumerImports) =
            { imports.Compilation with
                GenericAuthorities = [] }

        Assert.Equal(wires expected, wires current)

        Assert.Equal<GenericCapsule list>(
            expected.Compilation.GenericAuthorities |> List.map Projection.capsuleFacts,
            current.Compilation.GenericAuthorities |> List.map Projection.capsuleFacts
        )

        Assert.NotEmpty(current.Compilation.GenericAuthorities)
        Assert.NotSame(seed.Compilation.GenericAuthorities.Head, current.Compilation.GenericAuthorities.Head)

        Assert.Equal<string list list>(
            expectedDependencies |> List.map Service.dependencyLoadedSections,
            currentDependencies |> List.map Service.dependencyLoadedSections
        )

        let compile imports =
            let work = Helpers.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

            let linker = CompilationHost.findLinker (BuildRequest.ofProcess ()) |> Option.get

            let driver =
                SourceFreeCompilationHost.consumerDriver
                    work
                    "release"
                    (CompilationHost.toolchainIdentity linker)
                    target
                    sources
                    (ContentHash.ofString "capsule-dispatch-reuse")
                    (fun _ -> Ok(DriverImportProduct.consumer None None None imports))

            driver.Emitted(ExecutableShape, None, false) |> Helpers.get

        let freshCompilation = compile expected
        let reusedCompilation = compile current
        NativeSupport.assertObjects freshCompilation.Artifact.Objects reusedCompilation.Artifact.Objects

        Assert.Equal(
            Pipeline.verifiedFingerprint freshCompilation.Mir,
            Pipeline.verifiedFingerprint reusedCompilation.Mir
        )

        let concurrent =
            [| for _ in 1..4 -> System.Threading.Tasks.Task.Run(fun () -> prepare (Some memo)) |]
            |> System.Threading.Tasks.Task.WhenAll
            |> fun pending -> pending.GetAwaiter().GetResult()

        for dependencies, imports, queries in concurrent do
            Assert.Equal(1L, hits queries)
            Assert.Equal(wires expected, wires imports)

            Assert.Equal<string list list>(
                expectedDependencies |> List.map Service.dependencyLoadedSections,
                dependencies |> List.map Service.dependencyLoadedSections
            )

            Assert.NotSame(current.Compilation.GenericAuthorities.Head, imports.Compilation.GenericAuthorities.Head)

        // Overlay rejection precedes a warm wire lookup and typed preparation.
        let other =
            Target.admittedTargets |> List.find (fun other -> other.Triple <> target.Triple)

        let rejectedQueries = QueryExecutor(QueryLimits.defaults, measure = true)

        match
            SourceFreeCompilationHost.prepareConsumerImports
                (WorkerBudget.create 1 1)
                { SourceFreeCompilationHost.noImportReuse with
                    Wires = Some memo }
                System.Threading.CancellationToken.None
                rejectedQueries
                other
                (None, None, None)
                (selected currentDependencies)
        with
        | Error(DependencyFailure(WrongTarget message)) -> Assert.Contains("BKI501", message)
        | other -> failwithf "warm wires bypassed the current overlay: %A" other

        Assert.Equal(0L, hits rejectedQueries)

    // A hidden transitive function never masks a direct import of the same
    // name, whichever package name sorts last (CP4).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``hidden transitive names never mask direct imports``() =
        for hidden in [ "cpd-zeta"; "cpd-able" ] do
            let libraries =
                [ CapsuleChains.library
                      hidden
                      []
                      "module Hidden; export func Helper(): i32 { return 1; } export func Z[T](value: T): i32 { return Helper(); }"
                  CapsuleChains.library
                      "cpd-alpha"
                      [ hidden ]
                      "module Alpha; import Hidden.{Z}; export func G[T](value: T): i32 { return Z(value); }"
                  CapsuleChains.library "cpd-beta" [] "module Beta; export func Helper(): i32 { return 40; }" ]

            CapsuleChains.assertBothPaths
                libraries
                "module Main; import Alpha.{G}; import Beta.{Helper}; export func Main(): i32 { return Helper() + G(1) + 1; }"
                [ "cpd-alpha"; "cpd-beta" ]
                [ hidden, false; "cpd-alpha", true; "cpd-beta", true ]
            |> ignore

    // A source-free consumer that omits the bundle owning a generic its
    // dependency's capsule references is refused with the owner named (BKI244).
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source free consumers without the owner bundle are refused``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-okern"
                  []
                  "module Kern; export interface Sink { func Put(change self, value: i32); } export func Poke[W](change sink: W) requires W: Sink { W.Put(change sink, 5); }"
              CapsuleChains.library
                  "cpd-omem"
                  [ "cpd-okern" ]
                  "module Mem; import Kern.{Sink, Poke}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export func Render2[T](value: T): i32 { var b = Builder { Total: 0 }; Poke(change b); return b.Total; }" ]

        let consumer =
            "module Main; import Mem.{Render2}; export func Main(): i32 { return Render2(4) + 37; }"

        let root, output, built = CapsuleChains.build libraries consumer [ "cpd-omem" ] []
        built |> Helpers.get |> ignore
        CapsuleChains.deleteSources root libraries

        match CapsuleChains.sourceFree output [ "cpd-omem", true ] consumer with
        | Error failure -> Assert.Contains("BKI244", sprintf "%A" failure)
        | Ok _ -> failwith "a consumer without the owner bundle compiled"

        // A transitive bundle the consumer imports nothing from confers no names.
        match
            CapsuleChains.sourceFree
                output
                [ "cpd-okern", false; "cpd-omem", true ]
                "module Main; import Mem.{Render2, Builder}; export func Main(): i32 { var b = Builder { Total: 0 }; Poke(change b); return Render2(4) + 37 + b.Total; }"
        with
        | Error failure -> Assert.Contains("SEM373", sprintf "%A" failure)
        | Ok _ -> failwith "a source-free consumer named a transitive declaration"

    // A generic formats through a TextWriter private to its own package over
    // Std values; the consumer imports neither DisplayFormat nor the writer.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generics that format through a package private writer need no consumer imports``() =
        let libraries =
            [ CapsuleChains.library
                  "cpd-measure"
                  [ "Std.Kernel"; "Std.Memory" ]
                  "module Measure; import Std.Kernel.Format.{DisplayFormat, TextWriter}; enum Never2 { Unused } struct Counter { Bytes: usize; } conform Counter to TextWriter { type Error = Never2; func Write(change self, text: StringView) fails Never2 { self.Bytes = self.Bytes + text.ByteLength(); } } export func Measure[T](value: T): usize requires T: DisplayFormat { var counter = Counter { Bytes: 0 }; value.Display(change counter) catch { _ => panic, }; return counter.Bytes; }" ]

        let consumer =
            "module Main; import Std.Memory.Text.{String}; import Measure.{Measure}; func Run(in storage: Allocator): i32 fails AllocError { let owned = try String.ToOwned(\"forty\"); if Measure(owned) != 5 { return 2; } if Measure(37) != 2 { return 3; } if Measure(true) != 4 { return 4; } return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        CapsuleChains.assertBothPathsWith
            libraries
            consumer
            [ "cpd-measure"; "Std.Kernel"; "Std.Memory" ]
            [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
            [ "Buk.Std.Kernel", false; "Buk.Std.Memory", true; "cpd-measure", true ]
        |> ignore

    // Capsule ownership and private-conformance forgeries are refused when a
    // bundle is signed or loaded: a capsule definition or private conformance of
    // another package (BKI243), a private conformance retargeted to another
    // type, a private member that does not satisfy its slot, and a republished
    // generic of another package that names a native symbol.
    [<Fact; Trait("Category", "Projection")>]
    member _.``forged capsule ownership and private conformances are refused``() =
        let package = StableKey.create "cpd-forge" |> Helpers.get
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "module Forge; interface Marker { func Mark(self): i32; } export struct Cell { V: i32; } export struct Other { V: i32; } conform Cell to Marker { func Mark(self): i32 { return self.V; } } export func Wrong(value: i32, extra: i32): i32 { return value; } export func Map[T](value: T): i32 requires T: Marker { let o = Other { V: 1 }; return value.Mark() + o.V; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let preliminary =
            Service.projectPackageInterface package CompilationHost.projectionCohort builtins bound [] None None
            |> Helpers.get

        // Layouts are not under test; the overlay only has to cover the public ABI types.
        let input =
            { preliminary with
                Targets =
                    [ Projection.targetOverlay
                          (Target.admittedHost () |> Helpers.get).Triple
                          64
                          (Projection.publicAbiTypeKeys
                              preliminary.Declarations
                              preliminary.TypeApplications
                              preliminary.FixedArrays
                           |> Set.toList
                           |> List.map (fun key -> key, { Size = 4; Alignment = 4 })) ] }

        let root = Helpers.testArtifactRoot "cpd-forge"
        Directory.CreateDirectory root |> ignore

        let mapDeclaration =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Map")

        let mapCapsule =
            input.Generics
            |> List.find (fun capsule -> Some capsule.Hash = mapDeclaration.GenericCapsule)

        let key name =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = name)
            |> _.DeclarationKey

        let privateConformance = Assert.Single(mapCapsule.PrivateConformances)

        // Emits the input with Map's capsule replaced, then loads what was signed.
        let refused (label: string) (expected: string) (forge: GenericCapsule -> GenericCapsule) =
            let forged = Projection.rehashGenericCapsule (forge mapCapsule)
            let path = Path.Combine(root, label + ".bki")

            let outcome =
                Projection.emit
                    (CompilationHost.projectionSigner ())
                    path
                    { input with
                        Generics =
                            input.Generics
                            |> List.map (fun capsule -> if capsule.Hash = mapCapsule.Hash then forged else capsule)
                        Declarations =
                            input.Declarations
                            |> List.map (fun declaration ->
                                if declaration.DeclarationKey = mapDeclaration.DeclarationKey then
                                    { declaration with
                                        GenericCapsule = Some forged.Hash }
                                else
                                    declaration) }
                |> Result.bind (fun _ ->
                    CapsuleChains.verifyCopy path "cpd-forge"
                    |> Result.bind (fun bundle ->
                        Projection.loadGeneric forged.Hash CompilationHost.projectionCohort bundle
                        |> Result.map ignore))

            match outcome with
            | Error problem -> Assert.Contains(expected, sprintf "%A" problem)
            | Ok() -> failwith $"forged capsule admitted: {label}"

        let foreign = StableKey.create "cpd-other/Other/function/Fake" |> Helpers.get

        refused "foreign-definition" "BKI243" (fun capsule ->
            let copy =
                capsule.Definitions
                |> List.find (fun definition -> definition.DefinitionKey = capsule.DefinitionKey)

            { capsule with
                Definitions =
                    capsule.Definitions
                    @ [ { copy with
                            DefinitionKey = foreign
                            GenericParameters = []
                            UnsafeCallerObligation = true } ] })

        refused "foreign-private-conformance" "BKI243" (fun capsule ->
            { capsule with
                PrivateConformances =
                    [ { privateConformance with
                          ConformanceKey = StableKey.create "cpd-other/Other/conformance/fake" |> Helpers.get } ] })

        refused "retargeted-private-conformance" "BKI202" (fun capsule ->
            { capsule with
                PrivateConformances =
                    [ { privateConformance with
                          TargetTypeKey = key "Other" } ] })

        refused "unsatisfying-private-member" "BKI202" (fun capsule ->
            { capsule with
                PrivateConformances =
                    [ { privateConformance with
                          MemberBindings =
                              privateConformance.MemberBindings
                              |> List.map (fun binding -> { binding with Target = key "Wrong" }) } ] })

        // A republished generic of another package names neither a capsule nor a symbol.
        let foreignGeneric =
            { mapDeclaration with
                DeclarationKey = StableKey.create "cpd-other/Other/function/Map" |> Helpers.get
                ModuleKey = StableKey.create "cpd-other/Other" |> Helpers.get
                GenericCapsule = None
                CodeSymbol = Some "cpd_other_Map" }

        match
            Projection.emit
                (CompilationHost.projectionSigner ())
                (Path.Combine(root, "foreign-generic-symbol.bki"))
                { input with
                    Declarations = input.Declarations @ [ foreignGeneric ] }
        with
        | Error problem -> Assert.Contains("BKI243", sprintf "%A" problem)
        | Ok _ -> failwith "a republished foreign generic with a native symbol was signed"

    // GENERIC-CALLABLE-RESULT-001 (H-10) from a library: the application of an imported
    // template whose result is its type parameter keeps the borrow its callable's result
    // carries, on the source path and against the published bundle alone.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a library generic callable result keeps its borrow on both paths``() =
        let library =
            CapsuleChains.library
                "gcr-lib"
                []
                "module Lib; export func Apply[T](f: func(s: T): T, s: T): T { return f(s); }"

        let consumer (between: string) =
            "module Main; import Lib.{Apply}; func Id(s: Span[u8]): Span[u8] { return s; } export func Main(): i32 { var a: [u8; 4] = [42; 4]; let v = Apply(Id, a.AsSpan()); "
            + between
            + "return i32.Truncate(v.Count()) + 38; }"

        let _, output =
            CapsuleChains.assertBothPaths [ library ] (consumer "") [ "gcr-lib" ] [ "gcr-lib", true ]

        let conflicting = consumer "a[0] = 7; "

        let refused (built: Result<_, _>) =
            match built with
            | Ok _ -> failwith "a write to a source the generic callable result borrows was admitted"
            | Error failure -> Assert.Contains("SEM202", sprintf "%A" failure)

        let _, _, built = CapsuleChains.build [ library ] conflicting [ "gcr-lib" ] []
        refused built
        refused (CapsuleChains.sourceFree output [ "gcr-lib", true ] conflicting)

    // BA1/RR45 source-free: a closure capture loan flows through an imported borrowing
    // identity or projection (`IdS(r)`, `IdH(mk())`, `GetS(r)` from a published bundle)
    // exactly as through local ones. Each write while the result is live is SEM202; the
    // same shapes with the write after the last use build and run.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``imported borrowing identities keep closure capture loans source-free``() =
        let library =
            CapsuleChains.library
                "bp-cfwd"
                []
                "module Cfwd; export struct H { S: Span[u8]; } export func IdS(s: Span[u8]): Span[u8] { return s; } export func IdH(h: H): H { return h; } export func GetS(h: H): Span[u8] { return h.S; }"

        let program (body: string) =
            "module Main; import Std.Kernel.{Option}; import Cfwd.{GetS, H, IdH, IdS}; struct B { Bytes: [u8; 4]; } func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; } func ActWrite(change x: B): i32 { x.Bytes[0] = 7; return 0; } export func Main(): i32 { var b = B { Bytes: [42; 4] }; var extra: i32 = 0; "
            + body
            + " }"

        let shapes =
            [ "let mk: scoped func(): Span[u8] = || b.Bytes.AsSpan(); let r = mk(); let v = IdS(r);", "ReadS(v)"
              "let mk: scoped func(): H = || H { S: b.Bytes.AsSpan() }; let v = IdH(mk());", "ReadS(v.S)"
              "let mk: scoped func(): H = || H { S: b.Bytes.AsSpan() }; let r = mk(); let v = GetS(r);", "ReadS(v)" ]

        let valid (setup: string, read: string) =
            program $"{setup} let item: u8 = {read}; extra = extra + ActWrite(change b); return i32.From(item) + extra;"

        let invalid (setup: string, read: string) =
            program $"{setup} extra = extra + ActWrite(change b); let item: u8 = {read}; return i32.From(item) + extra;"

        let root, output, built =
            CapsuleChains.build [ library ] (valid shapes.Head) [ "bp-cfwd"; "Std.Kernel" ] [ "Buk.Std.Kernel" ]

        Assert.Equal(42, Helpers.run (built |> Helpers.get).ExecutablePath)

        try
            let bundles = [ "Buk.Std.Kernel", true; "bp-cfwd", true ]

            for shape in shapes do
                match CapsuleChains.sourceFree output bundles (valid shape) with
                | Ok compiled -> Assert.NotEmpty(NativeObjects.entries compiled.Artifact.Objects)
                | Error failure -> failwithf "valid source-free capture shape failed: %A" failure

                match CapsuleChains.sourceFree output bundles (invalid shape) with
                | Error(ConsumerDiagnostics diagnostics) ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
                | other -> failwithf "an imported identity lost a closure capture loan: %A" other
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    // RECURSIVE-STORAGE-001 evidence item 4 (RS6, GR1): mutually recursive templates that grow
    // their arguments through each other (P10: A[T] holds B[Holder[T]], which holds A[T]) are
    // refused (SEM080) and the check ends, through Box and inline, as templates only and
    // instantiated at i32. Before RS6 every form hung the compiler, the template-only Box form
    // too. Each shape runs in a child compiler killed after 60 s, so a regression to unbounded
    // expansion fails here instead of hanging the test host.
    [<Theory;
      Trait("Category", "Query");
      InlineData("box-template-only");
      InlineData("box-instantiated");
      InlineData("inline-template-only");
      InlineData("inline-instantiated")>]
    member _.``growing recursive applications are refused in bounded time``(shape: string) =
        let declarations =
            match shape with
            | "box-template-only" ->
                "struct Holder[T] { V: T; } struct A[T] { Value: T; Next: Option[Box[B[Holder[T]]]]; } struct B[T] { Value: T; Next: Option[Box[A[T]]]; }"
            | "box-instantiated" ->
                "struct Holder[T] { V: T; } struct A[T] { Value: T; Next: Option[Box[B[Holder[T]]]]; } struct B[T] { Value: T; Next: Option[Box[A[T]]]; } func Use(a: A[i32]): i32 { return a.Value; }"
            | "inline-template-only" ->
                "struct Holder[T] { V: T; } struct A[T] { Value: T; Next: B[Holder[T]]; } struct B[T] { Value: T; Next: Option[A[T]]; }"
            | "inline-instantiated" ->
                "struct Holder[T] { V: T; } struct A[T] { Value: T; Next: B[Holder[T]]; } struct B[T] { Value: T; Next: Option[A[T]]; } func Use(a: A[i32]): i32 { return a.Value; }"
            | other -> failwithf "unknown growth shape %s" other

        let root =
            Helpers.tempKernelSourcePackage $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"

        let manifest = Path.Combine(root, "buk.toml")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        Assert.Contains("\"SEM080\"", CapsuleChains.boundedCompiler shape [ "facts"; "check"; manifest ])

    // The source-free form: a consumer's own template grows through a template it imports
    // from a library. `bukc build` compiles the library from source and the consumer only
    // against the library's published interface (the source-free import reconstruction), in a
    // child process killed after 60 s, so unbounded expansion during reconstruction or
    // consumer binding fails here instead of hanging the test host.
    [<Fact; Trait("Category", "Projection")>]
    member _.``a consumer growing through imported templates is refused source-free in bounded time``() =
        let consumer =
            "module Main; import Wraplib.{Wrap}; struct Grow[T] { Value: i32; Next: Wrap[Grow[Box[T]]]; } export func Main(): i32 { return 42; }"

        let app = Helpers.tempKernelSourcePackage consumer

        let root = Directory.GetParent(app).FullName
        let model = Path.Combine(root, "Wraplib")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        let modelSource = Path.Combine(model, "src", "wraplib.buk")

        File.WriteAllText(
            modelSource,
            "module Wraplib; export struct Wrap[T] { Inner: Option[Box[T]]; } export struct Pair[T] { Left: T; Right: i32; }"
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"wraplib\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(app, "buk.toml")
        File.AppendAllText(manifest, "wraplib = { path = \"../Wraplib\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let report =
            CapsuleChains.boundedCompiler
                "source-free consumer"
                [ "build"
                  manifest
                  "--out"
                  Path.Combine(root, "out")
                  "--diagnostics"
                  "json" ]

        Assert.Contains("SEM080", report)

    // FALLIBLE-JOIN-DISPOSITION-001: a library's published fallible Take dispositions are the ones
    // that happen, and a consumer reads them from the bundle alone. The twins publish Committed on
    // every path and Returned for an aggregate failure payload; the library whose second
    // path stores the owner into a local aggregate publishes nothing, because it is refused (SEM174)
    // instead of publishing Committed(Eat) for a path where Eat never ran.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``published fallible Take dispositions reach a source-free consumer exactly``() =
        let prefix =
            "module Join; export enum A { X } export struct Holder { L: List[i32]; } export struct Rejected { L: List[i32]; } "
            + "func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } func Eat(take l: List[i32]) { return; } "

        let library =
            CapsuleChains.library
                "fjd-lib"
                []
                (prefix
                 + "export func Commit(v: i32, take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } Eat(take l); return try FA(v); } "
                 + "export func Reject(v: i32, take l: List[i32]): i32 fails Rejected { if v == 0 { fail Rejected { L: take l }; } fail Rejected { L: take l }; }")

        let consumer =
            "module Main; import Join.{A, Commit, Rejected, Reject}; "
            + "func Make(in storage: Allocator): List[i32] { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); return xs; } "
            + "export func Main(in storage: Allocator): i32 { let a = Commit(1, Make()) catch { _ => 20, }; "
            + "let b = Reject(1, Make()) catch { rejected: Rejected => 22, }; return a + b; }"

        let _, output =
            CapsuleChains.assertBothPaths [ library ] consumer [ "fjd-lib" ] [ "fjd-lib", true ]

        let bundle = CapsuleChains.load output "fjd-lib" |> Helpers.get

        let published name =
            Projection.declarations bundle
            |> List.find (fun declaration -> declaration.Name = name)
            |> _.Shape
            |> function
                | FunctionDeclaration contract -> contract.TakeFailureDispositions
                | _ -> failwith $"expected a function contract: {name}"

        let shapes name =
            published name
            |> List.map (fun (index, values) ->
                index,
                values
                |> List.map (function
                    | ReturnedContract -> "Returned"
                    | CommittedContract _ -> "Committed"
                    | other -> sprintf "%A" other)
                |> List.sort)

        Assert.Equal<(int * string list) list>([ 1, [ "Committed" ] ], shapes "Commit")
        Assert.Equal<(int * string list) list>([ 1, [ "Returned" ] ], shapes "Reject")

        let stored =
            CapsuleChains.library
                "fjd-stored"
                []
                (prefix
                 + "export func Save(v: i32, take l: List[i32]): i32 fails A { if v == 0 { Eat(take l); return try FA(v); } let held = Holder { L: take l }; return try FA(v); }")

        let _, _, built =
            CapsuleChains.build
                [ stored ]
                "module Main; import Join.{Save}; export func Main(): i32 { return 42; }"
                [ "fjd-stored" ]
                []

        match built with
        | Ok _ -> failwith "a library published a disposition for a path that stores the owner into a local"
        | Error failure -> Assert.Contains("SEM174", sprintf "%A" failure)

    // BORROW-CLOSEOUT-002 C9 (census row diagnostic/sf-default-body-application-unlocated): an
    // imported interface default body applied for the consumer's conformance through a concrete
    // call breaks its stated result relation (SEM358). Source-free, the body has no source of its
    // own, so the rejection is located at the consumer call that applies it and its note names
    // the body (before: unlocated, "bukc does not yet report the exact spans for this rule").
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Projection")>]
    member _.``a source-free default body application that breaks its stated relation is located at the consumer call``
        ()
        =
        let library =
            CapsuleChains.library
                "sfd-lib"
                []
                "module Lib; export interface Src { relation R = .Independent; func Get(change self): Span[i32] [applies(Self.R, result, self)]; func Again(change self, other: Span[i32]): Span[i32] [relation result = .SharedFrom(other)] { return self.Get(); } }"

        let root, output, built =
            CapsuleChains.build
                [ library ]
                "module Main; import Lib.{Src}; export func Main(): i32 { return 42; }"
                [ "sfd-lib" ]
                []

        Assert.Equal(42, Helpers.run (built |> Helpers.get).ExecutablePath)
        CapsuleChains.deleteSources root [ library ]

        let consumer =
            "module Main;\nimport Lib.{Src};\nstruct H { A: [i32; 3]; }\nconform H to Src { relation R = .Forwarded; func Get(change self): Span[i32] { return self.A.AsSpan(); } }\nexport func Main(): i32\n{\n    var h = H { A: [1, 2, 3] };\n    let b = [7, 8];\n    let s = h.Again(b.AsSpan());\n    return s[0];\n}\n"

        match CapsuleChains.sourceFree output [ "sfd-lib", true ] consumer with
        | Error(ConsumerDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics |> Seq.find (fun diagnostic -> diagnostic.Id = "SEM358")

            let range = diagnostic.Range |> Option.get
            let call = consumer.IndexOf("h.Again(b.AsSpan())", StringComparison.Ordinal)
            Assert.True(range.Start <= call + 2 && call < range.Start + range.Length, sprintf "%A" diagnostic)
            Assert.Contains(diagnostic.Notes, fun note -> note.StartsWith("the operation is in the body of '"))
            Assert.DoesNotContain("bukc does not yet report the exact spans for this rule", diagnostic.Notes)
        | other -> failwithf "a source-free default body application that breaks its relation was not SEM358: %A" other
