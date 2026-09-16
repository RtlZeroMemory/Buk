// What this file is:
// Shared test attributes, package fixtures and host-process helpers for Buk.Tests.
// What it does:
// Owns hostile/primitive evidence attributes, slice traits, immutable Std snapshot
// cache and unique worktree-local artifact roots used by domain suites.
// Why and how:
// Tests share admission helpers without sharing writable directories; Std sources
// are read once because they are immutable repository files, then copied into a
// fresh package tree per test so parallel runs cannot overwrite each other.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.RegularExpressions
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

[<AttributeUsage(AttributeTargets.Method, AllowMultiple = true)>]
type HostileTestIdAttribute(id: string) =
    inherit Attribute()
    member _.Id = id

[<AttributeUsage(AttributeTargets.Method, AllowMultiple = true)>]
type PrimitiveEvidenceAttribute(familyId: string, dimension: string, testId: string, identity: string) =
    inherit Attribute()
    member _.FamilyId = familyId
    member _.Dimension = dimension
    member _.TestId = testId
    member _.Identity = identity

[<AttributeUsage(AttributeTargets.Method, AllowMultiple = true)>]
type PrimitiveFamilyEvidenceAttribute(familyId: string, dimension: string, testId: string) =
    inherit Attribute()
    member _.FamilyId = familyId
    member _.Dimension = dimension
    member _.TestId = testId

