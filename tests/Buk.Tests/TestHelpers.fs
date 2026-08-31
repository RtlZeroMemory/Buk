namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

module internal Helpers =
    let get =
        function
        | Ok value -> value
        | Error problem -> failwithf "expected success, got %A" problem

    let syncAuthorityPackages =
        [ "Buk.Std.Sync"
          "Buk.Std.Sys.Sync.Mutex"
          "Buk.Std.Sys.Sync.RwLock"
          "Buk.Std.Sys.Threading" ]

    let runtimeAuthorityPackages =
        [ yield! syncAuthorityPackages
          "Buk.Std.Runtime"
          "Buk.Std.Sys.Scheduling"
          "Buk.Std.Sys.Time" ]

    let platformAuthorityPackages =
        [ "Buk.Std.Sys.Arguments"
          "Buk.Std.Sys.Console"
          "Buk.Std.Sys.Environment"
          "Buk.Std.Sys.Files"
          "Buk.Std.Sys.Process"
          "Buk.Std.Sys.Time" ]

    let threadAuthorityPackages = "Buk.Std.Thread" :: runtimeAuthorityPackages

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
