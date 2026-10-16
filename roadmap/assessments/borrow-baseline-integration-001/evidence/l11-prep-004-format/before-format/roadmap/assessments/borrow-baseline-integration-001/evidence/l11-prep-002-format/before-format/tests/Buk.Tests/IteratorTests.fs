// What this file is:
// IteratorTests is the Map/Filter/MapError/Collect gate for ERROR-COMPOSE-001
// (IT1-IT5) on the TRY-MARKER/EXEC-ERGO source forms.
// What it does:
// Builds Kernel consumers whose adapter failures are normalized failure sets
// (Map/Filter: Self.Error | CallbackError; Collect: Self.Error | AllocError),
// handles them with type-ascribed member arms and checks that the deleted
// explicit output-error selection no longer binds.
// Why and how:
// tempKernelSourcePackage compiles against the live Std.Kernel copy so adapter
// algorithms stay in Buk. Every Direct pipeline omits await; failing calls are
// marked with try. The file pipeline compares a set handled by member arms with
// the hand-written wrapper error, natively and with its source deleted.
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

    let rejected source =
        match build source with
        | Error(UserDiagnostics diagnostics) ->
            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Category = DiagnosticCategory.Syntax)
            diagnostics
        | value -> failwithf "expected source diagnostics, got %A" value

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Map over an infallible source and callback is Direct and infallible``() =
        let artifact =
            build (
                counterDeclarations
                + """export func Main(): i32
{
    var counter = Counter { Remaining: 41 };
    var mapped = counter.Map(|value| value + 1);
    let first = mapped.Next();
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
    let first = filtered.Next();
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
    member _.``Collect over an infallible source fails only AllocError``() =
        let artifact =
            build (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 3 };
    var mapped = counter.Map(|value| value + 1);
    let values = try mapped.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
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
    let values = try filtered.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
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
    let first = try mapped.Next();
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32
{
    return Run() catch { code => code, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(7, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Map composes distinct source and callback failures into a set``() =
        let artifact =
            build (
                """module Main;
import Std.Kernel.{Iterator};

enum SourceError { Exhausted }
enum CallbackError { Rejected }

struct Source
{
    Remaining: i32;
    func Next(change self): Option[i32] fails SourceError
    {
        if self.Remaining <= 0 { fail SourceError.Exhausted; }
        let value = self.Remaining;
        self.Remaining = value - 1;
        return .Some(value);
    }
}
conform Source to Iterator;
func Check(value: i32): i32 fails CallbackError
{
    if value == 2 { fail CallbackError.Rejected; }
    return value;
}
func Sum(remaining: i32): i32 fails SourceError | CallbackError
{
    var source = Source { Remaining: remaining };
    var mapped = source.Map(|value| try Check(value));
    var total = 0;
    loop
    {
        let item = try mapped.Next();
        if item is .Some(value) { total = total + value; } else { return total; }
    }
}
func Outcome(remaining: i32): i32
{
    return Sum(remaining) catch
    {
        error: SourceError => match error { SourceError.Exhausted => 10, },
        error: CallbackError => match error { CallbackError.Rejected => 20, },
    };
}
export func Main(): i32
{
    // Remaining 1 yields 1 then exhausts (source member); 3 yields 3 then
    // the callback rejects 2 (callback member).
    return Outcome(1) + Outcome(3) + 12;
}
"""
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Map keeps the source failure identity when the callback is infallible``() =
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
    var mapped = source.Map(|value| value + 1);
    let first = try mapped.Next();
    return match first
    {
        .None => 0,
        .Some(value) => value,
    };
}
export func Main(): i32
{
    return Run() catch { code => code, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(7, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect set converts per member into a derived wrapper at the boundary``() =
        let artifact =
            build (
                """module Main;
import Std.Kernel.{From, Iterator};

enum StepError { Broken }
@derive(From)
union RunError { Step(StepError), Alloc(AllocError) }

struct Steps
{
    Remaining: i32;
    func Next(change self): Option[i32] fails StepError
    {
        if self.Remaining <= 0 { fail StepError.Broken; }
        self.Remaining = self.Remaining - 1;
        return .Some(self.Remaining);
    }
}
conform Steps to Iterator;
func Run(in storage: Allocator): i32 fails RunError
{
    var steps = Steps { Remaining: 2 };
    let values = try steps.Collect(in: storage);
    return i32.Truncate(values.Count());
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { .Step(.Broken) => 42, .Alloc(_) => 1, };
}
"""
            )
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``deleted explicit Map Error selection no longer binds``() =
        let diagnostics =
            rejected (
                counterDeclarations
                + """enum Left { A }
export func Main(): i32
{
    var counter = Counter { Remaining: 1 };
    var mapped = counter.Map[Error = Left](|value| value + 1);
    return 0;
}
"""
            )

        // The deleted selection is an unknown generic argument name (SEM229, ERA1 final review s4-F7).
        Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM229")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``deleted explicit Collect Error selection no longer binds``() =
        let diagnostics =
            rejected (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 3 };
    let values = try counter.Collect[List[_], Error = AllocError](in: storage);
    return 0;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }
"""
            )

        Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM229")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``MapIterator has no output Error parameter``() =
        let diagnostics =
            rejected (
                counterDeclarations
                + """export func Main(): i32
{
    var counter = Counter { Remaining: 1 };
    let mapped: MapIterator[Counter, i32, Never, AllocError] = counter.Map(|value| value + 1);
    return 0;
}
"""
            )

        Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Category = DiagnosticCategory.Semantic)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``an unhandled Map set member is still rejected without conversion``() =
        let diagnostics =
            rejected (
                """module Main;
import Std.Kernel.{Iterator};

enum SourceError { Exhausted }
enum CallbackError { Rejected }
struct Source
{
    Remaining: i32;
    func Next(change self): Option[i32] fails SourceError { fail SourceError.Exhausted; }
}
conform Source to Iterator;
func Check(value: i32): i32 fails CallbackError { fail CallbackError.Rejected; }
func Run(): i32 fails SourceError
{
    var source = Source { Remaining: 1 };
    var mapped = source.Map(|value| try Check(value));
    let item = try mapped.Next();
    return 0;
}
export func Main(): i32 { return Run() catch { _ => 0, }; }
"""
            )

        Assert.Contains(
            diagnostics,
            fun diagnostic -> diagnostic.Id = "SEM137" && diagnostic.Message.Contains "CallbackError"
        )

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect of an empty Copy iterator is empty``() =
        let artifact =
            build (
                counterDeclarations
                + """func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 0 };
    let values = try counter.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 1, };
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
    let values = try filtered.Collect(in: storage);
    var total = 0;
    for value in take values
    {
        total = total + value;
    }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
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
    let values = try mapped.Collect(in: storage);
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
        let item = mapped.Next();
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
    let collected = SumCollect() catch { _ => 0, };
    let looped = SumLoop();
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
    let first = try mapped.Next();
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
    let mapped = ThroughMapError() catch { code => code, };
    let caught = ThroughCatch() catch { code => code, };
    if mapped == caught { return mapped; }
    return 0;
}
"""
            )
            |> Helpers.get

        Assert.Equal(7, Helpers.run artifact.ExecutablePath)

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
    let values = try notes.Collect(in: storage);
    return match values.GetChecked(0) { .None => 0, .Some(value) => value.Code, };
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
}
"""

        let artifact = build source |> Helpers.get
        Assert.Equal(1, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``Collect materializes MustDrop items with an explicit policy``() =
        let source =
            """module Main;