module internal Helpers =
    let get =
        function
        | Ok value -> value
        | Error problem -> failwithf "expected success, got %A" problem

    let syncAuthorityPackages =
        [ "Buk.Std.Kernel"
          "Buk.Std.Sync"
          "Buk.Std.Sys.Sync.Mutex"
          "Buk.Std.Sys.Sync.RwLock"
          "Buk.Std.Sys.Threading" ]

    let runtimeAuthorityPackages =
        [ yield! syncAuthorityPackages
          "Buk.Std.Runtime"
          "Buk.Std.Sys.Scheduling"
          "Buk.Std.Sys.Time" ]

    let platformAuthorityPackages =
        [ "Buk.Std.Kernel"
          "Buk.Std.Sys.Arguments"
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

    let canonicalStdAuthority package =
        [ yield! AuthenticatedTypeIdentity.all |> List.map AuthenticatedTypeIdentity.stableKey
          yield!
              AuthenticatedProtocolIdentity.all
              |> List.map AuthenticatedProtocolIdentity.stableKey
          yield!
              BuiltinProtocolIdentity.all
              |> List.map (fst >> BuiltinProtocolIdentity.stableKey) ]
        |> Set.ofList
        |> fun semantics -> Ffi.grantCanonicalStd true package semantics "test canonical authority"

    let i32 context = (SemanticContext.builtins context).I32
    let builtins context = SemanticContext.builtins context

    let bind text =
        let context = semanticContext ()

        parse text
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (builtins context))

    let bindKernelFixture context (text: string) =
        text.Replace("module Main;", "module Std.Kernel;")
        |> parse
        |> Binding.bindPackageModule "Buk.Std.Kernel" None None (canonicalStdAuthority "Buk.Std.Kernel") context
        |> Result.map (fun module' -> { module' with Name = "Main" })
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

    let codegenReadyPackageSource packageName text =
        let context = semanticContext ()

        parse text
        |> Binding.bindPackageModule packageName None None None context
        |> Result.map (fun module' -> { module' with Name = "Main" })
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

    let codegenReadyKernelFixture text =
        let context = semanticContext ()

        bindKernelFixture context text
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

    let testArtifactRoot (name: string) =
        let repository = repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, ".buk", "test-artifacts", name + "-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        root

    let private stdPackageSources =
        lazy
            let repository = repositoryRoot AppContext.BaseDirectory

            {| KernelToml = File.ReadAllText(Path.Combine(repository, "lib", "Std.Kernel", "buk.toml"))
               KernelSource = File.ReadAllText(Path.Combine(repository, "lib", "Std.Kernel", "src", "kernel.buk"))
               MemoryToml = File.ReadAllText(Path.Combine(repository, "lib", "Std.Memory", "buk.toml"))
               MemorySource = File.ReadAllText(Path.Combine(repository, "lib", "Std.Memory", "src", "memory.buk")) |}

    let tempPackage value =
        let source = $"module Main; export func Main(): i32 {{ return {value}; }}"

        let root = testArtifactRoot "pkg"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
        root

    let tempNamedSourcePackage packageName (source: string) =
        let root = testArtifactRoot "named-pkg"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{packageName}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        root

    let tempSourcePackage source = tempNamedSourcePackage "test" source

    let tempKernelSourcePackage (source: string) =
        let root = testArtifactRoot "kernel-pkg"

        let app = Path.Combine(root, "App")
        let kernel = Path.Combine(root, "Std.Kernel")
        let memory = Path.Combine(root, "Std.Memory")
        let includeMemory = source.Contains("BoundsError")
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(kernel, "src")) |> ignore

        let packages = stdPackageSources.Value
        File.WriteAllText(Path.Combine(kernel, "buk.toml"), packages.KernelToml)
        File.WriteAllText(Path.Combine(kernel, "src", "kernel.buk"), packages.KernelSource)

        if includeMemory then
            Directory.CreateDirectory(Path.Combine(memory, "src")) |> ignore
            File.WriteAllText(Path.Combine(memory, "buk.toml"), packages.MemoryToml)
            File.WriteAllText(Path.Combine(memory, "src", "memory.buk"), packages.MemorySource)

        let declarations =
            [ @"\s*union\s+Option\[T\]\s*\{\s*None\s*,\s*Some\(T\)\s*\}"
              @"\s*union\s+Result\[T\s*,\s*E\]\s*\{\s*Ok\(T\)\s*,\s*Err\(E\)\s*\}"
              @"\s*union\s+Never\s*\{\s*\}"
              @"\s*enum\s+CapacityError\s*\{\s*Full\s*\}"
              @"\s*enum\s+DisjointIndexError\s*\{\s*OutOfBounds\s*,\s*Duplicate\s*\}"
              @"\s*enum\s+BoundsError\s*\{\s*OutOfBounds\s*\}"
              @"\s*struct\s+Rejected\[T\s*,\s*E\]\s*\{\s*Value:\s*T;\s*Error:\s*E;\s*\}" ]

        let source =
            declarations
            |> List.fold (fun current pattern -> Regex.Replace(current, pattern, " ")) source
            |> fun current ->
                current.Replace(
                    "module Main;",
                    if includeMemory then
                        "module Main; import Std.Kernel.{CapacityError, DisjointIndexError, Never, Option, Rejected, Result}; import Std.Memory.{BoundsError};"
                    else
                        "module Main; import Std.Kernel.{CapacityError, DisjointIndexError, Never, Option, Rejected, Result};"
                )

        File.WriteAllText(
            Path.Combine(app, "buk.toml"),
            "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
            + if includeMemory then
                  "memory = { path = \"../Std.Memory\" }\n"
              else
                  ""
        )

        File.WriteAllText(Path.Combine(app, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority
            (Path.Combine(app, "buk.toml"))
            ([ "Buk.Std.Kernel" ] @ if includeMemory then [ "Buk.Std.Memory" ] else [])
        |> get
        |> ignore

        app

    let tempManifest (text: string) =
        let root = testArtifactRoot "manifest"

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

    let nativeCCompiler () =
        executableOnPath (if OperatingSystem.IsWindows() then "clang.exe" else "clang")

    let nativeLinker () =
        executableOnPath (
            if OperatingSystem.IsWindows() then
                "lld-link.exe"
            else
                "clang"
        )

    let nativeCCompileArguments source output =
        [ if OperatingSystem.IsWindows() then
              yield "--target=x86_64-pc-windows-msvc"
          yield "-c"
          yield source
          yield "-o"
          yield output ]
