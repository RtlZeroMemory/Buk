// What this file is:
// Native residual-payload discharge tests for owned collections, split into seven xUnit collections.
// What it does:
// Builds, links and runs SmallList/OwnedArray/List/fixed-array programs whose Resource payloads write
// cleanup markers, then asserts exact exit codes and marker traces, plus a source-free relink.
// Why and how:
// The scenarios were one serial Fact of about 180 native builds. ResidualPayloadCases keeps them as
// named groups with unchanged programs and assertions; the shard classes give each group its own
// collection so they run in parallel. Each group owns one artifact root via Helpers.withArtifactRoot.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Xunit

// ResidualPayloadCases owns the residual-payload discharge scenarios formerly run as one serial
// Fact. Each named group copies Std.Kernel/Std.Memory and builds its programs ("tools") in one
// artifact root and asserts the exact exit code and stdout cleanup trace of every program it
// builds, exactly as the single test did. The groups are spread over the shard classes below so
// xUnit runs them as parallel collections; `groups` is the complete list, and a Fact checks that
// the shard InlineData rows name every group exactly once.
module internal ResidualPayloadCases =
    type private Fixture =
        { Root: string
          NativeManifest: string
          Common: string }

    let private createFixture root =

        for package in [ "Std.Kernel"; "Std.Memory" ] do
            Helpers.copyStdPackage package (Path.Combine(root, package))

        let rawOutput, nativeManifest =
            if OperatingSystem.IsWindows() then
                ("""@link(system)
module Main;
import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Kernel.{Discharge};
@callconv(.C) export extern unsafe func putchar(character: i32): i32 [noalloc, no_panic, no_trap];
func WriteMarker(marker: i32) [noalloc, no_panic, no_trap]
{
    unsafe "the C runtime consumes the marker synchronously" { putchar(marker); }
    return;
}
                """,
                 """[native.system.targets."x86_64-pc-windows-msvc"]
order = [{ input = "c" }]
[native.system.targets."x86_64-pc-windows-msvc".inputs.c]
kind = "system-library"
name = "ucrt.lib"
                """)
            else
                ("""@link(system)
module Main;
import Std.Kernel.{CapacityError, Option, Rejected};
import Std.Kernel.{Discharge};
@callconv(.C) export extern unsafe func putchar(character: i32): i32 [noalloc, no_panic, no_trap];
func WriteMarker(marker: i32) [noalloc, no_panic, no_trap]
{
    unsafe "the C runtime consumes the marker synchronously" { putchar(marker); }
    return;
}
                """,
                 """[native.system.targets."x86_64-unknown-linux-gnu"]
order = [{ input = "c" }]
[native.system.targets."x86_64-unknown-linux-gnu".inputs.c]
kind = "system-library"
name = "c"
                """)

        let common =
            rawOutput
            + """
@must_drop struct Resource
{
    Marker: i32;
    @cleanup func Close(take self)
    {
        WriteMarker(self.Marker);
        return;
    }
}

enum ResourceDischarge { Policy }

conform ResourceDischarge to Discharge[Resource]
{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap]
    {
        value.Close();
        return;
    }
}

func Recover(take failure: Rejected[Resource,CapacityError])
{
    failure.Value.Close();
    return;
}

func Add(change items: SmallList[Resource, 3], marker: i32)
{
    items.Add(Resource { Marker: marker }) catch { failure => Recover(take failure), };
    return;
}
"""

        { Root = root
          NativeManifest = nativeManifest
          Common = common }

    let private tryBuildTool (fixture: Fixture) name (source: string) =
        let root = fixture.Root
        let nativeManifest = fixture.NativeManifest
        let tool = Path.Combine(root, name)
        Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore
        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n{nativeManifest}"
        )

        Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) [ name; "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-" + name))

    let private buildTool fixture name source =
        tryBuildTool fixture name source |> Helpers.get

    let private run path =
        let start =
            ProcessStartInfo(path, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true)

        use childProcess = Process.Start start
        let output = childProcess.StandardOutput.ReadToEnd()
        childProcess.StandardError.ReadToEnd() |> ignore
        childProcess.WaitForExit()
        childProcess.ExitCode, output

    // Set replacement matrix plus add-armed, generic-policy and zero-sized Set programs, with
    // their expected (exit code, trace). The source-free group reuses the armed Set programs.
    let private resourceReplacementCases (common: string) =
        let resourceReplacementSources =
            seq {
                for owned, argumentKind in
                    [ false, "fresh"
                      false, "armed"
                      false, "nested"
                      true, "fresh"
                      true, "armed"
                      true, "nested" ] do
                    for rejected in [ false; true ] do
                        for terminal in [ "return 42;"; "fail Exit.Done;"; "panic;" ] do
                            let family = if owned then "owned" else "small"
                            let outcome = if rejected then "rejected" else "replaced"

                            let exitName =
                                if terminal = "panic;" then "panic"
                                elif terminal.StartsWith("fail") then "failure"
                                else "normal"

                            let storage = if owned then ", in storage: Allocator" else ""
                            let mainStorage = if owned then "in storage: Allocator" else ""

                            let acquire =
                                if owned then
                                    "use items = OwnedArray[Resource].Create(1, Initialize);"
                                else
                                    "use items = SmallList[Resource, 1].Create(); use initial = Resource { Marker: 65 }; items.Add(take initial) catch { failure => Recover(take failure), };"

                            let index = if rejected then 1 else 0
                            let expectedStored = if rejected then 65 else 66

                            let incoming =
                                if argumentKind <> "fresh" then
                                    "use incoming = Resource { Marker: 66 };"
                                else
                                    ""

                            let argument =
                                match argumentKind with
                                | "armed" -> "take incoming"
                                | "nested" -> "Mark(take incoming)"
                                | _ -> "Resource { Marker: 66 }"

                            let source =
                                common
                                    .Replace(
                                        "{CapacityError, Option, Rejected}",
                                        "{CapacityError, From, Option, Rejected}"
                                    )
                                    .Replace(
                                        "import Std.Kernel.{Discharge};",
                                        "import Std.Kernel.{Discharge}; import Std.Memory.{BoundsError};"
                                    )
                                + $"""
union Exit {{ Done, Allocation(AllocError) }}
conform Exit to From[AllocError]
{{
    func From(take error: AllocError): Exit {{ return Exit.Allocation(error); }}
}}
func Initialize(index: usize): Resource {{ return Resource {{ Marker: 65 }}; }}
func Mark(take value: Resource): Resource {{ WriteMarker(77); return take value; }}
func RecoverSet(take failure: Rejected[Resource,BoundsError]): Resource {{ return take failure.Value; }}
func FinishFailure(): i32 {{ WriteMarker(70); return 42; }}
func Run(using policy: ResourceDischarge{storage}): i32 fails Exit
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    {acquire}
    if items.Count() != 1 {{ panic; }}
    {incoming}
    use {outcome} = items.Set({index}, {argument}) catch {{ failure => RecoverSet(take failure), }};
    let stored = match items.GetChecked(0) {{ .None => 0, .Some(value) => value.Marker, }};
    if stored != {expectedStored} {{ panic; }}
    {terminal}
}}
export func Main({mainStorage}): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ .Done => FinishFailure(), .Allocation(_) => 1, }};
}}
"""

                            let name = $"set-{family}-{outcome}-{exitName}-{argumentKind}"

                            let trace =
                                (if argumentKind = "nested" then "M" else "")
                                + (if rejected then "BADU" else "ABDU")
                                + (if exitName = "failure" then "F" else "")

                            yield name, source, ((if exitName = "panic" then 101 else 42), trace)

                for full in [ false; true ] do
                    let fill =
                        if full then
                            "items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };"
                        else
                            ""

                    let source =
                        common
                        + $"""
func Run(using policy: ResourceDischarge): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    use items = SmallList[Resource, 1].Create();
    {fill}
    use incoming = Resource {{ Marker: 66 }};
    items.Add(take incoming) catch {{ failure => Recover(take failure), }};
    if items.Count() != 1 {{ panic; }}
    return 42;
}}
export func Main(): i32 {{ let policy = ResourceDischarge.Policy; return Run(policy: policy); }}
"""

                    yield $"add-armed-full-{full}", source, (42, if full then "BADU" else "BDU")

                let genericPolicy =
                    common
                        .Replace("enum ResourceDischarge { Policy }", "enum ResourceDischarge[T] { Policy }")
                        .Replace("conform ResourceDischarge to", "conform[T] ResourceDischarge[T] to")
                    + """
func Run(using policy: ResourceDischarge[i32]): i32
{
    use items = SmallList[Resource, 1].Create();
    items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };
    return 42;
}
export func Main(): i32 { let policy = ResourceDischarge[i32].Policy; return Run(policy: policy); }
"""

                yield "generic-policy", genericPolicy, (42, "A")

                for owned in [ false; true ] do
                    for count, index in [ 0, 0; 1, 0; 1, 1 ] do
                        let acquire =
                            if owned then
                                $"use items = OwnedArray[Resource].Create({count}, Initialize);"
                            else
                                "use items = SmallList[Resource, 1].Create();"
                                + (if count = 1 then
                                       "items.Add(Resource { Marker: [] }) catch { failure => Recover(take failure), };"
                                   else
                                       "")

                        let source =
                            common
                                .Replace(
                                    "import Std.Kernel.{Discharge};",
                                    "import Std.Kernel.{Discharge}; import Std.Memory.{BoundsError};"
                                )
                                .Replace("Marker: i32;", "Marker: [i32; 0];")
                                .Replace("WriteMarker(self.Marker);", "WriteMarker(82);")
                                .Replace("Resource { Marker: marker }", "Resource { Marker: [] }")
                            + $"""
func Initialize(index: usize): Resource {{ return Resource {{ Marker: [] }}; }}
func RecoverSet(take failure: Rejected[Resource,BoundsError]): Resource {{ return take failure.Value; }}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{{
    {acquire}
    use incoming = Resource {{ Marker: [] }};
    use returned = items.Set({index}, take incoming) catch {{ failure => RecoverSet(take failure), }};
    if items.Count() != {count} {{ panic; }}
    return 42;
}}
export func Main(in storage: Allocator): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ _ => 1, }};
}}
"""

                        yield $"set-zero-sized-{owned}-{count}-{index}", source, (42, if count = 0 then "R" else "RR")
            }

        resourceReplacementSources |> Seq.toList

    // OwnedArray/SmallList construction programs; the source-free group reuses them too.
    let private constructionCases () =
        let constructionSources =
            [ for count, prefix, expected in
                  [ 0, 0, (42, "Z")
                    3, 0, (101, "Z")
                    3, 1, (101, "AZ")
                    3, 2, (101, "BAZ")
                    3, 3, (42, "CBAZ") ] do
                  let source =
                      $"""
func Initialize(index: usize): Resource
{{
    if index == {prefix} {{ panic; }}
    if index == 0 {{ return Resource {{ Marker: 65 }}; }}
    if index == 1 {{ return Resource {{ Marker: 66 }}; }}
    return Resource {{ Marker: 67 }};
}}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{{
    use outer = Resource {{ Marker: 90 }};
    use items = OwnedArray[Resource].Create({count}, Initialize);
    return 42;
}}
export func Main(in storage: Allocator): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch {{ _ => 0, }};
}}
"""

                  yield $"owned-prefix-{count}-{prefix}", source, expected ]

            @ [ "owned-allocation-rejection",
                """
func Initialize(index: usize): Resource
{
    WriteMarker(73);
    return Resource { Marker: 65 };
}
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use outer = Resource { Marker: 90 };
    use items = OwnedArray[Resource].Create(18446744073709551615, Initialize);
    return 0;
}
export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 42, };
}
""",
                (42, "Z")
                "small-zero-capacity",
                """
func Run(using policy: ResourceDischarge): i32
{
    use outer = Resource { Marker: 90 };
    use items = SmallList[Resource, 0].Create();
    items.Add(Resource { Marker: 65 }) catch { failure => Recover(take failure), };
    return 42;
}
export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
""",
                (42, "AZ") ]

        let constructionSources =
            constructionSources
            @ [ for tuple in [ false; true ] do
                    for panics in [ false; true ] do
                        let payload = "Stored"

                        let declaration =
                            if tuple then
                                "type Stored = (List[i32], i32);"
                            else
                                "struct Stored { Items: List[i32]; }"

                        let value =
                            if tuple then
                                "(take inner, 0)"
                            else
                                "Stored { Items: take inner }"

                        let terminal = if panics then "if index == 1 { panic; }" else ""

                        let source =
                            $"""
{declaration}
func AbortPayload(): {payload} {{ panic; }}
func Make(in storage: Allocator): {payload} fails AllocError
{{
    let inner = List[i32].Create(1);
    return {value};
}}
func Initialize(index: usize, in storage: Allocator): {payload}
{{
    {terminal}
    return Make() catch {{ _ => AbortPayload(), }};
}}
func Run(in storage: Allocator): i32 fails AllocError
{{
    use outer = Resource {{ Marker: 90 }};
    let items = OwnedArray[{payload}].Create(2, [storage] |index| Initialize(index, in: storage));
    return 42;
}}
export func Main(in storage: Allocator): i32
{{
    return Run() catch {{ _ => 0, }};
}}
"""

                        yield $"owned-storage-{tuple}-{panics}", source, ((if panics then 101 else 42), "Z") ]

        constructionSources

    // Builds and runs the replacement programs accepted by `selected`; `expectedCount` keeps a
    // mistyped filter from silently selecting fewer programs than the partition requires.
    let private replacementCases (fixture: Fixture) (selected: string -> bool) expectedCount =
        let mutable ran = 0

        for name, source, expected in resourceReplacementCases fixture.Common do
            if selected name then
                let artifact = buildTool fixture name source
                Assert.Equal(expected, run artifact.ExecutablePath)
                ran <- ran + 1

        Assert.Equal(expectedCount, ran)

    let private containerExits (fixture: Fixture) =
        let normalSource =
            """
func Consume(change count: i32, take value: Resource)
{
    value.Close();
    count = 1;
    return;
}

func Run(using policy: ResourceDischarge): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 65);
    Add(change items, 66);
    items.Clear();
    Add(change items, 67);
    var drained = 0;
    items.Drain([change drained] |take value| Consume(change drained, take value));
    if drained != 1 { return 0; }
    Add(change items, 68);
    Add(change items, 69);
    Add(change items, 70);
    use iter = items.IntoIter();
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let normal = buildTool fixture "normal" (fixture.Common + normalSource)

        let forSource =
            """
