// What this file is:
// Native-domain tests for dispatch inside imported generics. `CapsuleDispatchTests` is one xUnit collection.
// What it does:
// Builds package chains whose generic bodies dispatch on types the consumer never imports, runs them, then
// deletes every source and compiles the same consumer against the published bundles only.
// Why and how:
// Instantiation resolves through the capsule's owner (decisions CP1 and CP2), so each shape must pass on the
// source path and the source-free path with the same imports.
namespace Buk.Tests

open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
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

    // Compiles the consumer against the named published bundles, each with only the names the
    // consumer imports from it.
    let sourceFree output (bundles: (string * string list) list) (consumer: string) =
        Service.compilePublishedSourceFree
            (Target.admittedHost () |> Helpers.get)
            (SourceFileId.create 1)
            (Encoding.UTF8.GetBytes consumer)
            [ for package, names in bundles ->
                  StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names ]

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
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)
        root, output

    let assertBothPaths libraries consumer consumerDependencies bundles =
        assertBothPathsWith libraries consumer consumerDependencies [] bundles

[<Trait("Slice", "native")>]
type CapsuleDispatchTests() =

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

        CapsuleChains.assertBothPaths libraries consumer [ "cpd-mem" ] [ "cpd-kern", []; "cpd-mem", [ "Render2" ] ]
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
            [ "cpd-shape", [ "One" ]; "cpd-mid", [ "Render"; "Sum"; "Text" ] ]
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

        CapsuleChains.assertBothPaths libraries consumer [ "cpd-helper" ] [ "cpd-helper", [ "Entry" ] ]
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

            CapsuleChains.assertBothPaths libraries consumer [ name ] [ name, [ "G" ] ]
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
            [ "cpd-dshape", []; "cpd-dmid", [ "Run" ] ]
        |> ignore

        // The same default inherited by the consumer's own type.
        let direct =
            "module Main; import Shape.{Score}; struct Item { B: i32; } conform Item to Score { func Base(self): i32 { return self.B; } } export func Main(): i32 { let i = Item { B: 27 }; return i.Total(); }"

        CapsuleChains.assertBothPaths
            [ CapsuleChains.library "cpd-dshape" [] producer ]
            direct
            [ "cpd-dshape" ]
            [ "cpd-dshape", [ "Score" ] ]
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
                  "module CfLib; import Std.Kernel.{DisplayFormat, TextWriter}; export struct Name { Value: i32; } conform Name to DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter { W.Write(change writer, \"name\"); } }" ]

        let consumer =
            "module Main; import CfLib.{Name}; export func Main(): i32 { let n = Name { Value: 1 }; return 41 + n.Value; }"

        CapsuleChains.assertBothPathsWith
            libraries
            consumer
            [ "cpd-cflib"; "Std.Kernel" ]
            [ "Buk.Std.Kernel" ]
            [ "Buk.Std.Kernel", []; "cpd-cflib", [ "Name" ] ]
        |> ignore