import Std.Kernel.{Discharge, Iterator};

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
    use values = try source.Collect(in: storage);
    let count = i32.Truncate(values.Count());
    let first = match values.GetChecked(0) { .None => 0, .Some(value) => value.Code, };
    let second = match values.GetChecked(1) { .None => 0, .Some(value) => value.Code, };
    if count == 2 and first == 2 and second == 1 { return 42; }
    return 0;
}

export func Main(in storage: Allocator): i32
{
    let policy = ResourcePolicy.Active;
    return Run(policy: policy) catch { _ => 0, };
}
"""

        let artifact = build source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``file parse Collect set with member arms matches its wrapper on both source forms``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root = Helpers.testArtifactRoot "s11-file-collect"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let source =
            """module Main;

import Std.Kernel.{From, Iterator};
import Std.Platform.{File, FileError, Path, PathFromTextError, PathView};

const RecordCount: usize = 3;
const FirstIndex: usize = 0;
const SecondIndex: usize = 1;
const ThirdIndex: usize = 2;
const NoRecords: i32 = 0;
const SingleRecord: i32 = 1;
const TwoRecords: i32 = 2;
const ThreeRecords: i32 = 3;
const EmptyByte: u8 = 0;
const InvalidByte: u8 = 254;
const Failure: i32 = 0;
const PathCode: i32 = 4;
const FileCode: i32 = 2;
const AllocCode: i32 = 3;