func Run(using policy: ResourceDischarge): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 73);
    Add(change items, 74);
    Add(change items, 75);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let forCleanup = buildTool fixture "for-cleanup" (fixture.Common + forSource)

        let panicSource =
            """
func Run(using policy: ResourceDischarge): i32
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    panic;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}
"""

        let panic = buildTool fixture "panic" (fixture.Common + panicSource)

        let failureSource =
            """
enum E { Bad }

func Run(using policy: ResourceDischarge): i32 fails E
{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    Add(change items, 72);
    fail E.Bad;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { .Bad => 42, };
}
"""

        let failure = buildTool fixture "failure" (fixture.Common + failureSource)

        let listReturn =
            buildTool
                fixture
                "list-return"
                (fixture.Common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let reservationPanic =
            buildTool
                fixture
                "reservation-panic"
                (fixture.Common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use guard = Resource { Marker: 85 };
    defer { WriteMarker(68); }
    use items = List[Resource].Create(1);
    items.AddReserved(Resource { Marker: 65 });
    use incoming = Resource { Marker: 66 };
    items.AddReserved(take incoming);
    return 0;
}
export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let deliberateTrap =
            buildTool
                fixture
                "reservation-trap-neighbor"
                (fixture.Common
                 + """
export func Main(): i32
{
    use guard = Resource { Marker: 85 };
    defer { WriteMarker(68); }
    trap;
}
                 """)

        let listAdd =
            buildTool
                fixture
                "list-add"
                (fixture.Common
                 + """
func RecoverAdd(take failure: Rejected[Resource,AllocError])
{
    failure.Value.Close();
    return;
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(0);
    items.Add(Resource { Marker: 65 }) catch { failure => RecoverAdd(take failure), };
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listFailure =
            buildTool
                fixture
                "list-failure"
                (fixture.Common
                 + """
enum E { Bad }

func Fail(take incoming: List[Resource]): i32 fails E
{
    use items = OwnedArray[Resource].FromList(take incoming);
    fail E.Bad;
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    return Fail(take items) catch { .Bad => 42, };
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPartial =
            buildTool
                fixture
                "list-partial"
                (fixture.Common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(3);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    items.AddReserved(Resource { Marker: 67 });
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let listPanic =
            buildTool
                fixture
                "list-panic"
                (fixture.Common
                 + """
func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(2);
    items.AddReserved(Resource { Marker: 65 });
    items.AddReserved(Resource { Marker: 66 });
    panic;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let ownedPartial =
            buildTool
                fixture
                "owned-partial"
                (fixture.Common
                 + """
func Initialize(index: usize): Resource
{
    if index == 0 { return Resource { Marker: 65 }; }
    if index == 1 { return Resource { Marker: 66 }; }
    return Resource { Marker: 67 };
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = OwnedArray[Resource].Create(3, Initialize);
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy) catch { _ => 0, };
}
                 """)

        let fixedPartial =
            buildTool
                fixture
                "fixed-partial"
                (fixture.Common
                 + """
func Values(): [Resource; 3]
{
    return [Resource { Marker: 65 }, Resource { Marker: 66 }, Resource { Marker: 67 }];
}

func Run(take items: [Resource; 3], using policy: ResourceDischarge): i32
{
    for value in take items
    {
        value.Close();
        break;
    }
    return 42;
}

export func Main(): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(take Values(), policy: policy);
}
                 """)

        for name, body in [ "empty", ""; "break", "break;"; "continue", "continue;" ] do
            let leakingSource =
                $"""
func Run(using policy: ResourceDischarge): i32
{{
    use items = SmallList[Resource, 3].Create();
    Add(change items, 71);
    for value in take items {{ {body} }}
    return 42;
}}

export func Main(): i32
{{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy);
}}
"""

            match tryBuildTool fixture ("leak-" + name) (fixture.Common + leakingSource) with
            | Error _ -> ()
            | Ok _ -> failwith $"MustDrop for payload escaped through {name} body"

        Assert.Equal((42, "BACFED"), run normal.ExecutablePath)

        Assert.Equal((42, "IKJ"), run forCleanup.ExecutablePath)
        Assert.Equal((42, "HG"), run failure.ExecutablePath)
        Assert.Equal((42, "BA"), run listReturn.ExecutablePath)
        Assert.Equal((101, "BADU"), run reservationPanic.ExecutablePath)
        let trapCode, trapOutput = run deliberateTrap.ExecutablePath
        Assert.NotEqual(0, trapCode)
        Assert.NotEqual(101, trapCode)
        Assert.Equal("", trapOutput)

        Assert.Equal((42, "A"), run listAdd.ExecutablePath)
        Assert.Equal((42, "BA"), run listFailure.ExecutablePath)
        Assert.Equal((42, "ACB"), run listPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run ownedPartial.ExecutablePath)
        Assert.Equal((42, "ACB"), run fixedPartial.ExecutablePath)
        let panicCode, panicOutput = run panic.ExecutablePath
        Assert.NotEqual(0, panicCode)
        Assert.Equal("HG", panicOutput)

        let listPanicCode, listPanicOutput = run listPanic.ExecutablePath
        Assert.NotEqual(0, listPanicCode)
        Assert.Equal("BA", listPanicOutput)

    let private scalarExits (fixture: Fixture) =
        let arithmeticUse =
            buildTool
                fixture
                "arithmetic-use-panic"
                (fixture.Common
                 + """
export func Main(): i32
{
    use resource = Resource { Marker: 85 };
    let maximum: i32 = 2147483647;
    return maximum + 1;
}
                 """)

        let arithmeticDefer =
            buildTool
                fixture
                "arithmetic-defer-panic"
                (fixture.Common
                 + """
export func Main(): i32
{
    defer
    {
        WriteMarker(68);
    }
    let maximum: i32 = 2147483647;
    return maximum + 1;
}
                 """)

        let negationPanics =
            [ for width, minimum in [ "i32", "2147483648"; "i64", "9223372036854775808" ] do
                  yield
                      buildTool
                          fixture
                          ("negation-panic-" + width)
                          (fixture.Common
                           + $"func Negate(value: {width}): {width} {{ return -value; }} export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let minimum: {width} = -{minimum}; let ignored = Negate(minimum); return 0; }}") ]

        let booleanOwnership =
            [ for operation, left, expected in
                  [ "and", "false", (42, "DU")
                    "and", "true", (101, "CUD")
                    "or", "true", (42, "DU")
                    "or", "false", (101, "CUD") ] do
                  let artifact =
                      buildTool
                          fixture
                          ($"boolean-ownership-{operation}-{left}")
                          (fixture.Common
                           + $"func Consume(take value: Resource): bool {{ WriteMarker(67); value.Close(); return true; }} export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let ignored = {left} {operation} match Consume(take guard) {{ true => panic, false => panic, }}; return 42; }}")

                  yield artifact, expected ]

        let comparisonPanics =
            [ for name, operation in [ "equal", "=="; "not-equal", "!="; "less-equal", "<="; "greater-equal", ">=" ] do
                  yield
                      buildTool
                          fixture
                          ("comparison-panic-" + name)
                          (fixture.Common.Replace(
                              "import Std.Kernel.{CapacityError, Option, Rejected};",
                              "import Std.Kernel.{CapacityError, Eq, Ord, Ordering, Option, Rejected};"
                           )
                           + $"struct Key {{ Value: i32; func Equals(self, other: Key): bool {{ panic; }} func Compare(self, other: Key): Ordering {{ panic; }} }} conform Key to Eq; conform Key to Ord; export func Main(): i32 {{ use guard = Resource {{ Marker: 85 }}; defer {{ WriteMarker(68); }} let first = Key {{ Value: 1 }}; let second = Key {{ Value: 2 }}; let ignored = first {operation} second; return 0; }}") ]

        Assert.Equal((101, "U"), run arithmeticUse.ExecutablePath)
        Assert.Equal((101, "D"), run arithmeticDefer.ExecutablePath)

        for artifact in negationPanics do
            Assert.Equal((101, "DU"), run artifact.ExecutablePath)

        for artifact, expected in booleanOwnership do
            Assert.Equal(expected, run artifact.ExecutablePath)

        for artifact in comparisonPanics do
            Assert.Equal((101, "DU"), run artifact.ExecutablePath)

    let private captures (fixture: Fixture) =
        let capturedTakeTools =
            [ for fails in [ false; true ] do
                  for retained in [ false; true ] do
                      for closure in [ "direct"; "explicit"; "inferred"; "nested" ] do
                          let exit = if fails then "fail E.Bad;" else "return 42;"
                          let binding = if retained then "use retained = take incoming;" else ""
                          let owner = if retained then "retained" else "incoming"

                          let expression =
                              $"Consume(Maybe(), take {owner}) catch {{ .Bad => RecoverCaptured(take {owner}), }}"

                          let invoke =
                              if closure = "direct" then
                                  $"return {expression};"
                              else
                                  let captures = if closure = "explicit" then $"[take {owner}]" else ""

                                  let body =
                                      if closure = "nested" then
                                          $"Invoke(take || {expression})"
                                      else
                                          expression

                                  $"let actionValue: scoped func take(): i32 = {captures} || {body}; use action = take actionValue; return action();"

                          let source =
                              fixture.Common
                              + $"""
enum E {{ Bad }}
func Maybe(): i32 fails E {{ WriteMarker(70); {exit} }}
func Consume(code: i32, take value: Resource): i32 {{ WriteMarker(67); value.Close(); return code; }}
func RecoverCaptured(take value: Resource): i32 {{ WriteMarker(72); value.Close(); return 42; }}
func Invoke(func take action(): i32): i32 {{ return action(); }}
func Run(take incoming: Resource): i32
{{
    {binding}
    {invoke}
}}
export func Main(): i32 {{ use value = Resource {{ Marker: 82 }}; return Run(take value); }}
"""

                          yield fails, buildTool fixture ($"captured-take-{fails}-{retained}-{closure}") source ]

        let closureAbandonTools =
            [ for panics in [ false; true ] do
                  for explicit in [ false; true ] do
                      let captures = if explicit then "[take resource]" else ""
                      let exit = if panics then "panic;" else "fail E.Bad;"

                      let source =
                          fixture.Common
                          + $"""
enum E {{ Bad }}
func Consume(take value: Resource): i32 {{ value.Close(); return 42; }}
func Run(): i32 fails E
{{
    use resource = Resource {{ Marker: 82 }};
    let actionValue: scoped func take(): i32 = {captures} || Consume(take resource);
    use action = take actionValue;
    {exit}
}}
export func Main(): i32 {{ return Run() catch {{ _ => 42, }}; }}
"""

                      yield panics, buildTool fixture ($"closure-abandon-{panics}-{explicit}") source ]

        let closureStorageAbandon =
            buildTool
                fixture
                "closure-storage-abandon"
                (fixture.Common
                 + """
func Consume(take values: List[Resource]): i32
{
    use owned = take values;
    return 42;
}

func Run(using policy: ResourceDischarge, in storage: Allocator): i32 fails AllocError
{
    use items = List[Resource].Create(1);
    items.AddReserved(Resource { Marker: 82 });
    let actionValue: scoped func take(): i32 = [take items] || Consume(take items);
    use action = take actionValue;
    return 42;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourceDischarge.Policy;
    return Run(policy: policy, in: storage) catch { _ => 0, };
}
                 """)

        let matchCleanupTools =
            [ for panics in [ false; true ] do
                  let choose = if panics then "true" else "false"

                  let source =
                      fixture.Common
                      + $"""
func ConsumeMatched(take value: Resource): i32 {{ value.Close(); return 42; }}
func Run(choose: bool): i32
{{
    use value = Resource {{ Marker: 82 }};
    let result = match choose {{ true if panic => 0, _ => ConsumeMatched(take value), }};
    return result;
}}
export func Main(): i32 {{ return Run({choose}); }}
"""

                  yield panics, buildTool fixture ($"match-cleanup-{panics}") source ]

        for fails, artifact in capturedTakeTools do
            Assert.Equal((42, if fails then "FHR" else "FCR"), run artifact.ExecutablePath)

        for panics, artifact in closureAbandonTools do
            Assert.Equal(((if panics then 101 else 42), "R"), run artifact.ExecutablePath)

        Assert.Equal((42, "R"), run closureStorageAbandon.ExecutablePath)

        for panics, artifact in matchCleanupTools do
            Assert.Equal(((if panics then 101 else 42), "R"), run artifact.ExecutablePath)

    let private fixedArrays (fixture: Fixture) =
        let fixedArrayStoreTools =
            [ for outcome in [ "bounds"; "overflow"; "rhs"; "success" ] do
                  let index =
                      if outcome = "bounds" then "1"
                      elif outcome = "overflow" then "18446744073709551615"
                      else "0"

                  let step = if outcome = "overflow" then "1" else "0"
                  let value = if outcome = "rhs" then "panic;" else "return 42;"

                  let source =
                      fixture.Common
                      + $"""
func Index(): usize {{ WriteMarker(73); return {index}; }}
func Value(): i32 {{ WriteMarker(86); {value} }}
export func Main(): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    var values = [0];
    values[Index() + {step}] = Value();
    return values[0];
}}
"""

                  yield outcome, buildTool fixture ($"fixed-array-store-{outcome}") source ]

        let fixedArrayIndexTools =
            [ for field in [ false; true ] do
                  for panics in [ false; true ] do
                      let receiver = if field then "holder.Values" else "values"
                      let index = if panics then 1 else 0

                      let source =
                          fixture.Common
                          + $"""
