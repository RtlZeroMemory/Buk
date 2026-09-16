// What this file is:
// IteratorTests is the S11 Map/Filter/MapError/Collect and ITER-ERROR-001 gate.
// What it does:
// Builds Kernel consumers that call ordinary lazy adapters and List Collect,
// including owned MapError conversion and omitted versus labeled Error selection.
// Why and how:
// tempKernelSourcePackage compiles against the live Std.Kernel copy so adapter
// algorithms stay in Buk; expected diagnostics distinguish MergeFailure from
// expected-result inference and ineligible From edges.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "native")>]
type IteratorTests() =
    let counterDeclarations =
        """module Main;
import Std.Kernel.{Iterator, MapIterator};

struct Counter
{
    Remaining: i32;
    func Next(change self): Option[i32]
    {
        if self.Remaining <= 0 { return .None; }
        let value = self.Remaining;
        self.Remaining = value - 1;
        return .Some(value);
    }
}
conform Counter to Iterator;
"""

    let build source =
        let root = Helpers.tempKernelSourcePackage source
        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Map infers omitted Never and maps Copy items``() =
        let artifact =
            build (
                counterDeclarations
                + """export func Main(): i32
{
    var counter = Counter { Remaining: 41 };
    var mapped = counter.Map(|value| value + 1);
    let first = await mapped.Next();
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
"""
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Filter skips a rejected prefix and preserves later Copy items``() =
        let artifact =
            build (
                counterDeclarations
                + """export func Main(): i32
{
    var counter = Counter { Remaining: 5 };
    var filtered = counter.Filter(|value| value % 2 == 0);
    let first = await filtered.Next();
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
"""
            )
            |> Helpers.get

        Assert.Equal(4, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect gathers mapped Copy items into List``() =
        let artifact =
            build (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 3 };
    var mapped = counter.Map(|value| value + 1);
    let values = await mapped.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return await Run() catch { _ => 0, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(9, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Filter Collect skips a long rejected prefix``() =
        let artifact =
            build (
                counterDeclarations
                + """const LongRejectedPrefix: i32 = 100000;
const KeptItem: i32 = 1;
func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: LongRejectedPrefix };
    var filtered = counter.Filter(|value| value == KeptItem);
    let values = await filtered.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return await Run() catch { _ => 0, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(1, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``MapError converts an owned source error through Look``() =
        let artifact =
            build (
                """module Main;
import Std.Kernel.{Iterator};

@move_only struct Note
{
    Code: i32;
}

struct Ticks
{
    Remaining: i32;
    func Next(change self): Option[i32] fails Note
    {
        if self.Remaining <= 0 { fail Note { Code: 7 }; }
        let value = self.Remaining;
        self.Remaining = value - 1;
        return .Some(value);
    }
}
conform Ticks to Iterator;

func Run(): i32 fails i32
{
    var ticks = Ticks { Remaining: 0 };
    var mapped = ticks.MapError(|error| error.Code);
    let first = await mapped.Next();
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32
{
    return await Run() catch { code => code, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(7, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect accepts List target annotation and explicit AllocError``() =
        let artifact =
            build (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 3 };
    var mapped = counter.Map(|value| value + 1);
    let values = await mapped.Collect[List[_], Error = AllocError](in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return await Run() catch { _ => 0, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(9, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``omitted Map Error rejects incompatible source and callback failures``() =
        let source =
            """module Main;
import Std.Kernel.{Iterator};

struct Source
{
    Code: i32;
    func Next(change self): Option[i32] fails i32 { fail self.Code; }
}
conform Source to Iterator;
func Flip(value: i32): i32 fails bool { fail true; }
export func Main(): i32
{
    var source = Source { Code: 1 };
    var mapped = source.Map(|value| Flip(value));
    return 0;
}
"""

        match build source with
        | Error(UserDiagnostics diagnostics) ->
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Category = DiagnosticCategory.Syntax)

            Assert.Contains(
                diagnostics,
                fun diagnostic -> diagnostic.Id = "SEM083" || diagnostic.Id = "SEM137" || diagnostic.Id = "SEM095"
            )
        | value -> failwithf "expected incompatible omitted Error, got %A" value

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit Map Error rejects an ineligible From contributor``() =
        let source =
            counterDeclarations
            + """enum Left { A }
func Flip(value: i32): i32 fails bool { fail true; }
export func Main(): i32
{
    var counter = Counter { Remaining: 1 };
    var mapped = counter.Map[Error = Left](|value| Flip(value));
    return 0;
}
"""

        match build source with
        | Error(UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM137" || diagnostic.Id = "SEM095")
        | value -> failwithf "expected ineligible explicit Error, got %A" value

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``omitted Map Error does not use an expected MapIterator error``() =
        let source =
            counterDeclarations
            + """export func Main(): i32
{
    var counter = Counter { Remaining: 1 };
    let mapped: MapIterator[Counter, i32, Never, AllocError] = counter.Map(|value| value + 1);
    return 0;
}
"""

        match build source with
        | Error(UserDiagnostics diagnostics) ->
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Category = DiagnosticCategory.Syntax)

            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM022")
        | value -> failwithf "expected omitted Error to ignore expected result, got %A" value

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``explicit Map Error keeps AllocError when contributors are infallible``() =
        let artifact =
            build (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 1 };
    var mapped: MapIterator[Counter, i32, Never, AllocError] =
        counter.Map[Error = AllocError](|value| value + 1);
    let values = await mapped.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return await Run() catch { _ => 0, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(2, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``explicit Map Error preserves identity From of the source failure``() =
        let artifact =
            build (
                """module Main;
import Std.Kernel.{Iterator};

struct Source
{
    Code: i32;
    func Next(change self): Option[i32] fails i32 { fail self.Code; }
}
conform Source to Iterator;
func Run(): i32 fails i32
{
    var source = Source { Code: 7 };
    var mapped = source.Map[Error = i32](|value| value + 1);
    let first = await mapped.Next();
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32
{
    return await Run() catch { code => code, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(7, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect of an empty Copy iterator is empty``() =
        let artifact =
            build (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 0 };
    let values = await counter.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return await Run() catch { _ => 1, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(0, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``successive Map and Filter Collect preserve Copy items``() =
        let artifact =
            build (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 3 };
    var mapped = counter.Map(|value| value + 1);
    var filtered = mapped.Filter(|value| value % 2 == 0);
    let values = await filtered.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return await Run() catch { _ => 0, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(6, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect matches an explicit Next loop``() =
        let artifact =
            build (
                counterDeclarations
                + """func SumCollect(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 3 };
    var mapped = counter.Map(|value| value + 1);
    let values = await mapped.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
func SumLoop(): i32
{
    var counter = Counter { Remaining: 3 };
    var mapped = counter.Map(|value| value + 1);
    var total = 0;
    loop
    {
        let item = await mapped.Next();
        if item is .Some(value)
        {
            total = total + value;
        }
        else
        {
            return total;
        }
    }
}
export func Main(in storage: Allocator): i32
{
    let collected = await SumCollect() catch { _ => 0, };
    let looped = await SumLoop();
    if collected == looped { return collected; }
    return 0;
}
"""
            )
            |> Helpers.get

        Assert.Equal(9, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``MapError matches an explicit catch translation``() =
        let artifact =
            build (
                """module Main;
import Std.Kernel.{Iterator};

@move_only struct Note
{
    Code: i32;
}

struct Ticks
{
    Remaining: i32;
    func Next(change self): Option[i32] fails Note
    {
        if self.Remaining <= 0 { fail Note { Code: 7 }; }
        let value = self.Remaining;
        self.Remaining = value - 1;
        return .Some(value);
    }
}
conform Ticks to Iterator;

func ThroughMapError(): i32 fails i32
{
    var ticks = Ticks { Remaining: 0 };
    var mapped = ticks.MapError(|error| error.Code);
    let first = await mapped.Next();
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
func ThroughCatch(): i32 fails i32
{
    var ticks = Ticks { Remaining: 0 };
    let first = ticks.Next() catch { error => fail error.Code, };
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32
{
    let mapped = await ThroughMapError() catch { code => code, };
    let caught = ThroughCatch() catch { code => code, };
    if mapped == caught { return mapped; }
    return 0;
}
"""
            )
            |> Helpers.get

        Assert.Equal(7, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``duplicate Map Error labels are rejected``() =
        let source =
            counterDeclarations
            + """export func Main(): i32
{
    var counter = Counter { Remaining: 1 };
    var mapped = counter.Map[Error = AllocError, Error = AllocError](|value| value + 1);
    return 0;
}
"""

        match build source with
        | Error(UserDiagnostics diagnostics) ->
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Category = DiagnosticCategory.Syntax)
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM230")
        | value -> failwithf "expected duplicate Error label, got %A" value

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Collect transfers move-only items``() =
        let source =
            """module Main;
import Std.Kernel.{Iterator};

@move_only struct Note
{
    Code: i32;
}

struct Notes
{
    Remaining: i32;
    func Next(change self): Option[Note]
    {
        if self.Remaining <= 0 { return .None; }
        let value = self.Remaining;
        self.Remaining = value - 1;
        return .Some(Note { Code: value });
    }
}
conform Notes to Iterator;

func Run(in storage: Allocator): i32 fails AllocError
{
    var notes = Notes { Remaining: 1 };
    let values = await notes.Collect(in: storage);
    return match values.GetChecked(0) { .None => 0, .Some(value) => value.Code, };
}
export func Main(in storage: Allocator): i32
{
    return await Run() catch { _ => 0, };
}
"""

        let artifact = build source |> Helpers.get
        Assert.Equal(1, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect materializes MustDrop items with an explicit policy``() =
        let source =
            """module Main;
import Std.Kernel.{Discharge, Iterator, Option};

@must_drop struct Resource
{
    Code: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap]
    {
        if self.Code < 0 { return; }
        return;
    }
}

enum ResourcePolicy { Active }
conform ResourcePolicy to Discharge[Resource]
{
    func Discharge(take value: Resource) [noalloc, no_panic, no_trap]
    {
        value.Close();
        return;
    }
}

struct Resources
{
    Remaining: i32;
    func Next(change self): Option[Resource]
    {
        if self.Remaining <= 0 { return .None; }
        let code = self.Remaining;
        self.Remaining = self.Remaining - 1;
        return .Some(Resource { Code: code });
    }
}
conform Resources to Iterator;

func Run(using policy: ResourcePolicy, in storage: Allocator): i32 fails AllocError
{
    var source = Resources { Remaining: 2 };
    use values = await source.Collect(in: storage);
    let count = i32.Truncate(values.Count());
    let first = match values.GetChecked(0) { .None => 0, .Some(value) => value.Code, };
    let second = match values.GetChecked(1) { .None => 0, .Some(value) => value.Code, };
    if count == 2 and first == 2 and second == 1 { return 42; }
    return 0;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourcePolicy.Active;
    return await Run(policy: policy) catch { _ => 0, };
}
"""

        let artifact = build source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``file read parse Collect matches an explicit loop on both source forms``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", "s11-file-collect-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let source =
            """module Main;

import Std.Kernel.{From, Iterator};
import Std.Platform.{File, FileError, Path, PathFromTextError, PathView};

const RecordCount: usize = 3;
const EmptyIndex: usize = 0;
const SecondIndex: usize = 1;
const ThirdIndex: usize = 2;
const SingleRecord: i32 = 1;
const TwoRecords: i32 = 2;
const ThreeRecords: i32 = 3;
const EmptyByte: u8 = 0;
const Success: i32 = 42;
const Failure: i32 = 0;
const InvalidByte: u8 = 254;

union ParseError
{
    InvalidRecord(u8),
}

union AppError
{
    Path(PathFromTextError),
    File(FileError),
    Alloc(AllocError),
    Parse(ParseError),
}

conform AppError to From[PathFromTextError]
{
    func From(take value: PathFromTextError): AppError { return AppError.Path(value); }
}
conform AppError to From[FileError]
{
    func From(take value: FileError): AppError { return AppError.File(value); }
}
conform AppError to From[AllocError]
{
    func From(take value: AllocError): AppError { return AppError.Alloc(value); }
}
conform AppError to From[ParseError]
{
    func From(take value: ParseError): AppError { return AppError.Parse(value); }
}

struct Loaded
{
    First: u8;
    Second: u8;
    Third: u8;
    Remaining: i32;
    func Next(change self): Option[u8] fails ParseError
    {
        if self.Remaining <= 0 { return .None; }
        let index = self.Remaining;
        self.Remaining = index - SingleRecord;
        if index == TwoRecords
        {
            if self.Second >= InvalidByte { fail ParseError.InvalidRecord(self.Second); }
        }
        if index == ThreeRecords { return .Some(self.First); }
        if index == TwoRecords { return .Some(self.Second); }
        return .Some(self.Third);
    }
}
conform Loaded to Iterator;

func LoadRecords(path: PathView): Loaded fails FileError
{
    var bytes: [u8; RecordCount] = [EmptyByte; RecordCount];
    use file = File.OpenRead(path);
    var buffer = bytes.AsMutableSpan();
    let count = file.Read(change buffer);
    file.Close();
    if count != RecordCount { panic; }
    return Loaded { First: bytes[EmptyIndex], Second: bytes[SecondIndex], Third: bytes[ThirdIndex], Remaining: ThreeRecords };
}

func SumMapped(take source: Loaded, in storage: Allocator): i32 fails AppError
{
    var records = source;
    var mapped = records.MapError(|error| AppError.Parse(error));
    var converted = mapped.Map(|value| i32.From(value));
    let values = await converted.Collect[List[i32], Error = AppError](in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}

func SumLoop(take source: Loaded): i32 fails AppError
{
    var records = source;
    var total = 0;
    loop
    {
        let item = records.Next();
        if item is .Some(value)
        {
            total = total + i32.From(value);
        }
        else
        {
            return total;
        }
    }
}

func SumCollected(take source: Loaded, in storage: Allocator): i32 fails AppError
{
    var records = source;
    var converted = records.Map[Error = AppError](|value| i32.From(value));
    let values = await converted.Collect[List[i32], Error = AppError](in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}

func Run(in storage: Allocator): i32 fails AppError
{
    let path = Path.FromText("records.bin");
    var mappedSource = LoadRecords(path.AsView());
    var loopSource = LoadRecords(path.AsView());
    var collectedSource = LoadRecords(path.AsView());
    let mapped = await SumMapped(take mappedSource, in: storage) catch
    {
        .Parse(.InvalidRecord(byte)) => i32.From(byte),
        _ => Failure,
    };
    let looped = SumLoop(take loopSource) catch
    {
        .Parse(.InvalidRecord(byte)) => i32.From(byte),
        _ => Failure,
    };
    let collected = await SumCollected(take collectedSource, in: storage) catch
    {
        .Parse(.InvalidRecord(byte)) => i32.From(byte),
        _ => Failure,
    };
    if mapped == looped and looped == collected { return collected; }
    return Failure;
}

export func Main(in storage: Allocator): i32
{
    return await Run() catch
    {
        error => match error
        {
            .Parse(_) => 9,
            _ => Failure,
        },
    };
}
"""

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)

        let dependencies =
            [ "platform", "Std.Platform"; "kernel", "Std.Kernel" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"s11-file-collect\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + dependencies
            + "\n"
        )

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 20uy; 12uy |])

        let run expected executable =
            let start =
                ProcessStartInfo(executable, UseShellExecute = false, WorkingDirectory = root)

            use launched = Process.Start start
            launched.WaitForExit()
            Assert.Equal(expected, launched.ExitCode)

        run 42 artifact.ExecutablePath

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 254uy; 12uy |])
        run 254 artifact.ExecutablePath

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 255uy; 12uy |])
        run 255 artifact.ExecutablePath

        File.Delete sourcePath

        let publishedPackages =
            [ (StableKey.create "Buk.Std.Kernel" |> Helpers.get,
               Path.Combine(output, "Buk.Std.Kernel.bki"),
               [ "From"; "Iterator" ])
              (StableKey.create "Buk.Std.Platform" |> Helpers.get,
               Path.Combine(output, "Buk.Std.Platform.bki"),
               [ "File"; "FileError"; "Path"; "PathFromTextError"; "PathView" ]) ]

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 811)
                (Encoding.UTF8.GetBytes source)
                publishedPackages
            |> Helpers.get

        let link directory (objectBytes: byte array) =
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
                Service.createLinkPlanMany
                    (Target.admittedHost () |> Helpers.get)
                    (Helpers.nativeLinker ())
                    (objectPath :: dependencyObjects)
                    executable
                |> Service.verifyLinkPlan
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
            use linkProcess = Process.Start start
            let linkerOutput = linkProcess.StandardOutput.ReadToEnd()
            let linkerError = linkProcess.StandardError.ReadToEnd()
            linkProcess.WaitForExit()
            Assert.True(linkProcess.ExitCode = 0, linkerOutput + linkerError)
            executable

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 20uy; 12uy |])
        run 42 (link (Path.Combine(root, "source-free")) compiled.Artifact.ObjectBytes)

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 254uy; 12uy |])
        run 254 (link (Path.Combine(root, "source-free-invalid-254")) compiled.Artifact.ObjectBytes)

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 255uy; 12uy |])
        run 255 (link (Path.Combine(root, "source-free-invalid-255")) compiled.Artifact.ObjectBytes)
