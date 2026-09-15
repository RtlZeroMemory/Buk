// What this file is:
// NativeSupport owns published-consumer linking and Windows native probe compilation.
// What it does:
// Links a Buk object with extra native objects and compiles clang/llvm-lib probes.
// Why and how:
// Native execution tests share this host-side machinery; keeping it out of any one
// test class lets those classes run as separate xUnit collections without copying
// linker argument construction into each domain file.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Xunit

module internal NativeSupport =
    let linkPublishedConsumer (artifact: BuildArtifact) (objectBytes: byte array) additionalObjects directory =
        Directory.CreateDirectory directory |> ignore
        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(directory, "consumer" + extension)
        File.WriteAllBytes(objectPath, objectBytes)

        let dependencyObjects =
            Directory.GetFiles(Path.GetDirectoryName artifact.ObjectPath, "*" + extension)
            |> Array.filter (fun path -> Path.GetFullPath path <> Path.GetFullPath artifact.ObjectPath)
            |> Array.toList

        Assert.True(File.Exists artifact.ObjectPath)
        Assert.NotEmpty dependencyObjects
        let executable = Path.Combine(directory, "consumer.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                (Target.admittedHost () |> Helpers.get)
                (Helpers.nativeLinker ())
                (objectPath :: dependencyObjects @ additionalObjects)
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        let start =
            ProcessStartInfo(
                plan.LinkerPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        plan.Arguments |> List.iter start.ArgumentList.Add
        use link = Process.Start start
        let output = link.StandardOutput.ReadToEnd()
        let error = link.StandardError.ReadToEnd()
        link.WaitForExit()
        Assert.True(link.ExitCode = 0, output + error)
        executable

    let compileWindowsProbe triple directory (native: string) =
        let nativePath = Path.Combine(directory, "probe.c")
        let nativeObject = Path.Combine(directory, "probe.obj")
        File.WriteAllText(nativePath, native)

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath "clang.exe",
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"--target={triple}"; "-c"; nativePath; "-o"; nativeObject ]
        |> List.iter start.ArgumentList.Add

        use compiler = Process.Start start
        let errors = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, errors)
        let nativeArchive = Path.Combine(directory, "probe.lib")

        let archiveStart =
            ProcessStartInfo(
                Helpers.executableOnPath "llvm-lib.exe",
                UseShellExecute = false,
                RedirectStandardError = true
            )

        [ $"/out:{nativeArchive}"; nativeObject ]
        |> List.iter archiveStart.ArgumentList.Add

        use archiver = Process.Start archiveStart
        let archiveError = archiver.StandardError.ReadToEnd()
        archiver.WaitForExit()
        Assert.True(archiver.ExitCode = 0, archiveError)
        nativeObject, nativeArchive