struct Holder {{ Values: [i32; 1]; }}
func Make(): [i32; 1] {{ WriteMarker(82); return [42]; }}
func Index(): usize {{ WriteMarker(73); return {index}; }}
export func Main(): i32
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    let values = Make();
    let holder = Holder {{ Values: values }};
    let index = Index();
    return {receiver}[index];
}}
"""

                      yield panics, buildTool fixture ($"fixed-array-index-{field}-{panics}") source ]

        for panics, artifact in fixedArrayIndexTools do
            Assert.Equal(((if panics then 101 else 42), "RIDU"), run artifact.ExecutablePath)

        for outcome, artifact in fixedArrayStoreTools do
            let code = if outcome = "success" then 42 else 101

            let trace =
                if outcome = "bounds" || outcome = "overflow" then
                    "IDU"
                else
                    "IVDU"

            Assert.Equal((code, trace), run artifact.ExecutablePath)

    let private operands (fixture: Fixture) =
        let operandExitTools =
            [ for panics in [ false; true ] do
                  for shape in
                      [ "array"
                        "tuple"
                        "call"
                        "take"
                        "fresh"
                        "callable-exit"
                        "callable-producer"
                        "literal-producer"
                        "bounds-exit"
                        "move" ] do
                      let body =
                          match shape with
                          | "array" -> "let values = [First(), Later()];"
                          | "tuple" -> "let values = (First(), Later());"
                          | "call" -> "let value = Pair(First(), Later());"
                          | "take" -> "let value = Consume(take guard, Later());"
                          | "fresh" -> "let value = Consume(MakeResource(), Later());"
                          | "callable-exit" ->
                              "let later: func(): i32 fails E = Later; let value = Consume(MakeResource(), later());"
                          | "callable-producer" ->
                              "let maker: func(): Resource [noalloc, no_panic, no_trap] = MakeResource; use value = (maker(), Later()).0;"
                          | "literal-producer" -> "use value = (Resource { Marker: 66 }, Later()).0;"
                          | "bounds-exit" ->
                              "let values = [42]; let index: usize = 1; use value = (MakeResource(), values[index]).0;"
                          | _ -> "let value = ConsumeMove(Make(), Later());"

                      let exit = if panics then "panic;" else "fail E.Bad;"

                      let source =
                          fixture.Common
                          + $"""
