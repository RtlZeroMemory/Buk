// What this file is:
// Concrete execution selection and redundant-await contract tests.
// What it does:
// Exercises selected generic/interface calls through independent HIR checking,
// keeps open protocols honest and checks the source-authenticated removal fix.
// Why and how:
// The public Selectable slot remains stable while a Direct implementation makes
// its concrete caller Direct; the unresolved template still selects await.
namespace Buk.Tests

open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics")>]
type ExecutionErgonomicsTests() =
    let declarations =
        "module Main; interface Reader { func Read(self): i32 suspends; } struct Counter { Value: i32; } conform Counter to Reader { func Read(self): i32 { return self.Value; } } func Run[R](reader: R): i32 requires R: Reader { return try await R.Read(reader); } "

    [<Fact>]
    member _.``concrete Direct generic and interface calls need no await``() =
        let source =
            declarations
            + "export func Main(): i32 { let reader = Counter { Value: 42 }; return Run(reader); }"

        let program = Helpers.bind source |> Helpers.get

        let main =
            program.Module.Functions |> List.find (fun function' -> function'.Name = "Main")

        let run =
            program.Module.FunctionTemplates
            |> List.find (fun template -> template.Function.Name = "Run")

        Assert.Equal(Direct, main.ActualExecution)
        Assert.Equal(Selectable, run.Function.PublishedExecution)
        let context = Helpers.semanticContext ()

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``unresolved protocol call still requires await and names the member``() =
        match
            Helpers.bind
                "module Main; interface Reader { func Read(self): i32 suspends; } func Run[R](reader: R): i32 requires R: Reader { return R.Read(reader); } export func Main(): i32 { return 42; }"
        with
        | Error problems ->
            Assert.Contains(
                problems,
                fun problem ->
                    problem.Id = "SEM230"
                    && problem.Message.Contains("Read")
                    && problem.Message.Contains("may suspend")
            )
        | Ok _ -> failwith "unresolved suspension was admitted"

    [<Fact>]
    member _.``redundant await is a warning whose fix preserves trivia and behavior``() =
        let source =
            "module Main; func Read(): i32 { return 42; } export func Main(): i32 { return await /* keep */ Read(); }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let warning =
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "CAN021")
            |> Assert.Single

        Assert.Equal("warning", warning.Severity)

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN021") |> Assert.Single

        Assert.Equal("await".Length, fix.Range.Length)

        let repaired =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        Assert.Contains("/* keep */ Read()", repaired)
        Helpers.bind repaired |> Helpers.get |> ignore

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-deleted generic execution selects a consumer Direct conformance``() =
        let source =
            "module Main; import Readers.{Reader, Run}; struct Counter { Value: i32; } conform Counter to Reader { func Read(self): i32 { return self.Value; } } export func Main(): i32 { let reader = Counter { Value: 42 }; return Run(reader); }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "readers")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "readers.buk")

        File.WriteAllText(
            librarySource,
            "module Readers; export interface Reader { func Read(self): i32 suspends; } export func Run[R](reader: R): i32 requires R: Reader { return try await R.Read(reader); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"execution-readers\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nreaders = { path = \"readers\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "execution-readers" |> Helpers.get,
                  Path.Combine(output, "execution-readers.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a published suspends ceiling pins await across the package boundary``() =
        // Read deliberately publishes a Selectable ceiling over a Direct body,
        // so a later body edit within the ceiling cannot break consumers. The
        // same deliberate ceiling inside the consumer's own package elides by
        // the selected actual execution.
        let consumer awaited =
            "module Main; import Readers.{Read, Forward}; func Local(): i32 suspends { return 21; } export func Main(): i32 { return "
            + (if awaited then "(await Read())" else "Read()")
            + " + Local() + "
            + (if awaited then
                   "(await Forward[i32]())"
               else
                   "Forward[i32]()")
            + " - 42; }"

        let source = consumer true
        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "readers")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "readers.buk")

        File.WriteAllText(
            librarySource,
            "module Readers; export func Read(): i32 suspends { return 21; } export func Forward[T](): i32 suspends { return 1; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"execution-ceilings\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nreaders = { path = \"readers\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(1, Helpers.run artifact.ExecutablePath)

        let report = Service.semanticReport "check" manifest |> Helpers.get
        Assert.DoesNotContain(report.Diagnostics, fun diagnostic -> diagnostic.Id = "CAN021")

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), consumer false)

        match Service.semanticReport "check" manifest with
        | Ok report ->
            let missing =
                report.Diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM230")

            Assert.Equal(2, missing.Length)

            Assert.All(
                missing,
                fun diagnostic -> Assert.Contains("published Selectable execution ceiling", diagnostic.Message)
            )
        | Error failure -> failwithf "unexpected source ceiling failure: %A" failure

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        let host = Target.admittedHost () |> Helpers.get

        let published =
            [ StableKey.create "execution-ceilings" |> Helpers.get, Path.Combine(output, "execution-ceilings.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) published
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(1, Helpers.run executable)

        match
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 2)
                (Encoding.UTF8.GetBytes(consumer false))
                published
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Equal(
                2,
                diagnostics
                |> List.filter (fun diagnostic -> diagnostic.Id = "SEM230")
                |> List.length
            )
        | Error failure -> failwithf "unexpected source-free ceiling failure: %A" failure
        | Ok _ -> failwith "a source-free consumer elided await under a published ceiling"
