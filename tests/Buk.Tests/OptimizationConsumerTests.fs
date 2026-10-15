// What this file is:
// Opt-in LLVM optimization consumer tests. `OptimizationConsumerTests` is one xUnit collection in the optimization domain.
// What it does:
// Builds representative range, collection and file consumers under every candidate profile and
// checks that each profile's executable returns the same expected exit code.
// Why and how:
// This slow profile matrix runs as its own collection so it overlaps the remaining OptimizationTests;
// it iterates OptimizationProfiles.candidates and reuses the existing backend and native helpers.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text.Json
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "optimization")>]
type OptimizationConsumerTests() =

    [<Fact; Trait("Category", "Native"); Trait("Category", "StdCore")>]
    member _.``O2 preserves representative range collection and file consumers``() =
        let assertProfiles (root: string) (manifest: string) (expected: int) (run: Buk.Compiler.BuildArtifact -> int) =
            let exits =
                OptimizationProfiles.candidates
                |> List.map (fun profile ->
                    let artifact =
                        Service.buildInspectedWithOptimization profile manifest (Path.Combine(root, profile))
                        |> Helpers.get

                    let exitCode = run artifact
                    Assert.Equal(expected, exitCode)
                    exitCode)

            Assert.Equal(exits.Head, exits.Tail.Head)

        let rangeRoot =
            Helpers.tempKernelSourcePackage
                "module Main; import Std.Kernel.{Range, RangeIter}; func Run(): i32 { var total: i32 = 0; for value in 0..5 { total = total + value; } return total; } export func Main(): i32 { return Run(); }"

        assertProfiles rangeRoot (Path.Combine(rangeRoot, "buk.toml")) 10 (fun artifact ->
            Helpers.run artifact.ExecutablePath)

        let collectionRoot =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[i32].Create(2); values.AddReserved(20); values.AddReserved(22); var total = 0; for value in take values { total = total + value; } return total; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        assertProfiles collectionRoot (Path.Combine(collectionRoot, "buk.toml")) 42 (fun artifact ->
            Helpers.run artifact.ExecutablePath)

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let fileRoot = Helpers.testArtifactRoot "optimization-file"
        Directory.CreateDirectory(Path.Combine(fileRoot, "src")) |> ignore
        File.WriteAllBytes(Path.Combine(fileRoot, "optimization.bin"), [| 42uy |])

        File.WriteAllText(
            Path.Combine(fileRoot, "src", "main.buk"),
            "module Main; import Std.Kernel.{From}; import Std.Platform.{File, FileError, Path, PathFromTextError, PathView}; union AppError { Path(PathFromTextError), File(FileError) } conform AppError to From[PathFromTextError] { func From(take value: PathFromTextError): AppError { return AppError.Path(value); } } conform AppError to From[FileError] { func From(take value: FileError): AppError { return AppError.File(value); } } func Borrow(path: Path): PathView [noalloc] { return path.AsView(); } func Run(in storage: Allocator): i32 fails AppError { let path = try Path.FromText(\"optimization.bin\"); use file = try File.OpenRead(Borrow(path)); var bytes: [u8; 128] = [0; 128]; var buffer = bytes.AsMutableSpan(); if try file.Read(change buffer) != 1 { return 0; } if bytes[0] != 42 or bytes[127] != 0 { return 0; } return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
        )

        let kernel =
            Path.GetRelativePath(fileRoot, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        let platform =
            Path.GetRelativePath(fileRoot, Path.Combine(repository, "lib", "Std.Platform")).Replace('\\', '/')

        let fileManifest = Path.Combine(fileRoot, "buk.toml")

        File.WriteAllText(
            fileManifest,
            $"[package]\nname = \"optimization-file\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\" }}\nplatform = {{ path = \"{platform}\" }}\n[native.system.targets.\"{Helpers.target.Triple}\"]\norder = [{{ input = \"ucrt\" }}]\n[native.system.targets.\"{Helpers.target.Triple}\".inputs.ucrt]\nkind = \"system-library\"\nname = \"ucrt.lib\"\n"
        )

        Service.grantResolvedAuthority fileManifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let runFile (artifact: Buk.Compiler.BuildArtifact) =
            if artifact.CodegenIdentity.Contains("o2|", StringComparison.Ordinal) then
                Assert.Contains("llvm.memset", (artifact.LlvmText.Value |> Helpers.get))
                File.WriteAllText(Path.Combine(fileRoot, "o2.ll"), (artifact.LlvmText.Value |> Helpers.get))

            use child =
                Process.Start(
                    ProcessStartInfo(artifact.ExecutablePath, UseShellExecute = false, WorkingDirectory = fileRoot)
                )

            child.WaitForExit()
            child.ExitCode

        assertProfiles fileRoot fileManifest 42 runFile