enum E {{ Bad }}
@move_only struct Payload {{ Value: i32; }}
func Make(): Payload [noalloc, no_panic, no_trap]
{{
    WriteMarker(67);
    return Payload {{ Value: 42 }};
}}
func First(): i32 [noalloc, no_panic, no_trap] {{ WriteMarker(67); return 42; }}
func MakeResource(): Resource [noalloc, no_panic, no_trap] {{ WriteMarker(67); return Resource {{ Marker: 66 }}; }}
func Later(): i32 fails E {{ WriteMarker(70); {exit} }}
func Pair(first: i32, second: i32): i32 {{ return first; }}
func Consume(take value: Resource, second: i32): i32 {{ value.Close(); return second; }}
func ConsumeMove(value: Payload, second: i32): i32 {{ return value.Value; }}
func Run(): i32 fails E
{{
    use guard = Resource {{ Marker: 85 }};
    defer {{ WriteMarker(68); }}
    {body}
    return 0;
}}
export func Main(): i32 {{ return Run() catch {{ .Bad => 42, }}; }}
"""

                      if
                          List.contains
                              shape
                              [ "take"
                                "fresh"
                                "callable-exit"
                                "callable-producer"
                                "literal-producer"
                                "bounds-exit" ]
                      then
                          match tryBuildTool fixture ($"operand-{shape}-{panics}") source with
                          | Error(UserDiagnostics diagnostics) ->
                              Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM173")
                          | Error problem -> failwithf "unexpected owning argument rejection for %s: %A" shape problem
                          | Ok _ -> failwithf "unentered owning argument was accepted for %s" shape
                      else
                          let artifact = buildTool fixture ($"operand-{shape}-{panics}") source
                          yield panics, shape, artifact ]

        for panics, shape, artifact in operandExitTools do
            let expectedTrace = if shape = "take" then "FDU" else "CFDU"
            Assert.Equal(((if panics then 101 else 42), expectedTrace), run artifact.ExecutablePath)

    let private inferencePreEntry (fixture: Fixture) =
        for explicit in [ false; true ] do
            for reversed in [ false; true ] do
                for panics in [ false; true ] do
                    let application = if explicit then "Dispatch[Cell]" else "Dispatch"
                    let terminal = if panics then "panic;" else "fail E.Bad;"
                    let callback = "|item| { WriteMarker(67); return item.Value; }"

                    let arguments =
                        if reversed then
                            $"action: {callback}, value: FailCell(), later: Later()"
                        else
                            $"value: FailCell(), action: {callback}, later: Later()"

                    let source =
                        fixture.Common
                        + $"""
