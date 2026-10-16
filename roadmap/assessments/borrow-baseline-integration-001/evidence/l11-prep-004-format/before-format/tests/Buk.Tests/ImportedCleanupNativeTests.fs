// What this file is:
// Native tests for the cleanup of an imported MustDrop type that only a later phase calls (A30).
// What it does:
// Builds a library that exports a @must_drop type with an exported @cleanup and executable
// consumers that reach that cleanup only through a closure environment's cleanup plan or the
// rollback of an awaited Take argument, from source and (Kernel-only) from the library's
// published interface with the sources deleted.
// Why and how:
// Instantiation keeps an imported function only when the program references it. A closure plan
// and a cancellation rollback synthesize their cleanup call after that filter, so the imported
// cleanup of every live type, and of every type it holds, is kept (MirTransforms). Before, the
// closure plan was the internal MIR079 and the rollback silently skipped the cleanup.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "native")>]
type ImportedCleanupNativeTests() =
    // The Resource's cleanup counts itself in a shared atomic, so the consumer can read how many
    // times the imported cleanup ran.
    let countingLibrary =
        """module ProbeLib;
import Std.Sync.{LoadOrder, RmwOrder};
export struct Flag { Hit: Atomic[i32]; }
@must_drop export struct Resource
{
    F: Shared[Flag];
    @cleanup export func Close(take self) [noalloc, no_panic, no_trap] { return match self { Resource { F: f } => Mark(take f), }; }
}
func Mark(take f: Shared[Flag]) [noalloc, no_panic, no_trap] { let v = f.Get(); v.Hit.FetchAdd(1, RmwOrder.AcqRel); f.Release(); }
export func Open(flag: Shared[Flag]): Resource { return Resource { F: flag.Retain() }; }
export func Hits(flag: Shared[Flag]): i32 { return flag.Get().Hit.Load(LoadOrder.Acquire); }
export func Consume(take r: Resource): i32 [noalloc, no_panic, no_trap] { r.Close(); return 1; }"""

    // No function of the consumer names `Close`: a closure that took a Resource is invoked
    // (its body consumes the Resource) or dropped (its environment's cleanup closes it), and
    // `Body`'s frame may be refused before entry (the caller's rollback closes the taken
    // argument) or its suspension refused after it consumed the Resource. 2 * 10 + 3.
    let countingConsumer =
        """module Main;
import Std.Kernel.{Discharge};
import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, RuntimeHostBody, RuntimeRunError};
import ProbeLib.{Flag, Resource, Open, Hits, Consume};
type Job = scoped must_drop noalloc no_panic no_trap func take(): i32;
enum RejectedBodyDischarge { Value }
conform[C] RejectedBodyDischarge to Discharge[RuntimeHostBody[C,i32,i32]] {
    func Discharge(take rejected: RuntimeHostBody[C,i32,i32]) [noalloc, no_panic, no_trap] {
        use owned = take rejected;
        return;
    }
}
func Invoked(take r: Resource): i32 { use w: Job = [take r] || Consume(take r); return w(); }
func Dropped(take r: Resource): i32 { use w: Job = [take r] || Consume(take r); return 0; }
func Body[C](take r: Resource, runtime: Runtime[C]): i32 { let v = Consume(take r); await runtime.Yield(); return v; }
func Serve[C](runtime: Runtime[C], flag: Shared[Flag]): i32 { return await Body(Open(flag), runtime); }
func Recover(take error: RuntimeRunError[i32]): i32 {
    return match error { .Capacity(capacity) => match capacity { .FrameSlotsExhausted => 1, _ => 0, }, _ => 0, };
}
func Awaited(flag: Shared[Flag], slots: usize, in storage: Allocator): i32 {
    let config = RuntimeConfig.Create(1, 8, slots, 4096) catch { _ => trap, };
    return RuntimeHost.Run[_,i32,i32](config, [flag] |runtime| await Serve(runtime, flag), bodyDischarge: RejectedBodyDischarge.Value, in: storage) catch { error => Recover(take error), };
}
export func Main(in storage: Allocator): i32
{
    use flag = Shared[Flag].Create(Flag { Hit: Atomic[i32].Create(0) }) catch { _ => panic, };
    let invoked = Invoked(Open(flag));
    let dropped = Dropped(Open(flag));
    let closures = Hits(flag);
    let awaited = Awaited(flag, SLOTS);
    return closures * 10 + Hits(flag);
}"""

    let kernelLibrary =
        """module ProbeLib;
@must_drop export struct Resource { Value: i32; @cleanup export func Close(take self) [noalloc, no_panic, no_trap] { return; } }
export func Consume(take resource: Resource): i32 [noalloc, no_panic, no_trap] { let value = resource.Value; resource.Close(); return value; }"""

    let kernelConsumer =
        """module Main;
import ProbeLib.{Consume, Resource};
type Job = scoped must_drop noalloc no_panic no_trap func take(): i32;
func Invoked(take resource: Resource): i32 { use w: Job = [take resource] || Consume(take resource); return w(); }
func Dropped(take resource: Resource): i32 { use w: Job = [take resource] || Consume(take resource); return 40; }
export func Main(): i32 { return Invoked(Resource { Value: 2 }) + Dropped(Resource { Value: 7 }); }"""

    let writePackage directory name kind (dependencies: (string * string) list) (source: string) =
        Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore
        File.WriteAllText(Path.Combine(directory, "src", "main.buk"), source)

        let entry =
            if kind = "executable" then
                "entry = \"src/main.buk\"\n"
            else
                ""

        let dependencyLines =
            dependencies
            |> List.map (fun (alias, path) -> $"{alias} = {{ path = \"{path}\" }}\n")
            |> String.concat ""

        File.WriteAllText(
            Path.Combine(directory, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"{kind}\"\nroot = \"src\"\n{entry}[dependencies]\n{dependencyLines}"
        )

    [<Theory; InlineData(8); InlineData(3); InlineData(2); Trait("Category", "Native"); Trait("Category", "Async")>]
    member _.``an imported cleanup reached only by a closure plan or an awaited rollback runs once``(slots: int) =
        Helpers.withArtifactRoot $"imported-cleanup-{slots}" (fun root ->
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            let std directory package =
                Path.GetRelativePath(directory, Path.Combine(repository, "lib", package)).Replace('\\', '/')

            let library = Path.Combine(root, "probe-lib")
            let app = Path.Combine(root, "app")
            Directory.CreateDirectory library |> ignore
            Directory.CreateDirectory app |> ignore

            writePackage
                library
                "probe-lib"
                "library"
                [ "kernel", std library "Std.Kernel"
                  "sync", std library "Std.Sync"
                  "memory", std library "Std.Memory" ]
                countingLibrary

            writePackage
                app
                "imported-cleanup"
                "executable"
                [ "kernel", std app "Std.Kernel"
                  "runtime", std app "Std.Runtime"
                  "sync", std app "Std.Sync"
                  "memory", std app "Std.Memory"
                  "lib", "../probe-lib" ]
                (countingConsumer.Replace("SLOTS", string slots))

            let manifest = Path.Combine(app, "buk.toml")

            Service.grantResolvedAuthority manifest Helpers.runtimeAuthorityPackages
            |> Helpers.get
            |> ignore

            let artifact = Service.build manifest (Path.Combine(app, "out")) |> Helpers.get
            Assert.Equal(23, Helpers.run artifact.ExecutablePath))

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported cleanup in a closure plan builds from source and source free``() =
        let root = Helpers.tempKernelSourcePackage kernelConsumer
        let dependency = Path.Combine(root, "probe-lib")
        Directory.CreateDirectory(Path.Combine(dependency, "src")) |> ignore
        let librarySource = Path.Combine(dependency, "src", "lib.buk")
        File.WriteAllText(librarySource, kernelLibrary)

        File.WriteAllText(
            Path.Combine(dependency, "buk.toml"),
            "[package]\nname = \"imported-cleanup-lib\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "lib = { path = \"probe-lib\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes kernelConsumer)
                [ StableKey.create "imported-cleanup-lib" |> Helpers.get,
                  Path.Combine(output, "imported-cleanup-lib.bki"),
                  true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)