union ParseError { InvalidRecord(u8) }

// The hand-written wrapper the failure set replaces.
@derive(From)
union AppError
{
    Path(PathFromTextError),
    File(FileError),
    Alloc(AllocError),
    Parse(ParseError),
}

struct Records
{
    First: u8;
    Second: u8;
    Third: u8;
    Remaining: i32;
    func Next(change self): Option[u8]
    {
        if self.Remaining <= NoRecords { return .None; }
        let index = self.Remaining;
        self.Remaining = index - SingleRecord;
        if index == ThreeRecords { return .Some(self.First); }
        if index == TwoRecords { return .Some(self.Second); }
        return .Some(self.Third);
    }
}
conform Records to Iterator;

// The IO source: the records come from the file.
func LoadRecords(path: PathView): Records fails FileError
{
    var bytes: [u8; RecordCount] = [EmptyByte; RecordCount];
    use file = try File.OpenRead(path);
    var buffer = bytes.AsMutableSpan();
    let count = try file.Read(change buffer);
    file.Close();
    if count != RecordCount { panic; }
    return Records { First: bytes[FirstIndex], Second: bytes[SecondIndex], Third: bytes[ThirdIndex], Remaining: ThreeRecords };
}

func Parse(value: u8): i32 fails ParseError
{
    if value >= InvalidByte { fail ParseError.InvalidRecord(value); }
    return i32.From(value);
}

// IO source, parsing Map and Collect compose FileError | ParseError | AllocError.
func SumSet(in storage: Allocator): i32 fails PathFromTextError | FileError | ParseError | AllocError
{
    let path = try Path.FromText("records.bin");
    var records = try LoadRecords(path.AsView());
    var parsed = records.Map(|value| try Parse(value));
    let values = try parsed.Collect(in: storage);
    var total = 0;
    for value in take values { total = total + value; }
    return total;
}

// The same pipeline through the wrapper error: every set member converts by
// its one derived From case at the boundary.
func SumWrapped(in storage: Allocator): i32 fails AppError
{
    return try SumSet();
}

export func Main(in storage: Allocator): i32
{
    let members = SumSet() catch
    {
        error: ParseError => match error { .InvalidRecord(byte) => i32.From(byte), },
        error: FileError => FileCode,
        error: AllocError => AllocCode,
        error: PathFromTextError => PathCode,
    };
    let wrapped = SumWrapped() catch
    {
        .Parse(.InvalidRecord(byte)) => i32.From(byte),
        .File(_) => FileCode,
        .Alloc(_) => AllocCode,
        .Path(_) => PathCode,
    };
    if members == wrapped { return members; }
    return Failure;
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

        let run expected executable =
            let start =
                ProcessStartInfo(executable, UseShellExecute = false, WorkingDirectory = root)

            use launched = Process.Start start
            launched.WaitForExit()
            Assert.Equal(expected, launched.ExitCode)

        // The missing file selects the FileError member on both routes.
        run 2 artifact.ExecutablePath

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 20uy; 12uy |])
        run 42 artifact.ExecutablePath

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 254uy; 12uy |])
        run 254 artifact.ExecutablePath

        File.WriteAllBytes(Path.Combine(root, "records.bin"), [| 10uy; 255uy; 12uy |])
        run 255 artifact.ExecutablePath

        File.Delete sourcePath

        let publishedPackages =
            [ (StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true)
              (StableKey.create "Buk.Std.Platform" |> Helpers.get, Path.Combine(output, "Buk.Std.Platform.bki"), true) ]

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

        File.Delete(Path.Combine(root, "records.bin"))
        run 2 (link (Path.Combine(root, "source-free-missing")) compiled.Artifact.ObjectBytes)