enum E {{ Bad }}
struct Cell {{ Value: i32; }}
func FailCell(): Cell fails E {{ WriteMarker(70); {terminal} }}
func Later(): i32 {{ WriteMarker(76); return 0; }}
func Dispatch[T](value: T, func action(T): i32, later: i32): i32 {{ return action(value); }}
func Run(): i32 fails E {{
    use guard = Resource {{ Marker: 82 }};
    return {application}({arguments});
}}
export func Main(): i32 {{ return Run() catch {{ .Bad => 42, }}; }}
"""

                    let artifact =
                        buildTool fixture ($"inference-pre-entry-{explicit}-{reversed}-{panics}") source
                    // F is the failed argument and R is the armed caller cleanup.
                    // Neither later argument L nor callback body C may execute.
                    Assert.Equal(((if panics then 101 else 42), "FR"), run artifact.ExecutablePath)

    let private construction (fixture: Fixture) =
        let constructionSources = constructionCases ()

        for name, source, expected in constructionSources do
            let artifact = buildTool fixture name (fixture.Common + source)
            Assert.Equal(expected, run artifact.ExecutablePath)

        // Byte-count overflow requires a nonzero-sized payload.
        for name, source, expected in
            constructionSources
            |> List.filter (fun (name, _, _) -> name <> "owned-allocation-rejection") do
            let zeroSized =
                (fixture.Common + source)
                    .Replace("Marker: i32;", "Marker: [i32; 0];")
                    .Replace("WriteMarker(self.Marker)", "WriteMarker(82)")
                    .Replace("Marker: 65", "Marker: []")
                    .Replace("Marker: 66", "Marker: []")
                    .Replace("Marker: 67", "Marker: []")
                    .Replace("Marker: 90", "Marker: []")
                    .Replace("Marker: marker", "Marker: []")

            let artifact = buildTool fixture (name + "-zero-sized") zeroSized
            Assert.Equal((fst expected, String.replicate (snd expected).Length "R"), run artifact.ExecutablePath)

    let private sourceFree (fixture: Fixture) =
        let root = fixture.Root
        let nativeManifest = fixture.NativeManifest
        let resourceReplacementSources = resourceReplacementCases fixture.Common
        let constructionSources = constructionCases ()

        let model = Path.Combine(root, "Resource.Model")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        let modelSource = Path.Combine(model, "src", "model.buk")

        File.WriteAllText(
            modelSource,
            fixture.Common
                .Replace("module Main;", "module Resource.Model;")
                .Replace("@must_drop struct Resource", "@must_drop export struct Resource")
                .Replace("@cleanup func Close", "@cleanup export func Close")
                .Replace("enum ResourceDischarge", "export enum ResourceDischarge")
                .Replace("func WriteMarker", "export func WriteMarker")
                .Replace("func Recover(", "export func Recover(")
        )

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            $"[package]\nname = \"resourcemodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = {{ path = \"../Std.Kernel\" }}\nmemory = {{ path = \"../Std.Memory\" }}\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Resource.Model\"]\n{nativeManifest}"
        )

        let sourceFreeSources =
            resourceReplacementSources
            |> Seq.filter (fun (name, _, _) -> name.EndsWith("-armed", StringComparison.Ordinal))
            |> Seq.map (fun (name, source, expected) ->
                name,
                "module Main; import Std.Kernel.{CapacityError, Discharge, From, Option, Rejected}; import Std.Memory.{BoundsError}; import Resource.Model.{Resource, ResourceDischarge, WriteMarker, Recover};\n"
                + source.Substring(source.IndexOf("union Exit", StringComparison.Ordinal)),
                expected)
            |> Seq.append (
                constructionSources
                |> Seq.map (fun (name, source, expected) ->
                    name,
                    "module Main; import Std.Kernel.{CapacityError, Discharge, From, Option, Rejected}; import Std.Memory.{BoundsError}; import Resource.Model.{Resource, ResourceDischarge, WriteMarker, Recover};\n"
                    + source,
                    expected)
            )
            |> Seq.toList

        let app = Path.Combine(root, "source-free-app")
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore
        let appSource = Path.Combine(app, "src", "main.buk")
        let _, firstSource, firstExpected = sourceFreeSources.Head
        File.WriteAllText(appSource, firstSource)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"resourceconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\nmemory = { path = \"../Std.Memory\" }\nmodel = { path = \"../Resource.Model\" }\n"
        )

        Service.grantResolvedAuthority manifest [ "resourcemodel"; "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "source-free-out")
        let published = Service.build manifest output |> Helpers.get
        Assert.Equal(firstExpected, run published.ExecutablePath)

        for path in
            [ modelSource; appSource ]
            @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel"))
            @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Memory")) do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let packages =
            [ "Buk.Std.Kernel", true; "Buk.Std.Memory", true; "resourcemodel", true ]
            |> List.map (fun (package, direct) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), direct)

        let host = Target.admittedHost () |> Helpers.get

        for source, code in
            [ firstSource
                  .Replace("using policy: ResourceDischarge", "using policy: bool")
                  .Replace("let policy = ResourceDischarge.Policy", "let policy = true"),
              "SEM227"
              firstSource
                  .Replace(
                      "using policy: ResourceDischarge",
                      "using policy: ResourceDischarge, using second: ResourceDischarge"
                  )
                  .Replace("Run(policy: policy)", "Run(policy: policy, second: policy)"),
              "SEM145" ] do
            match
                Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) packages
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = code)
            | result -> failwithf "expected source-free discharge rejection %s, got %A" code result

        let native: NativeLinkInput =
            { Dependency = "system"
              Id = "c"
              Kind = SystemLibrary
              Path = None
              SdkName = Some(if OperatingSystem.IsWindows() then "ucrt.lib" else "c")
              Identity = ContentHash.ofBytes (Encoding.UTF8.GetBytes nativeManifest) }

        for name, source, expected in sourceFreeSources do
            let compiled =
                Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) packages
                |> Helpers.get

            let objectPath = Path.Combine(output, name + ".obj")
            File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)
            let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
            let executable = Path.Combine(output, name + ".exe")

            let plan =
                Buk.Compiler.Service.createLinkPlanManyWithNative
                    host
                    (Helpers.nativeLinker ())
                    (objectPath
                     :: ([ "Buk.Std.Kernel"; "Buk.Std.Memory"; "resourcemodel" ]
                         |> List.map (fun package -> Path.Combine(output, package + extension))))
                    executable
                    [ native ]
                    [ NativeInput native.Id ]
                    { Payloads = [] }
                |> Helpers.get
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
            link.WaitForExit()
            Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())
            Assert.Equal(expected, run executable)

    let groups =
        [ "set-small"
          "set-owned"
          "set-other"
          "container-exits"
          "scalar-exits"
          "captures"
          "fixed-arrays"
          "operands"
          "inference-pre-entry"
          "construction"
          "source-free" ]

    let runGroup (group: string) =
        Helpers.withArtifactRoot ("residual-" + group) (fun root ->
            let fixture = createFixture root

            match group with
            | "set-small" ->
                replacementCases fixture (fun name -> name.StartsWith("set-small-", StringComparison.Ordinal)) 18
            | "set-owned" ->
                replacementCases fixture (fun name -> name.StartsWith("set-owned-", StringComparison.Ordinal)) 18
            | "set-other" ->
                replacementCases
                    fixture
                    (fun name ->
                        not (name.StartsWith("set-small-", StringComparison.Ordinal))
                        && not (name.StartsWith("set-owned-", StringComparison.Ordinal)))
                    9
            | "container-exits" -> containerExits fixture
            | "scalar-exits" -> scalarExits fixture
            | "captures" -> captures fixture
            | "fixed-arrays" -> fixedArrays fixture
            | "operands" -> operands fixture
            | "inference-pre-entry" -> inferencePreEntry fixture
            | "construction" -> construction fixture
            | "source-free" -> sourceFree fixture
            | _ -> failwithf "unknown residual payload group %s" group)

// ResidualReplacementNativeTests runs the SmallList Set replacement programs for every argument
// kind, outcome and exit (OwnedArray's are ResidualOwnedReplacementNativeTests'), and checks that
// the shard classes name every group exactly once.
[<Trait("Slice", "native")>]
type ResidualReplacementNativeTests() =
    [<Fact; Trait("Category", "StdCore")>]
    member _.``residual payload groups are each assigned to exactly one collection``() =
        let assigned =
            typeof<ResidualReplacementNativeTests>.Assembly.GetTypes()
            |> Array.collect (fun owner ->
                match owner.GetMethod("owned collections discharge residual resource payloads") with
                | null -> [||]
                | testMethod ->
                    testMethod.GetCustomAttributes(typeof<InlineDataAttribute>, false)
                    |> Array.map (fun attribute ->
                        (attribute :?> InlineDataAttribute).GetData(testMethod)
                        |> Seq.exactlyOne
                        |> Array.exactlyOne
                        |> string))
            |> Array.sort

        Assert.Equal<string>(List.sort ResidualPayloadCases.groups, List.ofArray assigned)

    [<Theory; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    [<InlineData("set-small")>]
    member _.``owned collections discharge residual resource payloads``(group: string) =
        ResidualPayloadCases.runGroup group

// ResidualOwnedReplacementNativeTests runs the OwnedArray Set replacement programs; each of the two
// longest replacement groups has its own collection.
[<Trait("Slice", "native")>]
type ResidualOwnedReplacementNativeTests() =
    [<Theory; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    [<InlineData("set-owned")>]
    member _.``owned collections discharge residual resource payloads``(group: string) =
        ResidualPayloadCases.runGroup group

// ResidualExitNativeTests runs the add/generic/zero-sized Set programs, container exits and partial
// iteration, and the arithmetic/boolean/comparison panics.
[<Trait("Slice", "native")>]
type ResidualExitNativeTests() =
    [<Theory; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    [<InlineData("set-other")>]
    [<InlineData("container-exits")>]
    [<InlineData("scalar-exits")>]
    member _.``owned collections discharge residual resource payloads``(group: string) =
        ResidualPayloadCases.runGroup group

// ResidualCaptureNativeTests runs captured Take closures, abandoned closures, match cleanup and
// fixed-array index/store exits.
[<Trait("Slice", "native")>]
type ResidualCaptureNativeTests() =
    [<Theory; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    [<InlineData("captures")>]
    [<InlineData("fixed-arrays")>]
    member _.``owned collections discharge residual resource payloads``(group: string) =
        ResidualPayloadCases.runGroup group

// ResidualOperandNativeTests runs operand evaluation exits and pre-entry inference failures.
[<Trait("Slice", "native")>]
type ResidualOperandNativeTests() =
    [<Theory; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    [<InlineData("operands")>]
    [<InlineData("inference-pre-entry")>]
    member _.``owned collections discharge residual resource payloads``(group: string) =
        ResidualPayloadCases.runGroup group

// ResidualConstructionNativeTests runs OwnedArray/SmallList construction.
[<Trait("Slice", "native")>]
type ResidualConstructionNativeTests() =
    [<Theory; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    [<InlineData("construction")>]
    member _.``owned collections discharge residual resource payloads``(group: string) =
        ResidualPayloadCases.runGroup group

// ResidualSourceFreeNativeTests runs the source-free published consumer relink, the longest group,
// in its own collection.
[<Trait("Slice", "native")>]
type ResidualSourceFreeNativeTests() =
    [<Theory; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    [<InlineData("source-free")>]
    member _.``owned collections discharge residual resource payloads``(group: string) =
        ResidualPayloadCases.runGroup group
