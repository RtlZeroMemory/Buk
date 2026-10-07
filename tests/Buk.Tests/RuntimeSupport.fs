// What this file is:
// RuntimeSupport owns the package builders shared by the Std.Thread and Std.Runtime test collections.
// What it does:
// Writes a unique executable package whose dependencies point at the checked-in Std packages,
// grants the resolved authority those packages request, builds it through the compiler service
// and, for the native variants, compiles and links a C fixture object before running the result.
// Why and how:
// Thread and Runtime tests are spread over several xUnit classes so their native builds run as
// parallel collections; one module keeps the manifest shapes and authority grants identical for
// all of them. buildThread and buildRuntime return the build result, so their roots outlive the
// call and are left to the artifact prune. The run variants own their root through
// Helpers.withArtifactRoot and take the test's exit-code check, which runs inside the root's
// lifetime: a wrong exit code fails before deletion and keeps the package for diagnosis. The emit
// variant returns the LLVM text, which is itself the evidence, and deletes its root.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Compiler
open Buk.Project
open Xunit

module internal RuntimeSupport =
    /// A user-caused MIR rule reported without a witness pair: one or more diagnostics, all
    /// with the rule's ID, a source range, the enclosing function's source name (or "a
    /// closure") and no internal identity.
    let expectUserRule (id: string) (functionName: string) (diagnostics: Buk.Semantics.Diagnostic list) =
        Assert.NotEmpty diagnostics

        for diagnostic in diagnostics do
            Assert.Equal(id, diagnostic.Id)
            Assert.True(diagnostic.Range.IsSome, $"{id} has no source range")
            Assert.Contains(functionName, diagnostic.Message)
            Assert.DoesNotContain("#", diagnostic.Message)
            Assert.DoesNotContain("MIR0", diagnostic.Message)

    /// The usual exit-code check for the run variants: the program must exit with `expected`.
    let expectExit (expected: int) (actual: int) = Assert.Equal(expected, actual)

    let buildThread (name: string) (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot name

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        let thread =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Thread")).Replace('\\', '/')

        let scheduling =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sys.Scheduling")).Replace('\\', '/')

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let memory =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Memory")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\", version = \"0.1.0\" }}\nthread = {{ path = \"{thread}\", version = \"0.1.0\" }}\nmemory = {{ path = \"{memory}\", version = \"0.1.0\" }}\nscheduling = {{ path = \"{scheduling}\", version = \"0.1.0\" }}\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\nruntime = {{ path = \"{runtime}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.threadAuthorityPackages
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    let private buildAndRunThreadWithNativeIn root name (source: string) nativeSource =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let sourceRoot = Path.Combine(root, "src")
        let vendor = Path.Combine(root, "vendor")
        Directory.CreateDirectory sourceRoot |> ignore
        Directory.CreateDirectory vendor |> ignore

        let target = Target.admittedHost () |> Helpers.get

        let objectName =
            if OperatingSystem.IsWindows() then
                "thread.obj"
            else
                "thread.o"

        let cSource = Path.Combine(vendor, "thread.c")
        let cObject = Path.Combine(vendor, objectName)

        let nativeSource =
            if OperatingSystem.IsLinux() then
                """#define align(value) aligned(value)
#define __declspec(attribute) __attribute__((attribute))
"""
                + nativeSource
                + """

__attribute__((visibility("hidden"))) void* malloc(unsigned long bytes) {
    return HeapAlloc(GetProcessHeap(), 0, (SIZE_T)bytes);
}
__attribute__((visibility("hidden"))) void* realloc(void* value, unsigned long bytes) {
    return HeapReAlloc(GetProcessHeap(), 0, value, (SIZE_T)bytes);
}
__attribute__((visibility("hidden"))) void free(void* value) {
    if (!HeapFree(GetProcessHeap(), 0, value)) __builtin_trap();
}
"""
            else
                nativeSource

        File.WriteAllText(cSource, nativeSource)

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath (if OperatingSystem.IsWindows() then "clang.exe" else "clang"),
                UseShellExecute = false,
                RedirectStandardError = true
            )

        for argument in [ $"--target={target.Triple}"; "-c"; cSource; "-o"; cObject ] do
            start.ArgumentList.Add argument

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)

        let dependency package =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

        let thread = dependency "Std.Thread"
        let scheduling = dependency "Std.Sys.Scheduling"
        let sync = dependency "Std.Sync"
        let runtime = dependency "Std.Runtime"
        let memory = dependency "Std.Memory"
        let kernel = dependency "Std.Kernel"

        File.WriteAllText(Path.Combine(sourceRoot, "main.buk"), source)

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"""[package]
name = "{name}"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
thread = {{ path = "{thread}" }}
kernel = {{ path = "{kernel}" }}
memory = {{ path = "{memory}" }}
scheduling = {{ path = "{scheduling}" }}
sync = {{ path = "{sync}" }}
runtime = {{ path = "{runtime}" }}

[unsafe]
reasons = "strict"
raw_ffi = "audited"
raw_ffi_modules = ["Main"]

[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []

[native.test.targets."{target.Triple}"]
order = [{{ input = "thread" }}]

[native.test.targets."{target.Triple}".inputs.thread]
kind = "object-file"
path = "vendor/{objectName}"
"""
        )

        Buk.Compiler.Service.grantResolvedAuthority
            (Path.Combine(root, "buk.toml"))
            (name :: Helpers.threadAuthorityPackages)
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        |> Helpers.get
        |> _.ExecutablePath
        |> Helpers.run

    let buildAndRunThreadWithNative name source nativeSource (check: int -> unit) =
        Helpers.withArtifactRoot name (fun root -> buildAndRunThreadWithNativeIn root name source nativeSource |> check)

    let private buildRuntimeIn root name (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\" }}\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    let buildRuntime name source =
        buildRuntimeIn (Helpers.testArtifactRoot name) name source

    let buildAndRunRuntime name source (check: int -> unit) =
        Helpers.withArtifactRoot name (fun root ->
            buildRuntimeIn root name source
            |> Helpers.get
            |> _.ExecutablePath
            |> Helpers.run
            |> check)

    let private emitRuntimeLlvmIn root name (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Service.grantResolvedAuthority manifest Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        Service.emitLlvm manifest |> Helpers.get

    let emitRuntimeLlvm name source =
        Helpers.withArtifactRoot name (fun root -> emitRuntimeLlvmIn root name source)

    let private buildAndRunRuntimeWithNativeIn root name extraDependencies (source: string) (nativeSource: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let sourceRoot = Path.Combine(root, "src")
        let vendor = Path.Combine(root, "vendor")
        let output = Path.Combine(root, "out")
        Directory.CreateDirectory sourceRoot |> ignore
        Directory.CreateDirectory vendor |> ignore

        let target = Target.admittedHost () |> Helpers.get

        let objectName =
            if OperatingSystem.IsWindows() then
                "runtime.obj"
            else
                "runtime.o"

        let cSource = Path.Combine(vendor, "runtime.c")
        let cObject = Path.Combine(vendor, objectName)

        let nativeSource =
            if
                OperatingSystem.IsLinux()
                && nativeSource.Contains("HeapAlloc(", StringComparison.Ordinal)
            then
                """#define align(value) aligned(value)
#define __declspec(attribute) __attribute__((attribute))
"""
                + nativeSource
                + """

__attribute__((visibility("hidden"))) void* malloc(unsigned long bytes) {
    return HeapAlloc(GetProcessHeap(), 0, (SIZE_T)bytes);
}

__attribute__((visibility("hidden"))) void* realloc(void* value, unsigned long bytes) {
    return HeapReAlloc(GetProcessHeap(), 0, value, (SIZE_T)bytes);
}

__attribute__((visibility("hidden"))) void free(void* value) {
    if (!HeapFree(GetProcessHeap(), 0, value)) __builtin_trap();
}
"""
            else
                nativeSource

        File.WriteAllText(cSource, nativeSource)

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath (if OperatingSystem.IsWindows() then "clang.exe" else "clang"),
                UseShellExecute = false,
                RedirectStandardError = true
            )

        for argument in [ $"--target={target.Triple}"; "-c"; cSource; "-o"; cObject ] do
            start.ArgumentList.Add argument

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        let extraDependencies =
            extraDependencies
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        File.WriteAllText(Path.Combine(sourceRoot, "main.buk"), source)

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"""[package]
name = "{name}"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
kernel = {{ path = "{kernel}" }}
runtime = {{ path = "{runtime}" }}
{extraDependencies}

[unsafe]
reasons = "strict"
raw_ffi = "audited"
raw_ffi_modules = ["Main"]

[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []

[native.test.targets."{target.Triple}"]
order = [{{ input = "runtime" }}]

[native.test.targets."{target.Triple}".inputs.runtime]
kind = "object-file"
path = "vendor/{objectName}"
"""
        )

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) (name :: Helpers.runtimeAuthorityPackages)
        |> Helpers.get
        |> ignore

        let artifact = Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get
        Helpers.run artifact.ExecutablePath

    let buildAndRunRuntimeWithNative name source nativeSource (check: int -> unit) =
        Helpers.withArtifactRoot name (fun root ->
            buildAndRunRuntimeWithNativeIn root name [] source nativeSource |> check)

    let buildAndRunRuntimeWithNativeDependencies name dependencies source nativeSource (check: int -> unit) =
        Helpers.withArtifactRoot name (fun root ->
            buildAndRunRuntimeWithNativeIn root name dependencies source nativeSource
            |> check)
